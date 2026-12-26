using System;
using StoneForge;

// The scripts the rule rides: every long-lasting status is made, refreshed or extended through one of these - the
// making (scr_effect_create, which scr_modifier_change makes its new modifiers with too), the refresh
// (scr_effect_update), the extension (scr_modifier_change's adding of turns to one already on). Each carries the
// turns it's to last as a plain number, which is the one the rule multiplies.
// (scr_effect_create and scr_effect_update are declared already - CombatSync hooks them; scr_modifier_change - SleepSync
// does. A script is declared once per assembly, and hooked as often as there is a use for it.)
[assembly: HookScript(nameof(Scripts.scr_modifier_change))]

namespace StoneshardMP.Features.Clock;

// How many turns the long-lasting statuses take, over their own: the "Status length" rule (MpSettings) - automatic,
// the players in the world now, as the day's length is (TurnTime.StatusLength), or manual, the slider as it's set.
// The game's statuses are made with a number of turns each - a road altar's blessing 1440, the sleep's vigor 80 to
// 1500, a drug's or a training's or a medicine's its own - and this multiplies that as each is made, refreshed or
// extended: at 2, every blessing, meal, drug, training and artifact's effect on anyone lasts twice as many turns.
// A change of the rule in play stretches or shrinks the ones already on by the same share (1 to 2 doubles what's
// left of every one of them), so a status made under the old rule comes out as if it had been made under the new
// - and a join or a leave of the party is such a change, by the share, never the whole rule over what's on.
// Only the long ones: a status of under 60 turns - the fight's stances, stuns, bleeds and poisons - is as the game
// has it, and anything that damages by the turn is too (its ticks aren't for stretching), whatever its length -
// and the caravan's cooldowns are - the settling's rest and the horse's (their turns the price of the trip in
// days, the game's own word) - and so is a drug's withdrawal reaction (the Aftermath it leaves, its turns the
// drug's price, the game's own word) - and the drink's own course (drunkenness, the hangover after it, the bad
// trip): the game's word for what the cup costs when it comes down.
// A save's effects come back with the turns they were saved with - the rule's word of that time in them (is_load at
// their making). That word is recorded in the character data (so it goes wherever the character does: our saves, a
// client's character kept by the host, a checkpoint), and a load rescales what came by the share between it and the
// rule as it is now.
// The word the hooks stretch with is the word as the last tick applied it, not the live one, and the tick that
// rescales what's on is the one that moves the word: one atomic step, so a status made the frame a change arrives
// is stretched by the old word and rescaled by the share to the new - once, never both (the whole rule again over
// what it had already stretched was the doubling a join or a leave in flight gave).
public sealed class StatusLength
{
    // From here up, a status counts as long-lasting: the sleep's vigor at its shortest (80) is the least of the
    // family; the fight's own - stances, stuns, bleeds, poisons - lives under it.
    private const int LongDuration = 60;
    // The character data's key for the rule its effects' turns were last stretched by.
    private const string RecordKey = "mpStatusLength";
    // Set on an effect once rescaled: it stays one of the long ones even if shrunk under LongDuration (loaded alone,
    // before the others are back), so it's stretched back when they are.
    private const string LongMark = "mpLongStatus";
    // How many frames with no room change before a load's effects are taken to be all there.
    private const int SettleFrames = 30;

    private readonly Func<double> _statusLength;
    // The rule as it was last applied: the word the hooks stretch with, and the word the ones on carry - a change
    // rescales by the share between it and the live rule, and moves it (both at once, at the tick).
    private double _applied;
    // Whether a world was up the frame before: the edge into one is a save's (or a new game's) load.
    private bool _wasInGame;
    // A load under way, and the settled frames it has had: its recorded word is read, not written over, till then.
    private bool _loading;
    private int _settled;
    private readonly ModContext _context;
    // The game's one object every effect descends from (c_abstract_states, over both the buffs and the invisible
    // buffs), for sweeping them all on a change.
    private int _buffs = -2;
    // The blacklist, in one list: the effects the rule leaves as the game made them, whatever their length, never
    // its to stretch. Each entry is an object, or the kind it heads (a bleed of any limb's and the rest come
    // under theirs); _blacklist holds their indices, looked up at the first ask.
    private static readonly string[] Blacklist =
    {
        // the ones that damage by the turn - their ticks aren't for stretching
        "o_db_bleed_parent", "o_db_fire", "o_db_poison", "o_db_acid",
        // the caravan's cooldowns - the settling's rest and the horse's, their turns the price of the trip in days
        "o_db_caravan_cd", "o_db_caravan_cd_ko",
        // a drug's withdrawal reaction - the Aftermath al'qud's, hornet honey's, nikkaf's, paregoric's and the
        // bad trip's leave when the drug's turns run out, its turns the drug's price
        "o_db_drug_alqud", "o_db_drug_honey", "o_db_drug_nikkaf", "o_db_drug_paregoric", "o_db_drug_hungover",
        // the drink's own course - what the cup costs when it comes down
        "o_db_drunk", "o_db_hangover", "o_db_bad_trip",
    };
    private static int[] _blacklist = { };
    // (While held, the hooks stand down: the durations the mod puts on from the others' games are those games'
    // word already, the rule's work done where they were made. Held only across a call.)
    private static int _held;

    public StatusLength(ModContext context, Func<double> statusLength)
    {
        _context = context;
        _statusLength = statusLength;
        _applied = Math.Max(1.0, statusLength());
        Scripts.scr_effect_create.Before(context, Stretch);
        Scripts.scr_effect_update.Before(context, StretchRefresh);
        Scripts.scr_modifier_change.Before(context, StretchModifier);
        // (A load in place may never leave the game: the save being read says so too.)
        SaveData.OnLoaded(context, _ => BeginLoad());
    }

    private void BeginLoad()
    {
        if (_loading)
            return;
        _loading = true;
        _settled = 0;
    }

    /// <summary>Holds the rule off while it's held: the durations the mod puts on inside the hold are the world's
    /// word already (another game's, the rule's work done where they were made) - not to stretch again.</summary>
    public static IDisposable Hold() => new HoldScope();

    // The rule the hooks stretch with: the word as the last tick applied it (1, the game's own, at the least) -
    // not the live one. The live word is read at the tick alone, which rescales what's on and moves the word in
    // the one step: a fresh making between a change arriving and its tick stretches by the old word and the tick
    // rescales it by the share - once, to where a making under the new word would have put it. Stretched by the
    // new word there and then, the same tick would have multiplied the share over it again.
    private double Current() => _applied;

    // The turns of an effect being made (scr_effect_create(effect, duration, ...)), stretched by the rule.
    private bool Stretch(ScriptCall call)
    {
        // (The load's word is the game's is_load, at its eighth argument - and it comes as the game's true or false,
        // a boolean, not a number: read as a real only, it read as nothing, and every load's word was taken for a
        // fresh making and stretched - which was the statuses doubling again on every reload into the world.)
        // (Looked at first: a load at 1x of a save made at 2x has to be noticed too.)
        bool isLoad = call.Args.Length > 7 && call.Args[7].Kind is GmKind.Real or GmKind.Bool && call.Args[7].AsBool;
        if (isLoad)
            BeginLoad();
        if (isLoad || _held > 0 || call.Args.Length < 2 || Current() == 1)
            return false;
        double duration = call.Args[1].Kind == GmKind.Real ? call.Args[1].AsReal : -1;
        if (duration < LongDuration || StaysAsMade(call.Args[0].AsInt))
            return false;
        // (A remake of what's on - the game's buff trigger and buff change remake an effect with its own current
        // duration as a room or a location loads - isn't a fresh application either: stretching it again was the
        // doubling every enter and exit of a map gave a client's statuses.)
        bool remake = RemakeOfWhatIsOn(call, 2, 0, duration);
        if (remake)
            return false;
        call.Args[1] = duration * Current();
        return false;
    }

    // Whether the call remakes an effect that's already on its target with the very turns passed: the game's
    // preservation of what's on (o_buff_trigger's alarm, scr_buff_change, a modifier re-applied as saved), not a
    // new application of a base the rule is for.
    private static bool RemakeOfWhatIsOn(ScriptCall call, int targetArg, int objArg, double duration)
    {
        if (call.Args.Length <= targetArg || Instance.Of(call.Args[targetArg]) is not { IsNone: false, Exists: true } target)
            return false;
        int obj = call.Args[objArg].Kind == GmKind.Real ? call.Args[objArg].AsInt : -1;
        return UnitEffects.On(target).Exists(effect => effect.Object == obj && Math.Abs(effect.Duration - duration) < 0.5);
    }

    // The turns an effect is refreshed to (scr_effect_update(effect, target, duration, ...)), stretched by the
    // rule - unless the call remakes what's on with the turns it already has, the rule's word already in them:
    // the game's refresh of what's on passing its own current duration, the rule over it again was what's left
    // multiplied by the whole rule anew (the making and the extending tell the same remake away).
    private bool StretchRefresh(ScriptCall call)
    {
        if (_held > 0 || call.Args.Length < 3 || Current() == 1)
            return false;
        double duration = call.Args[2].Kind == GmKind.Real ? call.Args[2].AsReal : -1;
        if (duration < LongDuration || StaysAsMade(call.Args[0].AsInt))
            return false;
        if (RemakeOfWhatIsOn(call, 1, 0, duration))
            return false;
        call.Args[2] = duration * Current();
        return false;
    }

    // The turns a modifier is extended by and capped at (scr_modifier_change(target, modifier, add, max)), stretched
    // by the rule - the cap too, or it would clip what the rule has already stretched. A decrement (the vigor's turns
    // ticked down) is the game's own accounting, never an extension - stretched, the rule doubled what was left on
    // every tick of it - and a re-making of what's on with the turns it already has (a map crossed, the modifier
    // re-applied as saved) is the rule's word already. Only a fresh extension stretches.
    private bool StretchModifier(ScriptCall call)
    {
        if (_held > 0 || call.Args.Length < 4 || Current() == 1)
            return false;
        double add = call.Args[2].Kind == GmKind.Real ? call.Args[2].AsReal : -1;
        if (add <= 0 || RemakeOfWhatIsOn(call, 0, 1, add))
            return false;
        double max = call.Args[3].Kind == GmKind.Real ? call.Args[3].AsReal : -1;
        if (Math.Max(add, max) < LongDuration || StaysAsMade(call.Args[1].AsInt))
            return false;
        call.Args[2] = add * Current();
        call.Args[3] = max * Current();
        return false;
    }

    // A change of the rule in play: the long, turn-less statuses on stretch or shrink by the share between the two
    // (they're swept off every unit there is - culled ones too, off screen as they are). Out of the game there's
    // nothing on, so no rescale there - the coming of a world pins the rule instead.
    // Coming into a world, what's on carries the word it was saved under (Recorded), which needn't be the one in
    // force now (a host loads alone, the others not back yet). So the load takes the recorded word as the applied
    // one, and once its effects are all there the ordinary rescale maps them to now's. No record (a new game, or a
    // save from before it): the rule as it stands.
    public void Tick()
    {
        // The rule as it lives now (the mode's word, the players over it or the slider's) - the tick alone reads it,
        // and a change of it rescales what's on and moves the stretching word in the one step (Current).
        double now = Math.Max(1.0, _statusLength());
        if (!Gm.InGame)
        {
            _wasInGame = false;
            _loading = false;
            return;
        }
        if (!_wasInGame)
        {
            _wasInGame = true;
            BeginLoad();
        }
        bool changing = Rooms.IsChanging || Gm.InstanceExists(GameObjectId.o_smoothRoomChanger);
        if (_loading)
        {
            if (changing)
            {
                _settled = 0;
                return;
            }
            // (At once, so a making before the effects have settled stretches by the same word they carry.)
            if (_settled == 0)
                _applied = Recorded() ?? now;
            if (++_settled < SettleFrames)
                return;
            _loading = false;
        }
        if (now != _applied && _held == 0)
            Rescale(now);
        if (!changing)
            Record();
    }

    // The word the character data was saved under; null if it has none.
    private static double? Recorded()
        => Game.Global["characterDataMap"].AsDsMap is { Exists: true } character && character.Has(RecordKey)
            && character[RecordKey] is { Kind: GmKind.Real } word
            ? Math.Max(1.0, word.AsReal)
            : null;

    // The applied word kept in the live character data, so any save of it carries it.
    private void Record()
    {
        if (Game.Global["characterDataMap"].AsDsMap is { Exists: true } character)
            character[RecordKey] = _applied;
    }

    // What's on stretched or shrunk from the applied word to the new one, which becomes the applied.
    private void Rescale(double now)
    {
        if (_buffs < 0)
            _buffs = Gm.AssetGetIndex("c_abstract_states");
        if (_buffs < 0)
            return;
        double ratio = now / _applied;
        int stretched = 0;
        foreach (Instance effect in Instances.All(_buffs, true))
        {
            if (!effect.Exists)
                continue;
            GmValue duration = effect.Get("duration");
            if (duration.Kind != GmKind.Real
                || duration.AsReal < LongDuration && effect.Get(LongMark).Kind != GmKind.Real
                || StaysAsMade(effect.Get("object_index").AsInt))
                continue;
            effect["duration"] = Math.Round(duration.AsReal * ratio);
            effect[LongMark] = 1;
            stretched++;
        }
        // _context.Log($"Status length now {now:0.0#}x over {_applied:0.0#}x: {stretched} status effect(s) rescaled by {ratio:0.0#}.");
        _applied = now;
    }

    // Whether an object is the kind (or one of its children): none if there's no such object.
    private static bool IsKindOf(int kind, int obj) => kind >= 0 && (obj == kind || Gm.ObjectIsAncestor(obj, kind));

    // What the rule leaves as the game made it, whatever its length: anything on the blacklist - its objects, or
    // of their kind.
    private static bool StaysAsMade(int obj)
    {
        if (_blacklist.Length == 0)
        {
            var resolved = new int[Blacklist.Length];
            for (int i = 0; i < Blacklist.Length; i++)
                resolved[i] = Gm.AssetGetIndex(Blacklist[i]);
            _blacklist = resolved;
        }
        foreach (int kind in _blacklist)
            if (IsKindOf(kind, obj))
                return true;
        return false;
    }

    // The hold across one stretch of code, nested-safe: the last one out lifts it.
    private sealed class HoldScope : IDisposable
    {
        public HoldScope() => _held++;

        public void Dispose() => _held--;
    }
}
