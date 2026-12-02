using StoneForge;

namespace StoneshardMP.Features.Menu;

// The game's Settings menu keeps an "MP" tab, alongside the vanilla ones and UI+'s: the game draws and clicks it
// as one of its own tabs (a child of o_settings_tab). Opening it clears the menu's right container and remembers
// the tab, as for its own; the page itself is drawn over that container by the mod's StoneForge page (MpTab).
public sealed class MpSettingsTab : GameObject
{
    public MpSettingsTab() : base("mp_tab", "o_settings_tab") { }

    protected override void OnCreate(Instance self) => self.Set("text", "MP");
}
