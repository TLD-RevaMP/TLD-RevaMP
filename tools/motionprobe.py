#!/usr/bin/env python3
"""Numbers from the dev bridge's `motionprobe` rows (src/TLDRevamp.Dev/MotionProbe.cs): what each frame DREW.

  held(rows)  the item the player drags, in the camera's frame: how much it moves against the view from frame to frame
              (mm), and around its own smoothed path (the jitter: a held item swinging slowly is not jitter)
  obj(rows)   a car (or any object given by network id, or `towed`: the trailer behind our car): its drawn speed
              frame by frame against the median (frames it held still, frames it jumped), its drawn acceleration noise,
              the interpolator's state when it is a copy, the camera, our body (towed: the car) and the remote player's
              body in its frame (a passenger shaking in the car; a trailer shaking behind the car)
  frames(rows) frame times on that game

  python3 tools/motionprobe.py rows.json   (a saved `motionprobe` reply) prints all three."""
import json, math, sys

C = dict(t=0, dt=1, steps=2, shift=3, cam=4, fwd=7, item=10, itemPhys=13, itemCam=16, itemInterp=19, body=20,
         obj=23, objFwd=26, camObj=29, copy=32, extrap=33, corr=34, delay=35, ahead=36, objInterp=37, bodyObj=38,
         objSpeed=41, remoteObj=42)


def v3(r, at): return (r[at], r[at + 1], r[at + 2])
def ok(x): return x is not None and not (isinstance(x, float) and math.isnan(x))
def dist(a, b): return math.sqrt(sum((x - y) ** 2 for x, y in zip(a, b)))
def pct(a, p):
    if not a: return None
    s = sorted(a); return s[min(len(s) - 1, int(p / 100.0 * (len(s) - 1) + 0.5))]
def mean(a): return sum(a) / len(a) if a else None
def rnd(x, n=2): return None if x is None else round(x, n)


def _smoothed_dev(pts, half=7):
    """distance of each point from the mean of its neighbours (±half frames): what is left after the slow path"""
    out = []
    for i in range(half, len(pts) - half):
        w = pts[i - half:i + half + 1]
        m = tuple(sum(p[k] for p in w) / len(w) for k in range(3))
        out.append(dist(pts[i], m))
    return out


def frames(rows, skip=5):
    dts = [r[C['dt']] * 1000 for r in rows[skip:]]
    steps = [r[C['steps']] for r in rows[skip:]]
    return {"frames": len(dts), "dtMs": {"p50": rnd(pct(dts, 50), 1), "p95": rnd(pct(dts, 95), 1), "max": rnd(max(dts) if dts else None, 1)},
            "fps": rnd(1000.0 / mean(dts), 1) if dts else None,
            "physicsStepsPerFrame": {str(k): steps.count(k) for k in sorted(set(int(s) for s in steps))}}


def held(rows, skip=10):
    rs = [r for r in rows[skip:] if ok(r[C['itemCam']]) and r[C['shift']] == 0]
    if len(rs) < 20: return {"frames": len(rs), "error": "no dragged item in the rows"}
    rel = [v3(r, C['itemCam']) for r in rs]
    step = [dist(rel[i], rel[i - 1]) * 1000 for i in range(1, len(rel))]
    dev = [d * 1000 for d in _smoothed_dev(rel)]
    cam = [v3(r, C['cam']) for r in rs]
    speed = [dist(cam[i], cam[i - 1]) / max(rs[i][C['dt']], 1e-4) for i in range(1, len(cam))]
    return {"frames": len(rs), "walkMps": rnd(pct(speed, 50)), "interpolated": rnd(mean([r[C['itemInterp']] for r in rs])),
            "frameToFrameMm": {"mean": rnd(mean(step), 1), "p95": rnd(pct(step, 95), 1), "max": rnd(max(step), 1)},
            "jitterMm": {"rms": rnd(math.sqrt(mean([d * d for d in dev])), 1), "p95": rnd(pct(dev, 95), 1), "max": rnd(max(dev), 1)}}


def obj(rows, skip=10):
    rs = [r for r in rows[skip:] if ok(r[C['obj']])]
    if len(rs) < 20: return {"frames": len(rs), "error": "no object in the rows"}
    sp, acc, prev_v = [], [], None
    for i in range(1, len(rs)):
        a, b = rs[i - 1], rs[i]
        if b[C['shift']] or a[C['shift']]: prev_v = None; continue
        dt = max(b[C['dt']], 1e-4)
        v = tuple((y - x) / dt for x, y in zip(v3(a, C['obj']), v3(b, C['obj'])))
        sp.append(math.sqrt(sum(x * x for x in v)))
        if prev_v is not None: acc.append(dist(v, prev_v) / dt)
        prev_v = v
    med = pct(sp, 50) or 0.0
    ratio = [s / med for s in sp] if med > 0.5 else []
    out = {"frames": len(rs), "speedKmh": rnd(med * 3.6, 1), "copy": rs[-1][C['copy']] == 1,
           "interpolated": rnd(mean([r[C['objInterp']] for r in rs])),
           "drawnSpeedRatio": {"p5": rnd(pct(ratio, 5)), "p95": rnd(pct(ratio, 95)), "min": rnd(min(ratio) if ratio else None), "max": rnd(max(ratio) if ratio else None),
                               "heldFrames": sum(1 for x in ratio if x < 0.3), "jumpFrames": sum(1 for x in ratio if x > 1.7)},
           "accelNoise": {"rms": rnd(math.sqrt(mean([x * x for x in acc])) if acc else None, 1), "p95": rnd(pct(acc, 95), 1), "max": rnd(max(acc) if acc else None, 1)}}
    if out["copy"]:
        cr = [r for r in rs if ok(r[C['delay']])]
        out["interp"] = {"extrapolatingShare": rnd(mean([r[C['extrap']] for r in cr]), 3), "delayMs": rnd(pct([r[C['delay']] for r in cr], 50), 0),
                         "aheadMsMax": rnd(max(r[C['ahead']] for r in cr), 0), "corrCm": {"p95": rnd(pct([r[C['corr']] for r in cr], 95), 1), "max": rnd(max(r[C['corr']] for r in cr), 1)}}
    for key, col in (("cameraInObject", C['camObj']), ("bodyInObject", C['bodyObj']), ("remoteBodyInObject", C['remoteObj'])):
        pts = [v3(r, col) for r in rs if ok(r[col])]
        if len(pts) > 20 and max(dist(p, pts[0]) for p in pts) < 5:   # only while it is inside (a seat, the bed)
            step = [dist(pts[i], pts[i - 1]) * 1000 for i in range(1, len(pts))]
            dev = [d * 1000 for d in _smoothed_dev(pts)]
            out[key] = {"frameToFrameMm": {"mean": rnd(mean(step), 1), "p95": rnd(pct(step, 95), 1), "max": rnd(max(step), 1)},
                        "jitterMm": {"rms": rnd(math.sqrt(mean([d * d for d in dev])), 1), "max": rnd(max(dev), 1)}}
    return out


if __name__ == "__main__":
    d = json.load(open(sys.argv[1]))
    rows = d["rows"] if isinstance(d, dict) else d
    print(json.dumps({"frames": frames(rows), "held": held(rows), "obj": obj(rows)}, indent=1))
