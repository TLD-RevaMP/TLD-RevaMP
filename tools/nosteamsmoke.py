#!/usr/bin/env python3
"""A single-player game with NO Steam client at all: the game runs in a network and /dev/shm namespace (tools/steamns.sh)
in which no Steam client runs and whose Steam folder holds no login, so it cannot reach, wake or sign in any account (no
presence, no session). For tests that need a world but no Steam, while the accounts of the machine's Steam clients are in
use elsewhere. Run it ON the machine the game runs on:

  TLD_DESKTOP=none tools/nosteamsmoke.py --dir GAME --compat PREFIX --port 27210 --ns '$XDG_RUNTIME_DIR/tld-steam0' [--keep|--quit]

A  the game starts, its bridge answers, and Steamworks is not initialised (no account was reachable)
B  it loads a new world and the player is in it
C  neither the game's log nor `errors` shows an error beyond the missing Steam client's own
The namespace is set up once like the second Steam client's (tools/README.md) but with NO client service in it. The port must
be one the namespace forwards in (its `ports` file). This does not test anything that needs Steam (joins, invites)."""
import os, sys, time, pathlib
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import game

def arg(n, d=None):
    return sys.argv[sys.argv.index(n) + 1] if n in sys.argv else d

GAME, COMPAT, PORT = arg("--dir"), arg("--compat"), arg("--port")
NS = os.path.expandvars(arg("--ns", "") or "")
if not (GAME and COMPAT and PORT and NS): sys.exit("needs --dir, --compat, --port and --ns (see the docstring)")
GAME, COMPAT, PORT = os.path.expanduser(GAME), os.path.expanduser(COMPAT), int(PORT)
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

def stop():
    try: game.kill_prefix(COMPAT, game_dir=GAME, port=PORT, steam_ns=NS)
    except Exception as e: print(f"  quit: {e}", flush=True)

if "--quit" in sys.argv:
    stop(); sys.exit(0)

import testdisplay
from bench import Bridge
B = None
try:
    game.start(cmd=game.prefix_launch_cmd(["-tldbridge", str(PORT)], COMPAT, GAME, PORT, NS))
    def connect():
        b = Bridge(port=PORT, game_dir=GAME, compat=COMPAT, steam_ns=NS)
        testdisplay.configure(b, "desktop"); testdisplay.check(testdisplay.verify(b, "desktop"), "desktop")
        return b
    B = until(connect, 240, 3)
    if not B: sys.exit("the game's bridge never answered")
    B("bg on"); B("set UnityEngine.QualitySettings.vSyncCount 0")
    print("  ping:", B("ping"), flush=True)
    # no Steam client: Steamworks never initialises, so `net me` fails with that very message (an account would answer)
    try:
        me = B("net me"); print("  net me:", me, flush=True)
        verdict("A game up, no Steam account online", me.get("online") in (False, None) and str(me.get("steamId", "0")) in ("0", "None", ""), f"steamId {me.get('steamId')}, online {me.get('online')}")
    except RuntimeError as e:
        verdict("A game up, Steamworks not initialised (no account reached)", "Steamworks is not initialized" in str(e), str(e).splitlines()[0][:100])
    B("set TLDRevamp.TestSafetyTools.BlockAutoSave True")
    B(f"set DataFromMenuScript.s.seed {SEED}"); B("call menuhandler.s.PressedStart")
    in_world = until(lambda: B("get DataFromMenuScript.s.mainmenu")["value"] is False and B("get mainscript.s.player")["value"] is not None, 240, 2)
    verdict("B new world loaded, player in it", in_world)
    if in_world:
        time.sleep(10)
        er = B("errors"); print("  errors:", er, flush=True)
        verdict("C no errors in the world", er.get("errors") == 0 and er.get("exceptions") == 0, f"errors {er.get('errors')}, exceptions {er.get('exceptions')}")
finally:
    if "--keep" not in sys.argv:
        time.sleep(2); stop()
print("\nSUMMARY"); [print(f"  {'PASS' if ok else 'FAIL'}  {n}") for n, ok in VERDICTS]
failed = [n for n, ok in VERDICTS if not ok]
print("NOSTEAM:", "PASS" if VERDICTS and not failed else "FAIL - " + "; ".join(failed or ["nothing ran"]))
sys.exit(1 if failed or not VERDICTS else 0)
