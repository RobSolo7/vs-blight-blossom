using System;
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
    /// Grass grows on the banks over time, like on soil (<see cref="DikeGrass"/>). Breaking a grassy
    /// dike only clears the grass; breaking it again takes the dike.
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
                $"dikecrossing-{Variant["depth"]}-{Variant["soil"]}-{held.Variant["wood"]}-{Conn}-{Variant["grass"]}"));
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

        bool Grassy => DikeGrass.IsGrassy(Variant["grass"]);

        public override float GetResistance(IBlockAccessor blockAccessor, BlockPos pos)
            => Grassy ? DikeGrass.CutSeconds : base.GetResistance(blockAccessor, pos);

        // Client side only, every 40 ms while the button is held.
        public override float OnGettingBroken(IPlayer player, BlockSelection blockSel, ItemSlot itemslot, float remainingResistance, float dt, int counter)
            => !Grassy && DikeGrass.Guard.StillHeld(Environment.TickCount64)
                ? remainingResistance
                : base.OnGettingBroken(player, blockSel, itemslot, remainingResistance, dt, counter);

        /// <summary>A player breaking a grassy dike clears the grass and leaves the dike bare.</summary>
        public override void OnBlockBroken(IWorldAccessor world, BlockPos pos, IPlayer byPlayer, float dropQuantityMultiplier = 1)
        {
            if (byPlayer == null || !ClearGrass(world, pos, byPlayer, byPlayer.InventoryManager?.ActiveTool,
                byPlayer.WorldData?.CurrentGameMode == EnumGameMode.Creative))
            {
                base.OnBlockBroken(world, pos, byPlayer, dropQuantityMultiplier);
            }
        }

        /// <summary>Takes the grass off, leaving the bare dike. False if there's none to take.</summary>
        public bool ClearGrass(IWorldAccessor world, BlockPos pos, IPlayer byPlayer, EnumTool? tool, bool creative)
        {
            var bare = Grassy ? world.GetBlock(CodeWithVariant("grass", "none")) : null;
            if (bare == null) return false;
            if (world.Side == EnumAppSide.Client) DikeGrass.Guard.Cut(Environment.TickCount64);
            else if (!creative && DikeGrass.GivesDryGrass(Variant["grass"], tool))
            {
                var hay = world.GetItem(new AssetLocation("game", "drygrass"));
                if (hay != null) world.SpawnItemEntity(new ItemStack(hay), pos.ToVec3d().Add(0.5, 1.1, 0.5));
            }
            world.PlaySoundAt(new AssetLocation("game", "sounds/block/plant"), pos.X + 0.5, pos.Y + 0.5, pos.Z + 0.5, byPlayer);
            world.BlockAccessor.ExchangeBlock(bare.Id, pos);
            return true;
        }

        public override ItemStack OnPickBlock(IWorldAccessor world, BlockPos pos)
        {
            var straight = world.GetBlock(CodeWithVariants(new[] { "conn", "grass" }, new[] { "ns", "none" }));
            return straight == null ? base.OnPickBlock(world, pos) : new ItemStack(straight);
        }

        public override bool ShouldReceiveServerGameTicks(IWorldAccessor world, BlockPos pos, Random offThreadRandom, out object extra)
            => DikeGrass.ShouldTick(this, offThreadRandom, out extra);

        public override void OnServerGameTick(IWorldAccessor world, BlockPos pos, object extra = null)
            => DikeGrass.Tick(this, world, pos);
    }

    /// <summary>
    /// A straight dike with planks across it (blocktypes/dikecrossing.json). Breaking it takes the
    /// planks back up and leaves the dike underneath.
    /// </summary>
    public class BlockDikeCrossing : Block
    {
        public string Conn => Variant["conn"];

        Block Dike(IWorldAccessor world, string conn, string grass)
            => world.GetBlock(new AssetLocation(Code.Domain, $"dike-{Variant["depth"]}-{Variant["soil"]}-{conn}-{grass}"));

        ItemStack Planks(IWorldAccessor world)
        {
            var plank = world.GetItem(new AssetLocation("game", "plank-" + Variant["wood"]));
            return plank == null ? null : new ItemStack(plank, BlockDike.PlanksPerCrossing);
        }

        public override void OnBlockBroken(IWorldAccessor world, BlockPos pos, IPlayer byPlayer, float dropQuantityMultiplier = 1)
        {
            if (world.Side != EnumAppSide.Server) return;
            var dike = Dike(world, Conn, Variant["grass"]);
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
            var dike = Dike(world, "ns", "none");
            if (dike != null) drops.Add(new ItemStack(dike));
            var planks = Planks(world);
            if (planks != null) drops.Add(planks);
            return drops.ToArray();
        }

        public override ItemStack OnPickBlock(IWorldAccessor world, BlockPos pos)
        {
            var dike = Dike(world, "ns", "none");
            return dike == null ? base.OnPickBlock(world, pos) : new ItemStack(dike);
        }

        public override bool ShouldReceiveServerGameTicks(IWorldAccessor world, BlockPos pos, Random offThreadRandom, out object extra)
            => DikeGrass.ShouldTick(this, offThreadRandom, out extra);

        public override void OnServerGameTick(IWorldAccessor world, BlockPos pos, object extra = null)
            => DikeGrass.Tick(this, world, pos);
    }

    /// <summary>
    /// Grass on a dike's banks, a step at a time (none, verysparse, sparse, normal), like soil:
    /// it creeps in where the bank gets sun and it's warm enough, faster on richer soil, and dies
    /// back when the bank is covered or kept dark. A block gets a random tick every few in-game
    /// hours; at 1 in 8 a bare bank is fully grassed in about a week in good weather.
    /// </summary>
    public static class DikeGrass
    {
        public static readonly string[] Levels = { "none", "verysparse", "sparse", "normal" };
        const double TickChance = 0.125;
        const int SunNeeded = 12, DarkBelow = 5;
        const float MinTemperature = 4;

        /// <summary>How long clearing the grass off takes, by hand.</summary>
        public const float CutSeconds = 0.25f;
        public static readonly HoldGuard Guard = new HoldGuard();

        public static bool IsGrassy(string level) => Array.IndexOf(Levels, level) > 0;

        /// <summary>Full grown grass gives dry grass to a blade, like the game's tall grass.</summary>
        public static bool GivesDryGrass(string level, EnumTool? tool)
            => level == "normal" && (tool == EnumTool.Knife || tool == EnumTool.Scythe || tool == EnumTool.Sickle);

        /// <summary>
        /// Keeps a held button from going straight on from the grass into the dike: after a cut,
        /// bare dikes don't start breaking until the button has been let go for a moment.
        /// </summary>
        public class HoldGuard
        {
            const long AfterCutMs = 700, ReleasedMs = 250;
            long until = long.MinValue;

            public void Cut(long nowMs) => until = nowMs + AfterCutMs;

            /// <summary>Asked on every hit on a bare dike; each ask while held extends the hold.</summary>
            public bool StillHeld(long nowMs)
            {
                if (nowMs >= until) return false;
                until = nowMs + ReleasedMs;
                return true;
            }
        }

        static double SoilFactor(string soil) => soil switch
        {
            "verylow" => 0.35, "low" => 0.7, "compost" => 1.2, "high" => 1.3, _ => 1.0
        };

        public static bool ShouldTick(Block block, Random rand, out object extra)
        {
            extra = null;
            return rand.NextDouble() < TickChance * SoilFactor(block.Variant["soil"]);
        }

        public static void Tick(Block block, IWorldAccessor world, BlockPos pos)
        {
            int level = Array.IndexOf(Levels, block.Variant["grass"]);
            if (level < 0) return;
            var ba = world.BlockAccessor;
            var above = ba.GetBlock(pos.UpCopy());
            bool covered = above.SideSolid[BlockFacing.DOWN.Index];
            int sun = ba.GetLightLevel(pos, EnumLightLevelType.OnlySunLight);

            int next = level;
            if (covered || sun < DarkBelow) next = level - 1;
            else if (sun >= SunNeeded && level < Levels.Length - 1)
            {
                var climate = ba.GetClimateAt(pos, EnumGetClimateMode.NowValues);
                if (climate != null && climate.Temperature >= MinTemperature) next = level + 1;
            }
            if (next == level || next < 0) return;
            var to = world.GetBlock(block.CodeWithVariant("grass", Levels[next]));
            if (to != null) ba.ExchangeBlock(to.Id, pos);
        }
    }
}
