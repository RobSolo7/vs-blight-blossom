using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace BlightBlossom.Disease
{
    /// <summary>
    /// Added to every crop block in a disease family at startup. The vanilla farmland calls
    /// TryGrowCrop on every growth stage, including catch-up growth after a chunk reloads.
    /// </summary>
    public class DiseaseCropBehavior : CropBehavior
    {
        public DiseaseCropBehavior(Block block) : base(block) { }

        public override bool TryGrowCrop(ICoreAPI api, IFarmlandBlockEntity farmland, double currentTotalHours, int newGrowthStage, ref EnumHandling handling)
        {
            var engine = BlightBlossomModSystem.Engine;
            if (engine == null || !(farmland is BlockEntityFarmland be)) return true;
            return engine.OnGrowthStage(be, block, newGrowthStage, currentTotalHours, ref handling);
        }

        public override void OnPlanted(ICoreAPI api, ItemSlot itemslot, EntityAgent byEntity, BlockSelection blockSel)
        {
            if (api.Side != EnumAppSide.Server) return;
            if (!(api.World.BlockAccessor.GetBlockEntity(blockSel.Position) is BlockEntityFarmland be)) return;

            // A freshly planted crop always starts healthy; the soil decides what happens next.
            // The seed is still in the slot at this point, so its strain can be read.
            var st = FieldStore.Get(be);
            st.ClearCrop();
            var crop = BlightBlossomModSystem.Engine?.Crops.Get(block);
            if (crop != null) st.Planted(crop.TypeName, crop.Family, crop.IdealMin, crop.IdealMax, BlightBlossomModSystem.Engine.Crops.OrderEffect(st.PrevFamily, crop.Family));
            if (BlightBlossomModSystem.Instance?.Config?.Strains?.Enabled != false
                && Strains.StrainCatalog.TryGetStrain(itemslot?.Itemstack, out var strain, out var disease))
            {
                st.Strain = strain;
                st.StrainDisease = disease;
            }
            be.MarkDirty();
        }
    }
}
