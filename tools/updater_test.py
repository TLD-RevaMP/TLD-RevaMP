#!/usr/bin/env python3
"""The RevaMP updater in the real game (docs/plans/AUTO-UPDATE-PLAN.md), on an own test copy with a test key.

  TLD_DIR=.../UpdaterM1/game TLD_TEST_COMPAT=.../UpdaterM1/compat TLD_BRIDGE_PORT=27417 python3 tools/updater_test.py

Builds the running version A (0.69.5) and three releases signed with a fresh test key (compiled into every build here
with -p:UpdaterTestKey, never into a release): B 0.69.6 (good), C 0.69.7 (its TLDRevamp.dll cut in half: never reaches
the main menu), E 0.69.8 (good). The manifest and zips are files (file:// URLs); nothing is published. Starts:
  1  A, offered B: the question shows; Later: nothing downloaded
  2  A, offered B again: Update: the zip is checked and RevaMP's two files staged (the zip's winhttp.dll ignored)
  3  the preloader puts B in place before it loads; the main menu marks the trial ok
  4  B: the trial is over, the previous files kept; offered C: Update
  5, 6  C put in place, fails to load: no main menu (two trial starts)
  7  the preloader rolls back to B, C skipped; the notice shows; offered E: Skip this version
  8  B: nothing asked (E skipped); an older manifest and one signed by another key are ignored
  9  HTTPS timings: the manifest URL pointed at raw.githubusercontent.com, read twice in one run, then another host
  10 HTTPS timing: the first request of a run made from the main menu instead of while the game loads
  11 the join-error panel: Update to join only for a newer host (0.69.9); pressing it asks about that version: Update
  12 F 0.69.9 in place; the manifest now withdraws 0.69.9: Go back
  13 back on 0.69.6 (the trial passed and the go-back ran in the same start), told so; 0.69.9 skipped; a skipped version
     stays quiet at start but Check for an update now offers it; Settings > Revamp > Updates
  14 the check at start switched off: nothing at start, Check for an update now still offers the newest
The copy gets its original DLLs and settings back at the end.
"""
import argparse, datetime, hashlib, json, pathlib, re, shutil, subprocess, sys, time, zipfile
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import tldenv, game, updatesign
from bench import Bridge

ROOT = pathlib.Path(__file__).resolve().parent.parent
PLUGIN = "BepInEx/plugins/TLDRevamp/TLDRevamp.dll"
PRELOADER = "BepInEx/patchers/TLDRevamp/TLDRevamp.Preloader.dll"
RAW = "https://raw.githubusercontent.com/TLD-RevaMP/TLD-RevaMP/refs/heads/dev/packaging/mods.json"
OTHER_HOST = "https://api.github.com/zen"   # another host, for the timing of a new TLS connection later in a run
VERDICTS = []


def verdict(name, ok, detail=""):
    VERDICTS.append((name, ok))
    print(("PASS " if ok else "FAIL ") + name + (f"  ({detail})" if detail else ""), flush=True)


def sha(b): return hashlib.sha256(b).hexdigest()
def uri(p): return "file:///Z:" + str(p)   # the game runs under Proton: / is drive Z:


def build(work, name, version, pub):
    out = work / name
    for proj in ("src/TLDRevamp/TLDRevamp.csproj", "src/TLDRevamp.Preloader/TLDRevamp.Preloader.csproj"):
        r = subprocess.run(["dotnet", "build", str(ROOT / proj), "-c", "Release", "-nologo", "-v", "q", "-o", str(out),
                            f"-p:RevampVersion={version}", f"-p:UpdaterTestKey={pub}"], capture_output=True, text=True)
        if r.returncode != 0: sys.exit(f"build {name} failed:\n{r.stdout[-3000:]}")
    return out / "TLDRevamp.dll", out / "TLDRevamp.Preloader.dll"


def release(work, version, plugin, pre, broken=False):
    pb, xb = plugin.read_bytes(), pre.read_bytes()
    if broken: pb = pb[:len(pb) // 2]
    z = work / f"TLD-RevaMP-{version}.zip"
    with zipfile.ZipFile(z, "w", zipfile.ZIP_DEFLATED) as f:
        f.writestr(PLUGIN, pb); f.writestr(PRELOADER, xb); f.writestr("winhttp.dll", b"not RevaMP's: the updater must leave it")
    return {"zip": uri(z), "size": z.stat().st_size, "sha256": sha(z.read_bytes()),
            "files": [{"path": PLUGIN, "sha256": sha(pb)}, {"path": PRELOADER, "sha256": sha(xb)}]}


def publish(work, seq, version, rel, key, notes="Test release for tools/updater_test.py."):
    m = {"format": 1, "seq": seq, "issued": datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
         "release": dict(version=version, protocol=64, savesChanged=False, notes=notes, **rel), "withdrawn": []}
    p = work / "update.json"
    p.write_text(json.dumps(m) + "\n")
    updatesign.main(["sign", str(key), str(p)])


def set_cfg(cfg, section, values):
    txt = cfg.read_text() if cfg.exists() else ""
    m = re.search(rf"(?ms)^\[{section}\]\n(.*?)(?=^\[|\Z)", txt)
    body = m.group(1) if m else ""
    for k, v in values.items():
        body = re.sub(rf"(?m)^{k} = .*\n?", "", body)
        body = f"{k} = {v}\n" + body
    txt = txt[:m.start(1)] + body + txt[m.end(1):] if m else txt.rstrip("\n") + f"\n\n[{section}]\n{body}"
    cfg.write_text(txt)


def launch(timeout):
    """game.launch, but a launch the admission broker refused (memory pressure: the machine is busy) is waited out and tried
    again, up to 20 minutes: a refused launch is not a start of the version under test."""
    deadline = time.monotonic() + 1200
    while True:
        try: return game.launch(timeout=timeout)
        except RuntimeError as e:
            if "admission broker" not in str(e) or time.monotonic() > deadline: raise
            print("  the machine is busy (admission broker): trying the launch again in 30 s", flush=True)
            time.sleep(30)


def stop():
    """Quit this copy's game: wait for one already exiting, then quit it through its bridge, or end it by its lease (a start
    whose RevaMP never loaded has no bridge; one exiting may already have given its lease back)."""
    deadline = time.monotonic() + 30
    while game.running() and time.monotonic() < deadline: time.sleep(1)
    if not game.running(): return
    try: game.quit_game()
    except (RuntimeError, OSError, ConnectionError):
        try: game.kill_prefix()
        except RuntimeError as e: print("  !! could not end the game: " + str(e), flush=True)


def until(fn, timeout=40, step=0.5):
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        v = fn()
        if v: return v
        time.sleep(step)
    return fn()


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--work", help="folder for the test key, builds and releases (default: next to the copy's game)")
    a = ap.parse_args()
    g = tldenv.GAME_DIR
    if "steamapps" in g.parts or not (g.parent / "copy.json").exists():
        sys.exit("run this on an own test copy (TLD_DIR=<copies>/<name>/game), never a Steam install")
    work = pathlib.Path(a.work).resolve() if a.work else g.parent / "updater-test"
    if ROOT in work.parents or work == ROOT: sys.exit("--work must be outside the repository (the test key lives there)")
    if game.running(): sys.exit("this copy's game is running; quit it first")
    if work.exists():
        if a.work: sys.exit(f"{work} exists: give a new folder (this tool deletes it afterwards)")
        shutil.rmtree(work)
    work.mkdir(parents=True)
    key, other = work / "test.key", work / "other.key"
    updatesign.main(["keygen", str(other)])
    updatesign.main(["keygen", str(key)])
    pub = updatesign.public_key(bytes.fromhex(key.read_text().strip())).hex()
    print("building A 0.69.5, B 0.69.6, C 0.69.7, E 0.69.8, F 0.69.9 with the test key", flush=True)
    A = build(work, "a", "0.69.5", pub); B = build(work, "b", "0.69.6", pub)
    C = build(work, "c", "0.69.7", pub); E = build(work, "e", "0.69.8", pub); F = build(work, "f", "0.69.9", pub)
    relB, relC, relE = release(work, "0.69.6", *B), release(work, "0.69.7", *C, broken=True), release(work, "0.69.8", *E)
    relF = release(work, "0.69.9", *F)
    upd, cfg, log = g / "BepInEx/revamp-update", g / "BepInEx/config/tldrevamp.core.cfg", g / "BepInEx/LogOutput.log"
    keep = work / "copy-originals"; keep.mkdir()
    for rel in (PLUGIN, PRELOADER, "winhttp.dll"): shutil.copy2(g / rel, keep / pathlib.Path(rel).name)
    cfg_before = cfg.read_text() if cfg.exists() else None
    winhttp = sha((g / "winhttp.dll").read_bytes())
    try:
        shutil.copy2(A[0], g / PLUGIN); shutil.copy2(A[1], g / PRELOADER)
        shutil.rmtree(upd, ignore_errors=True)
        set_cfg(cfg, "Updates", {"Enabled": "true", "ManifestUrl": uri(work / "update.json")})
        publish(work, 1, "0.69.6", relB, key)

        def start(label, timeout=150):
            print(f"--- start {label}", flush=True)
            launch(timeout)
            b = Bridge()
            until(lambda: b("get TLDRevamp.Updater.UpdateCheck.Status")["value"] not in ("checking", "waiting for the main menu", None), 40)
            return b
        status = lambda b: b("get TLDRevamp.Updater.UpdateCheck.Status")["value"]
        question = lambda b: b("get TLDRevamp.Net.ModsScreen.Question")["value"] or ""
        version = lambda b: b("get TLDRevamp.Plugin.Version")["value"]

        b = start("1: offered 0.69.6, Later")
        q = until(lambda: question(b), 30)
        verdict("1: running 0.69.5 asks about 0.69.6 on the main menu", version(b) == "0.69.5" and "0.69.6 is available" in q, q[:90])
        b("call TLDRevamp.Net.ModsScreen.AnswerChoice 1")
        verdict("1: Later downloads nothing", status(b).startswith("later") and not (upd / "staged").exists(), status(b))
        game.quit_game()

        b = start("2: offered again, Update")
        verdict("2: asked again after Later", "0.69.6 is available" in until(lambda: question(b), 30))
        b("call TLDRevamp.Net.ModsScreen.AnswerChoice 0")
        st = until(lambda: (s := status(b)).startswith(("staged", "download failed")) and s, 40)
        staged = sorted(str(p.relative_to(upd / "staged")) for p in (upd / "staged").rglob("*") if p.is_file()) if (upd / "staged").exists() else []
        verdict("2: Update stages the signed manifest and RevaMP's two files only", st == "staged 0.69.6" and staged ==
                sorted(["from.txt", "update.json", "update.json.sig", "files/" + PLUGIN, "files/" + PRELOADER]), f"{st}; {staged}")
        verdict("2: the ready question offers Quit now", "is ready" in until(lambda: question(b), 10))
        b("call TLDRevamp.Net.ModsScreen.AnswerChoice 1")
        game.quit_game()

        b = start("3: B put in place at start")
        verdict("3: the new plugin loaded (0.69.6)", version(b) == "0.69.6")
        verdict("3: the preloader logged the swap", "RevaMP 0.69.6 put in place" in log.read_text(errors="replace"))
        verdict("3: the main menu marked the trial ok", until(lambda: (upd / "ok.txt").exists() and (upd / "ok.txt").read_text().strip() == "0.69.6", 20))
        verdict("3: nothing asked: up to date", status(b).startswith("up to date") and not question(b), status(b))
        verdict("3: the zip's winhttp.dll was not used", sha((g / "winhttp.dll").read_bytes()) == winhttp)
        game.quit_game()

        publish(work, 2, "0.69.7", relC, key, notes="A release that never reaches the main menu (test).")
        b = start("4: trial over; offered C, Update")
        verdict("4: the trial is over, the previous files kept", not (upd / "trial.txt").exists()
                and (upd / "previous/before-0.69.6" / PLUGIN).exists() and "reached the main menu: its trial is over" in log.read_text(errors="replace"))
        until(lambda: question(b), 30); b("call TLDRevamp.Net.ModsScreen.AnswerChoice 0")
        verdict("4: C staged", until(lambda: status(b) == "staged 0.69.7", 40), status(b))
        b("call TLDRevamp.Net.ModsScreen.AnswerChoice 1")
        game.quit_game()

        for n in (5, 6):
            print(f"--- start {n}: C (broken) on trial", flush=True)
            try:
                launch(75); came = True
            except RuntimeError:
                came = False
            lt = log.read_text(errors="replace")
            verdict(f"{n}: C never brings RevaMP up (no bridge)", not came)
            verdict(f"{n}: the preloader counted trial start {n - 4}",
                    ("RevaMP 0.69.7 put in place (trial start 1" in lt) if n == 5 else ("RevaMP 0.69.7 on trial, start 2 of 2" in lt))
            stop()

        publish(work, 3, "0.69.8", relE, key)
        b = start("7: rolled back; offered E, Skip")
        lt = log.read_text(errors="replace")
        verdict("7: rolled back to 0.69.6, 0.69.7 skipped", version(b) == "0.69.6" and "the previous version is back" in lt and
                "skip 0.69.7" in (upd / "state.txt").read_text())
        q = until(lambda: question(b), 30)
        verdict("7: the player is told", "did not reach the main menu" in q, q[:90])
        b("call TLDRevamp.Net.ModsScreen.AnswerChoice 0")
        q = until(lambda: "0.69.8" in question(b) and question(b), 30)
        verdict("7: then asked about 0.69.8", "0.69.8 is available" in (q or ""))
        b("call TLDRevamp.Net.ModsScreen.AnswerChoice 2")
        verdict("7: Skip this version", status(b) == "skipped 0.69.8" and "skip 0.69.8" in (upd / "state.txt").read_text(), status(b))
        game.quit_game()

        b = start("8: nothing to ask; old and foreign manifests")
        verdict("8: a skipped version isn't asked again", status(b) == "skipped 0.69.8" and not question(b), status(b))
        publish(work, 1, "0.69.9", relE, key)
        b("call TLDRevamp.Updater.UpdateCheck.CheckNow")
        verdict("8: an older manifest (seq 1 after 3) is ignored", until(lambda: "older manifest" in status(b), 20), status(b))
        publish(work, 9, "0.69.9", relE, other)
        b("call TLDRevamp.Updater.UpdateCheck.CheckNow")
        verdict("8: a manifest signed by another key is ignored", until(lambda: "not signed by a maintainer" in status(b), 20), status(b))
        game.quit_game()

        set_cfg(cfg, "Updates", {"ManifestUrl": RAW})
        b = start("9: HTTPS timings")
        first = until(lambda: (t := b("get TLDRevamp.Updater.UpdateCheck.Timings")["value"]) and t.count(" ms") >= 2 and t, 40)
        b("call TLDRevamp.Updater.UpdateCheck.CheckNow")
        both = until(lambda: (t := b("get TLDRevamp.Updater.UpdateCheck.Timings")["value"]) and t.count(" ms") >= 4 and t, 40)
        print("  HTTPS timings (manifest, then .sig; the second pair read again from the main menu):\n  " + str(both), flush=True)
        verdict("9: HTTPS works from the game (a non-manifest is refused, not crashed on)", "refused" in status(b) or "signature unavailable" in status(b), status(b))
        b("set TLDRevamp.Updater.UpdateCheck.Url.Value " + OTHER_HOST)
        b("call TLDRevamp.Updater.UpdateCheck.CheckNow")
        more = until(lambda: (t := b("get TLDRevamp.Updater.UpdateCheck.Timings")["value"]) and t.count(" ms") >= 5 and t, 40)
        print("  then a host not asked before in this run: " + str(more).split("; ")[4], flush=True)
        game.quit_game()

        # the first HTTPS request of a run made from the main menu, not while the game loads
        set_cfg(cfg, "Updates", {"ManifestUrl": uri(work / "update.json")})
        b = start("10: the first HTTPS request from the main menu")
        until(lambda: question(b) == "" and status(b) not in ("checking", "waiting for the main menu"), 20)
        b("set TLDRevamp.Updater.UpdateCheck.Url.Value " + RAW)
        b("set TLDRevamp.Updater.UpdateCheck.Timings x")
        b("call TLDRevamp.Updater.UpdateCheck.CheckNow")
        late = until(lambda: (t := b("get TLDRevamp.Updater.UpdateCheck.Timings")["value"]) and t.count(" ms") >= 1 and t, 40)
        print("  first HTTPS request of the run, from the main menu: " + str(late).lstrip("x"), flush=True)
        game.quit_game()

        # ---- M2: the settings page, a newer host, a withdrawn release
        publish(work, 4, "0.69.9", relF, key)
        # start 10 set the address at runtime, and BepInEx saved it: the test manifest again
        set_cfg(cfg, "Updates", {"ManifestUrl": uri(work / "update.json")})
        b = start("11: Updates settings; a newer host's refusal offers 0.69.9")
        verdict("11: running 0.69.6", version(b) == "0.69.6")
        q = until(lambda: question(b), 20)
        if q: b("call TLDRevamp.Net.ModsScreen.AnswerChoice 1")      # the plain offer of 0.69.9: Later
        b("mods close"); b("call TLDRevamp.Net.MpScreen.Open")
        # the join-error panel (JoinErrors.ExtraAction): a button only when the host's version is newer
        older = b("mp error show MP-VERSION 0.69.5"); b("mp error ok")
        samebuild = b("mp error show MP-BUILD 0.69.6"); b("mp error ok")
        newer = b("mp error show MP-VERSION 0.69.9")
        verdict("11: Update to join only for a newer host", newer.get("extra") == "Update to join" and not older.get("extra") and not samebuild.get("extra"),
                f"newer {newer.get('extra')}, older {older.get('extra')}, same version other build {samebuild.get('extra')}")
        b("mp error extra")
        q = until(lambda: question(b), 30)
        verdict("11: the refusal's question replaces the multiplayer screen", "The host plays RevaMP 0.69.9" in q and
                b("get TLDRevamp.Net.MpScreen.IsOpen")["value"] is False, q[:90])
        card = b("mods card")
        verdict("11: two buttons for the host's version (Update, Later)", [x["label"] for x in card["buttons"] if x["shown"]] == ["Update", "Later"], json.dumps(card["buttons"]))
        b("call TLDRevamp.Net.ModsScreen.AnswerChoice 0")
        verdict("11: 0.69.9 staged", until(lambda: status(b) == "staged 0.69.9", 40), status(b))
        b("call TLDRevamp.Net.ModsScreen.AnswerChoice 1")
        game.quit_game()

        rel_w = dict(relF)
        m = {"format": 1, "seq": 5, "issued": "2026-12-15T13:00:00Z",
             "release": dict(version="0.69.9", protocol=64, savesChanged=False, notes="Withdrawn (test).", **rel_w), "withdrawn": ["0.69.9"]}
        (work / "update.json").write_text(json.dumps(m) + "\n"); updatesign.main(["sign", str(key), str(work / "update.json")])
        b = start("12: 0.69.9 in place; withdrawn: Go back")
        verdict("12: 0.69.9 loaded", version(b) == "0.69.9")
        q = until(lambda: question(b), 30)
        verdict("12: asked to go back to 0.69.6", "0.69.9 was withdrawn" in q and "Go back to RevaMP 0.69.6" in q, q[:110])
        b("call TLDRevamp.Net.ModsScreen.AnswerChoice 0")
        q = until(lambda: "goes back" in question(b) and question(b), 10)
        verdict("12: told it goes back at the next start", "goes back to RevaMP 0.69.6" in (q or ""))
        b("call TLDRevamp.Net.ModsScreen.AnswerChoice 1")
        verdict("12: the go-back request is on disk", (upd / "goback.txt").exists())
        game.quit_game()

        b = start("13: back on 0.69.6")
        lt = log.read_text(errors="replace")
        verdict("13: the trial passed and the go-back ran in the same start", version(b) == "0.69.6" and "trial is over" in lt and "went back to RevaMP 0.69.6" in lt)
        q = until(lambda: question(b), 20)
        verdict("13: the player is told", "back on RevaMP 0.69.6" in q and "0.69.9 won't be offered again" in q, q[:100])
        b("call TLDRevamp.Net.ModsScreen.AnswerChoice 0")
        verdict("13: 0.69.9 skipped", "skip 0.69.9" in (upd / "state.txt").read_text())
        publish(work, 6, "0.69.8", relE, key)
        b("call TLDRevamp.Updater.UpdateCheck.CheckNow")
        verdict("13: the check at start stays quiet about the skipped 0.69.8", until(lambda: status(b) == "skipped 0.69.8", 20) and not question(b), status(b))
        b("call TLDRevamp.Updater.UpdateCheck.CheckByPlayer")
        q = until(lambda: question(b), 20)
        verdict("13: Check for an update now offers it anyway", "0.69.8 is available" in q, q[:80])
        b("call TLDRevamp.Net.ModsScreen.AnswerChoice 1")
        b("mods close")
        verdict("13: Settings > Revamp > Updates opens", b("call TLDRevamp.RevampMenu.OpenPage Updates")["value"] is True)
        time.sleep(1); print("  " + json.dumps(b("shot updates-settings")), flush=True)
        game.quit_game()

        set_cfg(cfg, "Updates", {"Enabled": "false"})
        b = start("14: the check at start off; Check for an update now still works")
        verdict("14: nothing checked or asked at start", status(b) == "the check at start is off" and not until(lambda: question(b), 8), status(b))
        b("call TLDRevamp.Updater.UpdateCheck.CheckByPlayer")
        q = until(lambda: question(b), 20)
        verdict("14: Check for an update now offers the newest (0.69.8)", "0.69.8 is available" in q, q[:80])
        b("call TLDRevamp.Net.ModsScreen.AnswerChoice 1")
        b("mods close")
        verdict("14: Settings > Revamp > Updates is there with the switch off", b("call TLDRevamp.RevampMenu.OpenPage Updates")["value"] is True)
        time.sleep(1); print("  " + json.dumps(b("shot updates-settings-off")), flush=True)
        game.quit_game()
    finally:
        try: stop()
        except Exception as e: print("  !! stopping the game: " + str(e), flush=True)   # the copy is put back regardless
        shutil.copy2(keep / "TLDRevamp.dll", g / PLUGIN); shutil.copy2(keep / "TLDRevamp.Preloader.dll", g / PRELOADER)
        shutil.copy2(keep / "winhttp.dll", g / "winhttp.dll")
        if cfg_before is not None: cfg.write_text(cfg_before)
        shutil.rmtree(upd, ignore_errors=True)
        shutil.rmtree(work, ignore_errors=True)   # the test keys go with it
    fails = sum(1 for _, ok in VERDICTS if not ok)
    print(f"{len(VERDICTS) - fails}/{len(VERDICTS)} PASS")
    return 0 if fails == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
