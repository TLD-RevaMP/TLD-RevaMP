#!/usr/bin/env python3
"""Sign a RevaMP release that tools/fixrelease.py prepared (docs/RELEASE-CHECKLIST.md). Run by a maintainer, with their own
key (tools/updatekey.py); asks its passphrase. Publishes nothing itself: it prints the publish steps to run after.

  python tools/signrelease.py <version> [--key <key file>] [--out <folder>]

Signs <out>/<version>/update.json (the release the updater offers) and packaging/mods.json (the mod catalog), writing
update.json.sig and packaging/mods.json.sig. Refuses when the key isn't one compiled into RevaMP, or when the zip changed
since fixrelease.py made the manifest.
"""
import argparse, hashlib, json, pathlib, sys
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import updatesign, updatekey, fixrelease

ROOT = pathlib.Path(__file__).resolve().parent.parent


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("version")
    ap.add_argument("--key", type=pathlib.Path, default=updatekey.default_path())
    ap.add_argument("--out", type=pathlib.Path, default=ROOT / "dist/release")
    a = ap.parse_args()
    d = a.out / a.version
    man = d / "update.json"
    if not man.exists(): sys.exit(f"{man} is missing: run tools/fixrelease.py first")
    m = json.loads(man.read_text())
    if m["release"]["version"] != a.version: sys.exit("update.json is for " + m["release"]["version"])
    zip_path = d / f"TLD-RevaMP-{a.version}.zip"
    data = zip_path.read_bytes()
    if hashlib.sha256(data).hexdigest() != m["release"]["sha256"] or len(data) != m["release"]["size"]:
        sys.exit("the zip differs from update.json: run tools/fixrelease.py again")
    pub = updatekey.public(a.key).hex()
    compiled = {k.lower(): w for w, k in fixrelease.maintainer_keys()}
    if pub not in compiled: sys.exit(f"refused: the key {pub[:16]}... is not compiled into RevaMP (Updater.UpdateKeys.Maintainers)")
    try: secret = updatekey.open_key(a.key, updatekey.ask(f"Passphrase for {compiled[pub]}'s key: "))
    except ValueError as e: sys.exit(str(e))
    for f in (man, ROOT / "packaging/mods.json"):
        sig = updatesign.sign(secret, f.read_bytes())
        assert updatesign.verify(bytes.fromhex(pub), f.read_bytes(), sig)
        pathlib.Path(str(f) + ".sig").write_text(sig.hex() + "\n")
        print(f"signed {f.relative_to(ROOT) if ROOT in f.parents else f}")
    v = a.version
    print(f"""
Signed by {compiled[pub]}. To publish (each step by hand, in this order):
  1. git add packaging/mods.json.sig && git commit -m "Mod catalog: signed for {v}"   (then tag that commit)
  2. git tag v{v} && git push origin dev v{v}
  3. gh release create v{v} --target dev --title "TLD RevaMP {v}" --notes-file <notes.md> --latest \\
       {zip_path} {d / 'SHA256SUMS'}
  4. copy {man} and {man}.sig to packaging/update.json and packaging/update.json.sig, commit, push dev
     (only now does the updater offer {v}: the release's zip must exist before the manifest names it)
  5. python3 tools/validate_manifest.py --pubkey <each maintainer key>   and   python3 tools/releasemain.py after merging dev into main""")
    return 0


if __name__ == "__main__":
    sys.exit(main())
