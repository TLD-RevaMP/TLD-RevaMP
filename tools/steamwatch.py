#!/usr/bin/env python3
"""Watchdog for a test machine's Steam clients (run from a user timer every minute or two).

A Steam client that was signed in and is now off Steam's servers (after "Logged In Elsewhere", a dropped connection that
never comes back, a reconnect loop) is useless to every test that needs Steam online, and nothing restarts it. This
restarts its user service when it has been off for longer than --after seconds AND no test game is running (a restart
signs out every game of that client) and no quiet window is open. Every decision is appended to a log.

  tools/steamwatch.py --client tld-steam.service ~/.local/share/Steam \\
                      --client tld-steam2.service ~/steam2/.local/share/Steam [--after 300] [--log FILE] [--dry-run]

Each --client is a user service and the Steam folder whose logs/connection_log.txt that client writes. A client that never
logged on in its log (not signed in yet, a login window waiting for a person) is left alone. At most one restart per
client every --pause seconds (default 1800), so a client that cannot sign in again is not restarted in a loop.
"""
import argparse, datetime, os, pathlib, re, subprocess, sys

TAG = re.compile(r"^\[(\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2})\] \[(Logged On|Logged Off|Connecting|Connected|Logging On)[,\]]")
GAME = re.compile(rb"^[A-Za-z]:.*TheLongDrive\.exe")


def last_states(path, tail=400_000):
    """(time of the last 'Logged On' state line, the last state seen) from the end of connection_log.txt."""
    try:
        size = path.stat().st_size
        with path.open("rb") as f:
            f.seek(max(0, size - tail)); lines = f.read().decode(errors="replace").splitlines()
    except OSError:
        return None, None
    last_on, last = None, None
    for line in lines:
        m = TAG.match(line)
        if not m: continue
        # an anonymous connection ([U:1:0]) is the login window, not a signed-in account
        if "[U:1:0]" in line: continue
        last = m.group(2)
        if last == "Logged On":
            last_on = datetime.datetime.strptime(m.group(1), "%Y-%m-%d %H:%M:%S")
    return last_on, last


def games_running():
    """Any test game (its process, or a broker unit that is still starting one)."""
    out = subprocess.run(["ps", "-eo", "args"], capture_output=True).stdout.splitlines()
    if any(GAME.match(line) for line in out): return True
    units = subprocess.run(["systemctl", "--user", "list-units", "tld-job-game-*", "--state=active,activating", "--no-legend", "--plain"],
                           capture_output=True, text=True).stdout.strip()
    return bool(units)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--client", nargs=2, action="append", metavar=("UNIT", "STEAM_DIR"), required=True)
    ap.add_argument("--after", type=int, default=300)
    ap.add_argument("--pause", type=int, default=1800)
    ap.add_argument("--log", default=os.path.expanduser("~/bench/steamwatch.log"))
    ap.add_argument("--dry-run", action="store_true")
    a = ap.parse_args()
    now = datetime.datetime.now()
    log = pathlib.Path(a.log); log.parent.mkdir(parents=True, exist_ok=True)
    stamps = log.parent / ".steamwatch-restarts"

    def note(msg):
        with log.open("a") as f: f.write(f"{now:%Y-%m-%d %H:%M:%S} {msg}\n")
        print(msg)

    last_restart = {}
    try:
        for line in stamps.read_text().splitlines():
            unit, _, t = line.partition(" "); last_restart[unit] = float(t)
    except (OSError, ValueError):
        pass
    for unit, steam in a.client:
        active = subprocess.run(["systemctl", "--user", "is-active", unit], capture_output=True, text=True).stdout.strip()
        last_on, last = last_states(pathlib.Path(os.path.expanduser(steam)) / "logs/connection_log.txt")
        if active != "active" or last_on is None or last == "Logged On":
            continue                       # stopped on purpose, never signed in, or signed in now
        off_for = (now - last_on).total_seconds()
        if off_for < a.after:
            continue
        if now.timestamp() - last_restart.get(unit, 0) < a.pause:
            continue                       # restarted lately: give it time, never a loop
        if pathlib.Path("~/QUIET-WINDOW").expanduser().exists():
            note(f"{unit}: off for {off_for:.0f}s, but a quiet window is open: waiting"); continue
        if games_running():
            note(f"{unit}: off for {off_for:.0f}s, but a test game is running: waiting"); continue
        note(f"{unit}: off Steam's servers for {off_for:.0f}s (last state {last}), no test game running: " + ("would restart (dry run)" if a.dry_run else "restarting"))
        if not a.dry_run:
            subprocess.run(["systemctl", "--user", "restart", unit])
            last_restart[unit] = now.timestamp()
            stamps.write_text("".join(f"{u} {t}\n" for u, t in last_restart.items()))


if __name__ == "__main__":
    sys.exit(main())
