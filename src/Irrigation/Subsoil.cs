using System;
using System.Runtime.CompilerServices;
using BlightBlossom.Data;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace BlightBlossom.Irrigation
{
    /// <summary>What a block under farmland does to water passing down through it.</summary>
    public enum SubsoilLayer
    {
        /// <summary>Soil, air, plants, wood: water seeps on through at the usual rate.</summary>
        Permeable,
        /// <summary>Gravel or sand: much coarser than topsoil, a capillary barrier that sheds water above field capacity.</summary>
        Coarse,
        /// <summary>Rock, masonry, metal, glass, ice, raw clay: water perches on it.</summary>
        Watertight
    }

    /// <summary>How fast farmland sheds water above field capacity.</summary>
    public enum Drainage { Normal, Free, Poor }

    /// <summary>
    /// Subsoil drainage. Free-draining subsoil sheds gravitational water above field capacity in
    /// about a day; clay, a hardpan or rock under the topsoil perches it, so the soil stays
    /// saturated for days. A coarse layer (gravel, sand) directly under fine soil is a capillary
    /// barrier: it holds the soil at field capacity but sheds anything wetter, as long as the
    /// coarse layer has somewhere to drain to.
    ///
    /// Drainage only acts on moisture above field capacity and above the ground-water floor
    /// (<see cref="WaterModel"/>): a water table is a water table, so gravel under a field beside
    /// a level channel still waterlogs.
    /// </summary>
    public static class Subsoil
    {
        /// <summary>What a block does to water seeping down, from its material and code path.</summary>
        public static SubsoilLayer Layer(EnumBlockMaterial material, string codePath)
        {
            if (codePath != null && codePath.StartsWith("rawclay")) return SubsoilLayer.Watertight;
            switch (material)
            {
                case EnumBlockMaterial.Gravel:
                case EnumBlockMaterial.Sand:
                    return SubsoilLayer.Coarse;
                case EnumBlockMaterial.Stone:
                case EnumBlockMaterial.Ore:
                case EnumBlockMaterial.Brick:
                case EnumBlockMaterial.Ceramic:
                case EnumBlockMaterial.Metal:
                case EnumBlockMaterial.Glass:
                case EnumBlockMaterial.Ice:
                case EnumBlockMaterial.Mantle:
                    return SubsoilLayer.Watertight;
                default:
                    return SubsoilLayer.Permeable;
            }
        }

        /// <summary>
        /// Drainage class from the block directly under the farmland and the one below that.
        /// Farmland straight on a watertight block drains poorly. Gravel or sand drains freely if
        /// what's under it lets the water out; on rock it has no outlet and counts as normal.
        /// </summary>
        public static Drainage Classify(SubsoilLayer below, SubsoilLayer twoBelow)
        {
            if (below == SubsoilLayer.Watertight) return Drainage.Poor;
            if (below == SubsoilLayer.Coarse) return twoBelow == SubsoilLayer.Watertight ? Drainage.Normal : Drainage.Free;
            return Drainage.Normal;
        }

        /// <summary>How fast excess above field capacity drains, relative to vanilla drying (1 = vanilla).</summary>
        public static float Rate(Drainage d, IrrigationSettings s)
        {
            switch (d)
            {
                case Drainage.Free: return Math.Max(1f, s.FreeDrainingRate);
                case Drainage.Poor: return GameMath.Clamp(s.PoorlyDrainedRate, 0f, 1f);
                default: return 1f;
            }
        }

        /// <summary>
        /// Moisture after drainage, given the moisture before and after one vanilla update.
        /// Vanilla dries soil by <paramref name="hours"/> / <paramref name="retentionHours"/> however
        /// wet it is; this changes that rate to <paramref name="rate"/> times vanilla for the water
        /// above <paramref name="target"/> (field capacity, or the ground-water floor if higher).
        /// Faster drainage never takes the soil below the target; slower drainage gives back part
        /// of what vanilla dried above the target. Rain falling in the same update is left alone.
        /// </summary>
        public static float Drain(float before, float after, double hours, float retentionHours, float target, float rate)
        {
            if (hours <= 0 || retentionHours <= 0 || Math.Abs(rate - 1f) < 1e-4f) return after;
            float dried = (float)Math.Min(1.0, hours / retentionHours);
            if (rate > 1f)
            {
                if (after <= target) return after;
                return Math.Max(target, after - (rate - 1f) * dried);
            }
            float aboveBefore = Math.Max(0f, before - target);
            float back = (1f - rate) * Math.Min(dried, aboveBefore);
            return Math.Min(1f, after + back);
        }

        class Cached { public double Hours = -1; public double Due = -1; public Drainage Class; }
        static readonly ConditionalWeakTable<BlockEntitySoilNutrition, Cached> cache = new ConditionalWeakTable<BlockEntitySoilNutrition, Cached>();

        /// <summary>Drainage class read from the world now, or null if the blocks below aren't loaded.</summary>
        public static Drainage? Scan(IBlockAccessor ba, BlockPos farmland)
        {
            if (ba == null || farmland == null) return null;
            var p1 = farmland.DownCopy();
            var p2 = farmland.DownCopy(2);
            if (ba.GetChunkAtBlockPos(p1) == null || ba.GetChunkAtBlockPos(p2) == null) return null;
            var b1 = ba.GetBlock(p1);
            var b2 = ba.GetBlock(p2);
            if (b1 == null || b2 == null) return null;
            return Classify(Layer(b1.BlockMaterial, b1.Code?.Path), Layer(b2.BlockMaterial, b2.Code?.Path));
        }

        /// <summary>
        /// Drainage class for this farmland, cached and rescanned about once per
        /// <see cref="IrrigationSettings.RecheckHours"/>, like the water around it. Null if the
        /// blocks below aren't loaded (then it drains as normal soil until they are).
        /// </summary>
        public static Drainage? At(BlockEntitySoilNutrition be, IrrigationSettings s)
        {
            var api = be?.Api;
            if (api == null || be.Pos == null) return null;
            double now = api.World.Calendar.TotalHours;
            var c = cache.GetValue(be, _ => new Cached());
            if (c.Hours >= 0 && now < c.Due && now >= c.Hours) return c.Class;
            var d = Scan(api.World.BlockAccessor, be.Pos);
            if (d == null) return null;
            c.Class = d.Value;
            c.Hours = now;
            c.Due = WaterModel.NextDue(now, s, api.World.Rand.NextDouble());
            return c.Class;
        }
    }
}
