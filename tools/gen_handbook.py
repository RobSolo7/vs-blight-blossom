#!/usr/bin/env python3
"""
Generates the in-game handbook pages for Blight & Blossom.

Reads:  resources/assets/blightblossom/config/pathogens.json
        resources/assets/blightblossom/config/families.json
        tools/handbook-text.json
Writes: resources/assets/blightblossom/config/handbook/*.json
        handbook-* keys in resources/assets/blightblossom/lang/en.json (other keys kept)

Run after changing pathogens or handbook text:  python tools/gen_handbook.py
"""
import json, math, os, re, glob

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ASSETS = os.path.join(ROOT, "resources", "assets", "blightblossom")
DOMAIN = "blightblossom"
CATEGORY = "cropdiseases"

SEV_COLORS = {"Trace": "#a0a0a0", "Light": "#e8c547", "Heavy": "#e8873a", "Dying": "#d9534f"}
EFFECT_LABEL = {
    "lethal": '<font color="#d9534f"><strong>Lethal</strong></font>',
    "yield": '<font color="#e8873a"><strong>Yield loss</strong></font>',
}



def config_defaults(cls):
    """Default values of one settings class in src/Data/ModConfig.cs (the single source for these numbers)."""
    src = open(os.path.join(ROOT, "src", "Data", "ModConfig.cs"), encoding="utf-8").read()
    body = src[src.index("public class " + cls):]
    body = body[:body.index("\n    }")]
    out = {}
    for m in re.finditer(r"public (?:int|float|bool) (\w+) = ([^;]+);", body):
        v = m.group(2).strip().rstrip("f")
        out[m.group(1)] = v == "true" if v in ("true", "false") else (float(v) if "." in v else int(v))
    return out

def load_json5ish(path):
    with open(path, encoding="utf-8") as f:
        text = f.read()
    text = re.sub(r",(\s*[}\]])", r"\1", text)  # tolerate trailing commas
    return json.loads(text)


def lang_name(lang, code):
    return lang.get(f"pathogen-{code}", code)


def susc_word(v):
    return "high" if v >= 0.8 else "medium" if v >= 0.4 else "low"


def soil_word(p):
    if not p.get("soilBorne", True):
        return "Doesn't stay in the soil"
    hl = p.get("soilHalfLifeMonths", 3)
    clear = hl * math.log2(10)  # months for heavy soil to fall to 10%
    if clear <= 8:
        return f"About {round(clear)} months (one season)"
    years = max(1, round(clear / 12))
    if clear <= 30:
        return f"About {years} year{'s' if years > 1 else ''}"
    return f"Many years (about {years})"


def rotation_time(p):
    clear = p.get("soilHalfLifeMonths", 3) * math.log2(10)
    if clear <= 18:
        return f"about {round(clear)} months"
    return f"about {round(clear / 12)} years"


def spread_lines(p):
    out = []
    r = p.get("neighbourRadius", 1)
    if r >= 3:
        out.append(f"Through the air, up to {r} blocks")
    elif r > 0:
        out.append(f"To neighbouring plants within {r} block{'s' if r > 1 else ''}")
    if p.get("soilBorne", True):
        out.append("Through the soil: the next crop of a host family inherits it")
        if p.get("spillToNeighbours", 0) > 0:
            out.append("Into adjacent farmland when sick plants die or are harvested")
    return out


def conditions(p):
    t = p.get("trigger", {})
    bits = [f"{t.get('tempMin', -50):g} to {t.get('tempMax', 60):g}°C"]
    if t.get("moistureMin", 0) > 0:
        bits.append(f"soil moisture above {round(t['moistureMin'] * 100)}%")
    if t.get("moistureMax", 1) < 1:
        bits.append(f"soil moisture below {round(t['moistureMax'] * 100)}%")
    if t.get("maxStage", 0) > 0:
        bits.append(f"seedlings only (first {t['maxStage']} growth stages)")
    if p.get("waterloggedMul", 1) > 1:
        bits.append(f"{p['waterloggedMul']:g}x worse in waterlogged soil (80%+)")
    if p.get("highNitrogenMul", 1) > 1:
        bits.append(f"{p['highNitrogenMul']:g}x worse when nitrogen is above 75%")
    ph = p.get("ph", {})
    if ph.get("suppressAbove", 99) < 20:
        bits.append(f"suppressed by lime at pH {ph['suppressAbove']:g}+")
    return bits


def hosts_lines(p, families, lang):
    lines = []
    for key, val in sorted(p["hosts"].items(), key=lambda kv: -kv[1]):
        if val <= 0:
            continue
        if key.startswith("family:"):
            fam = key[7:]
            crops = ", ".join(crop_names(families[fam], 6))
            lines.append(f"{lang.get('family-' + fam, fam)} ({susc_word(val)}): {crops}…")
        else:
            lines.append(f"{key.strip('*').capitalize()} ({susc_word(val)})")
    not_hosts = [k.strip("*") for k, v in p["hosts"].items() if v <= 0]
    if not_hosts:
        lines.append("Not affected: " + ", ".join(not_hosts))
    return lines


def crop_names(fam, n):
    out = []
    for x in fam["patterns"]:
        x = x.strip("*")
        if x and x not in out and x.rstrip("s") not in out:
            out.append(x)
    return out[:n]


def bullet(lines):
    return "\n".join("• " + l for l in lines)


def page_link(code, text):
    return f'<a href="handbook://{DOMAIN}:{code}">{text}</a>'


def main():
    pathogens = load_json5ish(os.path.join(ASSETS, "config", "pathogens.json"))["pathogens"]
    fam_file = load_json5ish(os.path.join(ASSETS, "config", "families.json"))
    families = {f["code"]: f for f in fam_file["families"]}
    texts = load_json5ish(os.path.join(ROOT, "tools", "handbook-text.json"))
    lang_path = os.path.join(ASSETS, "lang", "en.json")
    lang = load_json5ish(lang_path)

    out_dir = os.path.join(ASSETS, "config", "handbook")
    os.makedirs(out_dir, exist_ok=True)
    for old in glob.glob(os.path.join(out_dir, "*.json")):
        os.remove(old)

    lang = {k: v for k, v in lang.items() if not k.startswith("handbook-") and not k.startswith("game:handbook-")}
    lang[f"game:handbook-category-{CATEGORY}"] = "Crop Diseases"
    lang[f"handbook-category-{CATEGORY}"] = "Crop Diseases"

    pages = []

    def add_page(order, code, title, text):
        pages.append((order, code))
        lang[f"handbook-{code}-title"] = title
        lang[f"handbook-{code}-text"] = text
        with open(os.path.join(out_dir, f"{order:03d}-{code}.json"), "w", encoding="utf-8") as f:
            json.dump({
                "pageCode": f"{DOMAIN}:{code}",
                "title": f"{DOMAIN}:handbook-{code}-title",
                "text": f"{DOMAIN}:handbook-{code}-text",
                "categoryCode": CATEGORY,
            }, f, indent=2)
            f.write("\n")

    # ---- 1. Field health guide (start here)
    sev = "\n".join(f'<font color="{c}"><strong>{w}</strong></font>: {d}' for (w, c), d in zip(SEV_COLORS.items(), [
        "infected but no symptoms yet; only shows in the soil line",
        "first symptoms: the plant starts to yellow and gives off a few spores",
        "clearly sick and brown-tinged, with more spores; harvest already shrinking",
        "withered brown and thick with spores; about to die (lethal diseases) or yielding very little",
    ]))
    disease_links = "\n".join("• " + page_link(f"disease-{p['code']}", lang_name(lang, p['code'])) for p in pathogens)
    add_page(1, "fieldhealth", "Field health: start here",
        "Crops can catch diseases. Each disease attacks one or a few plant families, flares up in particular weather, "
        "and many leave their mark in the soil after the crop is gone.\n\n"
        "<strong>Effects</strong>\n"
        f"{EFFECT_LABEL['lethal']}: the crop dies and becomes a dead crop.\n"
        f"{EFFECT_LABEL['yield']}: the crop lives but gives less at harvest. Seeds are never reduced.\n\n"
        "<strong>Severity</strong> (shown when you look at a crop or farmland)\n" + sev + "\n\n"
        "<strong>Looking after your fields</strong>\n"
        "1. <strong>Diagnose.</strong> Watch for yellowing crops and drifting spores; the spore colour hints at the disease. Look at a crop for its name and severity; the soil line shows what's left in the ground.\n"
        "2. <strong>Contain.</strong> Pull up sick plants early, before they die and seed the soil. Stop overwatering. Break up beds of the same family.\n"
        "3. <strong>Clean the soil.</strong> Rotate to another family and wait, lime it (see below), or dig the farmland out and start fresh soil.\n"
        "4. <strong>Prevent.</strong> Rotate families, mix crops, avoid waterlogging, don't over-fertilise.\n\n"
        "<strong>Crushed lime</strong>\n"
        "Right-click farmland with crushed lime to raise its pH by 0.5 (up to 8.0). At pH 7.2 and above, clubroot "
        "struggles to infect and clears from the soil faster. Lime washes out over the years. Above pH 7.5, "
        "phosphorus-hungry crops grow more slowly.\n\n"
        "<strong>Digging out soil</strong>\n"
        "Breaking farmland destroys it and anything in it. That cures the block, but you lose its fertility, and "
        "the blocks around it are probably infected too.\n\n"
        f"See also: {page_link('rotation', 'Rotation chart')} · {page_link('families', 'Crop families')}\n\n"
        "<strong>Diseases</strong>\n" + disease_links)

    # ---- 2. Rotation chart
    rot_lines = []
    for fam_code in families:
        soil_ds = [p for p in pathogens if p.get("soilBorne", True)
                   and p["hosts"].get("family:" + fam_code, 0) > 0 and p["code"] != "dampingoff"]
        if not soil_ds:
            continue
        worst = max(soil_ds, key=lambda p: p.get("soilHalfLifeMonths", 3))
        names = ", ".join(lang_name(lang, p["code"]) for p in soil_ds)
        rot_lines.append(f"<strong>{lang.get('family-' + fam_code, fam_code)}</strong>: keep out for {rotation_time(worst)} ({names})")
    add_page(2, "rotation", "Rotation chart",
        "How long badly infected soil needs to recover before you grow the same family there again. "
        "Lightly infected soil recovers much sooner. Lime shortens clubroot's time.\n\n" + "\n".join(rot_lines) +
        "\n\nDiseases spread through the air don't stay in the soil, so they're not listed here.")

    # ---- 3. Families
    fam_lines = []
    for code, fam in families.items():
        names = [x.strip("*") for x in fam["patterns"]]
        ds = [lang_name(lang, p["code"]) for p in pathogens if p["hosts"].get("family:" + code, 0) > 0
              or any(not k.startswith("family:") and v > 0 and k.strip("*") in names for k, v in p["hosts"].items())]
        crops = ", ".join(crop_names(fam, 8))
        fam_lines.append(f"<strong>{lang.get('family-' + code, code)}</strong>: {crops}\nDiseases: {', '.join(ds) or 'none'}")
    add_page(3, "families", "Crop families",
        "Diseases spread between crops of the same family. A field mixing families is a firebreak; "
        "a field of one family is a powder keg. Crops from other mods join a family by name.\n\n" + "\n\n".join(fam_lines))

    # ---- 4. Seed strains
    strains = load_json5ish(os.path.join(ASSETS, "config", "strains.json"))
    sdefs = strains["strains"]
    rules = config_defaults("StrainSettings")
    prop = {"seeds": rules["SeedsPerHarvest"], "extraSeedChance": rules["ExtraSeedChance"]}
    fat = {"plantsPerArea": rules["FatiguePlantsPerArea"], "areaChunks": rules["FatigueAreaChunks"],
           "chancePerHarvest": rules["FatigueChancePerHarvest"], "years": rules["FatigueYears"]}
    any_odds = round(1 / sum(1 / d["odds"] for d in sdefs))

    def effect(d):
        bits = []
        if d.get("hasNamedDisease") and d["namedDiseaseMul"] < 1:
            bits.append(f"{round((1 - d['namedDiseaseMul']) * 100)}% less likely to catch one named disease")
        other = d["otherDiseaseMul"] if d.get("hasNamedDisease") else d["namedDiseaseMul"]
        if other < 1:
            bits.append(f"{round((1 - other) * 100)}% less likely to catch {'any other' if d.get('hasNamedDisease') else 'any'} disease")
        if d["yieldMul"] > 1:
            bits.append(f"{round((d['yieldMul'] - 1) * 100)}% more produce")
        if d["yieldMul"] < 1:
            bits.append(f"{round((1 - d['yieldMul']) * 100)}% less produce")
        if not bits or (d["yieldMul"] > 1 and other >= 1 and not d.get("hasNamedDisease")):
            bits.append("no protection from disease")
        return "; ".join(bits)

    strain_lines = "\n".join(
        f'<font color="{d["color"]}"><strong>{lang.get("strain-" + d["code"], d["code"])}</strong></font> (1 in {d["odds"]:,} wild patches): {effect(d)}.'
        for d in sorted(sdefs, key=lambda d: d["odds"]))
    seeds_avg = prop["seeds"] + prop["extraSeedChance"]
    growth = [1.0]
    for _ in range(4):
        growth.append(growth[-1] * seeds_avg)
    growth_txt = " \u2192 ".join(str(round(g)) for g in growth)
    add_page(4, "seedstrains", "Seed strains",
        "Now and then a wild crop patch carries better seed. Strains are only found by exploring: traders never sell them, "
        f"and only about 1 in {any_odds} wild patches has one.\n\n"
        "<strong>The strains</strong>\n" + strain_lines + "\n\n"
        "<strong>Finding one</strong>\n"
        "\u2022 Break a wild crop. If its patch carries a strain, its seeds come out named for it, such as \"Cabbage seeds (Bountiful)\", and a message tells you.\n"
        "\u2022 The whole patch shares the strain, and it never changes, so it's worth remembering where you found it.\n"
        "\u2022 Resistant strains turn up where their disease is at home: look for clubroot-resistant cabbage in cool, wet places and rust-resistant grain in warm, humid ones.\n"
        "\u2022 Strain seeds don't stack with plain seeds. Hover over them to see what the strain does.\n\n"
        "<strong>Multiplying it</strong>\n"
        f"A strain plant harvested fully grown drops {prop['seeds']} strain seeds, with a {round(prop['extraSeedChance'] * 100)}% chance of one more. "
        f"Starting from one seed, that's about {growth_txt} seeds over four harvests.\n"
        f"\u2022 Keep strain plants healthy. A plant that ever reached Heavy severity drops plain seed: the strain is lost from that plant.\n"
        "\u2022 Give a new strain your best, cleanest soil, away from crops of the same family, and save every seed until you have a full bed.\n"
        "\u2022 Looking at a planted strain crop shows its strain in the info panel.\n\n"
        "<strong>Never immune</strong>\n"
        "Strains lower the odds; they don't stop disease. Infected soil, wet weather and sick neighbours can still get through.\n"
        f"\u2022 <strong>Strain fatigue:</strong> if more than {fat['plantsPerArea']} plants of the same strain grow in one area "
        f"(about {fat['areaChunks']}x{fat['areaChunks']} chunks), each harvest has a {round(fat['chancePerHarvest'] * 100)}% chance the local disease adapts. "
        f"The strain then loses its protection in that area for {fat['years']:g} years, and the info panel says \"worn out here\".\n"
        "\u2022 Rotation and mixed planting are still your main defence. Use strains as an extra layer, and spread them across more than one field.\n\n"
        f"See also: {page_link('fieldhealth', 'Field health: start here')}")

    # ---- 5. One page per disease
    for i, p in enumerate(pathogens):
        t = texts.get(p["code"], {})
        sym = []
        for line, (word, col) in zip(t.get("symptoms", "").split("|"), list(SEV_COLORS.items())[1:]):
            text = line.split(":", 1)[1].strip() if ":" in line else line
            sym.append(f'<font color="{col}"><strong>{word}</strong></font>: {text}')
        fixes = "\n".join(f"{n}. {f}" for n, f in enumerate(t.get("fix", "").split("|"), 1) if f)
        text = (
            f"{EFFECT_LABEL.get(p.get('effect', 'yield'), '')}. {t.get('summary', '')}\n\n"
            f"<strong>Hosts</strong>\n{bullet(hosts_lines(p, families, lang))}\n\n"
            f"<strong>Conditions</strong>\n{bullet(conditions(p))}\n\n"
            f"<strong>Spreads</strong>\n{bullet(spread_lines(p))}\n\n"
            f"<strong>Lasts in soil</strong>\n{soil_word(p)}\n\n"
            f"<strong>Symptoms</strong>\n" + "\n".join(sym) + "\n\n"
            f"<strong>How to stop it</strong>\n{fixes}\n\n"
            f"<i>{t.get('real', '')}</i>\n\n"
            f"{page_link('fieldhealth', 'Field health: start here')}"
        )
        add_page(10 + i, f"disease-{p['code']}", lang_name(lang, p["code"]), text)

    with open(lang_path, "w", encoding="utf-8") as f:
        json.dump(lang, f, indent=2, ensure_ascii=False)
        f.write("\n")
    print(f"Wrote {len(pages)} handbook pages to {os.path.relpath(out_dir, ROOT)}")


if __name__ == "__main__":
    main()
