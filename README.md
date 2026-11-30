# Blight & Blossom

Realistic crop diseases for **Vintage Story 1.22**.

Each disease is based on a real plant pathogen. It attacks one plant family (or a few), flares up in the conditions that trigger it in real life, and many leave inoculum in the soil after the crop is gone. Grow the same family in the same place for too long and something will move in.

- **13 diseases**: take-all, clubroot, onion white rot, Fusarium wilt, white mold, Phytophthora blight, late blight, grain rust, rice blast, powdery mildew, cassava mosaic, heart rot and damping-off.
- **Two effects**: *Lethal* (the crop becomes a dead crop) or *Yield loss* (less produce; seeds are never reduced).
- **Spread by family**: diseases jump between related crops nearby. Airborne ones travel several blocks.
- **Soil memory**: soil-borne diseases stay in the farmland, from one season (take-all) to many years (white rot).
- **Weather and soil triggers**: temperature, farmland moisture, waterlogging and nitrogen all matter.
- **Visible symptoms**: each type of disease has its own look (bleached wilt, white dusting, brown blight blotches, orange rust, mosaic mottling, tip dieback) that grows from Light to Dying, and sick crops give off spores in the disease's colour. Works with theme/texture packs. See [docs/PATHOGENS.md](docs/PATHOGENS.md#symptom-looks).
- **Rare wild seed strains**: about 1 in 105 wild crop patches carries Resistant, Hardy, Bountiful or Heirloom seed. Traders never sell them. Healthy strain plants give extra strain seed so one find can become a field, but no strain is immune, and planting one too widely wears it out. See [docs/STRAINS.md](docs/STRAINS.md).
- **Crushed lime**: right-click farmland with vanilla crushed lime to raise its pH and fight clubroot.
- **Works with modded crops**: crops are matched to a family by name, so corn, potatoes, tomatoes, beans, etc. from other mods are picked up automatically.
- **Handbook**: a *Crop Diseases* category with a start-here guide, rotation chart, family list and a page per disease.

Design doc: [Blight & Blossom design](https://claude.ai/artifact/PG2SR3WXE3nzVn5fseCX2N).

## Building

Requires the .NET 10 SDK and a Vintage Story 1.22 install.

```
cd src
dotnet build -c Release
```

The game DLLs are referenced from `%APPDATA%\Vintagestory` by default. If your game is elsewhere, set the `VINTAGE_STORY` environment variable or pass `-p:VintageStoryPath=...`.

The packaged mod is written to `bin/blightblossom_<version>.zip`. Copy it into `VintagestoryData/Mods`.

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

## Project layout

| Path | What it is |
| --- | --- |
| `src/BlightBlossomModSystem.cs` | Startup: loads config and data, attaches disease tracking to crops, `/blight` commands |
| `src/Disease/DiseaseEngine.cs` | All disease rules: infection rolls, progression, death, soil decay, lime, yield loss |
| `src/Disease/CropRegistry.cs` | Matches every crop block (vanilla or modded) to a family |
| `src/Disease/FieldState.cs` | Per-farmland disease state, saved inside the vanilla farmland data |
| `src/Disease/DiseaseCropBehavior.cs` | Crop behavior hooked into vanilla growth (including catch-up growth) |
| `src/Patches/FarmlandPatches.cs` | Harmony patches: save/load, harvest, yield, info text, lime, crop tint |
| `src/Strains/` | Seed strains: wild patch rolls, strain seed drops, effects, fatigue |
| `resources/assets/blightblossom/config/strains.json` | Strain odds, effects, propagation and fatigue rules |
| `src/Client/` | Visible symptoms: spore particles and tinted crop textures |
| `resources/assets/blightblossom/config/families.json` | Families and their wildcard crop-name patterns |
| `resources/assets/blightblossom/config/pathogens.json` | Every disease's hosts, triggers, spread and soil persistence |
| `resources/assets/blightblossom/config/handbook/` | Generated handbook pages |
| `tools/` | Handbook generator and text |
| `tests/` | Offline checks |
| `docs/` | Design notes, pathogen field reference, modded crop survey |

## How it works in the engine

- Disease state lives on the **vanilla farmland block entity**, under a `blightblossom` key in its saved data. No new block types, so nothing changes ID when soil is dug or placed, and the state syncs to clients for the info text.
- A `DiseaseCropBehavior` is added to every crop block in a disease family at startup. Vanilla farmland calls it every time a crop advances a growth stage, including the catch-up growth that happens when an unloaded chunk reloads, so fields you're away from still get sick.
- **Symptoms on the client**: the client keeps a list of crops at Light severity or worse from the synced farmland data. Spore particles are spawned near the player. For the look, textures are made **on demand**: the first time a crop shows a disease, its textures are copied with that disease's look (three stages) from whatever textures are loaded, so theme packs carry through, and added to the block atlas; the crop's texture coordinates are then pointed at the copy for its stage. Nothing is made for crops that never get sick, and nothing is made at game load. (The chunk renderer takes block colour only from textures and light, so a texture swap is the way to recolour a crop.) The crop is redrawn only when it moves to a new stage.
- Breaking farmland destroys it (vanilla behaviour), and its disease state goes with it. Digging out infected soil therefore cures that block, at the cost of its fertility.

## Config

`VintagestoryData/ModConfig/blightblossom.json` is created on first run:

| Setting | Default | Meaning |
| --- | --- | --- |
| `DiseaseRateMultiplier` | 1.0 | Multiplies every infection chance; 0 stops new infections |
| `ProgressionMultiplier` | 1.0 | How fast sick plants get worse |
| `LethalDiseases` | true | If false, lethal diseases stop at 99% and only cut yield |
| `SoilPersistenceMultiplier` | 1.0 | Multiplies every soil half-life |
| `DisabledPathogens` | [] | Pathogen codes to switch off |
| `ExtraFamilyPatterns` | {} | Add modded crops to a family, e.g. `{ "nightshades": ["*eggplant*"] }` |
| `ExtraExcludedCrops` | [] | Crop patterns that never get diseases |
| `DefaultSoilPh` / `LimePhPerUse` / `MaxSoilPh` | 6.3 / 0.5 / 8.0 | Soil pH and liming |
| `PhDriftPerYear` | 0.5 | How fast lime washes out |
| `OverLimePh` / `OverLimeGrowthPenalty` | 7.5 / 0.2 | Over-liming slows phosphorus crops |
| `LimeItems` | `["game:lime"]` | Items accepted as lime (wildcards allowed) |
| `StrainsEnabled` | true | Wild crop patches can carry seed strains |
| `StrainChanceMultiplier` | 1.0 | Multiplies every strain's chance (2 = twice as common) |
| `SymptomParticles` | true | Client: sick crops give off disease-coloured spores |
| `SymptomTint` | true | Client: sick crops show their disease's look |
| `LogCropAssignments` | true | Log which crops landed in which family at startup |

## Admin commands

Look at a farmland or crop block. Requires `controlserver`.

| Command | Does |
| --- | --- |
| `/blight info` | Show crop, family, plant disease, pH, moisture and soil inoculum |
| `/blight infect <pathogen> [severity]` | Infect the crop |
| `/blight soil <pathogen> <0-1>` | Set soil inoculum |
| `/blight clear` | Remove all disease from that block |
| `/blight grow` | Force the next growth stage (rolls disease) |
| `/blight crops` | List every crop's family assignment |
| `/blight strain <strain> [disease]` | Tag the seeds in your hand with a strain (`none` removes it) |
| `/blight strainhere` | Show which strain a wild crop of the type you're looking at would carry at this spot |
| `/blight strainodds <croptype> [cells]` | Scan wild-patch cells around you and count strains (checks rarity) |
| `/blight fatigue` | Clear all strain fatigue |

## Roadmap

- **Next**: contamination effects (ergot in rye, aflatoxin in peanuts) with brine sorting, seed-borne spread, copper spray, first-discovery messages for diseases, a hotkey to open a disease's handbook page, and symptoms on pumpkin vines and fruit.
- **Later**: field diversity bonus, suppressive soil after take-all.

## License

MIT
