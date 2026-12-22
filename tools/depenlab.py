#!/usr/bin/env python3
"""How hard an item stuck inside a car throws it, with and without CarDepenetration (Fixes/GameBugs/CarDepenetration.cs).

One game, own copy. Out on open ground a fresh Car06P is spawned for every trial and left to settle, then (bridge `jolt`,
Dev JoltLab) for 3 s of physics steps the car's top speed, its largest one-step speed change (km/h, what the game's
crash damage reads) and how far it rose are measured:
  dash    the Car06 speedometer spawned dynamic inside the dashboard (the 12-18 gauge that threw a car 270 m): 0.2 m on
          from the ignition key along the car's forward
  body    the same speedometer in the middle of the car's body (its centre of mass): as deep in as an item gets
  kin     as body, the speedometer kinematic (a frozen or physlocked item, a network copy): to the car it weighs infinitely much
  joint   as body, the speedometer fixed to the car by a joint (glued or linked while inside it)
  seat    a player corpse (the ragdoll) spawned dynamic sitting in the seat (the 12-19 94 km/h jolt)
  drop    no item: the car lifted 15 m and dropped (a real impact; must not change with the cap)
Each with the cap off (the car's value put back to Unity's default) and on, --n times each.
  env TLD_DIR / TLD_REMOTE ... TLD_BRIDGE_PORT=<port> tools/depenlab.py [--n 3] [--keep]"""
import sys, time, pathlib, json
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import game
from bench import Bridge, vec

KINDS = ("dash", "body", "kin", "joint", "seat", "drop")
N = int(sys.argv[sys.argv.index("--n") + 1]) if "--n" in sys.argv else 3


def item_id(b, name):
    for k, n in b("itemids " + name)["items"]:
        if n.lower() == name.lower(): return k
    raise RuntimeError("no item " + name)


def main():
    keep = "--keep" in sys.argv
    game.launch()
    rows = []
    try:
        game.newgame()
        b = Bridge()
        # outdoors: the start is inside a building; 80 m on along the view
        g = b("gpos")
        fwd = vec(str(b("get mainscript.s.player.Cam.transform.forward")["value"]))
        n = max(1e-6, (fwd[0] ** 2 + fwd[2] ** 2) ** 0.5)
        b(f"tpground {g['gx'] + fwd[0] / n * 80:.1f} {g['gz'] + fwd[2] / n * 80:.1f}")
        time.sleep(10)
        car_id, kmh_id = item_id(b, "Car06P"), item_id(b, "Car06Kmh")
        corpse = b("itemids gragdoll")["items"]
        corpse_id = corpse[0][0] if corpse else 294
        print(f"ids: Car06P {car_id}, Car06Kmh {kmh_id}, corpse {corpse_id}", flush=True)
        p = vec(str(b("get mainscript.s.player.transform.position")["value"]))
        at = (p[0] + fwd[0] / n * 7, p[1] + 1.5, p[2] + fwd[2] / n * 7)
        default = None
        for kind in KINDS:
            for mode in ("off", "on"):
                for i in range(N):
                    b("clearpile")
                    b(f"set TLDRevamp.Fixes.CarDepenetration.Enabled {'True' if mode == 'on' else 'False'}")
                    b(f"spawncar {car_id} 0 {at[0]:.2f} {at[1]:.2f} {at[2]:.2f} 90")
                    time.sleep(5)   # settled on its wheels; the cap's scan (1 s) has seen it
                    if mode == "off":
                        b(f"jolt depen {default if default is not None else 10}")
                    if kind == "drop":
                        r = b("jolt drop 15")
                    else:
                        where = {"dash": "dash 0.2", "body": "com", "kin": "com kin", "joint": "com joint", "seat": "seat"}[kind]
                        r = b(f"jolt {corpse_id if kind == 'seat' else kmh_id} {where}")
                        if default is None and "defaultDepen" in r: default = r["defaultDepen"]
                    if i == 0 and kind != "drop":
                        print(f"{kind} {mode}: in the car's colliders {r.get('overlap')}, car kinematic {r.get('carKinematic')}", flush=True)
                    if "error" in r:
                        print(f"{kind} {mode} {i + 1}: {r}", flush=True); continue
                    time.sleep(4)
                    res = b("jolt result")
                    rows.append((kind, mode, res))
                    print(f"{kind:4} {mode:3} {i + 1}: top {res.get('topKmh')} km/h, step {res.get('topStepKmh')} km/h, "
                          f"rose {res.get('riseM')} m, car depen {res.get('carDepen')} -> {res.get('carDepenEnd')}", flush=True)
        b("clearpile")
    finally:
        if not keep:
            game.quit_game()
    print(f"\nUnity default maxDepenetrationVelocity {default}")
    for kind in KINDS:
        for mode in ("off", "on"):
            rs = [r for k, m, r in rows if k == kind and m == mode and r.get("state") == "done"]
            if not rs: continue
            print(f"{kind:4} cap {mode:3}: top speed max {max(r['topKmh'] for r in rs):6.1f} km/h, largest step "
                  f"{max(r['topStepKmh'] for r in rs):6.1f} km/h, rose up to {max(r['riseM'] for r in rs):6.2f} m  ({len(rs)} runs)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
