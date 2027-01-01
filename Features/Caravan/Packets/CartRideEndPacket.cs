using StoneshardMP.Memory;
using StoneshardMP.Net.Packets;

namespace StoneshardMP.Features.Caravan;

/// <summary>To everyone: the sender's coachman ride has arrived - at the world-map tile it made for, with the
/// hours its journey took. Those riding along in the dark come out there: the hours on their clock, the room
/// changed, the rest of the journey - the game's own arrival, without the ride they didn't watch.</summary>
public readonly record struct CartRideEndPacket(int ToX, int ToY, double Hours) : IPacket
{
    public const byte PacketId = 83;

    public byte Id => PacketId;

    public void Write(ref SpanReadWrite writer)
    {
        writer.Write(ToX);
        writer.Write(ToY);
        writer.Write(Hours);
    }

    public static CartRideEndPacket Read(ref SpanReadWrite reader)
        => new(reader.Read<int>(), reader.Read<int>(), reader.ReadDouble());
}
