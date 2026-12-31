using System;
using System.Collections.Generic;
using System.Linq;
using StoneForge;
using StoneshardMP.Features.Players;
using StoneshardMP.Net;

namespace StoneshardMP.Features.Vision;

// Another player out of our vision - the game hides their stand-in as it hides an enemy - always marked: the
// game's own "?" (o_hearing_indicator - what its hearing and the Pathfinder passive put on what we can't see)
// standing over them. Where they are is known (their game keeps telling us), so the "?" says so instead of
// nothing: it stands over them for as long as they're out of our sight.
// A marker is the game's own object, made as the game makes its lasting ones (scr_light_grid_turn_update:
// isDuration false, turns above zero - it never expires while its owner stays unseen), and then left to the game's
// own hand: o_hearing_indicator's Step puts it over its owner every step and fades it away - and destroys it - the
// moment its owner shows or dies. So nothing here ever retires one: a stand-in going, a player leaving, a room
// change and the mod unloading all take the stand-ins with them, and their markers go too - only refreshed every
// pass, so whatever made one expire meanwhile is put right again. Made straight from the object - never via
// scr_hearing_indicator_create - so Pathfinder's mark (effect 303 on what it hears) never lands on one of ours,
// and one already over the unit is left alone: one "?" per unit, whoever made it. All of it local: nothing is
// sent or heard of it - what each of us sees is ours.
public sealed class UnspottedMarks
{
    // (A made marker's turns: above zero, and never ticked down while isDuration is false.)
    private const double MarkTurns = 10;
    // (Where the game makes one, before its Step puts it over its owner.)
    private const double Offscreen = -10000;

    private readonly Session _session;
    private readonly PlayerManager _players;
    private readonly Func<bool> _inSharedWorld;
    // (The game's "?" object - looked up once the game has it.)
    private int _indicator = -1;
    // The "?" we made, by the unit each stands over - kept while it fades out, so a want returning reclaims it
    // instead of waiting for it to die and making another.
    private readonly Dictionary<Instance, Instance> _ours = new();
    // (The units a "?" we didn't make stands over - the game's hearing indicator over them (a noise, Pathfinder, a
    // light in the fog); it's theirs, we make none of ours over them.)
    private readonly HashSet<Instance> _heard = new();

    public UnspottedMarks(Session session, PlayerManager players, Func<bool> inSharedWorld)
    {
        _session = session;
        _players = players;
        _inSharedWorld = inSharedWorld;
    }

    public void Clear()
    {
        // (Nothing to retire: the game's Step fades a marker the moment its owner shows or dies, and every way out of
        // here takes the stand-ins - and so their markers - with it. Only what we remember is forgotten.)
        _ours.Clear();
        _heard.Clear();
    }

    public void Tick()
    {
        if (!_session.Connected || !_inSharedWorld() || !Gm.InGame || Rooms.IsChanging)
        {
            Clear();
            return;
        }
        if (_indicator < 0)
            _indicator = Gm.AssetGetIndex("o_hearing_indicator");
        if (_indicator < 0)
            return;
        Heard();
        MarkAll();
    }

    // Which units a "?" we didn't make stands over: the game's own hearing indicator over them. One per unit -
    // we make none of ours over a unit the game already marks, and ours is made when that one is gone.
    private void Heard()
    {
        _heard.Clear();
        foreach (Instance indicator in Instances.All(_indicator, includeCulled: true))
        {
            if (_ours.ContainsValue(indicator))
                continue;
            if (Instance.Of(indicator.Get("owner")) is { IsNone: false } owner && owner.Exists)
                _heard.Add(owner.Persist());
        }
    }

    private void MarkAll()
    {
        // Another player out of our vision - the game hides their stand-in as it hides an enemy - always marked.
        foreach (RemotePlayer player in _session.Players)
        {
            if (_players.UnitOf(player.Slot) is not { IsNone: false } standIn || !standIn.Exists)
                continue;
            if (!standIn.Get("visible").AsBool)
                Mark(standIn.Persist());
        }
        // (Entries whose marker is gone - the game's Step faded and destroyed it after its owner showed or died -
        // pruned, so a stand-in marked once and gone for good leaves nothing behind.)
        foreach (Instance unit in _ours.Keys.ToList())
            if (!_ours[unit].Exists)
                _ours.Remove(unit);
    }

    // The unit's "?": made when it has none of ours alive and none of the game's showing, and kept alive while the
    // unit stays out of our sight - retired by no hand of ours, for the game's Step fades it the moment its owner
    // shows or dies.
    private void Mark(Instance unit)
    {
        if (_ours.TryGetValue(unit, out Instance ours) && ours.Exists)
        {
            // (As the game's lasting ones: isDuration false, turns above zero - alive till its owner shows; whatever
            // made it expire meanwhile is put right again.)
            ours["isDuration"] = false;
            ours["turns"] = MarkTurns;
            return;
        }
        _ours.Remove(unit);
        // (A "?" we didn't make is showing: one per unit - leave it, and ours is made when it's gone.)
        if (_heard.Contains(unit))
            return;
        ours = Game.CallBuiltin("instance_create_depth", Offscreen, Offscreen, 0, _indicator).AsInstance;
        if (ours.IsNone || !ours.Exists)
            return;
        ours["owner"] = unit;
        ours["isDuration"] = false;
        ours["turns"] = MarkTurns;
        _ours[unit] = ours;
    }
}