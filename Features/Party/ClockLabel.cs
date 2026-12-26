using StoneForge;

namespace StoneshardMP.Features.Party;

// The day's clock, over the party frames it hangs with (PartyFrames): the game's own 24 hours in the digit font
// on a frame of the party's look. Its tooltip - the day's progress in turns - is told it as the clock is told
// the time (PartyFrames.Tick).
internal sealed class ClockLabel : UIElement
{
    // The time as "HH:MM", 24 hours (PartyFrames.Tick).
    public string Label { get; set; } = "";

    protected override void OnDraw(double x, double y)
    {
        Draw.Frame(x, y, Width, Height);
        Draw.Text(x + Width / 2, y + Height / 2, Label, PartyFrame.Gold, Draw.AlignCenter, Draw.AlignMiddle, GameFont.Digits);
    }
}
