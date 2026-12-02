using StoneForge;

namespace StoneshardMP.Features.Party;

// The frames' hide / show tab at the screen edge, beside the first frame: the game's tooltip frame with a gold arrow -
// right (slide them away) while they're shown, left (bring them back) while hidden.
internal sealed class PartyTab : UIElement
{
    private readonly PartyFrames _frames;
    private readonly ModLocalization _texts;

    public PartyTab(PartyFrames frames, ModLocalization texts)
    {
        _frames = frames;
        _texts = texts;
        Width = PartyFrames.TabWidth;
        Height = PartyFrames.TabHeight;
    }

    protected override void OnUpdate(double deltaTime)
        => Tooltip = _frames.Hidden ? _texts.Get("party.showFrames") : _texts.Get("party.hideFrames");

    protected override void OnDraw(double x, double y)
    {
        Draw.Frame(x, y, Width, Height);
        if (IsHovered)
            Draw.Rectangle(x + 2, y + 2, x + Width - 3, y + Height - 3, Draw.White, 0.12);
        double cx = x + Width / 2, cy = y + Height / 2;
        if (_frames.Hidden)
            Draw.Triangle(cx - 3, cy, cx + 2, cy - 4, cx + 2, cy + 4, PartyFrame.Gold);
        else
            Draw.Triangle(cx + 3, cy, cx - 2, cy - 4, cx - 2, cy + 4, PartyFrame.Gold);
    }

    protected override void OnClick() => _frames.Toggle();
}
