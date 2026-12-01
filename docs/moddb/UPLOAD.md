# Uploading to the Vintage Story mod database

Everything needed to fill in the forms on [mods.vintagestory.at](https://mods.vintagestory.at). The layout follows the most downloaded mods (Carry On, Primitive Survival, Butchering, Hydrate or Diedrate): banner, short pitch, features, screenshots, install, config, commands, compatibility, known issues, how to report bugs, links. The per-release changelog goes on the Files tab.

## 1. Create the mod

| Field | Value |
| --- | --- |
| Name | `Blight & Blossom` |
| URL alias | `blightblossom` (gives mods.vintagestory.at/blightblossom, which the GitHub issue page links to) |
| Summary (one line, shown on the list card) | `Realistic crop diseases: 13 real pathogens that spread between related crops, linger in the soil and follow the weather. Rotate, lime and water well to out-yield vanilla.` |
| Type | Code Mod |
| Side | Both (client and server) |
| Tags | Farming, Survival (plus an AI tag if the site offers one) |
| Logo | [`logo-480.png`](logo-480.png) (480 x 480) |
| Screenshots | [`banner-1280x400.png`](banner-1280x400.png), [`looks-1280.png`](looks-1280.png), [`crops-1280.png`](crops-1280.png), [`irrigation-1280.png`](irrigation-1280.png) |
| Homepage | leave empty |
| Source code | `https://github.com/RobSolo7/vs-blight-blossom` |
| Issue tracker | `https://github.com/RobSolo7/vs-blight-blossom/issues` |
| Wiki | `https://github.com/RobSolo7/vs-blight-blossom/wiki` |
| Donate | leave empty (or your Ko-fi if you have one) |
| Description | Open [`description.html`](description.html) in a browser, Ctrl+A, Ctrl+C, paste into the description box |

## 2. Upload the release (Files tab)

| Field | Value |
| --- | --- |
| File | `bin/blightblossom_0.2.0.zip` (built with `cd src; dotnet build -c Release`) |
| Mod version | `0.2.0` (read from modinfo.json) |
| Game versions | every 1.22.x the site lists (built and tested on 1.22.7) |
| Changelog | the text below |

```
First public release.

New
- 13 realistic crop diseases that spread between related crops, stay in the soil and follow the weather
- Visible symptoms from Light to Dying, spores for leaf diseases, whitefly for cassava mosaic
- Realistic irrigation: water adds up, fades with distance, and its height is the water table
- Growing well: ideal moisture per crop, up to +25% produce, plus up to +30% for rotating families
- Rare wild seed strains: Resistant, Hardy, Bountiful and Heirloom
- Crop Diseases handbook category, with first-sighting messages that link to it
- One-time warning for players when the mod is added to an existing world
- /blight admin commands, including /blight chance
- Fully configurable

Full changelog: https://github.com/RobSolo7/vs-blight-blossom/blob/main/CHANGELOG.md
```

## 3. Before you press publish

- [ ] The in-game mod manager shows the plant icon next to Blight & Blossom.
- [ ] The branch with this pack is merged into `main` (the description's images and links point at `main`).
- [ ] A GitHub release `v0.2.0` with the same zip, so the README's "GitHub releases" link has something in it.
- [ ] After publishing, check the description's images loaded, and that the 1-click install link works.
