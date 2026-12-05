using StoneshardMP.Memory;
using StoneshardMP.Net.Packets;

namespace StoneshardMP.Features.Effects;

// A burnt mark a spell leaves. Its sprite is a 2x2 sheet of four marks and the game draws one quarter of it - (xx, yy)
// in it - so the quarter goes with it.
public readonly record struct DecalPacket(
    int InstanceId,
    int Sprite,
    float X,
    float Y,
    int Depth,
    float XX,
    float YY,
    float Frame,
    float Alpha) : IPacket
{
    public const byte PacketId = 76;

    public byte Id => PacketId;

    public void Write(ref SpanReadWrite writer)
    {
        writer.Write(InstanceId);
        writer.Write(Sprite);
        writer.Write(X);
        writer.Write(Y);
        writer.Write(Depth);
        writer.Write(XX);
        writer.Write(YY);
        writer.Write(Frame);
        writer.Write(Alpha);
    }

    public static DecalPacket Read(ref SpanReadWrite reader) => new(
        InstanceId: reader.ReadInt32(),
        Sprite: reader.ReadInt32(),
        X: reader.ReadSingle(),
        Y: reader.ReadSingle(),
        Depth: reader.ReadInt32(),
        XX: reader.ReadSingle(),
        YY: reader.ReadSingle(),
        Frame: reader.ReadSingle(),
        Alpha: reader.ReadSingle());
}
