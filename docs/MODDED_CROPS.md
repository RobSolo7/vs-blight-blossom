# Modded crops

How crops from other mods are picked up, and which popular mods add crops (checked on Vintage Story 1.22.7).

## How matching works

At startup every block with `cropProps` (vanilla or modded) gets a **type name**:

1. its `type` variant if it has one (`pemmican:crop-corn-5` → `corn`), otherwise
2. its code path with the `crop-` prefix and trailing stage number removed (`crop-tomato-staked-3` → `tomato-staked`).

The type name and the full block code are matched against the wildcard patterns in `config/families.json`, first match wins. Anything that matches no family, or matches `exclude`, gets no diseases.

To add a crop the patterns miss, use `Crops.ExtraFamilyPatterns` in `ModConfig/blightblossom.json`. Run `/blight crops` in game, or check the server log at startup, to see every assignment.

## Vanilla crops (1.22)

| Family | Crops |
| --- | --- |
| Grasses | spelt, rye, rice |
| Brassicas | cabbage, turnip |
| Umbellifers | carrot, parsnip, fennel |
| Alliums | onion |
| Legumes | soybean, peanut, licorice |
| Cucurbits | pumpkin |
| Asters | sunflower |
| Flax | flax |
| Amaranths | amaranth |
| Spurges | cassava |
| Bromeliads | pineapple |

There is no farmable bell pepper in 1.22.

## Crops from other mods

**Long-term food** (`pemmican`, v0.7.3) adds farmland crops, all covered below. These food and farming mods add no farmland crops, so there's nothing to match: Primitive Survival, Ecosystem Flora, Fablewood Foods, Material Needs, Steep and Brew, Expanded Matter, Alchemy, Canned Goods, Natural Fertilizer, Terra Prety, Sheyder, From Golden Combs, Cellarworks, AstraTerra, Scarecrow, Stone Bake Oven.

Primitive Survival's irrigation vessels and furrows do change farmland moisture, and work with waterlogging: see the *Wet soil and waterlogging* handbook page.

| Crop | Block | Family | Diseases |
| --- | --- | --- | --- |
| Corn | `pemmican:crop-corn-*` | Grasses | Grain rust, take-all (low), damping-off |
| Potato | `pemmican:crop-potato-*` | Nightshades | Late blight, white mold, Phytophthora (low), damping-off |
| Sugar beet | `pemmican:crop-sugarbeet-*` | Amaranths | Damping-off |
| Sugar cane | `pemmican:crop-sugarcane-*` | Grasses | Grain rust (low), take-all (low), damping-off |
| Aloe | `pemmican:crop-aloe-*` | excluded | none (medicinal plant) |
| Heal bulb | `pemmican:crop-healbulb-*` | excluded | none (fictional medicinal plant) |

## Common modded crop names already covered

Wheat, barley, oats, millet, sorghum, maize; kale, broccoli, cauliflower, radish, mustard; celery, dill, coriander, parsley; garlic, leek, shallot, chives; beans, peas, chickpeas, lentils; squash, zucchini, cucumber, melons, gourds; potato, tomato, peppers, chili, eggplant, tobacco; lettuce, artichoke; beet, chard, spinach, quinoa.

Explicitly excluded because a pattern would misfile them: sweet potato, peppermint, coffee and cocoa beans, vanilla.

---

*Blight & Blossom is made with AI. See [Made with AI](../README.md#made-with-ai).*
