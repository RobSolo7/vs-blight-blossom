#!/usr/bin/env python3
"""
Draws the crop study's climate picture for the mod database page from the committed study summary,
so it needs no new study run.

Reads:  tools/irrigation-summary.json   (written by tools/irrigation_study.py)
Writes: docs/moddb/climates-1600.png    the best rotation for each climate, what to grow and what to leave out

The rotations and the crops that suit each climate are chosen exactly as for the in-game climate
pages (gen_handbook.climate_guide), so the picture and the handbook always agree.
Usage:  python tools/make_study_images.py
"""
import os, sys
from PIL import Image, ImageDraw

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from gen_handbook import ROOT, CLIMATES, climate_guide, crop_label, load_json5ish
from irrigation_study import pil_font as font

BG, PANEL = (38, 33, 24), (48, 42, 31)
PAPER, MUTED, ACCENT, GREY = (240, 232, 212), (196, 180, 140), (214, 150, 60), (112, 100, 78)
WATER = {"Drained field": (30, 45, 85), "Moist field": (42, 72, 130), "Paddy field": (70, 130, 200)}
# One colour per family, so the same family looks the same in every rotation.
FAMILY = {"spelt": (196, 160, 70), "rye": (196, 160, 70), "rice": (196, 160, 70),
          "cabbage": (110, 150, 80), "turnip": (110, 150, 80),
          "carrot": (200, 120, 60), "parsnip": (200, 120, 60),
          "onion": (160, 100, 150), "soybean": (90, 130, 170), "peanut": (90, 130, 170),
          "pumpkin": (210, 140, 50), "bellpepper": (180, 70, 60), "sunflower": (220, 190, 60),
          "flax": (110, 140, 200), "amaranth": (170, 70, 100), "cassava": (120, 110, 80), "pineapple": (150, 170, 60)}


def wrap(d, text, f, width):
    """Split a comma-separated list into lines that fit width pixels, never inside an item."""
    lines, line = [], ""
    for word in text.split(", "):
        test = (line + ", " + word) if line else word
        if d.textlength(test, font=f) <= width:
            line = test
        else:
            lines.append(line + ",")
            line = word
    return lines + [line] if line else lines


def panel(d, x, y, w, h, clim, c, g, seasons):
    d.rounded_rectangle([x, y, x + w, y + h], radius=10, fill=PANEL)
    r = g["recs"][0]
    d.text((x + 24, y + 18), clim, fill=ACCENT, font=font(30, True))
    d.text((x + 24, y + 58), c["looks"].split(". ")[0] + ".", fill=MUTED, font=font(17))

    # The field: four quarters between two channels, one crop each.
    fx, fy, q = x + 24, y + 104, 66
    water = WATER.get(r["layout"], WATER["Drained field"])
    d.rectangle([fx, fy - 12, fx + 2 * q, fy - 2], fill=water)
    d.rectangle([fx, fy + 2 * q + 2, fx + 2 * q, fy + 2 * q + 12], fill=water)
    for i, crop in enumerate(r["crops"]):
        qx, qy = fx + (i % 2) * q, fy + (i // 2) * q
        d.rectangle([qx, qy, qx + q - 2, qy + q - 2], fill=FAMILY.get(crop, GREY))
        name = crop_label(crop).replace("Bell pepper", "Pepper")
        size = next(s for s in (15, 14, 13, 12, 11) if d.textlength(name, font=font(s, True)) <= q - 8)
        d.text((qx + q / 2 - 1, qy + q / 2 - 1), name, fill=(30, 26, 18), font=font(size, True), anchor="mm")
    d.text((fx + q, fy + 2 * q + 22), r["layout"].lower(), fill=MUTED, font=font(16), anchor="mt")

    # The numbers.
    tx = fx + 2 * q + 30
    d.text((tx, y + 92), f"{r['rotated_vs']:.2f}x", fill=PAPER, font=font(54, True))
    d.text((tx + d.textlength(f"{r['rotated_vs']:.2f}x", font=font(54, True)) + 10, y + 128), "vanilla", fill=PAPER, font=font(20))
    d.text((tx, y + 166), " → ".join(crop_label(cr) for cr in r["crops"]), fill=PAPER, font=font(18, True))
    d.text((tx, y + 192), f"every harvest, each quarter moves on one step", fill=MUTED, font=font(16))
    if r.get("unrotated_vs"):
        d.text((tx, y + 214), f"never moved: {r['unrotated_vs']:.2f}x", fill=MUTED, font=font(16))

    # Grow and leave out.
    ly = fy + 2 * q + 50
    for label, crops, col in (("Grow", g["suited"], PAPER), ("Leave out", g["avoid"], MUTED)):
        if not crops:
            continue
        text = ", ".join(crop_label(cr) for cr in crops)
        d.text((x + 24, ly), label, fill=ACCENT if label == "Grow" else GREY, font=font(16, True))
        for line in wrap(d, text, font(16), w - 150)[:2]:
            d.text((x + 120, ly), line, fill=col, font=font(16))
            ly += 22
        ly += 6


def main():
    irr = load_json5ish(os.path.join(ROOT, "tools", "irrigation-summary.json"))
    guide = climate_guide(irr)
    seasons = irr.get("seasons", 8)
    W, H = 1600, 960
    img = Image.new("RGB", (W, H), BG)
    d = ImageDraw.Draw(img)
    tops = [g["fert"]["recs"][0]["rotated_vs"] for g in guide.values() if g["fert"]["recs"]]
    d.text((48, 28), "Find your climate, rotate, out-grow vanilla", fill=PAPER, font=font(42, True))
    d.text((48, 84), f"The best four-crop rotation in each climate where all four crops suit it: {min(tops):.2f}x to {max(tops):.2f}x vanilla. "
           f"One crop never moved: about {irr['overall']['vs']:.2f}x. {seasons} seasons, disease, heat and cold counted.",
           fill=MUTED, font=font(20))
    pw, ph, gap, top = (W - 96 - 24) // 2, 384, 20, 132
    for i, (clim, c) in enumerate(CLIMATES.items()):
        if clim in guide and guide[clim]["fert"]["recs"]:
            panel(d, 48 + (i % 2) * (pw + gap), top + (i // 2) * (ph + gap), pw, ph, clim, c, guide[clim]["fert"], seasons)
    d.text((48, H - 24), "In game: the Getting started page and one page per climate in the Crop Diseases handbook, with a rotation for every crop.",
           fill=MUTED, font=font(17), anchor="lm")
    out = os.path.join(ROOT, "docs", "moddb", "climates-1600.png")
    img.save(out, optimize=True)
    print(f"Wrote {os.path.relpath(out, ROOT)}")


if __name__ == "__main__":
    main()
