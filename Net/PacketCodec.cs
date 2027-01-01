using System;
using System.IO;
using StoneshardMP.Memory;
using StoneshardMP.Net.Packets;
using StoneshardMP.Features.Areas;
using StoneshardMP.Features.Bombs;
using StoneshardMP.Features.Breakables;
using StoneshardMP.Features.Caravan;
using StoneshardMP.Features.Chests;
using StoneshardMP.Features.Clock;
using StoneshardMP.Features.Combat;
using StoneshardMP.Features.Contracts;
using StoneshardMP.Features.Corpses;
using StoneshardMP.Features.Crimes;
using StoneshardMP.Features.Death;
using StoneshardMP.Features.Dev;
using StoneshardMP.Features.Doors;
using StoneshardMP.Features.Effects;
using StoneshardMP.Features.Gathering;
using StoneshardMP.Features.Music;
using StoneshardMP.Features.GroundEffects;
using StoneshardMP.Features.Join;
using StoneshardMP.Features.Loot;
using StoneshardMP.Features.Map;
using StoneshardMP.Features.Placeables;
using StoneshardMP.Features.Players;
using StoneshardMP.Features.Quests;
using StoneshardMP.Features.Recipes;
using StoneshardMP.Features.Rounds;
using StoneshardMP.Features.Summons;
using StoneshardMP.Features.Talk;
using StoneshardMP.Features.Trade;
using StoneshardMP.Features.Traps;
using StoneshardMP.Features.World;
namespace StoneshardMP.Net;

public static class PacketCodec
{
    // (LiteNetLib splits what's bigger than a datagram itself, into at most 65535 pieces of about 1 KB. A long game's
    // save, compressed, outgrew the 1 MB this was: the host couldn't send it, and players were left waiting (#68).)
    public const int MaxBytes = 32 * 1024 * 1024;
    public static byte[] Encode(IPacket packet, int from = 0, int to = Session.Everyone)
    {
        var writer = new SpanReadWrite();
        writer.Write(packet.Id); writer.Write((byte)from); writer.Write((byte)to);
        packet.Write(ref writer);
        if (writer.Position > MaxBytes) throw new InvalidDataException("Packet too large");
        return writer.GetBufferToPosition().ToArray();
    }
    public static IPacket Decode(ReadOnlySpan<byte> data, out byte from, out byte to)
    {
        if (data.Length < 3 || data.Length > MaxBytes) throw new InvalidDataException("Invalid packet length");
        var reader = new SpanReadWrite(data);
        byte id = reader.ReadByte(); from = reader.ReadByte(); to = reader.ReadByte();
        if (from >= 8 || (to >= 8 && to != 255)) throw new InvalidDataException("Invalid slot");
        IPacket packet = id switch
        {
            WelcomePacket.PacketId => WelcomePacket.Read(ref reader),
            JoinedPacket.PacketId => JoinedPacket.Read(ref reader),
            LeftPacket.PacketId => LeftPacket.Read(ref reader),
            StatePacket.PacketId => StatePacket.Read(ref reader),
            LookPacket.PacketId => LookPacket.Read(ref reader),
            EffectPacket.PacketId => EffectPacket.Read(ref reader),
            EffectEndPacket.PacketId => EffectEndPacket.Read(ref reader),
            BeamPacket.PacketId => BeamPacket.Read(ref reader),
            DecalPacket.PacketId => DecalPacket.Read(ref reader),
            ProfilePacket.PacketId => ProfilePacket.Read(ref reader),
            PartyPacket.PacketId => PartyPacket.Read(ref reader),
            WorldTickPacket.PacketId => WorldTickPacket.Read(ref reader),
            WorldActionPacket.PacketId => WorldActionPacket.Read(ref reader),
            AreaUnitsPacket.PacketId => AreaUnitsPacket.Read(ref reader),
            HelloPacket.PacketId => HelloPacket.Read(ref reader),
            RejectedPacket.PacketId => RejectedPacket.Read(ref reader),
            JoinRequestPacket.PacketId => JoinRequestPacket.Read(ref reader),
            JoinReplyPacket.PacketId => JoinReplyPacket.Read(ref reader),
            JoinWorldPacket.PacketId => JoinWorldPacket.Read(ref reader),
            JoinCharacterPacket.PacketId => JoinCharacterPacket.Read(ref reader),
            SaveRequestPacket.PacketId => SaveRequestPacket.Read(ref reader),
            HostLeftPacket.PacketId => HostLeftPacket.Read(ref reader),
            WorldReloadPacket.PacketId => WorldReloadPacket.Read(ref reader),
            WorldDataPacket.PacketId => WorldDataPacket.Read(ref reader),
            SharedCallPacket.PacketId => SharedCallPacket.Read(ref reader),
            QuestItemsPacket.PacketId => QuestItemsPacket.Read(ref reader),
            ContractPacket.PacketId => ContractPacket.Read(ref reader),
            LootPacket.PacketId => LootPacket.Read(ref reader),
            UnitHitPacket.PacketId => UnitHitPacket.Read(ref reader),
            EnemyAttackPacket.PacketId => EnemyAttackPacket.Read(ref reader),
            UnitKilledPacket.PacketId => UnitKilledPacket.Read(ref reader),
            UnitMovedPacket.PacketId => UnitMovedPacket.Read(ref reader),
            UnitEffectPacket.PacketId => UnitEffectPacket.Read(ref reader),
            TurnStatusPacket.PacketId => TurnStatusPacket.Read(ref reader),
            RoundPacket.PacketId => RoundPacket.Read(ref reader),
            DoorPacket.PacketId => DoorPacket.Read(ref reader),
            AreaOwnerPacket.PacketId => AreaOwnerPacket.Read(ref reader),
            MapMarkersPacket.PacketId => MapMarkersPacket.Read(ref reader),
            ChestPacket.PacketId => ChestPacket.Read(ref reader),
            StashPacket.PacketId => StashPacket.Read(ref reader),
            SlotsPacket.PacketId => SlotsPacket.Read(ref reader),
            BreakablePacket.PacketId => BreakablePacket.Read(ref reader),
            TrapDiscoveredPacket.PacketId => TrapDiscoveredPacket.Read(ref reader),
            CorpsesPacket.PacketId => CorpsesPacket.Read(ref reader),
            PlaceablesPacket.PacketId => PlaceablesPacket.Read(ref reader),
            PlaceableChangePacket.PacketId => PlaceableChangePacket.Read(ref reader),
            GroundEffectsPacket.PacketId => GroundEffectsPacket.Read(ref reader),
            GroundEffectChangePacket.PacketId => GroundEffectChangePacket.Read(ref reader),
            AssaultPacket.PacketId => AssaultPacket.Read(ref reader),
            AssaultWarningPacket.PacketId => AssaultWarningPacket.Read(ref reader),
            TalkPacket.PacketId => TalkPacket.Read(ref reader),
            UnitsViewRequestPacket.PacketId => UnitsViewRequestPacket.Read(ref reader),
            UnitsViewPacket.PacketId => UnitsViewPacket.Read(ref reader),
            RespawnPacket.PacketId => RespawnPacket.Read(ref reader),
            CheckpointPacket.PacketId => CheckpointPacket.Read(ref reader),
            CalmPacket.PacketId => CalmPacket.Read(ref reader),
            SleepPacket.PacketId => SleepPacket.Read(ref reader),
            RecipesPacket.PacketId => RecipesPacket.Read(ref reader),
            SummonsPacket.PacketId => SummonsPacket.Read(ref reader),
            SummonAttackedPacket.PacketId => SummonAttackedPacket.Read(ref reader),
            CaravanDataPacket.PacketId => CaravanDataPacket.Read(ref reader),
            CaravanStashUsePacket.PacketId => CaravanStashUsePacket.Read(ref reader),
            CaravanMovedPacket.PacketId => CaravanMovedPacket.Read(ref reader),
            NoisePacket.PacketId => NoisePacket.Read(ref reader),
            TraderPacket.PacketId => TraderPacket.Read(ref reader),
            GatherPacket.PacketId => GatherPacket.Read(ref reader),
            PlacedTrapsPacket.PacketId => PlacedTrapsPacket.Read(ref reader),
            PlacedTrapChangePacket.PacketId => PlacedTrapChangePacket.Read(ref reader),
            BombLandedPacket.PacketId => BombLandedPacket.Read(ref reader),
            SwarmReleasedPacket.PacketId => SwarmReleasedPacket.Read(ref reader),
            SituationsPacket.PacketId => SituationsPacket.Read(ref reader),
            EntranceUnlockedPacket.PacketId => EntranceUnlockedPacket.Read(ref reader),
            CartTravelPacket.PacketId => CartTravelPacket.Read(ref reader),
            CartRidePacket.PacketId => CartRidePacket.Read(ref reader),
            CartRideEndPacket.PacketId => CartRideEndPacket.Read(ref reader),
            LuteNotePacket.PacketId => LuteNotePacket.Read(ref reader),
            MapFogPacket.PacketId => MapFogPacket.Read(ref reader),
            StuckArrowPacket.PacketId => StuckArrowPacket.Read(ref reader),
            PlayerHitPacket.PacketId => PlayerHitPacket.Read(ref reader),
            PlayerMovedPacket.PacketId => PlayerMovedPacket.Read(ref reader),
            PlayerBlockPacket.PacketId => PlayerBlockPacket.Read(ref reader),
            SwapPacket.PacketId => SwapPacket.Read(ref reader),
            HostSettingsPacket.PacketId => HostSettingsPacket.Read(ref reader),
            _ => throw new InvalidDataException("Unknown packet ID")
        };
        if (reader.Position != reader.Length) throw new InvalidDataException("Trailing packet data");
        return packet;
    }
}

