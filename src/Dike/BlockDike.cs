using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace BlightBlossom.Dike
{
    /// <summary>
    /// Earth banks over a channel (blocktypes/dike.json), purely for looks: the water below stays
    /// ordinary water, so irrigation is unchanged. Dikes join up like fences: the {conn} variant
    /// names the open sides in n, s, w, e order, and a side is open towards another dike or towards
    /// an open trench with water in it. Hit and collision boxes cover the banks only, so a bucket
    /// reaches the water through the middle. Three planks on a straight dike make a crossing.
    /// </summary>
    public class BlockDike : Block
    {
        public const int PlanksPerCrossing = 3;
        static readonly (char side, BlockFacing face)[] Sides =
        {
            ('n', BlockFacing.NORTH), ('s', BlockFacing.SOUTH), ('w', BlockFacing.WEST), ('e', BlockFacing.EAST)
        };

        Cuboidf[] selectionBoxes, collisionBoxes;
        WorldInteraction[] interactions;

        public int Depth => int.Parse(Variant["depth"]);
        public string Conn => Variant["conn"];

        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);
            selectionBoxes = BankBoxes(Conn, 1f);
            collisionBoxes = BankBoxes(Conn, 0.9375f);
            if (api.Side == EnumAppSide.Client && (Conn == "ns" || Conn == "we"))
            {
                var planks = api.World.SearchItems(new AssetLocation("game", "plank-*"))
                    .Select(i => new ItemStack(i, PlanksPerCrossing)).ToArray();
                interactions = new[]
                {
                    new WorldInteraction { ActionLangCode = "blightblossom:blockhelp-dike-crossing", MouseButton = EnumMouseButton.Right, Itemstacks = planks }
                };
            }
        }

        /// <summary>
        /// The banks in 1/16 block units: every corner is bank, each closed side's middle too; the
        /// middle and the open arms are channel.
        /// </summary>
        public static Cuboidf[] BankBoxes(string conn, float top)
        {
            const float a = 5f / 16, b = 11f / 16;
            var boxes = new List<Cuboidf>
            {
                new Cuboidf(0, 0, 0, a, top, a), new Cuboidf(b, 0, 0, 1, top, a),
                new Cuboidf(0, 0, b, a, top, 1), new Cuboidf(b, 0, b, 1, top, 1)
            };
            if (!conn.Contains('n')) boxes.Add(new Cuboidf(a, 0, 0, b, top, a));
            if (!conn.Contains('s')) boxes.Add(new Cuboidf(a, 0, b, b, top, 1));
            if (!conn.Contains('w')) boxes.Add(new Cuboidf(0, 0, a, a, top, b));
            if (!conn.Contains('e')) boxes.Add(new Cuboidf(b, 0, a, 1, top, b));
            return boxes.ToArray();
        }

        public override Cuboidf[] GetSelectionBoxes(IBlockAccessor blockAccessor, BlockPos pos) => selectionBoxes;
        public override Cuboidf[] GetCollisionBoxes(IBlockAccessor blockAccessor, BlockPos pos) => collisionBoxes;

        /// <summary>
        /// Which sides of a dike at <paramref name="pos"/> are open, in n, s, w, e order. With none
        /// open it stays straight along <paramref name="straight"/> ("ns" or "we").
        /// </summary>
        public string ConnAt(IBlockAccessor ba, BlockPos pos, string straight)
        {
            var open = new System.Text.StringBuilder();
            foreach (var (side, face) in Sides)
            {
                if (OpensTo(ba, pos.AddCopy(face), face)) open.Append(side);
            }
            return open.Length == 0 ? straight : open.ToString();
        }

        bool OpensTo(IBlockAccessor ba, BlockPos npos, BlockFacing face)
        {
            var nb = ba.GetBlock(npos);
            if (nb is BlockDike) return true;
            // A crossing only carries the channel on along its own line.
            if (nb is BlockDikeCrossing crossing) return crossing.Conn == (face.Axis == EnumAxis.Z ? "ns" : "we");
            // An open trench: nothing at soil level, water further down.
            if (nb.Id != 0) return false;
            for (int dy = 1; dy <= Depth; dy++)
            {
                if (ba.GetBlock(npos.DownCopy(dy), BlockLayersAccess.Fluid)?.LiquidCode == "water") return true;
            }
            return false;
        }

        public override bool TryPlaceBlock(IWorldAccessor world, IPlayer byPlayer, ItemStack itemstack, BlockSelection blockSel, ref string failureCode)
        {
            if (!CanPlaceBlock(world, byPlayer, blockSel, ref failureCode)) return false;
            var facing = SuggestedHVOrientation(byPlayer, blockSel)[0];
            string conn = ConnAt(world.BlockAccessor, blockSel.Position, facing.Axis == EnumAxis.Z ? "ns" : "we");
            var block = world.GetBlock(CodeWithVariant("conn", conn));
            if (block == null) return false;
            block.DoPlaceBlock(world, byPlayer, blockSel, itemstack);
            return true;
        }

        public override void OnNeighbourBlockChange(IWorldAccessor world, BlockPos pos, BlockPos neibpos)
        {
            base.OnNeighbourBlockChange(world, pos, neibpos);
            if (world.Side != EnumAppSide.Server) return;
            string straight = Conn == "we" ? "we" : "ns";
            string conn = ConnAt(world.BlockAccessor, pos, straight);
            if (conn == Conn) return;
            var block = world.GetBlock(CodeWithVariant("conn", conn));
            if (block != null) world.BlockAccessor.ExchangeBlock(block.Id, pos);
        }

        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            var slot = byPlayer?.InventoryManager?.ActiveHotbarSlot;
            var held = slot?.Itemstack?.Collectible;
            if (held?.Code == null || held.Code.Domain != "game" || held.FirstCodePart() != "plank")
                return base.OnBlockInteractStart(world, byPlayer, blockSel);

            bool creative = byPlayer.WorldData.CurrentGameMode == EnumGameMode.Creative;
            if (Conn != "ns" && Conn != "we")
            {
                (world.Api as ICoreClientAPI)?.TriggerIngameError(this, "dike-straight", Lang.Get("blightblossom:dike-crossing-straight"));
                return false;
            }
            if (!creative && slot.StackSize < PlanksPerCrossing)
            {
                (world.Api as ICoreClientAPI)?.TriggerIngameError(this, "dike-planks", Lang.Get("blightblossom:dike-crossing-planks", PlanksPerCrossing));
                return false;
            }
            var crossing = world.GetBlock(new AssetLocation(Code.Domain,
                $"dikecrossing-{Variant["depth"]}-{Variant["soil"]}-{held.Variant["wood"]}-{Conn}"));
            if (crossing == null) return false;

            var pos = blockSel.Position;
            world.PlaySoundAt(new AssetLocation("game", "sounds/block/planks"), pos.X + 0.5, pos.Y + 0.5, pos.Z + 0.5, byPlayer);
            if (world.Side == EnumAppSide.Server)
            {
                world.BlockAccessor.SetBlock(crossing.Id, pos);
                if (!creative)
                {
                    slot.TakeOut(PlanksPerCrossing);
                    slot.MarkDirty();
                }
            }
            return true;
        }

        public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection selection, IPlayer forPlayer)
            => interactions == null
                ? base.GetPlacedBlockInteractionHelp(world, selection, forPlayer)
                : interactions.Concat(base.GetPlacedBlockInteractionHelp(world, selection, forPlayer) ?? new WorldInteraction[0]).ToArray();

        public override ItemStack OnPickBlock(IWorldAccessor world, BlockPos pos)
        {
            var straight = world.GetBlock(CodeWithVariant("conn", "ns"));
            return straight == null ? base.OnPickBlock(world, pos) : new ItemStack(straight);
        }
    }

    /// <summary>
    /// A straight dike with planks across it (blocktypes/dikecrossing.json). Breaking it takes the
    /// planks back up and leaves the dike underneath.
    /// </summary>
    public class BlockDikeCrossing : Block
    {
        public string Conn => Variant["conn"];

        Block Dike(IWorldAccessor world, string conn)
            => world.GetBlock(new AssetLocation(Code.Domain, $"dike-{Variant["depth"]}-{Variant["soil"]}-{conn}"));

        ItemStack Planks(IWorldAccessor world)
        {
            var plank = world.GetItem(new AssetLocation("game", "plank-" + Variant["wood"]));
            return plank == null ? null : new ItemStack(plank, BlockDike.PlanksPerCrossing);
        }

        public override void OnBlockBroken(IWorldAccessor world, BlockPos pos, IPlayer byPlayer, float dropQuantityMultiplier = 1)
        {
            if (world.Side != EnumAppSide.Server) return;
            var dike = Dike(world, Conn);
            if (dike == null)
            {
                base.OnBlockBroken(world, pos, byPlayer, dropQuantityMultiplier);
                return;
            }
            if (byPlayer?.WorldData.CurrentGameMode != EnumGameMode.Creative)
            {
                var planks = Planks(world);
                if (planks != null) world.SpawnItemEntity(planks, pos.ToVec3d().Add(0.5, 0.8, 0.5));
            }
            world.BlockAccessor.SetBlock(dike.Id, pos);
        }

        public override ItemStack[] GetDrops(IWorldAccessor world, BlockPos pos, IPlayer byPlayer, float dropQuantityMultiplier = 1)
        {
            var drops = new List<ItemStack>();
            var dike = Dike(world, "ns");
            if (dike != null) drops.Add(new ItemStack(dike));
            var planks = Planks(world);
            if (planks != null) drops.Add(planks);
            return drops.ToArray();
        }

        public override ItemStack OnPickBlock(IWorldAccessor world, BlockPos pos)
        {
            var dike = Dike(world, "ns");
            return dike == null ? base.OnPickBlock(world, pos) : new ItemStack(dike);
        }
    }
}
