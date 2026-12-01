using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using BlightBlossom.Client;
using BlightBlossom.Data;
using Vintagestory.API.Client;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace BlightBlossom.Discovery
{
    /// <summary>
    /// The first time a player sees a disease on a crop near them (symptoms showing, within
    /// Visuals.DiscoveryRange), they get a chat message naming it, with a link to its handbook
    /// page. Once per disease per player; the server remembers who has seen what.
    /// </summary>
    public class DiscoveryClient
    {
        readonly ICoreClientAPI capi;
        readonly IClientNetworkChannel channel;
        readonly Func<BlightConfig> config;
        readonly HashSet<string> known = new HashSet<string>();
        /// <summary>False until the server has said what this player already knows (no messages before then).</summary>
        bool ready;
        long tickId;

        public DiscoveryClient(ICoreClientAPI capi, IClientNetworkChannel channel, Func<BlightConfig> config)
        {
            this.capi = capi;
            this.channel = channel;
            this.config = config;
        }

        public void Start()
        {
            tickId = capi.Event.RegisterGameTickListener(OnTick, 1000);
        }

        public void Stop()
        {
            if (tickId != 0) capi.Event.UnregisterGameTickListener(tickId);
            tickId = 0;
        }

        public void OnKnown(DiscoveredPacket packet)
        {
            known.Clear();
            foreach (var c in packet?.Codes ?? new string[0]) known.Add(c);
            ready = true;
        }

        void OnTick(float dt)
        {
            var cfg = config();
            if (!ready || cfg?.Visuals?.DiscoveryMessages != true || SymptomRegistry.ByCropPos.IsEmpty) return;
            var player = capi.World.Player?.Entity;
            if (player == null) return;

            double range = Math.Max(1, cfg.Visuals.DiscoveryRange);
            var pos = new BlockPos(0, 0, 0);
            foreach (var kv in SymptomRegistry.Snapshot())
            {
                var s = kv.Value;
                if (s.Stage <= 0 || string.IsNullOrEmpty(s.Pathogen) || known.Contains(s.Pathogen)) continue;
                var (x, y, z) = kv.Key;
                double dx = x + 0.5 - player.Pos.X, dy = y - player.Pos.Y, dz = z + 0.5 - player.Pos.Z;
                if (dx * dx + dy * dy + dz * dz > range * range) continue;

                pos.Set(x, y, z);
                Announce(s.Pathogen, CropName(pos));
                return; // one at a time, so two at once don't arrive as a wall of text
            }
        }

        static readonly Regex trailingParens = new Regex("\\s*\\(.*\\)\\s*$");

        string CropName(BlockPos pos)
        {
            try
            {
                var block = capi.World.BlockAccessor.GetBlock(pos);
                string name = block?.GetPlacedBlockName(capi.World, pos);
                if (!string.IsNullOrWhiteSpace(name)) return trailingParens.Replace(name, "").ToLowerInvariant();
            }
            catch { }
            return Lang.Get("blightblossom:discovery-crop");
        }

        void Announce(string code, string cropName)
        {
            known.Add(code);
            string name = Lang.Get("blightblossom:pathogen-" + code);
            string summaryKey = "blightblossom:pathogen-" + code + "-summary";
            string summary = Lang.HasTranslation(summaryKey, true, false) ? Lang.Get(summaryKey) : "";
            capi.ShowChatMessage(Lang.Get("blightblossom:discovery", name, cropName, summary, "handbook://blightblossom:disease-" + code));
            capi.Logger.Notification("[blightblossom] First sighting shown: {0} on {1}", code, cropName);
            channel.SendPacket(new DiscoverPacket { Code = code });
        }
    }
}
