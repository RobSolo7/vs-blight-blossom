using System.Text;
using BlightBlossom.Disease;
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
        public static void Postfix(BlockEntityFarmland __instance, ITreeAttribute tree)
        {
            if (tree.HasAttribute(FieldState.TreeKey) || FieldStore.TryGet(__instance, out _))
            {
                FieldStore.Get(__instance).FromTree(tree);
            }
        }
    }

    /// <summary>Infected plants return disease to the soil when broken or harvested.</summary>
    [HarmonyPatch(typeof(BlockEntityFarmland), nameof(BlockEntityFarmland.OnCropBlockBroken))]
    public static class Patch_Farmland_OnCropBlockBroken
    {
        public static void Prefix(BlockEntityFarmland __instance)
        {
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
            DiseaseEngine.AppendInfo(__instance, dsc, config.DefaultSoilPh);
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
