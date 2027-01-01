using System;
using System.Globalization;
using StoneForge;

namespace StoneshardMP.Features.Menu;

// The MP settings page: StoneForge's own controls, shown in the game's Settings menu by its MP tab, top to
// bottom in the menu's right container - no second window. Each option is a ModSetting from MpSettings, and its
// label, tooltip, value, range and the control it belongs to (a checkbox for a toggle, a slider for a range, a
// text box for a name or a typed number, a dropdown for a choice) all come from the setting itself: a row is
// built for it and writes straight back to it, so no value is kept a second time.
//
// The page sits over the menu's container and scrolls itself, with its scrollbar on the strip where the menu
// draws its own (the menu paints that track from its Draw event, whatever is in the container), so the page
// looks as the game's pages do and the menu's scrollbar logic is left alone.
public sealed class MpTab : UIScrollArea
{
    // The sections shown, top to bottom, by the keys the settings were registered with under ModSettings.
    // (The nameplates and logs sections return here with the features they belong to - not implemented yet.)
    private static readonly (string Title, string[] Keys)[] Sections =
    {
        ("Multiplayer", new[] {
            "name",
            "showNames",
            "partyFrames",
            "showClock"
        }),

        ("Hosting", new[] {
            "port",
            "maxPlayers",
            "turnMultiplier",
            "dayLength",
            "statusLength"
        }),

        ("TurnOrder", new[] {
            // "turnUiOffsetX",
            // "turnUiOffsetY",
            "turnUiScale",
            "turnDirection"
        }),

        // Start Drafts (Not implemented yet)
        // ("Nameplates", new[] {
        //     "nameplateEnabled",
        //     "nameplateSize",
        //     "nameplateColor",
        //     "nameplateAlpha"
        // }),
        // ("Logs", new[] {
        //     "showOtherPlayersLogs"
        // }),
        // End Drafts
    };

    // The game menu's page column (310) with the scrollbar strip the menu draws beside it, and where a control
    // starts after its label.
    private const double PageWidth = 325, PageHeight = 247, ControlX = 118, ControlWidth = 155;

    private readonly MpSettings _settings;
    private readonly ModLocalization _texts;

    public MpTab(MpSettings settings, ModLocalization texts) : base(0, 0, PageWidth, PageHeight)
    {
        _settings = settings;
        _texts = texts;
        Spacing = 8;
    }

    // Rebuilt each time the tab opens, so the controls show the settings as they are now, in the language the
    // game is on (labels and tooltips by the setting's key, straight from the Localization folder).
    public void Rebuild()
    {
        Clear();
        foreach (var (title, keys) in Sections)
        {
            AddHeader(_texts.Get(title));
            foreach (string key in keys)
                if (_settings.Get<ModSetting>(key) is { Visible: true } setting)
                    AddSetting(setting);
        }
    }

    // Sits in the menu's right container, whatever the resolution. The container's place is read the game's own
    // way (scr_guiScreenInstanceX/Y: an instance's x is its whole layout through the menu, and the menu is
    // laid out centred - the container's rightContainerX on its own is only its place inside the menu). That is
    // a camera position; the game draws its GUI one gameframe border and one letterbox in from the window's
    // corner, which is where this screen's (0, 0) is - the same terms the game's own guiMouse adds.
    protected override void OnUpdate(double deltaTime)
    {
        base.OnUpdate(deltaTime);
        var page = Container();
        if (!page.Exists)
            return;
        double unit = Draw.Scale;
        X = Game.CallScript("scr_guiScreenInstanceX", default, page).AsReal
            + Game.Global["gameframe_offset_left"].AsReal + Game.Global["window_offset_x"].AsReal / unit;
        Y = Game.CallScript("scr_guiScreenInstanceY", default, page).AsReal
            + Game.Global["gameframe_offset_top"].AsReal + Game.Global["window_offset_y"].AsReal / unit;
    }

    // The menu's page container.
    private static Instance Container()
    {
        int index = Gm.AssetGetIndex("o_settings_menu");
        if (index < 0)
            return default;
        var menu = Game.CallBuiltin("instance_find", index, 0).AsInstance;
        return menu.Exists ? menu.Get("rightContainer").AsInstance : default;
    }

    // Every kind of setting gets the control its class describes. Adding a setting of another kind means adding
    // one case here; nothing else on the page needs to know its key or its value.
    private void AddSetting(ModSetting setting)
    {
        string label = _texts.Get(setting.Key);
        string? tooltip = _texts.Get(setting.Key + ".tooltip");
        switch (setting)
        {
            case ToggleSetting toggle:
            {
                var box = AddCheckbox(label, toggle.Value, tooltip);
                box.Changed += value => toggle.Value = value;
                break;
            }
            case SliderSetting slider:
            {
                var control = Row(label, tooltip).Add(new UISlider(ControlX, 1, slider.Min, slider.Max,
                    slider.Value, ControlWidth)
                { Step = slider.Step, Format = slider.Format });
                control.Changed += value => slider.Value = value;
                break;
            }
            case TextSetting text:
            {
                var control = Row(label, tooltip).Add(new UITextBox(ControlX, 0, ControlWidth, text.Value)
                { MaxLength = text.MaxLength });
                control.Submitted += value => text.Value = value;
                break;
            }
            case NumberSetting number:
            {
                var control = Row(label, tooltip).Add(new UITextBox(ControlX, 0, ControlWidth, Text(number))
                { MaxLength = 12, Accepts = character => char.IsDigit(character)
                    || (IsColour(number) && "xXabcdefABCDEF#".Contains(character)) });
                control.Submitted += value =>
                {
                    if (TryParse(value, out int parsed))
                        number.Value = parsed;
                    else
                        control.Text = Text(number);
                };
                break;
            }
            case ChoiceSetting choice:
            {
                var control = Row(label, tooltip).Add(
                    new UIDropdown(choice.Options, ControlX, 0, ControlWidth, choice.Value));
                control.Changed += index => choice.Value = index;
                break;
            }
        }
    }

    // A row holds a label and one control, at the game's label / control split.
    private UIGroup Row(string label, string? tooltip)
    {
        var row = Add(new UIGroup(0, 0, ContentWidth - 5, 18) { Tooltip = tooltip });
        row.Add(new UILabel(label, 0, 2, Draw.Muted));
        return row;
    }

    // A colour is the one whole number the player enters in hex (the nameplates' colour, when that feature is
    // here); the rest are decimal.
    private static bool IsColour(NumberSetting setting) => setting.Key == "nameplateColor";

    private static string Text(NumberSetting setting)
        => IsColour(setting) ? $"0x{setting.Value:X6}" : setting.Value.ToString(CultureInfo.InvariantCulture);

    private static bool TryParse(string text, out int value)
    {
        text = text.Trim();
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(text.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value))
            return true;
        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }
}
