#!/usr/bin/env python3
"""Make a mod's pictures for the Mods list's catalog (packaging/mods.json; docs/MODDING-MULTIPLAYER.md, "Mod pictures").

  tools/modimages.py <mod id> <icon picture> <screenshot>... [--captions "first|second|..."]
                     [--out DIR] [--base URL]

Reads your pictures (any size, PNG or JPEG), writes the catalog's versions into DIR/<mod id>/ and prints the lines to
put in the mod's catalog entry:
  - icon.png: the icon, cut to the middle square and scaled to 256x256;
  - 1.jpg ... 6.jpg: the screenshots, scaled to fit 1920x1080 (never up), JPEG, each at most 1 MB;
  - nothing of the originals' metadata: EXIF and the like can carry a camera, a place or a user name.
Each picture's address is --base + "<mod id>/<file>" (default: a relative path, read against the catalog's
"imageBase", else the catalog's own address: keep it relative and let imageBase say where the pictures are kept), with
its sha256 and size, which the game checks before showing it. Needs Pillow (pip install pillow).
The pictures must show the mod itself in the game: no adverts, no other mods' work (docs/CONTRIBUTING.md)."""
import argparse, hashlib, io, json, pathlib, re, sys

ICON_SIDE = 256
SHOT_W, SHOT_H = 1920, 1080
MAX_ICON_BYTES = 256 * 1024
MAX_SHOT_BYTES = 1024 * 1024
MAX_SHOTS = 6
MAX_CAPTION = 80


def fail(msg):
    print("modimages: " + msg, file=sys.stderr)
    sys.exit(1)


def load(path):
    from PIL import Image, ImageOps
    try:
        im = Image.open(path)
        im = ImageOps.exif_transpose(im)   # turned as the camera meant, before the metadata goes
    except (OSError, ValueError) as e:
        fail(f"{path}: not a picture ({e})")
    return im.convert("RGB") if im.mode not in ("RGB", "RGBA") else im


def icon(path):
    from PIL import Image
    im = load(path)
    side = min(im.size)
    left, top = (im.width - side) // 2, (im.height - side) // 2
    im = im.crop((left, top, left + side, top + side))
    if side > ICON_SIDE: im = im.resize((ICON_SIDE, ICON_SIDE), Image.LANCZOS)
    if side < 64: fail(f"{path}: the icon is {side} px: give at least 64 (256 is best)")
    out = io.BytesIO()
    im.save(out, "PNG", optimize=True)   # a fresh file: no text chunks, no EXIF
    data = out.getvalue()
    if len(data) > MAX_ICON_BYTES: fail(f"{path}: the icon is still {len(data) // 1024} KB as a PNG (at most 256)")
    return data


def shot(path):
    from PIL import Image
    im = load(path).convert("RGB")
    k = min(1.0, SHOT_W / im.width, SHOT_H / im.height)
    if k < 1.0: im = im.resize((round(im.width * k), round(im.height * k)), Image.LANCZOS)
    if im.width < 640 or im.height < 360: fail(f"{path}: {im.width}x{im.height} is too small (at least 640x360; 1920x1080 is best)")
    for quality in (88, 84, 80, 75, 70):
        out = io.BytesIO()
        im.save(out, "JPEG", quality=quality, optimize=True)   # no exif= given: none written
        data = out.getvalue()
        if len(data) <= MAX_SHOT_BYTES: return data
    fail(f"{path}: still over 1 MB as a JPEG at quality 70")


def main():
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("id"); ap.add_argument("icon"); ap.add_argument("shots", nargs="*")
    ap.add_argument("--captions", default="", help='"first|second|..." one per screenshot (at most 80 characters each)')
    ap.add_argument("--out", default="mod-images"); ap.add_argument("--base", default="")
    a = ap.parse_args()
    if not re.fullmatch(r"[A-Za-z0-9_.-]{1,64}", a.id) or a.id.startswith("."): fail("the mod id must be its catalog id (letters, digits, . _ -)")
    if len(a.shots) > MAX_SHOTS: fail(f"at most {MAX_SHOTS} screenshots")
    if a.base and (not a.base.startswith("https://") or "?" in a.base or "#" in a.base or not a.base.endswith("/")):
        fail("--base must be an https folder ending in / (no query)")
    captions = [c.strip() for c in a.captions.split("|")] if a.captions else []
    if len(captions) > len(a.shots): fail("more captions than screenshots")
    for c in captions:
        if len(c) > MAX_CAPTION: fail(f"caption over {MAX_CAPTION} characters: {c[:40]}...")
    try:
        import PIL  # noqa: F401
    except ImportError:
        fail("needs Pillow: pip install pillow")

    folder = pathlib.Path(a.out) / a.id
    folder.mkdir(parents=True, exist_ok=True)
    entry = {}
    data = icon(a.icon)
    (folder / "icon.png").write_bytes(data)
    entry.update(icon=f"{a.base}{a.id}/icon.png", iconSha256=hashlib.sha256(data).hexdigest(), iconSize=len(data))
    shots = []
    for i, path in enumerate(a.shots):
        data = shot(path)
        name = f"{i + 1}.jpg"
        (folder / name).write_bytes(data)
        s = {"url": f"{a.base}{a.id}/{name}", "sha256": hashlib.sha256(data).hexdigest(), "size": len(data)}
        if i < len(captions) and captions[i]: s["caption"] = captions[i]
        shots.append(s)
    if shots: entry["screenshots"] = shots
    print(f"wrote {folder}: icon.png" + "".join(f", {i + 1}.jpg" for i in range(len(shots))), file=sys.stderr)
    print(json.dumps(entry, indent=2))


if __name__ == "__main__":
    main()
