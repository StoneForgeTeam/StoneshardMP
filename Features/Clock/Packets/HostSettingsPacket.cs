using StoneshardMP.Memory;
using StoneshardMP.Net.Packets;

namespace StoneshardMP.Features.Clock;

// One rule's word as it travels: the rule's key - the setting's own ("dayLength") - and its value.
public readonly record struct HostRuleValue(string Key, float Value);

// Host to everyone: the rules of this game as the host's settings have them, a key and a value to each - this
// build's three: "turnMultiplier" (0 automatic, the players in the world now - or 1 manual, the lengths as they
// stand), "dayLength" and "statusLength" (turns over their own). Which rules travel is no fixed three: the host
// sends what its ServerSettings holds, and a client reads the ones it knows by their keys. All are the server's
// to set, so every game runs them as the host has them; the host sends this when a rule changes and to each
// player as they join (ServerSettings).
public readonly record struct HostSettingsPacket(HostRuleValue[] Rules) : IPacket
{
    public const byte PacketId = 81;

    public byte Id => PacketId;

    public void Write(ref SpanReadWrite writer)
    {
        writer.Write((ushort)Rules.Length);
        foreach (var rule in Rules)
        {
            writer.Write(rule.Key);
            writer.Write(rule.Value);
        }
    }

    public static HostSettingsPacket Read(ref SpanReadWrite reader)
    {
        int count = reader.Read<ushort>();
        var rules = new HostRuleValue[count];
        for (int at = 0; at < count; at++)
            rules[at] = new HostRuleValue(reader.ReadString(), reader.ReadSingle());
        return new HostSettingsPacket(rules);
    }
}
