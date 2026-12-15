#!/usr/bin/env python3
"""The cinematic camera's look against the player camera's, from the same spot (one game, own copy).

A new seeded world, 80 m out of the start building along the view (sky, clouds and distant haze in frame). Then a shot of the
player camera, the cinematic camera switched on (it starts at the player camera's exact pose), and a shot of it. Both
camera stacks are listed (bridge `cinema cameras`: each camera's behaviours, post-processing among them, and its HDR,
MSAA, rendering path and depth texture), and the rig's are compared with the game's. Prints the shots' paths and the
difference between them (mean absolute RGB difference over the frame; the two views are the same pose and moment).
  env TLD_DIR=<copy>/game TLD_TEST_COMPAT=<copy>/compat TLD_BRIDGE_PORT=<port> tools/cinelook.py [--tag before] [--keep]"""
import sys, time, pathlib, json, os
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import game, tldenv
from bench import Bridge

TAG = sys.argv[sys.argv.index("--tag") + 1] if "--tag" in sys.argv else "now"
EVIDENCE = tldenv.GAME_DIR / "BepInEx/tldrevamp-evidence"


def shot(b, name):
    r = b(f"shot cinelook-{TAG}-{name}")
    p = EVIDENCE / pathlib.Path(r["path"].replace("\\", "/")).name
    for _ in range(40):
        if p.exists() and p.stat().st_size > 0: break
        time.sleep(0.25)
    time.sleep(1)
    return p


def mean_diff(a, b):
    try:
        from PIL import Image, ImageChops, ImageStat
    except ImportError:
        return None
    x, y = Image.open(a).convert("RGB"), Image.open(b).convert("RGB")
    if x.size != y.size: return None
    return round(sum(ImageStat.Stat(ImageChops.difference(x, y)).mean) / 3, 2)


def parts(cams, label):
    for c in cams:
        if c.get("as") == label: return c
    return {}


def main():
    keep = "--keep" in sys.argv
    game.launch()
    try:
        game.newgame()
        b = Bridge()
        # outdoors: the start is inside a building; 80 m on along where the player looks, the same spot every run
        g = b("gpos")
        fwd = [float(v) for v in str(b("get mainscript.s.player.Cam.transform.forward")["value"]).split(",")]
        n = max(1e-6, (fwd[0] ** 2 + fwd[2] ** 2) ** 0.5)
        b(f"tpground {g['gx'] + fwd[0] / n * 80:.1f} {g['gz'] + fwd[2] / n * 80:.1f}")
        time.sleep(15)   # the ground there, clouds and haze settle
        a = shot(b, "player")
        b("set TLDRevamp.Cinematic.CinematicRendering.Enabled False")   # the rig as it was: bare cameras
        b("cinema on"); time.sleep(3)
        bare = b("cinema cameras")
        c0 = shot(b, "cinematic-bare")
        b("cinema off"); time.sleep(1)
        b("set TLDRevamp.Cinematic.CinematicRendering.Enabled True")    # matched to the game's cameras
        b("cinema on"); time.sleep(3)
        after = b("cinema cameras")
        c1 = shot(b, "cinematic-matched")
        b("cinema off"); time.sleep(1)
        a2 = shot(b, "player-again")   # how much the sky moved meanwhile
        print(json.dumps({"game": after["game"], "rig": after["rig"], "fog": after["fog"]}, indent=1))
        for label, st in (("bare", bare), ("matched", after)):
            for gl, rl in (("Cam", "rig"), ("farCamera", "rigFar"), ("skyCamera", "rigSky")):
                g, r = parts(st["game"], gl), parts(st["rig"], rl)
                gp = [p.split(".")[-1] for p in g.get("parts", []) if "(off)" not in p]
                rp = [p.split(".")[-1] for p in r.get("parts", []) if "(off)" not in p]
                print(f"  {label:7} {gl:9} depthTex {g.get('depthTex')} / {r.get('depthTex')}; rig has {rp}; game has {gp}")
        print(f"shots: {a}\n       {c0}\n       {c1}\n       {a2}")
        print(f"mean RGB difference from the player camera: bare {mean_diff(a, c0)}, matched {mean_diff(a, c1)}; "
              f"player camera to itself afterwards {mean_diff(a, a2)}")
    finally:
        if not keep:
            game.quit_game()


if __name__ == "__main__":
    main()
