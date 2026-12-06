# Blight & Blossom config

The config file is `VintagestoryData/ModConfig/blightblossom.json`. The game creates it the first time you start a world with the mod, already filled in with every setting and its default value.

- **Editing:** open it in any text editor, change a number, save, then restart the game (or the server). Changes are not picked up while a world is running.
- **Resetting:** delete the whole file to go back to defaults. To reset one disease or one strain, delete just its entry under `Pathogens` or `StrainTypes`; it comes back with default values next start.
- **Mistakes:** if the file has a typo the game can't read, the mod logs an error, uses defaults for that session and leaves your file alone so you can fix it.
- **Multiplayer:** the server's file decides the rules. Players' own files only matter for the `Visuals` section, which is each player's choice.
- **Mod updates:** new settings are added to your file automatically with their default values. Your changes are kept.

> The in-game handbook shows the mod's default numbers. If you change rarity, seed counts or fatigue, the handbook page won't reflect it.

Values written as 0–1 are fractions: `0.25` means 25%.

---

## Quick recipes

| I want… | Change |
| --- | --- |
| Fewer diseases overall | `Disease.RateMultiplier` to `0.5` |
| No diseases at all, just lime/pH | `Disease.RateMultiplier` to `0` |
| Diseases that never kill crops | `Disease.LethalDiseases` to `false` |
| Disease never costs produce (cosmetic only) | `Disease.LethalDiseases` `false` and `Disease.YieldLossMultiplier` `0` |
| Soil that clears in half the time | `Soil.PersistenceMultiplier` to `0.5` |
| Turn off one disease | `Pathogens.<code>.Enabled` to `false`, e.g. `Pathogens.whiterot.Enabled` |
| Strains twice as common | `Strains.ChanceMultiplier` to `2` |
| Bountiful even rarer | `StrainTypes.bountiful.Odds` to `3000` |
| Strains that never wear out | `Strains.FatigueEnabled` to `false` |
| Strains that always breed true, even beside plain plants | `Strains.CrossPollination` to `false` |
| No "new disease spotted" messages | `Visuals.DiscoveryMessages` to `false` |
| Accept another mod's lime item | add its code to `Lime.Items`, e.g. `"othermod:chalk-*"` |
| A modded crop isn't getting diseases | add it under `Crops.ExtraFamilyPatterns` (see [MODDED_CROPS.md](MODDED_CROPS.md)) |
| Waterlogging only from standing water, not long rain | `Disease.WaterloggedAfterDays` to `6` |
| No waterlogging at all | `Disease.WaterloggedAbove` to `1.1` |
| No harvest bonuses (disease only takes away) | `Growing.MaxHarvestBonus` to `0` |
| No soil fatigue (the same crop forever costs nothing but disease) | `Growing.FatigueStep` to `0` |
| Region doesn't matter beyond vanilla's heat and cold | `Growing.ClimateBonus` and `Growing.ClimatePenalty` to `0` |
| Any order of crops is as good as another | `Growing.OrderMultiplier` to `0` |
| Legumes don't fertilise the soil (vanilla) | `Growing.NutrientReturnMultiplier` to `0` |
| Vanilla growth speed (wetter is always faster) | `Growing.IdealMoistureGrowth` to `false` |
| Vanilla water (any water block wets a 7x7 square on its level) | `Irrigation.RealisticWater` to `false` |
| Water that seeps through stone and brick walls too | `Irrigation.WallsBlockWater` to `false` |
| Water that reaches less far (narrower even fields, the 0.2.0 feel) | `Irrigation.Reach` to `0.85`, `Irrigation.Strength` to `3` and `Irrigation.MaxDistance` to `4` |
| Less visual noise | `Visuals.ParticleAmount` to `0.5`, or `Visuals.Particles` to `false` |

---

## Disease

Global rules for how diseases start, spread and do damage.

| Setting | Default | What it does |
| --- | --- | --- |
| `RateMultiplier` | 1 | Multiplies every infection chance. 0 = no new infections, 2 = twice as many. |
| `ProgressionMultiplier` | 1 | Multiplies how fast infected plants get worse. |
| `LethalDiseases` | true | If false, deadly diseases stop at 99% and only cut the harvest. |
| `YieldLossMultiplier` | 1 | Multiplies the produce lost to yield-reducing diseases. 0 = they never cost produce. |
| `LethalHarvestYieldLoss` | 0.8 | Produce lost (at 100% severity) if you harvest a plant with a deadly disease before it dies. |
| `MaxInfectionChance` | 0.95 | Highest chance a plant can catch a disease in one growth stage, however bad things are. |
| `StartingSeverity` | 0.05 | How sick a plant is the moment it catches something. |
| `MinProgressionInBadWeather` | 0.3 | Even in weather the disease dislikes, an infected plant still worsens at this fraction of normal speed. |
| `TemperatureFadeDegrees` | 5 | How many °C outside a disease's temperature range it fades out over (soft edges instead of a hard cut-off). |
| `WaterloggedAbove` | 0.8 | Farmland moisture above which soil is saturated. |
| `WaterloggedAfterDays` | 3 | In-game days soil has to stay saturated without a break before it counts as waterlogged (boosts clubroot, white mold and Phytophthora root rot). A drier reading resets the count. 0 = straight away. |
| `HighNitrogenAbove` | 75 | Farmland nitrogen (0–100) above which growth counts as lush (boosts rice blast). |
| `NeighbourSpreadMultiplier` | 1 | Multiplies how strongly sick neighbours spread disease. 0 = no plant-to-plant spread. |
| `NeighbourMinSeverity` | 0.1 | Neighbours less sick than this don't spread anything. |
| `SymptomsShowAt` | 0.25 | Severity where symptoms appear (info panel, crop textures, particles). Below this an infection is hidden. |
| `HeavyAt` | 0.5 | Severity counted as Heavy. |
| `DyingAt` | 0.85 | Severity counted as Dying. |

## Soil

How disease lingers in the ground.

| Setting | Default | What it does |
| --- | --- | --- |
| `PersistenceMultiplier` | 1 | Multiplies every disease's soil half-life. 0.5 = soil clears twice as fast. |
| `InfectionMultiplier` | 1 | Multiplies how much infected soil adds to the chance of catching a disease. |
| `DepositMultiplier` | 1 | Multiplies how much disease a sick plant leaves in the soil when it dies or is harvested. |
| `SpillMultiplier` | 1 | Multiplies how much of that also spills into the four neighbouring farmland blocks. |
| `ClearBelow` | 0.002 | Soil disease below this level is wiped completely. |
| `ShowInInfoAbove` | 0.02 | Soil disease below this level isn't listed in the info panel. |

## Lime

Crushed lime raises soil pH, which suppresses some diseases (clubroot, Fusarium wilt) and makes others worse (take-all, pineapple heart rot).

| Setting | Default | What it does |
| --- | --- | --- |
| `Items` | `["game:lime"]` | Item codes that count as lime. Wildcards allowed. An empty list turns liming off. |
| `DefaultSoilPh` | 6.3 | pH of farmland that's never been limed. |
| `PhPerUse` | 0.5 | pH added per lime. |
| `MaxPh` | 8.0 | Lime can't raise pH above this. |
| `PhDriftPerYear` | 0.5 | pH lost each in-game year as lime washes out (never below `DefaultSoilPh`). |
| `OverLimePh` | 7.5 | Above this pH, phosphorus-feeding crops grow slower. |
| `OverLimeGrowthPenalty` | 0.2 | Chance per growth stage that a phosphorus crop on over-limed soil skips growing. 0 = no penalty. |

## Strains

Rules for rare seed strains found on wild crops. The strain types themselves are under `StrainTypes`.

| Setting | Default | What it does |
| --- | --- | --- |
| `Enabled` | true | Wild crops can carry strains at all. |
| `ChanceMultiplier` | 1 | Multiplies how common every strain is. 2 = twice as common. |
| `FoundMessage` | true | Tell the player in chat when they find a strain. |
| `PatchSize` | 8 | Wild patch size in blocks. Every wild crop of one type inside a square this size shares a strain. Changing it reshuffles where strains are. |
| `SeedsPerHarvest` | 2 | Strain seeds from a healthy, fully grown strain plant. |
| `ExtraSeedChance` | 0.5 | Chance of one more strain seed on top. |
| `CrossPollination` | true | Cross-pollinating crops (rye, maize, brassicas, cucurbits, sunflower, onions, carrots, beets...) can lose their strain if plain plants of the same crop grow nearby: the chance is the share of plain plants around it. Self-pollinating crops always breed true. The crop list is `outcrossing` in `config/strains.json`. |
| `CrossPollinationRadius` | 3 | Blocks around a strain plant that count as its pollen neighbours. |
| `FatigueEnabled` | true | Overplanted strains stop protecting for a while. Only strains with `Fatigues` true (Resistant, Heirloom). |
| `FatiguePlantsPerArea` | 64 | Plants of one strain allowed in an area before the local disease can adapt. |
| `FatigueAreaChunks` | 3 | Area size, in chunks (32 blocks) per side. 3 = 96×96 blocks. |
| `FatigueChancePerHarvest` | 0.1 | Once over the limit, chance per harvest that the disease adapts. |
| `FatigueYears` | 2 | In-game years the strain stops protecting in that area. |

## Irrigation

How water in the ground keeps farmland moist. Replaces vanilla's rule, where any still water block on the same level wets everything within 3 blocks (diagonals included) the same, whatever its size or height.

Every water block within `MaxDistance` adds `Strength` x e^(-distance / `Reach`), using real distance. The total turns into moisture as `1 - e^(-total)`, capped by how high the water sits. So water adds up: a long channel waters a wide strip, a single block only a little. Soil water moves sideways over metres, so with the defaults a field between two long channels 10 blocks apart sits at one even moisture, set by how deep the water is: about 90% with the water level with the soil (a paddy), 64-66% a block below (a moist field, near field capacity) and 44-46% two below (a drained field, topped up by rain). One channel on its own gives 65% beside it, 60% four blocks away and 45% eight away. A single block level with the soil gives 27% beside it. See [IRRIGATION.md](IRRIGATION.md) for which field suits which crops.

| Setting | Default | What it does |
| --- | --- | --- |
| `RealisticWater` | true | Use this water model. false = vanilla. |
| `Strength` | 0.4 | How much each water block adds. |
| `Reach` | 5 | How quickly a water block's effect fades, in blocks. Higher reaches further. |
| `MaxDistance` | 8 | Furthest a water block can wet farmland, in blocks. |
| `MaxRaised` | 1.0 | Highest moisture from water above the farmland (a raised pond or canal). |
| `MaxLevel` | 0.95 | Highest moisture from water level with the farmland: the water table is in the root zone, so it can waterlog. |
| `MaxSunken` | 0.68 | Highest moisture from water one block below: moist but drained. |
| `MaxDeep` | 0.47 | Highest moisture from water two blocks below: capillary rise only. |
| `WallsBlockWater` | true | Watertight blocks hold ground water back: a water block whose straight path to the farmland, at the water's own level, crosses a full block of built masonry (cobble, stone bricks, polished rock, brick, fired clay, metal, glass) doesn't count. One block of wall is enough; natural rock and ore, soil, gravel, sand, wood and plants let water through. false = water seeps through anything, as in 0.2.2. |
| `RecheckHours` | 3 | In-game hours between rescans of the water around a farmland block, on average: each block waits a random 50-150% of it, so a farm's blocks don't all rescan at once. New or drained water nearby takes about this long to show, as a real water table takes hours to respond. Raise it if big farms cause lag: each rescan reads every block within `MaxDistance`. |
| `SubsoilDrainage` | true | What's under the farmland decides how fast water above field capacity drains away (see below). false = every field drains like soil, as vanilla. |
| `FieldCapacity` | 0.7 | Moisture the soil holds against drainage. Only water above this, and above the ground-water floor, drains faster or slower. |
| `FreeDrainingRate` | 2.5 | How fast excess water leaves free-draining farmland, as a multiple of vanilla drying. 2.5 takes soaked soil to field capacity in about half a day. |
| `PoorlyDrainedRate` | 0.5 | How fast excess water leaves farmland straight on a watertight block, as a multiple of vanilla drying. 0.5 = half speed. |

Ground water seeps through soil but not through masonry (`WallsBlockWater`). A stone or brick retaining wall holds a raised pond in, so the field below it stays dry; a channel lined with brick or fired clay keeps its water to itself; an earth bank lets it through. Natural rock doesn't count: most fields sit on it a block or two down, out of sight, so a sunken ditch next to a field on a rock base still waters it. The block directly under the farmland is never looked at. Only the line at the water's own level is checked, so a cobble path laid over the soil beside a sunken ditch doesn't cut the field off. The check reads at most each block in the scan area once per rescan.

Only fresh water counts. Frozen water doesn't. Salt water still harms crops as in vanilla.

### Subsoil drainage

The block directly under the farmland, and the one under that, decide how fast rain above field capacity drains away:

| Under the farmland | Drainage | Water above field capacity |
| --- | --- | --- |
| Gravel or sand, with soil, more gravel or sand, or air below it | Free-draining | Leaves at `FreeDrainingRate` x vanilla: soaked soil is back to 70% in about 12 hours, so rain alone almost never waterlogs it |
| Soil (the default), or gravel on rock with no outlet | Normal | Vanilla drying, about 25% a day |
| Stone, ore, bricks, ceramic, metal, glass, ice or raw clay, directly under | Poorly drained | Leaves at `PoorlyDrainedRate` x vanilla: a wet spell waterlogs sooner |

Below field capacity every field dries the same. Drainage never takes soil below the ground-water floor: gravel under a field beside a level channel still waterlogs. The class is rescanned with the water, every `RecheckHours` or so.

## Growing

How well-kept crops grow and yield. With the defaults, a field that's watered right and rotated out-yields vanilla, and a neglected one doesn't (see [IRRIGATION.md](IRRIGATION.md)).

Each crop has an ideal moisture band, set per family (and for a few crops, such as rice) under `idealMoisture` in `config/families.json`.

| Setting | Default | What it does |
| --- | --- | --- |
| `IdealMoistureGrowth` | true | Crops grow at full speed inside their band, slower when too dry or waterlogged. Replaces vanilla's curve, where wetter is always faster. false = vanilla. |
| `DroughtSlowdown` | 0.2 | Growth lost per 10 points of moisture below the band (0.2 = 20% slower). |
| `WaterloggedGrowth` | 0.5 | Growth speed while waterlogged, for crops whose band stops short of saturation (everything but rice). Brief soaking after rain does no harm. |
| `MinGrowth` | 0.25 | Slowest a crop grows from too much or too little water. Below 10% moisture vanilla still stops growth. |
| `IdealMoistureBonus` | 0 | Extra produce for a plant that spent every growth stage in its band. 0: being in the band is the norm. |
| `OutOfBandYieldLoss` | 0.2 | Produce lost by a plant that spent every growth stage outside its band. Half the time, half the loss. |
| `RotationBonus` | 0.1 | Extra produce for a crop that follows a different family on that farmland. Halves each time the same family is grown again. |
| `AfterLegumeBonus` | 0 | Further bonus when the previous family was legumes. 0: the crop order below covers legumes. |
| `OrderMultiplier` | 1 | Multiplies the crop order: `after` per family in `families.json`, the extra (or lost) produce for a crop that follows a given family. A legume before a grain, brassica, squash, pepper or cassava is +15%; a grain before roots, onions, flax or sunflower +10%; sunflower after legumes, or beans after onions, -10%. 0 = any order is as good. |
| `FatigueStep` | 0.05 | Soil fatigue: produce lost per earlier crop of the same family in a row on that farmland (the second -5%, the third -10%...). A crop of another family resets it. |
| `FatigueMax` | 0.3 | Most soil fatigue can cost. |
| `ClimateBonus` | 0.15 | Region: extra produce for a crop whose growth stages all fell in its ideal air temperature (`idealTemp` per family, and for some crops, in `families.json`). |
| `ClimatePenalty` | 0.25 | Produce lost by a crop whose stages all fell far outside its ideal temperature. |
| `ClimateFade` | 4 | Degrees outside the ideal temperature at which a stage stops counting for the crop; at twice this it counts fully against. |
| `MaxHarvestBonus` | 0.5 | Most all of the above can add together (0.5 = +50%). |
| `MaxHarvestLoss` | 0.6 | Most all of the above can take away together (disease losses come on top). |
| `NutrientReturnMultiplier` | 1 | Multiplies the nutrients a ripe harvest leaves in the soil: `nutrientReturn` per family in `families.json`. Legumes (soybean, peanut, licorice, modded beans and peas) leave 15 nitrogen, as their root nodules fix it from the air. It goes into the soil's slow-release pool like fertiliser and seeps in over about a month. 0 = off (vanilla legumes add nothing). |

Bonuses add to produce, never seeds, and stack with strain yield. The info panel shows a crop's band, whether it's in it, and the bonus earned so far.

## Visuals

Client side: each player chooses these for themselves, even on a server.

| Setting | Default | What it does |
| --- | --- | --- |
| `Particles` | true | Sick crops with a leaf disease give off disease-coloured spores, and cassava with mosaic virus has whiteflies. Root and soil diseases give off nothing. |
| `ParticleAmount` | 1 | Multiplies how many particles. 0.5 = half. |
| `ParticleRange` | 48 | Only crops within this many blocks give off particles. |
| `ParticleIntervalMs` | 300 | Milliseconds between particle updates. Higher is lighter on the CPU. |
| `SymptomTextures` | true | Sick crops change colour and show their disease's symptoms. Off = they look healthy (use the info panel). |
| `DiscoveryMessages` | true | The first time you see each disease, a chat message names it, with a link to its handbook page. Once per disease per player; the server remembers. `/blight discoveries` resets your list. |
| `DiscoveryRange` | 12 | Blocks from you within which a sick crop (symptoms showing) counts as seen. |

## Crops

Which crops get diseases. Vanilla crops and the crops from Long-term food are covered already.

| Setting | Default | What it does |
| --- | --- | --- |
| `ExtraFamilyPatterns` | `{}` | Add crop name patterns to a family, e.g. `{ "nightshades": ["*eggplant*"] }`. Family codes: grasses, brassicas, umbellifers, alliums, legumes, cucurbits, nightshades, asters, flax, amaranths, spurges, bromeliads. |
| `ExtraExcludedCrops` | `[]` | Crop name patterns that never get diseases, e.g. `["*mint*"]`. |

Start a world and type `/blight crops` to see which family every crop landed in. The server log lists it too while `LogCropAssignments` is `true`.

---

## Pathogens

One entry per disease, filled in with the mod's values. The disease codes are listed in [PATHOGENS.md](PATHOGENS.md). Chances are per growth stage. A crop has about 6–9 growth stages.

| Setting | What it does |
| --- | --- |
| `Enabled` | false turns this disease off completely. |
| `Hosts` | Which crops it attacks and how badly: `"family:brassicas": 1` for a whole family, or a crop pattern like `"potato": 1.3`. Crop patterns override the family. 0 = immune. To remove a host, set it to 0 (deleting the line brings the default back). |
| `Effect` | `"Lethal"` (kills the crop at 100%) or `"Yield"` (only cuts the harvest). |
| `MaxYieldLoss` | For Yield diseases: share of produce lost at 100% severity. |
| `BaseChance` | Chance a healthy host catches it with no sick neighbours or infected soil. |
| `Progression` | Severity gained per growth stage once infected (before weather and susceptibility). |
| `NeighbourRadius` | How far, in blocks, sick neighbours can pass it on. 0 = no plant-to-plant spread. |
| `NeighbourWeight` | How much each sick neighbour adds to the chance (scaled by its severity and distance). |
| `SoilBorne` | Whether it stays in the soil after the plant is gone. |
| `SoilWeight` | How much infected soil adds to the chance. |
| `SoilHalfLifeMonths` | In-game months for soil disease to halve. |
| `SoilDeposit` | Soil disease left by a plant at 100% severity. |
| `SpillToNeighbours` | Share of that which also goes into the four neighbouring blocks. |
| `HostSpecific` | true = sick neighbours only pass it to the same crop (rusts are specialised: wheat rust doesn't infect maize). Soil and background infection are unaffected. |
| `WaterloggedMul` | Chance multiplier on waterlogged soil. Below 1 means flooding helps (rice blast). |
| `FloodHalfLifeMonths` | Half-life (months) of this disease in the soil while the farmland is waterlogged, if shorter than `SoilHalfLifeMonths`: flooding a fallow field drowns it. 0 = flooding doesn't help. White rot 1, Fusarium wilt 2. |
| `Bait` | `Items` (item codes, wildcards allowed) and `Kill` (0-1): right-click empty farmland with one of the items and `Kill` of this disease in the soil dies, less when the soil's temperature or moisture suit it poorly. White rot: onion, garlic, leek, shallot, 0.6. `Kill` 0 turns it off. |
| `HighNitrogenMul` | Chance multiplier on very rich (high-nitrogen) soil. |
| `Trigger` | The weather window: `TempMin` and `TempMax` (°C), `MoistureMin` and `MoistureMax` (0–1), `MaxStage` (only the first N growth stages, 0 = all). `MoistureSource` says which moisture: `"soil"` (farmland moisture, for root and stem diseases) or `"air"` (damp weather: the region's yearly rainfall plus rain in the last two days, for leaf diseases; watering doesn't change it). |
| `Ph` | Lime effects: at or above `SuppressAbove`, the chance is multiplied by `InfectionMul`. At or above `WorsenAbove`, it's multiplied by `WorsenMul` (lime making a disease worse). At or above `FastDecayAbove`, soil disease clears `DecayMul` times faster (no disease uses this by default). 99 = no effect. |

Example: make late blight less punishing and stop it attacking tomatoes.

```json
"lateblight": {
  "Enabled": true,
  "Hosts": { "potato": 1.0, "tomato": 0 },
  "MaxYieldLoss": 0.4,
  ...
}
```

## StrainTypes

One entry per strain type: resistant, hardy, bountiful, heirloom.

| Setting | What it does |
| --- | --- |
| `Enabled` | false means this strain is never found. Seeds players already have keep working. |
| `Odds` | 1 in this many wild patches carry it (before `Strains.ChanceMultiplier`). |
| `HasNamedDisease` | true for strains that resist one particular disease, picked to suit the local climate. |
| `NamedDiseaseMul` | Infection chance multiplier for that disease. 0.15 = 85% less likely. For strains without a named disease, this applies to every disease. |
| `OtherDiseaseMul` | For strains with a named disease: multiplier for every other disease. |
| `YieldMul` | Produce multiplier. 1.25 = 25% more. |
| `Fatigues` | Whether strain fatigue applies. true for single-gene resistance (Resistant, Heirloom), which diseases evolve around; false for Hardy's broad resistance, which lasts. |

---

## Other

| Setting | Default | What it does |
| --- | --- | --- |
| `LogCropAssignments` | true | Write which crops landed in which family to the server log at startup. |
| `ConfigVersion` | 4 | Used by the mod to update older files. Don't change it. |

---

*Blight & Blossom is made with AI. See [Made with AI](../README.md#made-with-ai).*
