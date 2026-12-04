# Mod database listing

The mod page is at **https://mods.vintagestory.at/blightblossom** (mod id 13994). This is what it was set up with, and how to add a new release.

The layout follows the most downloaded mods (Carry On, Primitive Survival, Butchering, Hydrate or Diedrate): banner, short pitch, features, screenshots, install, config, commands, compatibility, known issues, how to report bugs, links. Each release's changelog goes on the Files tab.

## The mod page (Edit)

| Field | Value |
| --- | --- |
| Status | Published |
| Category | Game Mod |
| Tags | Farming, Survival, Realism (the site has no AI tag; the description's *Made with AI* section covers it) |
| Name | `Blight & Blossom` |
| URL alias | `blightblossom` (the GitHub issue page links here) |
| Summary (100 characters at most) | `Realistic crop diseases that spread between related crops, linger in soil and follow the weather.` |
| Text | Open [`description.html`](description.html) in a browser, Ctrl+A, Ctrl+C, paste into the editor. Its images are the page's own uploaded screenshots on `moddbcdn.vintagestory.at`: Simple VS Manager blocks images from anywhere else (GitHub, Imgur...). A new picture in the description must be uploaded as a screenshot first, then linked from there. It sits in an 800px column (the slideshow's width) so it doesn't stretch across wide screens; if the paste drops that, wrap it in `<div style="max-width: 800px;">` with the editor's Source code button |
| Screenshots (slideshow order) | [`banner-1280x400.png`](banner-1280x400.png), [`field-rust-1920.jpg`](field-rust-1920.jpg) (annotated in-game shot), [`info-panel-1920.png`](info-panel-1920.png) (annotated info panel), [`looks-1080.png`](looks-1080.png), [`crops-1080.png`](crops-1080.png), [`irrigation-1280.png`](irrigation-1280.png), [`vs-vanilla-1600.png`](vs-vanilla-1600.png) (every crop vs vanilla, farmed well in its own climate), plus [`logo-480.png`](logo-480.png) for the logo |
| Source code | `https://github.com/RobSolo7/vs-blight-blossom` |
| Issue tracker | `https://github.com/RobSolo7/vs-blight-blossom/issues` |
| Wiki | `https://github.com/RobSolo7/vs-blight-blossom/wiki` |
| Homepage, trailer, donate | empty |
| Side | Client and Server side mod |
| ModDB logo and External logo | `logo-480.png` |

Both study pictures (`irrigation-1280.png`, `vs-vanilla-1600.png`) are drawn by `tools/irrigation_study.py`; rerun it (or `--draw-only`) after changing the model. For 0.2.2, upload `vs-vanilla-1600.png` and add it to the description under the irrigation picture with its new `moddbcdn` link, and replace the uploaded `irrigation-1280.png` (its link in the description changes too).

Screenshot rules on the site:
- Images can be at most **1920x1080** and **2 MB** (so the annotated field shot is a JPEG). `looks-1280.png` and `crops-1280.png` are taller, so the `-1080` copies (scaled to 1080 high) are the ones uploaded; the description uses those same uploaded copies.
- Screenshots upload by drag and drop onto the edit page, and only once the mod has been saved once. Uploads and deletes apply straight away; the order and logo choice need **Save**.
- The logo must be 480x480 or 480x320, and is chosen from the uploaded screenshots. The logo isn't shown in the slideshow.

## A new release (Files tab, Add release)

1. Bump the version in `resources/modinfo.json` and `src/BlightBlossom.csproj`, add it to `CHANGELOG.md`.
2. Build: `cd src; dotnet build -c Release`, then run the offline checks: `cd tests; dotnet run -c Release`.
3. On the mod page, **Add release** and upload `bin/blightblossom_<version>.zip` (40 MB at most). The mod id and version are read from the zip's `modinfo.json`.
4. Tick every game version it works on.
5. Paste a short changelog (the 0.2.0 one is below), then **Save**. A release's file can't be changed after saving: to fix one, delete the release or upload a new version.
6. Make a matching GitHub release with the same zip, so the README's "GitHub releases" link has it.

Releases so far: 0.2.0 (first public release) and 0.2.1 (info panel wording), both for game 1.22.0 to 1.22.7. The 0.2.0 changelog, as an example:

```
First public release.

New
- 13 realistic crop diseases that spread between related crops, stay in the soil and follow the weather
- Visible symptoms from Light to Dying, spores for leaf diseases, whitefly for cassava mosaic
- Realistic irrigation: water adds up, fades with distance, and its height is the water table
- Growing well: ideal moisture per crop, a real crop order, tired soil for the same family, and a bonus for growing crops in the climate that suits them
- Rare wild seed strains: Resistant, Hardy, Bountiful and Heirloom
- Crop Diseases handbook category, with first-sighting messages that link to it
- One-time warning for players when the mod is added to an existing world
- /blight admin commands, including /blight chance
- Fully configurable

Full changelog: https://github.com/RobSolo7/vs-blight-blossom/blob/main/CHANGELOG.md
```

## Publishing

On the mod page: **Edit**, set **Status** to Published, **Save**.
