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
  docs/moddb/vs-vanilla-1600.png        every crop vs vanilla, farmed well in its own climate
  build/irrigation-results.json         raw numbers
  tools/irrigation-summary.json         short summary for the in-game handbook page
Usage:  python tools/irrigation_study.py [--quick | --draw-only | --tune crop,crop] [--no-cache]
  --quick        3 weather seeds instead of 8
  --draw-only    rewrite the markdown and pictures from build/irrigation-results.json
  --tune a,b     only the given crops (and every rotation they're in): print how they do against
                 vanilla, write nothing. For tuning a disease or bonus in seconds to minutes.
  --no-cache     rerun vanilla too. Vanilla runs (no disease, no bonuses) are cached in
                 build/vanilla-cache.pkl and reused while this file and the water settings are unchanged.
"""
import hashlib, json, math, os, pickle, random, re, sys
from functools import lru_cache
from multiprocessing import Pool
import numpy as np

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
CFG = os.path.join(ROOT, "resources", "assets", "blightblossom", "config")
N = 10                      # field size
PAD = 8                     # room around the field for outside channels (the water model's MaxDistance)
DAYS_PER_MONTH = 9          # Vintage Story default
SEASON_DAYS = 63            # 7 months of growing weather
WINTER_DAYS = 45            # soil keeps decaying, nothing grows
STAGES = 8
SEASONS = 8                 # two full four-course rotations (soil fatigue and disease take years to show)
VANILLA = {}                # per crop: best vanilla layout and its yield (filled by main)
STAGE_HOURS = 1.3 * DAYS_PER_MONTH * 24 / (STAGES - 1)   # a typical 1.3-month crop

# ---------------------------------------------------------------- data


def load(name):
    with open(os.path.join(CFG, name), encoding="utf-8") as f:
        return json.loads(re.sub(r",(\s*[}\]])", r"\1", f.read()))


PATHOGENS = [p for p in load("pathogens.json")["pathogens"] if p.get("enabled", True)]
FAMILIES = load("families.json")


# Pattern lookups are cached: the simulation asks the same few crop names millions of times.
@lru_cache(maxsize=None)
def wild(pat, text):
    rx = "^" + re.escape(pat.lower()).replace("\\*", ".*").replace("\\?", ".") + "$"
    return re.match(rx, text.lower()) is not None


@lru_cache(maxsize=None)
def family_of(crop):
    for f in FAMILIES["families"]:
        if any(wild(p, crop) for p in f["patterns"]):
            return f["code"]
    return None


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
    "flax": "cool", "amaranth": "warm", "cassava": "tropical", "pineapple": "tropical",
}

# Vanilla crop temperature limits (assets/survival/blocktypes/plant/crop/*.json in 1.22.7, cropProps):
# (coldDamageBelow, heatDamageAbove, damageGrowthStuntMul). None = the crop sets no limit (spelt,
# soybean, sunflower, flax, pumpkin, bellpepper; onion and cabbage set only one). A crop that spends
# time past a limit while growing is "damaged": its harvest is multiplied by damageGrowthStuntMul, and
# more than 48 hours of accumulated exposure kills it (exposure counts up 1 per hour, back down 0.1
# per hour outside the limits), as BlockEntityFarmland.updateCropDamage. Most crops set no
# damageGrowthStuntMul; the game's default for it is 0, which would make any damage wipe out the
# harvest, so 0.5 is assumed for those.
CROP_TEMP = {
    "rye": (-12, 27, 0.75), "rice": (8, 46, 0.5), "cabbage": (None, 35, 0.5), "turnip": (None, 27, 0.5),
    "carrot": (-10, 32, 0.75), "parsnip": (-10, 32, 0.75), "onion": (-1, None, 0.5), "peanut": (10, 42, 0.5),
    "amaranth": (6, 42, 0.5), "cassava": (4, 44, 0.5), "pineapple": (6, 48, 0.5),
}
CROP_DEATH_HOURS = 48
DIURNAL = 4.0               # day/night swing either side of the daily mean, degrees (an assumption)
DELAY_GROWTH_BELOW = 10     # assets/survival/config/farming.json: growth slows below this...
LOSS_PER_DEGREE = 0.1       # ...by this much per degree


# Vanilla farmland nutrients (assets/survival/blocktypes/plant/crop/*.json, cropProps): the one nutrient a
# crop draws on, how much it uses over its life (vanilla's 0-100 farmland scale), its growth stages and
# months. Bell pepper's crop file isn't in 1.22.7's assets, so it is assumed (potassium, like a
# mid-size fruiting crop).
CROP_NPK = {
    "spelt": ("N", 35, 9, 1.78), "rye": ("N", 35, 9, 1.78), "rice": ("K", 45, 10, 2.0),
    "cabbage": ("N", 36.67, 12, 1.375), "turnip": ("N", 24, 5, 0.8), "carrot": ("K", 34.3, 7, 1.03),
    "parsnip": ("P", 17.5, 8, 1.75), "onion": ("P", 30, 7, 1.54), "soybean": ("K", 32, 11, 1.14),
    "peanut": ("P", 40, 9, 2.2), "pumpkin": ("P", 30, 8, 1.7), "bellpepper": ("K", 30, 9, 1.7),
    "sunflower": ("N", 36, 12, 1.7), "flax": ("K", 44.4, 9, 1.78), "amaranth": ("N", 13.33, 9, 1.78),
    "cassava": ("K", 22.2, 9, 4.4), "pineapple": ("N", 14, 16, 5.6),
}
NPK = "NPK"
SOIL_START = 50.0           # medium soil, never fertilised (vanilla's "medium" fertility tier)
NUTRIENT_STEP_HOURS = 3.5   # vanilla updates farmland every 3-4 game hours...
NUTRIENT_RECOVERY = 0.25    # ...and each nutrient recovers this much (a third for the crop's own)
SLOW_RELEASE_STEP = 0.25    # fertiliser and legume nitrogen seep in this fast
WINTER_DROP = 20            # the study's winter is assumed this much colder than its growing season


def nutrient_factor(level):
    """Vanilla BESoilNutrition.GetGrowthRate: growth speed from the crop's nutrient (0-100)."""
    return 1.1 if level > 75 else 1.0 if level > 50 else 0.9 if level > 35 else 0.6 if level > 20 else 0.3 if level > 5 else 0.1


def legume_return():
    """Nitrogen a ripe legume leaves (families.json nutrientReturn x Growing.NutrientReturnMultiplier)."""
    fam = next((f for f in FAMILIES["families"] if f["code"] == "legumes"), {})
    return (fam.get("nutrientReturn") or {}).get("N", 0) * GROW.get("NutrientReturnMultiplier", 1)


def nutrient_budget(cycle, climate, seed, legume_n, seasons=SEASONS):
    """
    One block's N, P and K through a crop sequence, by vanilla's rules, from medium soil with no
    fertiliser: each growth stage uses the crop's nutrient and takes longer the lower it is; every
    3.5 hours each nutrient recovers 0.25 (a third for the crop's own) up to the soil's natural level,
    skipped as often as vanilla's cold pause says; a ripe legume leaves legume_n nitrogen, seeping in
    like fertiliser. The winter is WINTER_DROP degrees colder. Every block starts on a different crop
    of the cycle, so each start is run. Returns each crop's time-weighted growth speed, and the lowest
    level each nutrient reached in the last season.
    """
    rng = random.Random(seed)
    days = seasons * SEASON_DAYS + (seasons - 1) * WINTER_DAYS
    _, temps = weather(climate, days, rng)
    th = hourly_temps(temps)
    winter = np.zeros(days * 24, dtype=bool)
    for k in range(seasons - 1):
        start = (k * (SEASON_DAYS + WINTER_DAYS) + SEASON_DAYS) * 24
        winter[start:start + WINTER_DAYS * 24] = True
    th = np.where(winter, th - WINTER_DROP, th)
    last_season = (seasons - 1) * (SEASON_DAYS + WINTER_DAYS) * 24
    prng = random.Random(seed * 7919 + 1)
    wsum, wn = {}, {}
    low = [SOIL_START] * 3
    for off in range(len(cycle)):
        npk, pool = [SOIL_START] * 3, [0.0, 0.0, 0.0]
        idx, crop, stage, stage_left = off, cycle[off], 0, None
        t, was_winter = 0.0, False
        while t < days * 24:
            hi = int(t)
            if winter[hi]:
                was_winter = True
                crop = None
            elif crop is None or was_winter:
                if was_winter:   # spring: whatever was in the ground was lost; the next crop goes in
                    idx = (idx + 1) % len(cycle)
                    was_winter = False
                crop, stage, stage_left = cycle[idx], 0, None
            if crop is not None:
                nut, cons, stages, months = CROP_NPK[crop]
                ni = NPK.index(nut)
                f = nutrient_factor(npk[ni])
                if stage_left is None:
                    stage_left = 1.0
                stage_left -= NUTRIENT_STEP_HOURS * f / (months * DAYS_PER_MONTH * 24 / max(1, stages - 1))
                wsum[crop] = wsum.get(crop, 0) + f * NUTRIENT_STEP_HOURS
                wn[crop] = wn.get(crop, 0) + NUTRIENT_STEP_HOURS
                if stage_left <= 0:
                    npk[ni] = max(0.0, npk[ni] - cons / max(1, stages - 1))
                    stage += 1
                    stage_left = None
                    if stage >= stages - 1:   # ripe: harvested at once, the next crop goes in
                        if legume_n > 0 and family_of(crop) == "legumes":
                            pool[0] = min(150.0, pool[0] + legume_n)
                        idx = (idx + 1) % len(cycle)
                        crop, stage = cycle[idx], 0
            # fertility recovery (skipped when vanilla's cold pause rolls)
            if prng.random() <= float(temp_growth(th[hi])):
                own = NPK.index(CROP_NPK[crop][0]) if crop is not None else -1
                for i in range(3):
                    regain = NUTRIENT_RECOVERY / (3 if i == own else 1)
                    npk[i] += max(0.0, regain + min(0.0, SOIL_START - npk[i] - regain))
                    rel = min(SLOW_RELEASE_STEP, pool[i])
                    if rel > 0:
                        pool[i] -= rel
                        npk[i] = min(100.0, npk[i] + rel)
                    elif npk[i] > SOIL_START:
                        npk[i] = max(SOIL_START, npk[i] - 0.05)
            if t >= last_season:
                low = [min(low[i], npk[i]) for i in range(3)]
            t += NUTRIENT_STEP_HOURS
    return {c: wsum[c] / wn[c] for c in wsum}, dict(zip(NPK, (round(x) for x in low)))


def hourly_temps(temps):
    """Daily mean temperatures to hourly ones: warmest mid-afternoon, coolest before dawn."""
    h = np.arange(len(temps) * 24)
    return np.repeat(temps, 24) + DIURNAL * np.sin(2 * np.pi * ((h % 24) - 9) / 24)


def temp_growth(t):
    """Vanilla's chance a growth step isn't paused by cold (BlockEntityFastForwardGrowth): 1 above 10 degrees."""
    return np.clip(1 + (t - DELAY_GROWTH_BELOW) * LOSS_PER_DEGREE, 0, 1)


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
    # The three even fields: channels along two sides, 10 apart, at three depths. Repeat the
    # pattern (channel, 10 rows, channel, 10 rows...) for a field of any size.
    "lvlsides": dict(name="Paddy field", water=rows(-1, N, dy=0),
                    note="Level channels along two sides, 10 apart: the whole field waterlogged. For rice."),
    "moist":   dict(name="Moist field", water=rows(-1, N),
                    note="Channels along two sides, 10 apart, water a block below the soil: the whole field moist but drained."),
    "drained": dict(name="Drained field", water=rows(-1, N, dy=-2),
                    note="Channels along two sides, 10 apart, water two blocks below the soil: the whole field on the dry side, topped up by rain."),
}


def model_settings(cls="IrrigationSettings"):
    """Default numbers of one settings class in src/Data/ModConfig.cs (the single source)."""
    src = open(os.path.join(ROOT, "src", "Data", "ModConfig.cs"), encoding="utf-8").read()
    body = src[src.index("public class " + cls):]
    body = body[:body.index("\n    }")]
    return {m.group(1): float(m.group(2).rstrip("f")) for m in re.finditer(r"public (?:int|float) (\w+) = ([^;]+);", body)}


WATER = model_settings()
GROW = model_settings("GrowingSettings")


@lru_cache(maxsize=None)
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


@lru_cache(maxsize=None)
def temp_band_of(crop):
    """Ideal air temperature (families.json idealTemp): crop patterns first, then the family."""
    for pat, b in FAMILIES.get("idealTemp", {}).items():
        if wild(pat, crop):
            return tuple(b)
    fam = family_of(crop)
    for f in FAMILIES["families"]:
        if f["code"] == fam and f.get("idealTemp"):
            return tuple(f["idealTemp"])
    return None


@lru_cache(maxsize=None)
def order_effect(prev_fam, fam):
    """families.json "after": extra produce for a crop of fam right after one of prev_fam (CropRegistry.OrderEffect)."""
    if prev_fam is None or fam is None or prev_fam == fam:
        return 0.0
    for f in FAMILIES["families"]:
        if f["code"] == fam:
            return float((f.get("after") or {}).get(prev_fam, 0))
    return 0.0


def climate_score(t, band):
    """CropRegistry.ClimateScore: 1 inside the band, 0 at ClimateFade degrees outside, -1 at twice that."""
    dist = np.where(t < band[0], band[0] - t, np.where(t > band[1], t - band[1], 0))
    return np.maximum(-1, 1 - dist / max(0.1, GROW["ClimateFade"]))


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
    if not src.any():
        return out
    for (dx, dz), w in KERNELS[code].items():
        xs, xd = (slice(0, N - dx), slice(dx, N)) if dx >= 0 else (slice(-dx, N), slice(0, N + dx))
        zs, zd = (slice(0, N - dz), slice(dz, N)) if dz >= 0 else (slice(-dz, N), slice(0, N + dz))
        out[xd, zd] += w * src[xs, zs]
    return out


def simulate(layout, crop_grid, climate, seed, together=False, second_season=None, vanilla=False, seasons=2, grids=None, cycle=None,
             nutrient_speed=None):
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
    temp_h = hourly_temps(temps)
    cold_growth = temp_growth(temp_h)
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
                prog += ((growth_speed(m[h]) if band is None else growth_factor(m[h], band, logged[h])) * cold_growth[h]
                         * (nutrient_speed or {}).get(crop, 1.0) / STAGE_HOURS)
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
    run = np.zeros((N, N))       # earlier crops of this family in a row (soil fatigue, FieldState.Fatigue)
    order = np.zeros((N, N))     # crop order effect of following the previous family (FieldState.Order)
    clim_sum = np.zeros((N, N))  # climate score summed over this plant's stages (FieldState.ClimateSum)
    # Vanilla crop temperature damage: hours of exposure (net of recovery), and whether it happened.
    exposure = {crop: (temp_h < (lim[0] if lim[0] is not None else -999)) | (temp_h > (lim[1] if lim[1] is not None else 999))
                for crop, lim in CROP_TEMP.items()}
    dmg = np.zeros((N, N)); stunted = np.zeros((N, N), dtype=bool)
    since = np.zeros((N, N), dtype=int)   # hour the block's damage was last brought up to date
    temp_deaths = 0
    # Per crop: plantings that ended (harvested, died or lost to winter), what they yielded, heat/cold deaths.
    crop_ended, crop_units, crop_temp_dead = {}, {}, {}

    def tally_end(mask, units=None):
        for c in {crop_grid[r, cc] for r, cc in zip(*np.nonzero(mask))}:
            sel = mask & (crop_grid == c)
            crop_ended[c] = crop_ended.get(c, 0) + int(sel.sum())
            if units is not None:
                crop_units[c] = crop_units.get(c, 0.0) + float(units[sel].sum())

    def stunt(mask):
        mul = np.array([[CROP_TEMP.get(crop_grid[r, c], (None, None, 1))[2] for c in range(N)] for r in range(N)])
        return np.where(mask & stunted, mul, 1.0)
    fam_grid = lambda g: np.array([[family_of(g[r, c]) if g[r, c] else None for c in range(N)] for r in range(N)], dtype=object)
    fams = fam_grid(crop_grid)

    def bonus(mask):
        """DiseaseEngine.HarvestBonus: moisture, rotation and crop order, soil fatigue, region; capped."""
        if vanilla:
            return np.zeros((N, N))
        ideal = np.where(stage_cnt > 0, ideal_cnt / np.maximum(1, stage_cnt), 1)
        b = GROW["IdealMoistureBonus"] * ideal - GROW["OutOfBandYieldLoss"] * (1 - ideal)
        b = b + (GROW["RotationBonus"] * rotated + GROW["AfterLegumeBonus"] * after_legume) * 0.5 ** repeats
        b = b + order * GROW["OrderMultiplier"]
        b = b - np.minimum(GROW["FatigueMax"], GROW["FatigueStep"] * run)
        c = np.where(stage_cnt > 0, clim_sum / np.maximum(1, stage_cnt), 0)
        b = b + np.where(c >= 0, GROW["ClimateBonus"] * c, GROW["ClimatePenalty"] * c)
        b = np.clip(b, -GROW["MaxHarvestLoss"], GROW["MaxHarvestBonus"])
        return np.where(mask, b, 0)

    def history(mask, old, new):
        """These blocks' plants are gone and new ones go in: soil fatigue and crop order (FieldState)."""
        same = mask & (old == new) & (old != None)
        run[same] += 1
        diff = mask & ~same
        run[diff] = 0
        order[mask] = 0
        for r, c in zip(*np.nonzero(diff)):
            order[r, c] = order_effect(old[r, c], new[r, c])
        clim_sum[mask] = 0

    def replanted(mask):
        """The crop on these blocks is gone. Same crop again: the break-crop effect fades. Cycle: next crop."""
        nonlocal crop_grid, fams, sus_grid, crops
        ideal_cnt[mask] = 0; stage_cnt[mask] = 0
        if not cycle:
            repeats[mask] += 1
            history(mask, fams, fams)
            return
        old = fams.copy()
        for r, c in zip(*np.nonzero(mask)):
            crop_grid[r, c] = cycle[(cycle.index(crop_grid[r, c]) + 1) % len(cycle)]
        fams = fam_grid(crop_grid); sus_grid = sus_for(crop_grid); crops = sorted({x for x in crop_grid.flatten() if x})
        prev_fam[mask] = old[mask]
        history(mask, old, fams)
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
            tally_end(farm)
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
            history(farm, prev_fam, fams)
            ideal_cnt[:] = 0; stage_cnt[:] = 0
            dmg[:] = 0; stunted[:] = False; since[:] = season_starts[season_idx - 1]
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
        # Temperature damage over the hours since these blocks were last updated.
        exp = exposure.get(crop_here)
        if exp is not None and alive.any():
            for start in np.unique(since[alive]):
                grp = alive & (since == start)
                window = exp[start:h][growing[start:h]]
                if not window.any():
                    dmg[grp] = np.maximum(0, dmg[grp] - 0.1 * len(window))
                    continue
                acc = dmg[grp]
                for e in window:
                    acc = acc + 1 if e else np.maximum(0, acc - 0.1)
                dmg[grp] = acc
                stunted[grp] = True
            died = alive & (dmg > CROP_DEATH_HOURS)
            if died.any():
                for p in pathogens:
                    sick = died & (path == p["code"])
                    if sick.any():
                        deposit(sick, sev, p["code"])
                temp_deaths += int(died.sum())
                crop_temp_dead[crop_here] = crop_temp_dead.get(crop_here, 0) + int(died.sum())
                dead |= died
                path[died] = ""
                sev[died] = 0
                alive &= ~died
        since[cls] = h
        stage_cnt[alive] += 1
        if in_band(m[h], band, logged[h]):
            ideal_cnt[alive] += 1
        tband = temp_band_of(crop_here)
        if tband is not None:
            clim_sum[alive] += float(climate_score(temp_h[h], tband))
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
            before = harvest.copy()
            for p in pathogens:
                code = p["code"]
                mask = ripe & ~dead & (path == code)
                if not mask.any():
                    continue
                maxloss = 0.8 if p.get("effect") == "lethal" else p.get("maxYieldLoss", 0.5)
                harvest[mask] += (1 - np.minimum(1, sev[mask]) * maxloss) * (1 + bonus(mask)[mask]) * stunt(mask)[mask]
                deposit(mask, sev, code)
                infected_harvests += int(mask.sum())
            clean = ripe & ~dead & (path == "")
            harvest[clean] += (1 + bonus(clean)[clean]) * stunt(clean)[clean]
            total_harvests += int(ripe.sum())
            tally_end(ripe, harvest - before)
            dmg[ripe] = 0; stunted[ripe] = False; since[ripe] = h
            replanted(ripe)
            path[ripe] = ""
            sev[ripe] = 0
            stage[ripe] = 1
            dead[ripe] = False

    return dict(harvest=harvest, infected=infected_harvests, harvests=total_harvests, deaths=deaths, temp_deaths=temp_deaths,
                crop_ended=crop_ended, crop_units=crop_units, crop_temp_dead=crop_temp_dead,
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


VANILLA_CACHE = os.path.join(ROOT, "build", "vanilla-cache.pkl")


def vanilla_fingerprint():
    """Vanilla runs depend only on this file's model and the water settings (no disease, no bonuses)."""
    src = open(os.path.abspath(__file__), encoding="utf-8").read()
    return hashlib.sha256((src + json.dumps(WATER, sort_keys=True) + np.__version__).encode()).hexdigest()


def pool_map(fn, jobs, is_vanilla):
    """Pool.map over jobs, taking vanilla ones from the cache when the vanilla model is unchanged."""
    use = "--no-cache" not in sys.argv
    fp = vanilla_fingerprint()
    cache = {}
    if use and os.path.exists(VANILLA_CACHE):
        try:
            with open(VANILLA_CACHE, "rb") as f:
                saved = pickle.load(f)
            if saved.get("fp") == fp:
                cache = saved["res"]
        except Exception:
            cache = {}
    key = lambda j: repr((fn.__name__, j))
    todo = [j for j in jobs if not (use and is_vanilla(j) and key(j) in cache)]
    print(f"{fn.__name__}: {len(jobs) - len(todo)} vanilla runs from the cache, {len(todo)} to run", flush=True)
    with Pool() as pool:
        done = dict(zip(map(key, todo), pool.map(fn, todo, chunksize=4)))
    new = {k: r for j in todo if is_vanilla(j) for k, r in [(key(j), done[key(j)])]}
    if new:
        cache.update(new)
        os.makedirs(os.path.dirname(VANILLA_CACHE), exist_ok=True)
        with open(VANILLA_CACHE, "wb") as f:
            pickle.dump(dict(fp=fp, res=cache), f)
    return [done[key(j)] if key(j) in done else cache[key(j)] for j in jobs]


def tune_report(only, table, mixed, vanilla):
    """--tune: each chosen crop at home, grown alone and in its best rotation, and its best anywhere."""
    print(f"\n{'crop':<11}{'home':<11}{'alone':>7}{'best at home':>14}{'best anywhere':>15}  where")
    for crop in sorted(only):
        home = CROPS[crop]
        alone = max(v["yield_pct"] for v in table[crop].values()) / vanilla[crop]["yield_pct"]
        entries = [(clim, t) for clim, m in mixed.items() for t in m["trials"] if crop in t["crop"] and t["crop"][crop].get("vs")]
        at_home = max((t["crop"][crop]["vs"] for clim, t in entries if clim == home), default=0)
        clim, t = max(entries, key=lambda e: e[1]["crop"][crop]["vs"])
        print(f"{crop:<11}{home:<11}{alone:>6.2f}x{at_home:>13.2f}x{t['crop'][crop]['vs']:>14.2f}x  {CLIMATES[clim]['name']}: {' > '.join(t['crops'])}")


def main():
    global VANILLA
    if "--draw-only" in sys.argv:
        with open(os.path.join(ROOT, "build", "irrigation-results.json")) as f:
            saved = json.load(f)
        VANILLA = saved.get("vanilla", {})
        write_markdown(saved["table"], saved["mixed"])
        write_summary(saved["table"], saved["mixed"])
        draw(saved["table"], saved["mixed"])
        draw_vs_vanilla(saved["table"], saved["mixed"])
        return
    quick = "--quick" in sys.argv
    seeds = list(range(3 if quick else 8))
    only = None
    if "--tune" in sys.argv:
        only = {c.strip() for c in sys.argv[sys.argv.index("--tune") + 1].split(",")}
        unknown = only - set(CROPS)
        assert not unknown, f"unknown crops: {unknown}"
    jobs = [(lay, crop, clim, s, tog, van) for crop, clim in CROPS.items() if not only or crop in only
            for lay in LAYOUTS for s in seeds for tog in (False, True) for van in (False, True)]
    res = pool_map(run_one, jobs, lambda j: j[5])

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
    for crop in (c for c in CROPS if not only or c in only):
        best = max(LAYOUTS, key=lambda k: sum(vagg[(crop, k)]))
        vanilla[crop] = dict(layout=best, yield_pct=round(100 * sum(vagg[(crop, best)]) / len(vagg[(crop, best)]) / ideal, 1))
    tables = {False: {}, True: {}}
    for (tog, crop, lay), a in agg.items():
        n = a["n"]
        tables[tog].setdefault(crop, {})[lay] = dict(
            yield_pct=round(100 * a["units"] / n / ideal, 1),
            dead_per_season=round(a["deaths"] / n / SEASONS, 1),
            infected_pct=round(100 * a["inf"] / max(1, a["hv"]), 1))
    table = {crop: {lay: dict(yield_pct=round((tables[False][crop][lay]["yield_pct"] + tables[True][crop][lay]["yield_pct"]) / 2, 1),
                              dead_per_season=round((tables[False][crop][lay]["dead_per_season"] + tables[True][crop][lay]["dead_per_season"]) / 2, 1),
                              each=tables[False][crop][lay]["yield_pct"], together=tables[True][crop][lay]["yield_pct"])
                    for lay in LAYOUTS} for crop in CROPS if crop in tables[False]}
    for crop in table:
        for lay in LAYOUTS:
            table[crop][lay]["vs_vanilla"] = round(table[crop][lay]["yield_pct"] / vanilla[crop]["yield_pct"], 2)

    # Mixed field: four-quadrant rotations, each on the even field that suits its crops.
    VANILLA = vanilla
    mixed = run_mixed(seeds, only)
    if only:
        tune_report(only, table, mixed, vanilla)
        return

    os.makedirs(os.path.join(ROOT, "build"), exist_ok=True)
    with open(os.path.join(ROOT, "build", "irrigation-results.json"), "w") as f:
        json.dump(dict(table=table, mixed=mixed, vanilla=vanilla), f, indent=1)
    write_markdown(table, mixed)
    write_summary(table, mixed)
    draw(table, mixed)
    draw_vs_vanilla(table, mixed)
    print("Wrote docs/IRRIGATION.md and docs/moddb/irrigation-1280.png")


def write_summary(table, mixed):
    """Small summary for the in-game handbook page (tools/gen_handbook.py reads it)."""
    vanilla = VANILLA
    top = overall_best(table)
    vs = lambda c, k: round(table[c][k]["yield_pct"] / vanilla[c]["yield_pct"], 2)
    summary = dict(
        seasons=SEASONS,
        overall=dict(layout=LAYOUTS[top]["name"], note=LAYOUTS[top]["note"],
                     vs=round(sum(vs(c, top) for c in CROPS) / len(CROPS), 2),
                     wells_vs=round(sum(vs(c, "wells") for c in CROPS) / len(CROPS), 2),
                     rain_vs=round(sum(vs(c, "rain") for c in CROPS) / len(CROPS), 2)),
        fields={k: dict(name=LAYOUTS[k]["name"], note=LAYOUTS[k]["note"], moisture=field_moisture(k),
                        crops=[c for c in CROPS if best_field(table[c]) == k]) for k in TIERS},
        best={crop: dict(layout=LAYOUTS[best_field(table[crop])]["name"], vs=vs(crop, best_field(table[crop])),
                         drained_vs=vs(crop, "drained"), moist_vs=vs(crop, "moist"),
                         rain_vs=vs(crop, "rain"), climate=CLIMATES[clim]["name"],
                         band=[round(v * 100) for v in band_of(crop)]) for crop, clim in CROPS.items()},
        mixed={f"{clim}/{lay}": dict(crops=r["crops"], note=r["note"], climate=CLIMATES[clim]["name"],
                                     rotated_vs=round(r["rotated"] / r["vanilla"], 2), unrotated_vs=round(r["unrotated"] / r["vanilla"], 2),
                                     layout=LAYOUTS[lay]["name"])
               for clim, m in mixed.items() for lay, r in m["best"].items()},
        nutrients={c: CROP_NPK[c][0] for c in CROPS},
        legume_n=legume_return(),
        cover_unfert={CLIMATES[clim]["name"]: [dict(crops=r["crops"], note=r["note"], layout=LAYOUTS[r["layout"]]["name"],
                                                    harvest_pct=r["unfert"]["rotated"], rotated_vs=round(r["unfert"]["rotated"] / r["unfert"]["vanilla"], 2),
                                                    low=r["unfert"].get("low", {}),
                                                    best_for=[c for c in CROPS if m["cover_u"].get(c) == i],
                                                    crop={c: dict(r["unfert"]["crop"][c], speed=r["unfert"]["speed"].get(c, 1)) for c in CROPS if m["cover_u"].get(c) == i})
                                               for i, r in enumerate(m["trials"]) if i in m["cover_u"].values()]
                      for clim, m in mixed.items()},
        cover={CLIMATES[clim]["name"]: [dict(crops=r["crops"], note=r["note"], layout=LAYOUTS[r["layout"]]["name"],
                                             harvest_pct=r["rotated"], rotated_vs=round(r["rotated"] / r["vanilla"], 2),
                                             unrotated_vs=round(r["unrotated"] / r["vanilla"], 2),
                                             best_for=[c for c in CROPS if m["cover"].get(c) == i],
                                             crop={c: r["crop"][c] for c in CROPS if m["cover"].get(c) == i})
                                        for i, r in enumerate(m["trials"]) if i in m["cover"].values()]
               for clim, m in mixed.items()})
    with open(os.path.join(ROOT, "tools", "irrigation-summary.json"), "w", encoding="utf-8") as f:
        json.dump(summary, f, indent=1)
        f.write("\n")


# Rotations to try in a mixed field: an even field (moist, drained or paddy) split into four 5x5
# quadrants, one crop in each, and every time a block is replanted it moves on to the next crop in
# the list. Each list is tried as a rotation, against the same crops left where they are, and against
# vanilla. Every crop in a rotation shares the field, so they all need to suit its moisture.
TRIALS = {
    "temperate": [
        dict(layout="drained", crops=["spelt", "turnip", "rye", "soybean"], note="grain, roots, grain, legume: the Norfolk four-course"),
        dict(layout="drained", crops=["spelt", "carrot", "rye", "soybean"], note="grain, roots, grain, legume"),
        dict(layout="drained", crops=["spelt", "turnip", "amaranth", "soybean"], note="grain, roots, amaranth, legume"),
        dict(layout="drained", crops=["spelt", "onion", "rye", "soybean"], note="grain, onion, grain, legume"),
        dict(layout="drained", crops=["spelt", "flax", "rye", "soybean"], note="grain, flax, grain, legume"),
        dict(layout="drained", crops=["spelt", "turnip", "soybean", "carrot"], note="three white mold hosts in a row"),
        dict(layout="moist", crops=["spelt", "turnip", "rye", "amaranth"], note="grain, roots, grain, amaranth: no legume, nothing that minds wet soil"),
        dict(layout="moist", crops=["spelt", "turnip", "rye", "soybean"], note="the Norfolk four-course on wetter ground"),
        dict(layout="moist", crops=["spelt", "carrot", "rye", "soybean"], note="grain, roots, grain, legume"),
        dict(layout="moist", crops=["spelt", "onion", "rye", "soybean"], note="grain, onion, grain, legume"),
        dict(layout="moist", crops=["spelt", "flax", "rye", "soybean"], note="grain, flax, grain, legume"),
    ],
    "cool": [
        dict(layout="drained", crops=["rye", "turnip", "spelt", "soybean"], note="grain, roots, grain, legume"),
        dict(layout="drained", crops=["rye", "parsnip", "spelt", "cabbage"], note="grain, roots, grain, greens"),
        dict(layout="moist", crops=["rye", "cabbage", "spelt", "amaranth"], note="grain, greens, grain, amaranth: wet-tolerant only"),
        dict(layout="moist", crops=["rye", "turnip", "spelt", "parsnip"], note="grain, roots, grain, roots"),
        dict(layout="moist", crops=["rye", "turnip", "spelt", "soybean"], note="grain, roots, grain, legume"),
        dict(layout="moist", crops=["rye", "parsnip", "spelt", "cabbage"], note="grain, roots, grain, greens"),
    ],
    "warm": [
        dict(layout="drained", crops=["spelt", "sunflower", "amaranth", "peanut"], note="grain, sunflower, amaranth, legume"),
        dict(layout="drained", crops=["spelt", "peanut", "amaranth", "pumpkin"], note="grain, legume, amaranth, pumpkin"),
        dict(layout="drained", crops=["spelt", "bellpepper", "rye", "peanut"], note="grain, pepper, grain, legume"),
        dict(layout="drained", crops=["spelt", "peanut", "pumpkin", "sunflower"], note="three white mold hosts in a row"),
        dict(layout="moist", crops=["spelt", "amaranth", "rye", "sunflower"], note="grain, amaranth, grain, sunflower: no legume"),
        dict(layout="moist", crops=["spelt", "sunflower", "amaranth", "peanut"], note="grain, sunflower, amaranth, legume"),
        dict(layout="moist", crops=["spelt", "bellpepper", "rye", "peanut"], note="grain, pepper, grain, legume"),
        dict(layout="moist", crops=["spelt", "peanut", "amaranth", "pumpkin"], note="grain, legume, amaranth, pumpkin"),
    ],
    "tropical": [
        dict(layout="drained", crops=["cassava", "peanut", "amaranth", "pineapple"], note="cassava, legume, amaranth, pineapple"),
        dict(layout="moist", crops=["rice", "peanut", "cassava", "pineapple"], note="rice, legume, cassava, pineapple"),
        dict(layout="lvlsides", crops=["rice", "rice", "rice", "rice"], note="rice every crop, as in real paddies"),
    ],
}
TIERS = ("moist", "drained", "lvlsides")   # the even fields, wettest first except the paddy last

# Rotations that between them hold every crop, tried in every climate on both the drained and the
# moist field, so every crop has a rotation it fits into everywhere (in some climates a crop just
# can't do well: too hot, too cold or too dry, and the numbers show it). Each puts a grain, amaranth
# or other non-host between crops that share a disease. Versions without rye are for hot climates,
# where rye (heat damage above 27 degrees) dies. No crop twice in one list: the cycle moves each
# block on to the crop after its current one.
COVER = [
    (["spelt", "cabbage", "rye", "soybean"], "grain, greens, grain, legume"),
    (["spelt", "cabbage", "amaranth", "soybean"], "grain, greens, amaranth, legume"),
    (["spelt", "turnip", "amaranth", "peanut"], "grain, roots, amaranth, legume"),
    (["rye", "carrot", "spelt", "onion"], "grain, roots, grain, onion"),
    (["spelt", "carrot", "amaranth", "onion"], "grain, roots, amaranth, onion"),
    (["spelt", "parsnip", "rye", "flax"], "grain, roots, grain, flax"),
    (["spelt", "parsnip", "amaranth", "flax"], "grain, roots, amaranth, flax"),
    (["spelt", "pumpkin", "rye", "bellpepper"], "grain, pumpkin, grain, pepper"),
    (["spelt", "pumpkin", "amaranth", "bellpepper"], "grain, pumpkin, amaranth, pepper"),
    (["spelt", "sunflower", "amaranth", "peanut"], "grain, sunflower, amaranth, legume"),
    (["rice", "sunflower", "cassava", "pineapple"], "rice, sunflower, cassava, pineapple"),
    (["cassava", "peanut", "amaranth", "pineapple"], "cassava, legume, amaranth, pineapple"),
    # Balanced for nutrients without fertiliser: no nutrient twice in a row (N, P, N, K).
    (["spelt", "peanut", "rye", "flax"], "grain, legume, grain, flax: N, P, N, K"),
    (["spelt", "onion", "amaranth", "cassava"], "grain, onion, amaranth, cassava: N, P, N, K"),
    (["sunflower", "cassava", "peanut", "amaranth"], "sunflower, cassava, legume, amaranth: N, K, P, N"),
    (["rye", "parsnip", "spelt", "soybean"], "grain, roots, grain, legume: N, P, N, K"),
]
for _clim, _trials in TRIALS.items():
    _have = {(t["layout"], tuple(t["crops"])) for t in _trials}
    for _lay in ("drained", "moist"):
        for _crops, _note in COVER:
            if (_lay, tuple(_crops)) not in _have:
                _trials.append(dict(layout=_lay, crops=_crops, note=_note))
    if ("lvlsides", ("rice",) * 4) not in _have:
        _trials.append(dict(layout="lvlsides", crops=["rice"] * 4, note="rice every crop, as in real paddies"))
for _clim, _trials in TRIALS.items():
    for _t in _trials:   # the cycle finds a block's next crop by name, so a crop may only repeat if it's the only one
        assert len(set(_t["crops"])) in (1, len(_t["crops"])), f"{_clim}: {_t['crops']} repeats a crop"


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


SCENARIOS = ("fert", "unfert")   # fertilised (nutrients never limit) / medium soil, never fertilised


@lru_cache(maxsize=None)
def _budget(cycle, climate, seed, legume_n):
    return nutrient_budget(list(cycle), climate, seed, legume_n)


def nutrient_speeds(crops, climate, seed, rotated, legume_n):
    """Each crop's growth speed from nutrients, without fertiliser: the whole cycle if the field is
    rotated, each crop on its own (a quarter that never changes) if it isn't. Plus the lowest levels."""
    crops = tuple(crops)
    if rotated and len(set(crops)) > 1:
        return _budget(crops, climate, seed, legume_n)
    speeds, low = {}, {"N": 100, "P": 100, "K": 100}
    for c in sorted(set(crops)):
        sp, lw = _budget((c,), climate, seed, legume_n)
        speeds.update(sp)
        low = {k: min(low[k], lw[k]) for k in low}
    return speeds, low


def _mixed_job(args):
    climate, crops, layout, seed, tog, mode, scen = args
    vanilla = mode == "vanilla"
    fl = floors(layout, vanilla)
    farm = ~np.isnan(fl)
    g = np.where(farm, quadrant_grid(crops, 0), None).astype(object)
    # Vanilla rotates the same crops too: without fertiliser, rotating nutrients is vanilla's own advice.
    rotated = mode in ("rotated", "vanilla") and len(set(crops)) > 1
    speeds, low = (None, None) if scen == "fert" else nutrient_speeds(crops, climate, seed, rotated, 0 if vanilla else legume_return())
    r = simulate(layout, g.copy(), climate, seed, tog, vanilla=vanilla, grids=[g] * SEASONS,
                 cycle=list(crops) if rotated else None, nutrient_speed=speeds)
    return (climate, tuple(crops), layout, mode, float(np.nansum(r["harvest"])), r["deaths"], r["temp_deaths"],
            r["crop_ended"], r["crop_units"], r["crop_temp_dead"], scen, speeds, low)


def per_crop(rs, crop):
    """One crop's average yield per planting (1 = a full, healthy harvest) and heat/cold deaths, over runs."""
    ended = sum(x[7].get(crop, 0) for x in rs)
    units = sum(x[8].get(crop, 0.0) for x in rs)
    return (units / ended if ended else 0.0), sum(x[9].get(crop, 0) for x in rs)


VANILLA_LAYOUTS = ("wells", "lvlmoat", "lvlin")


def crop_stats(rot, van, n):
    """Each crop in a rotation: its yield per planting (% of a full healthy harvest), vs the same crop in
    vanilla's best layout, and how many of its plants heat or cold kill per season (whole field)."""
    out = {}
    for crop in {c for x in rot for c in x[7]}:
        y, td = per_crop(rot, crop)
        vy, _ = per_crop(van, crop)
        out[crop] = dict(yield_pct=round(100 * y, 1), vs=round(y / vy, 2) if vy else None,
                         temp_dead=round(td / n / SEASONS, 1))
    return out


def run_mixed(seeds, only=None):
    """Every trial rotation on its own field, the same crops never moved, and vanilla (its best layout).
    only: just the rotations containing one of these crops (--tune)."""
    trials_of = {clim: [t for t in trials if not only or only & set(t["crops"])] for clim, trials in TRIALS.items()}
    jobs, van_keys = [], set()
    for clim, trials in trials_of.items():
        for t in trials:
            jobs += [(clim, t["crops"], t["layout"], s, tog, mode, sc) for s in seeds for tog in (False, True)
                     for mode in ("rotated", "unrotated") for sc in SCENARIOS]
            van_keys.add((clim, tuple(t["crops"])))
    jobs += [(clim, list(crops), lay, s, tog, "vanilla", sc) for clim, crops in sorted(van_keys) for lay in VANILLA_LAYOUTS
             for s in seeds for tog in (False, True) for sc in SCENARIOS]
    res = pool_map(_mixed_job, jobs, lambda j: j[5] == "vanilla")
    ideal = 100 * ideal_units("temperate", 0, SEASONS)
    n = 2 * len(seeds)
    out = {}
    for clim, trials in trials_of.items():
        rows = []
        for t in trials:
            key = tuple(t["crops"])
            row = None
            for sc in SCENARIOS:
                pick = lambda mode, lay: [r for r in res if r[0] == clim and r[1] == key and r[3] == mode and r[2] == lay and r[10] == sc]
                pct = lambda rs: round(100 * sum(x[4] for x in rs) / n / ideal, 1)
                van = max((pick("vanilla", lay) for lay in VANILLA_LAYOUTS), key=lambda rs: sum(x[4] for x in rs))
                rot = pick("rotated", t["layout"])
                d = dict(rotated=pct(rot), unrotated=pct(pick("unrotated", t["layout"])), vanilla=pct(van), vanilla_layout=van[0][2],
                         dead_per_season=round(sum(x[5] for x in rot) / n / SEASONS, 1),
                         temp_deaths_per_season=round(sum(x[6] for x in rot) / n / SEASONS, 1),
                         crop=crop_stats(rot, van, n))
                if sc == "fert":
                    row = dict(crops=t["crops"], note=t["note"], layout=t["layout"], **d)
                else:
                    # how far each nutrient fell (worst block, last season) and each crop's speed, averaged over runs
                    lows = [x[12] for x in rot if x[12]]
                    d["low"] = {k: min(l[k] for l in lows) for k in NPK} if lows else {}
                    sp = [x[11] for x in rot if x[11]]
                    d["speed"] = {c: round(sum(s_[c] for s_ in sp) / len(sp), 2) for c in sp[0]} if sp else {}
                    row["unfert"] = d
            rows.append(row)
        rows.sort(key=lambda r: (TIERS.index(r["layout"]), -r["rotated"] / r["vanilla"]))
        best = {lay: max((r for r in rows if r["layout"] == lay), key=lambda r: r["rotated"] / r["vanilla"])
                for lay in TIERS if any(r["layout"] == lay for r in rows)}
        # For every crop, the rotation where that crop itself yields most in this climate.
        cover = {crop: rows.index(max((r for r in rows if crop in r["crops"]), key=lambda r: r["crop"][crop]["yield_pct"]))
                 for crop in CROPS if any(crop in r["crops"] for r in rows)}
        # The same without fertiliser: nutrients decide too.
        cover_u = {crop: rows.index(max((r for r in rows if crop in r["crops"]), key=lambda r: r["unfert"]["crop"][crop]["yield_pct"]))
                   for crop in CROPS if any(crop in r["crops"] for r in rows)}
        out[clim] = dict(climate=clim, trials=rows, best=best, cover=cover, cover_u=cover_u)
    return out


# ---------------------------------------------------------------- output


def best_for(row):
    return max(row.items(), key=lambda kv: kv[1]["yield_pct"])


def best_field(row):
    """The best of the three even fields (moist, drained, paddy) for one crop."""
    return max(TIERS, key=lambda k: row[k]["yield_pct"])


def field_moisture(layout):
    """Lowest and highest moisture floor across a layout's farmland, in whole percent."""
    fl = floors(layout)
    return [round(float(np.nanmin(fl)) * 100), round(float(np.nanmax(fl)) * 100)]


def all_rotations(mixed):
    """Every rotation tried, as (climate, row)."""
    return [(clim, r) for clim, m in mixed.items() for r in m["trials"]]


def best_rotations(mixed):
    """The best rotation on each even field in each climate, as (climate, row)."""
    return [(clim, r) for clim, m in mixed.items() for r in m["best"].values()]


def x(v):
    return f"{v:.2f}x"


def write_markdown(table, mixed):
    order = list(LAYOUTS)
    top = overall_best(table)
    van = VANILLA
    vs = lambda c, k: table[c][k]["yield_pct"] / van[c]["yield_pct"]
    best_mono = [vs(c, best_for(table[c])[0]) for c in CROPS]
    careless = [vs(c, "rain") for c in CROPS]
    rot = [r["rotated"] / r["vanilla"] for _, r in best_rotations(mixed)]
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
        f"| Four crops rotated at every harvest, on the field that suits them | **{x(min(rot))} to {x(max(rot))}** |",
        "",
        "One crop on the same ground loses to vanilla, however well it's watered: its diseases build up and the soil tires. "
        "Rotating beats vanilla a little; rotating in a good order (a legume before a hungry crop, a grain before roots) "
        "with crops that suit the region beats it clearly. That's the reward for farming well.",
        "",
        "## How the model works",
        "",
        "- **Water**: this mod's water model replaces vanilla's rule (any single water block wetting a 7x7 square). "
        "Every water block nearby adds moisture, fading with real distance, so a long channel waters a strip while a lone "
        "block only wets a little. Soil water moves sideways over metres, so a field between two channels is watered evenly, "
        f"and how high the water sits caps how wet the soil can get: level with the soil up to {WATER['MaxLevel'] * 100:.0f}% (waterlogging), "
        f"a block below up to {WATER['MaxSunken'] * 100:.0f}% (moist but drained), two below up to {WATER['MaxDeep'] * 100:.0f}%.",
        "- **Rain and drying** follow Vintage Story 1.22: rain adds moisture on open ground, and soil dries by a quarter a day.",
        f"- **Heat and cold** follow Vintage Story 1.22 too, for this mod and vanilla alike: crops grow slower below {DELAY_GROWTH_BELOW} degrees "
        f"({LOSS_PER_DEGREE * 100:.0f}% per degree), and a crop past its own heat or cold limit (in its game file) while growing yields less, "
        f"dying after {CROP_DEATH_HOURS} hours of it. Days swing {DIURNAL:g} degrees either side of the day's average (an assumption). "
        "Crops whose file sets no damage multiplier are assumed to lose half their yield.",
        "- **Nutrients** follow Vintage Story 1.22 as well: each crop draws on one of nitrogen, phosphorus and potassium, using it "
        "up as it grows, and grows slower when it runs low (0.9x below 50, 0.6x below 35, 0.3x below 20); each recovers a little every few "
        "hours, three times slower while a crop is using it, and barely in winter. Rotations are run twice: **fertilised** (nutrients "
        f"never run short) and **without fertiliser** on medium soil (50), where this mod's legumes leave {legume_return():g} nitrogen when "
        "harvested and vanilla's don't. Vanilla rotates the same crops in both.",
        "- **Growth**: each crop has an ideal moisture band (`idealMoisture` in `families.json`). Inside it, it grows at full "
        f"speed. Below it, it slows ({GROW['DroughtSlowdown'] * 100:.0f}% per 10 points too dry), and while waterlogged it "
        f"grows at {GROW['WaterloggedGrowth'] * 100:.0f}% speed unless it's rice. Vanilla instead grows everything faster the wetter it is.",
        f"- **Harvest**: a plant that spent every stage outside its moisture band loses {GROW['OutOfBandYieldLoss'] * 100:.0f}% (in it is the norm). "
        f"A crop after a different family gets +{GROW['RotationBonus'] * 100:.0f}%, halving for each repeat, plus the crop order "
        "(`after` in `families.json`: +15% for a legume before a grain, brassica, squash, pepper or cassava, -10% for sunflower after legumes...). "
        f"Each earlier crop of the same family in a row costs {GROW['FatigueStep'] * 100:.0f}% (tired soil), up to {GROW['FatigueMax'] * 100:.0f}%. "
        f"A crop grown in its ideal temperature (`idealTemp`) gets up to +{GROW['ClimateBonus'] * 100:.0f}%, and up to -{GROW['ClimatePenalty'] * 100:.0f}% far outside it. "
        f"All together at most +{GROW['MaxHarvestBonus'] * 100:.0f}%.",
        "- **Disease** uses this mod's rules and default numbers.",
        "- **Two ways of farming** are averaged: harvesting and replanting each block as soon as it's ripe, and doing "
        "the whole field at once. When blocks ripen at different times, sick plants are always standing somewhere to "
        "infect the young ones (a *green bridge*).",
        f"- Each crop is tested in the climate it's usually grown in, over {SEASONS} seasons, averaged over several runs with different weather.",
        "",
        "## Three even fields",
        "",
        "Dig channels along two sides of a field, 10 blocks apart, and the whole field sits at one moisture. How deep the water "
        "is decides which:",
        "",
        "| Field | Water | Moisture across the field | Best for (grown alone) |",
        "| --- | --- | --- | --- |",
        *[f"| **{LAYOUTS[k]['name']}** | {dict(lvlsides='level with the soil', moist='a block below the soil', drained='two blocks below the soil')[k]} "
          f"| {field_moisture(k)[0]}-{field_moisture(k)[1]}% | {', '.join(c.capitalize() for c in CROPS if best_field(table[c]) == k) or '-'} |"
          for k in TIERS],
        "",
        "For a bigger field, repeat the pattern: channel, 10 rows, channel, 10 rows, as long as you like. Every row stays "
        "within a few points of the rest (closer channels make it a little wetter, wider gaps let the middle dry out). "
        "Keep the channels running a few blocks past the ends of the field, or the corners come out drier.",
        "",
        "```",
        " ~ ~ ~ ~ ~ ~ ~ ~ ~ ~ ~ ~   <- channel",
        " . . . . . . . . . . . .",
        " .    10 rows of crop   .",
        " . . . . . . . . . . . .",
        " ~ ~ ~ ~ ~ ~ ~ ~ ~ ~ ~ ~   <- channel",
        " . . . . . . . . . . . .",
        " .    10 rows of crop   .",
        " . . . . . . . . . . . .",
        " ~ ~ ~ ~ ~ ~ ~ ~ ~ ~ ~ ~   <- channel",
        "```",
        "",
        "## Rotation",
        "",
        "Pick the field for the crops, then split it into four 5x5 quarters and give each a different crop. Every time you "
        "harvest a block, replant it with the next crop in the list. Vintage Story crops ripen in days, so each harvest is a "
        "season in farming terms: rotate every time, not once a year. Every crop in a rotation passes through the same "
        "ground, so they all need to suit its moisture.",
        "",
        "```",
        *quadrant_ascii("drained"),
        "```",
        "",
        "(~ is water. Letters are the four crops; the arrow shows one step of the rotation.)",
        "",
        "### A rotation for every crop",
        "",
        "Every crop, in every climate, with the rotation where that crop does best. **Harvest** is what that crop "
        "gives per planting, as a share of a full, healthy harvest without bonuses (over 100% means bonuses beat the losses), "
        "counting plants lost to disease, heat, cold and winter; **vs vanilla** compares with the same crop in vanilla in "
        f"that climate. Crops take vanilla's heat and cold damage: past its limit while growing a crop yields less, and after "
        f"{CROP_DEATH_HOURS} hours of it the crop dies. Some crops simply don't suit some climates (rye and turnip die in "
        "the heat, rice and peanut in the cold), and the low numbers are meant to say so.",
        "",
    ]
    for clim, m in mixed.items():
        lines += [f"**{CLIMATES[clim]['name']}**", "",
                  "| Crop | Uses | Field | Rotation | Harvest | vs vanilla | Lost to heat or cold |",
                  "| --- | --- | --- | --- | --- | --- | --- |"]
        for crop in CROPS:
            if crop not in m["cover"]:
                continue
            t = m["trials"][m["cover"][crop]]
            cs = t["crop"][crop]
            lost = cs["temp_dead"]
            lines.append(f"| {crop.capitalize()} | {CROP_NPK[crop][0]} | {LAYOUTS[t['layout']]['name']} | {' > '.join(c.capitalize() for c in t['crops'])} "
                         f"| {cs['yield_pct']:.0f}% | {x(cs['vs']) if cs['vs'] else '-'} | {f'{lost:.0f} plants a season' if lost >= 1 else '-'} |")
        lines.append("")
    lines += ["### Without fertiliser", "",
              "The same, on medium soil (50) that is never fertilised: each crop with the rotation where it does best then. "
              "Rotations that keep drawing on one nutrient run it down and slow; rotations that take turns, with a legume to put "
              "nitrogen back, hold up. **Lowest** is how far each nutrient fell by the last season (50 is where it started; "
              "below 35 crops grow at 0.6x, below 20 at 0.3x).", ""]
    for clim, m in mixed.items():
        lines += [f"**{CLIMATES[clim]['name']}**", "",
                  "| Crop | Uses | Field | Rotation | Harvest | vs vanilla | Its speed | Lowest N / P / K |",
                  "| --- | --- | --- | --- | --- | --- | --- | --- |"]
        for crop in CROPS:
            if crop not in m.get("cover_u", {}):
                continue
            t = m["trials"][m["cover_u"][crop]]
            u = t["unfert"]
            cs = u["crop"][crop]
            low = u.get("low", {})
            lines.append(f"| {crop.capitalize()} | {CROP_NPK[crop][0]} | {LAYOUTS[t['layout']]['name']} | {' > '.join(c.capitalize() for c in t['crops'])} "
                         f"| {cs['yield_pct']:.0f}% | {x(cs['vs']) if cs['vs'] else '-'} | {u['speed'].get(crop, 1):.2f}x "
                         f"| {low.get('N', '-')} / {low.get('P', '-')} / {low.get('K', '-')} |")
        lines.append("")
    lines += ["### Every rotation tried", "",
              "<details><summary>All rotations, by climate and field (bold: the best on that field)</summary>", "",
              "| Climate | Field | Rotation | | Rotated | Same crops, never moved | No fertiliser: rotated | Lowest N / P / K |",
              "| --- | --- | --- | --- | --- | --- | --- | --- |"]
    for clim, m in mixed.items():
        last = None
        for i, t in enumerate(m["trials"]):
            top_row = m["best"].get(t["layout"]) == t
            lines.append(f"| {CLIMATES[clim]['name'] if i == 0 else ''} | {LAYOUTS[t['layout']]['name'] if t['layout'] != last else ''} "
                         f"| {' > '.join(c.capitalize() for c in t['crops'])} | {t['note']} "
                         f"| {'**' if top_row else ''}{x(t['rotated'] / t['vanilla'])}{'**' if top_row else ''} | {x(t['unrotated'] / t['vanilla'])} "
                         f"| {x(t['unfert']['rotated'] / t['unfert']['vanilla'])} | {' / '.join(str(t['unfert'].get('low', {}).get(k, '-')) for k in NPK)} |")
            last = t["layout"]
    lines += ["", "</details>"]
    lines += ["", "Rotating only works if the crops don't share diseases: turnip, soybean and carrot are all white mold "
              "hosts, so rotating between them barely helps. Grains and amaranth break it.", "",
              "## Which field for each crop", "",
              "Each crop grown alone, never moved (the worst case for disease), harvest vs vanilla.", "",
              "| Crop | Climate | Ideal moisture | " + " | ".join(LAYOUTS[k]["name"] for k in TIERS) + " | Rain only |",
              "| --- | --- | --- |" + " --- |" * len(TIERS) + " --- |"]
    for crop, clim in CROPS.items():
        bf = best_field(table[crop])
        band = band_of(crop)
        cells = [(f"**{x(vs(crop, k))}**" if k == bf else x(vs(crop, k))) for k in TIERS]
        lines.append(f"| {crop.capitalize()} | {CLIMATES[clim]['name']} | {band[0] * 100:.0f}-{band[1] * 100:.0f}% | " + " | ".join(cells)
                     + f" | {x(vs(crop, 'rain'))} |")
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
    top = overall_best(table)
    avg = lambda k: sum(table[c][k]["yield_pct"] for c in table) / len(table)
    pct = lambda c, k: table[c][k]["yield_pct"]
    even = max(TIERS, key=avg)
    out.append(f"- **{LAYOUTS[even]['name']}** is the best all-rounder of the three even fields.")
    drier = sorted(((pct(c, "drained") - pct(c, "moist"), c) for c in table), reverse=True)
    mo, dr = field_moisture("moist"), field_moisture("drained")
    big = [f"{c.capitalize()} (+{d:.0f})" for d, c in drier if d >= 3]
    wetter = [f"{c.capitalize()} (+{-d:.0f}, band from {band_of(c)[0] * 100:.0f}%)" for d, c in sorted(drier) if d <= -3]
    same = [c.capitalize() for d, c in drier if -3 < d < 3]
    if wetter:
        out.append(f"- A moist field ({mo[0]}-{mo[1]}%) beats a drained one for " + ", ".join(wetter) +
                   f": shallow roots need the soil kept moist, and at {dr[0]}-{dr[1]}% they go short of water between showers.")
    if big:
        out.append(f"- A drained field ({dr[0]}-{dr[1]}%) beats a moist one for " + ", ".join(big) +
                   ": deep roots cope with the drier soil, and their root and stem diseases (white mold, Phytophthora) do better in wet ground.")
    if same:
        out.append("- " + ", ".join(same) + " do about as well either way. Grow them on whichever field the rest of the rotation needs.")
    wl = field_moisture("wells")
    drier_wins = [c.capitalize() for c in table if pct(c, "wells") > pct(c, "drained") + 2]
    out.append(f"- Four wells, vanilla's favourite, leaves the field uneven ({wl[0]}-{wl[1]}%): lone blocks of water add up, "
               "but the corners stay drier than the middle."
               + (" It edges ahead for " + ", ".join(drier_wins) + "." if drier_wins else ""))
    lvl, sun = avg("lvlin"), avg("sunin")
    if sun > lvl:
        out.append("- The same two channels do better with the water a block below the soil than level with it, "
                   "where the beds beside them sit in waterlogged ground.")
    gaps = sorted(((row[even]["yield_pct"] - row["rain"]["yield_pct"], c) for c, row in table.items()
                   if row[best_field(row)]["yield_pct"] / VANILLA[c]["yield_pct"] >= 0.6), reverse=True)
    out.append(f"- Irrigation pays most for {gaps[0][1].capitalize()} and least for {gaps[-1][1].capitalize()}, "
               "whose climate brings enough rain.")
    sync = sorted(((row[best_field(row)]["together"] - row[best_field(row)]["each"], c) for c, row in table.items()), reverse=True)
    helped = [f"{c.capitalize()} (+{d:.0f})" for d, c in sync if d >= 3]
    if helped:
        out.append("- Harvesting and replanting the whole field at once beats block-by-block for " + ", ".join(helped) +
                   ": it breaks the green bridge, so leaf diseases have to start again from scratch each crop.")
    poor = [c.capitalize() for c in table if table[c][best_field(table[c])]["yield_pct"] / VANILLA[c]["yield_pct"] < 0.6]
    if poor:
        out.append("- " + ", ".join(poor) + " stay well below vanilla on every field: their losses come from diseases "
                   "that don't depend on water (see the deaths table). Rotation is the cure, not irrigation.")
    return out


def pil_font(size, bold=False):
    """DejaVu Sans where it's installed (Linux), else Segoe UI or Arial (Windows)."""
    from PIL import ImageFont
    for p in (f"/usr/share/fonts/truetype/dejavu/DejaVuSans{'-Bold' if bold else ''}.ttf",
              f"C:/Windows/Fonts/{'segoeuib' if bold else 'segoeui'}.ttf", f"C:/Windows/Fonts/{'arialbd' if bold else 'arial'}.ttf"):
        try:
            return ImageFont.truetype(p, size)
        except OSError:
            pass
    return ImageFont.load_default()


def vs_vanilla_rows(table, mixed):
    """Per crop, in its home climate: its best rotation (the one where it yields most) vs vanilla, and
    the same crop grown alone on its best even field vs vanilla. Sorted best first."""
    rows = []
    for crop, home in CROPS.items():
        m = mixed[home]
        t = m["trials"][m["cover"][crop]]
        cs = t["crop"][crop]
        alone = table[crop][best_field(table[crop])]["yield_pct"] / VANILLA[crop]["yield_pct"]
        rows.append(dict(crop=crop, home=home, rotated=cs["vs"], harvest=cs["yield_pct"], alone=alone,
                         field=LAYOUTS[t["layout"]]["name"], crops=t["crops"]))
    return sorted(rows, key=lambda r: -r["rotated"])


def draw_vs_vanilla(table, mixed):
    """docs/moddb/vs-vanilla-1600.png: every crop vs vanilla, farmed well in its own climate."""
    from PIL import Image, ImageDraw
    font = pil_font
    rows = vs_vanilla_rows(table, mixed)
    W, H = 1600, 900
    img = Image.new("RGB", (W, H), (38, 33, 24))
    d = ImageDraw.Draw(img)
    NAME = {"bellpepper": "Pepper"}
    PAPER, MUTED, ACCENT, GREY, GRID = (240, 232, 212), (196, 180, 140), (214, 150, 60), (112, 100, 78), (70, 62, 48)
    beat = sum(r["rotated"] > 1 for r in rows)
    d.text((48, 30), "Farm well, beat vanilla with every crop" if beat == len(rows) else "Farm well, beat vanilla; farm badly, fall behind",
           fill=PAPER, font=font(42, True))
    d.text((48, 88), f"Each crop in its own climate, rotated on the field that suits it: {beat} of {len(rows)} beat vanilla, "
           f"{min(r['rotated'] for r in rows):.2f}x to {max(r['rotated'] for r in rows):.2f}x. "
           f"{SEASONS} seasons, disease, heat and cold counted.", fill=MUTED, font=font(22))

    x0, x1, y0, y1 = 100, W - 110, 175, H - 150
    vmax = 1.6
    y = lambda v: y1 - (y1 - y0) * min(v, vmax) / vmax
    for v in (0.0, 0.25, 0.5, 0.75, 1.0, 1.25, 1.5):
        d.line([(x0, y(v)), (x1, y(v))], fill=GRID if v != 1.0 else PAPER, width=1 if v != 1.0 else 2)
        d.text((x0 - 14, y(v)), f"{v:.2f}x", fill=MUTED if v != 1.0 else PAPER, font=font(17), anchor="rm")
    d.text((x1 + 12, y(1.0)), "vanilla", fill=PAPER, font=font(18, True), anchor="lm")

    slot = (x1 - x0) / len(rows)
    bw, aw = slot * 0.46, slot * 0.18
    for i, r in enumerate(rows):
        cx = x0 + slot * (i + 0.5)
        # grown alone, never moved (thin, behind)
        d.rectangle([cx + bw / 2 - aw + 4, y(r["alone"]), cx + bw / 2 + 4, y1], fill=GREY)
        # rotated in its climate
        d.rectangle([cx - bw / 2 - 2, y(r["rotated"]), cx + bw / 2 - 2 - aw + 2, y1], fill=ACCENT if r["rotated"] > 1 else GREY)
        d.text((cx - aw / 2, y(r["rotated"]) - 7), f"{r['rotated']:.2f}", fill=PAPER, font=font(17, True), anchor="mb")
        d.text((cx, y1 + 12), NAME.get(r["crop"], r["crop"].capitalize()), fill=PAPER, font=font(16, True), anchor="mt")
        d.text((cx, y1 + 40), CLIMATES[r["home"]]["name"].split(" ")[0].lower(), fill=MUTED, font=font(16), anchor="mt")
        d.text((cx, y1 + 62), r["field"].split(" ")[0].lower(), fill=MUTED, font=font(16), anchor="mt")

    ly = H - 36
    d.rectangle([48, ly - 11, 70, ly + 11], fill=ACCENT)
    d.text((80, ly), "rotated every harvest, on the even field that suits it, in its own climate", fill=MUTED, font=font(19), anchor="lm")
    d.rectangle([900, ly - 11, 914, ly + 11], fill=GREY)
    d.text((924, ly), "the same crop grown alone, never moved", fill=MUTED, font=font(19), anchor="lm")
    os.makedirs(os.path.join(ROOT, "docs", "moddb"), exist_ok=True)
    img.save(os.path.join(ROOT, "docs", "moddb", "vs-vanilla-1600.png"))


def draw(table, mixed):
    from PIL import Image, ImageDraw
    font = pil_font

    W, H = 1280, 760
    img = Image.new("RGB", (W, H), (38, 33, 24))
    d = ImageDraw.Draw(img)
    PAPER, MUTED, ACCENT = (240, 232, 212), (196, 180, 140), (214, 150, 60)
    vs = lambda c, k: table[c][k]["yield_pct"] / VANILLA[c]["yield_pct"]
    rot = [r["rotated"] / r["vanilla"] for _, r in best_rotations(mixed)]
    d.text((40, 26), "Farm well, harvest more than vanilla", fill=PAPER, font=font(34, True))
    d.text((40, 70), f"Right water + rotation: {min(rot):.2f}x to {max(rot):.2f}x vanilla. One crop, rain only: "
           f"{sum(vs(c, 'rain') for c in CROPS) / len(CROPS):.2f}x. {SEASONS} seasons, disease counted.", fill=MUTED, font=font(18))

    DRY, WET = np.array((186, 156, 108)), np.array((70, 48, 30))
    LEVEL, SUNK, DEEP = (70, 125, 200), (40, 75, 130), (25, 45, 85)
    wcol = lambda dy: LEVEL if dy >= 0 else (SUNK if dy == -1 else DEEP)

    def shade(f):
        t = min(1.0, max(0.0, f / 0.95))
        return tuple(int(v) for v in DRY + (WET - DRY) * t)

    top = max(TIERS, key=lambda k: sum(table[c][k]["yield_pct"] for c in table))   # highlight the best even field
    show = ["drained", "moist", "lvlsides", "wells"]
    x0, y0, cs = 40, 120, 11

    def grid_at(x, y, k):
        fl = floors(k)
        water = {(r, c): dy for r, c, dy in LAYOUTS[k]["water"]}
        lo, hi = -2, N + 2
        for r in range(lo, hi):
            for c in range(lo, hi):
                px, py = x + (c - lo) * cs, y + (r - lo) * cs
                if (r, c) in water:
                    col = wcol(water[(r, c)])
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
        wins = sum(1 for c in table if best_field(table[c]) == k)
        fm = field_moisture(k)
        avg = sum(table[c][k]["yield_pct"] for c in table) / len(table)
        avg_vs = sum(vs(c, k) for c in table) / len(table)
        d.text((x, y0 + 32 + 14 * cs + 12), f"one crop: {avg_vs:.2f}x vanilla", fill=MUTED, font=font(15))
        sub_txt = f"{fm[0]}-{fm[1]}% moist" + (f", best for {wins}" if wins else "")
        d.text((x, y0 + 32 + 14 * cs + 30), sub_txt, fill=ACCENT if k == top else MUTED, font=font(15))

    # Four-quadrant rotation
    qx = x0 + 4 * 232
    d.text((qx, y0), "Rotate every harvest", fill=ACCENT, font=font(17, True))
    qcol = {"A": (196, 160, 70), "B": (110, 150, 80), "C": (150, 90, 130), "D": (90, 130, 160)}
    for j, shift in enumerate((0, 1)):
        g = quadrant_grid(list("ABCD"), shift)
        gx, gy = qx + j * 130, y0 + 32 + 2 * cs
        wmap = {(r, c): dy for r, c, dy in LAYOUTS["drained"]["water"]}
        for r in range(-1, N + 1):
            for c in range(N):
                if (r, c) in wmap:
                    col = wcol(wmap[(r, c)])
                elif 0 <= r < N:
                    col = qcol[g[r, c]]
                else:
                    continue
                d.rectangle([gx + c * cs, gy + r * cs, gx + c * cs + cs - 1, gy + r * cs + cs - 1], fill=col)
        d.text((gx, gy + (N + 1) * cs + 4), f"season {j + 1}", fill=MUTED, font=font(14))
    m = mixed.get("temperate", {}).get("best", {}).get("drained")
    if m:
        d.text((qx, y0 + 32 + 14 * cs + 12), f"temperate: {m['rotated'] / m['vanilla']:.2f}x vanilla", fill=ACCENT, font=font(15))
        d.text((qx, y0 + 32 + 14 * cs + 30), f"never moved: {m['unrotated'] / m['vanilla']:.2f}x", fill=MUTED, font=font(15))

    # legend
    ly = 370
    for j, (label, col) in enumerate([("water, level", LEVEL), ("1 below", SUNK), ("2 below", DEEP), ("90% moist", shade(0.9)),
                                      ("75%", shade(0.75)), ("50%", shade(0.5)), ("rain only", shade(0))]):
        d.rectangle([40 + j * 170, ly, 58 + j * 170, ly + 18], fill=col)
        d.text((66 + j * 170, ly), label, fill=MUTED, font=font(16))

    # best-layout table
    ty = 410
    d.text((40, ty), f"Best even field per crop, grown alone for {SEASONS} seasons (harvest vs vanilla)", fill=PAPER, font=font(20, True))
    items = list(CROPS.items())
    half = (len(items) + 1) // 2
    for i, (crop, clim) in enumerate(items):
        col_x = 40 + (i // half) * 620
        row_y = ty + 36 + (i % half) * 34
        lay = best_field(table[crop])
        d.text((col_x, row_y), crop.capitalize(), fill=PAPER, font=font(17, True))
        d.text((col_x + 130, row_y), LAYOUTS[lay]["name"], fill=ACCENT, font=font(16))
        d.text((col_x + 390, row_y), f"{vs(crop, lay):.2f}x  (rain only {vs(crop, 'rain'):.2f}x)", fill=MUTED, font=font(16))
    os.makedirs(os.path.join(ROOT, "docs", "moddb"), exist_ok=True)
    img.save(os.path.join(ROOT, "docs", "moddb", "irrigation-1280.png"))


if __name__ == "__main__":
    main()
