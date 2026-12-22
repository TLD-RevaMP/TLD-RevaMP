#!/usr/bin/env python3
"""Mod sync, two players (docs/MODDING-MULTIPLAYER.md 3a): a joiner who lacks the host's mods gets one prompt, downloads
from the stated source only, restarts with the host's set, rejoins by itself, and is back on its own mods the start after;
a mod the host installed by hand is named file by file. One command once two-player runs are allowed (they are postponed).

  TLD_JOIN=ip tools/modsync_twoplayer.py [--no-build] [--mirror https://.../list.json]

Phases (the host is this machine's game, the joiner the second one; both are restarted around each phase):
  1 Official  The host runs Road End (planted from the catalog); the joiner doesn't. The join is refused with the prompt
              (one row, Official RevaMP); Download & quit; the joiner's game restarts, runs the host's set, rejoins by itself
              and gets in. Restarted again: its own mods, Road End gone.
  2 By hand   The host also runs a TLD Loader mod no list has (a test fixture). The joiner's prompt names its file, folder,
              version, size and fingerprint; the host's log and chat name the file too.
  3 Mirror    Only with --mirror: a public mirror list holding a mod the host runs that RevaMP's catalog doesn't have. The
              host's Mods.MirrorUrl points at it; the joiner sees "Third party · <domain>" and the warning, and downloads.
Everything planted is removed at the end and both games are restarted with their own mods.
The bridge contract it uses (TLDRevamp.Dev, ModBrowserTools.Sync): `mods sync` -> {status, open, question, rows: [{id, text,
label, size, need}], blocked, canDownload, bytes, active, pending, stored, menuLine, clipboard}; `mods sync download|cancel|copy`."""
import os, sys, io, time, json, zipfile, hashlib, shutil, pathlib, subprocess, urllib.request
os.environ.setdefault("TLD_REUSE", "0")   # planted mods: always fresh games
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import game, tldenv
from mplib import Agent, ensure_both, seeded_both, join_cmd, REMOTE_HOST

ROOT = pathlib.Path(__file__).resolve().parent.parent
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

MIRROR = sys.argv[sys.argv.index("--mirror") + 1] if "--mirror" in sys.argv else None
BEP = tldenv.GAME_DIR / "BepInEx"
PLANTED = []

def plant_roadend():
    cat = json.loads((ROOT / "packaging/mods.json").read_text())
    v = next(m for m in cat["mods"] if m["id"] == "tldrevamp.roadend")["versions"][0]
    dll = zipfile.ZipFile(io.BytesIO(urllib.request.urlopen(v["url"], timeout=60).read())).read(v["file"])
    assert hashlib.sha256(dll).hexdigest() == v["sha256"], "the catalog's Road End doesn't match its hash"
    # not plugins/RoadEnd: that is the example mods' folder, which every deploy empties unless TLD_TEST_MODS names Road End
    # (game.local_mods), and ensure_both's deploy took the planted file away (2026-12-19: nothing was refused)
    to = BEP / "plugins/RoadEndCatalog/RoadEnd.dll"; to.parent.mkdir(parents=True, exist_ok=True); to.write_bytes(dll); PLANTED.append(to.parent)

def plant_hand():
    src = ROOT / "tools/unit/fixtures/loader/bin/FeaturesMod/netstandard2.1/FeaturesMod.dll"
    if not src.exists():   # a bench without dotnet gets the fixture built elsewhere
        subprocess.run(["sh", str(ROOT / "tools/unit/fixtures/loader/build.sh")], check=True, capture_output=True)
    to = BEP / "TLDLoaderMods/FeaturesMod.dll"; to.parent.mkdir(parents=True, exist_ok=True); shutil.copy(src, to); PLANTED.append(to)

def unplant():
    for p in PLANTED:
        if p.is_dir(): shutil.rmtree(p, ignore_errors=True)
        elif p.exists(): p.unlink()
    PLANTED.clear()

def restart_joiner():
    env = tldenv.second_env(REMOTE_HOST)
    subprocess.run([sys.executable, str(ROOT / "tools/game.py"), "quit"], env=env)
    subprocess.run([sys.executable, str(ROOT / "tools/game.py"), "launch"], env=env, check=True)

def join_refused(h, L):
    """The joiner asks to join, as a player does; the refusal is expected, and the host goes on hosting (mplib.join_both
    stops both sides after a failed try: the rejoin after the restart then had no host, 2026-12-19)."""
    L(join_cmd(h))

def to_menu(L):
    L("call TLDRevamp.Net.Session.LeaveToMenu")
    return until(lambda: L("get DataFromMenuScript.s.mainmenu").get("value") is True, 90, 2)

def joiner_log(words=("mod sync", "Mods:", "join error", "MP session ended", "ModSync", "catalog", "ModsScreen", "Exception", "rror")):
    """The joiner's log lines about mod sync (its game folder: the second copy here, else not readable from this side)."""
    if not tldenv.SECOND_LOCAL: return "(the joiner's log is on the other machine)"
    log = pathlib.Path(tldenv.second_copy()["TLD_DIR"]) / "BepInEx/LogOutput.log"
    try: lines = log.read_text(errors="replace").splitlines()
    except OSError as e: return str(e)
    return "\n".join(l[:240] for l in lines if any(w in l for w in words))[-4000:]

def prompt(L):
    p = until(lambda: (lambda p: p if p.get("open") and p.get("status", "").startswith("asked") else None)(L("mods sync")), 90)
    if not p:   # what it shows instead, and why
        print("   no prompt: mods sync =", json.dumps(L("mods sync"))[:800], "\n   joiner's log:\n" + joiner_log(), flush=True)
        for g in ("TLDRevamp.Net.MpScreen.IsOpen", "TLDRevamp.Net.ModsScreen.IsOpen", "TLDRevamp.Net.ModsScreen.ListOpen",
                  "TLDRevamp.Net.ModSyncPrompt._question", "TLDRevamp.Net.ModSyncPrompt._showWhenReady", "DataFromMenuScript.s.mainmenu",
                  "menuhandler.s.SaveLoadObject"):
            print("   ", g, "=", str(L("get " + g))[:200], flush=True)
        print("    shot:", L("shot modsync_noprompt"), flush=True)
    return p

try:
    # ---------------------------------------------------------------- 1: an Official mod, all the way round
    plant_roadend()
    ensure_both("--no-build" not in sys.argv)
    L = Agent()
    with game.ProtectedSession():
        h = seeded_both(L)
        probe = L("mods sync")
        if not isinstance(probe, dict) or "status" not in probe:
            print("SKIP: this build has no mod sync (`mods sync`)", flush=True); sys.exit(0)
        h("mp host 27070")
        join_refused(h, L)   # from inside the joiner's own world
        e = until(lambda: (lambda x: x if x.get("value") else None)(L("get TLDRevamp.Net.Session.LastError.Fix")), 60)
        verdict("1 joined from the player's own world: the error says the question is on the main menu", e and "main menu" in str(e.get("value")), str(e))
        verdict("1 the main menu", to_menu(L))
        p = prompt(L)
        verdict("1 the refusal is the prompt: one row, Official RevaMP", p and len(p["rows"]) == 1 and p["rows"][0]["label"] == "Official RevaMP", str((p or {}).get("rows")))
        L("mods sync download")
        r = until(lambda: (lambda x: x if x["status"].startswith(("ready", "failed")) else None)(L("mods sync")), 180)
        marked = (pathlib.Path(tldenv.second_copy()["TLD_DIR"]) / "BepInEx/revamp-mods/rejoin.txt").exists() if tldenv.SECOND_LOCAL else True
        verdict("1 downloaded, set pended, rejoin marked", r and r["status"].startswith("ready") and r["pending"].startswith("s-") and marked,
                f"{(r or {}).get('status')}, rejoin marker {'there' if marked else 'MISSING'}")
    L.close()
    restart_joiner()                                   # the player's own restart after "Quit now"
    L = Agent()
    joined = until(lambda: L("mp status")["client"]["ready"], 180)   # the rejoin marker joins by itself
    sync = L("mods sync")
    verdict("1 the next start runs the host's set and rejoins by itself", joined and sync["menuLine"].startswith("Playing with"),
            f"status {sync.get('status')!r}, active {sync.get('active')!r}, menu line {sync.get('menuLine')!r}")
    if not joined:
        print("   mp status:", json.dumps(L("mp status"))[:600], "\n   joiner's log:\n" + joiner_log(("mod sync", "join", "MP ", "rror", "Steam")), flush=True)
    L("mp stop")   # joined: leaving the host's world goes back to the main menu; the Mods screen is opened there
    until(lambda: L("get DataFromMenuScript.s.mainmenu").get("value") is True, 90, 2); time.sleep(5)
    L("mods open"); time.sleep(2)
    verdict("1 the Mods screen says whose mods this start runs", "This start runs" in L("mods card").get("question", ""))
    L("mods answer 1"); L.close()
    restart_joiner()
    L = Agent()
    verdict("1 the start after: the joiner's own mods again", L("mods sync")["active"] == "mine")
    L.close()

    # ---------------------------------------------------------------- 2: a mod installed by hand, named file by file
    plant_hand()
    ensure_both(False)
    L = Agent()
    with game.ProtectedSession():
        h = seeded_both(L)
        h("mp host 27070")
        verdict("2 the joiner on the main menu", to_menu(L))   # the usual way: joined from the main menu
        join_refused(h, L)
        p = until(lambda: (lambda x: x if x.get("open") else None)(L("mods sync")), 90)
        q = (p or {}).get("question", "")
        verdict("2 the hand file is named with its folder and fingerprint", "FeaturesMod.dll (" in q and "BepInEx/TLDLoaderMods/" in q and "send you the file" in q, q[:300])
        # the host's log is written to disk in its own time: wait for the line rather than read it once
        named = until(lambda: "BepInEx/TLDLoaderMods/FeaturesMod.dll" in (BEP / "LogOutput.log").read_text(errors="replace"), 30)
        verdict("2 the host's log names the file by path", named)
        L("mods sync cancel")

        # ------------------------------------------------------------ 3: a third-party mirror (only with --mirror)
        if MIRROR:
            h(f"set TLDRevamp.Net.ModSyncHost.MirrorUrl.Value {MIRROR}")
            time.sleep(5)
            join_refused(h, L)
            p = prompt(L)
            labels = [x["label"] for x in (p or {}).get("rows", [])]
            verdict("3 a mirror's mod is Third party with its domain, with the warning", any(l.startswith("Third party · ") for l in labels) and
                    "someone else's code" in (p or {}).get("question", ""), str(labels))
            L("mods sync cancel")
        else:
            print("3 skipped: no --mirror given (a public list with a mod the host runs that the catalog lacks)", flush=True)
        for s in (L, h): s("mp stop")
    L.close()
finally:
    unplant()
    try: ensure_both(False)   # both games back on their own mods
    except Exception as e: print("restart after the test:", e)

failed = [n for n, ok in VERDICTS if not ok]
print("VERDICT:", "PASS" if not failed else "FAIL - " + "; ".join(failed), flush=True)
sys.exit(1 if failed else 0)
