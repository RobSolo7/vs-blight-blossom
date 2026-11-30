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
    }

    public class FamiliesFile
    {
        public FamilyDef[] Families = new FamilyDef[0];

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
    }

    public class PhEffectDef
    {
        /// <summary>At or above this pH, infection chance is multiplied by InfectionMul.</summary>
        public float SuppressAbove = 99;
        public float InfectionMul = 1;
        /// <summary>At or above this pH, soil inoculum decays DecayMul times faster.</summary>
        public float FastDecayAbove = 99;
        public float DecayMul = 1;
    }

    public class PathogenDef
    {
        public string Code;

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

        /// <summary>Extra infection multiplier when farmland moisture is above 80% (waterlogging).</summary>
        public float WaterloggedMul = 1;

        /// <summary>Extra infection multiplier when farmland nitrogen is above 75% (lush growth).</summary>
        public float HighNitrogenMul = 1;

        public TriggerDef Trigger = new TriggerDef();

        public PhEffectDef Ph = new PhEffectDef();

        /// <summary>How sick crops look: wilt, dusting, blight, rust, mosaic or dieback.</summary>
        public string Look = "wilt";

        /// <summary>Hex colour of the spores sick crops give off.</summary>
        public string Color = "#c9a227";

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
        /// <summary>1 in N wild crop patches.</summary>
        public float Odds = 1000;
        /// <summary>Resistant and Heirloom protect most against one named disease.</summary>
        public bool HasNamedDisease;
        public float NamedDiseaseMul = 1;
        public float OtherDiseaseMul = 1;
        public float YieldMul = 1;
        public string Color = "#e0b23c";
    }

    public class StrainPropagation
    {
        /// <summary>Strain seeds from a healthy, fully grown plant.</summary>
        public int Seeds = 2;
        public float ExtraSeedChance = 0.5f;
        /// <summary>A plant that ever reached this severity gives plain seed.</summary>
        public float LoseAtSeverity = 0.5f;
    }

    public class StrainFatigue
    {
        public int PlantsPerArea = 64;
        public int AreaChunks = 3;
        public float ChancePerHarvest = 0.1f;
        public float Years = 2;
    }

    public class StrainsFile
    {
        public int PatchSize = 8;
        public StrainDef[] Strains = new StrainDef[0];
        public StrainPropagation Propagation = new StrainPropagation();
        public StrainFatigue Fatigue = new StrainFatigue();
    }
}
