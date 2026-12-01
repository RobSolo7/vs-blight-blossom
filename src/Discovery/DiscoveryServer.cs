using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Server;

namespace BlightBlossom.Discovery
{
    /// <summary>
    /// Remembers, per player, which diseases they've already been told about. Stored in the
    /// player's own save data, so it survives restarts and follows them across sessions.
    /// </summary>
    public class DiscoveryServer
    {
        public const string DataKey = "blightblossom:discovered";

        readonly IServerNetworkChannel channel;
        readonly Func<string, bool> isKnownPathogen;

        public DiscoveryServer(IServerNetworkChannel channel, Func<string, bool> isKnownPathogen)
        {
            this.channel = channel;
            this.isKnownPathogen = isKnownPathogen;
        }

        public static HashSet<string> Parse(string stored)
            => new HashSet<string>((stored ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()));

        static HashSet<string> Get(IServerPlayer player)
        {
            var data = player?.ServerData?.CustomPlayerData;
            return data != null && data.TryGetValue(DataKey, out var v) ? Parse(v) : new HashSet<string>();
        }

        public void SendKnown(IServerPlayer player)
        {
            channel.SendPacket(new DiscoveredPacket { Codes = Get(player).ToArray() }, player);
        }

        public void OnDiscover(IServerPlayer player, DiscoverPacket packet)
        {
            var data = player?.ServerData?.CustomPlayerData;
            string code = packet?.Code;
            if (data == null || string.IsNullOrEmpty(code) || code.Contains(",") || !isKnownPathogen(code)) return;

            var set = Get(player);
            if (set.Add(code)) data[DataKey] = string.Join(",", set.OrderBy(c => c));
        }
    }
}
