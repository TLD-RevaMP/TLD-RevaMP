#!/usr/bin/env python3
"""A joiner's mod objects shared at join (ModSessionGate): two games on one Steam client, joined by address.

Both games load a test mod (Dev bridge `modshare`, Diagnostics/ModShareLab.cs) that shares one object at once ("-early",
local until the session starts) and one in MpApi.SessionStarted ("-start"), the way a mod publishes something when
its player joins. A hosts (TestSameAccount), B joins 127.0.0.1:27070. Each round, with B's
TLDRevamp.Net.ModObjects.StartAfterReady set as given: B's objects must get ids and appear as copies on A, and A's on B.
Rounds (default "False,True"): False reproduces the loss (B's session starts before its Ready reaches A).
  env MS_A=<copy dir> MS_B=<copy dir> MS_A_PORT MS_B_PORT [MS_NS=$XDG_RUNTIME_DIR/tld-steam2]
  tools/modshare2p.py [--rounds False,True]
The launch guard must know client 2's wider port list (27220-27239): use a tools tree whose testlaunch.py reads its comma list."""
import os, sys, time, json, pathlib
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import game
from bench import Bridge

NS = os.path.expandvars(os.environ.get("MS_NS", "$XDG_RUNTIME_DIR/tld-steam2"))
A = dict(game=os.path.join(os.environ["MS_A"], "game"), compat=os.path.join(os.environ["MS_A"], "prefix"), port=int(os.environ["MS_A_PORT"]))
B = dict(game=os.path.join(os.environ["MS_B"], "game"), compat=os.path.join(os.environ["MS_B"], "prefix"), port=int(os.environ["MS_B_PORT"]))
ROUNDS = [r == "True" for r in (sys.argv[sys.argv.index("--rounds") + 1] if "--rounds" in sys.argv else "False,True").split(",")]


def until(fn, timeout, step=1.0):
    t = time.time()
    while time.time() - t < timeout:
        try:
            r = fn()
            if r: return r
        except Exception:
            pass
        time.sleep(step)
    return None


def start(c):
    game.start(cmd=game.prefix_launch_cmd(["-tldbridge", str(c["port"])], c["compat"], c["game"], c["port"], NS))
    b = Bridge(port=c["port"], game_dir=c["game"], compat=c["compat"], steam_ns=NS)
    if not until(lambda: "error" not in b("mp status"), 240, 2): sys.exit("a game's bridge never answered (port %d)" % c["port"])
    return b


def stop(c):
    try: game.kill_prefix(c["compat"], game_dir=c["game"], port=c["port"], steam_ns=NS)
    except BaseException as e: print("stop:", e, flush=True)


def names(lst): return {o["name"]: o for o in lst}


def main():
    results = []
    try:
        HA = start(A); HB = start(B)
        HA(f"set DataFromMenuScript.s.seed {game.DEFAULT_SEED}"); HA("call menuhandler.s.PressedStart")
        if not until(lambda: HA("get DataFromMenuScript.s.mainmenu")["value"] is False and HA("get mainscript.s.player")["value"] is not None, 240, 2):
            sys.exit("A: no world")
        HA("set TLDRevamp.TestSafetyTools.BlockAutoSave True")
        print("A arms:", HA("modshare arm A"), flush=True)
        HA("set TLDRevamp.Net.SessionTools.TestSameAccount True")
        print("A hosts:", HA("mp host 27070"), flush=True)
        time.sleep(3)
        for k, on in enumerate(ROUNDS):
            tag = f"B{k + 1}"
            HB(f"set TLDRevamp.Net.ModObjects.StartAfterReady {on}")
            print(f"\nround {k + 1}: B's StartAfterReady {on}; B arms:", HB(f"modshare arm {tag}"), flush=True)
            joined = False
            for attempt in range(2):
                print("  B joins:", HB("mp join 127.0.0.1:27070"), flush=True)
                if until(lambda: (HB("mp status").get("client") or {}).get("ready"), 200, 2): joined = True; break
                HB("mp stop"); time.sleep(5)
            if not joined: print("  NOT JOINED", flush=True); results.append((on, False, "not joined")); continue
            time.sleep(20)   # the shares, their ids and copies (a share is one round trip)
            sa, sb = HA("modshare status"), HB("modshare status")
            print("  A:", json.dumps(sa), flush=True)
            print("  B:", json.dumps(sb), flush=True)
            mineB, copiesA = names(sb.get("mine", [])), names(sa.get("copies", []))
            start_b = mineB.get(f"{tag}-start", {})
            ok_id = start_b.get("id", 0) != 0
            ok_copy = f"{tag}-start" in copiesA and copiesA[f"{tag}-start"]["id"] == start_b.get("id")
            ok_early = f"{tag}-early" in copiesA
            ok_a = "A-start" in names(sb.get("copies", []))
            ok = ok_id and ok_copy and ok_early and ok_a
            detail = (f"B started {sb.get('startedAfterS')} s after arming, its Ready gone by then: {sb.get('readyAtStart')}; "
                      f"{tag}-start id {start_b.get('id')} on B, on A {'yes' if ok_copy else 'NO'}; {tag}-early on A {'yes' if ok_early else 'NO'}; "
                      f"A-start on B {'yes' if ok_a else 'NO'}")
            print(f"  {'PASS' if ok else 'FAIL'} StartAfterReady {on}: {detail}", flush=True)
            results.append((on, ok, detail))
            HB("mp stop"); time.sleep(8)
    finally:
        stop(B); stop(A)
    print("\nSUMMARY")
    for on, ok, detail in results: print(f"  StartAfterReady {on}: {'PASS' if ok else 'FAIL'}  {detail}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
