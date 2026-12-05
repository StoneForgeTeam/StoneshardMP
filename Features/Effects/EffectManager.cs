using System;
using System.Collections.Generic;
using System.Linq;
using LiteNetLib;
using LiteNetLib.Utils;
using StoneForge;
using StoneshardMP.Features.Players;
using StoneshardMP.Features.Combat;
using StoneshardMP.Net;

// The game's one-off animations - a spell's flash on its target (scr_animationCreate), a cast over the caster
// (scr_guiAnimation): hooked to know which our player's spells made.
[assembly: HookScript(nameof(Scripts.scr_animationCreate))]
[assembly: HookScript(nameof(Scripts.scr_guiAnimation))]

namespace StoneshardMP.Features.Effects;

// Streams the visible, sprite-only side of the local player's effects. The source objects stay entirely local:
// receiving games make an Effect (no parent, no game logic) and refresh its draw properties until it ends.
public sealed class EffectManager
{
    private const int MaxEffects = 128;
    private const int RemoteLifetimeFrames = 60;
    // A spell drawn as a line, one sprite every BeamSpacing px from its caster to its target: no single sprite can stand
    // for it, so its two ends go instead and the receiving game lays its start, middle and end sprites out. A spell joins
    // the list with its object and its three sprites.
    private static readonly (string Object, string Start, string Mid, string End)[] LineDrawn =
    {
        ("o_melting_ray", "s_meltingray_start", "s_meltingray_mid", "s_meltingray_end"),
    };
    private const double BeamSpacing = 26, BeamYShift = 10;
    private const int MaxBeamSprites = 40;
    private static readonly string[] Roots =
    {
        // The charge a spell is held with (a fireball turning in the hand: o_startcast_loop, its sprite the spell's) and
        // Melting Ray's own: the cast it's released with and the blast at the end of the line. A client runs no units,
        // so it makes none of these. First, so a crowded frame can't leave them out.
        // (The burnt debris the blast leaves is streamed from the blast's own making, not by object name: the same
        // object burns at every campfire, and none of those are ours to send.)
        "o_startcast_loop", "o_melting_ray_birth", "o_melting_ray_impact",
        "c_hit_parent", "o_spells", "o_shell", "o_spellbirth_ext", "c_buff_anim", "o_onUnitEffectSprite",
    };

    private readonly ModContext _context;
    private readonly Session _session;
    private readonly Effect _effect;
    private readonly Decal _decal;
    // Current local source IDs. A missing source gets an EffectEnd packet on the following frame.
    private readonly HashSet<int> _sent = new();
    // (sender slot, sender's instance ID) -> our harmless echo.
    private readonly Dictionary<(int Slot, int Id), Instance> _remote = new();
    // (sender slot, sender's instance ID) -> the sprites we lay along a beam, its start first and its end last.
    private readonly Dictionary<(int Slot, int Id), List<Instance>> _beams = new();
    // The game's own instance id isn't readable as a variable here (it comes back 0 for every instance), so each one
    // streamed gets a number of ours, kept for as long as it lives.
    private readonly Dictionary<Instance, int> _wireIds = new();
    private int _lastWireId;
    private int _pruneFrame;
    // The burnt debris a blast threw out, and whether a spell is making it (only then is that debris ours): the same
    // object burns at every campfire, and none of those are ours to send.
    // The burnt debris and craters spells leave: both fade a step at a time with the world's turns.
    private readonly HashSet<Instance> _blastDebris = new();
    private readonly HashSet<Instance> _craters = new();
    private int _inSpell;
    // (sender slot, id) -> the mark we show for it.
    private readonly Dictionary<(int Slot, int Id), Instance> _decalEchoes = new();

    private int WireIdOf(Instance source)
    {
        Instance key = source.Persist();
        if (_wireIds.TryGetValue(key, out int known))
            return known;
        int id = ++_lastWireId;
        _wireIds[key] = id;
        return id;
    }
    // Our player's spells' one-off animations (o_simple_animation_object, o_gui_animation): not every one - the game makes
    // most in every game alike (a hit, a death) - only those made by something of our player's, or inside our Planar
    // Exchange (its flashes are made on its targets). Streamed as the others are, while they last.
    private readonly HashSet<Instance> _ours = new();
    private int _ourSpell;

    public EffectManager(ModContext context, Session session)
    {
        _context = context;
        _session = session;
        _effect = new Effect(this);
        _decal = new Decal(this);
        context.Objects.Add(_effect);
        context.Objects.Add(_decal);
        session.On<EffectPacket>(Receive);
        session.On<EffectEndPacket>(End);
        session.On<BeamPacket>(ReceiveBeam);
        session.On<DecalPacket>(ReceiveDecal);
        session.PlayerLeft += player => Forget(player.Slot);
        Scripts.scr_animationCreate.After(context, Made);
        Scripts.scr_guiAnimation.After(context, Made);
        // (Both are over in a few frames - the cast while it's aimed, the blast as it clears - so they go the moment
        // they're made, not on the next tick.)
        context.OnCode("gml_Object_o_melting_ray_birth_Create_0", after: (self, _) => MadeNow(self));
        context.OnCode("gml_Object_o_melting_ray_impact_Create_0", after: (self, _) => MadeNow(self));
        // A spell's marks are made by its impact, and each spell has its own. These are all of them; the same object
        // burning at a campfire is made by none of these, and isn't ours to send.
        foreach (string maker in new[]
        {
            "gml_Object_o_melting_ray_impact_Create_0", "gml_Object_o_explosion_impact_Create_0",
            "gml_Object_o_incineration_impact_Create_0", "gml_Object_o_flame_ring_impact_Step_0",
            "gml_Object_o_flame_wave_Other_10", "gml_Object_o_fire_barrage_Other_11",
            "gml_Object_o_burning_offering_Other_10", "gml_Object_o_undo_the_chains_impact_Step_0",
            "gml_Object_o_melting_ray_Other_11", "gml_Object_o_tempest_Other_11",
            "gml_Object_o_impulse_birth_Other_10", "gml_Object_o_bone_fires_birth_Other_10",
            "gml_Object_o_runic_explosion_impact_Step_0", "gml_Object_o_flame_ring_birth_Other_10",
            "gml_Object_o_incineration_birth_Other_10", "gml_Object_o_barrel_explosion_Step_0",
        })
        {
            context.OnCode(maker,
                before: (_, _) =>
                {
                    _inSpell++;
                    return false;
                },
                after: (_, _) =>
                {
                    _inSpell = Math.Max(0, _inSpell - 1);
                });
        }
        context.OnCode("gml_Object_o_burning_decails_Create_0", after: (self, _) =>
        {
            if (_inSpell > 0 && !self.IsNone && self.Exists)
                _blastDebris.Add(self.Persist());
        });
        context.OnCode("gml_Object_o_explosion_hole_Create_0", after: (self, _) =>
        {
            if (_inSpell > 0 && !self.IsNone && self.Exists)
                _craters.Add(self.Persist());
        });
        context.OnCode("gml_Object_o_planar_exchange_Alarm_0",
            before: (exchange, _) =>
            {
                if (!exchange.IsNone && CombatSync.IsOursDeep(exchange))
                    _ourSpell++;
                return false;
            },
            after: (exchange, _) =>
            {
                if (_ourSpell > 0)
                    _ourSpell--;
            });
    }

    // An animation made: ours to stream if our player's spell made it.
    private void Made(ScriptCall call)
    {
        if (!_session.Connected || Instance.Of(call.Result) is not { IsNone: false } made)
            return;
        if (_ourSpell > 0 || (!call.Self.IsNone && CombatSync.IsOursDeep(call.Self)))
            _ours.Add(made.Persist());
    }

    // One of the short-lived ones (cast, blast): sent as it's made, so a frame's gap can't miss it.
    private void MadeNow(Instance made)
    {
        if (!_session.Connected || !Gm.InGame || made.IsNone || !made.Exists || !VisibleSprite(made))
            return;
        Send(made);
    }

    public void Tick()
    {
        if (!_session.Connected || !Gm.InGame)
        {
            _sent.Clear();
            _ours.Clear();
            return;
        }

        var current = new HashSet<int>();
        foreach (string rootName in Roots)
        {
            int root = Gm.AssetGetIndex(rootName);
            if (root < 0)
                continue;
            foreach (Instance source in Instances.All(root))
            {
                if (current.Count >= MaxEffects)
                    break;
                if (!source.Exists || !VisibleSprite(source))
                    continue;
                // On-unit effects belonging to another player's object already have their own locally received visual.
                if (rootName == "o_onUnitEffectSprite" && !source["ownerIsPlayer"].AsBool)
                    continue;
                // (Only what was sent counts as sent: an object that drew nothing this frame ends on the others.)
                if (Send(source))
                    current.Add(WireIdOf(source));
            }
        }
        foreach (Instance source in _ours.ToList())
        {
            if (!source.Exists)
            {
                _ours.Remove(source);
                continue;
            }
            if (current.Count >= MaxEffects || !VisibleSprite(source))
                continue;
            if (Send(source))
                current.Add(WireIdOf(source));
        }
        foreach (Instance source in _blastDebris.ToList())
        {
            if (source.IsGone)
            {
                _blastDebris.Remove(source);
                continue;
            }
            if (current.Count >= MaxEffects)
                continue;
            // (Readable even off screen: the game culls what's out of view, and a mark left there is still there.)
            if (Awake(source, () => VisibleSprite(source)) && Awake(source, () => SendDecal(source)))
                current.Add(WireIdOf(source));
        }
        foreach (Instance source in _craters.ToList())
        {
            if (source.IsGone)
            {
                _craters.Remove(source);
                continue;
            }
            if (current.Count >= MaxEffects)
                continue;
            if (Awake(source, () => VisibleSprite(source)) && Awake(source, () => Send(source)))
                current.Add(WireIdOf(source));
        }
        foreach (int ended in _sent.Except(current).ToArray())
            _session.Send(new EffectEndPacket(ended), delivery: DeliveryMethod.ReliableUnordered);
        _sent.Clear();
        _sent.UnionWith(current);
        // (An instance that's gone keeps no number: they're only handed out while it lives.)
        if (++_pruneFrame >= 300)
        {
            _pruneFrame = 0;
            foreach (Instance gone in _wireIds.Keys.Where(key => key.IsGone).ToList())
                _wireIds.Remove(gone);
        }
    }

    // Effect's Step: a received end can be lost, so an echo also expires soon after its last update.
    internal void Step(Instance self)
    {
        int life = self["mp_life"].AsInt - 1;
        self["mp_life"] = life;
        if (life <= 0)
            self.Destroy();
    }

    public void Clear()
    {
        _sent.Clear();
        _ours.Clear();
        _ourSpell = 0;
        foreach (var echo in _remote.Values)
            if (echo.Exists)
                echo.Destroy();
        _remote.Clear();
        foreach (var key in _beams.Keys.ToArray())
            DropBeam(key);
        _blastDebris.Clear();
        _craters.Clear();
        foreach (var key in _decalEchoes.Keys.ToArray())
            DropDecal(key);
        _inSpell = 0;
    }

    private static bool VisibleSprite(Instance source)
    {
        int sprite = source["sprite_index"].AsInt;
        return source["visible"].AsBool && Draw.SpriteExists(sprite);
    }

    // Reads an instance the game has culled (off screen): activated just long enough, then put back.
    private static T Awake<T>(Instance item, Func<T> action)
    {
        bool culled = item.IsCulled;
        if (culled)
            Game.CallBuiltin("instance_activate_object", item);
        try
        {
            return action();
        }
        finally
        {
            if (culled)
                Game.CallBuiltin("instance_deactivate_object", item);
        }
    }

    // Whether this frame's look went out: a line-drawn spell as its line, everything else as the one sprite it is.
    private bool Send(Instance source, (double X, double Y)? at = null)
    {
        if (LineConfig(source) != null)
            return SendBeam(source);
        (double x, double y) = at ?? (source["x"].AsReal, source["y"].AsReal);
        _session.Send(new EffectPacket(WireIdOf(source), source["sprite_index"].AsInt,
            (float)x, (float)y, source["depth"].AsInt,
            (float)source["image_xscale"].AsReal, (float)source["image_yscale"].AsReal,
            (float)source["image_angle"].AsReal, (float)source["image_index"].AsReal,
            (float)source["image_alpha"].AsReal, source["image_blend"].AsInt), delivery: DeliveryMethod.ReliableUnordered);
        return true;
    }

    // A burnt mark a spell left: the quarter of its 2x2 sprite it draws (xx, yy), its frame and how far its fade has
    // got.
    private bool SendDecal(Instance source)
    {
        _session.Send(new DecalPacket(WireIdOf(source), source["sprite_index"].AsInt,
            (float)source["x"].AsReal, (float)source["y"].AsReal, source["depth"].AsInt,
            (float)source["xx"].AsReal, (float)source["yy"].AsReal,
            (float)source["image_index"].AsReal, (float)source["image_alpha"].AsReal),
            delivery: DeliveryMethod.ReliableUnordered);
        return true;
    }

    private void ReceiveDecal(RemotePlayer from, DecalPacket r)
    {
        var key = (from.Slot, r.InstanceId);
        PlayerState? mine = OurPlayer.State();
        if (mine == null || from.State?.Place != mine.Place)
        {
            DropDecal(key);
            return;
        }
        if (!Draw.SpriteExists(r.Sprite))
            return;
        if (!_decalEchoes.TryGetValue(key, out var echo) || echo.IsGone)
        {
            if (_decal.Index < 0)
                return;
            echo = _decal.Create(r.X, r.Y, r.Depth).Persist();
            _decalEchoes[key] = echo;
        }
        echo["x"] = r.X; echo["y"] = r.Y; echo["depth"] = r.Depth;
        echo["sprite_index"] = r.Sprite;
        echo["mp_xx"] = r.XX; echo["mp_yy"] = r.YY;
        echo["image_index"] = r.Frame; echo["image_alpha"] = r.Alpha;
    }

    private void DropDecal((int Slot, int Id) key)
    {
        if (!_decalEchoes.Remove(key, out var echo))
            return;
        // (Not Exists: an echo off screen is culled, and still there to be destroyed.)
        if (!echo.IsGone)
            echo.Destroy();
    }
    // The line-drawn spell this object is, if any: its start, middle and end sprites.
    private static (string Start, string Mid, string End)? LineConfig(Instance source)
    {
        string name = Gm.ObjectGetName(source["object_index"].AsInt);
        foreach (var line in LineDrawn)
            if (line.Object == name)
                return (line.Start, line.Mid, line.End);
        return null;
    }

    private bool SendBeam(Instance source)
    {
        var line = LineConfig(source);
        if (line == null)
            return false;
        Instance owner = Instance.Of(source["owner"]);
        Instance target = Instance.Of(source["target"]);
        if (owner.IsNone || target.IsNone || !owner.Exists || !target.Exists)
            return false;
        int start = Gm.AssetGetIndex(line.Value.Start), mid = Gm.AssetGetIndex(line.Value.Mid),
            end = Gm.AssetGetIndex(line.Value.End);
        if (start < 0 || mid < 0 || end < 0)
            return false;
        _session.Send(new BeamPacket(WireIdOf(source), start, mid, end,
            (float)owner["x"].AsReal, (float)(owner["y"].AsReal - BeamYShift),
            (float)target["x"].AsReal, (float)target["y"].AsReal,
            source["depth"].AsInt, (float)source["image_index"].AsReal,
            (float)source["image_alpha"].AsReal, source["image_blend"].AsInt),
            delivery: DeliveryMethod.ReliableUnordered);
        return true;
    }

    private void ReceiveBeam(RemotePlayer from, BeamPacket r)
    {
        var key = (from.Slot, r.InstanceId);
        PlayerState? mine = OurPlayer.State();
        if (mine == null || from.State?.Place != mine.Place)
        {
            DropBeam(key);
            return;
        }
        if (!Draw.SpriteExists(r.StartSprite) || !Draw.SpriteExists(r.MidSprite) || !Draw.SpriteExists(r.EndSprite))
            return;
        double dx = r.X2 - r.X1, dy = r.Y2 - r.Y1;
        double length = Math.Sqrt(dx * dx + dy * dy);
        if (length < 1)
            length = 1;
        double angle = -Math.Atan2(dy, dx) * 180 / Math.PI;   // (point_direction's: counter-clockwise)
        // (Its own loop: start at the caster, one middle sprite every 26 px up to the distance, end where they stop.)
        int middles = Math.Min(MaxBeamSprites, Math.Max(0, (int)Math.Ceiling(length / BeamSpacing) - 1));
        double stepX = dx / length * BeamSpacing, stepY = dy / length * BeamSpacing;
        var wanted = new List<(int Sprite, double X, double Y)>(middles + 2)
        {
            (r.StartSprite, r.X1, r.Y1),
        };
        for (int i = 1; i <= middles; i++)
            wanted.Add((r.MidSprite, r.X1 + stepX * i, r.Y1 + stepY * i));
        // (Its own loop stops at the first i that isn't below the distance, and the end sprite goes at that i - 1:
        // the same place as the last middle sprite, not at the distance itself.)
        double endAt = middles;
        wanted.Add((r.EndSprite, r.X1 + stepX * endAt, r.Y1 + stepY * endAt));
        if (_effect.Index < 0)
            return;
        if (!_beams.TryGetValue(key, out var echoes))
        {
            echoes = new List<Instance>(wanted.Count);
            _beams[key] = echoes;
        }
        while (echoes.Count > wanted.Count)
        {
            Instance gone = echoes[^1];
            echoes.RemoveAt(echoes.Count - 1);
            if (gone.Exists)
                gone.Destroy();
        }
        while (echoes.Count < wanted.Count)
            echoes.Add(_effect.Create(0, 0, r.Depth).Persist());
        for (int i = 0; i < wanted.Count; i++)
        {
            // (One that expired on its own - no beam packet for a while - is made again.)
            if (!echoes[i].Exists)
                echoes[i] = _effect.Create(0, 0, r.Depth).Persist();
            Instance echo = echoes[i];
            echo["x"] = wanted[i].X; echo["y"] = wanted[i].Y;
            // (The game draws its start, middles and end in one go, in that order, so the end is the one on top: at
            // one depth of ours they'd be ordered by instance, which puts the ray over it.)
            echo["depth"] = i == wanted.Count - 1 ? r.Depth - 1 : r.Depth;
            echo["sprite_index"] = wanted[i].Sprite;
            echo["image_xscale"] = 1.0; echo["image_yscale"] = 1.0;
            echo["image_angle"] = angle; echo["image_index"] = r.Frame;
            echo["image_alpha"] = r.Alpha; echo["image_blend"] = r.Blend;
            echo["mp_life"] = RemoteLifetimeFrames;
        }
    }

    private void DropBeam((int Slot, int Id) key)
    {
        if (!_beams.Remove(key, out var echoes))
            return;
        foreach (Instance echo in echoes)
            if (echo.Exists)
                echo.Destroy();
    }

    private void Receive(RemotePlayer from, EffectPacket r)
    {
        int id = r.InstanceId;
        int sprite = r.Sprite;
        float x = r.X, y = r.Y;
        int depth = r.Depth;
        float scaleX = r.ScaleX, scaleY = r.ScaleY, angle = r.Angle, frame = r.Frame, alpha = r.Alpha;
        int blend = r.Blend;
        var key = (from.Slot, id);
        // Effects belong to a room just like their player. Do not create (or leave) an echo in a different
        // place when one player goes through a door, changes an overworld cell, or changes dungeon floor.
        PlayerState? mine = OurPlayer.State();
        if (mine == null || from.State?.Place != mine.Place)
        {
            if (_remote.Remove(key, out var elsewhere) && elsewhere.Exists)
                elsewhere.Destroy();
            return;
        }
        if (!Draw.SpriteExists(sprite))
            return;
        if (!_remote.TryGetValue(key, out var echo) || !echo.Exists)
        {
            if (_effect.Index < 0)
                return;
            echo = _effect.Create(x, y, depth).Persist();
            _remote[key] = echo;
        }
        echo["x"] = x; echo["y"] = y; echo["depth"] = depth;
        echo["sprite_index"] = sprite;
        echo["image_xscale"] = scaleX; echo["image_yscale"] = scaleY;
        echo["image_angle"] = angle; echo["image_index"] = frame;
        echo["image_alpha"] = alpha; echo["image_blend"] = blend;
        echo["mp_life"] = RemoteLifetimeFrames;
    }

    private void End(RemotePlayer from, EffectEndPacket r)
    {
        var key = (from.Slot, r.InstanceId);
        if (_remote.Remove(key, out var echo) && echo.Exists)
            echo.Destroy();
        DropBeam(key);
        DropDecal(key);
    }

    private void Forget(int slot)
    {
        foreach (var key in _remote.Keys.Where(key => key.Slot == slot).ToArray())
            if (_remote.Remove(key, out var echo) && echo.Exists)
                echo.Destroy();
        foreach (var key in _beams.Keys.Where(key => key.Slot == slot).ToArray())
            DropBeam(key);
        foreach (var key in _decalEchoes.Keys.Where(key => key.Slot == slot).ToArray())
            DropDecal(key);
    }
}

