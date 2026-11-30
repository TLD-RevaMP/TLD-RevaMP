#!/usr/bin/env python3
"""Draws the Mods screen's Versions icon (src/TLDRevamp/Assets/VersionsIcon.png): a circle that is an arrow going back
(anticlockwise), open at the upper left, with the arrowhead on the circle line so it doesn't add to the icon's width.
No letter: the V is the button's own text in the game's font (ModsScreen.VersionIcon.cs). White mask on transparent,
256 px, nothing but image data (tools/privacy_scan.py checks that). Needs Pillow.

  py -3 tools/versionsicon.py [out.png] [preview.png]"""
import math
import sys
from pathlib import Path

from PIL import Image, ImageDraw

S = 1024; cx = cy = S / 2              # drawn at 4x, scaled down to 256
R, STROKE = 392, 88                    # ring centre line radius, ring stroke (22 px at 256)
HEAD_HALF, HEAD_LEN = 125, 188         # arrowhead half-width across the ring, length along the tangent
HEAD_AT, ARC_END = 135, 190            # math degrees: the arc meets the arrowhead's base here; the arc's free end


def pt(theta, r):
    t = math.radians(theta)
    return (cx + r * math.cos(t), cy - r * math.sin(t))


def draw():
    im = Image.new("L", (S, S), 0); d = ImageDraw.Draw(im)
    # the ring as one polygon: outer edge from the arrowhead clockwise (decreasing angle) to the free end, inner edge
    # back. Its end at HEAD_AT is a radial cut, the same line as the arrowhead's base, so the two meet without a notch.
    steps = 720; a0, a1 = HEAD_AT, ARC_END - 360
    angles = [a0 + (a1 - a0) * i / steps for i in range(steps + 1)]
    d.polygon([pt(a, R + STROKE / 2) for a in angles] + [pt(a, R - STROKE / 2) for a in reversed(angles)], fill=255)
    fx, fy = pt(ARC_END, R)            # round cap on the free end
    d.ellipse([fx - STROKE / 2, fy - STROKE / 2, fx + STROKE / 2, fy + STROKE / 2], fill=255)
    # arrowhead: an even triangle, base square to the ring at HEAD_AT and centred on its line, tip straight along the
    # anticlockwise tangent
    t = math.radians(HEAD_AT)
    tan = (-math.sin(t), -math.cos(t))  # anticlockwise on screen (y down)
    rad = (math.cos(t), -math.sin(t))   # outward on screen
    bx, by = pt(HEAD_AT, R)
    d.polygon([(bx + rad[0] * HEAD_HALF, by + rad[1] * HEAD_HALF), (bx - rad[0] * HEAD_HALF, by - rad[1] * HEAD_HALF),
               (bx + tan[0] * HEAD_LEN, by + tan[1] * HEAD_LEN)], fill=255)
    return im.resize((256, 256), Image.LANCZOS)


def main():
    root = Path(__file__).resolve().parent.parent
    out_path = Path(sys.argv[1]) if len(sys.argv) > 1 else root / "src" / "TLDRevamp" / "Assets" / "VersionsIcon.png"
    mask = draw()
    out = Image.new("RGBA", (256, 256), (255, 255, 255, 0)); out.putalpha(mask)
    out.save(out_path)
    print("wrote", out_path, "ink bbox", mask.point(lambda v: 255 if v > 128 else 0).getbbox())
    if len(sys.argv) > 2:              # preview: the in-game ink on the button colour, big and at 42 px
        pv = Image.new("RGB", (256 + 20 + 42, 256), (0xE7, 0xDC, 0xAD))
        pv.paste(Image.new("RGB", (256, 256), (0x48, 0x42, 0x3C)), (0, 0), mask)
        pv.paste(Image.new("RGB", (42, 42), (0x48, 0x42, 0x3C)), (276, 107), mask.resize((42, 42), Image.LANCZOS))
        pv.save(sys.argv[2])


if __name__ == "__main__":
    main()
