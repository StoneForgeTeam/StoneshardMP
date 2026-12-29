using System;
using System.Collections.Generic;
using System.Linq;
using StoneForge;
using StoneshardMP.Features.Players;
using StoneshardMP.Net;

namespace StoneshardMP.Features.Party;

// Party frames: one per other player, down the right edge of the screen, in the game's own look - its tooltip frame,
// the HUD's health and energy bars and digits, their character's head as the portrait - with their name, level and
// status effects, and a compass needle pointing at them:
// - same place: straight at them, with how many moves away;
// - another world-map area: towards it, with how many areas away ("3a");
// - the same area but another room or dungeon floor: no needle - "in", or the floor they're on ("F2").
// A name in red: enemies are after them. A frame pulsing red: their health is low. Greyed: out cold, dead, or not in
// the world yet; "no word" when their state's stopped coming. Hovering one: their level, combat and ping.
// StoneForge UI on the HUD layer (ModUI.Hud): under the game's windows (inventory, map, dialogue), hidden with its HUD.
// A tab at the screen edge slides them away and back (remembered); the mod's settings turn them off. Each game sends
// the others what the frames need beyond its state (PartyPacket) when it changes.
// (Legacy: scr_mp_party_draw, scr_mp_send_party, o_mp_party_panel, o_mp_party_tab.)
public sealed class PartyFrames
{
    // Layout, in the UI's units.
    internal const double FrameWidth = 160, FrameHeight = 42, Gap = 4, RightMargin = 22, Top = 64;
    internal const double TabWidth = 14, TabHeight = 20;
    internal const double ClockHeight = 20;
    // (How far the frames slide away: their width, the margin, and their status icons to their left.)
    private const double Travel = FrameWidth + RightMargin + 100;
    private const int MaxEffects = 12;
    private static readonly TimeSpan SendEvery = TimeSpan.FromSeconds(0.5);
    private static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(3);

    private readonly ModContext _context;
    private PlayerLight _lightSent;
    private readonly Session _session;
    private readonly MpSettings _settings;
    private readonly Func<bool> _inSharedWorld;
    // The day's length in turns over the game's own (TurnTime.DayLength): the clock's tooltip says the day's
    // progress out of it.
    private readonly Func<double> _dayLength;
    private readonly ModLocalization _texts;
    private readonly PartyTab _tab;
    private readonly ClockLabel _clock;
    // The day's progress as the tooltip last said it (a change is what's worth another string).
    private int _progress = -1;
    private long _dayTurns = -1;
    private readonly Dictionary<int, PartyFrame> _frames = new();
    private readonly UIScreen _screen;
    // 0: shown, 1: slid off the right edge.
    private double _slide;
    private string _sent = "";
    private DateTime _nextSend, _sentAt;

    public PartyFrames(ModContext context, Session session, MpSettings settings, Func<bool> inSharedWorld,
        Func<double> dayLength)
    {
        _context = context;
        _session = session;
        _settings = settings;
        _inSharedWorld = inSharedWorld;
        _dayLength = dayLength;
        _texts = context.Localization;
        _screen = context.UI.Hud;
        _tab = _screen.Add(new PartyTab(this, context.Localization) { Visible = false });
        // (The clock draws at its own scale of 1 - the frames here don't scale, and the strip and its frame
        // keep their proportions at that.)
        _clock = _screen.Add(new ClockLabel(() => 1.0) { Visible = false });
        session.On<PartyPacket>((from, packet) => from.Party = PartyInfo.Parse(packet.Values));
        // (A newcomer gets ours at once.)
        session.PlayerJoined += _ => _sent = "";
    }

    /// <summary>Whether they're slid away (the tab's arrow).</summary>
    internal bool Hidden => _settings.PartyHidden.Value;

    // Every frame.
    public void Tick()
    {
        bool inGame = Gm.InGame && _inSharedWorld() && _session.Mode != Session.SessionMode.Idle;
        if (inGame)
            SendOurs();
        bool show = inGame && _settings.PartyFrames.Value && _session.Players.Count > 0;
        double target = Hidden ? 1 : 0;
        _slide += (target - _slide) * 0.25;
        if (Math.Abs(_slide - target) < 0.01)
            _slide = target;
        Layout(show, inGame && _settings.ShowClock.Value);
        TellClock();
    }

    public void Clear()
    {
        Layout(false, false);
        _sent = "";
    }

    internal void Toggle()
    {
        _settings.PartyHidden.Value = !_settings.PartyHidden.Value;
        Gm.AudioPlaySound(Sound.snd_checkbox_on, 4);
    }

    // A frame for each of the others (in slot order), slid as far as the tab says; none while they're not shown.
    // The day's clock rides over them (or where they'd be): shown while it's asked for, slid with them.
    private void Layout(bool show, bool clock)
    {
        var players = show ? _session.Players.OrderBy(p => p.Slot).ToList() : new List<RemotePlayer>();
        foreach (int slot in _frames.Keys.Where(slot => players.All(p => p.Slot != slot)).ToList())
        {
            _screen.Remove(_frames[slot]);
            _frames.Remove(slot);
        }
        double x = Draw.Width - FrameWidth - RightMargin + Math.Round(_slide * Travel), y = Top;
        foreach (var player in players)
        {
            if (!_frames.TryGetValue(player.Slot, out var frame) || frame.Player != player)
            {
                if (frame != null)
                    _screen.Remove(frame);
                _frames[player.Slot] = frame = _screen.Add(new PartyFrame(player, _context.Localization));
            }
            frame.X = x;
            frame.Y = y;
            frame.Visible = _slide < 1;
            y += FrameHeight + Gap;
        }
        _tab.Visible = show;
        _tab.X = Draw.Width - 6 - TabWidth;
        _tab.Y = Top + (FrameHeight - TabHeight) / 2;
        // The clock, a frame's width of its own over the stack's first frame (or where it would be).
        _clock.Visible = clock && _slide < 1;
        _clock.X = x;
        _clock.Y = Top - ClockHeight - 4;
        _clock.Width = FrameWidth;
        _clock.Height = ClockHeight;
    }

    // The clock's time and what its hover says: the game's 24 hours as they run, and the day's progress in world
    // turns - one a step, anyone's - out of the day's own: 2880 of the game's over the multiplier (the players in
    // the world). The seconds say the progress, not the displayed minute: a step is a turn, and the count moves
    // with it.
    private void TellClock()
    {
        if (!_clock.Visible || !Time.Available)
            return;
        GameTime now = Time.Now;
        _clock.Label = $"{now.Hours:00}:{now.Minutes:00}";
        _clock.DayFraction = now.DayFraction;
        long dayTurns = (long)(2880 * Math.Max(1.0, _dayLength()));
        double secondsOfDay = now.Hours * 3600.0 + now.Minutes * 60.0 + now.Seconds;
        int progress = (int)(secondsOfDay * dayTurns / 86400.0);
        if (progress == _progress && dayTurns == _dayTurns)
            return;
        _progress = progress;
        _dayTurns = dayTurns;
        _clock.Tooltip = _texts.Get("clock.tooltip", progress, dayTurns, $"x{_dayLength():0.0#}");
    }

    // ---- ours, for the others ----

    private void SendOurs()
    {
        DateTime now = DateTime.UtcNow;
        if (now < _nextSend)
            return;
        _nextSend = now + SendEvery;
        if (Ours() is not { } info)
            return;
        string text = info.ToString();
        if (text == _sent && now - _sentAt < Heartbeat)
            return;
        _sent = text;
        _sentAt = now;
        _session.Send(new PartyPacket(text));
    }

    // What our frame shows on the others' screens beyond our state; null with no player.
    private PartyInfo? Ours()
    {
        Instance player = OurPlayer.Instance;
        if (player.IsNone)
            return null;
        try
        {
            GmValue head = StoneForge.Player.Attribute("Head");
            var light = PlayerLight.Of(player);
            // (Our light as the others get it - for #28, the light not reaching them.)
            if (light != _lightSent)
            {
                _lightSent = light;
                _context.Log(light.Lit ? $"Our light, to the others: radius {light.Radius}" : "Our light, to the others: none");
            }
            return new PartyInfo(StoneForge.Player.Level, head.Kind == GmKind.String ? head.AsString : "", (float)StoneForge.Player.HealthCap,
                (float)StoneForge.Player.EnergyCap, StoneForge.Player.InCombat, Effects(player), light);
        }
        catch (Exception e)
        {
            _context.Log($"Party frame: couldn't read our player ({e.Message})");
            return null;
        }
    }

    // The status effects we're under that show an icon, by object name: harmful ones first, at most MaxEffects.
    private static string[] Effects(Instance player)
        => UnitEffects.On(player).Where(effect => effect.Shown).OrderBy(effect => !effect.Harmful)
            .Select(effect => effect.Name).Take(MaxEffects).ToArray();
}
