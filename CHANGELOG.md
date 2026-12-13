# Changelog

## 0.2.3

- New block, **Dike** (1 or 2 deep): sloped earth banks for a channel, carved out of a solid-looking block. Dig the channel, fill it with water, and place the dike at soil level over the water. Dikes join up like fences: around corners, at T-junctions and crossroads, closing off a dead end, and opening onto a dug channel. It only changes how the channel looks: the water waters the field as usual. Banks vary a little from block to block, and grass creeps over them like on soil: sun and warmth bring it in over about a week (slower on poor soil), and it dies back if the bank is covered. Breaking a grassy dike clears the grass and leaves the dike bare, to grow back in time (a knife, sickle or scythe gets dry grass from a fully grown one); break it again to take the dike. The banks are the hit box and the middle is open, so a bucket reaches the water. Use 3 planks on a straight dike to lay a **crossing** of planks on top, to walk over; break it to take the planks back up. Crafted from soil stacked above a shovel in one column (one soil per block of depth), and the banks take the look of the soil used.
- The info panel shows what grew on a farmland block last and its family, e.g. "Last crop here: Spelt (Grasses)", on empty farmland as well as under a growing crop, as a reminder for the next planting. Farmland harvested before this version shows only the family until its next harvest.
- Stone and brick walls hold ground water in. A water block whose straight path to the farmland, at the water's level, crosses a full block of built masonry (cobble, stone bricks, polished rock, brick, fired clay, metal, glass) no longer wets it, so a pond raised behind a stone retaining wall stops waterlogging the field below, and a channel lined with brick or fired clay keeps its water to itself. Earth, gravel, sand, wood and natural rock still let water through, so a field on a rock base keeps its ditch water. One block of wall is enough. New setting `Irrigation.WallsBlockWater` (on; existing configs get it on too).
- **Subsoil drainage**: the block under farmland now decides how fast water above field capacity (70%) drains. Gravel or sand directly under the farmland, with an outlet below it (soil, more gravel or sand, or air), is free-draining: soaked soil is back to 70% in about 12 hours, so rain alone almost never waterlogs it. Farmland straight on stone, masonry, glass, metal, ice or raw clay is poorly drained: excess water leaves at half speed and wet spells waterlog sooner. Soil underneath, or gravel on rock with no outlet, is unchanged. Drainage never goes below the ground-water floor, so gravel beside a level channel still waterlogs. Free and poor drainage show in the farmland's info panel and on the *Wet soil and waterlogging* handbook page. New settings `Irrigation.SubsoilDrainage`, `FieldCapacity`, `FreeDrainingRate` and `PoorlyDrainedRate`; existing configs pick up the defaults.
- Handbook (*Wet soil and waterlogging*), README and mod page: the Primitive Survival advice now matches the 0.2.2 water rules. A furrow holds water level with the soil, so it works like a level channel and makes a paddy (a 10-block furrow keeps about three rows each side near 80% or more); sink it a block for a moist field. An irrigation vessel waterlogs about a 5x5 patch, not just the ring around it.

## 0.2.2

**Getting started and a page for every climate**
- New handbook page, *Getting started*: find your climate (what it looks like, and the info panel's climate line), build an even field, plant a four-crop rotation in quarters, read the info panel, keep disease down. The best rotation for each climate is on it.
- New handbook pages, one per climate (cool and wet, temperate, warm and dry, hot and humid): which crops to grow and which to leave out, the rotations whose four crops all suit the climate, the best rotation for every crop, the same without fertiliser, and tips for the diseases you'll meet there. All of it comes from the irrigation study, so it always matches the numbers.
- *Field health* (was *Field health: start here*) now points new players to *Getting started*. The *Irrigation layouts* page links the climate pages instead of listing every crop's rotation itself.
- Mod page: a section on the crop study, with the best rotation per climate and every crop against vanilla, and a new picture (`docs/moddb/climates-1600.png`, drawn by `tools/make_study_images.py`).

**Rebalance: farm well or fall behind**
The harvest bonuses were too generous: a well-watered field of one crop, never moved, beat vanilla for about half the crops. Now:
- Being in the crop's ideal moisture is the norm, not a bonus (`IdealMoistureBonus` 0.25 -> 0). A crop that spends its season outside its band loses up to 20% (`OutOfBandYieldLoss`).
- Soil fatigue: each earlier crop of the same family in a row on that farmland costs 5% of the harvest, up to 30% (`FatigueStep`, `FatigueMax`). Pests and root diseases build up under one family. A crop of another family clears it.
- A real crop order (`after` per family in `families.json`, scaled by `OrderMultiplier`): a legume before a grain, brassica, squash, pepper or cassava +15%; a grain before roots, onions, flax or sunflower +10%; sunflower after legumes (they share white mould) or beans after onions -10%. The flat rotation bonus halves to +10% (`RotationBonus`) and the after-legume bonus moves into the order (`AfterLegumeBonus` 0.1 -> 0).
- Region: each family has an ideal air temperature (`idealTemp` in `families.json`: cool-season brassicas, rye and peas about 8-20°C; beans, squash and pepper 20-30°C; cassava, pineapple and rice 22-33°C). A crop grown in it yields up to 15% more; one grown far outside it up to 25% less (`ClimateBonus`, `ClimatePenalty`, `ClimateFade`). Vanilla only has heat and cold damage at the extremes.
- All of it together adds at most 50% (`MaxHarvestBonus`) and takes at most 60% (`MaxHarvestLoss`).
- Softer soil diseases for the crops that need them most: clubroot, white rot and Fusarium wilt now fade from the soil with a half-life of about a year (12 months; were 18, 60 and 30) and a dying plant leaves less behind (clubroot 0.6 -> 0.3, white rot 0.8 -> 0.3, wilt 0.7 -> 0.3; clubroot and wilt are also a third less likely to arrive). Over eight years they built up faster than any rotation could clear, so cabbage, turnip, onion and flax lost to vanilla however they were farmed. Grown alone they still fall far behind (0.2-0.55x); rotated at home they now beat vanilla.
- The info panel shows each part as the crop grows: climate, a good or poor follow-up, tired soil.
- Config files still on the old bonus defaults are moved to the new ones; your own values are kept.
- The irrigation study now runs 8 seasons (two full four-course rotations), since fatigue and soil disease take years to show.

**Legumes feed the soil**
- A ripe soybean, peanut or licorice (and modded beans, peas, lentils, clover...) leaves 15 nitrogen in the farmland when harvested, about half of what a grain uses. It goes into vanilla's slow-release fertiliser pool and seeps in over about a month, as root-nodule nitrogen does. Together with the crop order bonus for following a legume, that makes a legume the best crop before a hungry one. Set per family (`nutrientReturn` in `families.json`); `Growing.NutrientReturnMultiplier` scales it, 0 turns it off.
- Irrigation layouts: the study now tracks vanilla's N, P and K too, and every rotation is also run on medium soil that is never fertilised. Rotations that draw on one nutrient run it down and slow; ones that take turns, with a legume, hold up. Four nutrient-balanced rotations were added, and every crop gets a rotation with and without fertiliser.

**White rot you can fight**
- White rot is rarer and spreads less far: half the background chance, it reaches sick neighbours 1 block away (was 2) at half the strength, and less spills into the next farmland when a plant dies. Real white rot has to be brought in, on sets or soil, and spreads root to root along a row. Config files still on the old white rot values are updated; your own values are kept.
- Baiting: right-click empty farmland with an onion (or garlic, leek or shallot from other mods) and about 60% of the white rot there dies: its spores wake for a host that isn't there and starve (suicide germination). Only when the soil suits white rot (8-24°C, moist); otherwise nothing is used. New per-disease `Bait` setting.
- Flooding: empty farmland kept waterlogged drowns white rot (half-life 1 month instead of 12) and Fusarium wilt (2 months instead of 12). The info panel says when it's working. New per-disease `FloodHalfLifeMonths` setting.

**Even fields**
- Water now seeps sideways for metres, as soil water does, instead of fading within a block or two. Two channels up to 10 blocks apart water the whole field between them to within a few points, so a field can be one crop again instead of a strip of different crops at each distance from the ditch.
- How deep the water sits sets how wet the whole field is: level with the soil about 90% (a rice paddy), one block below about 65% (a moist field, near field capacity, where real arable drainage keeps it), two blocks below about 45% (a drained field that leans on rain).
- New defaults: `Irrigation.Strength` 0.4, `Reach` 5, `MaxDistance` 8, `MaxSunken` 0.68, `MaxDeep` 0.47. Config files still on the 0.2.0 water defaults are updated automatically; values you changed yourself are kept.
- Irrigation layouts (handbook, wiki and docs/IRRIGATION.md): the best field for each crop, four-crop rotations for each field in each climate, and a rotation for every crop in every climate, so every crop has one it fits into. The study now includes vanilla's heat and cold damage and cold-slowed growth, so crops grown outside their climate show it (rye and turnip die in the heat, rice and peanut in the cold).
- Shallow-rooted crops need moister soil to grow at full speed: brassicas, alliums, nightshades and lettuce from 55%, umbellifers and cucurbits from 50% (FAO-56 depletion fractions). Deep-rooted grains and legumes are unchanged. Wetter is never faster in itself: inside the band growth is full speed, and the wetter the soil the more the root diseases like it.
- Water is rescanned every 3 in-game hours on average instead of every hour, with each farmland block at its own random 1.5-4.5 h so a farm doesn't rescan all at once (each rescan now reads four times as many blocks). A ditch you dig or drain takes a few hours to show, as a real water table would. `Irrigation.RecheckHours` 1 becomes 3 when updating an untouched config.
- Existing farms: rows beside a sunken ditch get drier (about 65% instead of 75%) and rows further out wetter. Vegetables on rain-only ground may now grow slower.

## 0.2.1

**Fixes**
- Info panel: soil wetter than the crop's ideal band (but not waterlogged) now reads "wetter than ideal, fine while it drains" in yellow, and its moisture shows yellow, instead of "just right" in green. Growth and the harvest bonus are unchanged: wet soil that drains still counts.

## 0.2.0 - first public release

Accuracy pass, first sightings and irrigation layouts.

**Fixes**
- Singleplayer: breaking a crop no longer runs the disease logic a second time from the client, which doubled soil spill into neighbouring farmland and strain fatigue rolls.
- Fields that grew while you were away are now judged on the weather they had at the time, not today's weather.
- Disease, soil, pH and crop history are no longer lost when quitting: the server shut the mod down before its final save, so farmland changed since the last autosave was saved without its data.
- Sick crops now look sick straight after a world loads (the symptoms were dropped when the game resent a chunk while loading).
- A crop dying of disease no longer flashes to dead grass for a moment before its dead look appears.
- Crops killed by frost, heat or animals no longer leave their disease and growth record on the farmland; the dead crop's disease goes into the soil and it counts in the soil history.
- Handbook: the Irrigation layouts page no longer logs markup errors.
- Over-limed phosphorus crops no longer roll for disease on the growth stages they skip.
- Strain fatigue never triggered, because the crop block is already gone when the game tells the farmland it was broken. The crop is now recorded at planting.

**Closer to the real diseases**
- Leaf diseases (late blight, grain rust, rice blast, powdery mildew) now answer to damp weather (the region's rainfall plus recent rain) instead of farmland moisture. Watering no longer brings late blight or keeps mildew away.
- Only leaf diseases give off spores. Root and soil diseases give off nothing; cassava mosaic (a virus) shows whitefly instead.
- Grain rust only spreads between plants of the same crop (rusts are specialised to one grain).
- Oats are immune to take-all.
- Lime makes take-all (above pH 7) and pineapple heart rot (above pH 6.5) worse. It still stops clubroot infecting, but no longer speeds up its decay in the soil.
- Flooded (waterlogged) rice gets half as much rice blast.
- White mold can also infect flax and (lightly) amaranths.
- Strains: disease no longer strips a strain from a plant's seed. Instead, cross-pollinating crops lose their strain when grown among plain plants of the same crop; self-pollinating crops always breed true. Hardy (broad resistance) no longer wears out; Resistant and Heirloom (single-gene) still do.
- Handbook text corrected throughout: farmland next to water is 75% wet, not fully wet; late blight survives winter in tubers; and more.

**New**
- First sightings: the first time you see each disease (symptoms showing, within 12 blocks), a chat message names it with a link to its handbook page. Remembered per player by the server. `Visuals.DiscoveryMessages` turns it off; `/blight discoveries` resets it.
- Growing well (`Growing` config section): each crop family has an ideal moisture band (`idealMoisture` in `families.json`; rice is grown flooded). Inside it crops grow at full speed; drier, they slow; waterlogged for days, they grow at half speed (except rice). This replaces vanilla's "wetter is always faster". Crops kept in their band earn up to +25% produce, and a crop after a different family +20% (+30% after legumes), halving with each repeat. The info panel shows the band, the time spent in it and the bonus so far. A well-run, rotated field now out-yields vanilla; a neglected monoculture doesn't.
- Realistic irrigation (`Irrigation` config section, on by default): replaces vanilla's water rule, where any still water block wets a 7x7 square on its own level. Every water block within 4 blocks adds moisture, fading with real distance, so channels water strips and lone blocks only their neighbours. The water's height acts as the water table: level with the soil it waterlogs the beds beside it (up to 95%), a block down keeps them moist and drained (up to 80%), two down only a little (up to 45%). Frozen water doesn't count.
- Irrigation layouts: `tools/irrigation_study.py` simulates a 10x10 field under ten water layouts for every vanilla crop, using the game's moisture and growth rules and this mod's diseases. Results in `docs/IRRIGATION.md`, a picture for the mod page, and a new handbook page.
- Existing worlds: the first time the mod loads in a world that has already been played, it remembers that, and every player gets a one-time chat warning the next time they join. It explains that level channels now waterlog the rows beside them and single water blocks only wet their neighbours, how to fix it (dig channels a block deeper), with handbook links; server owners also see how to switch back to vanilla water. `/blight notice` shows it again. New worlds get no warning.
- `/blight info` shows temperature and air dampness, and the moisture floor ground water keeps the soil at.
- `/blight chance`: each disease's infection chance per growth stage for the crop you're looking at.
- Dead crops keep the plant's shape: killed by a disease, in that disease's final look; by frost, blackened; by heat, scorched. Crops eaten by animals stay vanilla.
- The info panel colours moisture by the crop's ideal band (green in it, yellow a little dry, orange well out or waterlogged; white with nothing planted), instead of vanilla's "wetter is better". The rotation line is green.
- Finding strain seeds shows a bold message with a link to the Seed strains handbook page, like a first sighting.
- Config version 3: new `Irrigation` and `Growing` sections; new settings `Strains.CrossPollination`, `Strains.CrossPollinationRadius`, `Visuals.DiscoveryMessages`, `Visuals.DiscoveryRange`, per-disease `HostSpecific`, `Trigger.MoistureSource`, `Ph.WorsenAbove`/`WorsenMul`, per-strain `Fatigues`. Older files are updated automatically; `Strains.LoseAtSeverity` is removed.

## 0.1.0 - development build (not published)

First playable build.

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
