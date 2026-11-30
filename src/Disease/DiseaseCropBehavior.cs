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
            return engine.OnGrowthStage(be, block, newGrowthStage, ref handling);
        }

        public override void OnPlanted(ICoreAPI api, ItemSlot itemslot, EntityAgent byEntity, BlockSelection blockSel)
        {
            // A freshly planted crop always starts healthy; the soil decides what happens next.
            if (api.World.BlockAccessor.GetBlockEntity(blockSel.Position) is BlockEntityFarmland be
                && FieldStore.TryGet(be, out var st) && st.PlantInfected)
            {
                st.ClearPlant();
                be.MarkDirty();
            }
        }
    }
}
