#!/usr/bin/env python3
"""
Makes the mod database images:
  docs/moddb/logo-480.png          480x480 card image (the database needs exactly 480x480)
  docs/moddb/banner-1280x400.png   header image for the top of the description
  docs/moddb/looks-1280.png        the six disease looks through each stage (landscape)
  docs/moddb/crops-1280.png        every crop with each disease it can catch (two columns)

Uses the mod's own symptom code (tests/ preview mode), so the crops look as they do in game.
Usage:  python tools/make_mod_images.py <game assets dir> [mod assets dirs...]
"""
import os, struct, subprocess, sys, tempfile
from PIL import Image, ImageDraw, ImageFont

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import preview_symptoms as ps

ROOT = ps.ROOT
OUT = os.path.join(ROOT, "docs", "moddb")
SERIF_BOLD = "/usr/share/fonts/truetype/google-fonts/ofl/cardo/Cardo-Bold.ttf"
SERIF = "/usr/share/fonts/truetype/google-fonts/ofl/cardo/Cardo-Regular.ttf"
SERIF_ITALIC = "/usr/share/fonts/truetype/google-fonts/ofl/cardo/Cardo-Italic.ttf"

BG = (38, 33, 24, 255)        # dark soil
PAPER = (240, 232, 212, 255)  # parchment text
MUTED = (196, 180, 140, 255)
ACCENT = (214, 150, 60, 255)

LOOKS = [("wilt", "Wilt", "cabbage"), ("dusting", "Dusting", "sunflower"), ("blight", "Blight", "potato"),
         ("rust", "Rust", "spelt"), ("mosaic", "Mosaic", "cassava"), ("dieback", "Dieback", "onion")]


def f(path, size):
    try:
        return ImageFont.truetype(path, size)
    except OSError:
        return ps.font(size)


def render_all(asset_dirs):
    work = tempfile.mkdtemp()
    raw_in, raw_out = os.path.join(work, "in"), os.path.join(work, "out")
    os.makedirs(raw_in)
    crops = {}
    for label, tname, domain, path in ps.CROPS:
        p = ps.find_texture(asset_dirs, domain, path)
        if not p:
            continue
        im = Image.open(p).convert("RGBA")
        w, h = im.size
        argb = [(a << 24) | (r << 16) | (g << 8) | b for r, g, b, a in im.getdata()]
        with open(os.path.join(raw_in, tname + ".argb"), "wb") as o:
            o.write(struct.pack("<ii", w, h))
            o.write(struct.pack("<%di" % len(argb), *[x - (1 << 32) if x >= (1 << 31) else x for x in argb]))
        crops[tname] = (label, im)
    subprocess.check_call(["dotnet", "run", "-c", "Release", "--", "preview", raw_in, raw_out],
                          cwd=os.path.join(ROOT, "tests"), stdout=subprocess.DEVNULL)

    def result(tname, look, stage):
        im = crops[tname][1]
        with open(os.path.join(raw_out, f"{tname}__{look}__{stage}.rgba"), "rb") as fh:
            return Image.frombytes("RGBA", im.size, fh.read())
    return crops, result


def framed(img, size, bg=(118, 150, 88, 255), border=(20, 17, 12, 255)):
    t = ps.tile(img, size - 4, bg)
    out = Image.new("RGBA", (size, size), border)
    out.paste(t, (2, 2))
    return out


def centered(d, text, font, y, width, fill):
    w = d.textlength(text, font=font)
    d.text(((width - w) / 2, y), text, font=font, fill=fill)


def logo(crops, result):
    W = 480
    im = Image.new("RGBA", (W, W), BG)
    d = ImageDraw.Draw(im)
    # 2x3 grid of sick crops, one per look, at Heavy
    cell, gap = 132, 12
    x0 = (W - (3 * cell + 2 * gap)) // 2
    for i, (look, _, crop) in enumerate(LOOKS):
        if crop not in crops:
            continue
        x = x0 + (i % 3) * (cell + gap)
        y = 196 + (i // 3) * (cell + gap)
        im.paste(framed(result(crop, look, 2 if i % 2 else 3), cell), (x, y))
    centered(d, "Blight", f(SERIF_BOLD, 74), 14, W, PAPER)
    centered(d, "& Blossom", f(SERIF_BOLD, 52), 92, W, ACCENT)
    centered(d, "Realistic crop diseases", f(SERIF_ITALIC, 22), 156, W, MUTED)
    return im


def banner(crops, result):
    W, H = 1280, 400
    im = Image.new("RGBA", (W, H), BG)
    d = ImageDraw.Draw(im)
    d.text((52, 84), "Blight & Blossom", font=f(SERIF_BOLD, 72), fill=PAPER)
    d.text((56, 178), "Realistic crop diseases for Vintage Story", font=f(SERIF_ITALIC, 30), fill=MUTED)
    d.text((60, 250), "13 diseases  ·  soil that remembers  ·  rare wild strains", font=f(SERIF, 26), fill=ACCENT)
    # healthy -> dying cabbage strip on the right
    if "cabbage" in crops:
        cell = 104
        for k in range(4):
            img = crops["cabbage"][1] if k == 0 else result("cabbage", "wilt", k)
            im.paste(framed(img, cell), (W - 4 * (cell + 10) - 40 + k * (cell + 10), 60))
        if "potato" in crops:
            for k in range(4):
                img = crops["potato"][1] if k == 0 else result("potato", "blight", k)
                im.paste(framed(img, cell), (W - 4 * (cell + 10) - 40 + k * (cell + 10), 60 + cell + 14))
        labf = f(SERIF, 20)
        for k, lab in enumerate(["Healthy", "Light", "Heavy", "Dying"]):
            x = W - 4 * (cell + 10) - 40 + k * (cell + 10)
            d.text((x + (cell - d.textlength(lab, font=labf)) / 2, 60 + 2 * cell + 24), lab, font=labf, fill=MUTED)
    return im


def looks_sheet(crops, result):
    W = 1280
    cell, gap, labw = 150, 14, 300
    rows = [l for l in LOOKS if l[2] in crops]
    H = 90 + len(rows) * (cell + gap) + 30
    im = Image.new("RGBA", (W, H), BG)
    d = ImageDraw.Draw(im)
    d.text((40, 22), "Every disease type looks different, and gets worse in place", font=f(SERIF_BOLD, 34), fill=PAPER)
    hf, lf, sf = f(SERIF, 22), f(SERIF_BOLD, 28), f(SERIF_ITALIC, 18)
    desc = {"wilt": "Clubroot, Fusarium, take-all", "dusting": "White mold, powdery mildew",
            "blight": "Late blight, Phytophthora, rice blast", "rust": "Grain rust",
            "mosaic": "Cassava mosaic", "dieback": "Onion white rot"}
    for k, lab in enumerate(["Healthy", "Light", "Heavy", "Dying"]):
        x = labw + k * (cell + gap)
        d.text((x + (cell - d.textlength(lab, font=hf)) / 2, 66), lab, font=hf, fill=MUTED)
    for i, (look, name, crop) in enumerate(rows):
        y = 96 + i * (cell + gap)
        d.text((40, y + cell / 2 - 30), name, font=lf, fill=PAPER)
        d.text((40, y + cell / 2 + 6), desc[look], font=sf, fill=MUTED)
        for k in range(4):
            img = crops[crop][1] if k == 0 else result(crop, look, k)
            im.paste(framed(img, cell), (labw + k * (cell + gap), y))
    return im


def crops_sheet(crops, result):
    pathogens = ps.load(os.path.join(ps.CFG, "pathogens.json"))["pathogens"]
    fams = ps.load(os.path.join(ps.CFG, "families.json"))
    names = ps.load(os.path.join(ROOT, "resources", "assets", "blightblossom", "lang", "en.json"))
    rows = []
    for label, tname, _, _ in ps.CROPS:
        if tname not in crops:
            continue
        fam = ps.family_of(tname, fams)
        ds = [p for p in pathogens if ps.susceptibility(p, tname, fam) > 0 and p["code"] != "dampingoff"]
        rows.append((label, tname, ds))
    W, cell, gap, labw, colw = 1280, 92, 8, 120, 640
    per_col = (len(rows) + 1) // 2
    rowh = cell + 30
    H = 80 + per_col * rowh + 20
    im = Image.new("RGBA", (W, H), BG)
    d = ImageDraw.Draw(im)
    d.text((40, 20), "Every crop, every disease it can catch (Heavy)", font=f(SERIF_BOLD, 32), fill=PAPER)
    lf, sf = f(SERIF_BOLD, 22), f(SERIF, 15)
    for i, (label, tname, ds) in enumerate(rows):
        cx = 30 + (i // per_col) * colw
        y = 74 + (i % per_col) * rowh
        d.text((cx, y + cell / 2 - 14), label, font=lf, fill=PAPER)
        items = [(crops[tname][1], "Healthy")] + [(result(tname, p.get("look", "wilt"), 2), names.get("pathogen-" + p["code"], p["code"])) for p in ds]
        for j, (img, cap) in enumerate(items[:5]):
            x = cx + labw + j * (cell + gap)
            im.paste(framed(img, cell), (x, y))
            cap = cap if d.textlength(cap, font=sf) <= cell else cap.split(" ")[0]
            d.text((x + (cell - d.textlength(cap, font=sf)) / 2, y + cell + 4), cap, font=sf, fill=MUTED)
    d.text((40, H - 22), "* Long-term food mod crops, picked up automatically. Damping-off (seedlings only) not shown.", font=f(SERIF_ITALIC, 15), fill=MUTED)
    return im


def main():
    asset_dirs = sys.argv[1:] or [os.path.join(os.environ.get("APPDATA", ""), "Vintagestory", "assets")]
    os.makedirs(OUT, exist_ok=True)
    crops, result = render_all(asset_dirs)
    logo(crops, result).convert("RGB").save(os.path.join(OUT, "logo-480.png"))
    banner(crops, result).convert("RGB").save(os.path.join(OUT, "banner-1280x400.png"))
    looks_sheet(crops, result).convert("RGB").save(os.path.join(OUT, "looks-1280.png"))
    crops_sheet(crops, result).convert("RGB").save(os.path.join(OUT, "crops-1280.png"))
    for n in sorted(os.listdir(OUT)):
        im = Image.open(os.path.join(OUT, n))
        print(n, im.size, os.path.getsize(os.path.join(OUT, n)) // 1024, "KB")


if __name__ == "__main__":
    main()
