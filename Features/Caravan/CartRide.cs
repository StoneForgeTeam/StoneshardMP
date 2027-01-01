using System;
using System.Collections.Generic;
using System.Linq;
using StoneForge;
using StoneshardMP.Features.Players;
using StoneshardMP.Features.World;
using StoneshardMP.Net;
using StoneshardMP.Net.Packets;

// The world map's carriage rides: a coachman's (scr_globalmapCutsceneCartCreate, type 2) and Verren's story ride to
// Brynn (type 3 - the same carriage, the same arrival: scr_smoothSaveSleep, type 12, while the ride's cutscene
// stands - already hookable for SleepSync).
[assembly: HookScript(nameof(Scripts.scr_globalmapCutsceneCartCreate))]

namespace StoneshardMP.Features.Caravan;

// A carriage ride is its rider's alone: the cart carried one player to a settlement while the players beside them
// stood still. Now whoever takes one - a coachman's paid ride, or Verren's story ride to Brynn - tells the others,
// and the players around them - within CartRide.Reach tiles of them, in the same place - ride along: in the dark,
// as another's sleep takes the room ("X is taking a carriage..."), till the ride arrives and they come out at the
// same settlement, its hours on their clock, the game's own arrival - no map, no cutscene of their own, and the
// rider pays the coachman for everyone in reach (CartFare). CartTravel handles Verren's free cart between
// settlements, and CaravanSync handles the caravan.
// While someone is talking to the coachman, the reach shows around them - Reacher's floating layer draws it
// from the talk they're in (IsCoachman, Reach here): who else is in the dark once the ride is taken. (Verren's
// cart's rides take their riders by the reach too, but no square shows around their talk.)
public sealed class CartRide
{
    // (How near to the rider a player stands to ride along: their cells, three moves or diagonals apiece. The
    // reach shows around whoever's talking to the coachman - Reacher's floating layer draws it from the talk.)
    internal const int Reach = 3;

    // The coachman the rides go by: the one a ride's rider is talking to (o_npc_tott's id_name - every game's own
    // copy of him makes the same word of it, however the area's syncing has him made here).
    internal static bool IsCoachman(Instance npc)
        => !npc.IsNone && npc.Exists && !npc.Get("id_name").IsUndefined && npc.Get("id_name").AsString == "coachman";

    private readonly ModContext _context;
    private readonly Session _session;
    private readonly Func<bool> _inSharedWorld;
    private readonly ModLocalization _texts;
    private readonly CartFare _fare;
    // (Riding along in the dark: whose ride we're under.)
    private bool _riding;
    private RemotePlayer? _rider;

    public CartRide(ModContext context, Session session, Func<bool> inSharedWorld)
    {
        _context = context;
        _session = session;
        _inSharedWorld = inSharedWorld;
        _texts = context.Localization;
        _fare = new CartFare(context, RiderCount);
        session.On<CartRidePacket>(ReceiveStart);
        session.On<CartRideEndPacket>(ReceiveEnd);
        // Departure and payment run in the same frame, before the next network poll. Only offer a paid ride
        // to the players counted for it: someone walking into range while the packet travels has no seat.
        Scripts.scr_globalmapCutsceneCartCreate.After(context, call =>
        {
            if (!Ready || call.Args.Length < 1 || call.Args[0].Kind != GmKind.Real
                || call.Args[0].AsInt is not (2 or 3) || OurPlayer.State() is not { } rider)
                return;
            var packet = new CartRidePacket(rider.Place, rider.CellX, rider.CellY);
            if (call.Args[0].AsInt == 3)
                _session.Send(packet);
            else
            {
                foreach (RemotePlayer passenger in Passengers(rider))
                    _session.Send(packet, passenger.Slot);
            }
        });
        // (Our ride has arrived: where it made for, and the hours it took - the animation passed them on our
        // clock. The arrival itself goes on: it's ours.)
        Scripts.scr_smoothSaveSleep.Before(context, call =>
        {
            if (!Ready || call.Args.Length < 3 || call.Args[1].Kind != GmKind.Real || call.Args[1].AsInt != 12
                || call.Args[2].Kind != GmKind.Real || Cutscene() is not { } cut)
                return false;
            _session.Send(new CartRideEndPacket(cut.Get("endGridX").AsInt, cut.Get("endGridY").AsInt,
                call.Args[2].AsReal));
            return false;
        });
    }

    private bool Ready => _session.Connected && _inSharedWorld();

    // Count seats in the same square that determines who rides along on receipt of the packet.
    private static bool InReach(PlayerState? passenger, string place, Cell rider)
        => passenger != null && passenger.Place == place && passenger.Cell.DistanceTo(rider) <= Reach;

    private IEnumerable<RemotePlayer> Passengers(PlayerState rider)
        => _session.Players.Where(p => InReach(p.State, rider.Place, rider.Cell));

    // Session.Players contains only the other players. Zero leaves the single-player map alone.
    private int RiderCount() => Ready && OurPlayer.State() is { } rider
        ? 1 + Passengers(rider).Count() : 0;

    // The ride under way on our world map, if it is (o_globalmap's cutscene).
    private static Instance? Cutscene()
    {
        if (!Gm.InstanceExists(GameObjectId.o_globalmap))
            return null;
        foreach (Instance map in Instances.All(GameObjectId.o_globalmap))
        {
            Instance cut = Instance.Of(map.Get("cutscene"));
            if (!cut.IsNone && cut.Exists)
                return cut;
        }
        return null;
    }

    // The rider gone with their ride under way (a crash, a kick, the session): out of the dark - the ride went
    // with them.
    public void Tick()
    {
        _fare.Tick();
        if (!_riding || _session.Connected && _rider is RemotePlayer rider && _session.Players.Contains(rider))
            return;
        _context.Log("The ride's rider is gone: out of the dark, staying where we stand");
        EndRide();
    }

    private void ReceiveStart(RemotePlayer from, CartRidePacket packet)
    {
        if (!Ready || !Gm.InGame || Rooms.IsChanging || _riding
            || !InReach(OurPlayer.State(), packet.Place, new Cell(packet.RiderCellX, packet.RiderCellY)))
            return;
        _context.Log($"{from.Name} took a coachman's ride: riding along in the dark");
        _riding = true;
        _rider = from;
        Blackout.Show(_texts.Get("cart.ride", from.Name));
    }

    // The ride has arrived: out of the dark, at the settlement it made for - our grid there, our coming
    // "by fast travel", the journey's hours on our clock, the room changed, the rest of the journey taken (the
    // game's own arrival, the rider's own, but for the ride we didn't watch).
    private void ReceiveEnd(RemotePlayer from, CartRideEndPacket packet)
    {
        if (!_riding || from != _rider)
            return;
        EndRide();
        if (!Gm.InGame || Rooms.IsChanging)
        {
            _context.Log($"The ride arrived at {packet.ToX},{packet.ToY} but we're between rooms - staying put");
            return;
        }
        _context.Log($"The ride arrived at {packet.ToX},{packet.ToY} ({packet.Hours:0.#} h): we come out there");
        Game.Global["playerGridX"] = packet.ToX;
        Game.Global["playerGridY"] = packet.ToY;
        Game.Global["position_tag"] = "fasttravel";
        Game.CallScript("scr_smoothSaveSleep", default, -4, 12, packet.Hours, true, false, false,
            Game.CallScript("scr_globaltile_get_room", default, packet.ToX, packet.ToY));
    }

    // (Out of the dark, whoever's ride it was. The session left behind: the same.)
    private void EndRide()
    {
        _riding = false;
        _rider = null;
        Blackout.Hide();
    }

    public void Clear()
    {
        _fare.Clear();
        EndRide();
    }
}
