using System;
using System.Text;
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
            DiseaseEngine.AppendInfo(__instance, dsc, config);
        }
    }

    /// <summary>
    /// Every vanilla moisture update, including catch-up: the prefix swaps vanilla's water rule for
    /// the mod's (see Irrigation.WaterModel); the postfix tracks how long farmland stays saturated
    /// (waterlogging).
    /// </summary>
    [HarmonyPatch(typeof(BlockEntitySoilNutrition), "updateMoistureLevel", new[] { typeof(double), typeof(float), typeof(bool), typeof(ClimateCondition) })]
    public static class Patch_SoilNutrition_UpdateMoisture
    {
        public static void Prefix(BlockEntitySoilNutrition __instance, ref float waterDistance)
        {
            if (__instance.Api?.Side != EnumAppSide.Server) return;
            var irrigation = BlightBlossomModSystem.Instance?.Config?.Irrigation;
            if (irrigation == null || !irrigation.RealisticWater) return;
            float? floor = BlightBlossom.Irrigation.WaterModel.FloorAt(__instance, irrigation);
            if (floor != null) waterDistance = BlightBlossom.Irrigation.WaterModel.FloorToVanillaDistance(floor.Value);
        }

        public static void Postfix(BlockEntitySoilNutrition __instance, double totalDays)
        {
            if (!(__instance is BlockEntityFarmland be) || be.Api?.Side != EnumAppSide.Server) return;
            BlightBlossomModSystem.Engine?.OnMoistureUpdated(be, totalDays);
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
            if (slot?.Itemstack == null || !DiseaseEngine.IsLime(config, slot.Itemstack)) return true;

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
            if (__instance.Api?.Side == EnumAppSide.Client) SymptomRegistry.Forget(__instance.Pos);
        }
    }

    [HarmonyPatch(typeof(BlockEntityFarmland), nameof(BlockEntityFarmland.OnBlockUnloaded))]
    public static class Patch_Farmland_OnBlockUnloaded
    {
        public static void Postfix(BlockEntityFarmland __instance)
        {
            if (__instance.Api?.Side == EnumAppSide.Client) SymptomRegistry.Forget(__instance.Pos);
        }
    }

    /// <summary>Client, chunk tesselation thread: draw sick crops with their tinted textures.</summary>
    [HarmonyPatch(typeof(BlockCrop), nameof(BlockCrop.OnJsonTesselation))]
    public static class Patch_Crop_OnJsonTesselation
    {
        public static void Postfix(BlockCrop __instance, ref MeshData sourceMesh, BlockPos pos)
        {
            if (pos == null || SymptomRegistry.ByCropPos.IsEmpty) return;
            if (!SymptomRegistry.TryGet(pos, out var s) || s.Stage <= 0) return;
            try { TintedTextures.Apply(__instance, ref sourceMesh, s.Look, s.Stage); }
            catch { /* never break chunk drawing over a tint */ }
        }
    }
}
