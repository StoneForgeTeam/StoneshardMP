using System.Collections.Generic;
using System.Globalization;
using StoneForge;
using StoneshardMP.Net;

namespace StoneshardMP;

// The mod's settings (on its page in the Mods window, and on the game's Settings menu MP tab: Menu\MpTab): who we
// are, and the host's port and player limit. Where to join is asked by the Join Game dialog, which keeps the last
// address typed (JoinAddress: not on the page).
// Labels and tooltips come from this folder's Localization\<language>.json (StoneForge's ModLocalization), which
// has a key for each - ModSetting's texts are read-only after registration, so this is the one moment they're set.
public sealed class MpSettings
{
    public TextSetting Name { get; }
    public TextSetting JoinAddress { get; }
    public NumberSetting Port { get; }
    public SliderSetting MaxPlayers { get; }
    public ToggleSetting ShowNames { get; }
    public ToggleSetting PartyFrames { get; }

    // The day's clock over the party frames: the game's 24 hours, its tooltip the day's progress in turns. A look
    // of our own - what one screen shows is not the session's to set.
    public ToggleSetting ShowClock { get; }

    // The turn order (under the status effects, screen centre): where it sits, how big, and which way it runs.
    public SliderSetting TurnOffsetX { get; }
    public SliderSetting TurnOffsetY { get; }
    public SliderSetting TurnScale { get; }
    public ChoiceSetting TurnDirection { get; }

    // How the day's length is set: automatic - the players in the world now, so a bigger party plays a longer
    // day - or manual, the multiplier below as it's set. The host's word, sent to the session (ServerSettings):
    // every game in it runs its clock's pace by it.
    public ChoiceSetting TurnMultiplier { get; }

    // How many turns a day takes, over the game's own 2880 (TurnTime divides each world turn's 30 seconds by
    // it): at 2, a day is 5760 moves long and its hours pass twice as slowly move by move. The host's word too:
    // automatic, the host's game writes the players in the world into it as they come and go, keeping what was
    // here for Manual - and the session's end - to find again.
    public SliderSetting DayLength { get; }

    // How many turns the long-lasting statuses take, over their own (StatusLength multiplies each status's turns
    // as it's made, refreshed or extended): at 2, a blessing of 1440 turns lasts 2880. The host's word as the
    // day's (ServerSettings): automatic, the players in the world written into it (TurnTime.StatusLength reads
    // it); manual, its own value.
    public SliderSetting StatusLength { get; }

    /// <summary>Whether the lengths are the players in the world now (not the sliders').</summary>
    public bool IsAutomatic => TurnMultiplier.Value == Automatic;

    // Our own values of the host's rules while a session's are in their settings ("" when none are): what's in the
    // settings is saved as it's set, so a game closed mid-session kept the session's (ServerSettings puts these back).
    public TextSetting OwnRules { get; }

    // (The party frames slid away - their tab; not on the settings page.)
    public ToggleSetting PartyHidden { get; }

    // The "Turn multiplier" choice's automatic option - its first (the options' order is the mode's meaning:
    // 0 automatic, 1 manual). The two lengths follow the players in the world while it's the mode's word.
    private const int Automatic = 0;

    // The settings that are the host's word, registered as they're made in the constructor: ServerSettings reads
    // this list and carries each rule to the session (the packet's keys their own), knowing none of them by name.
    public List<ServerRule> ServerRules { get; } = new();

    // Start Drafts (Not implemented yet)
    // Nameplate settings (NameplateEnabled is a choice: off, on hover, always show - NameplateMode)
    // public ChoiceSetting NameplateEnabled { get; }
    // public SliderSetting NameplateSize { get; }
    // public NumberSetting NameplateColor { get; }
    // public SliderSetting NameplateAlpha { get; }
    // Logging settings
    // public ToggleSetting ShowOtherPlayersLogs { get; }
    // End Drafts


    // Every setting indexed by the key it was registered with under ModSettings, so the menu's page (MpTab) can
    // read and write values generically by key instead of hardcoding each key in a switch statement.
    private readonly Dictionary<string, object> _byKey = new();

    public MpSettings(ModSettings settings, ModLocalization texts)
    {
        Name = settings.Text("name", texts.Get("name"), "", maxLength: 32, tooltip: texts.Get("name.tooltip"));
        JoinAddress = settings.Text("joinAddress", texts.Get("joinAddress"), "127.0.0.1", maxLength: 64, tooltip: texts.Get("joinAddress.tooltip"));
        JoinAddress.Visible = false;
        // (Typed - digits only - and a port: 1 to 65535, what a UDP port can be.)
        Port = settings.Number("port", texts.Get("port"), 7777, min: 1, max: ushort.MaxValue, tooltip: texts.Get("port.tooltip"));
        MaxPlayers = settings.Slider("maxPlayers", texts.Get("maxPlayers"), 4, min: 2, max: Net.Session.MaxPlayers, step: 1, tooltip: texts.Get("maxPlayers.tooltip"));
        MaxPlayers.Format = value => $"{value:0}";
        ShowNames = settings.Toggle("showNames", texts.Get("showNames"), true, texts.Get("showNames.tooltip"));
        PartyFrames = settings.Toggle("partyFrames", texts.Get("partyFrames"), true, texts.Get("partyFrames.tooltip"));
        ShowClock = settings.Toggle("showClock", texts.Get("showClock"), true, texts.Get("showClock.tooltip"));
        TurnOffsetX = settings.Slider("turnUiOffsetX", texts.Get("turnUiOffsetX"), 0, min: -600, max: 600, step: 2, tooltip: texts.Get("turnUiOffsetX.tooltip"));
        TurnOffsetY = settings.Slider("turnUiOffsetY", texts.Get("turnUiOffsetY"), 0, min: -200, max: 600, step: 2, tooltip: texts.Get("turnUiOffsetY.tooltip"));
        TurnOffsetX.Format = value => value.ToString("+0;-0;0", CultureInfo.InvariantCulture);
        TurnOffsetY.Format = value => value.ToString("+0;-0;0", CultureInfo.InvariantCulture);
        TurnScale = settings.Slider("turnUiScale", texts.Get("turnUiScale"), 1.0, min: 0.5, max: 2.0, step: 0.1, tooltip: texts.Get("turnUiScale.tooltip"));
        TurnScale.Format = value => $"{value:0.0}x";
        // (ChoiceSetting saves by the option's text, so a language change gives way to the default again.)
        TurnDirection = settings.Choice("turnDirection", texts.Get("turnDirection"),
            new[] { texts.Get("turnLayout.horizontal"), texts.Get("turnLayout.vertical") },
            defaultIndex: 0, texts.Get("turnDirection.tooltip"));
        // (The options' order is the mode's meaning: 0 automatic, 1 manual.)
        TurnMultiplier = settings.Choice("turnMultiplier", texts.Get("turnMultiplier"), new[] { texts.Get("turnMultiplier.auto"), texts.Get("turnMultiplier.manual") }, defaultIndex: Automatic, texts.Get("turnMultiplier.tooltip"));
        DayLength = settings.Slider("dayLength", texts.Get("dayLength"), 1.0, min: 1.0, max: 8.0, step: 0.5, tooltip: texts.Get("dayLength.tooltip"));
        DayLength.Format = value => $"{value:0.0}x";
        StatusLength = settings.Slider("statusLength", texts.Get("statusLength"), 1.0, min: 1.0, max: 8.0, step: 0.5, tooltip: texts.Get("statusLength.tooltip"));
        StatusLength.Format = value => $"{value:0.0}x";
        // The host's word: the mode and the two lengths are the server's to set - registered as server rules as
        // they're made (ServerSettings reads the list), the packet traveling a key and a value to each. The two
        // lengths follow the players in the world while the mode is automatic, each saying what a move of them
        // makes (the day's turns, the blessing's turns).
        ServerRules.Add(new ServerRule(TurnMultiplier, value => value == Automatic ? "automatic" : "manual"));
        ServerRules.Add(new ServerRule(DayLength, value => $"x{value:0.0#}",
            follows: () => TurnMultiplier.Value == Automatic,
            followed: players => $"Automatic day length now x{players:0}: {players:0} in the world - a day of {2880 * players:0} turns to each player."));
        ServerRules.Add(new ServerRule(StatusLength, value => $"x{value:0.0#}",
            follows: () => TurnMultiplier.Value == Automatic,
            followed: players => $"Automatic status length now x{players:0}: {players:0} in the world - a 1440-turn blessing lasts {1440 * players:0} turns."));
        OwnRules = settings.Text("ownRules", "ownRules", "", maxLength: 400);
        OwnRules.Visible = false;
        PartyHidden = settings.Toggle("partyHidden", texts.Get("partyHidden"), false);
        PartyHidden.Visible = false;

        // Index each setting by the key it was created with, so the menu's page can look it up generically.
        _byKey["name"] = Name;
        _byKey["joinAddress"] = JoinAddress;
        _byKey["port"] = Port;
        _byKey["maxPlayers"] = MaxPlayers;
        _byKey["showNames"] = ShowNames;
        _byKey["partyFrames"] = PartyFrames;
        _byKey["showClock"] = ShowClock;
        // _byKey["turnUiOffsetX"] = TurnOffsetX;
        // _byKey["turnUiOffsetY"] = TurnOffsetY;
        _byKey["turnUiScale"] = TurnScale;
        _byKey["turnDirection"] = TurnDirection;
        _byKey["turnMultiplier"] = TurnMultiplier;
        _byKey["dayLength"] = DayLength;
        _byKey["statusLength"] = StatusLength;
        _byKey["partyHidden"] = PartyHidden;
    }

    /// <summary>Looks up a setting by the key it was registered with under ModSettings.</summary>
    public T? Get<T>(string key) where T : class
    {
        _byKey.TryGetValue(key, out var value);
        return value as T;
    }
}
