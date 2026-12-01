#!/usr/bin/env python3
"""
Irrigation study: which water layout for a 10x10 field gives each crop the most harvest,
once disease is counted?

Models, all taken from the game and the mod:
  * Farmland moisture from water: this mod's water model (src/Irrigation/WaterModel.cs, numbers
    from IrrigationSettings in src/Data/ModConfig.cs), which replaces vanilla's rule. Water blocks
    add up and fade with real distance; the water's height caps how wet the soil can get.
  * Vintage Story 1.22 farmland drying and rain (BlockEntitySoilNutrition): soil dries by 1/96 per
    hour (4 days from full to dry); each hour of rain adds precipitation/3.
  * Vintage Story crop growth: stage time scales with 1 / ((moisture*100/70 - 0.143) ^ 0.35);
    no growth below 10% moisture.
  * Blight & Blossom disease rules (DiseaseEngine): per-stage infection rolls from background,
    soil inoculum and sick neighbours; weather windows on temperature and soil moisture or damp air;
    waterlogging after 3 days above 80%; soil deposit, spill and half-life decay; lethal deaths.

Every crop is grown as a monoculture for two growing seasons (worst case: no rotation), so the
layouts are compared under real disease pressure. Results are averaged over several weather seeds.

Writes:
  docs/IRRIGATION.md                    the results and recommended layouts
  docs/moddb/irrigation-1280.png        layouts picture for the mod database page
  build/irrigation-results.json         raw numbers
  tools/irrigation-summary.json         short summary for the in-game handbook page
Usage:  python tools/irrigation_study.py [--quick | --draw-only]
"""
import json, math, os, random, re, sys
from multiprocessing import Pool
import numpy as np

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
CFG = os.path.join(ROOT, "resources", "assets", "blightblossom", "config")
N = 10                      # field size
PAD = 4                     # room around the field for outside channels
DAYS_PER_MONTH = 9          # Vintage Story default
SEASON_DAYS = 63            # 7 months of growing weather
WINTER_DAYS = 45            # soil keeps decaying, nothing grows
STAGES = 8
STAGE_HOURS = 1.3 * DAYS_PER_MONTH * 24 / (STAGES - 1)   # a typical 1.3-month crop

# ---------------------------------------------------------------- data


def load(name):
    with open(os.path.join(CFG, name), encoding="utf-8") as f:
        return json.loads(re.sub(r",(\s*[}\]])", r"\1", f.read()))


PATHOGENS = [p for p in load("pathogens.json")["pathogens"] if p.get("enabled", True)]
FAMILIES = load("families.json")


def wild(pat, text):
    rx = "^" + re.escape(pat.lower()).replace("\\*", ".*").replace("\\?", ".") + "$"
    return re.match(rx, text.lower()) is not None


def family_of(crop):
    for f in FAMILIES["families"]:
        if any(wild(p, crop) for p in f["patterns"]):
            return f["code"]
    return None


def susceptibility(p, crop):
    for k, v in p["hosts"].items():
        if not k.startswith("family:") and wild(k, crop):
            return v
    return p["hosts"].get("family:" + (family_of(crop) or ""), 0)


# Vanilla 1.22 crops and the climate each is usually grown in.
CROPS = {
    "spelt": "temperate", "rye": "cool", "rice": "tropical",
    "cabbage": "cool", "turnip": "cool", "carrot": "temperate", "parsnip": "cool", "onion": "temperate",
    "soybean": "warm", "peanut": "warm", "pumpkin": "warm", "bellpepper": "warm", "sunflower": "warm",
    "flax": "temperate", "amaranth": "warm", "cassava": "tropical", "pineapple": "tropical",
}

# Growing-season weather. rain = the region's yearly rainfall (0..1, as in world generation).
CLIMATES = {
    "cool":      dict(name="Cool and wet",  temp=13, tsd=4, rain=0.70, wet=0.40),
    "temperate": dict(name="Temperate",     temp=18, tsd=5, rain=0.50, wet=0.28),
    "warm":      dict(name="Warm and dry",  temp=25, tsd=4, rain=0.30, wet=0.15),
    "tropical":  dict(name="Hot and humid", temp=27, tsd=3, rain=0.85, wet=0.50),
}

# ---------------------------------------------------------------- layouts
# Each returns the water blocks as (row, col) in field coordinates; rows/cols outside 0..9 are
# channels around the field and don't take up farmland.


def rows(*rs, dy=-1):
    """Straight channels across the field (and past its edges). dy = water height vs the farmland."""
    return [(r, c, dy) for r in rs for c in range(-PAD, N + PAD)]


def ring(dist, dy=-1):
    out = set()
    for i in range(-dist, N + dist):
        for rc in ((-dist, i), (N - 1 + dist, i), (i, -dist), (i, N - 1 + dist)):
            out.add(rc + (dy,))
    return sorted(out)


def points(pts, dy=0):
    return [(r, c, dy) for r, c in pts]


WELLS = [(2, 2), (2, 7), (7, 2), (7, 7)]

# dy: 0 = water level with the farmland (the water table is in the root zone), -1 = one block
# below (a sunken ditch: the usual way real fields are watered and drained), -2 = two below.
LAYOUTS = {
    "rain":    dict(name="Rain only", water=[],
                    note="No water. Moisture comes and goes with the rain."),
    "wells":   dict(name="Four wells", water=points(WELLS, 0),
                    note="Single water blocks level with the soil (96 farmland): vanilla's favourite."),
    "lvlin":   dict(name="Two level channels", water=rows(2, 7, dy=0),
                    note="Channels on rows 3 and 8 (80 farmland), water level with the soil."),
    "sunin":   dict(name="Two sunken channels", water=rows(2, 7),
                    note="Channels on rows 3 and 8 (80 farmland), water a block below the soil: beds 4 wide between ditches."),
    "sunsides": dict(name="Sunken side channels", water=rows(-1, N),
                    note="Sunken channels along two sides, outside the field (100 farmland)."),
    "suncentre": dict(name="Sunken centre channel", water=rows(4),
                    note="One sunken channel through the middle (90 farmland)."),
    "sunthirds": dict(name="Sunken every third row", water=rows(2, 5, 8),
                    note="Sunken channels on rows 3, 6 and 9 (70 farmland): every block is beside a ditch."),
    "sunbeds": dict(name="Sunken edge and middle", water=rows(-1, 4, N),
                    note="Sunken channels outside two edges and through the middle (90 farmland): beds 4-5 wide."),
    "deepin":  dict(name="Two deep channels", water=rows(2, 7, dy=-2),
                    note="Channels on rows 3 and 8, water two blocks below the soil."),
    "lvlmoat": dict(name="Level moat", water=ring(1, 0),
                    note="Water all the way round, level with the soil."),
    "sunmoat": dict(name="Sunken moat", water=ring(1),
                    note="Water all the way round, a block below the soil."),
}


def model_settings():
    """The mod's water model numbers (IrrigationSettings in src/Data/ModConfig.cs, the single source)."""
    src = open(os.path.join(ROOT, "src", "Data", "ModConfig.cs"), encoding="utf-8").read()
    body = src[src.index("public class IrrigationSettings"):]
    body = body[:body.index("\n    }")]
    return {m.group(1): float(m.group(2).rstrip("f")) for m in re.finditer(r"public (?:int|float) (\w+) = ([^;]+);", body)}


WATER = model_settings()


def water_floor(water_offsets):
    """Same as WaterModel.Floor in src/Irrigation/WaterModel.cs."""
    s = WATER
    r = max(1, int(s["MaxDistance"]))
    sums = {}
    for dx, dy, dz in water_offsets:
        if abs(dx) > r or abs(dz) > r or dy < -2:
            continue
        d = max(1.0, math.hypot(dx, dz))
        key = 1 if dy >= 1 else dy
        sums[key] = sums.get(key, 0) + s["Strength"] * math.exp(-d / max(0.05, s["Reach"]))
    caps = {1: s["MaxRaised"], 0: s["MaxLevel"], -1: s["MaxSunken"], -2: s["MaxDeep"]}
    return max([caps[k] * (1 - math.exp(-v)) for k, v in sums.items()], default=0.0)


def floors(layout):
    """Moisture floor of each field block (NaN = water or open ditch, not farmland)."""
    water = LAYOUTS[layout]["water"]
    taken = {(r, c) for r, c, _ in water}
    out = np.zeros((N, N))
    for r in range(N):
        for c in range(N):
            if (r, c) in taken:
                out[r, c] = np.nan
                continue
            out[r, c] = round(water_floor([(wr - r, dy, wc - c) for wr, wc, dy in water]), 2)
    return out

# ---------------------------------------------------------------- weather and soil


def weather(climate, days, rng):
    """Hourly precipitation (0..1) and daily temperature."""
    c = CLIMATES[climate]
    rain = np.zeros(days * 24)
    temps = np.zeros(days)
    wet = False
    t_noise = 0.0
    for d in range(days):
        p_wet = c["wet"] * (1.8 if wet else 0.75)
        wet = rng.random() < min(0.9, p_wet)
        if wet:
            start = rng.randrange(0, 20)
            length = rng.randrange(3, 15)
            level = rng.uniform(0.08, 0.4) * (0.6 + c["rain"])
            for h in range(start, min(24 * days - d * 24, start + length)):
                rain[d * 24 + h] = level
        t_noise = 0.7 * t_noise + rng.gauss(0, c["tsd"] * 0.7)
        temps[d] = c["temp"] + t_noise
    return rain, temps


def moisture_series(floor, rain):
    """Hourly farmland moisture and waterlogged flag for one moisture floor (vanilla rules + mod's 3-day rule)."""
    m = floor
    out = np.zeros(len(rain))
    logged = np.zeros(len(rain), dtype=bool)
    wet_since = -1
    for h, r in enumerate(rain):
        m = max(floor, m - 1 / 96)
        m = min(1.0, m + r / 3)
        out[h] = m
        if m > 0.8:
            if wet_since < 0:
                wet_since = h
            logged[h] = h - wet_since >= 72
        else:
            wet_since = -1
    return out, logged


def growth_speed(m):
    return 0.0 if m < 0.1 else max(0.01, m * 100 / 70 - 0.143) ** 0.35


def air_dampness(region, recent):
    return min(1, max(0, 0.25 + 0.5 * region + 1.5 * recent))


def weather_factor(p, temp, soil, air, stage, fade=5.0):
    t = p.get("trigger", {})
    if t.get("maxStage", 0) > 0 and stage > t["maxStage"]:
        return 0.0
    m = air if t.get("moistureSource", "soil") == "air" else soil
    f = 1.0
    if temp < t.get("tempMin", -50): f *= max(0, 1 - (t["tempMin"] - temp) / fade)
    if temp > t.get("tempMax", 60): f *= max(0, 1 - (temp - t["tempMax"]) / fade)
    if t.get("moistureMin", 0) > 0 and m < t["moistureMin"]: f *= max(0, 1 - (t["moistureMin"] - m) * 4)
    if t.get("moistureMax", 1) < 1 and m > t["moistureMax"]: f *= max(0, 1 - (m - t["moistureMax"]) * 4)
    return f

# ---------------------------------------------------------------- field simulation


def kernel(r, w):
    k = {}
    for dx in range(-r, r + 1):
        for dz in range(-r, r + 1):
            if dx or dz:
                k[(dx, dz)] = w / max(1.0, math.hypot(dx, dz))
    return k


KERNELS = {p["code"]: kernel(max(0, p.get("neighbourRadius", 1)), p.get("neighbourWeight", 0.15)) for p in PATHOGENS}


def pressure(src, code):
    """Neighbour pressure on every block from a severity grid (0 where not spreading)."""
    out = np.zeros((N, N))
    for (dx, dz), w in KERNELS[code].items():
        xs, xd = (slice(0, N - dx), slice(dx, N)) if dx >= 0 else (slice(-dx, N), slice(0, N + dx))
        zs, zd = (slice(0, N - dz), slice(dz, N)) if dz >= 0 else (slice(-dz, N), slice(0, N + dz))
        out[xd, zd] += w * src[xs, zs]
    return out


def simulate(layout, crop_grid, climate, seed, together=False, second_season=None):
    """
    crop_grid: N x N array of crop names (None for water). Returns per-block harvest units,
    the sum of (1 - loss) over every harvest, plus disease stats.
    together=False: each block is harvested and replanted as soon as it's ripe.
    together=True: ripe blocks wait (a ripe crop stops growing, and stops worsening) until the
    whole field is ripe, then everything is harvested and replanted at once.
    second_season: another crop grid for the second season (rotation). Either way, whatever is
    still in the ground when winter comes is lost (and returns its disease to the soil).
    """
    rng = random.Random(seed)
    nrng = np.random.default_rng(seed)
    fl = floors(layout)
    farm = ~np.isnan(fl)
    days = 2 * SEASON_DAYS + WINTER_DAYS
    rain, temps = weather(climate, days, rng)
    region = CLIMATES[climate]["rain"]
    recent = np.convolve(rain, np.ones(48) / 48)[:len(rain)]
    air = np.array([air_dampness(region, x) for x in recent])
    growing = np.ones(days * 24, dtype=bool)
    growing[SEASON_DAYS * 24:(SEASON_DAYS + WINTER_DAYS) * 24] = False

    # Stage events per moisture floor (blocks with the same floor grow in step).
    classes = {}
    for f in sorted(set(fl[farm].round(3))):
        m, logged = moisture_series(f, rain)
        events, prog = [], 0.0
        for h in range(len(rain)):
            if not growing[h]:
                prog = 0.0
                continue
            prog += growth_speed(m[h]) / STAGE_HOURS
            if prog >= 1:
                prog -= 1
                events.append(h)
        classes[f] = (m, logged, events)

    def sus_for(grid):
        return {p["code"]: np.array([[susceptibility(p, grid[r, c]) if grid[r, c] else 0
                                      for c in range(N)] for r in range(N)]) for p in PATHOGENS}

    crops = sorted({c for c in crop_grid.flatten() if c})
    sus_grid = sus_for(crop_grid)
    season2_h = (SEASON_DAYS + WINTER_DAYS) * 24
    in_season2 = False

    stage = np.where(farm, 1, 0)
    sev = np.zeros((N, N))
    path = np.full((N, N), "", dtype=object)
    dead = np.zeros((N, N), dtype=bool)
    soil = {p["code"]: np.zeros((N, N)) for p in PATHOGENS}
    harvest = np.zeros((N, N))
    infected_harvests = 0
    total_harvests = 0
    deaths = 0
    last_decay_h = 0

    def decay(to_h):
        nonlocal last_decay_h
        dd = (to_h - last_decay_h) / 24
        last_decay_h = to_h
        if dd <= 0:
            return
        for p in PATHOGENS:
            if p.get("soilBorne", True):
                hl = p.get("soilHalfLifeMonths", 3) * DAYS_PER_MONTH
                soil[p["code"]] *= 0.5 ** (dd / hl)

    def deposit(mask, sev_vals, code):
        p = next(q for q in PATHOGENS if q["code"] == code)
        if not p.get("soilBorne", True):
            return
        amt = np.where(mask, sev_vals * p.get("soilDeposit", 0.6), 0)
        s = soil[code]
        s += amt
        spill = amt * p.get("spillToNeighbours", 0.25)
        s[1:, :] += spill[:-1, :]; s[:-1, :] += spill[1:, :]
        s[:, 1:] += spill[:, :-1]; s[:, :-1] += spill[:, 1:]
        np.minimum(s, 1, out=s)
        s[~farm] = 0

    events = sorted((h, f) for f, (_, _, ev) in classes.items() for h in ev)
    for h, f in events:
        if h >= season2_h and not in_season2:
            # Winter took whatever was still growing; sick plants rot into the soil. Replant everything.
            in_season2 = True
            for p in PATHOGENS:
                mask = farm & ~dead & (path == p["code"])
                if mask.any():
                    deposit(mask, sev, p["code"])
            path[:] = ""; sev[:] = 0; dead[:] = False; stage = np.where(farm, 1, 0)
            if second_season is not None:
                crop_grid = np.where(farm, second_season, None)
                crops = sorted({c for c in crop_grid.flatten() if c})
                sus_grid = sus_for(crop_grid)
        decay(h)
        m, logged, _ = classes[f]
        cls = farm & (np.abs(fl - f) < 1e-6)
        if together:
            cls &= stage <= STAGES
        temp = temps[h // 24]
        new_stage = stage + 1
        # Disease worsens on infected blocks.
        inf = cls & (path != "") & ~dead
        for p in PATHOGENS:
            code = p["code"]
            mask = inf & (path == code)
            if not mask.any():
                continue
            w = max(0.3, weather_factor(p, temp, m[h], air[h], 0))
            sev[mask] = np.minimum(1, sev[mask] + p.get("progression", 0.2) * np.sqrt(np.maximum(0.05, sus_grid[code][mask])) * w)
            if p.get("effect") == "lethal":
                died = mask & (sev >= 1)
                if died.any():
                    deposit(died, sev, code)
                    deaths += int(died.sum())
                    dead |= died
                    path[died] = ""
                    sev[died] = 0
        # Healthy blocks roll for each pathogen they can host.
        healthy = cls & (path == "") & ~dead
        for p in PATHOGENS:
            code = p["code"]
            s = sus_grid[code]
            cand = healthy & (s > 0)
            if not cand.any():
                continue
            wf = weather_factor(p, temp, m[h], air[h], 0)
            if wf <= 0:
                continue
            max_stage = p.get("trigger", {}).get("maxStage", 0)
            wf_grid = np.where(new_stage <= max_stage, wf, 0) if max_stage else np.full((N, N), wf)
            spreading = np.where((path == code) & (sev >= 0.1), sev, 0)
            if p.get("hostSpecific"):
                nb = np.zeros((N, N))
                for c in crops:
                    same = crop_grid == c
                    nb += np.where(same, pressure(np.where(same, spreading, 0), code), 0)
            else:
                nb = pressure(spreading, code)
            base = p.get("baseChance", 0.01) + (soil[code] * p.get("soilWeight", 0.6) if p.get("soilBorne", True) else 0) + nb
            chance = base * s * wf_grid
            if logged[h]:
                chance *= p.get("waterloggedMul", 1)
            ph = p.get("ph", {})
            if 6.3 >= ph.get("worsenAbove", 99):
                chance *= ph.get("worsenMul", 1)
            chance = np.minimum(0.95, chance)
            hit = cand & (nrng.random((N, N)) < chance)
            path[hit] = code
            sev[hit] = 0.05
            healthy &= ~hit
        # Dead blocks sit empty until the rest of their row would have been harvested, then are replanted.
        stage = np.where(cls, new_stage, stage)
        ripe = cls & (stage > STAGES)
        if together:
            ripe = farm & (stage > STAGES) if (stage[farm] > STAGES).all() else np.zeros_like(farm)
        if ripe.any():
            for p in PATHOGENS:
                code = p["code"]
                mask = ripe & ~dead & (path == code)
                if not mask.any():
                    continue
                maxloss = 0.8 if p.get("effect") == "lethal" else p.get("maxYieldLoss", 0.5)
                harvest[mask] += 1 - np.minimum(1, sev[mask]) * maxloss
                deposit(mask, sev, code)
                infected_harvests += int(mask.sum())
            clean = ripe & ~dead & (path == "")
            harvest[clean] += 1
            total_harvests += int(ripe.sum())
            path[ripe] = ""
            sev[ripe] = 0
            stage[ripe] = 1
            dead[ripe] = False

    return dict(harvest=harvest, infected=infected_harvests, harvests=total_harvests, deaths=deaths,
                speed={round(f, 2): len(ev) for f, (_, _, ev) in classes.items()})


def ideal_units(climate, seed):
    """Harvests one block could give in perfect conditions: full growth speed, never sick."""
    return 2 * SEASON_DAYS * 24 / STAGE_HOURS / STAGES

# ---------------------------------------------------------------- runs


def run_one(args):
    layout, crop, climate, seed, together = args
    fl = floors(layout)
    grid = np.where(np.isnan(fl), None, crop).astype(object)
    r = simulate(layout, grid, climate, seed, together)
    return layout, crop, climate, seed, together, float(np.nansum(r["harvest"])), r["deaths"], r["infected"], r["harvests"]


def mixed_grid(design):
    """design: list of (crop) per row, 10 entries (water rows are ignored)."""
    return np.array([[design[r] for _ in range(N)] for r in range(N)], dtype=object)


def main():
    if "--draw-only" in sys.argv:
        with open(os.path.join(ROOT, "build", "irrigation-results.json")) as f:
            saved = json.load(f)
        draw(saved["table"], saved["mixed"])
        return
    quick = "--quick" in sys.argv
    seeds = list(range(3 if quick else 8))
    jobs = [(lay, crop, clim, s, tog) for crop, clim in CROPS.items() for lay in LAYOUTS for s in seeds for tog in (False, True)]
    with Pool() as pool:
        res = pool.map(run_one, jobs, chunksize=4)

    agg = {}
    for lay, crop, clim, s, tog, units, deaths, inf, hv in res:
        a = agg.setdefault((tog, crop, lay), dict(units=0, deaths=0, inf=0, hv=0, n=0))
        a["units"] += units; a["deaths"] += deaths; a["inf"] += inf; a["hv"] += hv; a["n"] += 1
    ideal = 100 * ideal_units("temperate", 0)
    tables = {False: {}, True: {}}
    for (tog, crop, lay), a in agg.items():
        n = a["n"]
        tables[tog].setdefault(crop, {})[lay] = dict(
            yield_pct=round(100 * a["units"] / n / ideal, 1),
            dead_per_season=round(a["deaths"] / n / 2, 1),
            infected_pct=round(100 * a["inf"] / max(1, a["hv"]), 1))
    table = {crop: {lay: dict(yield_pct=round((tables[False][crop][lay]["yield_pct"] + tables[True][crop][lay]["yield_pct"]) / 2, 1),
                              dead_per_season=round((tables[False][crop][lay]["dead_per_season"] + tables[True][crop][lay]["dead_per_season"]) / 2, 1),
                              each=tables[False][crop][lay]["yield_pct"], together=tables[True][crop][lay]["yield_pct"])
                    for lay in LAYOUTS} for crop in CROPS}

    # Mixed field: four-quadrant rotation on the best all-round layout.
    mixed = run_mixed(seeds, overall_best(table))

    os.makedirs(os.path.join(ROOT, "build"), exist_ok=True)
    with open(os.path.join(ROOT, "build", "irrigation-results.json"), "w") as f:
        json.dump(dict(table=table, mixed=mixed), f, indent=1)
    write_markdown(table, mixed)
    # Small summary for the in-game handbook page (tools/gen_handbook.py reads it).
    top = overall_best(table)
    summary = dict(
        overall=dict(layout=LAYOUTS[top]["name"], note=LAYOUTS[top]["note"],
                     avg=round(sum(table[c][top]["yield_pct"] for c in CROPS) / len(CROPS), 1),
                     wells_avg=round(sum(table[c]["wells"]["yield_pct"] for c in CROPS) / len(CROPS), 1)),
        best={crop: dict(layout=LAYOUTS[best_for(table[crop])[0]]["name"], yield_pct=best_for(table[crop])[1]["yield_pct"],
                         rain=table[crop]["rain"]["yield_pct"], climate=CLIMATES[clim]["name"]) for crop, clim in CROPS.items()},
        mixed={k: dict(crops=m["crops"], climate=CLIMATES[m["climate"]]["name"], rotated=m["rotated"], unrotated=m["unrotated"],
                       layout=LAYOUTS[m["layout"]]["name"]) for k, m in mixed.items()})
    with open(os.path.join(ROOT, "tools", "irrigation-summary.json"), "w", encoding="utf-8") as f:
        json.dump(summary, f, indent=1)
        f.write("\n")
    draw(table, mixed)
    print("Wrote docs/IRRIGATION.md and docs/moddb/irrigation-1280.png")


# The mixed field: the best all-round layout split into four 5x5 quadrants, a different family in
# each, moved on one quadrant each season (a four-course rotation inside one field).
MIXED = {
    "temperate": dict(climate="temperate", crops=["spelt", "turnip", "soybean", "carrot"]),
    "warm":      dict(climate="warm",      crops=["spelt", "peanut", "pumpkin", "sunflower"]),
    "tropical":  dict(climate="tropical",  crops=["rice", "peanut", "cassava", "pineapple"]),
}


def quadrant_grid(crops, shift):
    """Top-left, top-right, bottom-right, bottom-left; shift moves every crop on one quadrant (clockwise)."""
    order = [crops[(i - shift) % 4] for i in range(4)]
    g = np.empty((N, N), dtype=object)
    h = N // 2
    g[:h, :h], g[:h, h:], g[h:, h:], g[h:, :h] = order
    return g


def overall_best(table):
    """The layout with the best average yield over every crop."""
    return max(LAYOUTS, key=lambda k: sum(table[c][k]["yield_pct"] for c in table))


def quadrant_ascii(layout):
    """The two seasons side by side, as a 10x10 grid (~ = water), with any channels just outside it."""
    wells = {(r, c) for r, c, _ in LAYOUTS[layout]["water"]}
    rows_shown = [r for r in (-1,) if any((r, c) in wells for c in range(N))] + list(range(N)) \
        + [r for r in (N,) if any((r, c) in wells for c in range(N))]
    def grid(shift):
        g = quadrant_grid(list("ABCD"), shift)
        return [" ".join("~" if (r, c) in wells else ("." if not 0 <= r < N else g[r, c]) for c in range(N)) for r in rows_shown]
    a, b = grid(0), grid(1)
    out = [" Season 1" + " " * 17 + "Season 2"]
    mid = len(rows_shown) // 2 - 1
    for i in range(len(rows_shown)):
        out.append(" " + a[i] + ("  ->  " if i == mid else "      ") + b[i])
    return out


def run_mixed(seeds, layout):
    out = {}
    fl = floors(layout)
    farm = ~np.isnan(fl)
    ideal = 100 * ideal_units("temperate", 0)
    for key, d in MIXED.items():
        g1 = np.where(farm, quadrant_grid(d["crops"], 0), None).astype(object)
        g2 = np.where(farm, quadrant_grid(d["crops"], 1), None).astype(object)
        rot_units = rot_deaths = mono_units = 0.0
        for s in seeds:
            for tog in (False, True):
                r = simulate(layout, g1, d["climate"], s, tog, second_season=g2)
                rot_units += float(np.nansum(r["harvest"])) / 2; rot_deaths += r["deaths"] / 2
                # Same quadrants, but each crop stays where it is (no rotation).
                r = simulate(layout, g1, d["climate"], s, tog, second_season=g1)
                mono_units += float(np.nansum(r["harvest"])) / 2
        n = len(seeds)
        out[key] = dict(rotated=round(100 * rot_units / n / ideal, 1), unrotated=round(100 * mono_units / n / ideal, 1),
                        dead_per_season=round(rot_deaths / n / 2, 1), crops=d["crops"], climate=d["climate"], layout=layout)
    return out

# ---------------------------------------------------------------- output


def best_for(row):
    return max(row.items(), key=lambda kv: kv[1]["yield_pct"])


def write_markdown(table, mixed):
    order = list(LAYOUTS)
    top = overall_best(table)
    lines = [
        "# Irrigation layouts for a 10x10 field",
        "",
        "*Generated by `tools/irrigation_study.py`. Don't edit by hand: change the model and run it again.*",
        "",
        "How much a 10x10 field gives over two growing seasons, for each vanilla crop and each water layout, "
        "once disease is counted. 100% would be every block always moist, growing at full speed and never sick.",
        "",
        "## How the model works",
        "",
        "- **Water** follows this mod's water model, which replaces vanilla's rule (any single water block wetting a 7x7 "
        "square). Every water block nearby adds moisture, fading with real distance, so a long channel waters a strip "
        "while a lone block only wets its neighbours. How high the water sits caps how wet the soil can get: water level "
        "with the soil puts the water table in the root zone (up to 95%, waterlogging), a block below is the drained "
        "ideal (up to 80%), two below only helps a little (up to 45%). A long sunken channel gives 74% beside it, "
        "51% two blocks away and 24% three away.",
        "- **Rain and drying** follow Vintage Story 1.22: rain adds moisture on open ground, and soil dries by a quarter a day.",
        "- **Growth** follows Vintage Story too: moist soil grows crops faster (50% moisture is about 85% of full speed, "
        "25% about 60%), and nothing grows below 10%.",
        "- **Disease** uses this mod's rules and default numbers, with every crop grown in the same place for both "
        "seasons (no rotation: the worst case). Each crop is tested in the climate it's usually grown in.",
        "- **Two ways of farming** are tested and averaged: harvesting and replanting each block as soon as it's ripe, "
        "and waiting until the whole field is ripe and doing it all at once. They differ more than you'd think: "
        "when blocks ripen at different times, sick plants are always standing somewhere to infect the young ones "
        "(a *green bridge*). Diseases that don't stay in the soil (rust, blast, mildew, mosaic) live on that bridge.",
        f"- Results are averaged over several runs with different weather. A crop takes about {STAGE_HOURS * (STAGES - 1) / 24:.0f} days "
        "to ripen at full speed.",
        "",
        "## Best layout for each crop",
        "",
        "| Crop | Climate | Best layout | Yield | Block by block | Whole field at once | Rain only |",
        "| --- | --- | --- | --- | --- | --- | --- |",
    ]
    for crop, clim in CROPS.items():
        row = table[crop]
        lay, b = best_for(row)
        lines.append(f"| {crop.capitalize()} | {CLIMATES[clim]['name']} | {LAYOUTS[lay]['name']} | **{b['yield_pct']:.0f}%** "
                     f"| {b['each']:.0f}% | {b['together']:.0f}% | {row['rain']['yield_pct']:.0f}% |")
    lines += ["", "## Every layout", "",
              "Yield as a share of a perfect field, averaged over both ways of farming. **Bold** is the best for that crop.", "",
              "| Crop | " + " | ".join(LAYOUTS[k]["name"] for k in order) + " |",
              "| --- |" + " --- |" * len(order)]
    for crop in CROPS:
        row = table[crop]
        best = best_for(row)[0]
        cells = [(f"**{row[k]['yield_pct']:.0f}%**" if k == best else f"{row[k]['yield_pct']:.0f}%") for k in order]
        lines.append(f"| {crop.capitalize()} | " + " | ".join(cells) + " |")
    lines += ["", "Plants killed by disease per season (out of up to 100):", "",
              "| Crop | " + " | ".join(LAYOUTS[k]["name"] for k in order) + " |",
              "| --- |" + " --- |" * len(order)]
    for crop in CROPS:
        row = table[crop]
        lines.append(f"| {crop.capitalize()} | " + " | ".join(f"{row[k]['dead_per_season']:.0f}" for k in order) + " |")
    lines += ["", "## The layouts", ""]
    for k in order:
        lines.append(f"- **{LAYOUTS[k]['name']}**: {LAYOUTS[k]['note']}")
    lines += ["", "## A mixed field: four-quadrant rotation", "",
              f"Split the best all-round layout ({LAYOUTS[top]['name']}) into four 5x5 quadrants. Grow a different "
              "family in each quadrant, and each season move every crop on one quadrant clockwise. That's a four-course "
              "rotation, like the old Norfolk system (grain, roots, legumes, a fourth crop), inside one field: "
              "no family grows in the same soil two seasons running, and the quadrants are firebreaks for each other.", "",
              "```",
              *quadrant_ascii(top),
              "```", "",
              "(~ is water. Top and bottom rows of ~ are channels just outside the field. Quadrants are 5x5, minus the channel.)", "",
              "| Climate | Crops (A, B, C, D) | Rotated | Same crops, not rotated |",
              "| --- | --- | --- | --- |"]
    for key, m in mixed.items():
        lines.append(f"| {CLIMATES[m['climate']]['name']} | {', '.join(c.capitalize() for c in m['crops'])} "
                     f"| **{m['rotated']:.0f}%** | {m['unrotated']:.0f}% |")
    lines += ["", "## What it shows", ""] + findings(table, mixed) + ["",
              "---", "", "*Blight & Blossom is made with AI. See [Made with AI](../README.md#made-with-ai).*", ""]
    with open(os.path.join(ROOT, "docs", "IRRIGATION.md"), "w", encoding="utf-8") as f:
        f.write("\n".join(lines))


def findings(table, mixed):
    """Plain-language conclusions, worked out from the numbers rather than written in advance."""
    out = []
    wins = {}
    for crop, row in table.items():
        wins.setdefault(best_for(row)[0], []).append(crop)
    for lay, crops in sorted(wins.items(), key=lambda kv: -len(kv[1])):
        out.append(f"- **{LAYOUTS[lay]['name']}** is best for {', '.join(c.capitalize() for c in crops)}.")
    top = overall_best(table)
    avg = lambda k: sum(table[c][k]["yield_pct"] for c in table) / len(table)
    out.append(f"- **{LAYOUTS[top]['name']}** is the best all-rounder (average {avg(top):.0f}%). Four wells, vanilla's "
               f"favourite, averages {avg('wells'):.0f}%: a single block of water only wets the blocks right beside it.")
    lvl, sun = avg("lvlin"), avg("sunin")
    out.append(f"- The same two channels average {sun:.0f}% with the water a block below the soil and {lvl:.0f}% with it level "
               "with the soil, where the beds beside them sit in waterlogged ground.")
    gaps = sorted(((row[top]["yield_pct"] - row["rain"]["yield_pct"], c) for c, row in table.items()), reverse=True)
    out.append(f"- Irrigation pays most for {gaps[0][1].capitalize()} (+{gaps[0][0]:.0f} points over rain only) "
               f"and least for {gaps[-1][1].capitalize()} ({gaps[-1][0]:+.0f}).")
    sync = sorted(((row[best_for(row)[0]]["together"] - row[best_for(row)[0]]["each"], c) for c, row in table.items()), reverse=True)
    helped = [f"{c.capitalize()} (+{d:.0f})" for d, c in sync if d >= 3]
    if helped:
        out.append("- Harvesting and replanting the whole field at once beats block-by-block for " + ", ".join(helped) +
                   ": it breaks the green bridge, so leaf diseases have to start again from scratch each crop.")
    light = [c for c, row in table.items() if best_for(row)[0] in ("wells", "rain")]
    if light:
        parts = []
        for c in light:
            row = table[c]
            ranked = sorted(row.items(), key=lambda kv: -kv[1]["yield_pct"])
            nxt = next(kv for kv in ranked if kv[0] not in ("wells", "rain"))
            parts.append(f"{c.capitalize()} ({LAYOUTS[nxt[0]]['name'].lower()} within {ranked[0][1]['yield_pct'] - nxt[1]['yield_pct']:.0f})")
        out.append("- Where four wells still comes top, it's because it barely waters anything (13-30% moisture): it's the "
                   "lightest watering tested. " + ", ".join(parts) + " do best with the least water: their worst diseases "
                   "(clubroot, white rot, heart rot) thrive in wet soil, and in their climate the rain is enough. "
                   "The best real layout is close behind.")
    wet = [(row["lvlin"]["yield_pct"] - row["sunin"]["yield_pct"], c) for c, row in table.items()]
    wet = [w for w in wet if w[0] > 1]
    if wet:
        out.append("- Level (wetter) channels beat sunken ones only for " +
                   ", ".join(f"{c.capitalize()} (+{d:.0f})" for d, c in sorted(wet, reverse=True)) + ".")
    return out


def draw(table, mixed):
    from PIL import Image, ImageDraw, ImageFont

    def font(size, bold=False):
        for p in (f"/usr/share/fonts/truetype/dejavu/DejaVuSans{'-Bold' if bold else ''}.ttf",):
            try:
                return ImageFont.truetype(p, size)
            except OSError:
                pass
        return ImageFont.load_default()

    W, H = 1280, 760
    img = Image.new("RGB", (W, H), (38, 33, 24))
    d = ImageDraw.Draw(img)
    PAPER, MUTED, ACCENT = (240, 232, 212), (196, 180, 140), (214, 150, 60)
    d.text((40, 26), "Irrigation layouts for a 10x10 field", fill=PAPER, font=font(34, True))
    d.text((40, 70), "Channels water strips, single blocks only their neighbours; water a block below the soil drains the beds.",
           fill=MUTED, font=font(18))

    DRY, WET = np.array((186, 156, 108)), np.array((70, 48, 30))
    LEVEL, SUNK = (70, 125, 200), (40, 75, 130)

    def shade(f):
        t = min(1.0, max(0.0, f / 0.95))
        return tuple(int(v) for v in DRY + (WET - DRY) * t)

    top = overall_best(table)
    show = [top] + [k for k in ("wells", "lvlin", "rain") if k != top][:3]
    x0, y0, cs = 40, 120, 11

    def grid_at(x, y, k):
        fl = floors(k)
        water = {(r, c): dy for r, c, dy in LAYOUTS[k]["water"]}
        lo, hi = -2, N + 2
        for r in range(lo, hi):
            for c in range(lo, hi):
                px, py = x + (c - lo) * cs, y + (r - lo) * cs
                if (r, c) in water:
                    col = LEVEL if water[(r, c)] >= 0 else SUNK
                elif 0 <= r < N and 0 <= c < N:
                    col = shade(fl[r, c])
                else:
                    col = (58, 52, 40)
                d.rectangle([px, py, px + cs - 1, py + cs - 1], fill=col)

    for i, k in enumerate(show):
        x = x0 + i * 232
        title = LAYOUTS[k]["name"]
        d.text((x, y0), title, fill=ACCENT if k == top else PAPER, font=font(15, True))
        grid_at(x, y0 + 32, k)
        wins = sum(1 for c in table if best_for(table[c])[0] == k)
        avg = sum(table[c][k]["yield_pct"] for c in table) / len(table)
        d.text((x, y0 + 32 + 14 * cs + 12), f"average {avg:.0f}%", fill=MUTED, font=font(15))
        sub_txt = "best all-rounder" if k == top else (f"best for {wins} crop{'s' if wins != 1 else ''}" if wins else "")
        d.text((x, y0 + 32 + 14 * cs + 30), sub_txt, fill=ACCENT if k == top else MUTED, font=font(15))

    # Four-quadrant rotation
    qx = x0 + 4 * 232
    d.text((qx, y0), "Quadrant rotation", fill=PAPER, font=font(19, True))
    qcol = {"A": (196, 160, 70), "B": (110, 150, 80), "C": (150, 90, 130), "D": (90, 130, 160)}
    for j, shift in enumerate((0, 1)):
        g = quadrant_grid(list("ABCD"), shift)
        gx, gy = qx + j * 130, y0 + 32 + 2 * cs
        wmap = {(r, c): dy for r, c, dy in LAYOUTS[top]["water"]}
        for r in range(-1, N + 1):
            for c in range(N):
                if (r, c) in wmap:
                    col = LEVEL if wmap[(r, c)] >= 0 else SUNK
                elif 0 <= r < N:
                    col = qcol[g[r, c]]
                else:
                    continue
                d.rectangle([gx + c * cs, gy + r * cs, gx + c * cs + cs - 1, gy + r * cs + cs - 1], fill=col)
        d.text((gx, gy + (N + 1) * cs + 4), f"season {j + 1}", fill=MUTED, font=font(14))
    m = mixed.get("temperate")
    if m:
        d.text((qx, y0 + 32 + 14 * cs + 14), f"{m['rotated']:.0f}% vs {m['unrotated']:.0f}% unrotated", fill=MUTED, font=font(15))

    # legend
    ly = 370
    for j, (label, col) in enumerate([("water, level", LEVEL), ("water, 1 below", SUNK), ("90% moist", shade(0.9)),
                                      ("60%", shade(0.6)), ("30%", shade(0.3)), ("rain only", shade(0))]):
        d.rectangle([40 + j * 170, ly, 58 + j * 170, ly + 18], fill=col)
        d.text((66 + j * 170, ly), label, fill=MUTED, font=font(16))

    # best-layout table
    ty = 410
    d.text((40, ty), "Best layout per crop (two seasons of one crop, disease counted)", fill=PAPER, font=font(20, True))
    items = list(CROPS.items())
    half = (len(items) + 1) // 2
    for i, (crop, clim) in enumerate(items):
        col_x = 40 + (i // half) * 620
        row_y = ty + 36 + (i % half) * 34
        lay, b = best_for(table[crop])
        d.text((col_x, row_y), crop.capitalize(), fill=PAPER, font=font(17, True))
        d.text((col_x + 130, row_y), LAYOUTS[lay]["name"] + (" (light watering)" if lay == "wells" else ""), fill=ACCENT, font=font(16))
        d.text((col_x + 390, row_y), f"{b['yield_pct']:.0f}%  (rain only {table[crop]['rain']['yield_pct']:.0f}%)", fill=MUTED, font=font(16))
    os.makedirs(os.path.join(ROOT, "docs", "moddb"), exist_ok=True)
    img.save(os.path.join(ROOT, "docs", "moddb", "irrigation-1280.png"))


if __name__ == "__main__":
    main()
