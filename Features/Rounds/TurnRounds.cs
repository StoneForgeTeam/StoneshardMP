using System;
using System.Collections.Generic;
using System.Linq;
using StoneForge;
using StoneshardMP.Features.Areas;
using StoneshardMP.Features.Clock;
using StoneshardMP.Features.Players;
using StoneshardMP.Net;

// How long the player is busy (the game asks before every action): the gate on our turn in a round.
[assembly: HookScript(nameof(Scripts.scr_unitTurnGetTime))]
// What the game's own windows ask before a GUI action of ours (the inventory's clicks and menus).
[assembly: HookScript(nameof(Scripts.is_allow_actions))]

namespace StoneshardMP.Features.Rounds;

// Shared turn-based rounds (legacy: scr_mp_round_mode, scr_mp_turn_hold, scr_mp_hold_enemy_phase, scr_mp_tick_step's
// rounds). Where two or more players share a place and any of them needs turns - in combat, bleeding to death, on fire
// (TurnReasons) - play there goes in rounds instead of each action being a world turn: each player in turn, in slot
// order, one action each, then the enemies, all together. The place's owner (AreaOwnership) runs the rounds - its units
// are the real ones - and tells the others there where they are (RoundPacket); each of them tells it why they need turns
// and when they've acted (TurnStatusPacket).
// - The gate: until it's our turn, and once we've taken it, the game counts the player as busy (scr_unitTurnGetTime):
//   no walking, attacking, skipping or using anything. The game's windows ask is_allow_actions(true) before a GUI
//   action - which takes the busy word only while an enemy is attacking (in_battle) - so the gate is set on that too:
//   the inventory's clicks and menus can't start a use, an equip or a drop while we wait. Looking at a unit or
//   another player (InspectInRound) is not an action, so the game's Explore card stays available while we wait -
//   on enemies in battle too, whose hover and menu the game skips while its own word says busy: under the inspect
//   hold that word reads free. Cancelling a walk is not an action either: right-clicking clears our path and takes no
//   turn, so the gate is held open around that event too - only while there is a path to cancel. Opening a window is
//   not an action either: the game's own windows - the inventory's, the character's, the map's, the journal's, the
//   skills' - open while we wait without asking, but the pause menu's button asks the busy word before it opens, a
//   click on it or ESC alike, and turns away while it says busy - so the gate is held around that event too.
// - The enemies: the owner's own action would set them off at once (its player's alarm 4: the units' turns). It's held
//   till every player has acted; then they all move. A round where the owner was skipped has its world turn run then.
// - A player who hasn't acted in 30 s is skipped, so nobody holds a round up for good.
// - Others' actions aren't world turns of their own in a place with a round: the round's is (WorldClock asks Active) - a
//   player elsewhere would otherwise move the round's enemies mid-round.
// A new owner (the old one left mid-round) starts the rounds afresh.
public sealed class TurnRounds
{
    private const long TimeoutMs = 30000, StatusEveryMs = 1000;

    private readonly ModContext _context;
    private readonly Session _session;
    private readonly AreaOwnership _ownership;
    private readonly Func<bool> _inSharedWorld;
    // A player's stand-in in our game (none if they've none here).
    private readonly Func<int, Instance> _standIn;

    // Everyone: our reason (read every few frames), the last round we acted in, the game's turn count last seen.
    private TurnReason _reason;
    private int _actedRound = -1, _turns = -1, _frame;
    // Follower: what we last told the owner, and when; the round we've told it we acted in; and when our action began, while
    // it's still playing out (an act told only then - see Settled).
    private (TurnReason, int) _told;
    private long _toldAt;
    private int _toldActed = -1;
    private long _actingSince = -1;
    // Owner: each follower's reason and last round acted in; who was skipped this round; when the round last moved on;
    // whether the enemies' turn has begun (and when); what was last sent, and when.
    private readonly Dictionary<int, (TurnReason Reason, int ActedRound)> _status = new();
    private readonly HashSet<int> _skipped = new();
    private long _progressAt, _sentAt, _enemiesAt;
    private int _actedCount;
    private bool _enemiesTurn;
    private string _sent = "";
    // Owner: the followers our units are fighting (by slot), looked at every few frames.
    private readonly HashSet<int> _fought = new();
    // Held open while the game shows what can be inspected: looking at a unit spends no turn (InspectInRound).
    private int _inspect;
    // Held open while the game cancels a walk of ours: right-click clears the path and spends no turn either.
    private int _cancel;
    // Held open while the game opens a window of ours: the pause menu's button asks the busy word before it opens.
    private int _menu;

    public TurnRounds(ModContext context, Session session, AreaOwnership ownership, Func<bool> inSharedWorld,
        Func<int, Instance> standIn)
    {
        _context = context;
        _session = session;
        _ownership = ownership;
        _inSharedWorld = inSharedWorld;
        _standIn = standIn;
        ownership.Changed += (_, _) => Restart();
        Scripts.scr_unitTurnGetTime.After(context, call =>
        {
            if (!GateShut)
                return;
            // Under a hold the game's own word reads free: the owner's player carries the held units' turn
            // (alarm 4) all round, and the cursor script skips enemies in battle while it says busy - no
            // magnifier to hover, no card to open (InspectInRound) - and a right-clicked walk couldn't be
            // cancelled. The code a hold covers is the cursor's, the menus' and the cancel click's, and none
            // of it takes an action.
            if (Held)
                call.Result = 0;
            else if (call.Result.AsReal <= 0)
                call.Result = 1;
        });
        // (The game's GUI actions ask is_allow_actions(true) - which returns true whenever no enemy is attacking, whatever
        // scr_unitTurnGetTime says: a player waiting for their turn could open the inventory and use, equip or drop an
        // item from it - selecting, Alt-click, the right-click menu's "Use" - and the use itself, once the menu was up,
        // runs with no gate of its own (o_inv_consum's use event, ending in scr_allturn). Shut the gate on those too:
        // no GUI action while it isn't our turn. Under a hold it reads free instead (InspectInRound, and the
        // cancel click), which keeps the looking-around code - the cursor's and the menus' - working.)
        Scripts.is_allow_actions.After(context, call =>
        {
            if (!GateShut)
                return;
            // (Under a hold it reads free as well - the game's own blockers (the owner's held alarm 4, a
            // spell's animation, an overlay) would otherwise have the cursor skip enemies in battle, the
            // menus the game builds for looking around would not build at all, and a walk couldn't be
            // cancelled.)
            if (Held)
                call.Result = true;
            else if (call.Result.AsBool)
                call.Result = false;
        });
        // (Right-click cancels a walk: the path is cleared and no turn is taken - not an action, so it's legal while
        // we wait, as looking around is. The event asks is_allow_actions() first, so the gate is held open around it -
        // only when there's a walk to cancel, and the event takes no other action.)
        context.OnCode("gml_Object_o_floor_target_Mouse_54",
            before: (_, _) =>
            {
                if (GateShut && HasPath())
                    HoldCancel(true);
                return false;
            },
            after: (_, _) => HoldCancel(false));
        // (Opening the pause menu takes no turn either - not a click on its button, nor ESC, which fires the same
        // event on it when no window is open (o_escapeButtonController) - but the button asks the busy word first
        // and turns away while it says busy. Hold the gate around the event while we wait, so the menu opens; what
        // the menu holds - save, settings, quit - asks the game, not the world. The game's own blockers (an
        // animation, a birth, an invisible skill) still turn it away, as on any turn.)
        context.OnCode("gml_Object_o_gui_button_settings_Other_10",
            before: (_, _) =>
            {
                if (GateShut)
                    HoldMenu(true);
                return false;
            },
            after: (_, _) => HoldMenu(false));
        // (The units' turns: the player's alarm 4 - held, while the owner waits for the others, a frame at a time.)
        context.OnCode("gml_Object_o_player_Alarm_4", before: (self, _) =>
        {
            if (!HoldEnemies(self))
                return false;
            self.Alarm[4] = 1;
            return true;
        });
        session.On<TurnStatusPacket>(ReceiveStatus);
        session.On<RoundPacket>(ReceiveRound);
    }

    /// <summary>Whether rounds are on in our place (as its owner last said, or as we run them).</summary>
    public bool Active { get; private set; }

    /// <summary>The round's number.</summary>
    public int Round { get; private set; }

    /// <summary>The players in the round, in turn order.</summary>
    public IReadOnlyList<RoundSeat> Seats { get; private set; } = Array.Empty<RoundSeat>();

    /// <summary>Whose turn it is: the first player who hasn't acted; null once all have - the enemies'.</summary>
    public int? Current
    {
        get
        {
            foreach (var seat in Seats)
                if (!seat.Acted)
                    return seat.Slot;
            return null;
        }
    }

    /// <summary>Whether rounds are on here for someone's combat (not only bleeding or burning).</summary>
    public bool InCombat => Active && Seats.Any(s => s.Reason == (byte)TurnReason.Combat);

    /// <summary>Whether we're in the round.</summary>
    public bool InRound => Active && Seats.Any(s => s.Slot == _session.Slot);

    /// <summary>Whether a player is in the round (their actions aren't world turns of their own meanwhile).</summary>
    public bool Plays(int slot) => Active && Seats.Any(s => s.Slot == slot);

    /// <summary>Why we need turns.</summary>
    public TurnReason Reason => _reason;

    // The gate: in the round, and it isn't our turn - someone's before us, we've taken ours, or it's the enemies'.
    internal bool GateShut => InRound && Current != _session.Slot;

    // Inspection only: hold the gate while the game marks a unit for Shift-click or builds its right-click menu.
    // A count, not a flag: the cursor script and a menu event can be on the stack together.
    internal void HoldInspect(bool hold) => _inspect = Math.Max(0, _inspect + (hold ? 1 : -1));

    // Cancelling a walk only: hold the gate around the right-click that clears our path.
    private void HoldCancel(bool hold) => _cancel = Math.Max(0, _cancel + (hold ? 1 : -1));

    // Opening the pause menu only: hold the gate around the click or ESC that opens it.
    private void HoldMenu(bool hold) => _menu = Math.Max(0, _menu + (hold ? 1 : -1));

    // Whether code that takes no action is running under a hold: the game's two busy questions read free for it.
    private bool Held => _inspect > 0 || _cancel > 0 || _menu > 0;

    // Whether our player is walking: a path for the right-click to cancel.
    private static bool HasPath()
    {
        Instance player = OurPlayer.Instance;
        return !player.IsNone && player.Get("path").AsReal > 0.5;
    }

    public void Clear()
    {
        Active = false;
        Round = 0;
        Seats = Array.Empty<RoundSeat>();
        _reason = TurnReason.None;
        _actedRound = -1;
        _turns = -1;
        _told = default;
        _toldActed = -1;
        _actingSince = -1;
        _status.Clear();
        _skipped.Clear();
        _fought.Clear();
        _enemiesTurn = false;
        _inspect = 0;
        _cancel = 0;
        _menu = 0;
        _sent = "";
    }

    // Our role in the place changed (a new place, or a new owner): no round here until its owner says.
    private void Restart()
    {
        if (Active)
            _context.Log("Rounds over (the place's owner changed)");
        Active = false;
        Seats = Array.Empty<RoundSeat>();
        _told = default;
        _toldActed = -1;
        _actingSince = -1;
        _status.Clear();
        _skipped.Clear();
        _enemiesTurn = false;
        _sent = "";
    }

    public void Tick()
    {
        // (A hold is only for the game event it was opened in; never let one survive a failed hook.)
        _inspect = 0;
        _cancel = 0;
        _menu = 0;
        if (!_session.Connected || !_inSharedWorld() || !Gm.InGame || OurPlayer.Instance.IsNone)
        {
            if (Active || _turns >= 0)
                Clear();
            return;
        }
        if (++_frame % 10 == 0)
        {
            _reason = TurnReasons.Ours();
            if (_ownership.Role == AreaRole.Owner)
                FindFought();
        }
        // (An action on our turn - the game counted a turn: we've acted this round.)
        int turns = GameClock.Turns();
        if (turns != _turns)
        {
            if (_turns >= 0 && InRound && Current == _session.Slot)
                Acted();
            _turns = turns;
        }
        if (_ownership.Role == AreaRole.Owner)
            RunRounds();
        else if (_ownership.Role == AreaRole.Follower)
            TellOwner();
    }

    private void Acted()
    {
        if (_actedRound == Round)
            return;
        _actedRound = Round;
        _context.Log($"Round {Round}: acted");
        if (_ownership.Role == AreaRole.Follower)
        {
            _actingSince = Environment.TickCount64;
            TellOwner();
        }
    }

    // ---- follower ----

    // The owner hears we've acted only once our action has played out: the game counts the turn as the action starts, and
    // what it does to the owner's units - a knockback's move, sent as it lands (CombatSync) - comes frames later. Told
    // sooner, the owner would start the enemies' turn first, and a unit knocked back would still hit from where it was
    // (#60). Packets arrive in order, so the move is there before the act. (At most SettleMs: never a round held up.)
    private const long SettleMs = 3000;

    private void TellOwner(bool force = false)
    {
        long now = Environment.TickCount64;
        if (_actingSince >= 0 && (Settled() || now - _actingSince > SettleMs))
        {
            _actingSince = -1;
            force = true;
        }
        int acted = _actingSince >= 0 ? _toldActed : _actedRound;
        var status = (_reason, acted);
        if (!force && status == _told && now - _toldAt < StatusEveryMs)
            return;
        _told = status;
        _toldAt = now;
        _toldActed = acted;
        _session.Send(new TurnStatusPacket((byte)_reason, acted), to: _ownership.Owner);
    }

    // Whether our action has played out: our player free again (not locked, its turn's alarms run) and no knockback still
    // landing (o_knockback, the swoosh the game makes for each, lives until it has).
    private static bool Settled()
    {
        Instance player = OurPlayer.Instance;
        return !player.IsNone && !player.Get("lock_movement").AsBool && Math.Max(player.Alarm[4], player.Alarm[1]) <= 0
            && !Gm.InstanceExists(GameObjectId.o_knockback);
    }

    private void ReceiveRound(RemotePlayer from, RoundPacket round)
    {
        if (_ownership.Role != AreaRole.Follower || from.Slot != _ownership.Owner)
            return;
        if (round.Active && (!Active || round.Round != Round))
            _context.Log($"Round {round.Round}: {string.Join(", ", round.Seats.Select(s => s.Slot))}, then the enemies");
        Active = round.Active;
        Round = round.Round;
        Seats = round.Seats;
    }

    // ---- owner ----

    private void ReceiveStatus(RemotePlayer from, TurnStatusPacket status)
    {
        if (_ownership.Role == AreaRole.Owner)
            _status[from.Slot] = ((TurnReason)status.Reason, status.ActedRound);
    }

    // Owner: the round in our place - who's in it, who's acted, the enemies' turn, the next round.
    private void RunRounds()
    {
        long now = Environment.TickCount64;
        var here = _ownership.Others.ToList();
        foreach (int gone in _status.Keys.Where(slot => !_session.Players.Any(p => p.Slot == slot)).ToList())
            _status.Remove(gone);
        TurnReason ReasonOf(int slot) => slot == _session.Slot ? _reason
            : _status.GetValueOrDefault(slot).Reason is var told && told == TurnReason.None && _fought.Contains(slot) ? TurnReason.Combat : told;
        var slots = here.Prepend(_session.Slot).OrderBy(s => s).ToList();
        bool active = slots.Count >= 2 && slots.Any(s => ReasonOf(s) != TurnReason.None);
        if (!active)
        {
            if (Active)
                _context.Log("Rounds over");
            Active = false;
            Seats = Array.Empty<RoundSeat>();
            _enemiesTurn = false;
            Broadcast(now);
            return;
        }
        if (!Active)
        {
            Active = true;
            NewRound(now);
        }
        bool ActedIn(int slot) => _skipped.Contains(slot)
            || (slot == _session.Slot ? _actedRound == Round : (_status.TryGetValue(slot, out var told) ? told.ActedRound : -1) == Round);
        Seats = slots.Select(s => new RoundSeat(s, (byte)ReasonOf(s), ActedIn(s))).ToArray();
        int acted = Seats.Count(s => s.Acted);
        if (acted != _actedCount)
        {
            _actedCount = acted;
            _progressAt = now;
        }
        if (acted < Seats.Count)
        {
            // (Waited long enough for whoever's turn it is: skipped.)
            if (now - _progressAt > TimeoutMs && Current is { } late)
            {
                _skipped.Add(late);
                _context.Log($"Round {Round}: {NameOf(late)} didn't act in {TimeoutMs / 1000} s - skipped");
                _progressAt = now;
            }
        }
        else if (!_enemiesTurn)
        {
            // Everyone's acted: the enemies' turn - our held alarm 4 goes now; or, if we were skipped, a world turn.
            _enemiesTurn = true;
            _enemiesAt = now;
            Instance player = OurPlayer.Instance;
            if (_skipped.Contains(_session.Slot) && Math.Max(player.Alarm[4], player.Alarm[1]) <= 0)
                GameClock.Tick(_context);
        }
        else if (now - _enemiesAt > 100 && GameClock.TickReady())
            // (Their turn's over - everything it set off has finished: the next round.)
            NewRound(now);
        Broadcast(now);
    }

    // Owner: the followers one of our units is fighting - its target their stand-in. Their game can't tell: its units are
    // our copies, their AI off. And ours only counts what's after our own player (the game's count): an animal (a boar, a
    // bear) fighting a follower is in "npc combat" with their stand-in, which the game counts only near our player - the
    // rounds ended after its first turn while it went on attacking them (#70).
    private void FindFought()
    {
        _fought.Clear();
        var standIns = new Dictionary<Instance, int>();
        foreach (int slot in _ownership.Others)
            if (_standIn(slot) is { IsNone: false } unit && unit.Exists)
                standIns[unit.Persist()] = slot;
        if (standIns.Count == 0)
            return;
        foreach (Instance unit in Instances.All(GameObjectId.o_enemy))
        {
            if (!unit.Exists || unit.Get("state") is not { Kind: GmKind.String } state
                || state.AsString is not ("attack" or "threat" or "npc combat"))
                continue;
            if (Instance.Of(unit.Get("target")) is { IsNone: false } target && target.Exists
                && standIns.TryGetValue(target.Persist(), out int fought))
                _fought.Add(fought);
        }
    }

    private void NewRound(long now)
    {
        Round++;
        _skipped.Clear();
        _enemiesTurn = false;
        _actedCount = 0;
        _progressAt = now;
        _context.Log($"Round {Round}");
    }

    // Owner: whether the units' turn (our player's alarm 4, about to run) waits - in a round, for the others to act. Our
    // own action set it off: we've acted. (Never mid-loop: only as it starts, enemy_iteration 0.)
    private bool HoldEnemies(Instance player)
    {
        if (_ownership.Role != AreaRole.Owner || !InRound || _enemiesTurn || player.Get("enemy_iteration").AsReal != 0)
            return false;
        if (_actedRound != Round && !_skipped.Contains(_session.Slot))
            Acted();
        return Seats.Any(s => s.Slot != _session.Slot && !s.Acted);
    }

    private void Broadcast(long now)
    {
        string text = $"{Active}|{Round}|{string.Join(",", Seats)}";
        if (text == _sent && now - _sentAt < StatusEveryMs)
            return;
        _sent = text;
        _sentAt = now;
        var packet = new RoundPacket(Active, Round, Seats.ToArray());
        foreach (int follower in _ownership.Others)
            _session.Send(packet, follower);
    }

    /// <summary>A player's name: ours, or another's.</summary>
    public string NameOf(int slot) => slot == _session.Slot ? "You" : _session.Players.FirstOrDefault(p => p.Slot == slot)?.Name ?? "?";
}
