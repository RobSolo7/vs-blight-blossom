using ProtoBuf;

namespace BlightBlossom.Discovery
{
    /// <summary>Server -> client: the diseases this player has already seen.</summary>
    [ProtoContract]
    public class DiscoveredPacket
    {
        [ProtoMember(1)] public string[] Codes = new string[0];
    }

    /// <summary>Client -> server: the player has just seen this disease for the first time.</summary>
    [ProtoContract]
    public class DiscoverPacket
    {
        [ProtoMember(1)] public string Code;
    }
}
