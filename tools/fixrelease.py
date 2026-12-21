#!/usr/bin/env python3
"""The release gate (docs/plans/AUTO-UPDATE-PLAN.md, "Release side"; docs/RELEASE-CHECKLIST.md). Checks, tests, builds and
prepares a RevaMP release; publishes nothing (tools/signrelease.py signs it, a maintainer publishes).

  TLD_DIR=<a game copy with the official BepInEx> python3 tools/fixrelease.py --notes <notes.md> [--saves-changed]
                                                                              [--skip-tests] [--out <folder>]

Every step says PASS, FAIL or NOTE and the run goes on, so one run shows everything that is missing; exit 1 if any FAIL.
Writes <out>/<version>/ (default dist/release/): TLD-RevaMP-<version>.zip, SHA256SUMS, update.json (unsigned), SUMMARY.txt.
"""
import argparse, hashlib, json, pathlib, re, subprocess, sys, zipfile
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import updatesign

ROOT = pathlib.Path(__file__).resolve().parent.parent
REPO_URL = "https://github.com/TLD-RevaMP/TLD-RevaMP"
ROOTS = ("BepInEx/plugins/TLDRevamp/", "BepInEx/patchers/TLDRevamp/")
RESULTS = []


def step(name, ok, detail=""):
    word = "PASS" if ok is True else "FAIL" if ok is False else "NOTE"
    RESULTS.append((word, name, detail))
    print(f"{word} {name}" + (f"  ({detail})" if detail else ""), flush=True)


def run(cmd, timeout=3600, **kw):
    return subprocess.run(cmd, cwd=ROOT, capture_output=True, text=True, timeout=timeout, **kw)


def numeric(v):
    m = re.match(r"(\d+)\.(\d+)\.(\d+)", v or "")
    return tuple(int(x) for x in m.groups()) if m else None


def maintainer_keys():
    """(who, hex) for each key compiled into Updater.UpdateKeys.Maintainers (commented lines are not keys)"""
    src = (ROOT / "src/TLDRevamp/Updater/UpdateManifest.cs").read_text()
    block = src[src.index("Maintainers ="):]
    block = block[:block.index("};")]
    return [(m.group(1), m.group(2)) for m in re.finditer(r'(?m)^\s*new\[\]\s*\{\s*"([^"]+)"\s*,\s*"([0-9a-fA-F]+)"\s*\}', block)]


def allowed(path):
    for r in ROOTS:
        if path.startswith(r):
            name = path[len(r):]
            return len(name) > 4 and "/" not in name and not name.startswith(".") and name.lower().endswith(".dll")
    return False


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--notes", type=pathlib.Path, help="the release notes for players (markdown); its first paragraph goes in the update question")
    ap.add_argument("--saves-changed", action="store_true", help="this release changes the save format (Go back is refused after it)")
    ap.add_argument("--skip-tests", action="store_true", help="skip the unit suite and the tool tests (a quick look only)")
    ap.add_argument("--out", type=pathlib.Path, default=ROOT / "dist/release")
    a = ap.parse_args()

    version = re.search(r'BaseVersion = "([^"]+)"', (ROOT / "src/TLDRevamp/Plugin.cs").read_text()).group(1)
    protocol = int(re.search(r"const ushort Version = (\d+)", (ROOT / "src/TLDRevamp/Net/Protocol.cs").read_text()).group(1))
    print(f"RevaMP {version}, protocol {protocol}\n", flush=True)

    # ---- the source
    status = run(["git", "status", "--porcelain"]).stdout.strip()
    step("the checkout is clean (a zip from changed files is marked dirty)", not status, status.splitlines()[0] if status else "")
    run(["git", "fetch", "-q", "origin", "--tags"])
    head, dev = run(["git", "rev-parse", "HEAD"]).stdout.strip(), run(["git", "rev-parse", "origin/dev"]).stdout.strip()
    step("HEAD is origin/dev", head == dev or None, "" if head == dev else f"HEAD {head[:7]}, origin/dev {dev[:7]}")
    tags = [t for t in run(["git", "tag", "-l", "v*"]).stdout.split() if numeric(t[1:])]
    latest = max(tags, key=lambda t: numeric(t[1:])) if tags else None
    step(f"version {version} is new (latest tag {latest})", f"v{version}" not in tags and (latest is None or numeric(version) > numeric(latest[1:])),
         "bump BaseVersion in src/TLDRevamp/Plugin.cs" if f"v{version}" in tags else "")

    # ---- the places that name the version and the protocol (docs/CONTRIBUTING.md "Making a release")
    bug = (ROOT / ".github/ISSUE_TEMPLATE/bug_report.yml").read_text()
    step("bug_report.yml's placeholder names it", f'placeholder: "{version}"' in bug)
    nexus = (ROOT / "docs/NEXUS.md").read_text()
    step("docs/NEXUS.md's table names it", f"TLD RevaMP {version}" in nexus and f"TLD-RevaMP-{version}.zip" in nexus)
    proto = (ROOT / "docs/PROTOCOL.md").read_text()
    top = re.search(r"(?m)^## (\d+)\n\n(.*)", proto)
    step(f"PROTOCOL.md: the top number is {protocol}", top is not None and int(top.group(1)) == protocol)
    step(f"PROTOCOL.md: {protocol} is marked \"Released in v{version}\"", top is not None and f"Released in v{version}" in top.group(2))
    step(f"PROTOCOL.md: the carries sentence names v{version}", re.search(rf"v{re.escape(version)} carries {protocol}", proto) is not None)

    # ---- the updater's trust
    keys = maintainer_keys()
    bad = [w for w, k in keys if len(k) != 64 or updatesign._decompress(bytes.fromhex(k)) is None]
    step("maintainers' public keys are compiled in (Updater.UpdateKeys.Maintainers)", bool(keys) and not bad,
         f"{len(keys)} key(s)" + (f", invalid: {', '.join(bad)}" if bad else "") + ("" if keys else ": docs/RELEASE-KEYS.md"))

    # ---- tests
    if a.skip_tests:
        step("unit suite and tool tests", None, "skipped (--skip-tests)")
    else:
        r = run(["bash", "tools/unit/run-all.sh"], timeout=7200)
        last = (r.stdout.strip().splitlines() or ["(no output)"])[-1]
        step("tools/unit/run-all.sh", r.returncode == 0, last)
        tools = ["tools/test_tools.py", "tools/test_cinematic.py", "tools/test_bugrepro.py", "tools/test_validate_manifest.py", "tools/test_updater_testkey.py"]
        r = run([sys.executable, "-m", "unittest"] + [t for t in tools if (ROOT / t).exists()])
        step("tool tests", r.returncode == 0, (r.stderr.strip().splitlines() or [""])[-1])
    r = run([sys.executable, "tools/privacy_scan.py"])
    step("privacy scan", r.returncode == 0, (r.stdout.strip().splitlines() or [""])[-1])
    r = run([sys.executable, "tools/validate_manifest.py", "--quiet"])
    step("mod catalog checks (validate_manifest.py)", r.returncode == 0, (r.stdout.strip().splitlines() or [""])[-1])
    sig = ROOT / "packaging/mods.json.sig"
    if keys and sig.exists():
        r = run([sys.executable, "tools/validate_manifest.py", "--quiet"] + sum((["--pubkey", k] for _, k in keys), []))
        step("the mod catalog's signature", r.returncode == 0)
    else:
        step("the mod catalog's signature", None, "not signed yet: tools/signrelease.py signs packaging/mods.json at release time")

    # ---- the package
    out = a.out / version
    out.mkdir(parents=True, exist_ok=True)
    r = run(["bash", "tools/package.sh"], timeout=1800)
    zip_path = ROOT / f"dist/TLD-RevaMP-{version}.zip"
    step("tools/package.sh (player edition, no test key)", r.returncode == 0 and zip_path.exists(), (r.stderr.strip().splitlines() or [""])[-1][:160])
    if not zip_path.exists():
        return finish(out)
    r = run([sys.executable, "tools/package_audit.py", "--zip", str(zip_path)])
    step("tools/package_audit.py on the zip", r.returncode == 0, (r.stdout.strip().splitlines() or [""])[-1][:160])
    data = zip_path.read_bytes()
    (out / zip_path.name).write_bytes(data)
    zsha = hashlib.sha256(data).hexdigest()
    (out / "SHA256SUMS").write_text(f"{zsha}  {zip_path.name}\n")

    # ---- the update manifest (unsigned: tools/signrelease.py signs it)
    files = []
    with zipfile.ZipFile(zip_path) as z:
        for n in sorted(z.namelist()):
            if allowed(n): files.append({"path": n, "sha256": hashlib.sha256(z.read(n)).hexdigest()})
    step("the zip has RevaMP's plugin and preloader for the updater", any(f["path"].endswith("/TLDRevamp.dll") for f in files) and
         any(f["path"].endswith("/TLDRevamp.Preloader.dll") for f in files), f"{len(files)} file(s)")
    prev = ROOT / "packaging/update.json"
    seq = (json.loads(prev.read_text()).get("seq", 0) if prev.exists() else 0) + 1
    notes = ""
    if a.notes and a.notes.exists():
        notes = a.notes.read_text().strip().split("\n\n")[0].strip()[:2000]
    step("player notes for the update question", bool(notes) or None, "" if notes else "none given (--notes): the question shows no notes")
    if a.notes and a.notes.exists():
        left = re.findall(r"<[A-Z][A-Z ]+>", a.notes.read_text())
        step("the release notes have no placeholder left", not left, ", ".join(sorted(set(left))))
    manifest = {"format": 1, "seq": seq, "issued": run(["git", "log", "-1", "--format=%cI"]).stdout.strip(),
                "release": {"version": version, "protocol": protocol, "savesChanged": a.saves_changed,
                            "zip": f"{REPO_URL}/releases/download/v{version}/{zip_path.name}", "size": len(data), "sha256": zsha,
                            "files": files, "notes": notes},
                "withdrawn": []}
    (out / "update.json").write_text(json.dumps(manifest, indent=1) + "\n")
    step("update.json written (unsigned)", True, f"seq {seq}")

    # ---- what no script can check here
    step("bench: smoke start and the upgrade test (tools/updater_test.py on the test bench)", None, "by hand, before signing")
    step("a maintainer reads the notes and gives the go", None, "then tools/signrelease.py " + version)
    return finish(out)


def finish(out):
    lines = [f"{w} {n}" + (f"  ({d})" if d else "") for w, n, d in RESULTS]
    (out / "SUMMARY.txt").write_text("\n".join(lines) + "\n")
    fails = [n for w, n, _ in RESULTS if w == "FAIL"]
    print(f"\n{len(RESULTS)} steps, {len(fails)} FAIL; summary in {out / 'SUMMARY.txt'}")
    return 1 if fails else 0


if __name__ == "__main__":
    sys.exit(main())
