#!/usr/bin/env python3
"""Two accounts on one machine: game A on the user's own Steam client, game B on the second Steam client (tools/steamns.sh),
a join by Steam ID through Steam's own networking (SteamNetworkingSockets), both in the host's world. Run it ON the machine
the games run on, as the user whose two clients are signed in (tools/README.md, "A second Steam client for the same Linux
user"); both games are plain local copies, no second machine and no ssh.

  TLD_DESKTOP=none tools/steam2smoke.py --a-dir GAME --a-compat PREFIX --a-port 27301 \\
      --b-dir GAME --b-compat PREFIX --b-port 27201 --b-ns '$XDG_RUNTIME_DIR/tld-steam2' [--keep]

A  both games are signed in to different Steam IDs and online
B  the host (A) is in a world and the joiner (B) joined it by the host's Steam ID
C  the joiner is in the host's world, the host lists it, and neither game logged an error
The second copy's bridge port must be one its namespace forwards in (27200-27209 and 27220-27239 by default). --keep leaves both games
running (quit them with the same arguments and --quit)."""
import os, sys, time, pathlib
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import game, tldenv

def arg(n, d=None):
    return sys.argv[sys.argv.index(n) + 1] if n in sys.argv else d

SIDES = {}
for k in "ab":
    d, c, p = arg(f"--{k}-dir"), arg(f"--{k}-compat"), arg(f"--{k}-port")
    if not (d and c and p): sys.exit(f"needs --{k}-dir, --{k}-compat and --{k}-port (see the docstring)")
    SIDES[k] = dict(game_dir=os.path.expanduser(d), compat=os.path.expanduser(c), port=int(p),
                    steam_ns=os.path.expandvars(arg(f"--{k}-ns", "") or ""))
SEED = int(arg("--seed", game.DEFAULT_SEED))
VERDICTS = []
def verdict(name, ok, detail=""):
    VERDICTS.append((name, bool(ok))); print(f"{'PASS' if ok else 'FAIL'}  {name}  {detail}", flush=True)

def until(fn, timeout, step=1.0):
    end = time.monotonic() + timeout
    while time.monotonic() < end:
        try:
            r = fn()
            if r: return r
        except Exception: pass
        time.sleep(step)
    return None

def launch(side):
    import testdisplay
    from bench import Bridge
    s = SIDES[side]
    game.start(cmd=game.prefix_launch_cmd(["-tldbridge", str(s["port"])], s["compat"], s["game_dir"], s["port"], s["steam_ns"] or None))
    def connect():
        b = Bridge(port=s["port"], game_dir=s["game_dir"], compat=s["compat"], steam_ns=s["steam_ns"] or None)
        testdisplay.configure(b, "desktop"); testdisplay.check(testdisplay.verify(b, "desktop"), "desktop")
        return b
    b = until(connect, 240, 3)
    if not b: sys.exit(f"game {side.upper()}'s bridge never answered")
    b("bg on"); b("set UnityEngine.QualitySettings.vSyncCount 0")
    return b

def stop(side):
    s = SIDES[side]
    try: game.kill_prefix(s["compat"], game_dir=s["game_dir"], port=s["port"], steam_ns=s["steam_ns"] or None)
    except Exception as e: print(f"  quit {side.upper()}: {e}", flush=True)

if "--quit" in sys.argv:
    for k in SIDES: stop(k)
    sys.exit(0)

A = B = None
try:
    A = launch("a"); print("  game A:", A("ping"), flush=True)
    B = launch("b"); print("  game B:", B("ping"), flush=True)
    me = {k: g("net me") for k, g in (("a", A), ("b", B))}
    ids = {k: str(m.get("steamId")) for k, m in me.items()}
    print("  Steam IDs:", ids, " online:", {k: m.get("online") for k, m in me.items()}, flush=True)
    verdict("A two different Steam IDs, both online", ids["a"] != ids["b"] and all(m.get("online") is not False for m in me.values()) and "0" not in ids.values())
    # the host loads a world and hosts through Steam; the joiner stays at its main menu and joins by the host's Steam ID
    A(f"set DataFromMenuScript.s.seed {SEED}"); A("call menuhandler.s.PressedStart")
    in_world = until(lambda: A("get DataFromMenuScript.s.mainmenu")["value"] is False and A("get mainscript.s.player")["value"] is not None, 240, 2)
    A("set TLDRevamp.TestSafetyTools.BlockAutoSave True")
    B("set TLDRevamp.TestSafetyTools.BlockAutoSave True")
    if in_world:
        time.sleep(10)
        A("mp host 27070")
        joined = False
        for _try in range(3):
            B(f"mp joinid {ids['a']}")
            if until(lambda: (B("mp status").get("client") or {}).get("ready"), 90, 1): joined = True; break
            print("  join try failed:", (B("mp status").get("client") or {}).get("last"), flush=True)
            B("mp stop"); A("mp stop"); time.sleep(3); A("mp host 27070")
        verdict("B host in a world, joiner joined by Steam ID", joined)
        if joined:
            in_b = until(lambda: B("get DataFromMenuScript.s.mainmenu")["value"] is False and B("get mainscript.s.player")["value"] is not None, 180, 2)
            time.sleep(5)
            players = A("mp players")["players"]
            er = [g("errors") for g in (A, B)]
            verdict("C joiner in the host's world, host lists it, no errors", in_b and len(players) >= 1 and all(e["errors"] == 0 and e["exceptions"] == 0 for e in er),
                    f"players {[p.get('id') for p in players]}, errors {[(e['errors'], e['exceptions']) for e in er]}")
    else:
        verdict("B host in a world, joiner joined by Steam ID", False, "the host never reached its world")
finally:
    for g in (B, A):
        try:
            if g: g("mp stop")
        except Exception: pass
    if "--keep" not in sys.argv:
        time.sleep(3)
        for k in ("b", "a"): stop(k)
print("\nSUMMARY"); [print(f"  {'PASS' if ok else 'FAIL'}  {n}") for n, ok in VERDICTS]
failed = [n for n, ok in VERDICTS if not ok]
print("STEAM2SMOKE:", "PASS" if VERDICTS and not failed else "FAIL - " + "; ".join(failed or ["nothing ran"]))
sys.exit(1 if failed or not VERDICTS else 0)
