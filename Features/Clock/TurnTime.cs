using System;
using StoneForge;
using StoneshardMP.Features.Players;
using StoneshardMP.Net;

// A world turn's time (scr_timeUpdate(30), which scr_global_turn calls): hooked to share a turn's time out.
// (scr_global_turn itself isn't hooked - StoneForge hooks it for its own Turns.OnTurn, and a second claim of it
// was taken for granted here for a guard that the call's shape makes redundant: see Share.)
[assembly: HookScript(nameof(Scripts.scr_timeUpdate))]

namespace StoneshardMP.Features.Clock;

// Time shared out among the players: a world turn lets 30 seconds pass (scr_global_turn's scr_timeUpdate(30)), and every
// player's move is one (WorldClock) - so with more players the day went by that many times as fast. Each turn's time is
// 30 seconds over the day's length (DayLength) - the players in the world now: with two, a move is 15 seconds; with
// three, 10. What's left of a second carries to the next turn (the game keeps whole seconds), so time still adds up
// exactly.
// The day's stretch is the host's word (ServerSettings): automatic - its length is the players in the world now,
// written into the setting by the host's own game - with two, a day (2880 turns of the game's own) takes 5760 of
// the party's moves between them, 2880 of each player's own. Or by hand: the day-length multiplier set on the page
// (MpSettings), holding on its own - a game of one or not - when the mode says manual. Changed as the mode, the
// slider or the players move, the rate just carries on from now - the clock doesn't jump.
// Not in a round (TurnRounds): there everyone acts and then the world takes one turn - the round's - which keeps its 30.
// Only a turn's own time: sleeping, travelling and the rest let their time pass as ever.
// A move somewhere else - by a player in another place - is only that time passing here (PassTurnTime): not a world
// turn where we are, whose units don't act for it (WorldClock).
public sealed class TurnTime
{
    private const double SecondsPerTurn = 30;

    private readonly Session _session;
    private readonly MpSettings _settings;
    private readonly Func<bool> _inSharedWorld, _inRound;
    // The day's length as last logged: a move of it is the event - said once, so the log tells what the clock
    // was told.
    private double _appliedLength = -1;
    private readonly Action<string>? _log;
    // Whether the hook's liveness has been said (once: a line per turn would be a thousand a minute).
    private bool _probed;
    // The part of a second carried over.
    private double _carried;

    public TurnTime(ModContext context, Session session, MpSettings settings, Func<bool> inSharedWorld,
        Func<bool> inRound, Action<string>? log = null)
    {
        _session = session;
        _settings = settings;
        _inSharedWorld = inSharedWorld;
        _inRound = inRound;
        _log = log;
        Scripts.scr_timeUpdate.Before(context, call =>
        {
            if (!_probed)
            {
                _probed = true;
                _log?.Invoke($"The time hook is live (a call of {call.Args.Length} argument(s), first {call.Args[0].AsReal}).");
            }
            if (Share(call) is not { } seconds)
                return false;
            call.Args[0] = seconds;
            call.Result = Scripts.scr_timeUpdate.CallOriginal(call);
            return true;
        });
    }

    /// <summary>The day's length in turns over the game's own (2880 of them to a day): the setting as it stands -
    /// the host's word (ServerSettings), the players in the world written into it when the mode is automatic, or
    /// the multiplier set by hand (holding on its own too, a game of one or not). With two, a day of 5760 turns
    /// between them, each player's own moves to a day still the game's 2880.</summary>
    public double DayLength => Math.Max(1.0, _settings.DayLength.Value);

    /// <summary>The long-lasting statuses' length in turns over their own (StatusLength multiplies each status's
    /// turns as it's made, refreshed or extended): the same setting's word - the players in the world when the
    /// mode is automatic (a blessing made where three play lasts three times as many turns, and everyone's food
    /// keeps pace with the day), or the status slider. The same word on every screen: a status made on one
    /// stretches alike on all of them.</summary>
    public double StatusLength => Math.Max(1.0, _settings.StatusLength.Value);

    public void Clear()
    {
        _carried = 0;
    }

    /// <summary>A move elsewhere: its share of a turn's time passes here, and nothing else - no world turn, no units' turns
    /// (scr_timeUpdate, as the turn's own would).</summary>
    public void PassTurnTime()
    {
        if (!_session.Connected || !_inSharedWorld())
            return;
        // (Run as our player, as the game's own turns run it: an hour or a day passing goes on into the clock's triggers,
        // some of which read the instance running them - with none, the runner crashed. No player - between rooms -: the
        // time waits, carried, for the next.)
        Instance player = OurPlayer.Instance;
        if (player.IsNone || !player.Exists)
        {
            _carried += SecondsPerTurn / DayLength;
            return;
        }
        double share = SecondsPerTurn / DayLength + _carried;
        double whole = Math.Floor(share);
        _carried = share - whole;
        if (whole > 0)
            Game.CallScript("scr_timeUpdate", player, whole);
    }

    // A world turn's own time (its 30 seconds, nothing else) under a day stretched over the party or by hand, out of
    // a round: its share, whole seconds; null to leave the call as it is (the game's own pace, at 1).
    // The world turn is known by its call's shape, not by a flag of scr_global_turn's: the game's own code calls
    // scr_timeUpdate with the seconds first - 30, everything after left undefined (the script defaults it to zero) -
    // and only there (its other callers pass their stretch second, or the seconds of a passage of time - the cart's
    // ride). So the shape says whose time this is, whatever hooks live or don't: a turn whose wrap was never seen
    // passed its whole 30 through, and the day jumped as many steps at once as the multiplier and the party were large.
    private double? Share(ScriptCall call)
    {
        if (call.Args.Length < 1 || call.Args[0].AsReal != SecondsPerTurn || _inRound())
            return null;
        double dayLength = Math.Max(1.0, DayLength);
        if (dayLength == 1)
            return null;
        if (dayLength != _appliedLength)
        {
            _appliedLength = dayLength;
            // (Every player's move is one of the day's turns: the day takes 2880 of the game's turns over the
            // multiplier - the players in the world, or the one set by hand - between the party.)
            _log?.Invoke($"The day's time: a turn {SecondsPerTurn:0}s over {dayLength:0.0#} - a day of {2880 * dayLength:0} turns between them.");
        }
        double share = SecondsPerTurn / dayLength + _carried;
        double whole = Math.Floor(share);
        _carried = share - whole;
        return whole;
    }
}
