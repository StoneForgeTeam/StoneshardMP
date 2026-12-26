using System;
using System.Collections.Generic;
using System.Linq;
using StoneForge;
using StoneshardMP.Features.Areas;
using StoneshardMP.Features.Clock;
using StoneshardMP.Features.Players;
using StoneshardMP.Features.Summons;
using StoneshardMP.Net;

// The game's attack: hooked to see what a follower's attacks do to the owner's units, and to send the owner's units'
// attacks on followers to their games.
[assembly: HookScript(nameof(Scripts.scr_attack))]
// A unit put on another cell (a knockback, a pull), and effects put on it: a follower's own, on its copies of the owner's
// units, go to the owner.
[assembly: HookScript(nameof(Scripts.scr_change_coordinat))]
[assembly: HookScript(nameof(Scripts.scr_effect_create))]
[assembly: HookScript(nameof(Scripts.scr_effect_update))]
// (A knockback - o_knockback's, from an attack or a skill: ours when its owner is our player.)
[assembly: HookScript(nameof(Scripts.scr_knockback))]
// Damage dealt any way but an attack - a skill's or spell's (scr_skill_damage, scr_damage_with_calc), a summon's, a
// throw's - all comes off a unit's health here: a follower's own, to one of the owner's units, goes to the owner.
[assembly: HookScript(nameof(Scripts.scr_simple_damage))]

namespace StoneshardMP.Features.Combat;

// Combat where players are together. Each game resolves the fights its own character is in - it has the real stats,
// gear, buffs and skills - and the units of the place's owner (AreaOwnership: whoever got there first) are the real ones
// (AreaUnits):
// - A follower's attacks: the follower rolls them against its copy of the owner's unit, as the game does (scr_attack: hit,
//   dodge, block, crit, its own weapon); what they did - the damage, and whether it left the unit with none - goes to
//   the owner, which deals it to the real unit as from that follower's stand-in. Whether it dies is the owner's to say: the
//   follower's copy is kept alive, and goes when the owner's roster says so (its corpse and loot come with the owner's).
//   Every attack on one of the owner's units in a follower's game is the follower's own: there, their AI is off.
// - What else a follower's own actions do to the owner's units goes to the owner too, from the game's own scripts for it:
//   a unit put on another cell (scr_change_coordinat) inside our player's attack or a knockback our player owns is
//   moved there on the owner (UnitMovedPacket); an effect put on one (scr_effect_create - a stun, a bleed - or refreshed:
//   scr_effect_update) inside our attack or knockback, or one our player owns (a skill's), is put on the real one, from
//   the follower's stand-in (UnitEffectPacket). Otherwise the owner's unit stays where it was and acts unstunned, and the
//   two games' units drift apart. Only ours: the game moves units and refreshes their own buffs (No Retreat...) for
//   reasons of its own, which are the owner's to have. The owner's roster then carries both back (AreaUnits: its cells,
//   and the effects on its units).
// - The owner's units' attacks on a follower: its enemies go for the follower's stand-in as for the player (it's in the
//   "Player" faction list). Their attack on it isn't resolved on the owner: the follower's game has its copy of the unit
//   attack the follower's character, with the character's real armour, dodge and block.
// - Kills: XP is shared. When a unit any player took part in dies on the owner, every player in that place within 20
//   tiles gets its XP - a follower's game works it out from its copy of the unit as the game does (o_enemy's Destroy), and
//   the owner's comes from the game's own death code.
// - Skills' and spells' damage: whatever a follower's own doing takes off one of the owner's units by the game's damage
//   (scr_simple_damage - where every skill, spell, summon and thrown hit ends; an attack's own hit is counted above) - its
//   source our player, our summon, or anything of theirs (the spell, the skill, the projectile: its owner) - goes to the
//   owner as a hit, as an attack's does. The effects such things put on it go too: theirs, not only an attack's.
// (Still to come: players knocked out.)
public sealed class CombatSync
{
    // (How near a kill a player gets its share of the XP, in tiles - the game's own reach for its player.)
    private const int KillXpReach = 20;

    private readonly ModContext _context;
    private readonly Session _session;
    private readonly AreaUnits _areaUnits;
    private readonly AreaOwnership _ownership;
    private readonly PlayerManager _players;
    private readonly Func<bool> _inSharedWorld;
    // Follower: attacks under way (one may start inside another: a counterattack), each on one of the owner's units with
    // its health before - or null, an attack on anything else.
    private readonly Stack<(Instance Target, long HostId, double Health)?> _attacks = new();
    // Owner: which players (slots) have hit each of our units (by sync id) - when it dies, a player took part.
    private readonly Dictionary<long, HashSet<int>> _hitBy = new();
    // Follower: inside the owner's unit's attack on us (ReceiveAttack) - what it does to itself is the owner's; and inside a
    // refresh of an effect (scr_effect_update), which makes one when it must - sent as the refresh, not again as made.
    private int _hostsAttack, _refreshing;
    // Follower: our player's own action under way - its attack, or a knockback it owns (each pushed as whether it's ours:
    // they nest) - while what it does to the owner's units is ours to send.
    private readonly Stack<bool> _actions = new();
    // Follower: damage being dealt (scr_simple_damage) to one of the owner's units - each with its health before, and
    // whether it's ours (sent to the owner) or not (undone here: the owner's own copy takes it) - or null, any other.
    private readonly Stack<(Instance Target, long HostId, double Health, bool Ours)?> _damages = new();
    private int _ourActions;
    // Follower: inside our Planar Exchange's swap (o_planar_exchange's alarm 0) - what it moves traded places.
    private int _swapping;
    // Inside a spell whose moves and effects reach the owner from its own alarms (Planar Exchange, Wormhole): what it does
    // to the owner's units, and why it isn't sent if it isn't, goes in the log - neither reached the host in a report
    // (#29), with nothing logged on either side.
    private int _tracing;
    // Owner: units a follower's swap (Planar Exchange) just moved - their player's stand-in, told its old cell again (a
    // stale state sent before the swap) before the swap's own state came, would move back onto it, and MakeWay pushes the
    // swapped unit aside. Not for a moment, while the follower's fresh state has their stand-in where the swap put it.
    private readonly Dictionary<Instance, long> _justSwapped = new();
    private const long SwappedKeepMs = 1500;

    public CombatSync(ModContext context, Session session, AreaUnits areaUnits, AreaOwnership ownership, PlayerManager players,
        Func<bool> inSharedWorld)
    {
        _context = context;
        _session = session;
        _areaUnits = areaUnits;
        _ownership = ownership;
        _players = players;
        _inSharedWorld = inSharedWorld;
        Scripts.scr_attack.Before(context, call =>
        {
            if (AttackOnPlayer(call))
            {
                _attacks.Push(null);
                Begin(false);
                return true;
            }
            _attacks.Push(Started(call));
            Begin(IsOurPlayer(call.Self));
            return false;
        });
        Scripts.scr_attack.After(context, _ =>
        {
            End();
            if (_attacks.Count > 0 && _attacks.Pop() is { } attack)
                Finished(attack);
        });
        // (A knockback our player owns: what it does is ours.)
        Scripts.scr_knockback.Before(context, call =>
        {
            Begin(call.Self.Exists && IsOurPlayer(Handles.Owner(call.Self.Get("owner"))));
            return false;
        });
        Scripts.scr_knockback.After(context, _ => End());
        // (A thrown net landing - ours: the net it puts on its target is ours. The game makes the net the target's own
        // effect, so it's known by this.)
        context.OnCode("gml_Object_o_net_throw_Alarm_0",
            before: (net, _) =>
            {
                Begin(!net.IsNone && IsOursDeep(net));
                return false;
            },
            after: (_, _) => End());
        // (Planar Exchange's swap, when its two are put in each other's place - ours when its owner is our player: it runs
        // from the spell's own alarm, not our player's action.)
        context.OnCode("gml_Object_o_planar_exchange_Alarm_0",
            before: (exchange, _) =>
            {
                bool ours = !exchange.IsNone && IsOursDeep(exchange);
                Trace("Planar Exchange", exchange, ours);
                Begin(ours);
                _swapping++;
                _tracing++;
                return false;
            },
            after: (_, _) =>
            {
                _swapping = Math.Max(0, _swapping - 1);
                _tracing = Math.Max(0, _tracing - 1);
                End();
            });
        // (Wormhole's mark taking its target back, from the mark's own alarms - ours when its owner is our player: what it
        // moves is ours, to the owner.)
        foreach (string alarm in new[] { "gml_Object_o_wormhole_mark_Alarm_2", "gml_Object_o_wormhole_mark_Alarm_3" })
            context.OnCode(alarm,
                before: (mark, _) =>
                {
                    bool ours = !mark.IsNone && IsOursDeep(mark);
                    Trace("Wormhole's mark", mark, ours);
                    Begin(ours);
                    _tracing++;
                    return false;
                },
                after: (_, _) =>
                {
                    _tracing = Math.Max(0, _tracing - 1);
                    End();
                });
        // (Wormhole's cast reaching its target - its debuff, o_db_wormhole, put on it: traced.)
        context.OnCode("gml_Object_o_wormhole_birth_Other_10",
            before: (birth, _) =>
            {
                Trace("Wormhole", birth, !birth.IsNone && IsOursDeep(birth));
                _tracing++;
                return false;
            },
            after: (_, _) => _tracing = Math.Max(0, _tracing - 1));
        // (A unit's death: o_enemy's Destroy, its children's too - they inherit it.)
        context.OnCode("gml_Object_o_enemy_Destroy_0", before: (self, _) =>
        {
            Destroyed(self);
            return false;
        });
        // (A follower's own actions on the owner's units: where they put them, and the effects they put on them.)
        Scripts.scr_change_coordinat.After(context, CoordinatesChanged);
        Scripts.scr_effect_create.After(context, EffectCreated);
        Scripts.scr_effect_update.Before(context, _ =>
        {
            _refreshing++;
            return false;
        });
        // (A skill's, spell's, summon's or throw's damage to one of the owner's units: ours, to the owner.)
        Scripts.scr_simple_damage.Before(context, call =>
        {
            _damages.Push(DamageStarted(call));
            return false;
        });
        Scripts.scr_simple_damage.After(context, _ =>
        {
            if (_damages.Count == 0 || _damages.Pop() is not { } damage)
                return;
            if (damage.Ours)
                Finished((damage.Target, damage.HostId, damage.Health));
            else
                Undone(damage.Target, damage.Health);
        });
        Scripts.scr_effect_update.After(context, call =>
        {
            _refreshing = Math.Max(0, _refreshing - 1);
            EffectRefreshed(call);
        });
        session.On<UnitMovedPacket>(ReceiveMove);
        session.On<PlayerMovedPacket>(ReceivePlayerMove);
        session.On<UnitEffectPacket>(ReceiveEffect);
        session.On<UnitHitPacket>(ReceiveHit);
        session.On<EnemyAttackPacket>(ReceiveAttack);
        session.On<SummonAttackedPacket>(ReceiveSummonAttack);
        session.On<UnitKilledPacket>(ReceiveKill);
    }

    public void Clear()
    {
        _attacks.Clear();
        _hitBy.Clear();
        _hostsAttack = 0;
        _refreshing = 0;
        _actions.Clear();
        _ourActions = 0;
        _damages.Clear();
        _justSwapped.Clear();
    }

    // Whether we run the place we're in with others (our units are the real ones), or follow whoever does (ours are copies).
    private bool Owning => _ownership.Role == AreaRole.Owner;
    private bool Following => _ownership.Role == AreaRole.Follower;

    // An action starting (whether it's our player's own), and the latest ending.
    private void Begin(bool ours)
    {
        bool counted = ours && Following;
        _actions.Push(counted);
        if (counted)
            _ourActions++;
    }

    private void End()
    {
        if (_actions.Count > 0 && _actions.Pop())
            _ourActions--;
    }

    // Whether an instance is our own player's character.
    // Damage starting (scr_simple_damage(target, amount), called as what deals it) to one of the owner's units - not
    // inside an attack on it already measured (its hit is the attack's). Ours (our player's, our summon's, their spell's
    // or skill's): sent to the owner. Anything else - a bleed or poison ticking, fire or acid underfoot, the place's own:
    // not ours to deal - the owner's copy takes it, in the owner's game, and we have its health from the roster.
    private (Instance, long, double, bool)? DamageStarted(ScriptCall call)
    {
        if (!Following || !_inSharedWorld() || call.Args.Length < 2 || Ours(call.Args[0]) is not var (target, hostId))
            return null;
        if (_attacks.Any(a => a is { } attack && attack.Target.Equals(target)))
            return null;
        bool ours = _ourActions > 0 || IsOursDeep(call.Self);
        return (target, hostId, target.Get("HP").AsReal, ours);
    }

    // Follower: damage that wasn't ours to one of the owner's units, undone - its health back as it was. Left, our copy
    // could die before the real one: the game killed it here ("Poacher dies", its XP) while the owner's lived on, and the
    // roster brought it back.
    private void Undone(Instance target, double health)
    {
        if (target.Exists && target.Get("HP").AsReal < health)
            target["HP"] = health;
    }

    // Whether an owner as the game keeps it (an instance, its id, or an object - Handles.Owner) is our player, our summon
    // or anything of theirs.
    internal static bool IsOursDeep(GmValue owner) => IsOursDeep(Handles.Owner(owner));

    // Whether something's ours: our player, our summon, or what one of them owns - a spell, a skill, a projectile (its
    // owner, or its owner's owner).
    internal static bool IsOursDeep(Instance thing)
    {
        for (int depth = 0; depth < 3 && !thing.IsNone && thing.Exists; depth++)
        {
            if (IsOurPlayer(thing))
                return true;
            GmValue owner = thing.Get("owner");
            if (owner.IsUndefined)
                return false;
            thing = Handles.Owner(owner);
        }
        return false;
    }

    // (A struct - the game makes some effects from a struct's method, which is then the call's self - is never ours:
    // Handles.Kept makes it none.)
    private static bool IsOurPlayer(Instance unit)
        => Handles.Kept(unit) is { IsNone: false } kept && kept.Exists
            && (OurPlayer.Instance is { IsNone: false } player && kept.Equals(player.Persist())
            // (Our summon's doing is ours, as our player's is: its caster's game runs it - SummonSync.)
            || SummonSync.IsOurs(kept));

    // ---- a follower's attacks ----

    // Follower: an attack starting - on one of the owner's units, its health now.
    private (Instance, long, double)? Started(ScriptCall call)
    {
        if (!Following || !_inSharedWorld() || call.Args.Length < 1)
            return null;
        Instance target = Instance.Of(call.Args[0]);
        if (target.IsNone || !target.Exists || _areaUnits.OwnerIdOf(target) is not { } hostId)
            return null;
        return Handles.Kept(target) is { IsNone: false } kept ? (kept, hostId, target.Get("HP").AsReal) : null;
    }

    // Follower: the attack done - what it took off the unit goes to the owner, and our copy stays alive till the owner
    // says otherwise.
    private void Finished((Instance Target, long HostId, double Health) attack)
    {
        if (!attack.Target.Exists)
            return;
        double health = attack.Target.Get("HP").AsReal, damage = attack.Health - health;
        if (damage <= 0)
            return;
        bool killed = health <= 0;
        if (killed)
            attack.Target["HP"] = 1;
        _session.Send(new UnitHitPacket(attack.HostId, (float)damage, killed), _ownership.Owner);
        _context.Log($"Hit the host's unit {attack.HostId}: {damage} damage{(killed ? ", leaving it none" : "")}");
    }

    // Owner: a follower's hit, dealt to our unit as the game deals damage (scr_simple_damage: the flash, its morale, its
    // reaction to being hit), from their stand-in - the unit's last attacker, so it turns on them, and its damage counted
    // against them. Left with none, it
    // dies in its next step.
    private void ReceiveHit(RemotePlayer from, UnitHitPacket hit)
    {
        if (!Owning || !Gm.InGame)
            return;
        Instance unit = _areaUnits.UnitOf(hit.UnitId);
        if (unit.IsNone)
        {
            _context.Log($"{from.Name} hit unit {hit.UnitId}, which isn't here any more");
            return;
        }
        if (!_hitBy.TryGetValue(hit.UnitId, out var hitters))
            _hitBy[hit.UnitId] = hitters = new();
        hitters.Add(from.Slot);
        Instance attacker = _players.UnitOf(from.Slot);
        if (!attacker.IsNone)
            unit["last_attacker"] = attacker;
        StoneForge.Combat.Hit(unit, hit.Damage, attacker);
        // (Counted against them as the game counts a hit's damage - scr_save_damage_received - so the unit weighs them
        // as it weighs our player choosing whom to fight: a follower hitting it from afar drew none of it, #47.)
        if (!attacker.IsNone && unit.Exists)
            Game.CallScript("scr_save_damage_received", unit, attacker, hit.Damage);
        // (Their copy had no health left: neither has ours - the two may have differed by a rounding.)
        if (hit.Killed && unit.Exists && unit.Get("HP").AsReal > 0)
            unit["HP"] = 0;
        _context.Log($"{from.Name} hit unit {hit.UnitId} ({Gm.ObjectGetName(unit.Get("object_index").AsInt)}): {hit.Damage} damage, "
            + $"{unit.Get("HP").AsReal} health left");
    }

    // ---- the owner's units attacking followers ----

    // Owner: one of our units attacking a player's stand-in - not resolved here (the stand-in has none of their stats):
    // sent to their game, and the unit's turn goes on as the attack would have taken it.
    private bool AttackOnPlayer(ScriptCall call)
    {
        if (!Owning || call.Args.Length < 1)
            return false;
        // (Our own player's - or our summon's - attack on a stand-in isn't an enemy's to send to their game: it resolves
        // here, as friendly fire - FriendlyFire's Combat.OnAttack sends its damage to the stand-in's player.)
        if (IsOursDeep(call.Self))
            return false;
        Instance target = Instance.Of(call.Args[0]);
        if (target.IsNone || !target.Exists || target.Get("object_index").AsInt != _players.ObjectIndex)
            return false;
        Instance attacker = call.Self;
        // (As scr_attack starts: nothing dealt yet, and the attacker's turn taken - unless it's a forced attack.)
        attacker["attack_result"] = "";
        attacker["is_deal_damage"] = false;
        if (!attacker.Get("force_attack").AsBool)
            Units.EndTurn(attacker);
        call.Result = 0;
        GmValue slot = target.Get("mp_slot");
        if (slot.IsUndefined || _areaUnits.SyncIdOf(attacker) is not { } unitId)
            return true;
        // (A summon's stand-in: its caster's game has the real one.)
        if (target.Get("mp_summon") is { Kind: GmKind.Real } summon)
            _session.Send(new SummonAttackedPacket(unitId, (long)summon.AsReal), slot.AsInt);
        else
            _session.Send(new EnemyAttackPacket(unitId), slot.AsInt);
        return true;
    }

    // Follower: one of the owner's units attacks us - our copy of it attacks our character, as a forced attack (its turn
    // is the owner's; ours aren't run here).
    private void ReceiveAttack(RemotePlayer from, EnemyAttackPacket attack)
    {
        if (!Following || from.Slot != _ownership.Owner || !_inSharedWorld() || !Gm.InGame)
            return;
        Instance unit = _areaUnits.LocalOf(attack.UnitId), player = OurPlayer.Instance;
        if (unit.IsNone || player.IsNone)
        {
            _context.Log($"The host's unit {attack.UnitId} attacked us, but {(unit.IsNone ? "we've no copy of it" : "we've no character")}");
            return;
        }
        _hostsAttack++;
        try { StoneForge.Combat.Attack(unit, player, forced: true); }
        finally { _hostsAttack--; }
    }

    // Caster: one of the owner's units attacks our summon - our copy of it attacks the real summon, as it attacks us.
    private void ReceiveSummonAttack(RemotePlayer from, SummonAttackedPacket attack)
    {
        if (!Following || from.Slot != _ownership.Owner || !_inSharedWorld() || !Gm.InGame)
            return;
        Instance unit = _areaUnits.LocalOf(attack.UnitId), summon = Instance.FromId((int)attack.SummonId);
        if (unit.IsNone || !summon.Exists || !SummonSync.IsOurs(summon))
            return;
        _hostsAttack++;
        try { StoneForge.Combat.Attack(unit, summon, forced: true); }
        finally { _hostsAttack--; }
    }

    // ---- what else a follower's actions do to the owner's units ----

    // Follower: one of the owner's units, as our action left it - ours to send, or not (null): the roster's own doing, the
    // owner's unit's own attack, or not one of the owner's.
    private (Instance Copy, long HostId)? Ours(GmValue unit) => Ours(Instance.Of(unit));

    // A traced spell running here: whose it is, and whether we follow the place's owner - its moves and effects go to the
    // owner only if both.
    private void Trace(string spell, Instance self, bool ours)
    {
        if (_session.Mode != Session.SessionMode.Client)
            return;
        string owner = self.IsNone || !self.Exists ? "none" : self.Get("owner") is var o && o.IsUndefined ? "undefined" : Instance.Of(o) is { IsNone: false } i && i.Exists ? Gm.ObjectGetName(i.Get("object_index").AsInt) : o.ToString();
        _context.Log($"{spell}: its owner {owner}, ours {ours}, our role here {_ownership.Role}, actions under way {_actions.Count} (ours {_ourActions})");
    }

    // Why a unit isn't one of the owner's to send what's done to it, for the trace.
    private string NotOursWhy(Instance copy)
    {
        if (!Following) return $"we're not following here (role {_ownership.Role})";
        if (_areaUnits.Applying) return "the owner's roster was being applied";
        if (_hostsAttack > 0) return "inside the owner's unit's attack";
        if (!_inSharedWorld()) return "not in the shared world";
        copy = Handles.Kept(copy);
        if (copy.IsNone || !copy.Exists) return "no such unit";
        return $"{Gm.ObjectGetName(copy.Get("object_index").AsInt)} isn't one of the owner's (no sync id)";
    }

    private (Instance Copy, long HostId)? Ours(Instance copy)
    {
        if (!Following || _areaUnits.Applying || _hostsAttack > 0 || !_inSharedWorld())
            return null;
        // (A struct isn't a unit: nothing of the owner's - Handles.Kept.)
        copy = Handles.Kept(copy);
        if (copy.IsNone || !copy.Exists || _areaUnits.OwnerIdOf(copy) is not { } hostId)
            return null;
        return (copy, hostId);
    }

    // Follower: scr_change_coordinat(x, y, unit = self...) put one of the owner's units on another cell - a knockback, a
    // pull: the owner moves the real one there.
    private void CoordinatesChanged(ScriptCall call)
    {
        Instance unit = call.Args.Length > 2 && !call.Args[2].IsUndefined ? Instance.Of(call.Args[2]) : call.Self;
        // A movement spell (Planar Exchange, a Wormhole's teleport) moved a player's stand-in: tell that player to move
        // their real character - wherever the spell ran (the owner's mark ticks on their machine, not the follower's).
        if (_tracing > 0)
        {
            GmValue slot = unit.Get("mp_slot");
            if (!slot.IsUndefined && unit.Get("mp_summon").IsUndefined)
            {
                Cell moved = Units.CellOf(unit);
                _session.Send(new PlayerMovedPacket((short)moved.X, (short)moved.Y), slot.AsInt);
                _context.Log($"Told player {slot.AsInt} their character was moved to {moved}");
                return;
            }
        }
        if (_ourActions == 0)
        {
            if (_tracing > 0 && !OurPlayer.Instance.Equals(Handles.Kept(unit).Persist()))
                _context.Log("  a move not sent: not our action here");
            return;
        }
        if (Ours(unit) is not var (copy, hostId))
        {
            if (_tracing > 0 && !OurPlayer.Instance.Equals(Handles.Kept(unit).Persist()))
                _context.Log("  a move not sent: " + NotOursWhy(unit));
            return;
        }
        Cell cell = Units.CellOf(copy);
        _areaUnits.Moved(copy, cell);
        _session.Send(new UnitMovedPacket(hostId, (short)cell.X, (short)cell.Y, Swap: _swapping > 0), _ownership.Owner);
        _context.Log($"Moved the host's unit {hostId} to {cell}{(_swapping > 0 ? " (a swap)" : "")}");
    }

    // Follower: scr_effect_create(effect, duration, target, owner, stage...) put an effect on one of the owner's units: the
    // owner puts it on the real one. (Made inside a refresh: sent as the refresh.)
    private void EffectCreated(ScriptCall call)
    {
        if (_tracing > 0 && call.Args.Length >= 3)
            _context.Log($"  {Gm.ObjectGetName(call.Args[0].AsInt)} made: result {(Instance.Of(call.Result).IsNone ? "none" : "an effect")}, "
                + $"in a refresh {_refreshing > 0}, ours {_ourActions > 0 || (call.Args.Length > 3 && IsOursDeep(call.Args[3]))}, "
                + (Ours(call.Args[2]) is null ? "not sent: " + NotOursWhy(Instance.Of(call.Args[2])) : "the owner's unit"));
        if (_refreshing > 0 || call.Args.Length < 3 || Instance.Of(call.Result).IsNone)
            return;
        // (Ours: inside our action, or given by something of ours - our player, our summon, their spell or skill.)
        bool ourOwn = (call.Args.Length > 3 && IsOursDeep(call.Args[3])) || IsOursDeep(call.Self);
        if ((_ourActions == 0 && !ourOwn) || Ours(call.Args[2]) is not var (copy, hostId))
            return;
        string name = Gm.ObjectGetName(call.Args[0].AsInt);
        double stage = call.Args.Length > 4 && !call.Args[4].IsUndefined ? call.Args[4].AsReal : 1;
        SendEffect(copy, hostId, name, call.Args[1].AsReal, stage, refresh: false);
    }

    // Follower: scr_effect_update(effect, target, duration, stacks) refreshed an effect on one of the owner's units (or
    // made it): the owner does the same to the real one.
    private void EffectRefreshed(ScriptCall call)
    {
        if ((_ourActions == 0 && !IsOursDeep(call.Self)) || call.Args.Length < 3 || Ours(call.Args[1]) is not var (copy, hostId))
            return;
        string name = Gm.ObjectGetName(call.Args[0].AsInt);
        double stacks = call.Args.Length > 3 && !call.Args[3].IsUndefined ? call.Args[3].AsReal : 1;
        SendEffect(copy, hostId, name, call.Args[2].AsReal, stacks, refresh: true);
    }

    private void SendEffect(Instance copy, long hostId, string name, double duration, double stage, bool refresh)
    {
        _areaUnits.EffectsChanged(copy);
        _session.Send(new UnitEffectPacket(hostId, name, (float)duration, (float)stage, refresh), _ownership.Owner);
        _context.Log($"{(refresh ? "Refreshed" : "Put")} {name} ({duration}) on the host's unit {hostId}");
    }

    // Owner: a follower's action moved one of our units (in their game) - it's moved there here, onto that cell if it's
    // free (if it isn't, it stays, and our roster puts theirs back).
    private void ReceiveMove(RemotePlayer from, UnitMovedPacket move)
    {
        if (!Owning || !Gm.InGame)
            return;
        Instance unit = _areaUnits.UnitOf(move.UnitId);
        if (unit.IsNone)
            return;
        if (move.Swap && Swapped(unit, move.Cell))
        {
            _context.Log($"{from.Name} swapped unit {move.UnitId} onto {move.Cell}");
            return;
        }
        if (!Units.CanTake(unit, move.Cell))
        {
            _context.Log($"{from.Name} moved unit {move.UnitId} to {move.Cell}, which isn't free here");
            return;
        }
        Units.Move(unit, move.Cell);
        // scr_change_coordinat marks a forced move, but Units.Move deliberately
        // only updates the grids. Interrupt work/sleep/custom animation here as
        // the knockback did on the acting client, without replaying its damage.
        unit["force_stop"] = true;
        unit["is_moving"] = true;
        Game.CallScript("scr_enemy_stop_animation", unit);
        _context.Log($"{from.Name} moved unit {move.UnitId} to {move.Cell}");
    }

    // Player: a movement spell swapped our stand-in in another player's game - our real character is moved to the cell our
    // stand-in went to (a teleport, as the swap is).
    private void ReceivePlayerMove(RemotePlayer from, PlayerMovedPacket move)
    {
        if (!_inSharedWorld() || !Gm.InGame)
            return;
        Instance player = OurPlayer.Instance;
        if (player.IsNone || !player.Exists)
            return;
        Cell cell = move.Cell;
        Game.CallScript("scr_invisible_teleport", player, cell.Center.X, cell.Center.Y);
        _context.Log($"{from.Name} swapped us to {cell}");
    }

    // Owner: a follower's swap (Planar Exchange) put one of our units on a cell someone's on here - the other one it traded
    // with, not moved here yet (their player's stand-in, until its next state; or our unit, the swap's second move to
    // come): the two trade places, as they did there. Both snapped (a teleport). false: nobody's there to trade with - a
    // plain move. (A big unit - more than one cell - isn't swapped by the spell.)
    private bool Swapped(Instance unit, Cell cell)
    {
        Instance other = Units.At(cell);
        if (other.IsNone || !other.Exists || other.Equals(unit.Persist()) || Units.Current() is not { } grids
            || !Gm.ObjectIsAncestor(other.Get("object_index").AsInt, (int)GameObjectId.o_unit)
            || other.Get("is_poly_cell").AsBool || unit.Get("is_poly_cell").AsBool)
            return false;
        Cell from = Units.CellOf(unit);
        Units.Move(other, from, grids, poly: false, snap: true);
        Units.Move(unit, cell, grids, poly: false, snap: true);
        // (Moving off it cleared its cell in the collision grid - where the other one stands now.)
        Game.CallScript("scr_collision_add_enemy", grids.Controller, grids.Collisions, from.X, from.Y);
        // (Its player's stand-in, told its old cell again - a stale state - would move back onto it, and MakeWay push it
        // aside: not for a moment.)
        _justSwapped[unit.Persist()] = Environment.TickCount64 + SwappedKeepMs;
        foreach (Instance moved in new[] { unit, other })
        {
            // (Our area's units: a player's stand-in has no AI to stop.)
            if (_areaUnits.SyncIdOf(moved) is null)
                continue;
            moved["force_stop"] = true;
            moved["is_moving"] = true;
            Game.CallScript("scr_enemy_stop_animation", moved);
        }
        return true;
    }

    // Owner: whether a unit was just put somewhere by a follower's swap (Planar Exchange) - PlayerManager's MakeWay
    // leaves it, until the follower's fresh state has their stand-in where the swap put it.
    public bool JustSwapped(Instance unit)
        => _justSwapped.TryGetValue(unit.Persist(), out long until) && Environment.TickCount64 < until;

    // Owner: a follower's action put an effect on one of our units (in their game) - put on the real one as the game puts
    // one (with its immunities, the target's fortitude), from their stand-in: a new one, or a refresh.
    private void ReceiveEffect(RemotePlayer from, UnitEffectPacket effect)
    {
        if (!Owning || !Gm.InGame)
            return;
        Instance unit = _areaUnits.UnitOf(effect.UnitId);
        if (unit.IsNone)
            return;
        // (The duration is the sender's game's word - the status-length rule's work done where it was made:
        // held, so ours doesn't stretch it again.)
        using (StatusLength.Hold())
        {
            if (effect.Refresh)
                UnitEffects.Refresh(effect.Effect, unit, effect.Duration, (int)effect.Stage);
            else
                UnitEffects.Create(effect.Effect, unit, effect.Duration, _players.UnitOf(from.Slot), effect.Stage);
        }
        // (A player's effect on it: their part in its death, should it die of it.)
        if (!_hitBy.TryGetValue(effect.UnitId, out var hitters))
            _hitBy[effect.UnitId] = hitters = new();
        hitters.Add(from.Slot);
        _context.Log($"{from.Name} put {effect.Effect} ({effect.Duration}) on unit {effect.UnitId}{(effect.Refresh ? " (a refresh)" : "")}");
    }

    // ---- kills ----

    // Owner: one of our units killed (no health left, and a full destroy: its corpse and loot). When any player took part -
    // a follower hit it, or we did as the game counts it (in its damage list, or its last attacker) - its XP is shared, as
    // the GML version shared it: every follower in our place within 20 tiles of it gets its own (UnitKilledPacket), and we
    // get ours from the game's own death code - counted in its damage list if only followers hit it.
    private void Destroyed(Instance unit)
    {
        if (!Owning || _areaUnits.SyncIdOf(unit) is not { } unitId)
            return;
        _hitBy.Remove(unitId, out var hitters);
        if (unit.Get("HP").AsReal > 0 || !unit.Get("is_full_destroy").AsBool)
            return;
        Instance player = OurPlayer.Instance;
        bool weTookPart = !player.IsNone
            && (StoneForge.Combat.DamageShare(unit, player) > 0
                || Instance.Of(unit.Get("last_attacker")).Equals(player.Persist()));
        if ((hitters == null || hitters.Count == 0) && !weTookPart)
            return;
        Cell cell = Units.CellOf(unit);
        if (!weTookPart && !player.IsNone)
            StoneForge.Combat.AddDamageShare(unit, player);
        string? here = OurPlayer.State()?.Place;
        foreach (var other in _session.Players)
            if (other.State is { } state && state.Place == here
                && state.Cell.DistanceTo(cell) <= KillXpReach)
                _session.Send(new UnitKilledPacket(unitId), other.Slot);
    }

    // Follower: a unit was killed near us, with a player's part in it - its XP is ours too, as the game gives it (o_enemy's Destroy): its gain_xp, less for a
    // weaker tier than our level, through scr_get_XP; logged as the game logs a kill.
    private void ReceiveKill(RemotePlayer from, UnitKilledPacket kill)
    {
        if (!Following || from.Slot != _ownership.Owner || !Gm.InGame)
            return;
        Instance unit = _areaUnits.LocalOf(kill.UnitId);
        if (unit.IsNone)
        {
            _context.Log($"The host's unit {kill.UnitId} was killed near us, but we've no copy of it for its XP");
            return;
        }
        double gained = StoneForge.Player.GiveXp(StoneForge.Player.KillXp(unit), killed: unit);
        _context.Log($"Killed the host's unit {kill.UnitId}: {gained} XP");
    }
}
