using System.Collections.Generic;
using Newtonsoft.Json;

namespace BlightBlossom.Data
{
    /// <summary>A botanical family: the unit that diseases spread within.</summary>
    public class FamilyDef
    {
        /// <summary>Family code, e.g. "brassicas".</summary>
        public string Code;

        /// <summary>
        /// Wildcard patterns matched against a crop's type name (e.g. "cabbage", "corn")
        /// and its full block code (e.g. "pemmican:crop-corn-5"). "*" matches anything.
        /// Lets crops from other mods join a family automatically.
        /// </summary>
        public string[] Patterns = new string[0];

        /// <summary>Farmland moisture band (min, max, 0-1) the family grows best in. Null = no preference.</summary>
        public float[] IdealMoisture;

        /// <summary>
        /// Nutrients (keys "N", "P", "K", on vanilla's 0-100 farmland scale) a ripe crop of this
        /// family leaves in the soil when harvested, released slowly like fertiliser. Legumes fix
        /// nitrogen from the air in their root nodules. Null = none.
        /// </summary>
        public Dictionary<string, float> NutrientReturn;

        /// <summary>
        /// Air temperature band (min, max, degrees C) the family yields best in over its growing
        /// stages. Inside it: up to Growing.ClimateBonus more produce; further outside: less, up to
        /// Growing.ClimatePenalty. Null = no preference.
        /// </summary>
        public float[] IdealTemp;

        /// <summary>
        /// The crop order: family code of the previous crop on the farmland -> extra produce for
        /// this family's first crop after it (0.15 = +15%, negative = worse). Legumes before a
        /// hungry grain, a grain before roots, and so on. Scaled by Growing.OrderMultiplier.
        /// </summary>
        public Dictionary<string, float> After;
    }

    public class FamiliesFile
    {
        public FamilyDef[] Families = new FamilyDef[0];

        /// <summary>Crop patterns whose ideal moisture differs from their family's, e.g. rice.</summary>
        public Dictionary<string, float[]> IdealMoisture = new Dictionary<string, float[]>();

        /// <summary>Crop patterns whose ideal temperature differs from their family's, e.g. peas among the legumes.</summary>
        public Dictionary<string, float[]> IdealTemp = new Dictionary<string, float[]>();

        /// <summary>Crop patterns that should never get diseases (e.g. medicinal plants).</summary>
        public string[] Exclude = new string[0];
    }

    public enum EffectType
    {
        /// <summary>Kills the crop at full severity.</summary>
        Lethal,
        /// <summary>Reduces harvest by severity * MaxYieldLoss.</summary>
        Yield
    }

    /// <summary>Weather / soil window in which a pathogen is active.</summary>
    public class TriggerDef
    {
        public float TempMin = -50;
        public float TempMax = 60;
        /// <summary>Farmland moisture (0-1) needed. 0 = any.</summary>
        public float MoistureMin = 0;
        /// <summary>Farmland moisture (0-1) above which the pathogen stops. 1 = no cap.</summary>
        public float MoistureMax = 1;
        /// <summary>Only active on the first N growth stages (damping-off). 0 = all stages.</summary>
        public int MaxStage = 0;

        /// <summary>
        /// Which moisture MoistureMin/MoistureMax read: "soil" (farmland moisture, for root and
        /// stem diseases) or "air" (damp weather: the region's rainfall plus rain in the last two
        /// days, for leaf diseases that need wet leaves or humid air).
        /// </summary>
        public string MoistureSource = "soil";

        [JsonIgnore] public bool UsesAir => string.Equals(MoistureSource, "air", System.StringComparison.OrdinalIgnoreCase);
    }

    public class PhEffectDef
    {
        /// <summary>At or above this pH, infection chance is multiplied by InfectionMul.</summary>
        public float SuppressAbove = 99;
        public float InfectionMul = 1;
        /// <summary>At or above this pH, soil inoculum decays DecayMul times faster.</summary>
        public float FastDecayAbove = 99;
        public float DecayMul = 1;
        /// <summary>At or above this pH, infection chance is multiplied by WorsenMul (lime makes it worse, e.g. take-all).</summary>
        public float WorsenAbove = 99;
        public float WorsenMul = 1;
    }

    /// <summary>
    /// Suicide germination: right-click empty farmland with one of these and the disease's resting
    /// spores sense a host that isn't there, wake up and starve. Real growers bait white rot with
    /// onion waste or garlic extract on fallow ground. Only works when the soil suits the disease
    /// (its temperature and moisture window), scaled by how well it suits it.
    /// </summary>
    public class BaitDef
    {
        /// <summary>
        /// Item codes (wildcards allowed). Empty = no bait. An array, not a list: the config loader
        /// reuses existing collections, and a list would grow by the saved items on every load.
        /// </summary>
        public string[] Items = new string[0];
        /// <summary>Share of this disease in the soil one use kills (0-1), in ideal conditions.</summary>
        public float Kill = 0;

        [JsonIgnore] public bool Enabled => Kill > 0 && Items != null && Items.Length > 0;
    }

    public class PathogenDef
    {
        public string Code;

        /// <summary>False switches this disease off completely.</summary>
        public bool Enabled = true;

        /// <summary>
        /// Host susceptibility, keyed by "family:&lt;code&gt;" or a crop pattern ("corn", "*wheat*").
        /// Crop patterns override family entries. 0 = not a host.
        /// </summary>
        public Dictionary<string, float> Hosts = new Dictionary<string, float>();

        public EffectType Effect = EffectType.Yield;

        /// <summary>For Yield effects: fraction of produce lost at 100% severity.</summary>
        public float MaxYieldLoss = 0.5f;

        /// <summary>Chance per growth stage that a healthy host catches it with no outside source.</summary>
        public float BaseChance = 0.01f;

        /// <summary>Severity gained per growth stage once infected (before weather/susceptibility).</summary>
        public float Progression = 0.2f;

        /// <summary>How far (blocks) the disease reaches infected neighbours of the same host group.</summary>
        public int NeighbourRadius = 1;

        /// <summary>Weight of each infected neighbour (scaled by its severity).</summary>
        public float NeighbourWeight = 0.15f;

        /// <summary>Does it leave inoculum in the soil?</summary>
        public bool SoilBorne = true;

        /// <summary>Weight of soil inoculum on infection chance.</summary>
        public float SoilWeight = 0.6f;

        /// <summary>Half-life of soil inoculum, in in-game months (scales with the world's month length,
        /// like crop growth does).</summary>
        public float SoilHalfLifeMonths = 3;

        /// <summary>Inoculum deposited into the soil at 100% severity when the plant dies or is harvested.</summary>
        public float SoilDeposit = 0.6f;

        /// <summary>Fraction of that deposit that also spills into adjacent farmland (patch spread).</summary>
        public float SpillToNeighbours = 0.25f;

        /// <summary>
        /// Only crops of the same type spread it to each other (rusts are specialised: wheat rust
        /// doesn't infect maize). Soil and background infection still apply to every host.
        /// </summary>
        public bool HostSpecific = false;

        /// <summary>Extra infection multiplier when the farmland is waterlogged (saturated for days on end).</summary>
        public float WaterloggedMul = 1;

        /// <summary>
        /// Half-life of soil inoculum (in-game months) while the farmland is waterlogged, if shorter
        /// than the usual one: flooding a fallow field drowns the resting spores (white rot sclerotia,
        /// Fusarium wilt). 0 = flooding doesn't help.
        /// </summary>
        public float FloodHalfLifeMonths = 0;

        /// <summary>Items that bait this disease out of empty farmland (see <see cref="BaitDef"/>).</summary>
        public BaitDef Bait = new BaitDef();

        /// <summary>Extra infection multiplier when farmland nitrogen is above 75% (lush growth).</summary>
        public float HighNitrogenMul = 1;

        public TriggerDef Trigger = new TriggerDef();

        public PhEffectDef Ph = new PhEffectDef();

        /// <summary>How sick crops look: wilt, dusting, blight, rust, mosaic or dieback.</summary>
        public string Look = "wilt";

        /// <summary>Hex colour of the spores sick crops give off.</summary>
        public string Color = "#c9a227";

        /// <summary>
        /// What sick crops give off: "spores" (diseases that sporulate on leaves and travel in the
        /// air), "insects" (virus vectors such as whitefly) or "none" (root and soil diseases).
        /// </summary>
        public string Particles = "none";

        [JsonIgnore] public string LangName => "blightblossom:pathogen-" + Code;
    }

    public class PathogensFile
    {
        public PathogenDef[] Pathogens = new PathogenDef[0];
    }
}

namespace BlightBlossom.Data
{
    public class StrainDef
    {
        public string Code;
        /// <summary>False means this strain is never found.</summary>
        public bool Enabled = true;
        /// <summary>1 in N wild crop patches.</summary>
        public float Odds = 1000;
        /// <summary>Resistant and Heirloom protect most against one named disease.</summary>
        public bool HasNamedDisease;
        public float NamedDiseaseMul = 1;
        public float OtherDiseaseMul = 1;
        public float YieldMul = 1;
        /// <summary>
        /// Can the local disease adapt to it (strain fatigue)? True for single-gene resistance, which
        /// pathogens overcome quickly; false for broad, many-gene resistance, which lasts.
        /// </summary>
        public bool Fatigues = true;
        public string Color = "#e0b23c";
    }

    public class StrainsFile
    {
        /// <summary>Strain types. Propagation, fatigue and patch size live in the mod config (Strains section).</summary>
        public StrainDef[] Strains = new StrainDef[0];

        /// <summary>
        /// Crops that cross-pollinate (by wind or insects). Their strain seed only stays true if no
        /// plain plants of the same crop grow nearby. All other crops self-pollinate or are grown
        /// from cuttings, and always keep their strain. Wildcards allowed.
        /// </summary>
        public string[] Outcrossing = new string[0];
    }
}
