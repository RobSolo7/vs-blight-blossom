# Testing plan

A checklist to run before publishing. Every step says what to do and what you should see. Tick it off, and note anything that differs.

Run everything in a **separate test data folder**, never your main `VintagestoryData`. `tools/test-install.ps1` builds the mod, runs the offline tests, installs into the test folder and writes a `Launch-Test.bat` there.

```
powershell -ExecutionPolicy Bypass -File tools\test-install.ps1 -TestDataPath "$env:APPDATA\VintagestoryData-BlightTest" -CopySave "<an old save>.vcdbs"
```

`-CopySave` copies (never moves) one of your saves into the test folder for the existing-world checks (section 11).

**Handy commands.** `/gamemode creative` and `/gamemode survival`; `/time` to move time on (`/help time` shows the syntax); `/blight info` on a farmland or crop for the full state. Strain seeds aren't in the creative menu (a strain is a tag on ordinary seeds): take plain seeds from the creative menu, hold them and run `/blight strain <resistant|hardy|bountiful|heirloom> [disease]`, e.g. `/blight strain resistant clubroot` on cabbage seeds (`none` removes it). Look at blocks with the info panel (vanilla's "extended debug info" is not needed).

**Where to look.** Logs are in `<test folder>\Logs`: `server-main.log` and `client-main.log`. Search for `blightblossom`, `Exception` and `Harmony`.

---

## 0. Build and offline tests

| # | Do | Expect |
| --- | --- | --- |
| 0.1 | Run `tools/test-install.ps1` | Build succeeds; tests end with **All checks passed**; zip installed into the test `Mods` folder |
| 0.2 | Read the test output, section "Harmony patch targets" | Every patch finds its method, and "all patches apply at runtime" passes. A failure here means a game update renamed something |

## 1. Startup

Create a **new** world (creative, flat, default climate) in the test game.

| # | Do | Expect |
| --- | --- | --- |
| 1.1 | Load the world, open `server-main.log` | `Loaded 13 pathogens; disease tracking added to N crop blocks`, the family list, no exceptions |
| 1.2 | Open `ModConfig\blightblossom.json` | Created, `ConfigVersion` 5, sections Disease, Soil, Lime, Strains, Visuals, Irrigation, Growing, Crops, Pathogens, StrainTypes |
| 1.3 | `/blight crops` | Every vanilla crop in the right family; aloe, healbulb etc. in none |
| 1.4 | Open the handbook, *Crop Diseases* category | Pages: Getting started, Field health, Rotation, Families, Seed strains, Spread, Wet soil, Growing well, Irrigation layouts, Farming: cool and wet / temperate / warm and dry / hot and humid, 13 diseases. Links between pages work, and no markup errors in `client-main.log` |
| 1.4b | *Getting started*: click each climate link, then *Other climates* on a climate page | Each climate page opens; its rotations and crop list match `docs/IRRIGATION.md` |
| 1.5 | No "existing world" warning in chat | (New worlds don't get it) |

## 2. Water model

Build these on flat ground, each at least 10 blocks from the others (water now reaches 8 blocks). Till farmland, leave it **unplanted**, and wait about 5 in-game hours (each block rescans its water every 1.5-4.5 hours), or quit and reload the world to rescan straight away. Read the floor from `/blight info` ("ground water keeps it at N%"), and keep them **roofed** (any solid block 2 above) so rain doesn't interfere.

New farmland starting at or near 100% is vanilla, not a bug: on its first update it takes in the last 4 days of rain if it's open to the sky. That wetness dries off by about 25% a day down to the floor. Build the roof **before** tilling or placing the farmland to avoid it, or skip 4 days with `/time` and the info panel's moisture settles on the floor.

| # | Build | Expect (moisture floor) |
| --- | --- | --- |
| 2.1 | A straight water channel 9 long, **level** with the farmland, farmland rows beside it | Row beside it ~85%, next ~81%, next ~77%, fading slowly to ~47% eight rows out |
| 2.2 | The same, but water **one block lower** than the farmland (dig 2 deep, water in the bottom block only) | ~61% / ~58% / ~55% |
| 2.3 | Water **two blocks lower** | ~42% / ~40% / ~38% |
| 2.4 | A **single** water block level with the farmland | ~27% beside it, ~25% diagonal, ~22% two away |
| 2.5 | Freeze test: in winter (or a cold biome) the channel freezes | Frozen water stops counting; moisture falls toward rain-only |
| 2.6 | Set `Irrigation.RealisticWater` false, restart | Vanilla: 75% / 50% / 25% from any same-level water, diagonals the same |
| 2.7 | Load a chunk edge next to water (farmland on a chunk border) | No errors; moisture correct once both chunks are loaded |
| 2.8 | Even fields: a 10x10 patch of farmland between two straight channels 11 apart (10 rows between them), each running 8 blocks past both ends. Build it three times: water level, one block lower, two blocks lower | Every block within a few points: level ~89-92%, one lower ~64-66%, two lower ~44-46% |

| 2.9 | A pond raised a block above a field, with a one-block **cobble or brick** wall between them (dig down so the wall reaches below the water) | The field ignores the pond's water. The same with a soil or natural rock wall: the field is waterlogged as before. `Irrigation.WallsBlockWater` false: masonry lets it through too |
| 2.10 | Open-sky farmland on **gravel or sand** (dig 2 deep, gravel at the bottom, farmland on top) next to farmland on soil; soak both in a rain storm (`/weather`) | The gravel one is back to ~70% in about half a day and its info panel says *Free-draining*; the soil one takes longer. Farmland straight on stone or clay says *Poorly drained* and stays wet longer |

## 2b. Dikes

| # | Do | Expect |
| --- | --- | --- |
| 2b.1 | Craft: soil above a shovel (1 deep), two soil above a shovel (2 deep) | A dike of that depth, banks in that soil's look; the shovel loses 1 durability |
| 2b.2 | Dig a channel 1 deep (or 2), fill with water, place dikes at soil level along it | Banks reach down to the water. Straight runs, corners, T-junctions and crossroads join up; a dead end closes off; a dike next to an open dug channel opens onto it |
| 2b.3 | Look at the water through the middle with a bucket | The bucket fills; the banks are the hit box |
| 2b.4 | Leave a dike in the sun for a week (`/time`) above 4°C | Grass creeps over the banks; covering a dike kills it back |
| 2b.4b | Break a grassy dike, keeping the button held; then let go and break it again | The grass goes and the bare dike stays, even while holding; the second break takes the dike. A knife on full grown grass drops 1 dry grass. Grass grows back over the following days |
| 2b.5 | Use 3 planks on a straight dike, then break the crossing | Planks laid on top, walkable; breaking gives the planks back and leaves the dike. On a corner: "Planks only go across a straight dike" |
| 2b.6 | Save, update the mod, reload | Placed dikes and crossings are still there (no unknown "?" blocks) |
| 2b.7 | Farmland beside the channel, with and without dikes | Same moisture: dikes are only decoration |

## 3. Waterlogging and growth speed

| # | Do | Expect |
| --- | --- | --- |
| 3.1 | Farmland beside the level channel (2.1), wait 1 day | Info: **Saturated** |
| 3.2 | Wait 3+ days | **Waterlogged** |
| 3.3 | Plant spelt there | Info: "Ideal moisture 40-75%: waterlogged, roots short of air"; vanilla growth speed in the info panel about half of a spelt beside the sunken channel (2.2) |
| 3.4 | Plant rice there | "just right"; full speed (rice tolerates flooding) |
| 3.5 | Plant cabbage on rain-only, unwatered farmland in a dry spell | "too dry, growing slowly" once moisture drops below 55% (brassicas, alliums, nightshades and lettuce need 55%; umbellifers and cucurbits 50%) |
| 3.6 | Set `Growing.IdealMoistureGrowth` false, restart | Growth speed back to vanilla's (wetter = faster) |

## 4. Diseases

Use the sunken-channel plot (2.2). Plant cabbage, spelt, pumpkin, cassava and onion in separate beds.

| # | Do | Expect |
| --- | --- | --- |
| 4.1 | Look at cabbage, `/blight infect clubroot 0.3` | Info "Disease: Clubroot (light)"; crop tinted (wilt look). **No spores** (root disease) |
| 4.2 | `/blight infect lateblight 0.6` on a potato or tomato (modded crop) or `whitemold 0.6` on sunflower | Leaf diseases: coloured spores drift off the crop |
| 4.3 | `/blight infect cassavamosaic 0.6` on cassava | Mosaic look; **tiny white flies**, no spores |
| 4.4 | `/blight grow` repeatedly on the clubroot cabbage | Severity rises each stage; at 100% it becomes a **dead crop**; `/blight info` on that farmland and its 4 neighbours shows clubroot in the soil (neighbours about a quarter of the centre) |
| 4.5 | Plant cabbage on that soil, `/blight grow` a few times | Much more likely to catch clubroot than a clean bed |
| 4.6 | Lime: right-click the infected farmland with crushed lime, twice | pH 6.3 > 6.8 > 7.3; lime used up; clubroot chance drops sharply (try 4.5 again) |
| 4.7 | Two spelt beds on `/blight soil takeall 0.5`, one limed to 7.3; `/blight grow` each plant a few times, then replant and repeat | The limed bed catches take-all noticeably more often (1.5x) |
| 4.8 | Over-lime a phosphorus crop bed to 8.0 | Growth stages sometimes don't happen |
| 4.9 | Grain rust: infect one spelt plant heavily, plant rye 2 blocks away and spelt 2 blocks away; `/blight grow` both many times | Rust spreads to the spelt, not to the rye from that plant (host-specific) |
| 4.10 | `/blight info` in rain vs dry weather | "air dampness" goes up with rain; late blight/rust only start in damp weather |
| 4.11 | `Disease.LethalDiseases` false, restart, grow a sick plant to the end | Stops at 99%, never dies |
| 4.12 | White rot deposit: infect an onion (`/blight infect whiterot 0.6`), `/blight grow` until it dies | `/blight info` on that farmland: about 30% white rot in the soil |
| 4.13 | Bait: `/blight soil whiterot 0.6` on empty farmland in warm, moist soil; right-click it with an onion, then `/blight info` | About half to 60% of the white rot is gone (less when the soil suits it less); one onion used. Repeat and it keeps roughly halving |
| 4.14 | Bait on clean farmland | "Nothing stirs: there is no White rot in this soil to bait out"; onion **not** used |
| 4.15 | Bait on infected farmland that's too cold or too dry (winter, or rain-only soil in a dry spell) | "White rot won't stir now: ..."; onion **not** used |
| 4.16 | Bait with modded garlic, leek or shallot (if installed) | Works the same as onion |
| 4.17 | Flood fallow: `/blight soil whiterot 0.6` on unplanted farmland beside a level channel; wait until it's waterlogged (3+ days) | Info: "Flooded: White rot in this soil is drowning ..." |
| 4.18 | Keep it waterlogged and empty for a month (`/time`) | White rot about halved (1-month half-life). Fusarium wilt the same way halves in about 2 months. A crop on the block, or drained soil, stops it |

## 5. First sightings

| # | Do | Expect |
| --- | --- | --- |
| 5.1 | Infect a crop at 0.3+ (symptoms showing), stand within 12 blocks | One chat message: "New crop disease spotted: ..." with a summary and a handbook link |
| 5.2 | Click the link | The disease's handbook page opens |
| 5.3 | Infect another crop with the same disease | No second message |
| 5.4 | Save, quit, reload | Still no repeat message |
| 5.5 | `/blight discoveries` | Messages come back the next time each disease is seen |

## 6. Growing well: what changes the harvest

Survival mode for drop counts. Sunken channel plot.

| # | Do | Expect |
| --- | --- | --- |
| 6.1 | Plant spelt on fresh farmland in a temperate spot (12-22°C), grow to ripe in its band | Info: "Grown in ideal moisture 100% of the time. Harvest so far: +15%", "The climate here suits it (+15%)"; no rotation line |
| 6.2 | Harvest; compare grain with a vanilla-identical bed (`MaxHarvestBonus` and `MaxHarvestLoss` 0) | About 15% more grain; **seeds not changed** |
| 6.2b | Look at the empty farmland after that harvest, then plant and look again; repeat after a save and reload | "Last crop here: Spelt (Grasses)" each time |
| 6.3 | Replant turnip on that block | Info: "Rotated: follows Grasses"; +10% rotation; climate line by the season's temperature (turnip likes 8-18°C) |
| 6.4 | Harvest, replant turnip again | "Rotation bonus fading: crop 2 of this family in a row" and "Tired soil: crop 2 of this family in a row here (-5%)" |
| 6.5 | Soybean, harvest, then spelt | "Rotated: follows Legumes" and "Good follow-up to Legumes (+15%)" |
| 6.6 | `/blight info` | Band, stages in band, soil history, harvest %, order, fatigue and climate match the info panel |
| 6.6b | Soybean straight after onion | "Poor follow-up to Alliums (-10%)" |
| 6.7 | Bonuses with a strain: Bountiful seed in band | Strain yield and bonus stack |
| 6.8 | Legume nitrogen: note the farmland's nitrogen in the vanilla info panel, harvest a **ripe** soybean | Slow-release nitrogen goes up by about 15 (capped at 150) and is released over the following days. Breaking an unripe soybean adds nothing; replanting and harvesting again adds it again, once per planting |
| 6.9 | Set `Growing.NutrientReturnMultiplier` 0, restart, repeat 6.8 | No nitrogen added |

## 7. Seed strains

| # | Do | Expect |
| --- | --- | --- |
| 7.1 | `/blight strainodds cabbage 20000` | About 1 in 150 Resistant, 500 Hardy, 1500 Bountiful, 5000 Heirloom |
| 7.2 | Set `Strains.ChanceMultiplier` to 50 and restart (about every second wild patch then carries a strain; at 1 it's ~1 in 100). Find a wild patch with `/blight strainhere`, break it. Set it back to 1 afterwards | Seeds named for the strain; chat message once per patch |
| 7.3 | Plant, grow and harvest a strain spelt (self-pollinating) beside plain spelt | 2-3 strain seeds, always keeps the strain |
| 7.4 | A strain cabbage (cross-pollinating) surrounded by plain cabbage within 3 blocks | Often comes out plain; isolated (no cabbage within 3) always keeps it |
| 7.5 | **Fatigue** (this was broken before 0.2): set `Strains.FatiguePlantsPerArea` 2 and `FatigueChancePerHarvest` 1, restart; plant 4 Resistant cabbage, harvest one | Remaining ones show "(worn out here)" after their next growth stage |
| 7.6 | Same with Hardy seed | Never wears out |
| 7.7 | `/blight fatigue` | Clears it |

## 8. Saving and the singleplayer fixes

| # | Do | Expect |
| --- | --- | --- |
| 8.1 | Set soil inoculum (`/blight soil clubroot 0.8`), infect a crop, lime a block, note `/blight info` | |
| 8.2 | Save and quit to menu, reload | Everything in 8.1 is still there (this was the shutdown bug) |
| 8.3 | Quit the game completely, relaunch, reload | Same |
| 8.4 | Singleplayer: `/blight soil clubroot 0` on a block's 4 neighbours, infect the centre crop at 1.0, break it by hand | Each neighbour gets clubroot ~0.15 (0.6 x 0.25), **not double** (the client-side crop-break bug) |
| 8.5 | Strain fatigue set in 7.5, save, quit, reload | Still worn out |

## 9. Fields you're away from (catch-up)

| # | Do | Expect |
| --- | --- | --- |
| 9.1 | Plant a summer field, travel 500+ blocks away (unloads it), skip a full season with `/time`, come back | Crops caught up; no exceptions in the log; any disease is one that fits the weather while you were away |
| 9.2 | Same, but leave in late summer and come back in winter | Crops aren't judged on today's cold (no flood of cold-weather damping-off) |

## 10. Multiplayer (dedicated server)

| # | Do | Expect |
| --- | --- | --- |
| 10.1 | Run a dedicated server with the mod; change `Disease.HeavyAt` in the server's config | Clients show severities by the server's thresholds |
| 10.2 | Turn particles off in the **client's** config | Only that player loses particles |
| 10.3 | Two players: one sees a disease | Only that player gets the first-sighting message |
| 10.4 | Break crops, harvest, lime as a client | Same results as singleplayer; no errors on either log |

## 11. Existing worlds

Use the save copied with `-CopySave`.

| # | Do | Expect |
| --- | --- | --- |
| 11.1 | Load the copied save | Server log: "Added to an existing world: players will be warned once" |
| 11.2 | On joining | Orange warning in chat: water changes, ideal moisture, the fix, handbook links; plus the server-owner line (you're the admin) |
| 11.3 | Click each link | Wet soil, Growing well and Irrigation layouts open |
| 11.4 | Quit and reload | No warning again |
| 11.5 | `/blight notice` | Shows it again |
| 11.6 | Existing farms | Crops keep growing; existing soil is clean (no instant disease); farmland beside level channels becomes saturated, then waterlogged after 3 days |
| 11.7 | Set both `Irrigation.RealisticWater` and `Growing.IdealMoistureGrowth` false, make another copy of the save, load it | No warning (nothing to warn about) |

## 12. Mods, packs and removal

| # | Do | Expect |
| --- | --- | --- |
| 12.1 | Add a crop mod (e.g. one with potatoes, tomatoes, corn), `/blight crops` | Its crops join families; late blight works on potato and tomato |
| 12.2 | A texture/theme pack | Sick crops use the pack's textures with the disease look |
| 12.3 | Remove the mod from the test folder, load the world | Loads fine; farmland keeps working; strain seeds show plain names; dikes become unknown blocks |
| 12.4 | Put it back | Loads fine (disease data from before the removal may be gone: that's expected) |

## 13. Performance

| # | Do | Expect |
| --- | --- | --- |
| 13.1 | A 30x30 field with many sick crops, stand in it | No noticeable FPS drop from particles (`Visuals.ParticleAmount` lowers it) |
| 13.2 | `/debug` or the frame profiler while time passes fast | No large server tick spikes from farmland updates |

## 14. Before publishing

- [ ] `modinfo.json` version and changelog version match (0.2.3), `dependencies.game` is the version you tested on.
- [ ] Zip contents: `modinfo.json`, `modicon.png`, `BlightBlossom.dll`, `assets/` only.
- [ ] README, CONFIG.md, IRRIGATION.md and the handbook agree with the numbers you saw.
- [ ] Mod database page: images in `docs/moddb/`, the AI tag, a note that it changes farmland water for existing worlds.
- [ ] A save from the previous version loads and its config upgrades to ConfigVersion 5 (from 3 for 0.2.0/0.2.1): old defaults change to the new ones, values the player changed are kept.

---

*Blight & Blossom is made with AI. See [Made with AI](../README.md#made-with-ai).*
