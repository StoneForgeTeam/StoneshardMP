using System.Collections.Generic;
using StoneForge;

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
    // (The party frames slid away - their tab; not on the settings page.)
    public ToggleSetting PartyHidden { get; }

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
        PartyHidden = settings.Toggle("partyHidden", texts.Get("partyHidden"), false);
        PartyHidden.Visible = false;

        // Index each setting by the key it was created with, so the menu's page can look it up generically.
        _byKey["name"] = Name;
        _byKey["joinAddress"] = JoinAddress;
        _byKey["port"] = Port;
        _byKey["maxPlayers"] = MaxPlayers;
        _byKey["showNames"] = ShowNames;
        _byKey["partyFrames"] = PartyFrames;
        _byKey["partyHidden"] = PartyHidden;
    }

    /// <summary>Looks up a setting by the key it was registered with under ModSettings.</summary>
    public T? Get<T>(string key) where T : class
    {
        _byKey.TryGetValue(key, out var value);
        return value as T;
    }
}
