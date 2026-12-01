using System;
using System.Collections.Generic;
using System.Linq;
using BlightBlossom.Data;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace BlightBlossom.Strains
{
    /// <summary>
    /// The strain definitions (config/strains.json) and helpers for strain seeds.
    /// Loaded lazily on whichever side first needs it.
    /// </summary>
    public static class StrainCatalog
    {
        public const string AttrStrain = "blightblossomStrain";
        public const string AttrDisease = "blightblossomStrainDisease";

        static StrainsFile file;
        static Dictionary<string, StrainDef> byCode = new Dictionary<string, StrainDef>();

        public static StrainsFile File => file;

        public static void Load(ICoreAPI api)
        {
            try
            {
                file = api.Assets.Get(new AssetLocation(BlightBlossomModSystem.ModId, "config/strains.json")).ToObject<StrainsFile>();
            }
            catch (Exception e)
            {
                api.Logger.Error("[blightblossom] Could not read strains.json: {0}", e.Message);
                file = new StrainsFile();
            }
            ApplyConfig(api, BlightBlossomModSystem.Instance?.Config);
            byCode = file.Strains.ToDictionary(s => s.Code);
        }

        /// <summary>Applies the StrainTypes section of the mod config on top of the mod defaults (and lists every strain there).</summary>
        public static void ApplyConfig(ICoreAPI api, BlightConfig config)
        {
            if (config == null || file == null) return;
            config.StrainTypes ??= new Dictionary<string, Newtonsoft.Json.Linq.JObject>();
            try
            {
                var unknown = BlightConfig.MergeEntries(config.StrainTypes, file.Strains, s => s.Code, "Code", "Color");
                foreach (var u in unknown) api?.Logger.Warning("[blightblossom] Config StrainTypes has '{0}', which is not a strain. Ignored.", u);
            }
            catch (Exception e)
            {
                api?.Logger.Error("[blightblossom] Could not apply StrainTypes from the config: {0}", e.Message);
            }
            byCode = file.Strains.ToDictionary(s => s.Code);
        }

        /// <summary>For tests and tools: use these definitions directly.</summary>
        public static void Set(StrainsFile f)
        {
            file = f ?? new StrainsFile();
            byCode = file.Strains.ToDictionary(s => s.Code);
        }

        public static void EnsureLoaded(ICoreAPI api)
        {
            if (file == null) Load(api);
        }

        public static StrainDef Get(string code) => code != null && byCode.TryGetValue(code, out var d) ? d : null;

        public static IEnumerable<StrainDef> All => file?.Strains ?? Enumerable.Empty<StrainDef>();

        // ---------------------------------------------------------------- seed stacks

        public static bool TryGetStrain(ItemStack stack, out string strain, out string disease)
        {
            strain = stack?.Attributes?.GetString(AttrStrain);
            disease = stack?.Attributes?.GetString(AttrDisease);
            return !string.IsNullOrEmpty(strain);
        }

        public static void Tag(ItemStack stack, string strain, string disease)
        {
            if (stack == null) return;
            if (string.IsNullOrEmpty(strain))
            {
                stack.Attributes.RemoveAttribute(AttrStrain);
                stack.Attributes.RemoveAttribute(AttrDisease);
                return;
            }
            stack.Attributes.SetString(AttrStrain, strain);
            if (!string.IsNullOrEmpty(disease)) stack.Attributes.SetString(AttrDisease, disease);
            else stack.Attributes.RemoveAttribute(AttrDisease);
        }

        public static bool IsSeed(ItemStack stack)
        {
            var path = stack?.Collectible?.Code?.Path ?? "";
            return path.StartsWith("seeds-") || path.StartsWith("seed-") || stack?.Collectible is Vintagestory.GameContent.ItemPlantableSeed;
        }

        // ---------------------------------------------------------------- effects

        /// <summary>Multiplier on infection chance for a plant of this strain.</summary>
        public static float DiseaseMul(string strain, string strainDisease, string pathogen, bool worn)
        {
            var d = Get(strain);
            if (d == null || worn) return 1f;
            if (d.HasNamedDisease && pathogen == strainDisease) return d.NamedDiseaseMul;
            return d.HasNamedDisease ? d.OtherDiseaseMul : d.NamedDiseaseMul;
        }

        public static float YieldMul(string strain) => Get(strain)?.YieldMul ?? 1f;

        /// <summary>Can the local disease adapt to this strain? (Single-gene resistance: yes. Broad resistance: no.)</summary>
        public static bool Fatigues(string strain) => Get(strain)?.Fatigues ?? false;

        /// <summary>Does this crop cross-pollinate (so its strain needs isolating from plain plants)?</summary>
        public static bool IsOutcrossing(string cropType)
        {
            if (string.IsNullOrEmpty(cropType) || file?.Outcrossing == null) return false;
            foreach (var pat in file.Outcrossing)
                if (Disease.Wildcard.Match(pat, cropType)) return true;
            return false;
        }

        /// <summary>
        /// Chance a cross-pollinating strain plant's seed comes out plain: the share of pollen around
        /// it from other plants of the same crop that aren't its strain (its own flowers count once).
        /// </summary>
        public static float CrossPollinationLoss(int sameStrainNeighbours, int otherNeighbours)
        {
            if (otherNeighbours <= 0) return 0;
            return otherNeighbours / (float)(otherNeighbours + Math.Max(0, sameStrainNeighbours) + 1);
        }

        // ---------------------------------------------------------------- text

        public static string Name(string strain) => Lang.Get("blightblossom:strain-" + strain);

        static string Pct(float mul) => Math.Round(Math.Abs(1 - mul) * 100).ToString("0") + "%";

        /// <summary>One line per effect, e.g. "85% less likely to catch Clubroot".</summary>
        public static List<string> Describe(string strain, string disease)
        {
            var lines = new List<string>();
            var d = Get(strain);
            if (d == null) return lines;
            string diseaseName = string.IsNullOrEmpty(disease) ? "?" : Lang.Get("blightblossom:pathogen-" + disease);

            if (d.HasNamedDisease && d.NamedDiseaseMul < 1)
                lines.Add(Lang.Get("blightblossom:strain-effect-named", Pct(d.NamedDiseaseMul), diseaseName));
            float other = d.HasNamedDisease ? d.OtherDiseaseMul : d.NamedDiseaseMul;
            if (other < 1) lines.Add(Lang.Get("blightblossom:strain-effect-all", Pct(other)));
            if (d.YieldMul > 1) lines.Add(Lang.Get("blightblossom:strain-effect-moreyield", Pct(d.YieldMul)));
            if (d.YieldMul < 1) lines.Add(Lang.Get("blightblossom:strain-effect-lessyield", Pct(d.YieldMul)));
            return lines;
        }
    }
}
