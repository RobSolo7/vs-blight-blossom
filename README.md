# Blight & Blossom

![Blight & Blossom](docs/moddb/banner-1280x400.png)

Realistic crop diseases for **Vintage Story 1.22**.

Each disease is based on a real plant pathogen. It attacks one plant family (or a few), flares up in the conditions that trigger it in real life, and many leave inoculum in the soil after the crop is gone. Grow the same family in the same place for too long and something will move in.

- **13 diseases**: take-all, clubroot, onion white rot, Fusarium wilt, white mold, Phytophthora blight, late blight, grain rust, rice blast, powdery mildew, cassava mosaic, heart rot and damping-off.
- **Two effects**: *Lethal* (the crop becomes a dead crop) or *Yield loss* (less produce; seeds are never reduced).
- **Spread by family**: diseases jump between related crops nearby. Airborne ones travel several blocks.
- **Soil memory**: soil-borne diseases stay in the farmland, from one season (take-all) to several years (clubroot, white rot, Fusarium wilt).
- **Weather and soil triggers**: temperature, waterlogging, nitrogen and pH all matter. Root diseases answer to how wet the soil is; leaf diseases (late blight, rust, blast, mildew) answer to damp weather, so watering doesn't bring them. Lime helps against clubroot but makes take-all and pineapple heart rot worse.
- **Visible symptoms**: each type of disease has its own look (bleached wilt, white dusting, brown blight blotches, orange rust, mosaic mottling, tip dieback) that grows from Light to Dying. Leaf diseases give off spores in the disease's colour; cassava mosaic shows its whitefly carriers; root diseases give off nothing, just as in real life. Works with theme/texture packs. See [docs/PATHOGENS.md](docs/PATHOGENS.md#symptom-looks).
- **Rare wild seed strains**: about 1 in 105 wild crop patches carries Resistant, Hardy, Bountiful or Heirloom seed. Traders never sell them. Strain plants give extra strain seed so one find can become a field. Cross-pollinating crops (cabbage, rye, pumpkin, onion...) need isolating from plain plants to breed true, no strain is immune, and single-gene resistance wears out if planted too widely. See [docs/STRAINS.md](docs/STRAINS.md).
- **Safe to add to an existing world**: soil starts clean and diseases build up gradually. Because farms built for vanilla water behave differently straight away, every player gets a one-time chat warning explaining what changed and how to fix their channels.
- **First sightings**: the first time you see each disease, a chat message names it and links to its handbook page.
- **Crushed lime**: right-click farmland with vanilla crushed lime to raise its pH and fight clubroot.
- **Baiting and flooding**: right-click empty farmland with onions to bait white rot out of the soil (its spores wake for a host that isn't there and starve), or keep an empty field waterlogged to drown white rot and Fusarium wilt, as real growers do.
- **Farm well, harvest more**: each crop has an ideal soil moisture and grows at full speed inside it, slower when too dry or waterlogged. Out of it costs produce. Rotate in a good order (a legume before a hungry crop, a grain before roots) and grow crops where the climate suits them for up to +50%; the same family again and again tires the soil. Simulated over eight seasons, the best rotation in each climate yields 1.13x to 1.44x an unmodded field, and every crop beats vanilla in its own climate; one crop never moved about 0.66x.
- **Realistic irrigation**: water adds up and seeps sideways for metres, so two channels water the whole field between them evenly, and the water's height is the water table: level water makes a waterlogged paddy (about 90%), water a block down a moist field (about 65%), two blocks down a drained field (about 45%). What's under the field matters too: a layer of gravel or sand below the farmland sheds rain above field capacity in about half a day, so wet weather alone hardly ever waterlogs it, while farmland laid straight on stone or clay drains at half speed. Water seeps through earth and natural rock but not built masonry: a cobble or brick wall holds a raised pond in, and a channel lined with brick or fired clay keeps its water to itself. Switch back to vanilla with `Irrigation.RealisticWater`.
- **Dikes**: a decorative block that makes a water channel look dug. Place it at soil level over a channel 1 or 2 deep: its earth banks join up like fences (corners, T-junctions, crossroads, dead ends), take the look of the soil it was crafted from, and grass creeps over them in sun and warmth (break a grassy dike once to clear the grass, again to take the dike). Use 3 planks on a straight dike to lay a crossing to walk over. The middle is open, so a bucket reaches the water, and the water waters the field as usual. Crafted from soil above a shovel in one column, one soil per block of depth.
- **Irrigation layouts**: a simulation of the game's moisture rules and this mod's diseases finds the best field for each crop, and four-crop rotations for each field and climate. See [docs/IRRIGATION.md](docs/IRRIGATION.md).
- **Works with modded crops**: crops are matched to a family by name, so corn, potatoes, tomatoes, beans, etc. from other mods are picked up automatically.
- **Getting started**: a handbook guide that helps you work out your climate, then shows what to grow there, how to water the field and how to rotate, with a farming page for each climate and the best rotation for every crop.
- **Handbook**: a *Crop Diseases* category with the getting started guide, a page per climate, field health, how disease spreads, wet soil and waterlogging, irrigation layouts, a rotation chart, the crop families, seed strains and a page per disease, also published as the [wiki](https://github.com/RobSolo7/vs-blight-blossom/wiki).
- **Fully configurable**: every rule, disease and strain can be tuned. See [docs/CONFIG.md](docs/CONFIG.md).

## Made with AI

Blight & Blossom was built with AI. The code, game data, handbook, documentation and images were written by Claude (Anthropic's AI model), with the ideas, design decisions and review from RobSolo7. It is labelled as made with AI on the Vintage Story mod database too.

## Installing

Download the zip from the [Vintage Story mod database](https://mods.vintagestory.at/) or the [GitHub releases](https://github.com/RobSolo7/vs-blight-blossom/releases) and drop it, unzipped, into your `VintagestoryData/Mods` folder. Needed on both the server and every player's game. Requires Vintage Story 1.22.

**Adding it to an existing world?** Soil starts clean, so diseases build up gradually, but farms watered by level channels or single water blocks will behave differently straight away (see *Realistic irrigation* above). Every player gets a one-time chat message explaining what changed and how to fix it.

## Compatibility

- **Modded crops** are sorted into families by name, so most crop mods work with no setup. Checked against Long-term Food; a crop that isn't recognised can be added under `Crops` in the config. See [docs/MODDED_CROPS.md](docs/MODDED_CROPS.md).
- **Primitive Survival** irrigation works and counts towards waterlogging. A furrow holds water level with the soil, so like a level channel it makes a paddy; sink it a block for a moist field. A buried irrigation vessel waterlogs about a 5x5 patch. See the *Wet soil and waterlogging* handbook page.
- **Other mods that change how water wets farmland** will fight with the realistic irrigation. Set `Irrigation.RealisticWater` to `false` to hand water back to vanilla (or to the other mod); diseases, waterlogging and the growing bonuses still work.
- Can be removed from a world: crops and farmland go back to vanilla, and the disease data is ignored. Its only blocks are the decorative dikes: break them first, or they turn into unknown blocks.

## Known issues

- Existing farms watered by **level channels** will waterlog the rows beside them, and **single water blocks** only wet a little. This is intended (see *Realistic irrigation*); dig channels one or two blocks deeper, or turn it off with `Irrigation.RealisticWater`.
- Diseases are rolled when a crop grows a stage, so a field you've just planted won't show anything for a while. Use `/blight chance` to see the odds for a crop.

## Reporting bugs

Open an issue on [GitHub](https://github.com/RobSolo7/vs-blight-blossom/issues) with:

1. What happened, and what you expected.
2. Steps to make it happen again, if you can.
3. Your game version and mod version, and whether it's singleplayer or a server.
4. Your logs: `VintagestoryData/Logs/client-main.log` and `server-main.log` (search them for `blightblossom`).
5. Your other mods (a screenshot of the mod manager is fine).

## Learn more

- In game: the *Crop Diseases* handbook category (start with *Getting started*), also on the [wiki](https://github.com/RobSolo7/vs-blight-blossom/wiki)
- [Diseases and symptoms](docs/PATHOGENS.md)
- [Seed strains](docs/STRAINS.md)
- [Irrigation layouts](docs/IRRIGATION.md)
- [Modded crops](docs/MODDED_CROPS.md)
- [Every config setting](docs/CONFIG.md)
- [Changelog](CHANGELOG.md)
- Building from source or contributing: [DEVELOPMENT.md](DEVELOPMENT.md)

## Config

`VintagestoryData/ModConfig/blightblossom.json` is created on first run with every setting filled in. It's split into sections:

| Section | Covers |
| --- | --- |
| `Disease` | Infection rate, how fast plants worsen, whether diseases kill, yield loss, spread between neighbours, severity thresholds |
| `Soil` | How long disease lasts in the soil and how much a sick plant leaves behind |
| `Lime` | Which items count as lime, pH per use, pH limits, wash-out, over-liming |
| `Strains` | Rarity, chat message, seeds per harvest, cross-pollination, strain fatigue |
| `Irrigation` | The realistic water model, or vanilla water |
| `Growing` | Ideal-moisture growth speed and the harvest and rotation bonuses |
| `Visuals` | Particles, symptom textures and first-sighting messages (each player's own choice, even on a server) |
| `Crops` | Add modded crops to a family, or exclude crops |
| `Pathogens` | Every disease, with all its numbers: on/off, hosts, deadly or yield, chances, spread, soil, weather window, lime effects |
| `StrainTypes` | Every strain: on/off, odds, protection, yield |

**[docs/CONFIG.md](docs/CONFIG.md)** explains every setting, with quick recipes ("fewer diseases", "turn off one disease", "strains twice as common"). In multiplayer the server's file sets the rules. Restart after editing.

## Admin commands

Look at a farmland or crop block. Requires `controlserver`.

| Command | Does |
| --- | --- |
| `/blight info` | Show crop, family, plant disease, pH, moisture, temperature, air dampness and soil inoculum |
| `/blight infect <pathogen> [severity]` | Infect the crop |
| `/blight soil <pathogen> <0-1>` | Set soil inoculum |
| `/blight clear` | Remove all disease from that block |
| `/blight grow` | Force the next growth stage (rolls disease) |
| `/blight chance` | Each disease's infection chance per growth stage for that crop, with pH, soil, waterlogging and weather included |
| `/blight crops` | List every crop's family assignment |
| `/blight strain <strain> [disease]` | Tag the seeds in your hand with a strain (`none` removes it) |
| `/blight strainhere` | Show which strain a wild crop of the type you're looking at would carry at this spot |
| `/blight strainodds <croptype> [cells]` | Scan wild-patch cells around you and count strains (checks rarity) |
| `/blight fatigue` | Clear all strain fatigue |
| `/blight notice` | Show the warning given to players when the mod is added to an existing world |
| `/blight discoveries` | Forget which diseases you've been told about, so the first-sighting messages show again |

## License

[Apache License 2.0](LICENSE)
