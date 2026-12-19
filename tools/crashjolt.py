#!/usr/bin/env python3
"""A car's crash damage against a jolt (Fixes/CrashJolt.cs), one game, own copy:
  1 guard on: blood on the car, then its speed jumps 108 km/h in one step with nothing hit (what a body pushed out of
    the car does): the driver lives, the jolt counts 5 km/h (CrashJolt.Capped +1, its "crash jolt" line); what the
    vehicle then hits at 108 km/h is a real crash and counts
  2 guard on: the car dropped nose first from 25 m: a real impact, counted (CrashCause.Logged +1, parts may come off)
  3 guard off: the same jolt as 1 kills the driver (the game's own count, what the playtest hit)
  env TLD_DIR / TLD_REMOTE ... TLD_BRIDGE_PORT=<port> tools/crashjolt.py [--keep]"""
import sys, time, pathlib, json
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import game
from bench import Bridge, vec

VERDICTS = []


def verdict(name, ok, detail=""):
    VERDICTS.append((name, bool(ok)))
    print(f"{'PASS' if ok else 'FAIL'}  {name}  {detail}", flush=True)


def num(b, path):
    return float(b("get " + path)["value"])


def main():
    keep = "--keep" in sys.argv
    game.launch()
    try:
        game.newgame()
        b = Bridge()
        verdict("0 the guard is patched into carscript.Update", num(b, "TLDRevamp.Fixes.CrashJolt.Patched") == 1)
        r = b("drivein")
        time.sleep(3)
        verdict("0 driving", b("get mainscript.s.player.Car")["value"] is not None, json.dumps(r)[:120])
        car = "mainscript.s.player.Car"

        def jolt():
            b(f"set {car}.RB.angularVelocity 0,0,0"); b(f"set {car}.RB.velocity 0,0,0"); time.sleep(2)
            f = vec(b(f"get {car}.transform.forward")["value"])
            b(f"set {car}.RB.velocity {f[0] * 30:.3f},{f[1] * 30:.3f},{f[2] * 30:.3f}")   # 30 m/s in one step, nothing hit
            time.sleep(1.5)

        # 1 guard on
        b("set TLDRevamp.Fixes.CrashJolt.Enabled True")
        b(f"call {car}.blood.GotDirty")
        capped = num(b, "TLDRevamp.Fixes.CrashJolt.Capped")
        jolt()
        died = b("get mainscript.s.player.died")["value"]
        verdict("1 GUARD ON: a 108 km/h jolt with no impact kills nobody", died is False, f"died {died}")
        # the jolt itself is capped (the guard's own count and line); what the vehicle hits at 108 km/h right after is a
        # real crash and counts (CrashCause.Logged may rise from those)
        last = str(b("get TLDRevamp.Fixes.CrashJolt.Last")["value"])
        m = __import__("re").search(r"Δv ([0-9.]+) km/h .* counted as ([0-9.]+) km/h", last)
        verdict("1 GUARD ON: the jolt is counted as no crash", num(b, "TLDRevamp.Fixes.CrashJolt.Capped") > capped and m
                and float(m.group(1)) > 100 and float(m.group(2)) <= 5.01, last)

        # 2 guard on, a real impact: nose down from 25 m (blood washed off first: this checks the count, not a death)
        b(f"call {car}.blood.GotClean")
        logged = num(b, "TLDRevamp.Diagnostics.CrashCause.Logged")
        b(f"set {car}.RB.velocity 0,0,0"); b(f"set {car}.RB.angularVelocity 0,0,0")
        p = vec(b(f"get {car}.RB.position")["value"])
        e = vec(b(f"get {car}.transform.eulerAngles")["value"])
        b(f"set {car}.transform.eulerAngles 90,{e[1]:.1f},0")
        b(f"set {car}.RB.position {p[0]:.2f},{p[1] + 25:.2f},{p[2]:.2f}")
        time.sleep(5)
        verdict("2 GUARD ON: a real impact still counts as a crash", num(b, "TLDRevamp.Diagnostics.CrashCause.Logged") > logged,
                f"crash causes logged {num(b, 'TLDRevamp.Diagnostics.CrashCause.Logged') - logged:.0f}")

        # 3 guard off: the game's own count
        if b("get mainscript.s.player.died")["value"] is False and b("get mainscript.s.player.Car")["value"] is not None:
            b(f"set {car}.transform.eulerAngles 0,{e[1]:.1f},0"); b(f"set {car}.RB.position {p[0]:.2f},{p[1] + 1:.2f},{p[2]:.2f}")
            time.sleep(4)
            b("set TLDRevamp.Fixes.CrashJolt.Enabled False")
            b(f"call {car}.blood.GotDirty")
            jolt()
            died = b("get mainscript.s.player.died")["value"]
            verdict("3 GUARD OFF: the same jolt kills the driver (the playtest's death)", died is True, f"died {died}")
            b("set TLDRevamp.Fixes.CrashJolt.Enabled True")
        else:
            verdict("3 GUARD OFF: not run (no longer driving after the drop)", False)
    finally:
        if not keep:
            game.quit_game()
    bad = [n for n, ok in VERDICTS if not ok]
    print(f"\n{len(VERDICTS) - len(bad)}/{len(VERDICTS)} passed" + (": FAILED " + "; ".join(bad) if bad else ""))
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
