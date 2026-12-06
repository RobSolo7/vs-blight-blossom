using System;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Server;
using BlightBlossom.Data;
using Vintagestory.API.Config;
using BlightBlossom.Client;
using BlightBlossom.Disease;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

namespace BlightBlossom.Patches
{
    /// <summary>Save/load the disease state alongside the vanilla farmland data.</summary>
    [HarmonyPatch(typeof(BlockEntityFarmland), nameof(BlockEntityFarmland.ToTreeAttributes))]
    public static class Patch_Farmland_ToTree
    {
        public static void Postfix(BlockEntityFarmland __instance, ITreeAttribute tree)
        {
            if (FieldStore.TryGet(__instance, out var st)) st.ToTree(tree);
        }
    }

    [HarmonyPatch(typeof(BlockEntityFarmland), nameof(BlockEntityFarmland.FromTreeAttributes))]
    public static class Patch_Farmland_FromTree
    {
        public static void Postfix(BlockEntityFarmland __instance, ITreeAttribute tree, IWorldAccessor worldForResolving)
        {
            if (tree.HasAttribute(FieldState.TreeKey) || FieldStore.TryGet(__instance, out _))
            {
                var st = FieldStore.Get(__instance);
                st.FromTree(tree);
                SymptomRegistry.OnFarmlandSynced(__instance, st, worldForResolving);
            }
        }
    }

    /// <summary>Infected plants return disease to the soil when broken or harvested.</summary>
    [HarmonyPatch(typeof(BlockEntityFarmland), nameof(BlockEntityFarmland.OnCropBlockBroken))]
    public static class Patch_Farmland_OnCropBlockBroken
    {
        public static void Prefix(BlockEntityFarmland __instance)
        {
            // Also called on the client (BlockCrop.OnBlockBroken runs on both sides).
            if (__instance.Api?.Side != EnumAppSide.Server) return;
            BlightBlossomModSystem.Engine?.OnCropRemoved(__instance);
        }
    }

    /// <summary>Yield loss. BlockCrop.GetDrops passes its drops through the farmland.</summary>
    [HarmonyPatch(typeof(BlockEntityFarmland), nameof(BlockEntityFarmland.GetDrops))]
    public static class Patch_Farmland_GetDrops
    {
        public static void Postfix(BlockEntityFarmland __instance, ref ItemStack[] __result)
        {
            var engine = BlightBlossomModSystem.Engine;
            if (engine != null && __instance.Api?.Side == EnumAppSide.Server)
            {
                engine.ReturnNutrients(__instance);   // legumes leave nitrogen behind
                __result = engine.ScaleDrops(__instance, __result);
            }
        }
    }

    /// <summary>Disease and pH lines in the block info panel (shown for both crop and farmland).</summary>
    [HarmonyPatch(typeof(BlockEntityFarmland), nameof(BlockEntityFarmland.GetBlockInfo))]
    public static class Patch_Farmland_GetBlockInfo
    {
        public static void Postfix(BlockEntityFarmland __instance, StringBuilder dsc)
        {
            var config = BlightBlossomModSystem.Instance?.Config;
            if (config == null) return;
            RecolourMoisture(__instance, dsc, config);
            DiseaseEngine.AppendInfo(__instance, dsc, config);
        }

        /// <summary>
        /// Vanilla colours moisture red-to-green by how wet it is (wetter is always better). With ideal
        /// moisture growth that's misleading, so: no crop, plain white; a crop with an ideal band,
        /// green inside it, yellow when a little dry or wetter than the band (it drains), orange when
        /// well too dry or waterlogged.
        /// Crops without a band keep vanilla's colour.
        /// </summary>
        static void RecolourMoisture(BlockEntityFarmland be, StringBuilder dsc, BlightConfig config)
        {
            if (config.Growing == null || !config.Growing.IdealMoistureGrowth) return;
            float moisture = (float)Math.Round(be.MoistureLevel * 100, 0);
            string vanilla = Lang.Get("farmland-moisture", ColorUtil.Int2Hex(GuiStyle.DamageColorGradient[(int)Math.Min(99, moisture)]), moisture);
            string colour;
            if (be.GetCrop() == null) colour = "#ffffff";
            else if (FieldStore.TryGet(be, out var st) && st.HasBand)
            {
                float m = be.MoistureLevel;
                if (DiseaseEngine.InIdealBand(m, st.IdealMin, st.IdealMax, st.Waterlogged, config.Disease.WaterloggedAbove))
                    colour = DiseaseEngine.AboveBand(m, st.IdealMax) ? "#e8c547" : "#8fbf6a";
                else if (m < st.IdealMin && st.IdealMin - m <= 0.1f) colour = "#e8c547";
                else colour = "#e8873a";
            }
            else return;
            dsc.Replace(vanilla, Lang.Get("farmland-moisture", colour, moisture));
        }
    }

    /// <summary>
    /// Every vanilla moisture update, including catch-up: the prefix swaps vanilla's water rule for
    /// the mod's (see Irrigation.WaterModel); the postfix tracks how long farmland stays saturated
    /// (waterlogging) after subsoil drainage has shed water above field capacity (see Irrigation.Subsoil).
    /// </summary>
    [HarmonyPatch(typeof(BlockEntitySoilNutrition), "updateMoistureLevel", new[] { typeof(double), typeof(float), typeof(bool), typeof(ClimateCondition) })]
    public static class Patch_SoilNutrition_UpdateMoisture
    {
        static readonly AccessTools.FieldRef<BlockEntitySoilNutrition, float> moistureRef = AccessTools.FieldRefAccess<BlockEntitySoilNutrition, float>("moistureLevel");
        static readonly AccessTools.FieldRef<BlockEntitySoilNutrition, double> lastUpdateRef = AccessTools.FieldRefAccess<BlockEntitySoilNutrition, double>("lastMoistureLevelUpdateTotalDays");
        static readonly AccessTools.FieldRef<BlockEntitySoilNutrition, float> retentionRef = AccessTools.FieldRefAccess<BlockEntitySoilNutrition, float>("totalHoursWaterRetention");

        /// <summary>Moisture and last update time before vanilla's update, for the drainage in the postfix.</summary>
        public struct Before { public float Moisture; public double LastDays; }

        public static void Prefix(BlockEntitySoilNutrition __instance, ref float waterDistance, out Before __state)
        {
            __state = new Before { Moisture = moistureRef(__instance), LastDays = lastUpdateRef(__instance) };
            if (__instance.Api?.Side != EnumAppSide.Server) return;
            var irrigation = BlightBlossomModSystem.Instance?.Config?.Irrigation;
            if (irrigation == null || !irrigation.RealisticWater) return;
            float? floor = BlightBlossom.Irrigation.WaterModel.FloorAt(__instance, irrigation);
            if (floor != null) waterDistance = BlightBlossom.Irrigation.WaterModel.FloorToVanillaDistance(floor.Value);
        }

        public static void Postfix(BlockEntitySoilNutrition __instance, double totalDays, float waterDistance, Before __state, ref bool __result)
        {
            if (!(__instance is BlockEntityFarmland be) || be.Api?.Side != EnumAppSide.Server) return;
            if (Drain(be, waterDistance, __state)) __result = true;
            BlightBlossomModSystem.Engine?.OnMoistureUpdated(be, totalDays);
        }

        /// <summary>
        /// Subsoil drainage over the hours vanilla just counted (none if vanilla skipped the update).
        /// The target is field capacity or the ground-water floor (waterDistance, as the prefix set
        /// it), whichever is higher. Returns true if the moisture changed.
        /// </summary>
        static bool Drain(BlockEntityFarmland be, float waterDistance, Before before)
        {
            var irrigation = BlightBlossomModSystem.Instance?.Config?.Irrigation;
            if (irrigation == null || !irrigation.SubsoilDrainage) return false;
            double hours = (lastUpdateRef(be) - before.LastDays) * be.Api.World.Calendar.HoursPerDay;
            if (hours <= 0) return false;
            var cls = BlightBlossom.Irrigation.Subsoil.At(be, irrigation);
            if (cls == null || cls == BlightBlossom.Irrigation.Drainage.Normal) return false;

            float floor = GameMath.Clamp(1 - waterDistance / 4f, 0, 1);
            float target = Math.Max(irrigation.FieldCapacity, floor);
            float after = moistureRef(be);
            float drained = BlightBlossom.Irrigation.Subsoil.Drain(before.Moisture, after, hours, retentionRef(be), target,
                BlightBlossom.Irrigation.Subsoil.Rate(cls.Value, irrigation));
            if (Math.Abs(drained - after) < 1e-5f) return false;
            moistureRef(be) = drained;
            return true;
        }
    }

    /// <summary>
    /// Growth speed: crops with an ideal moisture band grow at full speed inside it and slower when
    /// too dry or waterlogged, instead of vanilla's "wetter is always faster". Also shown in the
    /// vanilla info panel's growth speed, on both sides (the band is synced with the farmland data).
    /// </summary>
    [HarmonyPatch(typeof(BlockEntitySoilNutrition), nameof(BlockEntitySoilNutrition.GetGrowthRate))]
    public static class Patch_SoilNutrition_GetGrowthRate
    {
        public static void Postfix(BlockEntitySoilNutrition __instance, ref float __result)
        {
            if (!(__instance is BlockEntityFarmland be)) return;
            var config = BlightBlossomModSystem.Instance?.Config;
            if (config?.Growing == null || !config.Growing.IdealMoistureGrowth) return;
            if (!FieldStore.TryGet(be, out var st) || !st.HasBand) return;

            float m = be.MoistureLevel;
            float vanillaMoist = (float)Math.Pow(Math.Max(0.01, m * 100 / 70 - 0.143), 0.35);   // as in GetGrowthRate
            if (vanillaMoist <= 0) return;
            __result = __result / vanillaMoist * DiseaseEngine.GrowthFactor(m, st.IdealMin, st.IdealMax, st.Waterlogged, config.Growing, config.Disease.WaterloggedAbove);
        }
    }

    /// <summary>Right-click farmland with crushed lime to raise its pH.</summary>
    [HarmonyPatch(typeof(BlockEntitySoilNutrition), nameof(BlockEntitySoilNutrition.OnBlockInteract))]
    public static class Patch_SoilNutrition_OnBlockInteract
    {
        public static bool Prefix(BlockEntitySoilNutrition __instance, IPlayer byPlayer, ref bool __result)
        {
            if (!(__instance is BlockEntityFarmland be)) return true;
            var config = BlightBlossomModSystem.Instance?.Config;
            var slot = byPlayer?.InventoryManager?.ActiveHotbarSlot;
            if (slot?.Itemstack == null) return true;
            if (!DiseaseEngine.IsLime(config, slot.Itemstack)) return BaitPrefix(be, byPlayer, slot, ref __result);

            __result = true;
            if (__instance.Api.Side != EnumAppSide.Server) return false;
            var engine = BlightBlossomModSystem.Engine;
            if (engine == null) return false;

            if (engine.ApplyLime(be))
            {
                if (byPlayer.WorldData.CurrentGameMode != EnumGameMode.Creative)
                {
                    slot.TakeOut(1);
                    slot.MarkDirty();
                }
                __instance.Api.World.PlaySoundAt(new AssetLocation("game:sounds/block/sand"), be.Pos, 0, byPlayer);
            }
            return false;
        }

        /// <summary>
        /// Onions (or garlic, leeks, shallots) on empty farmland bait white rot out of the soil. On
        /// planted farmland, or with an item that baits nothing, vanilla carries on as normal.
        /// </summary>
        static bool BaitPrefix(BlockEntityFarmland be, IPlayer byPlayer, ItemSlot slot, ref bool __result)
        {
            if (be.GetCrop() != null) return true;
            var engine = BlightBlossomModSystem.Engine;
            // The client has no engine in multiplayer: claim the click if the item could bait anything.
            if (be.Api.Side != EnumAppSide.Server)
            {
                var cfg = BlightBlossomModSystem.Instance?.Config;
                if (!IsBaitItem(cfg, slot.Itemstack)) return true;
                __result = true;
                return false;
            }
            var baited = engine?.BaitedBy(slot.Itemstack);
            if (baited == null || baited.Count == 0) return true;

            __result = true;
            var result = engine.ApplyBait(be, baited);
            var sp = byPlayer as IServerPlayer;
            string names = string.Join(", ", baited.Select(p => Lang.Get(p.LangName)));
            switch (result)
            {
                case DiseaseEngine.BaitResult.Used:
                    if (byPlayer.WorldData.CurrentGameMode != EnumGameMode.Creative)
                    {
                        slot.TakeOut(1);
                        slot.MarkDirty();
                    }
                    be.Api.World.PlaySoundAt(new AssetLocation("game:sounds/block/dirt1"), be.Pos, 0, byPlayer);
                    break;
                case DiseaseEngine.BaitResult.NothingToBait:
                    sp?.SendIngameError("blightblossom-bait-none", Lang.Get("blightblossom:bait-none", names));
                    break;
                case DiseaseEngine.BaitResult.WrongConditions:
                    sp?.SendIngameError("blightblossom-bait-conditions", Lang.Get("blightblossom:bait-conditions", names));
                    break;
            }
            return false;
        }

        /// <summary>Client and server: does this item bait any disease (read from the merged config)?</summary>
        public static bool IsBaitItem(BlightConfig config, ItemStack stack)
        {
            string code = stack?.Collectible?.Code?.ToString();
            if (config?.Pathogens == null || code == null) return false;
            foreach (var entry in config.Pathogens.Values)
            {
                if (entry?["Enabled"]?.Value<bool>() == false) continue;
                if (!(entry?["Bait"] is Newtonsoft.Json.Linq.JObject bait) || (bait["Kill"]?.Value<float>() ?? 0) <= 0) continue;
                if (bait["Items"] is Newtonsoft.Json.Linq.JArray items && items.Values<string>().Any(pat => pat != null && Wildcard.Match(pat, code))) return true;
            }
            return false;
        }
    }
}

namespace BlightBlossom.Patches
{
    /// <summary>Client: forget symptoms of farmland that is removed or unloaded.</summary>
    [HarmonyPatch(typeof(BlockEntityFarmland), nameof(BlockEntityFarmland.OnBlockRemoved))]
    public static class Patch_Farmland_OnBlockRemoved
    {
        public static void Postfix(BlockEntityFarmland __instance)
        {
            if (__instance.Api?.Side == EnumAppSide.Client) SymptomRegistry.Forget(__instance);
        }
    }

    [HarmonyPatch(typeof(BlockEntityFarmland), nameof(BlockEntityFarmland.OnBlockUnloaded))]
    public static class Patch_Farmland_OnBlockUnloaded
    {
        public static void Postfix(BlockEntityFarmland __instance)
        {
            if (__instance.Api?.Side == EnumAppSide.Client) SymptomRegistry.Forget(__instance);
        }
    }

    /// <summary>
    /// Client: once a loaded farmland is set up, register its crop's symptoms again and redraw it,
    /// so sick crops look sick straight after a world loads (not only after the next update).
    /// </summary>
    [HarmonyPatch(typeof(BlockEntityFarmland), nameof(BlockEntityFarmland.Initialize))]
    public static class Patch_Farmland_Initialize
    {
        public static void Postfix(BlockEntityFarmland __instance, ICoreAPI api)
        {
            if (api?.Side != EnumAppSide.Client || !FieldStore.TryGet(__instance, out var st)) return;
            SymptomRegistry.OnFarmlandSynced(__instance, st, api.World);
            if (st.PlantInfected && __instance.Pos != null) api.World.BlockAccessor.MarkBlockDirty(__instance.Pos.UpCopy());
        }
    }

    /// <summary>Client, chunk tesselation thread: draw sick crops with their tinted textures.</summary>
    [HarmonyPatch(typeof(BlockCrop), nameof(BlockCrop.OnJsonTesselation))]
    public static class Patch_Crop_OnJsonTesselation
    {
        public static void Postfix(BlockCrop __instance, ref MeshData sourceMesh, BlockPos pos)
        {
            if (pos == null) return;
            var key = SymptomRegistry.Key(pos);
            if (SymptomRegistry.ByCropPos.IsEmpty || !SymptomRegistry.TryGet(pos, out var s) || s.Stage <= 0)
            {
                if (!SymptomRegistry.LastSick.IsEmpty) SymptomRegistry.LastSick.TryRemove(key, out _);
                return;
            }
            SymptomRegistry.LastSick[key] = (__instance, s.Look);
            try { TintedTextures.Apply(__instance, ref sourceMesh, s.Look, s.Stage); }
            catch { /* never break chunk drawing over a tint */ }
        }
    }
}
