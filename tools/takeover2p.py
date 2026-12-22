#!/usr/bin/env python3
"""Two players: the take-over moment (CarDepenetration + the claim path's gentle way out) and shared snowballs.

Both games joined (mplib: the host is this machine's game, the joiner the second; TLD_SECOND_LOCAL=1 runs both here).

Take-over, a 2x2 on both games' switches:
  cap     TLDRevamp.Fixes.CarDepenetration.Enabled (car bodies at 2 m/s; off = the car's value back to Unity's 10)
  gentle  TLDRevamp.Net.EntityLocks.OwnGhostDepenetration (a claimed copy inside a car leaves it at this m/s; 10 = the game's own)
Each trial: the host spawns a fresh Car06P and a player corpse sitting in its passenger seat (kept), lets it settle, then the
joiner walks up, says what of the corpse sits inside the car's colliders on its copy (`jolt inside`), starts `jolt watch` on
the car and gets in the driver's seat: the car and its contents are claimed, the car leaves kinematic. Reported: the car's
top speed, its largest one-step change (what the game's crash damage reads), how far it rose, the corpse's top speed.
Snowballs: in the nearest winter ground the host presses pickup on the snow (the game's own RayStuff, bridge `snow`): the
joiner must see the snowball, then see it fall when it is dropped; the joiner makes a snow wall: the host must see it.
  tools/takeover2p.py [--n 2] [--no-snow] [--no-takeover]"""
import sys, time, pathlib, math
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import game, mplib
from bench import vec

N = int(sys.argv[sys.argv.index("--n") + 1]) if "--n" in sys.argv else 2
CELLS = [(cap, gentle) for cap in (True, False) for gentle in (1, 10)]


def until(fn, timeout=25, step=0.5):
    t = time.time()
    while time.time() - t < timeout:
        try:
            r = fn()
            if r: return r
        except Exception:
            pass
        time.sleep(step)
    return None


def item_id(b, name, fallback):
    for k, n in b("itemids " + name).get("items", []):
        if n.lower() == name.lower(): return k
    return fallback


def ents(s, word):
    return [e for e in s("mp entities")["entities"] if word in e.get("name", "").lower()]


def set_cell(s, cap, gentle):
    s(f"set TLDRevamp.Fixes.CarDepenetration.Enabled {cap}")
    s(f"set TLDRevamp.Net.EntityLocks.OwnGhostDepenetration {gentle}")


def takeover(h, L, rows):
    g = h("gpos")
    p = vec(str(h("get mainscript.s.player.transform.position")["value"]))
    fwd = vec(str(h("get mainscript.s.player.Cam.transform.forward")["value"]))
    n = max(1e-6, math.hypot(fwd[0], fwd[2])); fx, fz = fwd[0] / n, fwd[2] / n
    # out of the start building: 80 m on along the view, both players
    h(f"tpground {g['gx'] + fx * 80:.1f} {g['gz'] + fz * 80:.1f}")
    L(f"tpground {g['gx'] + fx * 80 - fz * 4:.1f} {g['gz'] + fz * 80 + fx * 4:.1f}")
    time.sleep(10)
    car_id, corpse_id = item_id(h, "Car06P", 243), item_id(h, "gragdoll", 294)
    print(f"ids: Car06P {car_id}, corpse {corpse_id}", flush=True)
    g = h("gpos"); p = vec(str(h("get mainscript.s.player.transform.position")["value"]))
    k = 0
    for cap, gentle in CELLS:
        for i in range(N):
            k += 1
            # each trial's car 30 m further along the side line, so the nearest car is always the new one
            sx, sz = -fz * 30 * k, fx * 30 * k
            ux, uz = p[0] + fx * 8 + sx, p[2] + fz * 8 + sz
            gx, gz = g['gx'] + fx * 8 + sx, g['gz'] + fz * 8 + sz
            h(f"tpground {gx - fx * 5:.1f} {gz - fz * 5:.1f}")
            L(f"tpground {gx - fx * 5 + fz * 6:.1f} {gz - fz * 5 - fx * 6:.1f}")
            time.sleep(3)
            gy = h(f"ground {ux:.2f} {uz:.2f}")
            uy = (gy["y"] if gy.get("hit") else p[1]) + 1.2
            for s in (h, L): set_cell(s, cap, gentle)
            h(f"spawncar {car_id} 0 {ux:.2f} {uy:.2f} {uz:.2f} 90")
            time.sleep(5)
            if not cap: h("jolt depen 10")
            sp = h(f"jolt {corpse_id} seat 1 keep shared")
            time.sleep(10)   # the corpse settles on the host; its copy reaches the joiner
            if k == 1: print("corpse spawned on the host:", sp, flush=True)
            if not cap: L("jolt depen 10")
            seen = [(e["net"], e["owner"], e["proxy"]) for e in L("mp entities")["entities"] if "agdol" in e.get("name", "").lower()]
            if k == 1: print("joiner's corpse entities:", seen, flush=True)
            ins = L("jolt inside")
            w = L("jolt watch 10")
            sat = None
            for _ in range(4):
                r = L("drivein")
                if r.get("stepped"): time.sleep(2); continue
                sat = r; break
            time.sleep(11)
            res = L("jolt result")
            hres = h("jolt result")
            owner = None
            try:
                cars = [e for e in L("mp entities")["entities"] if e.get("car") and e.get("name", "").startswith("Car06")]
                owner = [(e["net"], e["owner"]) for e in cars][-3:]
            except Exception as e:
                owner = str(e)
            row = dict(cap=cap, gentle=gentle, i=i + 1, spawn=sp, joiner_inside=ins.get("inside"),
                       car_kin_before=ins.get("carKinematic"), car_depen=ins.get("carDepen"), sat=sat, res=res, owners=owner)
            rows.append(row)
            print(f"cap {'on ' if cap else 'off'} gentle {gentle:2} #{i + 1}: inside on the joiner {ins.get('inside')}, car kinematic {ins.get('carKinematic')}, depen {ins.get('carDepen')}", flush=True)
            print(f"   got in: {sat}; car top {res.get('topKmh')} km/h, step {res.get('topStepKmh')} km/h, rose {res.get('riseM')} m, "
                  f"corpse top {res.get('bodyTopKmh')} km/h ({res.get('bodies')} bodies), left kinematic after {res.get('leftKinematicAfterS')} s, "
                  f"car depen {res.get('carDepen')} -> {res.get('carDepenEnd')}; owners {owner}", flush=True)
            L("driveout"); time.sleep(2)
    print("\nTAKE-OVER SUMMARY (joiner's car, cap = CarDepenetration, gentle = OwnGhostDepenetration m/s)")
    for cap, gentle in CELLS:
        rs = [r["res"] for r in rows if r["cap"] == cap and r["gentle"] == gentle and r["res"].get("state") == "done"]
        if not rs: print(f"cap {'on ' if cap else 'off'} gentle {gentle:2}: no result"); continue
        print(f"cap {'on ' if cap else 'off'} gentle {gentle:2}: car top {max(r['topKmh'] for r in rs):6.1f} km/h, step {max(r['topStepKmh'] for r in rs):6.1f}, "
              f"rose {max(r['riseM'] for r in rs):5.2f} m, corpse top {max(r['bodyTopKmh'] for r in rs):6.1f} km/h  ({len(rs)} runs)", flush=True)


def snow(h, L):
    f = h("snow find 60")
    print("winter ground:", f, flush=True)
    if "error" in f: return False
    h(f"tpground {f['x']:.1f} {f['z']:.1f}")
    L(f"tpground {f['x'] + 4:.1f} {f['z']:.1f}")
    time.sleep(12)
    ok = True
    before = {e["net"] for e in ents(L, "snow")}
    print("host presses pickup on the snow:", h("snow pickup"), flush=True)
    time.sleep(1.5)
    print("  host:", h("snow result"), flush=True)
    seen = until(lambda: [e for e in ents(L, "snowball") if e["net"] not in before], 15)
    print("  joiner sees:", seen, flush=True)
    ok &= bool(seen)
    if seen:
        y0 = seen[0]["pos"][1]
        print("  host drops it:", h("dropheld"), flush=True)
        time.sleep(4)
        now = [e for e in ents(L, "snowball") if e["net"] == seen[0]["net"]]
        print("  joiner after the drop:", now, flush=True)
        fell = bool(now) and now[0]["pos"][1] < y0 - 0.3
        print("  fell on the joiner's screen:", fell, flush=True)
        ok &= fell
    before = {e["net"] for e in ents(h, "snow")}
    print("joiner presses use on the snow:", L("snow use"), flush=True)
    time.sleep(1.5)
    print("  joiner:", L("snow result"), flush=True)
    seen = until(lambda: [e for e in ents(h, "snowwall") if e["net"] not in before], 15)
    print("  host sees:", seen, flush=True)
    ok &= bool(seen)
    print("SNOW:", "PASS" if ok else "FAIL", flush=True)
    return ok


def main():
    rows = []
    L = None
    try:
        game.launch()
        L = mplib.Agent()
        h = mplib.seeded_both(L)
        ids = (h("net me")["steamId"], L("net me")["steamId"]); print("steam ids", ids, flush=True)
        if not mplib.join_both(h, L, tries=2, wait=60):
            print("NOT JOINED", flush=True); return 1
        print("joined; players:", h("mp players")["players"], flush=True)
        for s in (h, L):
            s("set kaposztaleves.s.settings.god True"); s("set TLDRevamp.TestSafetyTools.BlockAutoSave True")
        if "--no-takeover" not in sys.argv: takeover(h, L, rows)
        if "--no-snow" not in sys.argv: snow(h, L)
        for s in (L, h): s("mp stop")
    finally:
        try:
            if L: L.close()
        except Exception as e: print("close:", e)
        import subprocess, os, tldenv
        subprocess.run([sys.executable, str(pathlib.Path(__file__).resolve().parent / "game.py"), "quit"], env=tldenv.second_env(tldenv.SECOND))
        try: game.quit_game()
        except BaseException as e: print("quit host:", e)
    return 0


if __name__ == "__main__":
    sys.exit(main())
