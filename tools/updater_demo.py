#!/usr/bin/env python3
"""A hands-on demo of the RevaMP updater for a person (docs/RELEASE-CHECKLIST.md), on a test copy of the game with a test key.
tools/updater_test.py checks the same flow by script; here a person clicks through it.

  python3 tools/updater_demo.py prepare --target <folder on the machine that runs the game> [--out <local folder>]
      builds the running version A (default 0.70.0) and a newer B (0.70.1) with a fresh test key (never in a release), writes
      A's files, B's zip and a signed manifest (file:// URLs under --target) into --out, and the script itself as demo.py.
      Needs dotnet; run it where the code is built. The test key stays in --out/test.key: don't copy that file anywhere.
  python3 demo.py reset --game <the copy's game folder>
      (on the machine with the game: needs only Python 3) puts A's files in the copy, clears the updater's state and points the
      updater at the demo manifest, so the demo starts again from the first question.

The steps for the person are in docs/RELEASE-CHECKLIST.md ("Updater demo").
"""
import argparse, datetime, hashlib, json, pathlib, re, shutil, subprocess, sys, zipfile

ROOT = pathlib.Path(__file__).resolve().parent.parent
PLUGIN = "BepInEx/plugins/TLDRevamp/TLDRevamp.dll"
PRELOADER = "BepInEx/patchers/TLDRevamp/TLDRevamp.Preloader.dll"
NOTES = ("Demo update from tools/updater_demo.py: nothing here is a real release. The question you see is the one a player "
         "gets, with the notes from the release's update file.")


def sha(b): return hashlib.sha256(b).hexdigest()


def build(proj, out, extra=()):
    r = subprocess.run(["dotnet", "build", str(ROOT / proj), "-c", "Release", "-nologo", "-v", "q", "-o", str(out), *extra],
                       capture_output=True, text=True)
    if r.returncode != 0: sys.exit(f"build {proj} failed:\n{r.stdout[-3000:]}")


def prepare(a):
    sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
    import updatesign
    out = pathlib.Path(a.out).resolve()
    if ROOT in out.parents or out == ROOT: sys.exit("--out must be outside the repository (the test key lives there)")
    if out.exists(): sys.exit(f"{out} exists: give a new folder")
    tgt = a.target.rstrip("/")
    out.mkdir(parents=True)
    key = out / "test.key"
    updatesign.main(["keygen", str(key)])
    pub = updatesign.public_key(bytes.fromhex(key.read_text().strip())).hex()
    protocol = int(re.search(r"const ushort Version = (\d+)", (ROOT / "src/TLDRevamp/Net/Protocol.cs").read_text()).group(1))
    print(f"building {a.version_a} and {a.version_b} with the test key", flush=True)
    for v, name in ((a.version_a, "a"), (a.version_b, "b")):
        for proj in ("src/TLDRevamp/TLDRevamp.csproj", "src/TLDRevamp.Preloader/TLDRevamp.Preloader.csproj"):
            build(proj, out / name, (f"-p:RevampVersion={v}", f"-p:UpdaterTestKey={pub}"))
    for proj in ("src/TLDRevamp.Dev/TLDRevamp.Dev.csproj", "src/TLDLoaderShim/TLDLoaderShim.csproj"):
        build(proj, out / "other")
    files = out / "files"   # what A's game folder gets (RevaMP's plugin folder; the rest of the copy stays)
    for src, dst in ((out / "a/TLDRevamp.dll", PLUGIN), (out / "a/TLDRevamp.Preloader.dll", PRELOADER),
                     (out / "a/TLDRevamp.Multiplayer.dll", "BepInEx/plugins/TLDRevamp/TLDRevamp.Multiplayer.dll"),
                     (out / "other/TLDRevamp.Dev.dll", "BepInEx/plugins/TLDRevamp/TLDRevamp.Dev.dll"),
                     (out / "other/TLDLoader.dll", "BepInEx/plugins/TLDRevamp/TLDLoader.dll")):
        (files / dst).parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(src, files / dst)
    pb, xb = (out / "b/TLDRevamp.dll").read_bytes(), (out / "b/TLDRevamp.Preloader.dll").read_bytes()
    z = out / f"TLD-RevaMP-{a.version_b}.zip"
    with zipfile.ZipFile(z, "w", zipfile.ZIP_DEFLATED) as f:
        f.writestr(PLUGIN, pb); f.writestr(PRELOADER, xb)
    m = {"format": 1, "seq": 1, "issued": datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
         "release": {"version": a.version_b, "protocol": protocol, "savesChanged": False, "notes": NOTES,
                     "zip": "file:///Z:" + f"{tgt}/{z.name}", "size": z.stat().st_size, "sha256": sha(z.read_bytes()),
                     "files": [{"path": PLUGIN, "sha256": sha(pb)}, {"path": PRELOADER, "sha256": sha(xb)}]},
         "withdrawn": []}
    (out / "update.json").write_text(json.dumps(m) + "\n")
    updatesign.main(["sign", str(key), str(out / "update.json")])
    (out / "demo-target.txt").write_text(tgt + "\n")
    shutil.copy2(__file__, out / "demo.py")
    print(f"\nready in {out}\ncopy it WITHOUT test.key to {tgt} on the machine with the game, then run there:\n"
          f"  python3 {tgt}/demo.py reset --game <the copy's game folder>")


def set_cfg(cfg, section, values):
    txt = cfg.read_text() if cfg.exists() else ""
    crlf = "\r\n" in txt
    txt = txt.replace("\r\n", "\n")
    m = re.search(rf"(?ms)^\[{section}\]\n(.*?)(?=^\[|\Z)", txt)
    body = m.group(1) if m else ""
    for k, v in values.items():
        body = re.sub(rf"(?m)^{k} = .*\n?", "", body)
        body = f"{k} = {v}\n" + body
    txt = txt[:m.start(1)] + body + txt[m.end(1):] if m else txt.rstrip("\n") + f"\n\n[{section}]\n{body}"
    cfg.write_bytes((txt.replace("\n", "\r\n") if crlf else txt).encode())


def reset(a):
    here = pathlib.Path(__file__).resolve().parent
    g = pathlib.Path(a.game).resolve()
    if "steamapps" in g.parts or not (g.parent / "copy.json").exists():
        sys.exit("give an own test copy's game folder (<copies>/<name>/game), never a Steam install")
    if not (here / "files").is_dir() or not (here / "update.json").exists(): sys.exit("run this from the prepared demo folder")
    for p in (g / "TheLongDrive.exe", g / "BepInEx"):
        if not p.exists(): sys.exit(f"{p} is missing: not a game folder")
    shutil.rmtree(g / "BepInEx/revamp-update", ignore_errors=True)
    for f in (here / "files").rglob("*"):
        if f.is_file():
            d = g / f.relative_to(here / "files")
            d.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(f, d)
    set_cfg(g / "BepInEx/config/tldrevamp.core.cfg", "Updates", {"Enabled": "true", "ManifestUrl": "file:///Z:" + str(here / "update.json")})
    print(f"{g}: back on the running version, the updater pointed at {here / 'update.json'}")


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = ap.add_subparsers(dest="cmd", required=True)
    p = sub.add_parser("prepare"); p.set_defaults(fn=prepare)
    p.add_argument("--target", required=True, help="the folder the demo files will sit in on the machine with the game")
    p.add_argument("--out", default=None); p.add_argument("--version-a", default="0.70.0"); p.add_argument("--version-b", default="0.70.1")
    r = sub.add_parser("reset"); r.set_defaults(fn=reset)
    r.add_argument("--game", required=True)
    a = ap.parse_args()
    if a.cmd == "prepare" and not a.out: sys.exit("give --out")
    a.fn(a)


if __name__ == "__main__":
    main()
