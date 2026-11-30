using System;
using System.Collections.Generic;
using System.Linq;
using BlightBlossom.Data;
using BlightBlossom.Disease;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace BlightBlossom.Client
{
    /// <summary>
    /// Client-side visuals: builds the tinted crop textures once block textures are loaded,
    /// and puffs disease-coloured particles off sick crops near the player.
    /// </summary>
    public class SymptomClient
    {
        static readonly float[] spawnChance = { 0f, 0.15f, 0.4f, 0.8f };
        static readonly int[] maxParticles = { 0, 1, 2, 4 };

        readonly ICoreClientAPI capi;
        readonly BlightConfig config;
        readonly Dictionary<string, int> colors = new Dictionary<string, int>();
        readonly SimpleParticleProperties particles;
        long tickId, buildTickId;

        public SymptomClient(ICoreClientAPI capi, BlightConfig config)
        {
            this.capi = capi;
            this.config = config;

            particles = new SimpleParticleProperties(
                1, 1, ColorUtil.ToRgba(160, 255, 255, 255),
                new Vec3d(), new Vec3d(),
                new Vec3f(-0.04f, 0.02f, -0.04f), new Vec3f(0.04f, 0.08f, 0.04f),
                2.2f, -0.004f, 0.12f, 0.28f, EnumParticleModel.Quad)
            {
                OpacityEvolve = new EvolvingNatFloat(EnumTransformFunction.QUADRATIC, -16),
                WindAffectednes = 0.4f,
                SelfPropelled = false,
                ShouldDieInLiquid = true
            };
        }

        public void Start()
        {
            TintedTextures.Reset();
            TintedTextures.Enabled = config.Visuals.SymptomTextures;
            LoadPathogens();
            capi.Event.ReloadTextures += OnTexturesReloaded;
            if (config.Visuals.Particles && config.Visuals.ParticleAmount > 0)
                tickId = capi.Event.RegisterGameTickListener(OnTick, Math.Max(50, config.Visuals.ParticleIntervalMs));
            if (config.Visuals.SymptomTextures) buildTickId = capi.Event.RegisterGameTickListener(OnBuildTick, 100);
        }

        public void Stop()
        {
            capi.Event.ReloadTextures -= OnTexturesReloaded;
            if (tickId != 0) capi.Event.UnregisterGameTickListener(tickId);
            if (buildTickId != 0) capi.Event.UnregisterGameTickListener(buildTickId);
            SymptomRegistry.Clear();
            TintedTextures.Reset();
        }

        void LoadPathogens()
        {
            try
            {
                var pathogens = capi.Assets.Get(new AssetLocation(BlightBlossomModSystem.ModId, "config/pathogens.json")).ToObject<PathogensFile>();
                var looks = new Dictionary<string, string>();
                colors.Clear();
                foreach (var p in pathogens.Pathogens)
                {
                    colors[p.Code] = ParseColor(p.Color);
                    looks[p.Code] = string.IsNullOrEmpty(p.Look) ? SymptomLooks.Wilt : p.Look;
                }
                SymptomRegistry.Looks = looks;
            }
            catch (Exception e)
            {
                capi.Logger.Error("[blightblossom] Could not load pathogen looks: {0}", e);
            }
        }

        /// <summary>Make any symptom textures the renderer asked for, then redraw those crops.</summary>
        void OnBuildTick(float dt)
        {
            if (!TintedTextures.HasPending) return;
            var built = TintedTextures.BuildPending(capi);
            if (built.Count == 0) return;

            var wanted = new HashSet<(int, string)>(built);
            var ba = capi.World.BlockAccessor;
            var pos = new BlockPos(0, 0, 0);
            foreach (var kv in SymptomRegistry.Snapshot())
            {
                var (x, y, z) = kv.Key;
                pos.Set(x, y, z);
                var block = ba.GetBlock(pos);
                if (block != null && wanted.Contains((block.BlockId, kv.Value.Look))) ba.MarkBlockDirty(pos);
            }
        }

        /// <summary>Atlas positions are invalid after a texture reload: start over and redraw sick crops.</summary>
        void OnTexturesReloaded()
        {
            TintedTextures.Reset();
            var ba = capi.World.BlockAccessor;
            var pos = new BlockPos(0, 0, 0);
            foreach (var kv in SymptomRegistry.Snapshot())
            {
                var (x, y, z) = kv.Key;
                pos.Set(x, y, z);
                ba.MarkBlockDirty(pos);
            }
        }

        static int ParseColor(string hex)
        {
            try
            {
                hex = (hex ?? "#c9a227").TrimStart('#');
                int r = Convert.ToInt32(hex.Substring(0, 2), 16);
                int g = Convert.ToInt32(hex.Substring(2, 2), 16);
                int b = Convert.ToInt32(hex.Substring(4, 2), 16);
                return ColorUtil.ToRgba(170, r, g, b);
            }
            catch { return ColorUtil.ToRgba(170, 200, 160, 40); }
        }

        void OnTick(float dt)
        {
            var player = capi.World.Player?.Entity;
            if (player == null) return;
            double px = player.Pos.X, py = player.Pos.Y, pz = player.Pos.Z;
            var ba = capi.World.BlockAccessor;
            var rand = capi.World.Rand;
            var farmPos = new BlockPos(0, 0, 0);
            double range = Math.Max(1, config.Visuals.ParticleRange);
            float amount = Math.Max(0, config.Visuals.ParticleAmount);

            foreach (var kv in SymptomRegistry.Snapshot())
            {
                var (x, y, z) = kv.Key;
                double dx = x + 0.5 - px, dy = y - py, dz = z + 0.5 - pz;
                if (dx * dx + dy * dy + dz * dz > range * range) continue;

                // Drop entries whose farmland is gone, unloaded or healed.
                farmPos.Set(x, y - 1, z);
                if (!(ba.GetBlockEntity(farmPos) is BlockEntityFarmland be)
                    || !FieldStore.TryGet(be, out var st)
                    || !st.PlantInfected
                    || be.GetCrop() == null)
                {
                    SymptomRegistry.ByCropPos.TryRemove(kv.Key, out _);
                    continue;
                }

                var s = kv.Value;
                if (rand.NextDouble() > Math.Min(1f, spawnChance[s.Stage] * amount)) continue;

                particles.Color = colors.TryGetValue(s.Pathogen, out var c) ? c : ColorUtil.ToRgba(170, 200, 160, 40);
                particles.MinQuantity = 1;
                particles.AddQuantity = Math.Max(0, (int)Math.Round(maxParticles[s.Stage] * Math.Max(1f, amount)) - 1);
                particles.MinPos.Set(x + 0.15, y + 0.05, z + 0.15);
                particles.AddPos.Set(0.7, 0.5, 0.7);
                capi.World.SpawnParticles(particles);
            }
        }
    }
}
