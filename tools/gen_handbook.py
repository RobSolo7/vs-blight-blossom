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
        out.append(f"Through the air, up to {r} blocks" + (", but only to the same crop (each form is specialised)" if p.get("hostSpecific") else ""))
    elif r > 0:
        out.append(f"To neighbouring plants within {r} block{'s' if r > 1 else ''}")
    if p.get("soilBorne", True):
        out.append("Through the soil: the next crop of a host family inherits it")
        if p.get("spillToNeighbours", 0) > 0:
            out.append("Into adjacent farmland when sick plants die or are harvested")
    if p.get("particles") == "insects":
        out.append("By insects (whitefly) feeding on sick plants, then healthy ones")
    return out


def conditions(p):
    t = p.get("trigger", {})
    bits = [f"{t.get('tempMin', -50):g} to {t.get('tempMax', 60):g}°C"]
    what = "damp weather" if uses_air(p) else "soil moisture"
    if t.get("moistureMin", 0) > 0:
        bits.append(f"{what} above {round(t['moistureMin'] * 100)}%" + (" (wet regions and rainy spells; watering doesn't count)" if uses_air(p) else ""))
    if t.get("moistureMax", 1) < 1:
        bits.append(f"{what} below {round(t['moistureMax'] * 100)}%" + (" (dry spells)" if uses_air(p) else ""))
    if t.get("maxStage", 0) > 0:
        bits.append(f"seedlings only (first {t['maxStage']} growth stages)")
    if p.get("waterloggedMul", 1) > 1:
        bits.append(f"{p['waterloggedMul']:g}x worse in {page_link('wetsoil', 'waterlogged soil')}")
    elif p.get("waterloggedMul", 1) < 1:
        bits.append(f"{round((1 - p['waterloggedMul']) * 100)}% less likely in flooded ({page_link('wetsoil', 'waterlogged')}) soil")
    if p.get("highNitrogenMul", 1) > 1:
        bits.append(f"{p['highNitrogenMul']:g}x worse when nitrogen is above 75%")
    ph = p.get("ph", {})
    if ph.get("suppressAbove", 99) < 20:
        bits.append(f"suppressed by lime at pH {ph['suppressAbove']:g}+")
    if ph.get("worsenAbove", 99) < 20:
        bits.append(f"{ph.get('worsenMul', 1):g}x worse on limed soil (pH {ph['worsenAbove']:g}+)")
    return bits


def uses_air(p):
    return p.get("trigger", {}).get("moistureSource", "soil").lower() == "air"


def soil_moisture_min(p):
    return 0 if uses_air(p) else p.get("trigger", {}).get("moistureMin", 0)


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
        "first symptoms: the plant starts to change colour",
        "clearly sick; harvest already shrinking",
        "withered; about to die (lethal diseases) or yielding very little",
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
        "1. <strong>Diagnose.</strong> Watch for crops changing colour. Drifting spores mean a leaf disease that travels through the air; their colour hints at which. "
        "Root and soil diseases give off nothing: the plant's look is the only sign. Tiny white flies mean a virus carried by insects. "
        "Look at a crop for its name and severity; the soil line shows what's left in the ground. The first time you spot each disease, a message links to its page.\n"
        "2. <strong>Contain.</strong> Pull up sick plants early, before they die and seed the soil. Stop overwatering. Break up beds of the same family.\n"
        "3. <strong>Clean the soil.</strong> Rotate to another family and wait, lime it, bait it or flood it (see below), or dig the farmland out and start fresh soil.\n"
        "4. <strong>Prevent.</strong> Rotate families, mix crops, keep sensitive crops out of waterlogged soil, don't over-fertilise.\n\n"
        "<strong>Crushed lime</strong>\n"
        "Right-click farmland with crushed lime to raise its pH by 0.5 (up to 8.0). At pH 7.2 and above, clubroot "
        "struggles to infect (lime stops its spores infecting but doesn't kill them, so the soil stays infected as long). "
        "Lime isn't always good: take-all and pineapple heart rot are worse on limed soil. Lime washes out over the years. "
        "Above pH 7.5, phosphorus-hungry crops grow more slowly.\n\n"
        "<strong>Baiting white rot</strong>\n"
        f"Right-click empty farmland (nothing planted) with an onion, or garlic, leek or shallot from other mods. {page_link('disease-whiterot', 'White rot')}'s "
        "resting spores sense an onion that isn't there, wake up and starve: each one kills about 60% of the white rot in that block. "
        "It only works when the soil suits white rot (8 to 24°C and moist); too cold, hot or dry and nothing stirs, and the onion isn't used. "
        "Real growers do the same with onion waste or garlic extract on fallow ground.\n\n"
        "<strong>Flooding a fallow field</strong>\n"
        f"Keep empty farmland {page_link('wetsoil', 'waterlogged')} (level water beside it for a few days) and some soil diseases drown: "
        "white rot halves every month instead of every five years, Fusarium wilt every two months. "
        "The info panel says so while it's working. Rice paddies do this anyway.\n\n"
        "<strong>Digging out soil</strong>\n"
        "Breaking farmland destroys it and anything in it. That cures the block, but you lose its fertility, and "
        "the blocks around it are probably infected too.\n\n"
        f"See also: {page_link('growingwell', 'Growing well')} · {page_link('spread', 'How disease spreads')} · {page_link('wetsoil', 'Wet soil and waterlogging')} · {page_link('rotation', 'Rotation chart')} · {page_link('families', 'Crop families')} · {page_link('seedstrains', 'Seed strains')}\n\n"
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
        "Lightly infected soil recovers much sooner. Lime doesn't shorten these times, but limed soil (pH 7.2+) keeps clubroot from infecting while it waits.\n\n" + "\n".join(rot_lines) +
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
        f"\u2022 <strong>Cross-pollinating crops need isolating.</strong> Rye, maize, cabbage, turnip, pumpkin, sunflower, onion, carrot, parsnip and beet are pollinated by wind or insects. "
        f"If plain plants of the same crop grow within {rules['CrossPollinationRadius']} blocks, some of a strain plant's seed comes out plain: the more plain neighbours, the more likely. "
        "Grow them in a block of their own. Self-pollinating crops (spelt, rice, flax, soybean, peanut, bell pepper, amaranth) and crops grown from cuttings (cassava, pineapple) always breed true.\n"
        "\u2022 Disease doesn't change a plant's genes: seed from a sick strain plant still carries the strain. But keep them healthy anyway, since dead plants give no seed.\n"
        "\u2022 Give a new strain your best, cleanest soil, away from crops of the same family, and save every seed until you have a full bed.\n"
        "\u2022 Looking at a planted strain crop shows its strain in the info panel.\n\n"
        "<strong>Never immune</strong>\n"
        "Strains lower the odds; they don't stop disease. Infected soil, wet weather and sick neighbours can still get through.\n"
        f"\u2022 <strong>Strain fatigue</strong> (Resistant and Heirloom only): their protection rests on a single gene, which a disease can evolve its way around. If more than {fat['plantsPerArea']} plants of the same strain grow in one area "
        f"(about {fat['areaChunks']}x{fat['areaChunks']} chunks), each harvest has a {round(fat['chancePerHarvest'] * 100)}% chance the local disease adapts. "
        f"The strain then loses its protection in that area for {fat['years']:g} years, and the info panel says \"worn out here\".\n"
        "\u2022 Hardy strains resist in many small ways at once, so diseases can't adapt to them: they never wear out. That's true of real crops too: broad resistance lasts, single-gene resistance tends to break down.\n"
        "\u2022 Rotation and mixed planting are still your main defence. Use strains as an extra layer, and spread them across more than one field.\n\n"
        f"See also: {page_link('fieldhealth', 'Field health: start here')}")

    # ---- 5. How disease spreads
    dis = config_defaults("DiseaseSettings")
    show_pct = round(dis["SymptomsShowAt"] * 100)
    nmin_pct = round(dis["NeighbourMinSeverity"] * 100)
    reach_lines = []
    for p in sorted(pathogens, key=lambda p: -p.get("neighbourRadius", 1)):
        r = p.get("neighbourRadius", 1)
        reach = ("doesn't spread plant to plant" if r <= 0 else
                 f"up to {r} blocks, through the air" if r >= 3 else
                 f"{r} block{'s' if r > 1 else ''}")
        soil = soil_word(p).lower() if p.get("soilBorne", True) else "doesn't stay in the soil"
        reach_lines.append(f"{page_link('disease-' + p['code'], lang_name(lang, p['code']))}: {reach}; soil: {soil}")
    add_page(5, "spread", "How disease spreads",
        "A crop can only catch a disease that attacks its family, and only when the weather suits that disease. "
        "Each time a crop grows a stage, it has a chance to catch each disease it can host. That chance comes from three sources:\n\n"
        "<strong>1. Sick neighbours</strong>\n"
        f"Plants already carrying the disease pass it on to nearby hosts, including one block up or down. The sicker and closer they are, the bigger the risk. "
        f"A plant starts spreading at {nmin_pct}% severity, before symptoms show at {show_pct}%, so a bed can be infected before you see anything wrong.\n"
        "Most diseases attack one family, so a row of a different family between beds works as a firebreak. Airborne diseases jump further and need wider gaps. "
        f"A few cross families: {lang_name(lang, 'whitemold')} attacks sunflowers, legumes, carrots and cabbages alike.\n\n"
        "<strong>2. Infected soil</strong>\n"
        "Soil-borne diseases go into the ground when a sick plant dies or is harvested: the sicker the plant, the more it leaves. "
        "Some also spills into the four farmland blocks around it. The next crop that disease can attack starts with that risk. "
        "It fades over time, at a different speed for each disease, which is why rotation works: "
        f"grow a different family until it's gone ({page_link('rotation', 'Rotation chart')}).\n\n"
        "<strong>3. The wind</strong>\n"
        "A small background chance, like spores blowing in. Even a clean, well-rotated field can occasionally catch something. "
        "It's the other two that turn one sick plant into a ruined field.\n\n"
        "<strong>What makes it worse or better</strong>\n"
        "• <strong>Weather:</strong> each disease only starts within its temperature and moisture range (see its page). Root and stem diseases answer to how wet the soil is; "
        "leaf diseases (late blight, rust, rice blast, powdery mildew) answer to damp weather instead: the region's rainfall and recent rain. Watering doesn't bring them, and drainage won't stop them. "
        "Out of season a disease can't start, and sick plants worsen more slowly, though they never recover on their own.\n"
        f"• <strong>{page_link('wetsoil', 'Waterlogged soil')}:</strong> root rots, clubroot and white mold spread much faster.\n"
        f"• <strong>Too much nitrogen:</strong> lush growth above {round(dis['HighNitrogenAbove'])}% nitrogen makes rice blast far worse.\n"
        "• <strong>Lime:</strong> raising pH holds back clubroot and Fusarium wilt, but makes take-all and pineapple heart rot worse.\n"
        "• <strong>Baiting and flooding:</strong> onions on empty farmland bait white rot out of the soil, and flooding a fallow field drowns white rot and Fusarium wilt "
        f"(see {page_link('fieldhealth', 'Field health')}).\n"
        f"• <strong>{page_link('seedstrains', 'Seed strains')}:</strong> rare resistant seed lowers the odds.\n\n"
        "<strong>Once a plant is sick</strong>\n"
        "It carries one disease, which gets worse each time the plant grows. It doesn't heal. "
        "Pulling it up early stops it spreading to neighbours and leaves less in the soil than letting it die. "
        "A plant that dies of disease stops infecting its neighbours, but its soil stays infected.\n\n"
        "<strong>What doesn't spread disease</strong>\n"
        "Seeds (seed from a sick plant is clean here, though in real life some diseases do travel in seed, tubers and cuttings), tools, your hands and animals. Fresh farmland made from new soil starts clean.\n\n"
        "<strong>Reach and soil, disease by disease</strong>\n" + "\n".join(reach_lines))

    # ---- 6. Wet soil and waterlogging
    wet_line = round(dis["WaterloggedAbove"] * 100)
    wet_days = dis["WaterloggedAfterDays"]
    boosted = [p for p in pathogens if p.get("waterloggedMul", 1) > 1]
    very_wet = [p for p in pathogens if soil_moisture_min(p) >= 0.75]
    dry_lovers = [p for p in pathogens if not uses_air(p) and p.get("trigger", {}).get("moistureMax", 1) < 1]
    sensitive = set()
    for p in boosted + [q for q in very_wet if q["code"] != "dampingoff"]:
        for k, v in p["hosts"].items():
            if k.startswith("family:") and v >= 0.5:
                sensitive.add(k[7:])
    tolerant = [f for f in families if f not in sensitive]
    fam_label = lambda f: f"{lang.get('family-' + f, f)} ({', '.join(crop_names(families[f], 3))})"
    add_page(6, "wetsoil", "Wet soil and waterlogging",
        "Some diseases thrive in soggy ground. How you water a field decides which crops can grow there safely.\n\n"
        "<strong>Moisture</strong>\n"
        "Farmland moisture shows when you look at it. Rain raises it on open ground, and it dries by about a quarter a day. "
        "Water in the ground nearby keeps a floor under it, and two things decide how much:\n"
        "• <strong>How much water, and how far.</strong> Every water block within 8 blocks adds moisture, fading slowly with distance: "
        "soil water seeps sideways for metres. Water spreading from a single block thins out in every direction, so a lone block only wets a little, "
        "while a long channel feeds a wide strip, and two channels up to 10 blocks apart water the whole field between them evenly.\n"
        "• <strong>How high the water sits.</strong> This is the water table, and it decides how wet that field is. "
        "Water level with the soil puts it in the root zone: about 90%, waterlogged, a rice paddy. "
        "Water one block below the soil (a sunken ditch, the way real arable land is drained): about 65%, a <strong>moist field</strong>. "
        "Water two blocks below: about 45%, a <strong>drained field</strong>, which leans on rain.\n"
        "A watering can tops soil up by hand. Crops grow faster in moist soil, and stop below 10%.\n\n"
        "<strong>Saturated and waterlogged</strong>\n"
        f"Above {wet_line}% moisture, soil is <font color=\"#8fb8de\"><strong>saturated</strong></font>. "
        f"If it stays saturated for {wet_days:g} days without a break, it becomes <font color=\"#5b9bd5\"><strong>waterlogged</strong></font>. "
        "A single downpour won't do it; a long wet spell will, and it happens soonest beside level water, where the soil never drops below 90%. Both show in the farmland's info. "
        "As soon as it dries below the line, the count starts again.\n\n"
        "<strong>What waterlogging does</strong>\n" +
        "\n".join(f"• {page_link('disease-' + p['code'], lang_name(lang, p['code']))}: {p['waterloggedMul']:g}x more likely" for p in boosted) + "\n"
        "Some diseases only start in very wet soil, waterlogged or not:\n" +
        "\n".join(f"• {page_link('disease-' + p['code'], lang_name(lang, p['code']))}: from {round(p['trigger']['moistureMin'] * 100)}% moisture"
                  + (" (seedlings only)" if p['trigger'].get('maxStage', 0) else "") for p in very_wet) + "\n" +
        ("And some prefer it dry:\n" +
         "\n".join(f"• {page_link('disease-' + p['code'], lang_name(lang, p['code']))}: only below {round(p['trigger']['moistureMax'] * 100)}% moisture" for p in dry_lovers) + "\n"
         if dry_lovers else "") +
        "Leaf diseases (late blight, rust, rice blast, powdery mildew) don't care how wet the soil is, only the weather. "
        "One exception: flooded rice paddies get less rice blast.\n\n"
        "<strong>Which crops mind</strong>\n"
        "Keep out of wet ground: " + "; ".join(fam_label(f) for f in families if f in sensitive) + ".\n"
        "Happy in wet ground: " + "; ".join(fam_label(f) for f in tolerant) + ". "
        f"(Any seedling can still get {lang_name(lang, 'dampingoff')} in cold, soaking soil.)\n\n"
        "<strong>Designing a farm around it</strong>\n"
        "• Pick the field for the crops: run channels along both sides, 10 blocks apart, one block deep for a moist field, two blocks deep for a drained one, level for rice. "
        "For a bigger field, repeat: channel, 10 rows, channel, 10 rows. Run the channels a few blocks past the ends, or the corners come out drier.\n"
        "• Everything in a rotation shares the same ground, so rotate crops that suit the same field.\n"
        f"• Which field for which crop, and rotations for each: {page_link('irrigation', 'Irrigation layouts')}.\n"
        "• In rainy climates, a roof over sensitive beds keeps the rain off; you can water them yourself.\n"
        f"• Sow sensitive seedlings once the weather warms, or keep seed beds out of the wettest spots, to dodge {lang_name(lang, 'dampingoff')}.\n"
        "• If a bed is waterlogged, the fastest fix is moving the crop, not the water.\n"
        "• Waterlogging can help too: an empty field kept flooded for a month or two drowns white rot and Fusarium wilt in the soil.\n\n"
        "<strong>Primitive Survival</strong>\n"
        "If you play with Primitive Survival, its irrigation is very effective, so plan for it:\n"
        "• A buried <strong>irrigation vessel</strong> keeps the eight blocks around it fully wet all the time: they will be waterlogged. "
        "Grow wet-tolerant crops there. The next ring out is moist but not saturated, which suits sensitive crops.\n"
        "• <strong>Furrows</strong> keep the row right beside them at about 85-95% moisture (waterlogged) and the row two blocks away at about 60% (ideal). "
        "A good layout is furrow, wet-tolerant row, sensitive row.\n\n"
        f"See also: {page_link('spread', 'How disease spreads')} · {page_link('fieldhealth', 'Field health: start here')}")

    # ---- 7. Growing well (bands from families.json, bonuses from ModConfig.cs)
    grow = config_defaults("GrowingSettings")
    band_lines = []
    for code, fam in families.items():
        if fam.get("idealMoisture"):
            lo, hi = fam["idealMoisture"]
            band_lines.append(f"<strong>{lang.get('family-' + code, code)}</strong>: {round(lo * 100)}-{round(hi * 100)}%")
    for pat, (lo, hi) in fam_file.get("idealMoisture", {}).items():
        if not pat.startswith("*") and not pat.endswith("*"):
            band_lines.append(f"{pat.capitalize()}: {round(lo * 100)}-{round(hi * 100)}%" + (" (grown flooded)" if hi >= 0.95 else ""))
    rot = round(grow["RotationBonus"] * 100)
    fam_name = lambda c: lang.get("family-" + c, c)
    order_lines, temp_lines = [], []
    for code, fam in families.items():
        after = fam.get("after") or {}
        good = [f"{fam_name(k)} +{round(v * grow['OrderMultiplier'] * 100)}%" for k, v in sorted(after.items(), key=lambda kv: -kv[1]) if v > 0]
        bad = [f"{fam_name(k)} {round(v * grow['OrderMultiplier'] * 100)}%" for k, v in sorted(after.items(), key=lambda kv: kv[1]) if v < 0]
        if good or bad:
            order_lines.append(f"<strong>{fam_name(code)}</strong> after " + ", ".join(good + bad))
        if fam.get("idealTemp"):
            lo, hi = fam["idealTemp"]
            temp_lines.append(f"<strong>{fam_name(code)}</strong>: {lo:g}-{hi:g}°C")
    for pat, (lo, hi) in fam_file.get("idealTemp", {}).items():
        if pat in ("rye", "rice", "corn", "peanut", "pea", "potato*", "lettuce", "spinach"):
            temp_lines.append(f"{pat.rstrip('*').capitalize()}: {lo:g}-{hi:g}°C")
    legume_n = (families.get("legumes", {}).get("nutrientReturn") or {}).get("N", 0) * grow.get("NutrientReturnMultiplier", 1)
    add_page(7, "growingwell", "Growing well",
        "Disease takes from your harvest; good farming gives back more than it takes. A field watered right, rotated in a good order "
        "and sown with crops that suit the region out-yields an unmodded one. One crop on the same ground year after year falls well behind.\n\n"
        "<strong>Each crop has an ideal moisture</strong>\n"
        "Look at a crop to see its band and whether it's in it. Inside the band it grows at full speed. "
        f"Too dry and it slows ({round(grow['DroughtSlowdown'] * 100)}% per 10 points short). "
        f"Waterlogged (soaked for days) and it grows at {round(grow['WaterloggedGrowth'] * 100)}% speed, unless it's rice. "
        "A soaking after rain does no harm: drained soil empties in a day or two.\n" + "\n".join(band_lines) + "\n\n"
        "<strong>What changes the harvest</strong>\n"
        f"• <strong>Moisture:</strong> a crop kept in its band gives a full harvest; one that spent every stage outside it loses {round(grow['OutOfBandYieldLoss'] * 100)}%. Half the time, half the loss.\n"
        f"• <strong>Rotation:</strong> +{rot}% for a crop that follows a different family on that farmland. Grow the same family again and it halves each time.\n"
        "• <strong>Crop order:</strong> some families are better (or worse) after others, as in real rotations: a legume leaves nitrogen for a hungry crop, "
        "a grain leaves a clean bed for roots and onions, and sunflower shares white mould with beans.\n" + "\n".join(order_lines) + "\n"
        f"• <strong>Tired soil:</strong> each earlier crop of the same family in a row costs {round(grow['FatigueStep'] * 100)}%, up to {round(grow['FatigueMax'] * 100)}%. "
        "Its pests and root diseases build up and the soil sickens. One crop of another family clears it.\n"
        f"• <strong>Region:</strong> each family yields best in its own temperature: up to +{round(grow['ClimateBonus'] * 100)}% when every stage grew in it, "
        f"falling off outside it, and up to -{round(grow['ClimatePenalty'] * 100)}% far outside it (cool crops in the tropics, tropical ones in the north).\n" + "\n".join(temp_lines) + "\n"
        f"All of it together adds at most +{round(grow['MaxHarvestBonus'] * 100)}%. It changes produce only, never seeds, and the info panel shows each part as the crop grows.\n\n"
        "<strong>Soil nutrients</strong>\n"
        "Each crop draws on one of the soil's three nutrients, and grows slower as it runs low (that part is vanilla). "
        "<strong>Nitrogen</strong>: spelt, rye, cabbage, turnip, sunflower, amaranth, pineapple. "
        "<strong>Phosphorus</strong>: onion, parsnip, peanut, pumpkin. "
        "<strong>Potassium</strong>: carrot, flax, soybean, rice, cassava. "
        "A nutrient recovers by itself, but three times slower while a crop is using it, so take turns: "
        "follow a nitrogen crop with a phosphorus or potassium one.\n"
        f"• <strong>Legumes feed the soil:</strong> a ripe soybean, peanut or licorice (or beans and peas from other mods) leaves {legume_n:g} nitrogen when harvested, "
        "seeping in over about a month, as their root nodules fix it from the air. That's about half of what a grain uses: "
        "a legume before a hungry grain is the oldest fertiliser there is.\n"
        f"• Without fertiliser, a rotation that keeps drawing on one nutrient slows within a few harvests. {page_link('irrigation', 'Irrigation layouts')} "
        "lists rotations that hold up.\n\n"
        "<strong>Why it works</strong>\n"
        "Real crops yield most when the soil holds water without drowning the roots, and a crop after a different family "
        "yields more than the same crop again: fewer of its pests and diseases are waiting in the soil, and legumes leave nitrogen behind. "
        "Farmers call it the break-crop effect.\n\n"
        "<strong>Rotate every harvest</strong>\n"
        "Crops ripen in days, so each harvest is a season in farming terms. Split a field into four and move each crop on one step every time you replant, "
        "picking crops that suit the same field (most do best in a drained field), "
        "through families that don't share diseases: for example spelt, turnip, rye, soybean (grain, roots, grain, legume: the old Norfolk four-course).\n\n"
        f"See also: {page_link('irrigation', 'Irrigation layouts')} · {page_link('wetsoil', 'Wet soil and waterlogging')} · {page_link('rotation', 'Rotation chart')}")

    # ---- 8. Irrigation layouts (numbers from tools/irrigation_study.py)
    irr_path = os.path.join(ROOT, "tools", "irrigation-summary.json")
    if os.path.exists(irr_path):
        irr = load_json5ish(irr_path)
        seasons = irr.get("seasons", 4)
        top = irr["overall"]
        best_lines = "\n".join(f"<strong>{c.capitalize()}</strong> ({b['climate'].lower()}, ideal {b['band'][0]}-{b['band'][1]}%): {b['layout'].lower()}, {b['vs']:.2f}x vanilla "
                                f"(drained {b['drained_vs']:.2f}x, moist {b['moist_vs']:.2f}x, rain only {b['rain_vs']:.2f}x)"
                                for c, b in irr["best"].items())
        field_lines = "\n".join(f"• <strong>{f['name']}</strong> ({f['moisture'][0]}-{f['moisture'][1]}%): {f['note'].split(': ')[0]}. "
                                 f"Best for {', '.join(c.capitalize() for c in f['crops']) or 'nothing grown alone'}."
                                 for f in irr["fields"].values())
        climates = []
        for m in irr["mixed"].values():
            if m["climate"] not in climates:
                climates.append(m["climate"])
        cover_lines = "\n".join(
            f"<strong>{clim}</strong>\n" + "\n".join(
                f"• {' → '.join(x.capitalize() for x in r['crops'])} ({r['layout'].lower()}): best for "
                + ", ".join(f"{c.capitalize()} ({r['crop'][c]['yield_pct']:.0f}%)" for c in r['best_for'])
                for r in rows)
            for clim, rows in irr.get("cover", {}).items())
        nut = irr.get("nutrients", {})
        cover_u_lines = "\n".join(
            f"<strong>{clim}</strong>\n" + "\n".join(
                f"• {' → '.join(x.capitalize() for x in r['crops'])} ({r['layout'].lower()}): best for "
                + ", ".join(f"{c.capitalize()} ({r['crop'][c]['yield_pct']:.0f}%)" for c in r['best_for'])
                for r in rows)
            for clim, rows in irr.get("cover_unfert", {}).items())
        nut_line = ("Nitrogen: " + ", ".join(c.capitalize() for c, n in nut.items() if n == "N")
                    + ". Phosphorus: " + ", ".join(c.capitalize() for c, n in nut.items() if n == "P" and c != "bellpepper")
                    + ". Potassium: " + ", ".join(c.capitalize() for c, n in nut.items() if n == "K" and c != "bellpepper") + ".") if nut else ""
        mixed_lines = "\n".join(
            f"<strong>{clim}</strong>\n" + "\n".join(
                f"• {m['layout']}: {' → '.join(x.capitalize() for x in m['crops'])}: <strong>{m['rotated_vs']:.2f}x vanilla</strong> (never moved: {m['unrotated_vs']:.2f}x)"
                for m in irr["mixed"].values() if m["climate"] == clim)
            for clim in climates)
        add_page(8, "irrigation", "Irrigation layouts",
            f"Which way to water a field? These numbers come from a simulation of {seasons} seasons of the game's rain, drying and growth, "
            f"this mod's water rules, its diseases and its {page_link('growingwell', 'growing bonuses')}, compared with the same crops in an unmodded game.\n\n"
            "<strong>Three even fields</strong>\n"
            "Run channels along two sides of a field, 10 blocks apart, and the whole field sits at one moisture. How deep the water is decides which:\n"
            + field_lines + "\n"
            "For a bigger field, repeat the pattern: channel, 10 rows, channel, 10 rows. Run the channels a few blocks past the ends, or the corners come out drier. "
            "It's how real fields have long been laid out, from Aztec chinampas to Dutch polders: the whole field drained to one water table, "
            "and the crop chosen to suit the field.\n\n"
            "<strong>Rotate, and you beat vanilla</strong>\n"
            "Split the field into four quarters and move each crop on one step every time you replant. Every crop in a rotation passes through "
            "the same ground, so pick crops that suit the same field. The best rotation found for each field:\n" + mixed_lines + "\n\n"
            + ("<strong>A rotation for every crop</strong>\n"
               "Whatever you want to grow, here is the rotation where it does best in each climate. The percentage is what "
               "that crop gives per planting, against a full, healthy harvest. Some crops just don't suit some climates: "
               "rye and turnip die in the heat, rice and peanut in the cold.\n" + cover_lines + "\n\n" if cover_lines else "")
            + ("<strong>Without fertiliser</strong>\n"
               "The numbers above assume you keep the soil fed. On medium soil that is never fertilised, crops slow as the nutrient they use "
               f"runs low, so take turns between nutrients and put a legume (which leaves {irr.get('legume_n', 0):g} nitrogen) before a hungry grain. "
               + nut_line + " The rotation where each crop does best without fertiliser:\n" + cover_u_lines + "\n\n" if cover_u_lines else "")
            + f"<strong>Which field for each crop</strong> (grown alone, never moved: the worst case for disease)\n" + best_lines + "\n\n"
            "<strong>Things the numbers show</strong>\n"
            f"• Growing one crop in one place loses to vanilla: diseases build up. With rain only it averages {top['rain_vs']:.2f}x.\n"
            "• A drained field suits most crops: 50% is already inside nearly every crop's band, and root and stem diseases stay quiet. "
            "Pumpkins, peppers and legumes do far worse in a moist field.\n"
            "• A moist field is for crops that don't mind the wet: grains, cabbage and turnip, amaranth, cassava, and rice without a paddy.\n"
            "• Level water suits rice, which is grown flooded, and nothing else.\n"
            "• A single water block (a well) only wets a little, but several add up, unevenly.\n"
            "• Rotating between crops that share a disease (turnip, soybean and carrot all catch white mold) barely helps. Put a grain in between.\n"
            "• Uneven watering makes blocks ripen at different times, so sick plants are always standing somewhere to infect young ones "
            "(a green bridge). Harvesting and replanting a field all at once breaks it.\n\n"
            f"See also: {page_link('growingwell', 'Growing well')} · {page_link('wetsoil', 'Wet soil and waterlogging')} · {page_link('rotation', 'Rotation chart')}")

    # ---- 8. One page per disease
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
        add_page(20 + i, f"disease-{p['code']}", lang_name(lang, p["code"]), text)
        if t.get("summary"):
            lang[f"pathogen-{p['code']}-summary"] = t["summary"]

    with open(lang_path, "w", encoding="utf-8") as f:
        json.dump(lang, f, indent=2, ensure_ascii=False)
        f.write("\n")
    print(f"Wrote {len(pages)} handbook pages to {os.path.relpath(out_dir, ROOT)}")


if __name__ == "__main__":
    main()
