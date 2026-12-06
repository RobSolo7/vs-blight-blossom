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
| Screenshots (slideshow order) | [`banner-1280x400.png`](banner-1280x400.png), [`field-rust-1920.jpg`](field-rust-1920.jpg) (annotated in-game shot), [`info-panel-1920.png`](info-panel-1920.png) (annotated info panel), [`climates-1600.png`](climates-1600.png) (the best rotation for each climate), [`vs-vanilla-1600.png`](vs-vanilla-1600.png) (every crop vs vanilla, farmed well in its own climate), [`irrigation-1280.png`](irrigation-1280.png), [`looks-1080.png`](looks-1080.png), [`crops-1080.png`](crops-1080.png), plus [`logo-480.png`](logo-480.png) for the logo |
| Source code | `https://github.com/RobSolo7/vs-blight-blossom` |
| Issue tracker | `https://github.com/RobSolo7/vs-blight-blossom/issues` |
| Wiki | `https://github.com/RobSolo7/vs-blight-blossom/wiki` |
| Homepage, trailer, donate | empty |
| Side | Client and Server side mod |
| ModDB logo and External logo | `logo-480.png` |

The three study pictures are drawn from the study's results: `irrigation-1280.png` and `vs-vanilla-1600.png` by `tools/irrigation_study.py` (rerun it, or `--draw-only`, after changing the model), and `climates-1600.png` by `tools/make_study_images.py` from `tools/irrigation-summary.json` (no study run needed). The handbook's climate pages use the same summary, so rerun `tools/gen_handbook.py` with it.

A changed picture is replaced by deleting the old screenshot and uploading the new one; the upload gets a new `moddbcdn.vintagestory.at` link, so update it in `description.html` before pasting. (Done for 0.2.2: `climates-1600.png` and `vs-vanilla-1600.png` added, `irrigation-1280.png` and `info-panel-1920.png` replaced.)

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

Releases so far: 0.2.0 (first public release), 0.2.1 (info panel wording) and 0.2.2 (rebalance and farming guide), all for game 1.22.0 to 1.22.7. The site ticks the newest pre-releases (1.23.0-pre) on its own when a version is ticked: untick them unless the mod was tested there. The 0.2.2 changelog for the Files tab:

```
Farm well or fall behind: rebalanced harvests, even fields, and a farming guide.

New
- Getting started handbook page: find your climate, build an even field, plant a rotation
- A farming page for each climate: what to grow, what to leave out, the best rotations, and the best rotation for every crop (with and without fertiliser)
- Even fields: water seeps sideways, so two channels 10 blocks apart water a whole field; the water's depth sets how wet it is (paddy, moist or drained field)
- Soil fatigue, crop order and climate change the harvest; the info panel shows each part
- Legumes leave nitrogen in the soil when harvested ripe
- Bait white rot out of the soil with onions, or flood a fallow field to drown white rot and Fusarium wilt

Changed
- Being in a crop's ideal moisture is the norm, not a bonus; rotating well and growing crops in their climate is how you beat vanilla (1.13x-1.44x in the study)
- Clubroot, white rot and Fusarium wilt fade from the soil in about a year; white rot is rarer
- Shallow-rooted vegetables need moister soil for full speed
- Water rescans every 3 in-game hours on average, staggered per block

Your config is updated automatically; values you changed yourself are kept. Existing farms beside sunken ditches get a little drier.

Full changelog: https://github.com/RobSolo7/vs-blight-blossom/blob/main/CHANGELOG.md
```

## Publishing

On the mod page: **Edit**, set **Status** to Published, **Save**.
