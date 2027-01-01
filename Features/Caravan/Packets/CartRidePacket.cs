using StoneshardMP.Memory;
using StoneshardMP.Net.Packets;

namespace StoneshardMP.Features.Caravan;

/// <summary>Sent to the paid passengers, or everyone for the story ride. Players within CartRide.Reach
/// of the sender in the same place ride along until CartRideEndPacket.</summary>
public readonly record struct CartRidePacket(string Place, short RiderCellX, short RiderCellY) : IPacket
{
    public const byte PacketId = 82;

    public byte Id => PacketId;

    public void Write(ref SpanReadWrite writer)
    {
        writer.Write(Place);
        writer.Write(RiderCellX);
        writer.Write(RiderCellY);
    }

    public static CartRidePacket Read(ref SpanReadWrite reader) => new(
        Place: reader.ReadString(),
        RiderCellX: reader.ReadInt16(),
        RiderCellY: reader.ReadInt16());
}
