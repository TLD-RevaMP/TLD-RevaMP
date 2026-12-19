#!/usr/bin/env python3
"""One two-player round for the release triage's MP issues (host = this machine's game, joiner = the second; TLD_SECOND_LOCAL=1
runs both here). The host's Car01 and the IFA trailer (Bus02UtanfutoFull) 0.7 m short of its tow ball.
  A  #12/#28  the joiner hitches the host's trailer to the host's car by hand (pick up the drawbar, press attach): hitched on
              both; the car not flung (`jolt watch` on the host), the joiner's body not jolted (`mount deathwatch`)
  B  #15      the joiner unhitches it the player's way (the dismount press, `mount playerunhitch`): off on both
  C  #27      hitched again, the joiner drives the car: the trailer changes owner with it (on both), follows it, stays hitched
  D  #28      the host unhitches the trailer from the joiner's car the player's way: off on both
  E  #23      the host drives, the joiner rides in a passenger seat and takes an item out of its inventory: the car's largest
              one-step speed change with and without the take-out
  F  #21      the joiner alone by 30 objects the host left 400 m behind: what the joiner owns and sends afterwards
  G  snowballs (the probe's retry): the host makes one from snow, the joiner must see it; the joiner a snow wall, the host
  H  #12's throw, A/B (not in the default run): the joiner hitches by hand with Entities.HitchPlayerGentle off and on
  tools/mpround.py [--only A,B,...]"""
import sys, time, math, json, pathlib
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import game, mplib
from roadkit import clear_road, car_ready, until

ONLY = set(sys.argv[sys.argv.index("--only") + 1].split(",")) if "--only" in sys.argv else set("ABCDEFG")   # H: #12's throw A/B
WAIT = 8.0
VERDICTS = []
def verdict(name, ok, detail=""):
    VERDICTS.append((name, bool(ok), detail)); print(f"{'PASS' if ok else 'FAIL'}  {name}  {detail}", flush=True)

def ents(s): return {e["net"]: e for e in s("mp entities")["entities"]}
def roots(s): return {n for n, e in ents(s).items() if e["part"] < 0}
def hs(s, tr):
    try: return s(f"mount hitchstate {tr}")
    except Exception as e: return {"error": str(e)[:120]}
def both(sides, tr, fn, wait=WAIT):
    t0 = time.monotonic(); st = {}
    while time.monotonic() - t0 < wait:
        st = {k: hs(s, tr) for k, s in sides.items()}
        if all(fn(v) for v in st.values()): return True, st, time.monotonic() - t0
        time.sleep(0.5)
    return False, st, time.monotonic() - t0

def spawn_trailer(s, ifa, x, z, yaw):
    before = roots(s)
    for k in range(10):
        try: s(f"spawncarg {ifa} 0 {x} {z} {yaw}"); break
        except RuntimeError as e:
            if "no ground" not in str(e) or k == 9: raise
            s(f"tpground {x + 4} {z}"); time.sleep(3)
    until(lambda: roots(s) - before, 15); time.sleep(2)
    es = ents(s); new = [es[n] for n in roots(s) - before]
    return min(new, key=lambda e: math.dist((e["pos"][0], e["pos"][2]), (x, z)))["net"] if new else None

def pick_and_attach(side, tr, tag):
    side(f"mount pickgrip {tr} side"); time.sleep(1.5)   # beside the drawbar: `stand` is inside the car when the drawbar is short of the ball
    print(f"  [{tag}] picks up the drawbar:", side(f"mount pickgrip {tr}"), flush=True); time.sleep(1.5)
    print(f"  [{tag}] presses attach:", side("mount playermount 3"), flush=True)


def main():
    L = None
    try:
        game.launch()
        L = mplib.Agent()
        h = mplib.seeded_both(L)
        if not mplib.join_both(h, L, tries=2, wait=60): print("NOT JOINED", flush=True); return 1
        for s in (h, L): s("set kaposztaleves.s.settings.god True"); s("set TLDRevamp.TestSafetyTools.BlockAutoSave True")
        sides = {"host": h, "joiner": L}
        jid = next(p["id"] for p in h("mp players")["players"])
        ifa = next(i for i, n in h("itemids Bus02UtanfutoFull")["items"] if n.lower() == "bus02utanfutofull")
        rp = h("roadpoint"); F0 = (math.sin(math.radians(rp["yaw"])), math.cos(math.radians(rp["yaw"])))
        r0 = clear_road(h, rp["gx"], rp["gz"], F0[0], F0[1]); yaw = r0["yaw"]
        F = (math.sin(math.radians(yaw)), math.cos(math.radians(yaw))); R = (math.cos(math.radians(yaw)), -math.sin(math.radians(yaw)))
        x, z = r0["gx"] + R[0] * 1.8, r0["gz"] + R[1] * 1.8
        if not car_ready(h, x, z, yaw, "host"): print("HOST NOT IN ITS CAR", flush=True); return 1
        h("driveout"); time.sleep(2)
        pos = h("mp players")["me"]
        car = min((e for e in ents(h).values() if e["part"] < 0 and e["car"] and not e["proxy"]), key=lambda e: math.dist(e["pos"], pos))["net"]
        probe = spawn_trailer(h, ifa, x + R[0] * 15, z + R[1] * 15, yaw)
        gp = h(f"mount gap {car} {probe}"); ahead, ball = gp["ahead"], gp["ball"]
        h(f"deleteshare {probe}"); time.sleep(1)
        tr = spawn_trailer(h, ifa, ball[0] - F[0] * (ahead + 0.7), ball[2] - F[1] * (ahead + 0.7), yaw)
        print(f"car {car}, trailer {tr}, joiner id {jid}, gap {h(f'mount gap {car} {tr}')}", flush=True)
        stand_j = lambda: L(f"tpground {ball[0] - F[0] * 2 + R[0] * 1.5} {ball[2] - F[1] * 2 + R[1] * 1.5}")
        stand_h = lambda: h(f"tpground {ball[0] + R[0] * 6} {ball[2] + R[1] * 6}")
        stand_j(); time.sleep(4); stand_h(); time.sleep(2)

        if "H" in ONLY:
            # H: #12's throw, A/B: the joiner hitches by hand with Entities.HitchPlayerGentle off and on, twice each; what its
            # own body did and what it was inside at each fast frame (`mount deathwatch`, touching = the player's overlaps)
            rows = []
            for k, gentle in enumerate((False, True, False, True)):
                for s in (h, L): s(f"set TLDRevamp.Net.Entities.HitchPlayerGentle {gentle}")
                # beside the drawbar, off the car, facing it (`mount pickgrip stand` puts the player 0.8 m past the drawbar toward the
                # car: inside its rear bumper when the drawbar is 0.7 m short of the ball, and the game pushed it out at
                # 10 m/s: the run-1 "throw"); settled before the watch starts, so only the hitch itself is measured
                L(f"mount pickgrip {tr} side"); time.sleep(3)
                L("mount deathwatch reset")
                print(f"  [H{k + 1}] picks up the drawbar:", L(f"mount pickgrip {tr}"), flush=True); time.sleep(1.5)
                print(f"  [H{k + 1}] presses attach:", L("mount playermount 3"), flush=True)
                ok, st, t = both(sides, tr, lambda v: v.get("attached") and v.get("car") == car)
                time.sleep(3); dw = L("mount deathwatch")
                rows.append((gentle, ok, dw.get("vMax"), dw.get("dvMax")))
                print(f"  H{k + 1} gentle {gentle}: hitched {ok} in {t:.1f} s; joiner's body top {dw.get('vMax')} m/s, largest change {dw.get('dvMax')} m/s, "
                      f"deadly frames {dw.get('deadlyFrames')}; gentled {L('get TLDRevamp.Net.Entities.HitchPlayerGentled')['value']}", flush=True)
                print(f"     push: {dw.get('push')}", flush=True)
                if ok:
                    L(f"mount playerunhitch {tr}"); both(sides, tr, lambda v: not v.get("attached")); time.sleep(2)
            for s in (h, L): s("set TLDRevamp.Net.Entities.HitchPlayerGentle True")
            off = [r for r in rows if not r[0] and r[1]]; on = [r for r in rows if r[0] and r[1]]
            verdict("H #12 WITH THE GENTLE PLAYER THE HITCH DOESN'T THROW THE JOINER (top < 4 m/s in every hitch with it on)",
                    on and all((r[2] or 99) < 4 for r in on), f"on {[(r[2], r[3]) for r in on]}, off {[(r[2], r[3]) for r in off]}")

        if ONLY & set("ABCD"):
            # A: the joiner hitches the host's trailer to the host's car
            L("mount deathwatch reset")
            w = h("jolt watch 12"); print("  host watches:", w, flush=True)
            pick_and_attach(L, tr, "A")
            ok, st, t = both(sides, tr, lambda v: v.get("attached") and v.get("car") == car)
            time.sleep(max(0.0, 12.5 - t)); jr = h("jolt result"); dw = L("mount deathwatch")
            print(f"  A after {t:.1f} s: {json.dumps(st)}", flush=True)
            print(f"  A host car {jr}; joiner's body {dw}", flush=True)
            verdict("A #12/#28 THE JOINER HITCHES THE HOST'S TRAILER (both see it)", ok, f"{t:.1f} s")
            verdict("A #12 NO FLING (car top < 15 km/h, joiner's largest body change < 5 m/s)",
                    jr.get("topKmh", 99) < 15 and dw.get("dvMax", dw.get("DeathDvMax", 0)) < 5, f"car {jr.get('topKmh')} km/h step {jr.get('topStepKmh')}, body {dw.get('dvMax', dw)}")
            # B: the joiner unhitches it the player's way
            if ok:
                print("  B joiner's dismount press:", L(f"mount playerunhitch {tr}"), flush=True)
                okB, st, t = both(sides, tr, lambda v: not v.get("attached"))
                print(f"  B after {t:.1f} s: {json.dumps(st)}", flush=True)
                verdict("B #15 THE JOINER UNHITCHES THE HOST'S TRAILER (both see it off)", okB, f"{t:.1f} s")
            # C: hitched again, the joiner takes the car over by driving it: the trailer follows its owner
            stand_j(); time.sleep(3)
            pick_and_attach(L, tr, "C")
            okC0, st, _ = both(sides, tr, lambda v: v.get("attached") and v.get("car") == car)
            print("  C hitched:", okC0, json.dumps(st), flush=True)
            cp = ents(h)[car]["pos"]
            for _ in range(4):
                r = L("drivein")
                if r.get("stepped"): time.sleep(2); continue
                break
            time.sleep(2)
            okC, st, t = both(sides, tr, lambda v: v.get("owner") == jid and v.get("attached") and v.get("car") == car, 12)
            print(f"  C owners after {t:.1f} s: {json.dumps(st)}", flush=True)
            verdict("C #27 THE TRAILER CHANGES OWNER WITH ITS CAR (joiner drives)", okC0 and okC, f"{t:.1f} s")
            L("fuelup"); L("autodrive on 15"); time.sleep(6); L("autodrive off"); L("brakecar"); L("handbrake on"); time.sleep(3)
            eh = ents(h); dist = math.dist(eh[car]["pos"], eh[tr]["pos"]); moved = math.dist(eh[car]["pos"], cp)
            st = {k: hs(s, tr) for k, s in sides.items()}
            print(f"  C after the drive: car moved {moved:.1f} m, trailer {dist:.1f} m from the car on the host's view; {json.dumps(st)}", flush=True)
            verdict("C #27 IT FOLLOWS THE JOINER'S CAR, HITCHED ON BOTH", all(v.get("attached") for v in st.values()) and dist < 9, f"moved {moved:.1f} m, gap {dist:.1f} m")
            L("driveout"); time.sleep(2)
            # D: the host unhitches it from the joiner's car the player's way
            cp = ents(h)[car]["pos"]
            h(f"tpground {cp[0] + R[0] * 2} {cp[2] + R[1] * 2}"); time.sleep(3)
            print("  D host's dismount press:", h(f"mount playerunhitch {tr}"), flush=True)
            okD, st, t = both(sides, tr, lambda v: not v.get("attached"))
            print(f"  D after {t:.1f} s: {json.dumps(st)}", flush=True)
            verdict("D #28 THE HOST UNHITCHES THE JOINER'S TRAILER (both see it off)", okD, f"{t:.1f} s")

        if "E" in ONLY:
            # E: the host drives, the joiner rides along and takes an item out of its inventory
            cp = ents(h)[car]["pos"]
            h(f"tpground {cp[0] - R[0] * 3} {cp[2] - R[1] * 3}"); L(f"tpground {cp[0] + R[0] * 3} {cp[2] + R[1] * 3}"); time.sleep(3)
            before = set(ents(h))
            print("  E item:", h("devspawn 320"), flush=True)
            until(lambda: any(n not in before and not e["car"] for n, e in ents(h).items()), 15)
            item = next(n for n, e in ents(h).items() if n not in before and not e["car"])
            until(lambda: item in ents(L), 20); time.sleep(1)
            print("  E joiner picks it up:", L(f"mp pickupnet {item}"), flush=True); time.sleep(2)
            n_inv = int(L("get mainscript.s.player.inventory.Count")["value"]); s0 = int(L("get mainscript.s.player.selectedInv")["value"])
            s1 = (s0 + 1) % n_inv
            L(f"call mainscript.s.player.InvSwitchTo {s1} False"); time.sleep(2)
            for _ in range(4):
                r = h("drivein")
                if r.get("stepped"): time.sleep(2); continue
                break
            time.sleep(2)
            print("  E joiner sits:", L(f"sitseat 1 net={car}"), flush=True); time.sleep(3)
            h("fuelup"); h("autodrive on 40"); time.sleep(10)
            h("jolt watch 5"); time.sleep(5.5); base = h("jolt result")
            h("jolt watch 5"); time.sleep(0.5)
            print("  E joiner takes it out:", L(f"call mainscript.s.player.InvSwitchTo {s0} False"), flush=True)
            time.sleep(5); took = h("jolt result")
            h("autodrive off"); h("brakecar"); time.sleep(2)
            print(f"  E driving alone {base}; with the take-out {took}", flush=True)
            verdict("E #23 TAKING AN ITEM OUT DOESN'T SHOVE THE DRIVER'S CAR (largest step within 3 km/h of driving alone)",
                    took.get("state") == "done" and took.get("topStepKmh", 99) <= base.get("topStepKmh", 0) + 3,
                    f"step {took.get('topStepKmh')} vs {base.get('topStepKmh')} km/h at {base.get('topKmh')} km/h")
            for s in (L, h):
                try: s("driveout")
                except Exception: pass
            time.sleep(2)

        if "F" in ONLY:
            # F: objects the host leaves behind go to the joiner (hand-off); afterwards they should be silent
            g0 = h("gpos")
            up = [float(v) for v in str(h("get mainscript.s.player.transform.position")["value"]).strip("()").split(",")]
            ux, uz = up[0] + R[0] * 30, up[2] + R[1] * 30
            gy = h(f"ground {ux:.1f} {uz:.1f}")
            print("  F pile:", h(f"spawnpile 320 30 {ux:.1f} {(gy['y'] if gy.get('hit') else up[1]) + 1.0:.1f} {uz:.1f} 6 1.2 0.6 7"), flush=True)
            time.sleep(8)
            L(f"tpground {g0['gx'] + R[0] * 30} {g0['gz'] + R[1] * 30}"); time.sleep(4)
            h(f"tpground {g0['gx'] - R[0] * 400} {g0['gz'] - R[1] * 400}"); time.sleep(15)
            owned = sum(1 for e in ents(L).values() if e["owner"] == jid)
            L("net meter reset"); h("net meter reset"); time.sleep(20)
            m = L("net meter"); mh = h("net meter")
            top = sorted(m.get("types", []), key=lambda t: -t["outBytes"])[:4]
            print(f"  F joiner owns {owned}; joiner sends {m.get('outBytesPerSec')} B/s, receives {m.get('inBytesPerSec')} B/s; host sends {mh.get('outBytesPerSec')} B/s; "
                  f"handoffs {h('get TLDRevamp.Net.Entities.Handoffs')['value']}; top out {[(t['name'], t['outBytes']) for t in top]}", flush=True)
            verdict("F #21 THE JOINER'S UPLOAD WITH THE HANDED-OFF OBJECTS (< 5 KB/s, standing still)", float(m.get("outBytesPerSec", 1e9)) < 5000,
                    f"{m.get('outBytesPerSec')} B/s, owns {owned}")
            h(f"tpground {g0['gx']} {g0['gz']}"); time.sleep(4)

        if "G" in ONLY:
            import takeover2p
            verdict("G SNOWBALL AND SNOW WALL SEEN BY THE OTHER PLAYER", takeover2p.snow(h, L))
        for s in (h, L):
            er = s("errors"); print("  errors:", er.get("errors"), er.get("exceptions"), (er.get("kinds") or [])[:3], flush=True)
        for s in (L, h): s("mp stop")
    finally:
        try:
            if L: L.close()
        except Exception as e: print("close:", e)
        import subprocess, tldenv
        subprocess.run([sys.executable, str(pathlib.Path(__file__).resolve().parent / "game.py"), "quit"], env=tldenv.second_env(tldenv.SECOND))
        try: game.quit_game()
        except BaseException as e: print("quit host:", e)
    print("RESULT:", json.dumps(VERDICTS), flush=True)
    return 0


if __name__ == "__main__":
    sys.exit(main())
