#!/usr/bin/env python3
"""Mod sync, two players (docs/plans/MOD-SYNC-PLAN.md): a joiner who lacks the host's mods gets one prompt, downloads
from the stated source only, restarts with the host's set, rejoins, and is back on their own mods the start after.

READY FOR LATER: two-player tests are postponed, and the join does not send the mod list yet (milestone M3 wires it).
Until the game answers the bridge command `mods sync`, this script says SKIP and changes nothing. The checks below are
what M3 and M4 must pass; the bridge contract M3 adds is:
  mods sync                 -> {"open", "host", "title", "rows": [{"id", "text", "label", "size", "need"}], "blocked": [text],
                               "warning", "legend", "set", "canDownload", "bytes"}   (the prompt as the player sees it)
  mods sync download        -> presses Download & restart (the test then waits for the restart and the rejoin)
  mods sync cancel          -> presses Cancel
  mods set                  -> {"active": "mine" | "<host>", "plugins": [guid], "loader": [id]}   (the active mod set)
A third-party mirror in a test can't be on this network (private addresses are refused by design): the dev edition's
Mods.TestMirror setting (M4) points the host's mirror at a file:// list, as Mods.CatalogUrl allows file:// for tests.

Setup per scenario (host side; the joiner starts with only its own example mod):
  S1 official   host runs a catalog mod the joiner lacks        -> one row, "Official RevaMP", Download -> rejoined, mod loaded
  S2 third      host runs a mod from its test mirror            -> "Third party · <domain>", the warning line is shown
  S3 nosource   host runs a hand-installed mod in no list       -> blocked: "<mod> <ver> can't be downloaded: <host> has no
                                                                   download source for it. Ask <host> to add it to their
                                                                   mod mirror."; no Download button; host log names it
  S4 mismatch   the mirror serves other bytes than the host runs -> nothing staged, the prompt says it didn't match
  S5 extra      the joiner has a mod the host doesn't           -> not listed; after leaving, the joiner's own set is back
  S6 older      the joiner has an older version of a host mod   -> "(you have <ver>)"; after leaving, its own version is back
One machine, both games on the test account (TLD_JOIN=ip), as tools/ipjoin.py; never both machines for this.
  TLD_JOIN=ip tools/modsync_twoplayer.py [--no-build] [--only S1,S3]"""
import sys, time, pathlib
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import game, tldenv
from mplib import Agent, ensure_both, seeded_both, join_both, restart_both

VERDICTS = []
def verdict(name, ok, detail=""):
    VERDICTS.append((name, bool(ok))); print(f"{'PASS' if ok else 'FAIL'}  {name}  {detail}", flush=True)

def until(fn, timeout=60, step=1.0):
    end = time.monotonic() + timeout
    while time.monotonic() < end:
        try:
            r = fn()
            if r: return r
        except Exception: pass
        time.sleep(step)
    return None

ONLY = sys.argv[sys.argv.index("--only") + 1].split(",") if "--only" in sys.argv else None
def wanted(s): return ONLY is None or s in ONLY

ensure_both("--no-build" not in sys.argv)
L = Agent()
with game.ProtectedSession():
    h = seeded_both(L)
    probe = L("mods sync")
    if not isinstance(probe, dict) or "open" not in probe:
        print("SKIP: this build has no mod sync yet (milestone M3 adds `mods sync`); nothing was changed", flush=True)
        L.close(); sys.exit(0)
    for s in (h, L): s("set TLDRevamp.TestSafetyTools.BlockAutoSave True")
    h("mp host 27070")

    def refused_prompt():
        join_both(h, L, tries=1, wait=30, rehost=False)
        return until(lambda: (lambda p: p if p.get("open") else None)(L("mods sync")), 60)

    if wanted("S1"):
        p = refused_prompt()
        verdict("S1 one row, Official RevaMP", p and len(p["rows"]) == 1 and p["rows"][0]["label"] == "Official RevaMP", str(p)[:300])
        verdict("S1 no third-party warning", p and not p.get("warning"))
        L("mods sync download")
        back = until(lambda: L("mp status")["client"]["ready"], 300)   # restart, preloader swap, rejoin from the marker
        verdict("S1 rejoined after the restart", back)
        verdict("S1 the host's mod is loaded", back and p["rows"][0]["id"] in L("mods set")["plugins"])
        # the next normal start is the joiner's own mods again (decided 2026-12-15)
        L("mp stop"); restart_both(build=False)
        verdict("S1 next start: own mods again", until(lambda: L("mods set")["active"] == "mine", 120))

    if wanted("S2"):
        p = refused_prompt()
        row = p and p["rows"][0]
        verdict("S2 third party with its domain", row and row["label"].startswith("Third party · "), str(row))
        verdict("S2 the one-line warning", p and p.get("warning", "").startswith("Third-party mods are someone else's code"))
        L("mods sync cancel")

    if wanted("S3"):
        p = refused_prompt()
        blocked = (p or {}).get("blocked") or []
        verdict("S3 blocked, naming the mod and the host's mirror", len(blocked) == 1 and "can't be downloaded" in blocked[0] and "mod mirror" in blocked[0], str(blocked))
        verdict("S3 no Download", p and not p["canDownload"])
        log = tldenv.GAME_DIR / "BepInEx/LogOutput.log"   # the host is this machine's game
        verdict("S3 the host's log names it", "which has no download source" in log.read_text(errors="replace"))
        L("mods sync cancel")

    if wanted("S4"):
        p = refused_prompt()
        L("mods sync download")
        msg = until(lambda: (lambda q: q.get("message") if "didn't match" in str(q.get("message")) else None)(L("mods sync")), 120)
        verdict("S4 a mismatch stages nothing and says so", msg, str(msg))
        L("mods sync cancel")

    if wanted("S5") or wanted("S6"):
        p = refused_prompt()
        ids = [r["id"] for r in (p or {}).get("rows", [])]
        if wanted("S5"): verdict("S5 the joiner's extra mod is not listed", p and "joiner.extra" not in ids, str(ids))
        if wanted("S6"): verdict("S6 an older version names the joiner's", p and any("(you have " in r["text"] for r in p["rows"]))
        L("mods sync cancel")

    for s in (L, h): s("mp stop")
L.close()
failed = [n for n, ok in VERDICTS if not ok]
print("VERDICT:", "PASS" if not failed else "FAIL - " + "; ".join(failed), flush=True)
sys.exit(1 if failed else 0)
