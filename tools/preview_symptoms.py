#!/usr/bin/env python3
"""
Renders preview sheets of every crop with each disease it can catch, using the mod's own
symptom code (tests/ preview mode), so the sheets match what the game draws.

Usage:  python tools/preview_symptoms.py <game assets dir> [extra mod assets dirs...]
Needs:  Pillow, the .NET SDK, and VINTAGE_STORY set (or the default install path).
Writes: docs/images/symptoms-by-crop.png, docs/images/symptoms-by-stage.png
"""
import json, os, re, struct, subprocess, sys, tempfile
from fnmatch import fnmatch
from PIL import Image, ImageDraw, ImageFont

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
CFG = os.path.join(ROOT, "resources", "assets", "blightblossom", "config")

# One representative mature-stage texture per crop: (label, type name, asset domain, texture path)
CROPS = [
    ("Spelt", "spelt", "survival", "block/plant/crop/spelt/normal8"),
    ("Rye", "rye", "survival", "block/plant/crop/rye/normal8"),
    ("Rice", "rice", "survival", "block/plant/crop/rice/normal9"),
    ("Corn*", "corn", "pemmican", "block/plant/crop/corn/normal7-12"),
    ("Sugar cane*", "sugarcane", "pemmican", "block/plant/crop/sugarcane/topleaves"),
    ("Cabbage", "cabbage", "survival", "block/plant/crop/cabbage/middle9"),
    ("Turnip", "turnip", "survival", "block/plant/crop/turnip/e5"),
    ("Carrot", "carrot", "survival", "block/plant/crop/carrot/e6"),
    ("Parsnip", "parsnip", "survival", "block/plant/crop/parsnip/e7"),
    ("Fennel", "fennel", "survival", "block/plant/crop/fennel/8-large1"),
    ("Onion", "onion", "survival", "block/plant/crop/onion/e6"),
    ("Soybean", "soybean", "survival", "block/plant/crop/soybean/normal8"),
    ("Peanut", "peanut", "survival", "block/plant/crop/peanut/normal8"),
    ("Licorice", "licorice", "survival", "block/plant/crop/licorice/8-large1"),
    ("Pumpkin", "pumpkin", "survival", "block/plant/pumpkin/motherplant/stage7-north"),
    ("Potato*", "potato", "pemmican", "block/plant/crop/potato/e5"),
    ("Sunflower", "sunflower", "survival", "block/plant/crop/sunflower/normal7-12"),
    ("Flax", "flax", "survival", "block/plant/crop/flax/normal8"),
    ("Amaranth", "amaranth", "survival", "block/plant/crop/amaranth/e8"),
    ("Sugar beet*", "sugarbeet", "pemmican", "block/plant/crop/sugarbeet/e5"),
    ("Cassava", "cassava", "survival", "block/plant/crop/cassava/leaves8"),
    ("Pineapple", "pineapple", "survival", "block/plant/crop/pineapple/plant9-12"),
]

STAGES = {1: "Light", 2: "Heavy", 3: "Dying"}


def load(path):
    with open(path, encoding="utf-8") as f:
        return json.loads(re.sub(r",(\s*[}\]])", r"\1", f.read()))


def family_of(type_name, fam_file):
    if any(fnmatch(type_name, e) for e in fam_file["exclude"]):
        return None
    for fam in fam_file["families"]:
        if any(fnmatch(type_name, p) for p in fam["patterns"]):
            return fam["code"]
    return None


def susceptibility(p, type_name, family):
    for k, v in p["hosts"].items():
        if not k.startswith("family:") and fnmatch(type_name, k):
            return v
    return p["hosts"].get("family:" + family, 0) if family else 0


def find_texture(asset_dirs, domain, path):
    for d in asset_dirs:
        f = os.path.join(d, domain, "textures", path + ".png")
        if os.path.exists(f):
            return f
    return None


def font(size):
    for f in ["/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf", "C:/Windows/Fonts/arial.ttf"]:
        if os.path.exists(f):
            return ImageFont.truetype(f, size)
    return ImageFont.load_default()


def tile(img, size, bg=(118, 150, 88, 255)):
    t = Image.new("RGBA", (size, size), bg)
    sc = min(size / img.size[0], size / img.size[1])
    im = img.resize((max(1, int(img.size[0] * sc)), max(1, int(img.size[1] * sc))), Image.NEAREST)
    t.alpha_composite(im, ((size - im.size[0]) // 2, (size - im.size[1]) // 2))
    return t


def main():
    asset_dirs = sys.argv[1:] or [os.path.join(os.environ.get("APPDATA", ""), "Vintagestory", "assets")]
    pathogens = load(os.path.join(CFG, "pathogens.json"))["pathogens"]
    fams = load(os.path.join(CFG, "families.json"))
    names = load(os.path.join(ROOT, "resources", "assets", "blightblossom", "lang", "en.json"))

    work = tempfile.mkdtemp()
    raw_in, raw_out = os.path.join(work, "in"), os.path.join(work, "out")
    os.makedirs(raw_in)
    crops = []
    for label, tname, domain, path in CROPS:
        f = find_texture(asset_dirs, domain, path)
        if not f:
            print("skip (texture not found):", label)
            continue
        im = Image.open(f).convert("RGBA")
        w, h = im.size
        argb = [(a << 24) | (r << 16) | (g << 8) | b for r, g, b, a in im.getdata()]
        with open(os.path.join(raw_in, tname + ".argb"), "wb") as o:
            o.write(struct.pack("<ii", w, h))
            o.write(struct.pack("<%di" % len(argb), *[x - (1 << 32) if x >= (1 << 31) else x for x in argb]))
        crops.append((label, tname, im))

    subprocess.check_call(["dotnet", "run", "-c", "Release", "--", "preview", raw_in, raw_out],
                          cwd=os.path.join(ROOT, "tests"), stdout=subprocess.DEVNULL)

    def result(tname, look, stage, size):
        with open(os.path.join(raw_out, f"{tname}__{look}__{stage}.rgba"), "rb") as f:
            data = f.read()
        return Image.frombytes("RGBA", size, data)

    out_dir = os.path.join(ROOT, "docs", "images")
    os.makedirs(out_dir, exist_ok=True)
    f_label, f_small = font(15), font(12)

    # Sheet 1: every crop, healthy + each disease it can catch at Heavy.
    cell, pad, labw, head = 96, 8, 120, 24
    rows = []
    for label, tname, im in crops:
        fam = family_of(tname, fams)
        ds = [p for p in pathogens if susceptibility(p, tname, fam) > 0]
        rows.append((label, tname, im, ds))
    cols = max(len(r[3]) for r in rows) + 1
    W = labw + cols * (cell + pad) + pad
    H = head + len(rows) * (cell + pad + 18) + pad
    sheet = Image.new("RGBA", (W, H), (246, 244, 238, 255))
    d = ImageDraw.Draw(sheet)
    d.text((10, 4), "Each crop at Heavy severity (* = Long-term food mod)", fill=(60, 60, 60), font=f_small)
    for i, (label, tname, im, ds) in enumerate(rows):
        y = head + i * (cell + pad + 18)
        d.text((10, y + cell // 2 - 8), label, fill=(30, 30, 30), font=f_label)
        x = labw + pad
        sheet.paste(tile(im, cell), (x, y))
        d.text((x, y + cell + 2), "Healthy", fill=(80, 80, 80), font=f_small)
        for j, p in enumerate(ds):
            x = labw + pad + (j + 1) * (cell + pad)
            sheet.paste(tile(result(tname, p.get("look", "wilt"), 2, im.size), cell), (x, y))
            d.text((x, y + cell + 2), names.get("pathogen-" + p["code"], p["code"])[:15], fill=(80, 80, 80), font=f_small)
    sheet.save(os.path.join(out_dir, "symptoms-by-crop.png"))

    # Sheet 2: the six looks through Light, Heavy, Dying on three different crops.
    looks = [("wilt", "Wilt: clubroot, Fusarium, take-all, damping-off"),
             ("dusting", "Dusting: white mold, powdery mildew"),
             ("blight", "Blight: late blight, Phytophthora, rice blast, heart rot"),
             ("rust", "Rust: grain rust"),
             ("mosaic", "Mosaic: cassava mosaic"),
             ("dieback", "Dieback: onion white rot")]
    demo = {"wilt": "cabbage", "dusting": "sunflower", "blight": "potato", "rust": "spelt", "mosaic": "cassava", "dieback": "onion"}
    by_name = {t: im for _, t, im in crops}
    cell2 = 120
    W2 = 4 * (cell2 + pad) + pad
    H2 = len(looks) * (cell2 + pad + 30) + pad + 20
    s2 = Image.new("RGBA", (W2, H2), (246, 244, 238, 255))
    d2 = ImageDraw.Draw(s2)
    for i, (look, title) in enumerate(looks):
        t = demo[look] if demo[look] in by_name else crops[0][1]
        im = by_name[t]
        y = 10 + i * (cell2 + pad + 30)
        d2.text((pad, y), title, fill=(30, 30, 30), font=f_label)
        y += 22
        s2.paste(tile(im, cell2), (pad, y))
        for s in (1, 2, 3):
            x = pad + s * (cell2 + pad)
            s2.paste(tile(result(t, look, s, im.size), cell2), (x, y))
        for k, lab in enumerate(["Healthy", "Light", "Heavy", "Dying"]):
            d2.text((pad + k * (cell2 + pad) + 4, y + 4), lab, fill=(255, 255, 255), font=f_small)
    s2.save(os.path.join(out_dir, "symptoms-by-stage.png"))
    print("Wrote", os.path.relpath(out_dir, ROOT), "symptoms-by-crop.png, symptoms-by-stage.png")


if __name__ == "__main__":
    main()
