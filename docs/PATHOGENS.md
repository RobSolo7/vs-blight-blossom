# Pathogen reference

Every disease is defined in `resources/assets/blightblossom/config/pathogens.json`. Other mods can add or change pathogens with a normal JSON patch to that file. Players change any of these numbers per world in the mod config under `Pathogens` (see [CONFIG.md](CONFIG.md)), which takes priority over this file.

## Fields

| Field | Default | Meaning |
| --- | --- | --- |
| `code` | | Unique id. Needs a `pathogen-<code>` lang entry and handbook text |
| `enabled` | true | false switches the disease off |
| `hosts` | | Susceptibility 0-1 by `family:<code>` or crop-name pattern. Crop patterns override the family; 0 = not a host |
| `effect` | `yield` | `lethal` (crop dies at 100%) or `yield` (harvest reduced) |
| `maxYieldLoss` | 0.5 | For `yield`: share of produce lost at 100%. Lethal diseases cut up to 80% if harvested before death |
| `baseChance` | 0.01 | Chance per growth stage of catching it with no outside source |
| `progression` | 0.2 | Severity gained per growth stage once infected (times sqrt(susceptibility) and weather, min 30% weather) |
| `neighbourRadius` | 1 | Blocks it reaches to infect nearby hosts. 3+ reads as airborne in the handbook |
| `neighbourWeight` | 0.15 | Added chance per infected neighbour at 100% severity, divided by distance |
| `hostSpecific` | false | Neighbours only infect the same crop type (rusts are specialised to one grain) |
| `soilBorne` | true | Leaves inoculum in the farmland |
| `soilWeight` | 0.6 | Added chance at 100% soil inoculum |
| `soilHalfLifeMonths` | 3 | Soil inoculum half-life, in in-game months |
| `soilDeposit` | 0.6 | Inoculum added to the soil at 100% severity when the plant dies or is harvested |
| `spillToNeighbours` | 0.25 | Share of that deposit also added to the 4 adjacent farmland blocks |
| `waterloggedMul` | 1 | Chance multiplier when the farmland is waterlogged (above 80% for 3 days). Below 1 = flooding helps |
| `floodHalfLifeMonths` | 0 | Half-life of soil inoculum (months) while the farmland is waterlogged, if shorter than `soilHalfLifeMonths`: flooding a fallow field drowns resting spores. 0 = flooding doesn't help. White rot 1, Fusarium wilt 2 |
| `bait` | none | `{ "items": [...], "kill": 0.6 }`: right-click **empty** farmland with one of these items and that share of the disease in the soil dies (suicide germination: its spores wake for a host that isn't there), scaled by how well the soil's temperature and moisture suit the disease. White rot: onion, garlic, leek, shallot |
| `highNitrogenMul` | 1 | Chance multiplier when farmland nitrogen is above 75% |
| `trigger.tempMin` / `tempMax` | -50 / 60 | Active temperature range (°C), with 5°C soft edges |
| `trigger.moistureMin` / `moistureMax` | 0 / 1 | Moisture window |
| `trigger.moistureSource` | `soil` | `soil`: farmland moisture (root and stem diseases). `air`: damp weather, 0.25 + 0.5 x the region's yearly rainfall + 1.5 x the mean rain of the last two days (leaf diseases). Watering doesn't change air dampness |
| `trigger.maxStage` | 0 | Only infects up to this growth stage (0 = any) |
| `ph.suppressAbove` / `ph.infectionMul` | 99 / 1 | At or above this pH, multiply infection chance |
| `ph.worsenAbove` / `ph.worsenMul` | 99 / 1 | At or above this pH, multiply infection chance (lime making it worse) |
| `ph.fastDecayAbove` / `ph.decayMul` | 99 / 1 | At or above this pH, soil inoculum decays this many times faster (unused by default) |
| `look` | `wilt` | How sick crops look: `wilt`, `dusting`, `blight`, `rust`, `mosaic` or `dieback` |
| `color` | | Colour of the spores sick crops give off |
| `particles` | `none` | What sick crops give off: `spores` (leaf diseases that travel in the air), `insects` (whitefly, for virus vectors) or `none` (root and soil diseases) |

## Infection chance per growth stage

```
chance = (baseChance + soilInoculum * soilWeight + neighbourPressure)
         * susceptibility * weather * Disease.RateMultiplier
         * waterloggedMul (if waterlogged: moisture above 80% for 3 days) * highNitrogenMul (if N > 75%)
         * ph.infectionMul (if pH >= suppressAbove) * ph.worsenMul (if pH >= worsenAbove)
```

capped at 95%. (The 80%, 75% and 95% limits, and multipliers for soil and neighbour spread, are all in the mod config: see [CONFIG.md](CONFIG.md).) `weather` uses the temperature and rain at the time of the growth stage, so a field that grew while you were away is judged on the weather it actually had. A healthy crop rolls once per pathogen it can host, each time it advances a stage. Once infected it carries one disease until it dies or is harvested.

## Current diseases

| Code | Effect | Main hosts | Spread | Soil half-life |
| --- | --- | --- | --- | --- |
| takeall | Yield 50% | Grasses (rye, corn low, oats immune) | Neighbour 1, soil; 1.5x on limed soil | 2 months |
| clubroot | Lethal | Brassicas | Neighbour 1, soil; lime suppresses | 12 months |
| whiterot | Lethal | Alliums | Neighbour 1, soil; bait and flooding clear it | 12 months (1 flooded) |
| fusariumwilt | Lethal | Flax | Neighbour 1, soil; flooding clears it | 12 months (2 flooded) |
| whitemold | Yield 70% | Asters, legumes, umbellifers, brassicas, nightshades, cucurbits (flax, amaranths low) | Neighbour 2, soil | 12 months |
| phytophthora | Lethal | Cucurbits, nightshades, legumes | Neighbour 2, soil | 9 months |
| lateblight | Lethal | Potato, tomato | Air 6, damp weather | none |
| grainrust | Yield 40% | Grasses except rice | Air 5, same crop only, damp weather | none |
| riceblast | Lethal | Rice | Air 4, damp weather, 3x with high N, halved when flooded | none |
| powderymildew | Yield 20% | Cucurbits | Air 3, dry weather | none |
| cassavamosaic | Yield 60% | Cassava | Whitefly 4 | none |
| heartrot | Lethal | Pineapple | Neighbour 1, soil, 90%+ moisture, 2x on limed soil | 3 months |
| dampingoff | Lethal | Seedlings of most families | Soil, cold and soggy | 1 month |

## Symptom looks

![Each look through Light, Heavy and Dying](images/symptoms-by-stage.png)

| Look | Diseases | What you see |
| --- | --- | --- |
| wilt | Clubroot, Fusarium wilt, take-all, damping-off | Bleaches to pale straw, then dull brown |
| dusting | White mold, powdery mildew | Grey-white speckles that spread |
| blight | Late blight, Phytophthora, rice blast, heart rot | Brown blotches with yellow edges that grow and merge |
| rust | Grain rust | Orange flecks, then rust-coloured leaves |
| mosaic | Cassava mosaic | Patchy yellow-green mottling |
| dieback | Onion white rot | Leaf tips yellow, then brown, working down |

Only leaf diseases give off spores (white mold, late blight, grain rust, rice blast, powdery mildew), in the disease's colour. Root and soil diseases give off nothing: the crop's look is the only sign. Cassava mosaic is a virus: you see whiteflies, not spores.

Every crop with each disease it can catch: [symptoms-by-crop.png](images/symptoms-by-crop.png). Regenerate both with `python tools/preview_symptoms.py <game assets dir> [mod assets dirs]`.

---

*Blight & Blossom is made with AI. See [Made with AI](../README.md#made-with-ai).*
