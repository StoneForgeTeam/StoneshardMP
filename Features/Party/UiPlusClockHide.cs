using StoneForge;

namespace StoneshardMP.Features.Party;

// UI Plus's own clock - the one it puts on the bottom panel (o_UIP_clock_outer, made there while UI Plus's
// own "Clock" setting is on) - hidden while our HideUiPlusClock says so, and shown again while it doesn't.
// The instance's visible, set every frame: the setting takes hold the moment it's turned, a panel rebuilt
// with it on (a room's change) has its clock hidden again at once, and UI Plus's own setting is left as it
// is. Without UI Plus here there's no such object to find, and this does nothing.
public sealed class UiPlusClockHide
{
    private readonly ToggleSetting _hide;

    public UiPlusClockHide(ToggleSetting hide) => _hide = hide;

    public void Tick()
    {
        int obj = Gm.AssetGetIndex("o_UIP_clock_outer");
        if (obj < 0)
            return;
        foreach (Instance instance in Instances.All(obj))
            instance.Set("visible", !_hide.Value);
    }
}
