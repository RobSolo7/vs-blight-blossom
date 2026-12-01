# Blight & Blossom

Realistic crop diseases for **Vintage Story 1.22**.

Each disease is based on a real plant pathogen. It attacks one plant family (or a few), flares up in the conditions that trigger it in real life, and many leave inoculum in the soil after the crop is gone. Grow the same family in the same place for too long and something will move in.

- **13 diseases**: take-all, clubroot, onion white rot, Fusarium wilt, white mold, Phytophthora blight, late blight, grain rust, rice blast, powdery mildew, cassava mosaic, heart rot and damping-off.
- **Two effects**: *Lethal* (the crop becomes a dead crop) or *Yield loss* (less produce; seeds are never reduced).
- **Spread by family**: diseases jump between related crops nearby. Airborne ones travel several blocks.
- **Soil memory**: soil-borne diseases stay in the farmland, from one season (take-all) to many years (white rot).
- **Weather and soil triggers**: temperature, waterlogging, nitrogen and pH all matter. Root diseases answer to how wet the soil is; leaf diseases (late blight, rust, blast, mildew) answer to damp weather, so watering doesn't bring them. Lime helps against clubroot but makes take-all and pineapple heart rot worse.
- **Visible symptoms**: each type of disease has its own look (bleached wilt, white dusting, brown blight blotches, orange rust, mosaic mottling, tip dieback) that grows from Light to Dying. Leaf diseases give off spores in the disease's colour; cassava mosaic shows its whitefly carriers; root diseases give off nothing, just as in real life. Works with theme/texture packs. See [docs/PATHOGENS.md](docs/PATHOGENS.md#symptom-looks).
- **Rare wild seed strains**: about 1 in 105 wild crop patches carries Resistant, Hardy, Bountiful or Heirloom seed. Traders never sell them. Strain plants give extra strain seed so one find can become a field. Cross-pollinating crops (cabbage, rye, pumpkin, onion...) need isolating from plain plants to breed true, no strain is immune, and single-gene resistance wears out if planted too widely. See [docs/STRAINS.md](docs/STRAINS.md).
- **Safe to add to an existing world**: soil starts clean and diseases build up gradually. Because farms built for vanilla water behave differently straight away, every player gets a one-time chat warning explaining what changed and how to fix their channels.
- **First sightings**: the first time you see each disease, a chat message names it and links to its handbook page.
- **Crushed lime**: right-click farmland with vanilla crushed lime to raise its pH and fight clubroot.
- **Farm well, harvest more**: each crop has an ideal soil moisture and grows at full speed inside it, slower when too dry or waterlogged. Keeping it there earns up to +25% produce, and rotating families up to +30% more (most after legumes). Simulated over four seasons, a well-watered, rotated field yields 1.25-1.5x an unmodded one; a neglected monoculture about half.
- **Realistic irrigation**: water adds up and fades with real distance, so a channel waters a strip while a lone block only wets its neighbours, and the water's height is the water table: level water waterlogs the beds beside it, water a block down keeps them moist but drained. Switch back to vanilla with `Irrigation.RealisticWater`.
- **Irrigation layouts**: a simulation of the game's moisture rules and this mod's diseases finds the best water layout for a 10x10 field of each crop, plus a four-quadrant rotation field. See [docs/IRRIGATION.md](docs/IRRIGATION.md).
- **Works with modded crops**: crops are matched to a family by name, so corn, potatoes, tomatoes, beans, etc. from other mods are picked up automatically.
- **Handbook**: a *Crop Diseases* category with a start-here guide, how disease spreads, wet soil and waterlogging, irrigation layouts, a rotation chart, the crop families, seed strains and a page per disease, also published as the [wiki](https://github.com/RobSolo7/vs-blight-blossom/wiki).
- **Fully configurable**: every rule, disease and strain can be tuned. See [docs/CONFIG.md](docs/CONFIG.md).

## Made with AI

Blight & Blossom was built with AI. The code, game data, handbook, documentation and images were written by Claude (Anthropic's AI model), with the ideas, design decisions and review from RobSolo7. On the Vintage Story mod database it carries the **AI** tag.

## Building

Requires the .NET 10 SDK and a Vintage Story 1.22 install.

```
cd src
dotnet build -c Release
```

The game DLLs are referenced from `%APPDATA%\Vintagestory` by default. If your game is elsewhere, set the `VINTAGE_STORY` environment variable or pass `-p:VintageStoryPath=...`.

The packaged mod is written to `bin/blightblossom_<version>.zip`. Copy it into `VintagestoryData/Mods`.

### Build, test and install into a test game

`tools/test-install.ps1 -TestDataPath "$env:APPDATA\VintagestoryData-BlightTest"` builds the mod, runs the offline checks, installs it into that separate data folder (never your main one) and writes a `Launch-Test.bat`. The in-game checklist is [docs/TESTING.md](docs/TESTING.md).

### Offline checks

```
cd tests
dotnet run -c Release
```

Checks the JSON data, family matching for vanilla and known modded crops, save/load of disease state, and that every Harmony patch applies to the current game DLLs. Run it after a game update.

### Handbook pages

Handbook pages are generated from the pathogen data, so they never drift out of date:

```
python tools/gen_handbook.py
```

Edit `tools/handbook-text.json` for the hand-written text (summary, symptoms, fixes).

The same pages are published to the [wiki](https://github.com/RobSolo7/vs-blight-blossom/wiki) by `.github/workflows/wiki.yml` on every push to `main`, so the wiki always matches the in-game handbook. Don't edit generated pages on the wiki: change the handbook source here instead. To preview the wiki pages locally:

```
python tools/gen_wiki.py        # writes build/wiki/*.md
```

Hand-written wiki pages are kept; only pages generated by `gen_wiki.py` are replaced.

## Project layout

| Path | What it is |
| --- | --- |
| `src/BlightBlossomModSystem.cs` | Startup: loads config and data, attaches disease tracking to crops, sends server settings to players, `/blight` commands |
| `src/Data/ModConfig.cs`, `ConfigLoader.cs` | The config file: sections, defaults, per-disease and per-strain entries, updating older files |
| `src/Disease/DiseaseEngine.cs` | All disease rules: infection rolls, progression, death, soil decay, lime, yield loss |
| `src/Disease/CropRegistry.cs` | Matches every crop block (vanilla or modded) to a family |
| `src/Disease/FieldState.cs` | Per-farmland disease state, saved inside the vanilla farmland data |
| `src/Disease/DiseaseCropBehavior.cs` | Crop behavior hooked into vanilla growth (including catch-up growth) |
| `src/Patches/FarmlandPatches.cs` | Harmony patches: save/load, harvest, yield, info text, lime, crop tint |
| `src/Strains/` | Seed strains: wild patch rolls, strain seed drops, effects, fatigue |
| `resources/assets/blightblossom/config/strains.json` | Default strain odds and effects (players change them in the config) |
| `src/Client/` | Visible symptoms: spore and whitefly particles and tinted crop textures |
| `src/Irrigation/` | The water model: how nearby water keeps farmland moist (replaces vanilla's rule) |
| `src/Discovery/` | First-sighting messages: client spots a new disease nearby, server remembers per player |
| `resources/assets/blightblossom/config/families.json` | Families and their wildcard crop-name patterns |
| `resources/assets/blightblossom/config/pathogens.json` | Every disease's hosts, triggers, spread and soil persistence |
| `resources/assets/blightblossom/config/handbook/` | Generated handbook pages |
| `tools/` | Handbook and wiki generators, handbook text, irrigation study (`irrigation_study.py`) |
| `.github/workflows/wiki.yml` | Publishes the handbook to the GitHub wiki on every push to `main` |
| `tests/` | Offline checks |
| `docs/` | Config guide, disease reference, seed strains, modded crops |

## How it works in the engine

- Disease state lives on the **vanilla farmland block entity**, under a `blightblossom` key in its saved data. No new block types, so nothing changes ID when soil is dug or placed, and the state syncs to clients for the info text.
- A `DiseaseCropBehavior` is added to every crop block in a disease family at startup. Vanilla farmland calls it every time a crop advances a growth stage, including the catch-up growth that happens when an unloaded chunk reloads, so fields you're away from still get sick.
- **Symptoms on the client**: the client keeps a list of crops at Light severity or worse from the synced farmland data. Spore particles are spawned near the player. For the look, textures are made **on demand**: the first time a crop shows a disease, its textures are copied with that disease's look (three stages) from whatever textures are loaded, so theme packs carry through, and added to the block atlas; the crop's texture coordinates are then pointed at the copy for its stage. Nothing is made for crops that never get sick, and nothing is made at game load. (The chunk renderer takes block colour only from textures and light, so a texture swap is the way to recolour a crop.) The crop is redrawn only when it moves to a new stage.
- Breaking farmland destroys it (vanilla behaviour), and its disease state goes with it. Digging out infected soil therefore cures that block, at the cost of its fertility.

## Config

`VintagestoryData/ModConfig/blightblossom.json` is created on first run with every setting filled in. It's split into sections:

| Section | Covers |
| --- | --- |
| `Disease` | Infection rate, how fast plants worsen, whether diseases kill, yield loss, spread between neighbours, severity thresholds |
| `Soil` | How long disease lasts in the soil and how much a sick plant leaves behind |
| `Lime` | Which items count as lime, pH per use, pH limits, wash-out, over-liming |
| `Strains` | Rarity, chat message, seeds per harvest, losing a strain, strain fatigue |
| `Visuals` | Particles and symptom textures (each player's own choice, even on a server) |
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
| `/blight crops` | List every crop's family assignment |
| `/blight strain <strain> [disease]` | Tag the seeds in your hand with a strain (`none` removes it) |
| `/blight strainhere` | Show which strain a wild crop of the type you're looking at would carry at this spot |
| `/blight strainodds <croptype> [cells]` | Scan wild-patch cells around you and count strains (checks rarity) |
| `/blight fatigue` | Clear all strain fatigue |
| `/blight notice` | Show the warning given to players when the mod is added to an existing world |
| `/blight discoveries` | Forget which diseases you've been told about, so the first-sighting messages show again |

## Roadmap

- **Next**: contamination effects (ergot in rye, aflatoxin in peanuts) with brine sorting, seed-borne spread (late blight in seed potatoes, mosaic in cassava cuttings), copper spray, a hotkey to open a disease's handbook page, and symptoms on pumpkin vines and fruit.
- **Later**: field diversity bonus, suppressive soil after take-all.

## License

MIT
