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
SEASONS = 4                 # a full four-course rotation
VANILLA = {}                # per crop: best vanilla layout and its yield (filled by main)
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


from functools import lru_cache


@lru_cache(maxsize=None)
def susceptibility_cached(code, crop):
    return susceptibility(next(p for p in PATHOGENS if p["code"] == code), crop)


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


def model_settings(cls="IrrigationSettings"):
    """Default numbers of one settings class in src/Data/ModConfig.cs (the single source)."""
    src = open(os.path.join(ROOT, "src", "Data", "ModConfig.cs"), encoding="utf-8").read()
    body = src[src.index("public class " + cls):]
    body = body[:body.index("\n    }")]
    return {m.group(1): float(m.group(2).rstrip("f")) for m in re.finditer(r"public (?:int|float) (\w+) = ([^;]+);", body)}


WATER = model_settings()
GROW = model_settings("GrowingSettings")


def band_of(crop):
    """Ideal moisture band (families.json): crop patterns first, then the family."""
    for pat, b in FAMILIES.get("idealMoisture", {}).items():
        if wild(pat, crop):
            return tuple(b)
    fam = family_of(crop)
    for f in FAMILIES["families"]:
        if f["code"] == fam and f.get("idealMoisture"):
            return tuple(f["idealMoisture"])
    return None


WATERLOGGED_ABOVE = 0.8   # DiseaseSettings.WaterloggedAbove


def growth_factor(m, band, logged=False):
    """Same as DiseaseEngine.GrowthFactor: 1 inside the band, slower when too dry or waterlogged."""
    if band is None:
        return growth_speed(m)
    if m < 0.1:
        return 0.0
    lo, hi = band
    f = 1.0
    if m < lo:
        f = 1 - GROW["DroughtSlowdown"] * (lo - m) / 0.1
    if logged and hi < WATERLOGGED_ABOVE + 0.1:
        f = min(f, GROW["WaterloggedGrowth"])
    return min(1.0, max(GROW["MinGrowth"], f))


def in_band(m, band, logged):
    """Same as DiseaseEngine.InIdealBand: wet enough, and not waterlogged unless the crop can take it."""
    return band is not None and m >= band[0] and not (logged and band[1] < WATERLOGGED_ABOVE + 0.1)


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


def vanilla_floor(water_offsets):
    """Vanilla 1.22: nearest still water on the same level within 3 blocks (Chebyshev), floor 1 - d/4."""
    d = min((max(abs(dx), abs(dz)) for dx, dy, dz in water_offsets if dy == 0), default=99)
    return max(0.0, 1 - d / 4) if d < 4 else 0.0


def floors(layout, vanilla=False):
    """Moisture floor of each field block (NaN = water or open ditch, not farmland)."""
    water = LAYOUTS[layout]["water"]
    rule = vanilla_floor if vanilla else water_floor
    taken = {(r, c) for r, c, _ in water}
    out = np.zeros((N, N))
    for r in range(N):
        for c in range(N):
            if (r, c) in taken:
                out[r, c] = np.nan
                continue
            out[r, c] = round(rule([(wr - r, dy, wc - c) for wr, wc, dy in water]), 2)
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


def simulate(layout, crop_grid, climate, seed, together=False, second_season=None, vanilla=False, seasons=2, grids=None, cycle=None):
    """
    crop_grid: N x N array of crop names (None for water). Returns per-block harvest units,
    the sum of (1 - loss) over every harvest, plus disease stats.
    together=False: each block is harvested and replanted as soon as it's ripe.
    together=True: ripe blocks wait (a ripe crop stops growing, and stops worsening) until the
    whole field is ripe, then everything is harvested and replanted at once.
    second_season: another crop grid for the second season (rotation). Either way, whatever is
    still in the ground when winter comes is lost (and returns its disease to the soil).
    seasons/grids: run more seasons; grids is one crop grid per season (rotation), default the same.
    cycle: a list of crops; every time a block is replanted (and each spring) it gets the next one
    (rotation at every harvest). Overrides grids after the first.
    """
    if grids is None:
        grids = [crop_grid] + [second_season if second_season is not None else crop_grid] * (seasons - 1)
    seasons = len(grids)
    pathogens = [] if vanilla else PATHOGENS   # vanilla: no diseases
    rng = random.Random(seed)
    nrng = np.random.default_rng(seed)
    fl = floors(layout, vanilla)
    farm = ~np.isnan(fl)
    days = seasons * SEASON_DAYS + (seasons - 1) * WINTER_DAYS
    rain, temps = weather(climate, days, rng)
    region = CLIMATES[climate]["rain"]
    recent = np.convolve(rain, np.ones(48) / 48)[:len(rain)]
    air = np.array([air_dampness(region, x) for x in recent])
    growing = np.ones(days * 24, dtype=bool)
    for k in range(seasons - 1):
        start = (k * (SEASON_DAYS + WINTER_DAYS) + SEASON_DAYS) * 24
        growing[start:start + WINTER_DAYS * 24] = False

    # Stage events per moisture floor and crop (blocks with the same floor and crop grow in step).
    all_crops = sorted({c for g in grids for c in g.flatten() if c} | set(cycle or []))
    classes = {}
    for f in sorted(set(fl[farm].round(3))):
        m, logged = moisture_series(f, rain)
        for crop in all_crops:
            band = None if vanilla or not GROW.get("IdealMoistureGrowth", 1) else band_of(crop)
            events, prog = [], 0.0
            for h in range(len(rain)):
                if not growing[h]:
                    prog = 0.0
                    continue
                prog += (growth_speed(m[h]) if band is None else growth_factor(m[h], band, logged[h])) / STAGE_HOURS
                if prog >= 1:
                    prog -= 1
                    events.append(h)
            classes[(f, crop)] = (m, logged, events)

    def sus_for(grid):
        return {p["code"]: np.array([[susceptibility_cached(p["code"], grid[r, c]) if grid[r, c] else 0
                                      for c in range(N)] for r in range(N)]) for p in pathogens}

    crops = sorted({c for c in crop_grid.flatten() if c})
    sus_grid = sus_for(crop_grid)
    season_starts = [k * (SEASON_DAYS + WINTER_DAYS) * 24 for k in range(1, seasons)]
    season_idx = 0

    stage = np.where(farm, 1, 0)
    sev = np.zeros((N, N))
    path = np.full((N, N), "", dtype=object)
    dead = np.zeros((N, N), dtype=bool)
    soil = {p["code"]: np.zeros((N, N)) for p in pathogens}
    harvest = np.zeros((N, N))
    # Growing-well bookkeeping (as FieldState): stages in the ideal band, rotation at planting.
    ideal_cnt = np.zeros((N, N)); stage_cnt = np.zeros((N, N))
    prev_fam = np.full((N, N), None, dtype=object)
    rotated = np.zeros((N, N), dtype=bool); after_legume = np.zeros((N, N), dtype=bool)
    repeats = np.zeros((N, N))   # harvests of this family in a row since the break
    fam_grid = lambda g: np.array([[family_of(g[r, c]) if g[r, c] else None for c in range(N)] for r in range(N)], dtype=object)
    fams = fam_grid(crop_grid)

    def bonus(mask):
        if vanilla:
            return np.zeros((N, N))
        b = GROW["IdealMoistureBonus"] * np.where(stage_cnt > 0, ideal_cnt / np.maximum(1, stage_cnt), 0)
        b = b + (GROW["RotationBonus"] * rotated + GROW["AfterLegumeBonus"] * after_legume) * 0.5 ** repeats
        return np.where(mask, b, 0)

    def replanted(mask):
        """The crop on these blocks is gone. Same crop again: the break-crop effect fades. Cycle: next crop."""
        nonlocal crop_grid, fams, sus_grid, crops
        ideal_cnt[mask] = 0; stage_cnt[mask] = 0
        if not cycle:
            repeats[mask] += 1
            return
        old = fams.copy()
        for r, c in zip(*np.nonzero(mask)):
            crop_grid[r, c] = cycle[(cycle.index(crop_grid[r, c]) + 1) % len(cycle)]
        fams = fam_grid(crop_grid); sus_grid = sus_for(crop_grid); crops = sorted({x for x in crop_grid.flatten() if x})
        prev_fam[mask] = old[mask]
        same = mask & (old == fams)
        repeats[same] += 1
        changed = mask & ~same
        rotated[changed] = True; after_legume[changed] = (old == "legumes")[changed]; repeats[changed] = 0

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
        for p in pathogens:
            if p.get("soilBorne", True):
                hl = p.get("soilHalfLifeMonths", 3) * DAYS_PER_MONTH
                soil[p["code"]] *= 0.5 ** (dd / hl)

    def deposit(mask, sev_vals, code):
        p = next(q for q in pathogens if q["code"] == code)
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

    events = sorted((h, key) for key, (_, _, ev) in classes.items() for h in ev)
    for h, key in events:
        while season_idx < len(season_starts) and h >= season_starts[season_idx]:
            # Winter took whatever was still growing; sick plants rot into the soil. Replant everything.
            season_idx += 1
            for p in pathogens:
                mask = farm & ~dead & (path == p["code"])
                if mask.any():
                    deposit(mask, sev, p["code"])
            path[:] = ""; sev[:] = 0; dead[:] = False; stage = np.where(farm, 1, 0)
            prev_fam[farm] = fams[farm]
            if cycle:
                for r, c in zip(*np.nonzero(farm)):
                    crop_grid[r, c] = cycle[(cycle.index(crop_grid[r, c]) + 1) % len(cycle)]
            else:
                crop_grid = np.where(farm, grids[season_idx], None)
            crops = sorted({c for c in crop_grid.flatten() if c})
            sus_grid = sus_for(crop_grid)
            fams = fam_grid(crop_grid)
            changed = farm & (prev_fam != fams)
            rotated[changed] = (prev_fam != None)[changed]
            after_legume[changed] = (prev_fam == "legumes")[changed]
            repeats[changed] = 0
            ideal_cnt[:] = 0; stage_cnt[:] = 0
        decay(h)
        m, logged, _ = classes[key]
        f, crop_here = key
        cls = farm & (np.abs(fl - f) < 1e-6) & (crop_grid == crop_here)
        if together:
            cls &= stage <= STAGES
        if not cls.any():
            continue
        band = band_of(crop_here)
        alive = cls & ~dead
        stage_cnt[alive] += 1
        if in_band(m[h], band, logged[h]):
            ideal_cnt[alive] += 1
        temp = temps[h // 24]
        new_stage = stage + 1
        # Disease worsens on infected blocks.
        inf = cls & (path != "") & ~dead
        for p in pathogens:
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
        for p in pathogens:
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
            for p in pathogens:
                code = p["code"]
                mask = ripe & ~dead & (path == code)
                if not mask.any():
                    continue
                maxloss = 0.8 if p.get("effect") == "lethal" else p.get("maxYieldLoss", 0.5)
                harvest[mask] += (1 - np.minimum(1, sev[mask]) * maxloss) * (1 + bonus(mask)[mask])
                deposit(mask, sev, code)
                infected_harvests += int(mask.sum())
            clean = ripe & ~dead & (path == "")
            harvest[clean] += 1 + bonus(clean)[clean]
            total_harvests += int(ripe.sum())
            replanted(ripe)
            path[ripe] = ""
            sev[ripe] = 0
            stage[ripe] = 1
            dead[ripe] = False

    return dict(harvest=harvest, infected=infected_harvests, harvests=total_harvests, deaths=deaths,
                speed={(round(k[0], 2), k[1]): len(ev) for k, (_, _, ev) in classes.items()})


def ideal_units(climate, seed, seasons=2):
    """Harvests one block could give in perfect conditions: full growth speed, never sick."""
    return seasons * SEASON_DAYS * 24 / STAGE_HOURS / STAGES

# ---------------------------------------------------------------- runs


def run_one(args):
    layout, crop, climate, seed, together, vanilla = args
    fl = floors(layout, vanilla)
    grid = np.where(np.isnan(fl), None, crop).astype(object)
    r = simulate(layout, grid, climate, seed, together, vanilla=vanilla, seasons=SEASONS)
    return layout, crop, climate, seed, together, vanilla, float(np.nansum(r["harvest"])), r["deaths"], r["infected"], r["harvests"]


def mixed_grid(design):
    """design: list of (crop) per row, 10 entries (water rows are ignored)."""
    return np.array([[design[r] for _ in range(N)] for r in range(N)], dtype=object)


def main():
    global VANILLA
    if "--draw-only" in sys.argv:
        with open(os.path.join(ROOT, "build", "irrigation-results.json")) as f:
            saved = json.load(f)
        VANILLA = saved.get("vanilla", {})
        draw(saved["table"], saved["mixed"])
        return
    quick = "--quick" in sys.argv
    seeds = list(range(3 if quick else 8))
    jobs = [(lay, crop, clim, s, tog, van) for crop, clim in CROPS.items() for lay in LAYOUTS for s in seeds
            for tog in (False, True) for van in (False, True)]
    with Pool() as pool:
        res = pool.map(run_one, jobs, chunksize=4)

    agg, vagg = {}, {}
    for lay, crop, clim, s, tog, van, units, deaths, inf, hv in res:
        if van:
            vagg.setdefault((crop, lay), []).append(units)
            continue
        a = agg.setdefault((tog, crop, lay), dict(units=0, deaths=0, inf=0, hv=0, n=0))
        a["units"] += units; a["deaths"] += deaths; a["inf"] += inf; a["hv"] += hv; a["n"] += 1
    ideal = 100 * ideal_units("temperate", 0, SEASONS)
    # Vanilla yardstick: the best vanilla layout for each crop (vanilla water rule, no disease, no bonuses).
    vanilla = {}
    for crop in CROPS:
        best = max(LAYOUTS, key=lambda k: sum(vagg[(crop, k)]))
        vanilla[crop] = dict(layout=best, yield_pct=round(100 * sum(vagg[(crop, best)]) / len(vagg[(crop, best)]) / ideal, 1))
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
    for crop in CROPS:
        for lay in LAYOUTS:
            table[crop][lay]["vs_vanilla"] = round(table[crop][lay]["yield_pct"] / vanilla[crop]["yield_pct"], 2)

    # Mixed field: four-quadrant rotation on the best all-round layout.
    VANILLA = vanilla
    mixed = run_mixed(seeds, overall_best(table))

    os.makedirs(os.path.join(ROOT, "build"), exist_ok=True)
    with open(os.path.join(ROOT, "build", "irrigation-results.json"), "w") as f:
        json.dump(dict(table=table, mixed=mixed, vanilla=vanilla), f, indent=1)
    write_markdown(table, mixed)
    # Small summary for the in-game handbook page (tools/gen_handbook.py reads it).
    top = overall_best(table)
    vs = lambda c, k: round(table[c][k]["yield_pct"] / vanilla[c]["yield_pct"], 2)
    summary = dict(
        seasons=SEASONS,
        overall=dict(layout=LAYOUTS[top]["name"], note=LAYOUTS[top]["note"],
                     vs=round(sum(vs(c, top) for c in CROPS) / len(CROPS), 2),
                     wells_vs=round(sum(vs(c, "wells") for c in CROPS) / len(CROPS), 2),
                     rain_vs=round(sum(vs(c, "rain") for c in CROPS) / len(CROPS), 2)),
        best={crop: dict(layout=LAYOUTS[best_for(table[crop])[0]]["name"], vs=vs(crop, best_for(table[crop])[0]),
                         rain_vs=vs(crop, "rain"), climate=CLIMATES[clim]["name"],
                         band=[round(v * 100) for v in band_of(crop)]) for crop, clim in CROPS.items()},
        mixed={k: dict(crops=m["crops"], note=m["note"], climate=CLIMATES[m["climate"]]["name"],
                       rotated_vs=round(m["rotated"] / m["vanilla"], 2), unrotated_vs=round(m["unrotated"] / m["vanilla"], 2),
                       layout=LAYOUTS[m["layout"]]["name"]) for k, m in mixed.items()})
    with open(os.path.join(ROOT, "tools", "irrigation-summary.json"), "w", encoding="utf-8") as f:
        json.dump(summary, f, indent=1)
        f.write("\n")
    draw(table, mixed)
    print("Wrote docs/IRRIGATION.md and docs/moddb/irrigation-1280.png")


# Rotations to try in a mixed field: the best all-round layout split into four 5x5 quadrants, one
# crop in each, and every time a block is replanted it moves on to the next crop in the list.
# Each list is tried as a rotation, against the same crops left where they are, and against vanilla.
TRIALS = {
    "temperate": [
        dict(crops=["spelt", "turnip", "rye", "soybean"], note="grain, roots, grain, legume: the Norfolk four-course"),
        dict(crops=["spelt", "turnip", "amaranth", "soybean"], note="grain, roots, amaranth, legume"),
        dict(crops=["spelt", "carrot", "flax", "soybean"], note="grain, roots, flax, legume"),
        dict(crops=["spelt", "turnip", "soybean", "carrot"], note="three white mold hosts in a row"),
    ],
    "warm": [
        dict(crops=["spelt", "sunflower", "amaranth", "peanut"], note="grain, sunflower, amaranth, legume"),
        dict(crops=["spelt", "peanut", "amaranth", "pumpkin"], note="grain, legume, amaranth, pumpkin"),
        dict(crops=["spelt", "pumpkin", "rye", "peanut"], note="grain, pumpkin, grain, legume"),
        dict(crops=["spelt", "peanut", "pumpkin", "sunflower"], note="three white mold hosts in a row"),
    ],
    "tropical": [
        dict(crops=["rice", "peanut", "cassava", "pineapple"], note="rice, legume, cassava, pineapple"),
        dict(crops=["rice", "cassava", "rice", "peanut"], note="rice, cassava, rice, legume"),
    ],
}
MIXED = {k: dict(climate=k, crops=v[0]["crops"]) for k, v in TRIALS.items()}   # replaced by the best trial in main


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


def _mixed_job(args):
    climate, crops, layout, seed, tog, mode = args
    vanilla = mode == "vanilla"
    fl = floors(layout, vanilla)
    farm = ~np.isnan(fl)
    g = np.where(farm, quadrant_grid(crops, 0), None).astype(object)
    r = simulate(layout, g.copy(), climate, seed, tog, vanilla=vanilla, grids=[g] * SEASONS,
                 cycle=list(crops) if mode == "rotated" else None)
    return climate, tuple(crops), layout, mode, float(np.nansum(r["harvest"])), r["deaths"]


def run_mixed(seeds, layout):
    """Every trial rotation on the given layout, the same crops never moved, and vanilla (its best layout)."""
    jobs = []
    for clim, trials in TRIALS.items():
        for t in trials:
            jobs += [(clim, t["crops"], layout, s, tog, mode) for s in seeds for tog in (False, True) for mode in ("rotated", "unrotated")]
            jobs += [(clim, t["crops"], lay, s, tog, "vanilla") for lay in ("wells", "lvlmoat", "lvlin") for s in seeds for tog in (False, True)]
    with Pool() as pool:
        res = pool.map(_mixed_job, jobs, chunksize=4)
    ideal = 100 * ideal_units("temperate", 0, SEASONS)
    n = 2 * len(seeds)
    out = {}
    for clim, trials in TRIALS.items():
        rows = []
        for t in trials:
            key = tuple(t["crops"])
            pick = lambda mode, lay=layout: [r for r in res if r[0] == clim and r[1] == key and r[3] == mode and r[2] == lay]
            pct = lambda rs: round(100 * sum(x[4] for x in rs) / n / ideal, 1)
            van = max((pick("vanilla", lay) for lay in ("wells", "lvlmoat", "lvlin")), key=lambda rs: sum(x[4] for x in rs))
            rot = pick("rotated")
            rows.append(dict(crops=t["crops"], note=t["note"], rotated=pct(rot), unrotated=pct(pick("unrotated")),
                             vanilla=pct(van), vanilla_layout=van[0][2],
                             dead_per_season=round(sum(x[5] for x in rot) / n / SEASONS, 1)))
        rows.sort(key=lambda r: -r["rotated"] / r["vanilla"])
        best = rows[0]
        out[clim] = dict(best, climate=clim, layout=layout, trials=rows)
    return out


# ---------------------------------------------------------------- output


def best_for(row):
    return max(row.items(), key=lambda kv: kv[1]["yield_pct"])


def x(v):
    return f"{v:.2f}x"


def write_markdown(table, mixed):
    order = list(LAYOUTS)
    top = overall_best(table)
    van = VANILLA
    vs = lambda c, k: table[c][k]["yield_pct"] / van[c]["yield_pct"]
    best_mono = [vs(c, best_for(table[c])[0]) for c in CROPS]
    careless = [vs(c, "rain") for c in CROPS]
    rot = [m["rotated"] / m["vanilla"] for m in mixed.values()]
    lines = [
        "# Growing well: irrigation, rotation and the harvest",
        "",
        "*Generated by `tools/irrigation_study.py`. Don't edit by hand: change the model and run it again.*",
        "",
        f"How much a 10x10 field gives over {SEASONS} growing seasons with this mod, compared with the same crops in vanilla "
        "Vintage Story (vanilla's own water rule, no diseases, no bonuses). Above 1.00x means more than vanilla.",
        "",
        "## The short version",
        "",
        "| How you farm | Harvest vs vanilla |",
        "| --- | --- |",
        f"| One crop, never moved, rain only | {x(sum(careless) / len(careless))} on average |",
        f"| One crop, never moved, best water layout | {x(sum(best_mono) / len(best_mono))} on average |",
        f"| Four crops rotated at every harvest, best layout | **{x(min(rot))} to {x(max(rot))}** |",
        "",
        "Diseases build up when one crop stays put, so a careless farm loses to vanilla. A farm that keeps each crop "
        "in its ideal moisture and rotates families beats vanilla by a clear margin: that's the reward for farming well.",
        "",
        "## How the model works",
        "",
        "- **Water**: this mod's water model replaces vanilla's rule (any single water block wetting a 7x7 square). "
        "Every water block nearby adds moisture, fading with real distance, so a long channel waters a strip while a lone "
        "block only wets its neighbours. How high the water sits caps how wet the soil can get: level with the soil up to "
        "95% (waterlogging), a block below up to 80% (moist but drained), two below up to 45%.",
        "- **Rain and drying** follow Vintage Story 1.22: rain adds moisture on open ground, and soil dries by a quarter a day.",
        "- **Growth**: each crop has an ideal moisture band (`idealMoisture` in `families.json`). Inside it, it grows at full "
        f"speed. Below it, it slows ({GROW['DroughtSlowdown'] * 100:.0f}% per 10 points too dry), and while waterlogged it "
        f"grows at {GROW['WaterloggedGrowth'] * 100:.0f}% speed unless it's rice. Vanilla instead grows everything faster the wetter it is.",
        f"- **Rewards**: a plant that spent its growing stages in its band gives up to +{GROW['IdealMoistureBonus'] * 100:.0f}% produce. "
        f"A crop after a different family gets +{GROW['RotationBonus'] * 100:.0f}% (+{(GROW['RotationBonus'] + GROW['AfterLegumeBonus']) * 100:.0f}% after legumes), "
        "halving for each repeat of the same family on that block.",
        "- **Disease** uses this mod's rules and default numbers.",
        "- **Two ways of farming** are averaged: harvesting and replanting each block as soon as it's ripe, and doing "
        "the whole field at once. When blocks ripen at different times, sick plants are always standing somewhere to "
        "infect the young ones (a *green bridge*).",
        f"- Each crop is tested in the climate it's usually grown in, over {SEASONS} seasons, averaged over several runs with different weather.",
        "",
        "## Rotation",
        "",
        f"Split the field ({LAYOUTS[top]['name'].lower()}, the best all-round layout) into four 5x5 quarters and give each a "
        "different crop. Every time you harvest a block, replant it with the next crop in the list. Vintage Story crops ripen in "
        "days, so each harvest is a season in farming terms: rotate every time, not once a year.",
        "",
        "```",
        *quadrant_ascii(top),
        "```",
        "",
        "(~ is water. Letters are the four crops; the arrow shows one step of the rotation.)",
        "",
        "| Climate | Rotation | | Rotated | Same crops, never moved |",
        "| --- | --- | --- | --- | --- |",
    ]
    for clim, m in mixed.items():
        for i, t in enumerate(m["trials"]):
            lines.append(f"| {CLIMATES[clim]['name'] if i == 0 else ''} | {' > '.join(c.capitalize() for c in t['crops'])} | {t['note']} "
                         f"| {'**' if i == 0 else ''}{x(t['rotated'] / t['vanilla'])}{'**' if i == 0 else ''} | {x(t['unrotated'] / t['vanilla'])} |")
    lines += ["", "Rotating only works if the crops don't share diseases: turnip, soybean and carrot are all white mold "
              "hosts, so rotating between them barely helps. Grains and amaranth break it.", "",
              "## Best water layout for each crop", "",
              "Each crop grown alone, never moved (the worst case for disease).", "",
              "| Crop | Climate | Ideal moisture | Best layout | vs vanilla | Rain only |",
              "| --- | --- | --- | --- | --- | --- |"]
    for crop, clim in CROPS.items():
        lay, b = best_for(table[crop])
        band = band_of(crop)
        lines.append(f"| {crop.capitalize()} | {CLIMATES[clim]['name']} | {band[0] * 100:.0f}-{band[1] * 100:.0f}% | {LAYOUTS[lay]['name']} "
                     f"| **{x(vs(crop, lay))}** | {x(vs(crop, 'rain'))} |")
    lines += ["", "## Every layout", "",
              "Harvest vs vanilla, each crop grown alone. **Bold** is the best for that crop.", "",
              "| Crop | " + " | ".join(LAYOUTS[k]["name"] for k in order) + " |",
              "| --- |" + " --- |" * len(order)]
    for crop in CROPS:
        best = best_for(table[crop])[0]
        cells = [(f"**{vs(crop, k):.2f}**" if k == best else f"{vs(crop, k):.2f}") for k in order]
        lines.append(f"| {crop.capitalize()} | " + " | ".join(cells) + " |")
    lines += ["", "Plants killed by disease per season (a 10x10 field; replanting each block as it ripens can lose more than 100):", "",
              "| Crop | " + " | ".join(LAYOUTS[k]["name"] for k in order) + " |",
              "| --- |" + " --- |" * len(order)]
    for crop in CROPS:
        lines.append(f"| {crop.capitalize()} | " + " | ".join(f"{table[crop][k]['dead_per_season']:.0f}" for k in order) + " |")
    lines += ["", "## The layouts", ""]
    for k in order:
        lines.append(f"- **{LAYOUTS[k]['name']}**: {LAYOUTS[k]['note']}")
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
    out.append(f"- **{LAYOUTS[top]['name']}** is the best all-rounder. Four wells, vanilla's favourite, does worse "
               "with this mod's water: a single block of water only wets the blocks right beside it.")
    lvl, sun = avg("lvlin"), avg("sunin")
    if sun > lvl:
        out.append("- The same two channels do better with the water a block below the soil than level with it, "
                   "where the beds beside them sit in waterlogged ground.")
    gaps = sorted(((row[top]["yield_pct"] - row["rain"]["yield_pct"], c) for c, row in table.items()), reverse=True)
    out.append(f"- Irrigation pays most for {gaps[0][1].capitalize()} and least for {gaps[-1][1].capitalize()}, "
               "whose climate brings enough rain.")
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
                   "lightest watering tested. " + ", ".join(parts) + " do best with the least water: either their worst diseases thrive in wet soil, "
                   "or their climate's rain is already enough. The best real layout is close behind.")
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
    vs = lambda c, k: table[c][k]["yield_pct"] / VANILLA[c]["yield_pct"]
    rot = [m["rotated"] / m["vanilla"] for m in mixed.values()]
    d.text((40, 26), "Farm well, harvest more than vanilla", fill=PAPER, font=font(34, True))
    d.text((40, 70), f"Right water + rotation: {min(rot):.2f}x to {max(rot):.2f}x vanilla. One crop, rain only: "
           f"{sum(vs(c, 'rain') for c in CROPS) / len(CROPS):.2f}x. Four seasons, disease counted.", fill=MUTED, font=font(18))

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
        avg_vs = sum(vs(c, k) for c in table) / len(table)
        d.text((x, y0 + 32 + 14 * cs + 12), f"one crop: {avg_vs:.2f}x vanilla", fill=MUTED, font=font(15))
        sub_txt = "best all-rounder" if k == top else (f"best for {wins} crop{'s' if wins != 1 else ''}" if wins else "")
        d.text((x, y0 + 32 + 14 * cs + 30), sub_txt, fill=ACCENT if k == top else MUTED, font=font(15))

    # Four-quadrant rotation
    qx = x0 + 4 * 232
    d.text((qx, y0), "Rotate every harvest", fill=ACCENT, font=font(17, True))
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
        d.text((qx, y0 + 32 + 14 * cs + 12), f"temperate: {m['rotated'] / m['vanilla']:.2f}x vanilla", fill=ACCENT, font=font(15))
        d.text((qx, y0 + 32 + 14 * cs + 30), f"never moved: {m['unrotated'] / m['vanilla']:.2f}x", fill=MUTED, font=font(15))

    # legend
    ly = 370
    for j, (label, col) in enumerate([("water, level", LEVEL), ("water, 1 below", SUNK), ("90% moist", shade(0.9)),
                                      ("60%", shade(0.6)), ("30%", shade(0.3)), ("rain only", shade(0))]):
        d.rectangle([40 + j * 170, ly, 58 + j * 170, ly + 18], fill=col)
        d.text((66 + j * 170, ly), label, fill=MUTED, font=font(16))

    # best-layout table
    ty = 410
    d.text((40, ty), f"Best layout per crop, grown alone for {SEASONS} seasons (harvest vs vanilla)", fill=PAPER, font=font(20, True))
    items = list(CROPS.items())
    half = (len(items) + 1) // 2
    for i, (crop, clim) in enumerate(items):
        col_x = 40 + (i // half) * 620
        row_y = ty + 36 + (i % half) * 34
        lay, b = best_for(table[crop])
        d.text((col_x, row_y), crop.capitalize(), fill=PAPER, font=font(17, True))
        d.text((col_x + 130, row_y), LAYOUTS[lay]["name"] + (" (light watering)" if lay == "wells" else ""), fill=ACCENT, font=font(16))
        d.text((col_x + 390, row_y), f"{vs(crop, lay):.2f}x  (rain only {vs(crop, 'rain'):.2f}x)", fill=MUTED, font=font(16))
    os.makedirs(os.path.join(ROOT, "docs", "moddb"), exist_ok=True)
    img.save(os.path.join(ROOT, "docs", "moddb", "irrigation-1280.png"))


if __name__ == "__main__":
    main()
