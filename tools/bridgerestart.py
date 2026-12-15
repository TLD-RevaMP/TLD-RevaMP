#!/usr/bin/env python3
"""How soon the debug bridge answers after the game's restart (menuhandler.PressedRestart), N times in one game.

Each restart is timed with two connections: one asks `alive` every 0.1 s (answered off the main thread: the Runner's
Update count, so it tells whether frames run at all), the other sends `ping` again and again (answered on the main
thread, from Runner.Update's bridge pump). Per restart it reports:
  frozen   the longest time no frame ran (Update count still): the game's own scene load, nothing the bridge can answer in
  silent   the longest time frames ran but no ping came back: the bridge's own stall (what this tool exists to catch)
  answer   the time from the restart to the first ping answered once the new scene runs (frames advance, ping answers)
Fails when a restart's silent exceeds --max-silent (default 1 s). Faults the Runner logged in the window are listed.
Last, the Runner is disabled for 3 s (bridge `runnerpause 3`): the developer runner must answer within the same second.
One game, own copy (bench rules):
  env TLD_DIR=<copy>/game TLD_TEST_COMPAT=<copy>/compat TLD_BRIDGE_PORT=<port> tools/bridgerestart.py [--n 10] [--max-silent 1] [--keep]"""
import sys, time, pathlib, os, socket, json, threading
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import game, tldenv
from bench import Bridge

N = int(sys.argv[sys.argv.index("--n") + 1]) if "--n" in sys.argv else 10
MAX_SILENT = float(sys.argv[sys.argv.index("--max-silent") + 1]) if "--max-silent" in sys.argv else 1.0
PORT = int(os.environ["TLD_BRIDGE_PORT"])
LOG = tldenv.GAME_DIR / "BepInEx/LogOutput.log"


def ask(sock_file, cmd):
    sock_file.write(cmd + "\n"); sock_file.flush()
    line = sock_file.readline()
    return json.loads(line) if line else None


class Watch:
    """Samples alive (frames) and ping (main-thread answers) on their own connections until stopped."""
    def __init__(self):
        self.frames = []   # (t, updates)
        self.pings = []    # (sent, answered or None)
        self.stop = False
        self.a = socket.create_connection(("127.0.0.1", PORT), timeout=40).makefile("rw", encoding="utf-8", newline="\n")
        self.p = socket.create_connection(("127.0.0.1", PORT), timeout=40).makefile("rw", encoding="utf-8", newline="\n")
        self.threads = [threading.Thread(target=self.frames_loop, daemon=True), threading.Thread(target=self.ping_loop, daemon=True)]
        for t in self.threads: t.start()

    def frames_loop(self):
        while not self.stop:
            try:
                r = ask(self.a, "alive")
                self.frames.append((time.monotonic(), r["updates"]))
            except Exception:
                self.frames.append((time.monotonic(), None))
            time.sleep(0.1)

    def ping_loop(self):
        while not self.stop:
            sent = time.monotonic()
            try:
                r = ask(self.p, "ping")
                self.pings.append((sent, time.monotonic() if r and r.get("ok") else None))
            except Exception:
                self.pings.append((sent, None))
            time.sleep(0.05)

    def close(self):
        self.stop = True
        for t in self.threads: t.join(45)


def analyse(w, t0):
    # frozen: the longest stretch with no new Update
    frozen, last_t, last_u = 0.0, t0, None
    for t, u in w.frames:
        if u is None: continue
        if last_u is not None and u == last_u: frozen = max(frozen, t - last_t)
        else: last_t, last_u = t, u
    # silent: the longest wait for a ping whose whole wait had frames running (Update advanced during it, at least
    # 10 frames in total, so a ping held up by one long load frame doesn't count)
    def frames_between(a, b):
        us = [u for t, u in w.frames if u is not None and a <= t <= b]
        return (max(us) - min(us)) if len(us) >= 2 else 0
    silent, worst = 0.0, None
    for sent, got in w.pings:
        end = got if got is not None else w.frames[-1][0]
        if frames_between(sent, end) >= 10 and end - sent > silent:
            silent, worst = end - sent, (sent - t0, end - t0)
    # answer: first ping answered after frames ran again following the freeze
    answer = None
    for sent, got in w.pings:
        if got is not None and sent > t0 + 0.5:
            answer = got - t0; break
    return frozen, silent, worst, answer


def log_size():
    try: return LOG.stat().st_size
    except OSError: return 0


def log_since(pos):
    try:
        with open(LOG, "rb") as f:
            f.seek(pos); text = f.read().decode("utf-8", "replace")
    except OSError:
        return []
    keys = ("Runner disabled", "Runner destroyed", "Runner enabled again", "Runner not ticking", "manager object", "Developer runner")
    return [l.strip() for l in text.splitlines() if any(k in l for k in keys) or ("[Error" in l and "Runner " in l)]


def main():
    keep = "--keep" in sys.argv
    game.launch()
    rows = []
    try:
        game.newgame()
        b = Bridge()
        for i in range(N):
            b("set TLDRevamp.TestSafetyTools.BlockAutoSave True")
            pos = log_size()
            w = Watch()
            time.sleep(0.5)
            t0 = time.monotonic()
            b("call menuhandler.s.PressedRestart")
            # the world is back: the player in it and the bridge answering (the same as game.wait_world asks)
            deadline = t0 + 120
            while time.monotonic() < deadline:
                try:
                    if b("get mainscript.s.player")["value"] is not None and b("get DataFromMenuScript.s.mainmenu")["value"] is False and time.monotonic() - t0 > 5:
                        break
                except Exception:
                    pass
                time.sleep(0.5)
            time.sleep(5)   # a while in the new world: a stall right after the load still counts
            w.close()
            frozen, silent, worst, answer = analyse(w, t0)
            faults = log_since(pos)
            rows.append((i + 1, frozen, silent, worst, answer, faults))
            print(f"restart {i + 1:2}: frozen {frozen:5.1f} s  silent {silent:5.1f} s{'' if not worst else f' (at {worst[0]:.1f}-{worst[1]:.1f} s)'}  "
                  f"first answer {answer if answer is None else round(answer, 1)} s" + (f"  log: {faults[:3]}" if faults else ""), flush=True)
            b = Bridge()   # a fresh connection, as the tools make after a load
        # the Runner off for 3 s (what "Runner disabled" in a log means): frames run, the Runner doesn't tick, and the
        # developer runner must take the bridge's commands after half a second
        pos = log_size()
        w = Watch()
        time.sleep(0.5)
        t0 = time.monotonic()
        b("runnerpause 3")
        time.sleep(4.5)
        w.close()
        waits = [(got if got is not None else time.monotonic()) - sent for sent, got in w.pings if sent >= t0]
        worst = max(waits) if waits else 99
        logged = log_since(pos)
        stand_in = any("developer runner answers the bridge" in l for l in logged)
        again = any("Runner enabled again" in l for l in logged)
        print(f"runner off 3 s: longest ping wait {worst:.2f} s, stand-in logged {stand_in}, enable logged {again}", flush=True)
        rows.append(("runner-off", 0, worst if worst > 1.0 or not stand_in or not again else 0.0, None, None, logged))
    finally:
        if not keep:
            game.quit_game()
    bad = [r for r in rows if r[2] > MAX_SILENT]
    print(f"\n{len(rows) - len(bad)}/{len(rows)} (restarts + the Runner off): the bridge answered whenever frames ran (silent <= {MAX_SILENT} s)" +
          ("" if not bad else f"; FAILED: restarts {[r[0] for r in bad]}"))
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
