using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using BlightBlossom.Data;
using BlightBlossom.Strains;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace BlightBlossom.Disease
{
    /// <summary>All the disease rules. Called from the crop behavior and the farmland patches.</summary>
    public class DiseaseEngine
    {
        public readonly ICoreAPI Api;
        public readonly BlightConfig Config;
        public readonly CropRegistry Crops;
        public readonly Dictionary<string, PathogenDef> Pathogens;

        int deadCropBlockId = -1;

        /// <summary>Seed strains (server). Null if not set up yet.</summary>
        public StrainService Strains;

        public DiseaseEngine(ICoreAPI api, BlightConfig config, CropRegistry crops, IEnumerable<PathogenDef> pathogens)
        {
            Api = api;
            Config = config;
            Crops = crops;
            Pathogens = pathogens
                .Where(p => p.Enabled)
                .ToDictionary(p => p.Code);
        }

        double NowHours => Api.World.Calendar.TotalHours;
        Random Rand => Api.World.Rand;

        // ------------------------------------------------------------------ soil

        /// <summary>
        /// Applies soil inoculum decay and pH drift for the time passed since the last update, up to
        /// <paramref name="atHours"/> (default now; earlier during catch-up). Waterlogged soil decays
        /// flood-sensitive diseases at their flood half-life (the state it's in now covers the whole
        /// period, so callers bring the soil up to date before the waterlogging changes).
        /// </summary>
        public void UpdateSoil(FieldState st, double? atHours = null)
        {
            double now = atHours ?? NowHours;
            if (float.IsNaN(st.Ph)) st.Ph = Config.Lime.DefaultSoilPh;
            if (st.LastSoilUpdateHours < 0) { st.LastSoilUpdateHours = now; return; }

            double hours = now - st.LastSoilUpdateHours;
            if (hours <= 0) return;
            st.LastSoilUpdateHours = now;

            double hoursPerDay = Api.World.Calendar.HoursPerDay;
            double days = hours / hoursPerDay;

            foreach (var code in st.Inoculum.Keys.ToList())
            {
                if (!Pathogens.TryGetValue(code, out var p)) { st.Inoculum.Remove(code); continue; }
                double halfLife = SoilHalfLifeDays(p, st, Api.World.Calendar.DaysPerMonth, Config.Soil.PersistenceMultiplier);
                float v = (float)(st.Inoculum[code] * Math.Pow(0.5, days / halfLife));
                if (v < Config.Soil.ClearBelow) st.Inoculum.Remove(code); else st.Inoculum[code] = v;
            }

            // Lime slowly leaches out, never below the default pH.
            if (st.Ph > Config.Lime.DefaultSoilPh)
            {
                double years = days / Math.Max(1, Api.World.Calendar.DaysPerYear);
                st.Ph = (float)Math.Max(Config.Lime.DefaultSoilPh, st.Ph - years * Config.Lime.PhDriftPerYear);
            }
        }

        /// <summary>
        /// Half-life in days of a disease in this soil: its usual one, shortened by lime if it dislikes
        /// lime, and by flooding (waterlogged) if flooding drowns it.
        /// </summary>
        public static double SoilHalfLifeDays(PathogenDef p, FieldState st, double daysPerMonth, float persistence)
        {
            double halfLife = Math.Max(0.1, p.SoilHalfLifeMonths * daysPerMonth * persistence);
            if (!float.IsNaN(st.Ph) && st.Ph >= p.Ph.FastDecayAbove) halfLife /= Math.Max(1, p.Ph.DecayMul);
            if (st.Waterlogged && p.FloodHalfLifeMonths > 0)
                halfLife = Math.Min(halfLife, Math.Max(0.1, p.FloodHalfLifeMonths * daysPerMonth * persistence));
            return halfLife;
        }

        /// <summary>Does flooding this soil drown any disease in it?</summary>
        public bool FloodClears(FieldState st) => st.Inoculum.Keys.Any(c => Pathogens.TryGetValue(c, out var p) && p.FloodHalfLifeMonths > 0);

        // ------------------------------------------------------------------ waterlogging

        /// <summary>
        /// Called whenever vanilla updates the farmland's moisture (including catch-up after a chunk
        /// was unloaded, with the in-game day being simulated). Soil saturated for long enough
        /// becomes waterlogged; any drier reading resets the clock.
        /// </summary>
        public void OnMoistureUpdated(BlockEntityFarmland be, double totalDays)
        {
            var d = Config.Disease;

            // The crop died or vanished without the farmland being told (vanilla frost, heat or
            // animal deaths, blocks replaced by other means): settle it as a removed crop, so the
            // farmland doesn't keep a dead plant's disease and the soil history counts it.
            if (FieldStore.TryGet(be, out var known) && known.CropType != null && be.GetCrop() == null)
            {
                if (known.PlantInfected && Pathogens.TryGetValue(known.PlantPathogen, out var p)) DepositToSoil(be, known, p, known.PlantSeverity);
                known.RecordCropHistory();
                known.ClearCrop();
                be.MarkDirty();
            }

            bool wet = be.MoistureLevel > d.WaterloggedAbove;
            FieldState st;
            if (wet) st = FieldStore.Get(be);
            else if (!FieldStore.TryGet(be, out st) || (!st.Saturated && !st.Waterlogged)) return;

            // Flooding drowns some soil diseases: count the time so far at the old rate before the
            // waterlogging can change.
            if (FloodClears(st)) UpdateSoil(st, totalDays * Api.World.Calendar.HoursPerDay);
            if (st.UpdateWetness(wet, totalDays, d.WaterloggedAfterDays)) be.MarkDirty();
        }

        // ------------------------------------------------------------------ growth

        /// <summary>
        /// Called each time a crop is about to advance a growth stage (also during catch-up after
        /// a chunk was unloaded, when <paramref name="totalHours"/> is the time of that stage, not now).
        /// Returns false to stop this stage from happening.
        /// </summary>
        public bool OnGrowthStage(BlockEntityFarmland be, Block cropBlock, int newStage, double totalHours, ref EnumHandling handling)
        {
            if (Api.Side != EnumAppSide.Server || be.Api?.Side != EnumAppSide.Server) return true;

            var crop = Crops.Get(cropBlock);
            if (crop == null) return true;

            var st = FieldStore.Get(be);
            UpdateSoil(st);

            // Over-liming locks up phosphorus: the stage doesn't happen (and doesn't roll for disease).
            if (cropBlock.CropProps?.RequiredNutrient == EnumSoilNutrient.P
                && st.Ph > Config.Lime.OverLimePh
                && Rand.NextDouble() < Config.Lime.OverLimeGrowthPenalty)
            {
                handling = EnumHandling.PreventSubsequent;
                return false;
            }

            bool dirty = false;

            // Growing record: count the stages spent in the crop's ideal moisture band.
            if (st.CropType == null) { st.Planted(crop.TypeName, crop.Family, crop.IdealMin, crop.IdealMax, Crops.OrderEffect(st.PrevFamily, crop.Family)); } // planted before 0.2
            if (st.HasBand)
            {
                st.Stages++;
                if (InIdealBand(be.MoistureLevel, st.IdealMin, st.IdealMax, st.Waterlogged, Config.Disease.WaterloggedAbove)) st.IdealStages++;
                dirty = true;
            }

            if (st.HasStrain && Strains != null)
            {
                bool worn = Strains.IsWorn(be.Pos, crop, st);
                if (worn != st.StrainWorn) { st.StrainWorn = worn; dirty = true; }
            }

            // The weather at the time of this stage: during catch-up that's in the past.
            var cond = ConditionsAt(be, totalHours, newStage);

            // Region: how well this stage's air temperature suits the crop.
            if (crop.HasTemp)
            {
                st.ClimateSum += CropRegistry.ClimateScore(cond.Temp, crop.TempMin, crop.TempMax, Config.Growing.ClimateFade);
                st.ClimateStages++;
                dirty = true;
            }

            if (st.PlantInfected && Pathogens.TryGetValue(st.PlantPathogen, out var current))
            {
                // Disease gets worse.
                float susc = CropRegistry.Susceptibility(current, crop);
                float weather = Math.Max(Config.Disease.MinProgressionInBadWeather, WeatherFactor(current, cond, Config.Disease.TemperatureFadeDegrees));
                st.SetSeverity(Math.Min(1f, st.PlantSeverity
                    + current.Progression * Config.Disease.ProgressionMultiplier * (float)Math.Sqrt(Math.Max(0.05f, susc)) * weather));
                dirty = true;

                if (current.Effect == EffectType.Lethal && st.PlantSeverity >= 1f)
                {
                    if (Config.Disease.LethalDiseases)
                    {
                        KillCrop(be, cropBlock, st, current);
                        handling = EnumHandling.PreventSubsequent;
                        return false;
                    }
                    st.SetSeverity(0.99f);
                }
            }
            else if (st.PlantInfected)
            {
                st.ClearPlant(); // pathogen was disabled
                dirty = true;
            }
            else
            {
                // Healthy: roll for each pathogen this crop can host.
                foreach (var p in Pathogens.Values)
                {
                    float susc = CropRegistry.Susceptibility(p, crop);
                    if (susc <= 0) continue;

                    float chance = InfectionChance(be, st, p, crop, susc, cond);
                    if (chance > 0 && Rand.NextDouble() < chance)
                    {
                        st.PlantPathogen = p.Code;
                        st.SetSeverity(Math.Clamp(Config.Disease.StartingSeverity, 0.001f, 1f));
                        dirty = true;
                        break;
                    }
                }
            }

            if (dirty) be.MarkDirty();
            return true;
        }

        // ------------------------------------------------------------------ growing well

        /// <summary>
        /// Wet enough for the crop, and not waterlogged unless it can take it (rice). Soil above the
        /// band after rain still counts: free-draining soil empties in a day or two, and roots only
        /// suffer when it stays soaked (waterlogged).
        /// </summary>
        public static bool InIdealBand(float moisture, float min, float max, bool waterlogged, float waterloggedAbove)
        {
            if (float.IsNaN(min) || moisture < min) return false;
            return !(waterlogged && max < waterloggedAbove + 0.1f);
        }

        /// <summary>Wetter than the band, as the info panel shows it (whole percent, so 75% isn't "above" 75%).</summary>
        public static bool AboveBand(float moisture, float max)
            => !float.IsNaN(max) && Math.Round(moisture * 100) > Math.Round(max * 100);

        /// <summary>
        /// Growth speed from soil moisture for a crop with an ideal band (a water-stress curve, as in
        /// FAO-56 / Feddes): full speed in the band, slower the drier it gets, and slowed while
        /// waterlogged unless the crop tolerates it. Below 10% vanilla stops growth anyway.
        /// </summary>
        public static float GrowthFactor(float moisture, float min, float max, bool waterlogged, GrowingSettings g, float waterloggedAbove)
        {
            if (moisture < 0.1f) return 0f;
            float f = 1f;
            if (moisture < min) f = 1f - g.DroughtSlowdown * (min - moisture) / 0.1f;
            if (waterlogged && max < waterloggedAbove + 0.1f) f = Math.Min(f, g.WaterloggedGrowth);
            return GameMath.Clamp(f, Math.Max(0.01f, g.MinGrowth), 1f);
        }

        /// <summary>
        /// Produce gained or lost (0.3 = +30%, -0.2 = -20%) by how this plant was grown: moisture,
        /// rotation and crop order, soil fatigue and region. Capped by MaxHarvestBonus / MaxHarvestLoss.
        /// </summary>
        public static float HarvestBonus(FieldState st, GrowingSettings g)
        {
            if (g == null) return 0;
            float b = 0;
            if (st.Stages > 0)
            {
                float ideal = st.IdealStages / (float)st.Stages;
                b += g.IdealMoistureBonus * ideal - g.OutOfBandYieldLoss * (1 - ideal);
            }
            if (st.Rotated) b += (g.RotationBonus + (st.AfterLegume ? g.AfterLegumeBonus : 0)) * (float)Math.Pow(0.5, Math.Max(0, st.Repeats));
            b += st.Order * g.OrderMultiplier;
            b -= FatigueLoss(st, g);
            b += ClimateEffect(st, g);
            return GameMath.Clamp(b, -Math.Max(0, g.MaxHarvestLoss), Math.Max(0, g.MaxHarvestBonus));
        }

        /// <summary>Produce lost to soil fatigue: earlier crops of the same family in a row here.</summary>
        public static float FatigueLoss(FieldState st, GrowingSettings g)
            => Math.Min(Math.Max(0, g.FatigueMax), Math.Max(0, g.FatigueStep) * st.Fatigue);

        /// <summary>Produce gained (in its ideal temperature) or lost (far outside it) to the region's climate so far.</summary>
        public static float ClimateEffect(FieldState st, GrowingSettings g)
        {
            if (st.ClimateStages <= 0) return 0;
            float c = st.ClimateSum / st.ClimateStages;
            return c >= 0 ? g.ClimateBonus * c : g.ClimatePenalty * c;
        }

        /// <summary>What a pathogen sees at one growth stage.</summary>
        public struct Conditions
        {
            public float Temp;
            /// <summary>Farmland moisture 0..1.</summary>
            public float Soil;
            /// <summary>Damp weather 0..1 (see AirDampness).</summary>
            public float Air;
            public float Nitrogen;
            public int Stage;
        }

        public Conditions ConditionsAt(BlockEntityFarmland be, double totalHours, int stage)
        {
            double days = totalHours / Api.World.Calendar.HoursPerDay;
            var climate = Api.World.BlockAccessor.GetClimateAt(be.UpPos, EnumGetClimateMode.ForSuppliedDateValues, days);
            return new Conditions
            {
                Temp = climate?.Temperature ?? 15f,
                Soil = be.MoistureLevel,
                Air = Pathogens.Values.Any(p => p.Trigger.UsesAir) ? AirDampness(be.UpPos, days, climate) : 0f,
                Nitrogen = be.Nutrients[0],
                Stage = stage
            };
        }

        WeatherSystemBase weatherSys;

        /// <summary>
        /// How damp the air and leaves are, 0..1: a base from the region's yearly rainfall plus any
        /// rain in the last two days. Leaf diseases (late blight, rust, blast, mildew) answer to
        /// this, not to how wet the farmland is.
        /// </summary>
        public float AirDampness(BlockPos pos, double totalDays, ClimateCondition climate)
        {
            weatherSys ??= Api.ModLoader.GetModSystem<WeatherSystemBase>();
            float region = climate?.WorldgenRainfall ?? 0.5f;
            float recent = 0;
            if (weatherSys != null)
            {
                const int samples = 8;
                for (int i = 0; i < samples; i++)
                    recent += weatherSys.GetPrecipitation(pos, totalDays - i * 0.25, climate);
                recent /= samples;
            }
            return AirDampness(region, recent);
        }

        /// <summary>Pure formula, for tests and tools: yearly rainfall 0..1 and mean precipitation over the last 2 days 0..1.</summary>
        public static float AirDampness(float regionRainfall, float recentRain)
            => GameMath.Clamp(0.25f + 0.5f * regionRainfall + 1.5f * recentRain, 0f, 1f);

        public float InfectionChance(BlockEntityFarmland be, FieldState st, PathogenDef p, CropInfo crop, float susc, Conditions cond)
        {
            float weather = WeatherFactor(p, cond, Config.Disease.TemperatureFadeDegrees);
            if (weather <= 0) return 0;

            float soil = p.SoilBorne ? st.GetInoculum(p.Code) * p.SoilWeight * Config.Soil.InfectionMultiplier : 0;
            float neighbours = NeighbourPressure(be.Pos, p, crop);

            float chance = (p.BaseChance + soil + neighbours) * susc * weather * Config.Disease.RateMultiplier;
            chance *= SoilMultiplier(p, st, cond.Nitrogen, Config.Disease.HighNitrogenAbove);
            if (st.HasStrain) chance *= StrainCatalog.DiseaseMul(st.Strain, st.StrainDisease, p.Code, st.StrainWorn);

            return Math.Min(Config.Disease.MaxInfectionChance, chance);
        }

        /// <summary>Waterlogging, lush growth and pH, multiplied together.</summary>
        public static float SoilMultiplier(PathogenDef p, FieldState st, float nitrogen, float highNitrogenAbove)
        {
            float m = 1;
            if (st.Waterlogged) m *= p.WaterloggedMul;
            if (nitrogen > highNitrogenAbove) m *= p.HighNitrogenMul;
            if (!float.IsNaN(st.Ph))
            {
                if (st.Ph >= p.Ph.SuppressAbove) m *= p.Ph.InfectionMul;
                if (st.Ph >= p.Ph.WorsenAbove) m *= p.Ph.WorsenMul;
            }
            return m;
        }

        public static float WeatherFactor(PathogenDef p, Conditions c, float fadeDegrees = 5f)
            => WeatherFactor(p, c.Temp, p.Trigger.UsesAir ? c.Air : c.Soil, c.Stage, fadeDegrees);

        /// <summary>
        /// 0..1: how well conditions suit the pathogen. Fades out over fadeDegrees °C past its range.
        /// <paramref name="moisture"/> is soil or air dampness, whichever the pathogen's trigger reads.
        /// </summary>
        public static float WeatherFactor(PathogenDef p, float temp, float moisture, int stage, float fadeDegrees = 5f)
        {
            float fade = Math.Max(0.1f, fadeDegrees);
            var t = p.Trigger;
            if (t.MaxStage > 0 && stage > t.MaxStage) return 0;

            float f = 1;
            if (temp < t.TempMin) f *= Math.Max(0, 1 - (t.TempMin - temp) / fade);
            if (temp > t.TempMax) f *= Math.Max(0, 1 - (temp - t.TempMax) / fade);
            if (t.MoistureMin > 0 && moisture < t.MoistureMin) f *= Math.Max(0, 1 - (t.MoistureMin - moisture) * 4f);
            if (t.MoistureMax < 1 && moisture > t.MoistureMax) f *= Math.Max(0, 1 - (moisture - t.MoistureMax) * 4f);
            return f;
        }

        float NeighbourPressure(BlockPos center, PathogenDef p, CropInfo crop)
        {
            int r = Math.Max(0, p.NeighbourRadius);
            float weight = p.NeighbourWeight * Config.Disease.NeighbourSpreadMultiplier;
            if (r == 0 || weight <= 0) return 0;

            float sum = 0;
            var ba = Api.World.BlockAccessor;
            var pos = new BlockPos(center.dimension);
            for (int dx = -r; dx <= r; dx++)
            for (int dz = -r; dz <= r; dz++)
            for (int dy = -1; dy <= 1; dy++)
            {
                if (dx == 0 && dz == 0 && dy == 0) continue;
                pos.Set(center.X + dx, center.Y + dy, center.Z + dz);
                if (!(ba.GetBlockEntity(pos) is BlockEntityFarmland nb)) continue;
                if (!FieldStore.TryGet(nb, out var ns) || ns.PlantPathogen != p.Code) continue;
                if (ns.PlantSeverity < Config.Disease.NeighbourMinSeverity) continue;
                if (p.HostSpecific && Crops.Get(nb.GetCrop())?.TypeName != crop?.TypeName) continue;

                float dist = Math.Max(1f, (float)Math.Sqrt(dx * dx + dz * dz));
                sum += weight * ns.PlantSeverity / dist;
            }
            return sum;
        }

        void KillCrop(BlockEntityFarmland be, Block cropBlock, FieldState st, PathogenDef p)
        {
            DepositToSoil(be, st, p, st.PlantSeverity);
            st.RecordCropHistory();
            st.ClearCrop();
            be.MarkDirty();

            var ba = Api.World.BlockAccessor;
            if (deadCropBlockId < 0) deadCropBlockId = Api.World.GetBlock(new AssetLocation("game:deadcrop"))?.BlockId ?? 0;
            if (deadCropBlockId <= 0) { ba.SetBlock(0, be.UpPos); return; }

            ba.SetBlock(deadCropBlockId, be.UpPos);
            if (ba.GetBlockEntity(be.UpPos) is BlockEntityDeadCrop dead)
            {
                var stack = new ItemStack(cropBlock);
                // Lets the client draw it as the withered plant instead of vanilla's dead grass.
                stack.Attributes.SetString(BlightBlossom.Client.DeadCropLook.AttrPathogen, p.Code);
                dead.Inventory[0].Itemstack = stack;
                dead.deathReason = EnumCropStressType.Unknown;
                dead.MarkDirty(true);
            }
        }

        /// <summary>Infected plant material returns to the soil (and a little spills into neighbours).</summary>
        void DepositToSoil(BlockEntityFarmland be, FieldState st, PathogenDef p, float severity)
        {
            if (!p.SoilBorne || severity <= 0) return;
            float amount = severity * p.SoilDeposit * Config.Soil.DepositMultiplier;
            UpdateSoil(st);
            st.AddInoculum(p.Code, amount);

            float spill = p.SpillToNeighbours * Config.Soil.SpillMultiplier;
            if (spill <= 0) return;
            var ba = Api.World.BlockAccessor;
            foreach (var face in BlockFacing.HORIZONTALS)
            {
                if (ba.GetBlockEntity(be.Pos.AddCopy(face)) is BlockEntityFarmland nb)
                {
                    var ns = FieldStore.Get(nb);
                    UpdateSoil(ns);
                    ns.AddInoculum(p.Code, amount * spill);
                    nb.MarkDirty();
                }
            }
        }

        // ------------------------------------------------------------------ harvest

        /// <summary>The crop on this farmland was broken or harvested.</summary>
        public void OnCropRemoved(BlockEntityFarmland be)
        {
            // BlockCrop.OnBlockBroken runs on the client too. In singleplayer this engine is
            // reachable from the client thread, so only the server's farmland counts.
            if (Api.Side != EnumAppSide.Server || be.Api?.Side != EnumAppSide.Server) return;
            if (!FieldStore.TryGet(be, out var st)) return;

            // The crop block is already gone by now (the game removes it before telling the
            // farmland), so use what was recorded at planting.
            if (st.HasStrain) Strains?.OnStrainHarvest(be, st, Crops.ByType(st.CropType));
            if (st.PlantInfected && Pathogens.TryGetValue(st.PlantPathogen, out var p)) DepositToSoil(be, st, p, st.PlantSeverity);
            st.RecordCropHistory();
            st.ClearCrop();
            be.MarkDirty();
        }

        /// <summary>
        /// Harvest drops: produce scaled by disease and strain yield (seeds never reduced by
        /// disease); strain seeds handled by the strain service.
        /// </summary>
        public ItemStack[] ScaleDrops(BlockEntityFarmland be, ItemStack[] drops)
        {
            if (drops == null || !FieldStore.TryGet(be, out var st)) return drops;

            float mul = 1f;
            if (st.PlantInfected && Pathogens.TryGetValue(st.PlantPathogen, out var p))
            {
                float maxLoss = p.Effect == EffectType.Lethal ? Config.Disease.LethalHarvestYieldLoss : p.MaxYieldLoss * Config.Disease.YieldLossMultiplier;
                maxLoss = GameMath.Clamp(maxLoss, 0, 1);
                mul *= 1f - GameMath.Clamp(st.PlantSeverity, 0, 1) * maxLoss;
            }
            if (st.HasStrain) mul *= StrainCatalog.YieldMul(st.Strain);
            mul *= 1f + HarvestBonus(st, Config.Growing);
            if (Math.Abs(mul - 1f) < 0.001f && !st.HasStrain) return drops;

            var result = new List<ItemStack>();
            foreach (var stack in drops)
            {
                if (stack == null) continue;
                if (StrainCatalog.IsSeed(stack)) { result.Add(stack); continue; }
                stack.StackSize = GameMath.RoundRandom(Rand, stack.StackSize * mul);
                if (stack.StackSize > 0) result.Add(stack);
            }
            Strains?.ApplyToHarvest(be, st, result);
            return result.ToArray();
        }

        // ------------------------------------------------------------------ nutrients left by the harvest

        /// <summary>Vanilla's slow-release fertiliser pool (protected), the way compost and other fertilisers feed the soil.</summary>
        static readonly HarmonyLib.AccessTools.FieldRef<BlockEntitySoilNutrition, float[]> slowRelease = SlowReleaseRef();

        static HarmonyLib.AccessTools.FieldRef<BlockEntitySoilNutrition, float[]> SlowReleaseRef()
        {
            try { return HarmonyLib.AccessTools.FieldRefAccess<BlockEntitySoilNutrition, float[]>("slowReleaseNutrients"); }
            catch { return null; }
        }

        /// <summary>Most a fertiliser pool can hold, as vanilla caps fertilisers.</summary>
        public const float SlowReleaseCap = 150f;

        /// <summary>
        /// A ripe crop is being harvested: its family's nutrientReturn (legumes: nitrogen) goes into
        /// the soil's slow-release pool, once per crop. Returns true if anything was added.
        /// </summary>
        public bool ReturnNutrients(BlockEntityFarmland be)
        {
            float mul = Config.Growing.NutrientReturnMultiplier;
            if (mul <= 0 || slowRelease == null || !be.HasRipeCrop()) return false;
            var crop = Crops.Get(be.GetCrop());
            if (crop?.NutrientReturn == null) return false;
            var st = FieldStore.Get(be);
            if (st.NutrientsReturned) return false;
            var pool = slowRelease(be);
            if (pool == null || pool.Length < 3) return false;
            AddToPool(pool, crop.NutrientReturn, mul);
            st.NutrientsReturned = true;
            be.MarkDirty();
            return true;
        }

        /// <summary>Adds nutrients to a slow-release pool, each capped at <see cref="SlowReleaseCap"/>.</summary>
        public static void AddToPool(float[] pool, float[] npk, float mul)
        {
            for (int i = 0; i < 3 && i < npk.Length; i++)
                if (npk[i] > 0) pool[i] = Math.Min(SlowReleaseCap, Math.Max(pool[i], 0) + npk[i] * mul);
        }

        // ------------------------------------------------------------------ lime

        public static bool IsLime(BlightConfig config, ItemStack stack)
        {
            if (config == null || stack?.Collectible?.Code == null) return false;
            string code = stack.Collectible.Code.ToString();
            return config.Lime.Items.Any(pat => Wildcard.Match(pat, code));
        }

        /// <summary>Applies one lime to the farmland. Returns false if the soil is already at max pH.</summary>
        public bool ApplyLime(BlockEntityFarmland be)
        {
            var st = FieldStore.Get(be);
            UpdateSoil(st);
            if (st.Ph >= Config.Lime.MaxPh - 0.01f || Config.Lime.PhPerUse <= 0) return false;
            st.Ph = Math.Min(Config.Lime.MaxPh, st.Ph + Config.Lime.PhPerUse);
            be.MarkDirty(true);
            return true;
        }

        // ------------------------------------------------------------------ bait (suicide germination)

        /// <summary>The diseases this item baits, or none.</summary>
        public List<PathogenDef> BaitedBy(ItemStack stack)
        {
            string code = stack?.Collectible?.Code?.ToString();
            if (code == null) return new List<PathogenDef>();
            return Pathogens.Values.Where(p => p.Bait.Enabled && p.Bait.Items.Any(pat => Wildcard.Match(pat, code))).ToList();
        }

        public enum BaitResult { Used, CropGrowing, NothingToBait, WrongConditions }

        /// <summary>
        /// Baits the soil of empty farmland: each disease this item baits loses Kill x (how well the
        /// soil's temperature and moisture suit it) of its inoculum. Nothing happens, and nothing
        /// should be used up, unless the result is Used.
        /// </summary>
        public BaitResult ApplyBait(BlockEntityFarmland be, List<PathogenDef> baited)
        {
            if (be.GetCrop() != null) return BaitResult.CropGrowing;
            var st = FieldStore.Get(be);
            UpdateSoil(st);
            var present = baited.Where(p => st.GetInoculum(p.Code) > 0).ToList();
            if (present.Count == 0) return BaitResult.NothingToBait;

            var cond = ConditionsAt(be, NowHours, 0);
            bool any = false;
            foreach (var p in present)
            {
                float kill = BaitKill(p, WeatherFactor(p, cond, Config.Disease.TemperatureFadeDegrees));
                if (kill <= 0) continue;
                float left = st.GetInoculum(p.Code) * (1 - kill);
                if (left < Config.Soil.ClearBelow) st.Inoculum.Remove(p.Code); else st.Inoculum[p.Code] = left;
                any = true;
            }
            if (!any) return BaitResult.WrongConditions;
            be.MarkDirty(true);
            return BaitResult.Used;
        }

        /// <summary>Share of the disease one bait kills, given how well conditions suit it (0..1).</summary>
        public static float BaitKill(PathogenDef p, float weather) => GameMath.Clamp(p.Bait.Kill * weather, 0, 1);

        // ------------------------------------------------------------------ info text

        public static string SeverityWord(float s) => SeverityBands.Word(s);

        static readonly Dictionary<string, string> severityColors = new Dictionary<string, string>
        {
            { "trace", "#a0a0a0" }, { "light", "#e8c547" }, { "heavy", "#e8873a" }, { "dying", "#d9534f" }
        };

        /// <summary>
        /// Display name for a crop type: the "crop-&lt;type&gt;" lang entry if there is one, otherwise
        /// the type itself made readable ("sweetPotato" or "sweet_potato" -> "Sweet potato").
        /// </summary>
        public static string CropName(string type)
        {
            string name = Lang.GetIfExists("blightblossom:crop-" + type);
            return string.IsNullOrEmpty(name) ? ReadableType(type) : name;
        }

        public static string ReadableType(string type)
        {
            if (string.IsNullOrEmpty(type)) return "";
            var sb = new StringBuilder();
            foreach (char c in type)
            {
                if (c == '-' || c == '_') { sb.Append(' '); continue; }
                if (char.IsUpper(c) && sb.Length > 0 && char.IsLower(sb[sb.Length - 1])) sb.Append(' ');
                sb.Append(sb.Length == 0 ? char.ToUpperInvariant(c) : char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }

        /// <summary>Client and server: extra lines for the block info panel.</summary>
        public static void AppendInfo(BlockEntityFarmland be, StringBuilder dsc, BlightConfig config)
        {
            float defaultPh = config.Lime.DefaultSoilPh, soilShowAbove = config.Soil.ShowInInfoAbove;
            if (!FieldStore.TryGet(be, out var st)) st = null;

            // Growing well: the crop's ideal moisture, time spent in it, and rotation.
            if (st != null && st.HasBand && be.GetCrop() != null)
            {
                bool inBand = InIdealBand(be.MoistureLevel, st.IdealMin, st.IdealMax, st.Waterlogged, config.Disease.WaterloggedAbove);
                // Above the band but not waterlogged still counts (it drains), but say so rather than "just right".
                bool wet = inBand && AboveBand(be.MoistureLevel, st.IdealMax);
                string state = wet ? Lang.Get("blightblossom:info-band-wet")
                    : inBand ? Lang.Get("blightblossom:info-band-ok")
                    : be.MoistureLevel < st.IdealMin ? Lang.Get("blightblossom:info-band-dry") : Lang.Get("blightblossom:info-band-soaked");
                dsc.AppendLine(string.Format("<font color=\"{0}\">{1}</font>", wet ? "#e8c547" : inBand ? "#8fbf6a" : "#e8873a",
                    Lang.Get("blightblossom:info-band", (st.IdealMin * 100).ToString("0"), (st.IdealMax * 100).ToString("0"), state)));
                var g = config.Growing;
                float bonus = HarvestBonus(st, g);
                if (st.Stages > 0 || Math.Abs(bonus) > 0.005f)
                {
                    string ideal = st.Stages > 0 ? (100f * st.IdealStages / st.Stages).ToString("0") : "-";
                    dsc.AppendLine(Lang.Get("blightblossom:info-growing", ideal, (bonus * 100).ToString("+0;-0;0")));
                }
                if (st.ClimateStages > 0)
                {
                    float c = st.ClimateSum / st.ClimateStages;
                    string key = c >= 0.5f ? "blightblossom:info-climate-good" : c >= 0 ? "blightblossom:info-climate-ok" : "blightblossom:info-climate-poor";
                    dsc.AppendLine(string.Format("<font color=\"{0}\">{1}</font>", c >= 0.5f ? "#8fbf6a" : c >= 0 ? "#e8c547" : "#e8873a",
                        Lang.Get(key, (ClimateEffect(st, g) * 100).ToString("+0;-0;0"))));
                }
                if (st.Order > 0.005f)
                    dsc.AppendLine("<font color=\"#8fbf6a\">" + Lang.Get("blightblossom:info-order-good", Lang.Get("blightblossom:family-" + st.PrevFamily), (st.Order * g.OrderMultiplier * 100).ToString("0")) + "</font>");
                else if (st.Order < -0.005f)
                    dsc.AppendLine("<font color=\"#e8873a\">" + Lang.Get("blightblossom:info-order-poor", Lang.Get("blightblossom:family-" + st.PrevFamily), (-st.Order * g.OrderMultiplier * 100).ToString("0")) + "</font>");
                if (st.Fatigue > 0 && FatigueLoss(st, g) > 0)
                    dsc.AppendLine("<font color=\"#e8873a\">" + Lang.Get("blightblossom:info-fatigue", st.Fatigue + 1, (FatigueLoss(st, g) * 100).ToString("0")) + "</font>");
                if (st.Rotated && st.Repeats > 0)
                    dsc.AppendLine("<font color=\"#e8c547\">" + Lang.Get("blightblossom:info-rotated-fading", st.Repeats + 1) + "</font>");
                else if (st.Rotated)
                    dsc.AppendLine("<font color=\"#8fbf6a\">" + Lang.Get(st.AfterLegume ? "blightblossom:info-rotated-legume" : "blightblossom:info-rotated",
                        Lang.Get("blightblossom:family-" + st.PrevFamily)) + "</font>");
                else if (st.PrevFamily != null && st.PrevFamily == st.CropFamily && st.Fatigue == 0)
                    dsc.AppendLine("<font color=\"#e8873a\">" + Lang.Get("blightblossom:info-not-rotated") + "</font>");
            }

            // What grew here last, with or without a crop in the ground: the reminder for planning the next one.
            if (st?.PrevFamily != null)
            {
                string family = Lang.Get("blightblossom:family-" + st.PrevFamily);
                dsc.AppendLine(st.PrevCrop == null
                    ? Lang.Get("blightblossom:info-last-family", family)
                    : Lang.Get("blightblossom:info-last-crop", CropName(st.PrevCrop), family));
            }

            // Plant: only visible once symptoms show.
            if (st != null && st.PlantInfected && SeverityBands.Stage(st.PlantSeverity) > 0)
            {
                string word = SeverityWord(st.PlantSeverity);
                dsc.AppendLine(string.Format("<font color=\"{0}\">{1}</font>",
                    severityColors[word],
                    Lang.Get("blightblossom:info-plant", Lang.Get("blightblossom:pathogen-" + st.PlantPathogen), Lang.Get("blightblossom:severity-" + word))));
            }

            // Strain
            if (st != null && st.HasStrain)
            {
                var def = StrainCatalog.Get(st.Strain);
                string label = StrainCatalog.Name(st.Strain);
                if (!string.IsNullOrEmpty(st.StrainDisease) && def != null && def.HasNamedDisease)
                    label = Lang.Get("blightblossom:info-strain-against", label, Lang.Get("blightblossom:pathogen-" + st.StrainDisease));
                string line = Lang.Get("blightblossom:info-strain", label);
                if (st.StrainWorn) line += " " + Lang.Get("blightblossom:info-strain-worn");
                dsc.AppendLine(string.Format("<font color=\"{0}\">{1}</font>", def?.Color ?? "#e0b23c", line));
            }

            // Soil
            if (st != null)
            {
                foreach (var kv in st.Inoculum.OrderByDescending(k => k.Value))
                {
                    if (kv.Value < soilShowAbove) continue;
                    string word = SeverityWord(kv.Value);
                    dsc.AppendLine(string.Format("<font color=\"{0}\">{1}</font>",
                        severityColors[word],
                        Lang.Get("blightblossom:info-soil", Lang.Get("blightblossom:pathogen-" + kv.Key), Lang.Get("blightblossom:severity-" + word))));
                }
            }

            // Water
            if (st != null && st.Waterlogged)
            {
                dsc.AppendLine("<font color=\"#5b9bd5\">" + Lang.Get("blightblossom:info-waterlogged") + "</font>");
                // Flooding drowns some soil diseases (read from the merged config: the client has no engine).
                var drowning = st.Inoculum.Where(kv => kv.Value >= soilShowAbove && config.Pathogens != null
                        && config.Pathogens.TryGetValue(kv.Key, out var e) && (e?["FloodHalfLifeMonths"]?.ToObject<float>() ?? 0) > 0)
                    .Select(kv => Lang.Get("blightblossom:pathogen-" + kv.Key)).ToList();
                if (drowning.Count > 0)
                    dsc.AppendLine("<font color=\"#8fbf6a\">" + Lang.Get("blightblossom:info-flood-clearing", string.Join(", ", drowning)) + "</font>");
            }
            else if (st != null && st.Saturated)
                dsc.AppendLine("<font color=\"#8fb8de\">" + Lang.Get("blightblossom:info-saturated") + "</font>");

            // Subsoil drainage: only shown when it differs from plain soil.
            if (config.Irrigation != null && config.Irrigation.SubsoilDrainage)
            {
                var drainage = Irrigation.Subsoil.Scan(be.Api?.World?.BlockAccessor, be.Pos);
                if (drainage == Irrigation.Drainage.Free)
                    dsc.AppendLine("<font color=\"#8fbf6a\">" + Lang.Get("blightblossom:info-drainage-free") + "</font>");
                else if (drainage == Irrigation.Drainage.Poor)
                    dsc.AppendLine("<font color=\"#e8873a\">" + Lang.Get("blightblossom:info-drainage-poor") + "</font>");
            }

            float ph = st == null || float.IsNaN(st.Ph) ? defaultPh : st.Ph;
            dsc.AppendLine(Lang.Get("blightblossom:info-ph", ph.ToString("0.0")));
        }
    }
}
