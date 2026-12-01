using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using BlightBlossom.Data;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace BlightBlossom.Irrigation
{
    /// <summary>
    /// How water in the ground keeps farmland moist, replacing vanilla's rule (any still water
    /// block on the same level wets everything within 3 blocks, diagonals included, the same
    /// whatever its size).
    ///
    /// Each water block nearby is a source, and sources add up: wetness falls off with real
    /// distance, so a long channel feeds a whole strip while a single block only wets its
    /// neighbours (water spreading from a point thins out in every direction). How high the water
    /// sits sets how wet the soil can get: water level with the soil means the water table is in
    /// the root zone (waterlogged); water a block down is the ideal of drained fields; two blocks
    /// down, capillary rise only helps a little.
    /// </summary>
    public static class WaterModel
    {
        /// <summary>
        /// Moisture floor 0..1 from water blocks at these offsets (x, y, z) from the farmland.
        /// y is the water's height relative to the farmland block (0 = same level).
        /// </summary>
        public static float Floor(IEnumerable<(int dx, int dy, int dz)> water, IrrigationSettings s)
        {
            int r = Math.Max(1, s.MaxDistance);
            float reach = Math.Max(0.05f, s.Reach);
            double raised = 0, level = 0, sunken = 0, deep = 0;
            foreach (var (dx, dy, dz) in water)
            {
                if (Math.Abs(dx) > r || Math.Abs(dz) > r) continue;
                double d = Math.Max(1.0, Math.Sqrt(dx * dx + dz * dz));
                double w = s.Strength * Math.Exp(-d / reach);
                if (dy >= 1) raised += w;
                else if (dy == 0) level += w;
                else if (dy == -1) sunken += w;
                else if (dy == -2) deep += w;
            }
            double f = 0;
            f = Math.Max(f, s.MaxRaised * (1 - Math.Exp(-raised)));
            f = Math.Max(f, s.MaxLevel * (1 - Math.Exp(-level)));
            f = Math.Max(f, s.MaxSunken * (1 - Math.Exp(-sunken)));
            f = Math.Max(f, s.MaxDeep * (1 - Math.Exp(-deep)));
            return (float)GameMath.Clamp(f, 0, 1);
        }

        /// <summary>The vanilla code takes a water distance and turns it into a floor of 1 - distance/4.</summary>
        public static float FloorToVanillaDistance(float floor) => 4f * (1f - GameMath.Clamp(floor, 0f, 1f));

        class Cached { public double Hours = -1; public float Floor; }
        static readonly ConditionalWeakTable<BlockEntitySoilNutrition, Cached> cache = new ConditionalWeakTable<BlockEntitySoilNutrition, Cached>();

        /// <summary>
        /// Moisture floor for this farmland from the water around it, or null if a neighbouring
        /// chunk isn't loaded yet (then vanilla's own value is kept until it is). Rescanned at most
        /// once per <see cref="IrrigationSettings.RecheckHours"/> in-game hours.
        /// </summary>
        public static float? FloorAt(BlockEntitySoilNutrition be, IrrigationSettings s)
        {
            var api = be?.Api;
            if (api == null || be.Pos == null) return null;
            double now = api.World.Calendar.TotalHours;
            var c = cache.GetValue(be, _ => new Cached());
            if (c.Hours >= 0 && now - c.Hours < Math.Max(0.1, s.RecheckHours) && now >= c.Hours) return c.Floor;

            var ba = api.World.BlockAccessor;
            int r = Math.Max(1, s.MaxDistance);
            var pos = new BlockPos(be.Pos.dimension);
            foreach (int dx in new[] { -r, r })
            foreach (int dz in new[] { -r, r })
            foreach (int dy in new[] { -2, 1 })
            {
                pos.Set(be.Pos.X + dx, be.Pos.Y + dy, be.Pos.Z + dz);
                if (ba.GetChunkAtBlockPos(pos) == null) return null;
            }

            var water = new List<(int, int, int)>();
            for (int dx = -r; dx <= r; dx++)
            for (int dz = -r; dz <= r; dz++)
            for (int dy = -2; dy <= 1; dy++)
            {
                pos.Set(be.Pos.X + dx, be.Pos.Y + dy, be.Pos.Z + dz);
                if (ba.GetBlock(pos, BlockLayersAccess.Fluid)?.LiquidCode == "water") water.Add((dx, dy, dz));
            }
            c.Floor = Floor(water, s);
            c.Hours = now;
            return c.Floor;
        }
    }
}
