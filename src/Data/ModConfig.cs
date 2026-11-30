using System.Collections.Generic;

namespace BlightBlossom.Data
{
    /// <summary>User config, saved to VintagestoryData/ModConfig/blightblossom.json.</summary>
    public class BlightConfig
    {
        public string _comment = "Blight & Blossom settings. Delete this file to restore defaults.";

        /// <summary>Multiplies every infection chance. 0 disables new infections.</summary>
        public float DiseaseRateMultiplier = 1f;

        /// <summary>Multiplies how fast infected plants get worse.</summary>
        public float ProgressionMultiplier = 1f;

        /// <summary>If false, lethal diseases stop at 99% and only cut yield.</summary>
        public bool LethalDiseases = true;

        /// <summary>Multiplies every soil half-life. 0.5 = soil clears twice as fast.</summary>
        public float SoilPersistenceMultiplier = 1f;

        /// <summary>Pathogen codes to switch off, e.g. ["whiterot"].</summary>
        public List<string> DisabledPathogens = new List<string>();

        /// <summary>Extra crop patterns per family, for crops from mods not covered by default.
        /// Example: { "nightshades": ["*eggplant*"] }</summary>
        public Dictionary<string, List<string>> ExtraFamilyPatterns = new Dictionary<string, List<string>>();

        /// <summary>Extra crop patterns that should never get diseases.</summary>
        public List<string> ExtraExcludedCrops = new List<string>();

        /// <summary>Starting pH for farmland that has never been limed.</summary>
        public float DefaultSoilPh = 6.3f;

        /// <summary>pH added per crushed lime.</summary>
        public float LimePhPerUse = 0.5f;

        public float MaxSoilPh = 8.0f;

        /// <summary>pH lost per in-game year as lime leaches out.</summary>
        public float PhDriftPerYear = 0.5f;

        /// <summary>Above this pH, phosphorus-feeding crops grow slower (over-liming).</summary>
        public float OverLimePh = 7.5f;

        /// <summary>Chance to skip a growth stage for P crops on over-limed soil.</summary>
        public float OverLimeGrowthPenalty = 0.2f;

        /// <summary>Item codes accepted as lime (wildcards allowed).</summary>
        public List<string> LimeItems = new List<string> { "game:lime" };

        /// <summary>Wild crop patches can carry seed strains.</summary>
        public bool StrainsEnabled = true;

        /// <summary>Multiplies the chance of every strain. 2 = twice as common, 0.5 = half.</summary>
        public float StrainChanceMultiplier = 1f;

        /// <summary>Client: sick crops give off disease-coloured particles (Light severity and up).</summary>
        public bool SymptomParticles = true;

        /// <summary>Client: sick crops turn yellow-brown as severity rises.</summary>
        public bool SymptomTint = true;

        /// <summary>Log which crops were assigned to which family at startup.</summary>
        public bool LogCropAssignments = true;
    }
}
