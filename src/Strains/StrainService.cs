using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using BlightBlossom.Data;
using BlightBlossom.Disease;
using Newtonsoft.Json;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace BlightBlossom.Strains
{
    /// <summary>
    /// Server side of seed strains: which wild patches carry one, strain seed drops,
    /// and strain fatigue (a strain planted too widely stops protecting in that area).
    /// </summary>
    public class StrainService
    {
        const string SaveKey = "blightblossom-strainfatigue";

        readonly ICoreServerAPI sapi;
        readonly BlightConfig config;
        readonly DiseaseEngine engine;
        /// <summary>area|crop|strain|disease -> total days when the fatigue wears off.</summary>
        Dictionary<string, double> fatigue = new Dictionary<string, double>();
        readonly HashSet<string> announced = new HashSet<string>();

        public StrainService(ICoreServerAPI sapi, BlightConfig config, DiseaseEngine engine)
        {
            this.sapi = sapi;
            this.config = config;
            this.engine = engine;
            StrainCatalog.EnsureLoaded(sapi);
        }

        StrainsFile File => StrainCatalog.File;

        // ---------------------------------------------------------------- persistence

        public void Load()
        {
            try
            {
                var data = sapi.WorldManager.SaveGame.GetData(SaveKey);
                if (data != null) fatigue = JsonConvert.DeserializeObject<Dictionary<string, double>>(Encoding.UTF8.GetString(data)) ?? new Dictionary<string, double>();
            }
            catch (Exception e)
            {
                sapi.Logger.Warning("[blightblossom] Could not read strain fatigue data: {0}", e.Message);
                fatigue = new Dictionary<string, double>();
            }
        }

        public void Save()
        {
            double now = sapi.World.Calendar.TotalDays;
            foreach (var k in fatigue.Where(kv => kv.Value < now).Select(kv => kv.Key).ToList()) fatigue.Remove(k);
            sapi.WorldManager.SaveGame.StoreData(SaveKey, Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(fatigue)));
        }

        public void ClearFatigue() => fatigue.Clear();

        // ---------------------------------------------------------------- wild patches

        public static float Hash01(int a, int b, int c, int d)
        {
            unchecked
            {
                uint h = (uint)(a * 73856093) ^ (uint)(b * 19349663) ^ (uint)(c * 83492791) ^ (uint)(d * 2654435761u);
                h ^= h >> 15; h *= 2246822519u; h ^= h >> 13; h *= 3266489917u; h ^= h >> 16;
                return (h & 0xFFFFFF) / (float)0x1000000;
            }
        }

        /// <summary>
        /// The strain a wild crop patch carries at this position, or null. Fixed by world seed,
        /// patch cell and crop type, so breaking and replanting can't reroll it.
        /// </summary>
        public (string strain, string disease)? WildStrainAt(CropInfo crop, BlockPos pos)
        {
            if (!config.Strains.Enabled || crop?.Family == null || File == null) return null;
            int size = Math.Max(1, config.Strains.PatchSize);
            int cx = (int)Math.Floor(pos.X / (double)size), cz = (int)Math.Floor(pos.Z / (double)size);
            int typeHash = StableHash(crop.TypeName);
            float roll = Hash01(sapi.World.Seed, cx, cz, typeHash);

            var picked = Roll(roll, File.Strains, config.Strains.ChanceMultiplier);
            if (picked == null) return null;

            string disease = null;
            if (picked.HasNamedDisease)
            {
                disease = PickRegionalDisease(crop, pos, Hash01(sapi.World.Seed + 1, cx, cz, typeHash));
                if (disease == null)
                {
                    // Nothing for it to resist here: fall back to the general-purpose strain.
                    picked = File.Strains.FirstOrDefault(s => s.Enabled && !s.HasNamedDisease && s.YieldMul < 1) ?? picked;
                    if (picked.HasNamedDisease) return null;
                }
            }
            return (picked.Code, disease);
        }

        /// <summary>Which strain (if any) a 0..1 roll lands on. Rarest first, so its band is never squeezed out.</summary>
        public static StrainDef Roll(float roll, IEnumerable<StrainDef> strains, float multiplier)
        {
            float mult = Math.Max(0, multiplier);
            float acc = 0;
            foreach (var s in strains.Where(s => s.Enabled && s.Odds > 0).OrderByDescending(s => s.Odds))
            {
                acc += mult / Math.Max(1f, s.Odds);
                if (roll < acc) return s;
            }
            return null;
        }

        /// <summary>Resistance turns up where the disease is at home: weight hosts by how well the local climate suits them.</summary>
        string PickRegionalDisease(CropInfo crop, BlockPos pos, float roll)
        {
            var climate = sapi.World.BlockAccessor.GetClimateAt(pos, EnumGetClimateMode.WorldGenValues);
            float temp = climate?.Temperature ?? 15, rain = climate?.WorldgenRainfall ?? 0.5f;

            var options = new List<(string code, float w)>();
            foreach (var p in engine.Pathogens.Values)
            {
                if (CropRegistry.Susceptibility(p, crop) <= 0 || p.Code == "dampingoff") continue;
                float w = 0.15f + DiseaseEngine.WeatherFactor(p, temp, rain, 0, config.Disease.TemperatureFadeDegrees);
                options.Add((p.Code, w));
            }
            if (options.Count == 0) return null;
            float total = options.Sum(o => o.w), t = roll * total;
            foreach (var o in options)
            {
                if (t < o.w) return o.code;
                t -= o.w;
            }
            return options[options.Count - 1].code;
        }

        static int StableHash(string s)
        {
            unchecked
            {
                int h = 23;
                foreach (char c in s ?? "") h = h * 31 + c;
                return h;
            }
        }

        /// <summary>Wild crop broken: tag its seed drops with the patch's strain and tell the player.</summary>
        public ItemStack[] OnWildCropDrops(Block cropBlock, BlockPos pos, IPlayer byPlayer, ItemStack[] drops)
        {
            if (drops == null) return drops;
            var crop = engine.Crops.Get(cropBlock);
            var found = WildStrainAt(crop, pos);
            if (found == null) return drops;

            bool any = false;
            foreach (var stack in drops)
            {
                if (stack == null || !StrainCatalog.IsSeed(stack)) continue;
                StrainCatalog.Tag(stack, found.Value.strain, found.Value.disease);
                any = true;
            }

            if (any && config.Strains.FoundMessage && byPlayer is IServerPlayer sp)
            {
                int size = Math.Max(1, config.Strains.PatchSize);
                string key = sp.PlayerUID + "|" + Math.Floor(pos.X / (double)size) + "|" + Math.Floor(pos.Z / (double)size) + "|" + crop.TypeName;
                if (announced.Add(key))
                {
                    var effects = StrainCatalog.Describe(found.Value.strain, found.Value.disease);
                    sp.SendMessage(GlobalConstants.GeneralChatGroup,
                        Lang.GetL(sp.LanguageCode, "blightblossom:strain-found", Lang.GetL(sp.LanguageCode, "blightblossom:strain-" + found.Value.strain), string.Join(", ", effects)),
                        EnumChatType.Notification);
                }
            }
            return drops;
        }

        // ---------------------------------------------------------------- farmland drops

        /// <summary>
        /// Seeds from a strain plant: extra strain seed if fully grown. A cross-pollinating crop
        /// (rye, maize, brassicas, cucurbits, onions...) may have been pollinated by plain plants of
        /// the same crop nearby, and then its seed comes out plain. Disease doesn't change a plant's
        /// genes, so a sick plant still breeds true.
        /// </summary>
        public void ApplyToHarvest(BlockEntityFarmland be, FieldState st, List<ItemStack> drops)
        {
            if (!st.HasStrain) return;
            var prop = config.Strains;

            var cropBlock = be.GetCrop();
            var crop = engine.Crops.Get(cropBlock);
            bool keep = true;
            if (prop.CrossPollination && crop != null && StrainCatalog.IsOutcrossing(crop.TypeName))
            {
                CountPollenNeighbours(be.Pos, crop.TypeName, st.Strain, st.StrainDisease, Math.Max(0, prop.CrossPollinationRadius), out int same, out int other);
                keep = sapi.World.Rand.NextDouble() >= StrainCatalog.CrossPollinationLoss(same, other);
            }

            bool mature = cropBlock?.CropProps != null && be.GetCropStage(cropBlock) >= cropBlock.CropProps.GrowthStages;

            foreach (var stack in drops)
            {
                if (!StrainCatalog.IsSeed(stack)) continue;
                if (!keep) { StrainCatalog.Tag(stack, null, null); continue; }
                StrainCatalog.Tag(stack, st.Strain, st.StrainDisease);
                if (mature) stack.StackSize = Math.Max(1, prop.SeedsPerHarvest + (sapi.World.Rand.NextDouble() < prop.ExtraSeedChance ? 1 : 0));
            }
        }

        /// <summary>Plants of this crop type within the radius: same strain, and anything else (plain or another strain).</summary>
        void CountPollenNeighbours(BlockPos center, string cropType, string strain, string disease, int r, out int same, out int other)
        {
            same = 0; other = 0;
            var ba = sapi.World.BlockAccessor;
            var pos = new BlockPos(center.dimension);
            for (int dx = -r; dx <= r; dx++)
            for (int dz = -r; dz <= r; dz++)
            for (int dy = -1; dy <= 1; dy++)
            {
                if (dx == 0 && dz == 0 && dy == 0) continue;
                pos.Set(center.X + dx, center.Y + dy, center.Z + dz);
                if (!(ba.GetBlockEntity(pos) is BlockEntityFarmland fl)) continue;
                if (engine.Crops.Get(fl.GetCrop())?.TypeName != cropType) continue;
                FieldStore.TryGet(fl, out var s);
                if (s != null && s.Strain == strain && s.StrainDisease == disease) same++;
                else other++;
            }
        }

        // ---------------------------------------------------------------- fatigue

        string AreaKey(BlockPos pos, string cropType, string strain, string disease)
        {
            int area = Math.Max(1, config.Strains.FatigueAreaChunks) * GlobalConstants.ChunkSize;
            return Math.Floor(pos.X / (double)area) + "," + Math.Floor(pos.Z / (double)area) + "|" + cropType + "|" + strain + "|" + disease;
        }

        public bool IsWorn(BlockPos pos, CropInfo crop, FieldState st)
        {
            if (!st.HasStrain || crop == null || !config.Strains.FatigueEnabled || !StrainCatalog.Fatigues(st.Strain)) return false;
            return fatigue.TryGetValue(AreaKey(pos, crop.TypeName, st.Strain, st.StrainDisease), out var until) && until > sapi.World.Calendar.TotalDays;
        }

        /// <summary>A strain plant was harvested: if too many of that strain grow in this area, the local disease may adapt.</summary>
        public void OnStrainHarvest(BlockEntityFarmland be, FieldState st, CropInfo crop)
        {
            var f = config.Strains;
            if (!st.HasStrain || crop == null || !f.FatigueEnabled || f.FatigueChancePerHarvest <= 0 || !StrainCatalog.Fatigues(st.Strain)) return;
            string key = AreaKey(be.Pos, crop.TypeName, st.Strain, st.StrainDisease);
            if (fatigue.TryGetValue(key, out var until) && until > sapi.World.Calendar.TotalDays) return;
            if (sapi.World.Rand.NextDouble() >= f.FatigueChancePerHarvest) return;
            if (CountInArea(be.Pos, crop.TypeName, st.Strain, st.StrainDisease) <= f.FatiguePlantsPerArea) return;

            fatigue[key] = sapi.World.Calendar.TotalDays + f.FatigueYears * sapi.World.Calendar.DaysPerYear;
        }

        /// <summary>Counts farmland in the same area growing the same crop with the same strain.</summary>
        public int CountInArea(BlockPos pos, string cropType, string strain, string disease)
        {
            int cs = GlobalConstants.ChunkSize;
            int areaChunks = Math.Max(1, config.Strains.FatigueAreaChunks);
            int ax = (int)Math.Floor(pos.X / (double)(areaChunks * cs)) * areaChunks;
            int az = (int)Math.Floor(pos.Z / (double)(areaChunks * cs)) * areaChunks;
            int cy = pos.Y / cs;
            var ba = sapi.World.BlockAccessor;
            int count = 0;

            for (int dx = 0; dx < areaChunks; dx++)
            for (int dz = 0; dz < areaChunks; dz++)
            for (int dy = -1; dy <= 1; dy++)
            {
                var chunk = ba.GetChunk(ax + dx, cy + dy, az + dz);
                if (chunk?.BlockEntities == null) continue;
                foreach (var b in chunk.BlockEntities.Values)
                {
                    if (!(b is BlockEntityFarmland fl) || !FieldStore.TryGet(fl, out var s)) continue;
                    if (s.Strain != strain || s.StrainDisease != disease) continue;
                    if (engine.Crops.Get(fl.GetCrop())?.TypeName != cropType) continue;
                    count++;
                }
            }
            return count;
        }
    }
}
