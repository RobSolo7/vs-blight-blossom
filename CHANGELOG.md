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
- Handbook category with start-here guide, rotation chart, family list and a page per disease (generated).
- `/blight` admin commands for testing, including strain tagging and a rarity scan.
- Config file for rates, lethality, persistence, extra crop patterns and lime items.
