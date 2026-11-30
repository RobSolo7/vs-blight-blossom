using System.Text;
using BlightBlossom.Strains;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace BlightBlossom.Patches
{
    /// <summary>Wild crops (not on farmland) drop seed tagged with their patch's strain.</summary>
    [HarmonyPatch(typeof(BlockCrop), nameof(BlockCrop.GetDrops))]
    public static class Patch_Crop_GetDrops_Wild
    {
        public static void Postfix(BlockCrop __instance, IWorldAccessor world, BlockPos pos, IPlayer byPlayer, ref ItemStack[] __result)
        {
            if (world?.Side != EnumAppSide.Server || __result == null || pos == null) return;
            var strains = BlightBlossomModSystem.Engine?.Strains;
            if (strains == null) return;
            if (world.BlockAccessor.GetBlockEntity(pos.DownCopy()) is BlockEntityFarmland) return;
            __result = strains.OnWildCropDrops(__instance, pos, byPlayer, __result);
        }
    }

    /// <summary>"Cabbage seeds (Bountiful)".</summary>
    [HarmonyPatch(typeof(CollectibleObject), nameof(CollectibleObject.GetHeldItemName))]
    public static class Patch_Collectible_GetHeldItemName
    {
        public static void Postfix(ItemStack itemStack, ref string __result)
        {
            if (StrainCatalog.TryGetStrain(itemStack, out var strain, out _))
                __result = __result + " (" + StrainCatalog.Name(strain) + ")";
        }
    }

    /// <summary>Strain effects in the seed tooltip.</summary>
    [HarmonyPatch(typeof(ItemPlantableSeed), nameof(ItemPlantableSeed.GetHeldItemInfo))]
    public static class Patch_Seed_GetHeldItemInfo
    {
        public static void Postfix(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world)
        {
            if (!StrainCatalog.TryGetStrain(inSlot?.Itemstack, out var strain, out var disease)) return;
            StrainCatalog.EnsureLoaded(world.Api);
            var def = StrainCatalog.Get(strain);
            dsc.AppendLine();
            dsc.AppendLine(string.Format("<font color=\"{0}\"><strong>{1}</strong></font>", def?.Color ?? "#e0b23c",
                Vintagestory.API.Config.Lang.Get("blightblossom:strain-tooltip-title", StrainCatalog.Name(strain))));
            foreach (var line in StrainCatalog.Describe(strain, disease)) dsc.AppendLine("• " + line);
            dsc.AppendLine(Vintagestory.API.Config.Lang.Get("blightblossom:strain-tooltip-hint"));
        }
    }
}
