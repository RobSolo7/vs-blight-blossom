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
