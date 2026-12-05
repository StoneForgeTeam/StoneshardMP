using StoneshardMP.Memory;
using StoneshardMP.Net.Packets;

namespace StoneshardMP.Features.Effects;

// A spell drawn as a line (Melting Ray: one sprite every 26 px from its caster to its target, by its own User Event 2).
// An Effect is a single sprite, so the line goes as its two ends and the three sprites - start, middle, end - and the
// receiving game lays them out again.
public readonly record struct BeamPacket(
    int InstanceId,
    int StartSprite,
    int MidSprite,
    int EndSprite,
    float X1,
    float Y1,
    float X2,
    float Y2,
    int Depth,
    float Frame,
    float Alpha,
    int Blend) : IPacket
{
    public const byte PacketId = 75;

    public byte Id => PacketId;

    public void Write(ref SpanReadWrite writer)
    {
        writer.Write(InstanceId);
        writer.Write(StartSprite);
        writer.Write(MidSprite);
        writer.Write(EndSprite);
        writer.Write(X1);
        writer.Write(Y1);
        writer.Write(X2);
        writer.Write(Y2);
        writer.Write(Depth);
        writer.Write(Frame);
        writer.Write(Alpha);
        writer.Write(Blend);
    }

    public static BeamPacket Read(ref SpanReadWrite reader) => new(
        InstanceId: reader.ReadInt32(),
        StartSprite: reader.ReadInt32(),
        MidSprite: reader.ReadInt32(),
        EndSprite: reader.ReadInt32(),
        X1: reader.ReadSingle(),
        Y1: reader.ReadSingle(),
        X2: reader.ReadSingle(),
        Y2: reader.ReadSingle(),
        Depth: reader.ReadInt32(),
        Frame: reader.ReadSingle(),
        Alpha: reader.ReadSingle(),
        Blend: reader.ReadInt32());
}
