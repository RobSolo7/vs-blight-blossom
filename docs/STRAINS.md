# Seed strains

Rare wild crop patches carry better seed. Strains are only found by exploring: traders never sell them.

| Strain | Odds per wild patch | Effect |
| --- | --- | --- |
| Resistant | 1 in 150 | 85% less likely to catch one named disease |
| Hardy | 1 in 500 | 40% less likely to catch any disease; 10% less produce |
| Bountiful | 1 in 1,500 | 25% more produce; no protection |
| Heirloom | 1 in 5,000 | 85% less of one named disease, 40% less of all others; 10% more produce |
| Any strain | about 1 in 105 | |

`Strains.ChanceMultiplier` in the mod config scales every chance, and each strain's odds and effects can be changed under `StrainTypes`. See [CONFIG.md](CONFIG.md).

## How it works

- **Wild patches.** When a wild crop (one not on farmland) is broken, the mod works out its patch's strain from the world seed, an 8x8-block cell and the crop type. The same patch always gives the same strain, and breaking and replanting can't reroll it. Seed drops are tagged; the player gets a chat message the first time per patch.
- **Named disease.** Resistant and Heirloom are tied to one disease the crop can catch. It's picked with a bias toward diseases the local world-gen climate suits. If the crop has nothing to resist, the patch gives Hardy instead.
- **Seeds.** The strain lives in the seed stack's attributes (`blightblossomStrain`, `blightblossomStrainDisease`), so strain seeds don't stack with plain ones. The seed name shows the strain and the tooltip lists its effects.
- **Planting.** The farmland remembers the strain of the seed planted in it.
- **Effects.** Infection chance is multiplied by the strain's multiplier; produce (not seeds) by its yield multiplier.
- **Propagation.** A strain plant harvested fully grown drops 2 strain seeds plus a 50% chance of a third (vanilla is about 1.2). Disease doesn't change a plant's genes, so a sick strain plant still breeds true.
- **Cross-pollination.** Crops pollinated by wind or insects (rye, maize, millet, brassicas, cucurbits, sunflower, artichoke, chicory, onions, leeks, carrots and their relatives, beets, chard, spinach: the `outcrossing` list in `strains.json`) take pollen from their neighbours. When one is harvested, the mod counts plants of the same crop within 3 blocks: if *n* are plain (or another strain) and *s* share its strain, its seed comes out plain with chance *n* / (*n* + *s* + 1). Grow outcrossing strains in a block of their own. Self-pollinating crops (spelt, rice, flax, soybean, peanut, bell pepper, amaranth) and crops grown from cuttings (cassava, pineapple) always breed true. This is the real reason seed savers isolate cabbages and squash but not beans.
- **Strain fatigue.** Only for strains whose protection rests on one gene (Resistant, Heirloom: `Fatigues` true). Pathogens evolve around single-gene resistance quickly; broad, many-gene resistance like Hardy's lasts. When a strain plant is harvested and more than 64 plants of the same crop and strain grow in its area (3x3 chunks), there's a 10% chance the local disease adapts: that strain loses its protection in that area for 2 in-game years. The info panel shows "worn out here". Fatigue is saved with the world.
- **Handbook.** The Seed strains page is generated from `strains.json` and the config defaults, so it shows default numbers.

## Settings

Players change strains in the mod config (full list in [CONFIG.md](CONFIG.md)):

| Config | Fields |
| --- | --- |
| `StrainTypes.<strain>` | `Enabled`, `Odds`, `HasNamedDisease`, `NamedDiseaseMul`, `OtherDiseaseMul`, `YieldMul`, `Fatigues` |
| `Strains` | `Enabled`, `ChanceMultiplier`, `FoundMessage`, `PatchSize`, `SeedsPerHarvest`, `ExtraSeedChance`, `CrossPollination`, `CrossPollinationRadius`, `FatigueEnabled`, `FatiguePlantsPerArea`, `FatigueAreaChunks`, `FatigueChancePerHarvest`, `FatigueYears` |

`resources/assets/blightblossom/config/strains.json` holds the mod's default strain types and each one's colour (used in tooltips, info text and the handbook).

---

*Blight & Blossom is made with AI. See [Made with AI](../README.md#made-with-ai).*
