using System;
using System.Collections.Generic;
using StoneForge;
using StoneshardMP.Features.Caravan;

namespace StoneshardMP.Features.Players;

// The rides' reach drawn on the ground (ReachDrawing): the square around whoever here is talking to the coachman
// (CartRide - the coachman's paid ride and the story's ride to Brynn), shown while the talk lasts so who stands in
// it is seen before the ride is taken - whoever stands in the square when the talk turns to a ride rides along in
// the dark. Only the coachman's talk draws a square; the rides off Verren's cart take their riders by the reach all
// the same, but no square shows around a talk with the cart.
public sealed class Reacher
{
    // The layer the rides' reach draws on (DrawReachLayer): one persistent, parentless instance, parked off
    // screen where the culling controller leaves it (it only takes o_cullingParent's children), whose Draw draws
    // the reach squares - around whoever here is talking to the coachman, and around our own talk. Under the
    // units standing in them and over the floor, where the game lays its own ground overlays
    // (o_aoe_range): SetReachDepth puts its depth there every frame, from the squares' highest tile.
    private sealed class ReachLayer : GameObject
    {
        private readonly Reacher _owner;
        private Instance _instance;

        public ReachLayer(Reacher owner) : base("ride_reach", "")
        {
            _owner = owner;
            Persistent = true;
        }

        // Replaces the default Draw: a parentless object's Draw stub is draw_self(), and this instance has no
        // sprite - the game throws "trying to draw non-existing sprite" at it. Our OnDraw is all it draws.
        protected override bool ReplacesDraw => true;

        // Made once the game has the object - a new object joins the game data at the game's next start, and
        // till then there's nothing to make. Persistent, so a room change doesn't take it; it draws nothing but
        // the reach, so it can sit through menus and single-player. Its depth is a placeholder till the first
        // squares come (SetReachDepth, every frame before the game's draw sorts by it).
        public void Ensure()
        {
            if (Index >= 0 && Game.Running && (_instance.IsNone || !_instance.Exists))
                _instance = Create(-10000, -10000, 0);
        }

        // The depth for this frame's squares (SetReachDepth): nothing till the game has the instance.
        public void Depth(int depth)
        {
            if (!_instance.IsNone && _instance.Exists)
                _instance["depth"] = depth;
        }

        protected override void OnDraw(Instance self) => _owner.DrawReachLayer();
    }

    private readonly ModContext _context;
    private readonly PlayerManager _players;
    private readonly Func<bool> _inSharedWorld;
    // The layer the rides' reach draws on (ReachLayer).
    private readonly ReachLayer _layer;
    // This frame's reach tiles (CollectReach): every cell the reach covers, each once however many squares
    // hold it - gathered in the Tick for the layer's depth (SetReachDepth) and again in the draw for the
    // tiles (DrawReachLayer).
    private readonly List<(int X, int Y)> _reaches = new();
    // (A draw that throws is logged once: a draw runs every frame - one line, not a thousand.)
    private bool _loggedDrawFailure;

    /// <summary>What a player (by slot) is in conversation with here - a talk, not a trade - or null if they aren't
    /// (TalkSync): the reach draws around whoever's talking to the coachman.</summary>
    public Func<int, Instance?>? TalkingDialogue { get; set; }

    /// <summary>The NPC our own conversation is with - a talk, not a trade, and not a listener's window (TalkSync),
    /// or null if we aren't in one: our own talk's reach draws around us.</summary>
    public Func<Instance?>? OurDialogue { get; set; }

    public Reacher(ModContext context, PlayerManager players, Func<bool> inSharedWorld)
    {
        _context = context;
        _players = players;
        _inSharedWorld = inSharedWorld;
        _layer = new ReachLayer(this);
        context.Objects.Add(_layer);
    }

    // Every frame (the mod's Tick): the layer made once the game has the object, and the reach layer's depth
    // under this frame's squares set before the game's draw sorts by it.
    public void Tick()
    {
        // (Nothing once the game lacks the object - a restart's need; the log says so.)
        if (Gm.InGame && _inSharedWorld())
            _layer.Ensure();
        SetReachDepth();
    }

    // The reach layer's Draw (ReachLayer): the rides' reach squares (CollectReach) - every tile the game's own
    // ground overlay for a ranged weapon's attack mode (o_aoe_range): its autotiled tile at half opacity, under
    // the units standing in the square and over the floor (SetReachDepth).
    private void DrawReachLayer()
    {
        // (A draw that throws must never let the throw out: the hook's boundary would let the game's own Draw run
        // in its place, and this layer's instance has no sprite - the game stops on it, "trying to draw
        // non-existing sprite". A bad view is skipped in the gathering, one bad frame draws nothing; the log has
        // the first.)
        try
        {
            _reaches.Clear();
            CollectReach(_reaches);
            ReachDrawing.Draw(_reaches);
        }
        catch (Exception e) { _logOnce(e); }
    }

    // Logs a draw failure once (a draw runs every frame: one line, not a thousand).
    private void _logOnce(Exception e)
    {
        if (_loggedDrawFailure)
            return;
        _loggedDrawFailure = true;
        _context.Log($"The reach draw threw and is skipped until it can: {e.Message}");
    }

    // The rides' reach (CartRide - the coachman's paid ride and the story's ride to Brynn): a ride with a reach
    // carries the players within CartRide.Reach cells of the rider's cell, and while someone here is talking to
    // the coachman, that reach shows around them - whoever stands in the square when the talk turns to a ride of
    // the reach rides along in the dark. Only the coachman's talk draws a square: the rides off Verren's cart take
    // their riders all the same (the story ride to Brynn by the reach - CartRide, type 3; the free cart between
    // settlements taking the whole place - CartTravel), but none shows around a talk with the cart. The game's
    // tile distance (Cell.DistanceTo) counts a diagonal as one step, so the reach is a square, not a circle.
    private void CollectReach(List<(int X, int Y)> into)
    {
        foreach (PlayerManager.View view in _players.Views)
        {
            // (The stand-ins as they are: live, visible, with a built look - a reach around a culled or an
            // invisible one would draw where no one stands.)
            if (view.Unit.IsNone || view.Unit.IsGone
                || view.Player.State is not { } state || !state.Visible
                || view.Sprites is not { IsDisposed: false })
                continue;
            try
            {
                if (TalkingDialogue?.Invoke(view.Player.Slot) is { } npc && CartRide.IsCoachman(npc))
                    ReachDrawing.AddSquare(into, state.CellX, state.CellY, CartRide.Reach);
            }
            catch (Exception e) { _logOnce(e); }
        }
        // Ours: the other games see the reach around the talker; our own talk draws it here too - around us,
        // as OurDialogue has it (a listener's window is no talk of ours: no reach then).
        try
        {
            if (OurDialogue?.Invoke() is { } ours && CartRide.IsCoachman(ours)
                && OurPlayer.State() is { Visible: true } mine)
                ReachDrawing.AddSquare(into, mine.CellX, mine.CellY, CartRide.Reach);
        }
        catch (Exception e) { _logOnce(e); }
    }

    // The reach layer's depth for this frame's squares (ReachDrawing.DepthFor), set from the Tick before the
    // game's draw sorts by it.
    private void SetReachDepth()
    {
        _reaches.Clear();
        CollectReach(_reaches);
        int? depth = ReachDrawing.DepthFor(_reaches);
        if (depth != null)
            _layer.Depth(depth.Value);
    }
}