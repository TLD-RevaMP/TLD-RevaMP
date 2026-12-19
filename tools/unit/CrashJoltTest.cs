using System;
using TLDRevamp.Fixes;
static class P {
  static int fails = 0;
  static void Check(string name, bool ok) { Console.WriteLine((ok ? "PASS " : "FAIL ") + name); if (!ok) fails++; }
  static int Main() {
    const float f = 1.5f, m = 5f, fallOffMin = 15f;   // CrashJolt's defaults; the game's lowest fall-off speed (mainscript.crashSpeedMinFallOff)
    // the playtest's two deaths (DevTest, 2026-12-19, crash cause lines)
    float corpse = CrashJoltRules.Counted(94.1f, 1.3f, f, m);
    Check("a corpse's limbs pushed out of the car (94.1 km/h, impact 1.3 m/s): counted under the fall-off speed", corpse < fallOffMin);
    Check("a real crash into the road (111.5 km/h, impact 35.3 m/s): counted in full", CrashJoltRules.Counted(111.5f, 35.3f, f, m) == 111.5f);
    // more
    Check("no impact at all (a teleport, a depenetration with no contact): only the margin", CrashJoltRules.Counted(60f, 0f, f, m) == m);
    Check("a small change is never raised", CrashJoltRules.Counted(3f, 0f, f, m) == 3f);
    Check("a bounce: up to 1.5 times the impact", CrashJoltRules.Counted(80f, 14f, f, m) == 80f && CrashJoltRules.Counted(90f, 14f, f, m) < 90f);
    Check("zero and negative stay as they are", CrashJoltRules.Counted(0f, 10f, f, m) == 0f && CrashJoltRules.Counted(-1f, 10f, f, m) == -1f);
    Check("NaN is left to the game", float.IsNaN(CrashJoltRules.Counted(float.NaN, 10f, f, m)));
    Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAILED");
    return fails == 0 ? 0 : 1;
  }
}
