using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;

namespace BlightBlossom.Data
{
    /// <summary>
    /// User config, saved to VintagestoryData/ModConfig/blightblossom.json.
    /// Every setting is explained in docs/CONFIG.md. The Pathogens and StrainTypes sections are
    /// filled in from the mod's own data the first time the game starts, so every disease and
    /// strain shows up there ready to edit.
    /// </summary>
    public class BlightConfig
    {
        public string _readme = "Blight & Blossom settings. Every option is explained at https://github.com/RobSolo7/vs-blight-blossom/blob/main/docs/CONFIG.md . Restart the game (or server) after editing. Delete this file to restore all defaults; delete one entry under Pathogens or StrainTypes to reset just that one.";

        /// <summary>Bumped when the layout changes. Don't edit.</summary>
        public int ConfigVersion = 5;

        public DiseaseSettings Disease = new DiseaseSettings();
        public SoilSettings Soil = new SoilSettings();
        public LimeSettings Lime = new LimeSettings();
        public StrainSettings Strains = new StrainSettings();
        public VisualSettings Visuals = new VisualSettings();
        public IrrigationSettings Irrigation = new IrrigationSettings();
        public GrowingSettings Growing = new GrowingSettings();
        public CropSettings Crops = new CropSettings();

        /// <summary>Per-disease settings, keyed by pathogen code. Filled from pathogens.json on first start.</summary>
        public Dictionary<string, JObject> Pathogens = new Dictionary<string, JObject>();

        /// <summary>Per-strain settings, keyed by strain code. Filled from strains.json on first start.</summary>
        public Dictionary<string, JObject> StrainTypes = new Dictionary<string, JObject>();

        /// <summary>Log which crops were assigned to which family at startup.</summary>
        public bool LogCropAssignments = true;

        // ------------------------------------------------------------------ defaults + overrides

        static readonly JsonSerializer serializer = JsonSerializer.Create(new JsonSerializerSettings
        {
            Converters = { new StringEnumConverter() },
            ObjectCreationHandling = ObjectCreationHandling.Reuse
        });

        /// <summary>
        /// For each definition: apply the user's entry on top of the mod default, then write the
        /// full, merged entry back so every field (including ones added in later versions) is listed.
        /// Returns the codes in the config that matched nothing (typos, removed entries).
        /// </summary>
        public static List<string> MergeEntries<T>(Dictionary<string, JObject> entries, IEnumerable<T> defs,
            Func<T, string> code, params string[] hiddenFields)
        {
            var seen = new HashSet<string>();
            foreach (var def in defs)
            {
                string key = code(def);
                seen.Add(key);
                if (entries.TryGetValue(key, out var user) && user != null)
                {
                    using (var reader = user.CreateReader()) serializer.Populate(reader, def);
                }
                var full = JObject.FromObject(def, serializer);
                foreach (var f in hiddenFields) full.Remove(f);
                entries[key] = full;
            }
            return entries.Keys.Where(k => !seen.Contains(k)).ToList();
        }
    }

    public class DiseaseSettings
    {
        /// <summary>Multiplies every infection chance. 0 = no new infections, 2 = twice as many.</summary>
        public float RateMultiplier = 1f;

        /// <summary>Multiplies how fast infected plants get worse.</summary>
        public float ProgressionMultiplier = 1f;

        /// <summary>If false, lethal diseases stop at 99% and only cut yield.</summary>
        public bool LethalDiseases = true;

        /// <summary>Multiplies the harvest lost to yield-reducing diseases. 0 = disease never costs produce.</summary>
        public float YieldLossMultiplier = 1f;

        /// <summary>Produce lost at 100% severity if a plant with a lethal disease is harvested before it dies.</summary>
        public float LethalHarvestYieldLoss = 0.8f;

        /// <summary>Highest chance (0-1) a plant can catch a disease in one growth stage, however bad things are.</summary>
        public float MaxInfectionChance = 0.95f;

        /// <summary>Severity a plant starts at when it first catches a disease.</summary>
        public float StartingSeverity = 0.05f;

        /// <summary>Even in bad weather for the disease, an infected plant still worsens at least this fraction of normal speed.</summary>
        public float MinProgressionInBadWeather = 0.3f;

        /// <summary>How many °C outside a disease's temperature range it fades out over.</summary>
        public float TemperatureFadeDegrees = 5f;

        /// <summary>Farmland moisture (0-1) above which soil is saturated.</summary>
        public float WaterloggedAbove = 0.8f;

        /// <summary>In-game days soil must stay saturated before it counts as waterlogged. 0 = straight away.</summary>
        public float WaterloggedAfterDays = 3f;

        /// <summary>Farmland nitrogen (0-100) above which growth counts as lush.</summary>
        public float HighNitrogenAbove = 75f;

        /// <summary>Multiplies how strongly sick neighbours spread disease.</summary>
        public float NeighbourSpreadMultiplier = 1f;

        /// <summary>Neighbours below this severity don't spread disease.</summary>
        public float NeighbourMinSeverity = 0.1f;

        /// <summary>Severity at which symptoms show (info panel, tint and particles). Below this an infection is hidden.</summary>
        public float SymptomsShowAt = 0.25f;

        /// <summary>Severity counted as Heavy.</summary>
        public float HeavyAt = 0.5f;

        /// <summary>Severity counted as Dying.</summary>
        public float DyingAt = 0.85f;
    }

    public class SoilSettings
    {
        /// <summary>Multiplies every soil half-life. 0.5 = soil clears twice as fast.</summary>
        public float PersistenceMultiplier = 1f;

        /// <summary>Multiplies how much infected soil adds to the chance of catching a disease.</summary>
        public float InfectionMultiplier = 1f;

        /// <summary>Multiplies how much disease a sick plant leaves in the soil.</summary>
        public float DepositMultiplier = 1f;

        /// <summary>Multiplies how much of that spills into neighbouring farmland.</summary>
        public float SpillMultiplier = 1f;

        /// <summary>Soil disease below this level is cleared completely.</summary>
        public float ClearBelow = 0.002f;

        /// <summary>Soil disease below this level is not shown in the info panel.</summary>
        public float ShowInInfoAbove = 0.02f;
    }

    public class LimeSettings
    {
        /// <summary>Item codes accepted as lime (wildcards allowed). Empty = lime does nothing.</summary>
        public List<string> Items = new List<string> { "game:lime" };

        /// <summary>Starting pH for farmland that has never been limed.</summary>
        public float DefaultSoilPh = 6.3f;

        /// <summary>pH added per lime.</summary>
        public float PhPerUse = 0.5f;

        /// <summary>Lime can't raise pH above this.</summary>
        public float MaxPh = 8.0f;

        /// <summary>pH lost per in-game year as lime leaches out (never below DefaultSoilPh).</summary>
        public float PhDriftPerYear = 0.5f;

        /// <summary>Above this pH, phosphorus-feeding crops grow slower (over-liming).</summary>
        public float OverLimePh = 7.5f;

        /// <summary>Chance (0-1) to skip a growth stage for phosphorus crops on over-limed soil. 0 = no penalty.</summary>
        public float OverLimeGrowthPenalty = 0.2f;
    }

    public class StrainSettings
    {
        /// <summary>Wild crop patches can carry seed strains.</summary>
        public bool Enabled = true;

        /// <summary>Multiplies the chance of every strain. 2 = twice as common, 0.5 = half.</summary>
        public float ChanceMultiplier = 1f;

        /// <summary>Tell the player in chat when they find a strain.</summary>
        public bool FoundMessage = true;

        /// <summary>Wild patch size in blocks. Every wild crop of one type inside a square this big shares a strain.</summary>
        public int PatchSize = 8;

        /// <summary>Strain seeds from a healthy, fully grown plant.</summary>
        public int SeedsPerHarvest = 2;

        /// <summary>Chance (0-1) of one more strain seed on top.</summary>
        public float ExtraSeedChance = 0.5f;

        /// <summary>
        /// Cross-pollinating crops (rye, maize, brassicas, cucurbits, onions, carrots, beets...) lose
        /// their strain if plain plants of the same crop grow nearby: their seed comes out plain.
        /// Self-pollinating crops always breed true.
        /// </summary>
        public bool CrossPollination = true;

        /// <summary>Blocks around a cross-pollinating strain plant that count as its pollen neighbours.</summary>
        public int CrossPollinationRadius = 3;

        /// <summary>Overused strains stop protecting for a while.</summary>
        public bool FatigueEnabled = true;

        /// <summary>Plants of one strain allowed in an area before the local disease can adapt.</summary>
        public int FatiguePlantsPerArea = 64;

        /// <summary>Area size, in chunks (32 blocks) per side.</summary>
        public int FatigueAreaChunks = 3;

        /// <summary>Chance (0-1) per harvest, once over the limit, that the disease adapts.</summary>
        public float FatigueChancePerHarvest = 0.1f;

        /// <summary>In-game years the strain stops protecting in that area.</summary>
        public float FatigueYears = 2f;
    }

    public class IrrigationSettings
    {
        /// <summary>
        /// Replace vanilla's water rule with the mod's: water blocks add up (a channel waters far
        /// more than a single block), distance is real distance, and the water's height decides
        /// how wet the soil can get. False = vanilla behaviour.
        /// </summary>
        public bool RealisticWater = true;

        /// <summary>How much each nearby water block adds.</summary>
        public float Strength = 0.4f;

        /// <summary>
        /// How quickly a water block's effect fades with distance, in blocks. Higher = water reaches
        /// further. Soil water moves sideways over metres, so a field between two channels up to 10
        /// blocks apart is watered evenly (within a few points), and how deep the water sits decides how wet.
        /// </summary>
        public float Reach = 5f;

        /// <summary>Furthest a water block can wet farmland, in blocks.</summary>
        public int MaxDistance = 8;

        /// <summary>Highest moisture from water above the farmland (a raised pond or canal): can flood it.</summary>
        public float MaxRaised = 1.0f;

        /// <summary>Highest moisture from water level with the farmland: the water table is in the root zone (about 90%, waterlogged: rice paddies).</summary>
        public float MaxLevel = 0.95f;

        /// <summary>Highest moisture from water one block below the farmland: moist but drained, near field capacity (about 65% across a field).</summary>
        public float MaxSunken = 0.68f;

        /// <summary>Highest moisture from water two blocks below: capillary rise only (about 45% across a field; rain does the rest).</summary>
        public float MaxDeep = 0.47f;

        /// <summary>
        /// In-game hours between rescans of the water around a farmland block, on average: each block
        /// waits a random 50-150% of it so a farm's blocks don't all rescan at once. Water dug or
        /// drained nearby takes about this long to show, as a real water table takes hours to respond.
        /// </summary>
        public float RecheckHours = 3f;

        /// <summary>
        /// Watertight blocks hold ground water back: water whose straight path to the farmland, at the
        /// water's own level, crosses a full block of built masonry (cobble, stone bricks, polished rock,
        /// brick, fired clay, metal, glass) doesn't count. One block of wall is enough. Natural rock
        /// and ore, soil, gravel, sand, wood and plants let it through. False = water seeps through anything.
        /// </summary>
        public bool WallsBlockWater = true;

        /// <summary>
        /// What's under the farmland decides how fast water above field capacity drains away.
        /// Gravel or sand with an outlet below drains freely; farmland straight on stone, masonry
        /// or raw clay drains poorly. Never lowers the ground-water floor. False = every field
        /// drains like soil (vanilla drying).
        /// </summary>
        public bool SubsoilDrainage = true;

        /// <summary>Moisture the soil holds against drainage (field capacity). Only water above this (and above the ground-water floor) drains faster or slower.</summary>
        public float FieldCapacity = 0.7f;

        /// <summary>How fast excess water drains from free-draining farmland (gravel or sand below, with an outlet), relative to vanilla drying. 2.5 = 100% to 70% in about half a day.</summary>
        public float FreeDrainingRate = 2.5f;

        /// <summary>How fast excess water drains from farmland straight on a watertight block (stone, masonry, raw clay), relative to vanilla drying. 0.5 = half speed.</summary>
        public float PoorlyDrainedRate = 0.5f;
    }

    public class GrowingSettings
    {
        /// <summary>
        /// Crops grow at full speed inside their ideal moisture band (families.json idealMoisture),
        /// slower when the soil is drier (drought stress) or wetter (roots short of air). Replaces
        /// vanilla's curve, where wetter is always faster. False = vanilla growth speed.
        /// </summary>
        public bool IdealMoistureGrowth = true;

        /// <summary>Growth lost per 0.1 of moisture below the crop's band (0.1 = 10% slower).</summary>
        public float DroughtSlowdown = 0.2f;

        /// <summary>
        /// Growth speed while waterlogged (soaked for days), for crops whose band stops short of
        /// saturation. Brief soaking after rain does no harm: free-draining soil empties in a day or two.
        /// </summary>
        public float WaterloggedGrowth = 0.5f;

        /// <summary>Slowest a crop grows from too much or too little water (vanilla still stops growth below 10% moisture).</summary>
        public float MinGrowth = 0.25f;

        // Harvest modifiers. They add up (0.1 = +10% produce, -0.1 = -10%), then the total is capped
        // by MaxHarvestBonus and MaxHarvestLoss. Being in the ideal moisture band is the norm (no
        // bonus): the reward is for rotating in a good order and growing a crop where it belongs.

        /// <summary>Extra produce for a plant that spent every growth stage in its ideal moisture band. 0 by default: being in the band is the norm.</summary>
        public float IdealMoistureBonus = 0f;

        /// <summary>Produce lost by a plant that spent every growth stage outside its ideal moisture band (0.2 = -20%). Partial time, partial loss.</summary>
        public float OutOfBandYieldLoss = 0.2f;

        /// <summary>
        /// Extra produce for the first crop after the farmland grew a different family (the
        /// break-crop effect). It halves with each repeat of the same family on that block.
        /// </summary>
        public float RotationBonus = 0.1f;

        /// <summary>A further bonus when that previous crop was a legume. 0 by default: the crop order (families.json "after") covers legumes now.</summary>
        public float AfterLegumeBonus = 0f;

        /// <summary>Multiplies the crop order effects in families.json ("after": a good or poor crop to follow). 0 = off.</summary>
        public float OrderMultiplier = 1f;

        /// <summary>
        /// Soil fatigue: produce lost per earlier crop of the same family in a row on that farmland
        /// (0.1 = the second crop -10%, the third -20%...), up to FatigueMax. Pests, root exudates and
        /// soil microbes build up under one family; a crop of another family resets it.
        /// </summary>
        public float FatigueStep = 0.05f;
        public float FatigueMax = 0.3f;

        /// <summary>
        /// Region: extra produce for a crop whose growth stages all fell inside its ideal air
        /// temperature (families.json idealTemp), and the most lost when they fell far outside it.
        /// A stage counts fully inside the band, nothing at ClimateFade degrees outside, and fully
        /// against at twice that. 0 = off.
        /// </summary>
        public float ClimateBonus = 0.15f;
        public float ClimatePenalty = 0.25f;
        public float ClimateFade = 4f;

        /// <summary>Most a harvest can gain (0.4 = +40%) and lose (0.6 = -60%) from all the modifiers above together.</summary>
        public float MaxHarvestBonus = 0.5f;
        public float MaxHarvestLoss = 0.6f;

        /// <summary>
        /// Multiplies the nutrients a ripe harvest leaves in the soil (families.json nutrientReturn:
        /// legumes return nitrogen, as their root nodules fix it from the air). Released slowly,
        /// like fertiliser. 0 = off (vanilla: legumes add nothing).
        /// </summary>
        public float NutrientReturnMultiplier = 1f;
    }

    public class VisualSettings
    {
        /// <summary>Sick crops give off disease-coloured particles.</summary>
        public bool Particles = true;

        /// <summary>Multiplies how many particles sick crops give off.</summary>
        public float ParticleAmount = 1f;

        /// <summary>Blocks from the player within which crops give off particles.</summary>
        public float ParticleRange = 48f;

        /// <summary>Milliseconds between particle updates.</summary>
        public int ParticleIntervalMs = 300;

        /// <summary>Sick crops change colour and show the disease's symptoms.</summary>
        public bool SymptomTextures = true;

        /// <summary>A chat message, with a link to the handbook page, the first time you see each disease.</summary>
        public bool DiscoveryMessages = true;

        /// <summary>Blocks from the player within which a sick crop counts as seen.</summary>
        public float DiscoveryRange = 12f;
    }

    public class CropSettings
    {
        /// <summary>
        /// Extra crop patterns per family, for crops from mods that aren't covered by default.
        /// Example: { "nightshades": ["*eggplant*"] }
        /// </summary>
        public Dictionary<string, List<string>> ExtraFamilyPatterns = new Dictionary<string, List<string>>();

        /// <summary>Extra crop patterns that should never get diseases.</summary>
        public List<string> ExtraExcludedCrops = new List<string>();
    }
}
