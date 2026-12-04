using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using BlightBlossom.Data;
using Vintagestory.API.Common;

namespace BlightBlossom.Disease
{
    public class CropInfo
    {
        public Block Block;
        /// <summary>Crop type name, e.g. "cabbage", "corn".</summary>
        public string TypeName;
        /// <summary>Family code, or null if the crop is not in any family (no diseases).</summary>
        public string Family;
        /// <summary>Ideal farmland moisture band; NaN if the crop has none (vanilla growth).</summary>
        public float IdealMin = float.NaN, IdealMax = float.NaN;
        public bool HasBand => !float.IsNaN(IdealMin);
        /// <summary>N, P, K a ripe harvest leaves in the soil (families.json nutrientReturn); null = none.</summary>
        public float[] NutrientReturn;
        /// <summary>Air temperature band (degrees C) it yields best in; NaN if none.</summary>
        public float TempMin = float.NaN, TempMax = float.NaN;
        public bool HasTemp => !float.IsNaN(TempMin);
    }

    /// <summary>Works out which family every crop block (vanilla or modded) belongs to.</summary>
    public class CropRegistry
    {
        readonly Dictionary<int, CropInfo> byBlockId = new Dictionary<int, CropInfo>();
        readonly List<(string family, string pattern)> patterns = new List<(string, string)>();
        readonly List<string> excludes = new List<string>();
        readonly Dictionary<string, float[]> familyBands = new Dictionary<string, float[]>();
        readonly Dictionary<string, float[]> familyReturns = new Dictionary<string, float[]>();
        readonly List<(string pattern, float[] band)> cropBands = new List<(string, float[])>();
        readonly Dictionary<string, float[]> familyTemps = new Dictionary<string, float[]>();
        readonly List<(string pattern, float[] band)> cropTemps = new List<(string, float[])>();
        readonly Dictionary<string, Dictionary<string, float>> familyAfter = new Dictionary<string, Dictionary<string, float>>();
        readonly Dictionary<string, CropInfo> byType = new Dictionary<string, CropInfo>();

        public IEnumerable<CropInfo> All => byBlockId.Values;

        public CropRegistry(FamiliesFile families, BlightConfig config)
        {
            excludes.AddRange(families.Exclude);
            excludes.AddRange(config.Crops.ExtraExcludedCrops);

            // Config-supplied patterns are checked first so players can re-home a crop.
            foreach (var kv in config.Crops.ExtraFamilyPatterns)
                foreach (var p in kv.Value) patterns.Add((kv.Key, p));
            foreach (var fam in families.Families)
            {
                foreach (var p in fam.Patterns) patterns.Add((fam.Code, p));
                if (fam.IdealMoisture?.Length == 2) familyBands[fam.Code] = fam.IdealMoisture;
                var npk = NutrientArray(fam.NutrientReturn);
                if (npk != null) familyReturns[fam.Code] = npk;
                if (fam.IdealTemp?.Length == 2) familyTemps[fam.Code] = fam.IdealTemp;
                if (fam.After != null) familyAfter[fam.Code] = fam.After;
            }
            foreach (var kv in families.IdealTemp ?? new Dictionary<string, float[]>())
                if (kv.Value?.Length == 2) cropTemps.Add((kv.Key, kv.Value));
            foreach (var kv in families.IdealMoisture ?? new Dictionary<string, float[]>())
                if (kv.Value?.Length == 2) cropBands.Add((kv.Key, kv.Value));
        }

        /// <summary>{"N": 15} -> [15, 0, 0] (vanilla's nutrient order N, P, K); null if nothing positive.</summary>
        public static float[] NutrientArray(Dictionary<string, float> map)
        {
            if (map == null) return null;
            var a = new float[3];
            foreach (var kv in map)
            {
                int i = "NPK".IndexOf((kv.Key ?? "").Trim().ToUpperInvariant());
                if (i >= 0 && kv.Key.Trim().Length == 1) a[i] = System.Math.Max(0, kv.Value);
            }
            return a.Any(v => v > 0) ? a : null;
        }

        static readonly Regex trailingStage = new Regex("-\\d+$", RegexOptions.Compiled);

        public static string GetTypeName(Block block)
        {
            string type = block.Variant?["type"];
            if (!string.IsNullOrEmpty(type)) return type;

            string path = block.Code.Path;
            if (path.StartsWith("crop-")) path = path.Substring(5);
            return trailingStage.Replace(path, "");
        }

        public CropInfo Register(Block block)
        {
            string type = GetTypeName(block);
            string full = block.Code.ToString();

            string family = null;
            if (!excludes.Any(e => Wildcard.Match(e, type) || Wildcard.Match(e, full)))
            {
                foreach (var (fam, pat) in patterns)
                {
                    if (Wildcard.Match(pat, type) || Wildcard.Match(pat, full)) { family = fam; break; }
                }
            }

            var info = new CropInfo { Block = block, TypeName = type, Family = family };
            if (family != null)
            {
                float[] band = null;
                foreach (var (pat, b) in cropBands)
                    if (Wildcard.Match(pat, type) || Wildcard.Match(pat, full)) { band = b; break; }
                if (band == null) familyBands.TryGetValue(family, out band);
                if (band != null) { info.IdealMin = band[0]; info.IdealMax = band[1]; }
                familyReturns.TryGetValue(family, out info.NutrientReturn);
                float[] temp = null;
                foreach (var (pat, b) in cropTemps)
                    if (Wildcard.Match(pat, type) || Wildcard.Match(pat, full)) { temp = b; break; }
                if (temp == null) familyTemps.TryGetValue(family, out temp);
                if (temp != null) { info.TempMin = temp[0]; info.TempMax = temp[1]; }
            }
            byBlockId[block.BlockId] = info;
            if (!byType.ContainsKey(type)) byType[type] = info;
            return info;
        }

        /// <summary>The crop order: extra produce (0.15 = +15%, negative = worse) for a crop of this family after one of prev.</summary>
        public float OrderEffect(string prevFamily, string family)
        {
            if (prevFamily == null || family == null || prevFamily == family) return 0;
            return familyAfter.TryGetValue(family, out var after) && after.TryGetValue(prevFamily, out var v) ? v : 0;
        }

        /// <summary>
        /// How well one growth stage's air temperature suits a crop: 1 inside its band, falling to 0
        /// at fade degrees outside and to -1 at twice that.
        /// </summary>
        public static float ClimateScore(float temp, float min, float max, float fade)
        {
            float dist = temp < min ? min - temp : temp > max ? temp - max : 0;
            return System.Math.Max(-1f, 1f - dist / System.Math.Max(0.1f, fade));
        }

        /// <summary>Any registered crop block of this type (e.g. "cabbage"), or null.</summary>
        public CropInfo ByType(string typeName)
            => typeName != null && byType.TryGetValue(typeName, out var info) ? info : null;

        public CropInfo Get(Block block)
        {
            if (block == null) return null;
            return byBlockId.TryGetValue(block.BlockId, out var info) ? info : null;
        }

        /// <summary>Susceptibility of a crop to a pathogen (0 = not a host).</summary>
        public static float Susceptibility(PathogenDef p, CropInfo crop)
        {
            if (crop == null) return 0;
            string full = crop.Block.Code.ToString();

            // Crop-specific entries win over family entries.
            foreach (var kv in p.Hosts)
            {
                if (kv.Key.StartsWith("family:")) continue;
                if (Wildcard.Match(kv.Key, crop.TypeName) || Wildcard.Match(kv.Key, full)) return kv.Value;
            }
            if (crop.Family != null && p.Hosts.TryGetValue("family:" + crop.Family, out var s)) return s;
            return 0;
        }
    }
}
