using StoneshardMP.Memory;
using StoneshardMP.Net;
using StoneshardMP.Net.Packets;

namespace StoneshardMP.Features.Players;

/// <summary>We swapped places with them (the right-click menu's Swap): the place it happened in, and the cell we stood
/// on - the one they take. Our game moved us onto theirs already, as the game's own swap does; theirs moves them onto
/// ours the same way (scr_change_coordinat).</summary>
public readonly record struct SwapPacket(string Place, short CellX, short CellY) : IPacket
{
    public const byte PacketId = 80;

    public byte Id => PacketId;

    public void Write(ref SpanReadWrite writer)
    {
        writer.Write(Place);
        writer.Write(CellX);
        writer.Write(CellY);
    }

    public static SwapPacket Read(ref SpanReadWrite reader) => new(
        Place: reader.ReadString(),
        CellX: reader.ReadInt16(),
        CellY: reader.ReadInt16());
}
