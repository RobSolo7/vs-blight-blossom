# Changelog

## 0.1.0 - unreleased

First playable build (design Phase 1, plus weather-driven airborne diseases).

- 13 diseases across 12 crop families, data-driven in `config/pathogens.json`.
- Infection from soil inoculum, sick neighbours and a small base chance, gated by temperature, moisture, waterlogging and nitrogen.
- Lethal diseases turn crops into vanilla dead crops; yield diseases cut produce (never seeds).
- Soil inoculum decays by half-life; infected plants seed the soil and adjacent farmland when they die or are harvested.
- Farmland pH and crushed lime (vanilla `game:lime`): suppresses clubroot and Fusarium wilt, speeds clubroot decay, washes out over years, over-liming slows P crops.
- Modded crops matched to families by wildcard name (Long-term food corn, potato, sugar beet, sugar cane covered).
- Disease and soil lines in the block info panel.
- Visible symptoms: six disease looks (wilt, dusting, blight, rust, mosaic, dieback) drawn into crop textures, growing from Light to Dying, plus spores in the disease's colour. Textures are made on demand from the loaded textures (works with theme packs). Both can be switched off in the config.
- Seed strains: about 1 in 105 wild crop patches carries Resistant (1 in 150), Hardy (1 in 500), Bountiful (1 in 1,500) or Heirloom (1 in 5,000) seed. Not sold by traders. Healthy, fully grown strain plants drop 2-3 strain seeds; plants that got badly sick drop plain seed. Strain fatigue wears a strain out locally if planted too widely. Seed names and tooltips show the strain; the info panel shows it on planted crops.
- Waterlogging: farmland above 80% moisture for 3 unbroken in-game days counts as waterlogged (a single storm doesn't). Shown in the info panel as Saturated, then Waterlogged. Works with any irrigation, including Primitive Survival's irrigation vessels and furrows.
- Handbook category with start-here guide, how disease spreads, wet soil and waterlogging (with farm layout advice and Primitive Survival irrigation), rotation chart, family list and a page per disease (generated).
- The handbook is also published as the GitHub wiki, regenerated automatically on every push to `main` (`tools/gen_wiki.py`).
- `/blight` admin commands for testing, including strain tagging and a rarity scan.
- Full config file (`ModConfig/blightblossom.json`) in sections: Disease, Soil, Lime, Strains, Visuals and Crops, plus an entry for every disease (on/off, hosts, deadly or yield, chances, spread, soil, weather window, lime effects) and every strain type (on/off, odds, protection, yield). Entries fill in from the mod's defaults; new settings are added on update without losing changes. Every setting is explained in `docs/CONFIG.md`, with a full example in `docs/example-config.json`.
- In multiplayer the server's settings are sent to players, so tooltips, symptom stages and lime match the server; each player keeps their own Visuals settings.
