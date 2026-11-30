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
    }

    /// <summary>Works out which family every crop block (vanilla or modded) belongs to.</summary>
    public class CropRegistry
    {
        readonly Dictionary<int, CropInfo> byBlockId = new Dictionary<int, CropInfo>();
        readonly List<(string family, string pattern)> patterns = new List<(string, string)>();
        readonly List<string> excludes = new List<string>();

        public IEnumerable<CropInfo> All => byBlockId.Values;

        public CropRegistry(FamiliesFile families, BlightConfig config)
        {
            excludes.AddRange(families.Exclude);
            excludes.AddRange(config.Crops.ExtraExcludedCrops);

            // Config-supplied patterns are checked first so players can re-home a crop.
            foreach (var kv in config.Crops.ExtraFamilyPatterns)
                foreach (var p in kv.Value) patterns.Add((kv.Key, p));
            foreach (var fam in families.Families)
                foreach (var p in fam.Patterns) patterns.Add((fam.Code, p));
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
            byBlockId[block.BlockId] = info;
            return info;
        }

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
