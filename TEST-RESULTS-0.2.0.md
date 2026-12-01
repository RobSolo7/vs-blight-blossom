# Test results: Blight & Blossom 0.2.0

Checklist: [docs/TESTING.md](docs/TESTING.md). Game v1.22.7 (Stable).
Test world: "sunny adventure world" (new, creative), in the main data folder with only Long-term Food, Better Insulation and Blight Blossom enabled.

✅ pass · ❌ fail · ⚠️ pass with a note · ⏳ not run

## 0. Build and offline tests
| # | Result | Notes |
| --- | --- | --- |
| 0.1 | ✅ | Built 2026-12-01 17:18, "All checks passed" |
| 0.2 | ✅ | Every Harmony patch found; "all patches apply at runtime" passes |

## 1. Startup
| # | Result | Notes |
| --- | --- | --- |
| 1.1 | ✅ | 13 pathogens, 197 crop blocks, no exceptions |
| 1.2 | ✅ | ConfigVersion 3, all 10 sections |
| 1.3 | ✅ | Vanilla crops correct; aloe and healbulb in none; Long-term Food corn, sugarcane, potato and sugarbeet sorted too |
| 1.4 | ⚠️ | First run: 18 "Found closing tag char >" errors from the Irrigation layouts page (bare `>` in rotation lines). Fixed (→); 0 errors after the restart. Still to do: click through every page and link |
| 1.5 | ✅ | No existing-world warning |

## 2. Water model
| # | Result | Notes |
| --- | --- | --- |
| 2.1 | ✅ | Roofed level channel, middle of the rows: floor 88 / 61 / 29–30%; moisture settled on exactly those after the leftover rain dried. Channel ends lower (row 1 79%, row 3 25%), which matches the formula |
| 2.2 | ✅ | Water 1 down, roofed before placing: 74 / 50 / 24%; 72% one block in from the channel end (matches the formula). Raining (air dampness 100%) made no difference under the roof |
| 2.3 | ✅ | Water 2 down: row 1 43% (middle), 41% (one in from end); row 2 27%, row 3 12% (one in from end; formula gives 27 / 12 there, 29 / 14 in the middle). All under the 45% cap |
| 2.4 | ⚠️ | Single block: beside 57% (x2), two away 24%, three away 8%, all matching the formula. Diagonal (~40%) not measured yet |
| 2.5 | ✅ | -8°C, water still liquid: 57 / 24%. -14°C, frozen: floor 0 / 0%, moisture dried to 0% (roofed, so rain-only = 0) in ~61 h. No exceptions. Optional: check the floor comes back after the thaw |
| 2.6 | ✅ | Reported working; read from the tooltip, so not checked against the log. Config set back to true at 19:54 (takes effect on the next restart) |
| 2.7 | ⚠️ | Reported working; no readings in the log |

## 3. Waterlogging and growth speed
| # | Result | Notes |
| --- | --- | --- |
| 3.1 | ✅ | Saturated shown on the 2.1 row 1 |
| 3.2 | ✅ | Row 1 beside the level channel shows "(waterlogged)" after several days; stays at 88% |
| 3.3 | ✅ | Spelt on waterlogged 88% soil, band 40-75% (log). Message and half growth speed reported from the tooltip |
| 3.4 | ✅ | Rice on the same soil, band 70-100% (log). "Just right" and full speed reported from the tooltip |
| 3.5 | ⚠️ | Reported working; no readings in the log |
| 3.6 | ✅ | Restarted 19:58 with IdealMoistureGrowth false: cabbage at 100% moisture grows at 120% = vanilla (moisture factor 1.09 x 1.1 for fertile soil). Note: crops planted while it's off get no band (spelt showed none, earlier rice kept its own), so after turning it back on they have no band until replanted. Minor, look at later |
| Colours | ⚠️ | New tooltip colours reported working |

Also: after the 2.5 freeze, the floor came back to 88% in April (thaw works).

## 4. Diseases
| # | Result | Notes |
| --- | --- | --- |
| 4.1 | ✅ | "Infected with clubroot", 30% (log). Tint and no spores reported |
| 4.4 | ✅ | Severity 30→45→60→75→90%, then died. Soil 60% after the 1st death, 100% (capped) after the 2nd. Neighbours got 15% (60% × 0.25) from the 2nd death; no farmland was beside the 1st, so nothing to spill into |

| 4.5 | ✅ | Cabbage on 99% clubroot soil: infected at stage 1, dead after 7 stages. 30% soil: infected by stage 2, dead (soil to 90%). 15% soil: healthy all 11 stages |
| 4.2 | ✅ | Late blight on potato: 60% → 90% in one stage (+30%), died; soil stayed clean (not soil-borne). Spores reported |
| 4.3 | ✅ | Cassava mosaic infected (log). Mosaic and whiteflies reported |
| 4.6 | ✅ | pH steps of 0.5 (7.3, 7.8) and the 8.0 cap. Cabbage at pH 7.8 on 90% clubroot soil stayed healthy for 11 stages (unlimed caught it by stage 2 on 30% soil) |

Notes from section 4:
- Dead-crop look not tested yet: that session started before the build was installed.
- Rain alone waterlogged an unroofed block (floor 33%) in a very rainy climate. That's how the rules work, but the handbook says "a soaking after rain does no harm". **Design question:** should rain alone be able to waterlog soil?

| 4.7 | ⚠️ | Run 2 at takeall 5%: unlimed (6.3) infected at stage 3; limed (7.3) healthy for 24 stages. Expected chance per stage is 4.0% unlimed vs 6.0% limed, so 24 clean stages has a 23% chance of happening: inconclusive by luck, not a failure. Added `/blight chance` to read the exact per-stage chance instead; check limed vs unlimed with it |
| 4.8 | ✅ | Onion at pH 8.0: 5 of 20 growth attempts failed (25%, setting 20%). Onion at pH 6.3: 0 of 6. Spelt (needs N) at 8.0 unaffected, which is correct |
| 4.7 (chance) | ✅ | `/blight chance` on 5% takeall soil: limed (7.3) 6.0%, unlimed (6.3) 4.0% = ×1.5 exactly |
| 4.9 | ✅ | Rust on rye: spelt beside it stayed at the 0.6% base (host-specific). Rust on spelt: nearby spelt 5.4% / 3.0%, ~1.5% further out (spreads within its crop, falls off with distance) |
| 4.11 | ✅ | LethalDiseases false: cabbage on 100% clubroot soil reached 99% and stayed there for 4 more stages, never died. Set back to true |
| 4.10 | ⏳ | Air dampness vs rain: not run |
| Reload visuals | ✅ | Reported: sick crops look sick straight after a reload |
| Death flicker | ✅ | Reported: no flash of dead grass |
| Dead-crop look | ✅ | Reported: a crop killed by the mod keeps the plant look. Vanilla deaths (eaten, frost, heat) still look like dead grass, as designed |

## ❌ Bug found: disease data lost on quit (fixed, needs retest)
After a restart, the soil reset: clubroot, pH and waterlogging were gone (e.g. a block at clubroot 100% / pH 8.0 came back clean). The world save at quit finished normally. Cause: the mod removed its Harmony patches when the last mod system shut down; the server shuts its mod systems down before its final chunk save, so farmland was saved without the disease data. Earlier restarts looked fine only because those chunks hadn't changed since the last autosave. Fix: patches now stay for the whole process (they're no-ops without the mod), and shutdown logs "[blightblossom] Mod system shutting down". Retested: soil now survives reloads ✅. Plant disease also survives (server: clubroot 75% before and after the 20:28 reload, 65% before and after 20:29).

## ❌ Bug found: sick crops look healthy after a reload (fixed, needs retest)
The data survived but the client showed no symptoms. While a world loads the client gets chunks twice; the old copy unloading removed the new copy's symptom entry (removed by position). Fix: an unload only removes its own entry, and farmland re-registers and redraws its crop once set up.

## ❌ Bug found: crop flashes to dead grass when it dies (fixed, needs retest)
The dead-crop block arrives before its contents (which crop it was), so for a moment it drew as vanilla dead grass. Fix: the client remembers the last sick crop drawn at each spot and keeps drawing it until the contents arrive.

## Change: frost and heat deaths keep the plant look
Frost: blackened (blight look). Heat: scorched (wilt look). Eaten by animals: vanilla stubble.

## 5. First sightings
| # | Result | Notes |
| --- | --- | --- |
| 5.1–5.5 | ✅ | Screenshot: after "Disease discoveries reset", the messages came back for White rot ("on your growing onions") and Clubroot ("on your mature cabbage"), each with its summary and handbook link, in the yellow heading style. The log shows the steps (white rot on onion, reload at 20:52, `/blight discoveries` "Disease discoveries reset"), but the sighting message is shown on the client only, so it wasn't in any log. From this build on, each one is logged in client-main.log as "[blightblossom] First sighting shown" |

## 6. Growing well: harvest bonuses
| # | Result | Notes |
| --- | --- | --- |
| 6.1 | ✅ | Spelt at 75% moisture: 8/8 stages in band, harvest bonus +25% |
| 6.2 | ✅ | Reported: about 25% more grain, seeds unchanged |
| 6.3 | ✅ | Turnip after spelt: "Rotated after grasses", +20% at planting, +45% once grown in band (log). The info-panel line was plain white and easy to miss, so it's now green |
| 6.4 | ✅ | Second turnip: repeats 1, bonus +35% (rotation bonus halved), yellow "fading" line seen |
| 6.5 | ✅ | Reported. Log shows the soybean after turnip (rotated, 10/10 stages in band, +45%); the spelt after it wasn't checked with `/blight info` |
| 6.6 | ✅ | Reported: `/blight info` matches the info panel |
| 6.7 | ⏳ | Strain yield + bonus stacking: do with section 7 |

## 7. Seed strains
| # | Result | Notes |
| --- | --- | --- |
| 7.1 | ✅ | 20,164 patches: resistant 1/153, hardy 1/672, bountiful 1/2016, heirloom 1/5041 (hardy and bountiful a bit rare, within random variation at 30 and 10 hits) |
| 7.2 | ✅ | With ChanceMultiplier 50: `/blight strainhere` "resistant (takeall)", broke it, message "These seeds look unusual: Resistant strain (85% less likely to catch Take-all)" (screenshot). Message restyled to match the disease alert: green bold "Unusual seeds found: Resistant strain", plus a clickable Seed strains handbook link. Check the new look; **set ChanceMultiplier back to 1** |
| 7.3 | ✅ | Reported: resistant rye keeps its strain (seed drops aren't logged) |
| 7.4 | ✅ | Reported: isolated resistant cabbage gave 3 resistant seeds; surrounded one lost the strain (log shows resistant cabbage beside plain cabbage at 21:11) |
| 6.7 | ✅ | Reported: bountiful rye yield and bonus stack |
| 7.5 | ✅ | Fatigue on (2 per area, chance 1): resistant cabbages "(worn out here)", 7 in area |
| 7.6 | ✅ | Hardy cabbages, 11–12 in area, never wore out over two grow-outs |
| 7.7 | ✅ | `/blight fatigue`: "Strain fatigue cleared" |
| Resistance | ✅ | Resistant-vs-clubroot cabbage on 100% clubroot soil: healthy until late, 20% by stage 11 (plain cabbage there: infected at stage 1, died) |

## 8. Saving
| # | Result | Notes |
| --- | --- | --- |
| 8.1–8.3 | ✅ | After the save fix: soil inoculum, pH and plant disease all survived several reloads (see the bug notes above) |
| 8.4 | ✅ | Cabbage at clubroot 95% broken by hand: all 4 neighbours 14% (0.95 × 0.6 × 0.25 = 14.3%), not doubled |
| 8.5 | ✅ | Worn-out resistant cabbages still worn out after the 21:26 reload |

## 9. Fields you're away from
| # | Result | Notes |
| --- | --- | --- |
| 9.1 | ✅ | Spelt planted, away for 2000 h: caught up to 8/8 stages, all in band, +25%, healthy, no errors |
| 9.2 | ✅ | Away from 1 Sep to 8 Feb: no damping-off. One spelt caught grain rust (17%), which fits autumn. The crops died over winter (vanilla frost) |

## ❌ Bug found: vanilla crop deaths left stale disease on the farmland (fixed, needs retest)
After the winter frost killed the spelt, `/blight info` still showed the dead plant's band, stages and "grainrust 17%" on farmland with no crop, and the soil history didn't count it. The mod only heard about crops it killed or that were broken or harvested. Fix: on its regular moisture update, farmland whose crop has gone settles it as a removed crop (disease into the soil, history recorded, crop data cleared).

## 10–13
Skipped by choice: multiplayer (10), existing worlds (11), mods/packs/removal (12) and performance (13) are left to player feedback.

## Still to confirm in game
- Frozen or otherwise vanilla-killed crop: farmland clears the old disease within an in-game hour (bug 4 fix)
- New green "Unusual seeds found" strain message
- Spelt after soybean shows the green "follows Legumes" line (6.5 via `/blight info`)
- 4.10 air dampness rises with rain

## Found while testing
- Strain seeds aren't in the creative menu (by design: a strain is a tag on seeds). `/blight strain` was missing from the checklist; now documented. Confirmed working: "Seeds tagged: resistant (clubroot)".
- New farmland reads 100% moisture whatever water is nearby. Vanilla behaviour: new farmland's first update counts the last 4 days of rain (when open to the sky), then dries 25%/day to the floor. The section 2 numbers are floors, which the info panel didn't show. Added "ground water keeps it at N%" to `/blight info`, and the checklist now says to roof before tilling.
- Tooltip moisture used vanilla's red-to-green colours (wetter = better), which contradicts ideal moisture. Now: white with nothing planted; with a crop that has an ideal band, green in the band, yellow up to 10 points too dry, orange further out or waterlogged. Crops without a band keep vanilla colours; IdealMoistureGrowth off keeps vanilla. Needs an in-game check.
- Disease-killed crops turned into vanilla's generic dead grass. Now drawn as the plant itself in the disease's final "dying" look (same textures as a dying crop). Vanilla deaths (frost, heat, animals) and SymptomTextures off keep the vanilla look. Breaking it still drops what vanilla's dead crop drops. Needs an in-game check; only applies to crops killed after this build.
- Tooltip and `/blight info` can differ by a point or two: the tooltip uses the client's copy, which only syncs on bigger changes. The command reads the server's value.
