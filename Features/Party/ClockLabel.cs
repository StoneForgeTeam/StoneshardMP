using System;
using StoneForge;

namespace StoneshardMP.Features.Party;

// The day's clock, over the party frames it hangs with (PartyFrames): the sleep panel's own day strip - the
// game's 24 hours of s_skip_time_bg, the sprite o_skip_time_panel draws as its background - moved left as
// the day runs, smoothly with the game's clock and not an hour's jump at a time, at whole-pixel scale in
// the face the frame leaves, the time it is at the face's middle and the hours before it wrapped around.
// The frame is UI Plus's clock frame - the thin two-tone border, lighter corners and notched
// middles of its s_UIP_clock_outer, 84 by 16 - drawn in code at the clock's own size. The time's digits go
// over the strip, in white. Its tooltip - the day's progress in turns and the multiplier - is told it as
// the clock is told the time (PartyFrames.Tick).
internal sealed class ClockLabel : UIElement
{
    // The frame's colours, as UI Plus's clock frame (s_UIP_clock_outer) has them: the light grey-purple
    // outer line, the near-black inner one, the lighter corners, the light and purple notch at the top and
    // bottom middles, and the dark face the strip sits in.
    private static readonly int LineLight = Draw.Rgb(67, 66, 77), LineDark = Draw.Rgb(8, 3, 18);
    private static readonly int Corner = Draw.Rgb(102, 100, 110);
    private static readonly int NotchLight = Draw.Rgb(177, 176, 189), NotchPurple = Draw.Rgb(115, 108, 150);
    private static readonly int Face = Draw.Rgb(18, 17, 26);

    private readonly Func<double> _scale;
    // The strip's sprite, looked up by name (TorchSync's way): -1 until the game gives one, and the dark
    // face stands in for the strip while it does.
    private int _bg = -1;

    public ClockLabel(Func<double> scale) => _scale = scale;

    // The time as "HH:MM", 24 hours (PartyFrames.Tick).
    public string Label { get; set; } = "";

    // How far through the day the strip has scrolled, 0 at midnight to 1 (PartyFrames.Tick).
    public double DayFraction { get; set; }

    protected override void OnDraw(double x, double y)
    {
        double s = _scale();
        double t = s; // one line of the border, as wide as the party's scale - two lines, as UI Plus's
        DrawFrame(x, y, t);
        // The strip in the face the frame leaves, then the digits over both, at the box's middle.
        DrawStrip(x + 2 * t, y + 2 * t, Width - 4 * t, Height - 4 * t);
        DrawText(x + Width / 2, y + Height / 2, Draw.White, Draw.AlignCenter, Draw.AlignMiddle, s);
    }

    // The frame, as UI Plus's clock frame (s_UIP_clock_outer) has it and in code, as the party's is: a thin
    // two-tone border - the light grey-purple line outside, the near-black one inside - with the lighter
    // corners and the light-and-purple notch across both lines at the top and bottom middles, and the dark
    // face inside for the strip.
    private void DrawFrame(double x, double y, double t)
    {
        Draw.Rectangle(x, y, x + Width - 1, y + Height - 1, LineLight);
        Draw.Rectangle(x + t, y + t, x + Width - 1 - t, y + Height - 1 - t, LineDark);
        Draw.Rectangle(x + 2 * t, y + 2 * t, x + Width - 1 - 2 * t, y + Height - 1 - 2 * t, Face);
        // The corners, lighter than the lines.
        Draw.Rectangle(x, y, x + 2 * t - 1, y + 2 * t - 1, Corner);
        Draw.Rectangle(x + Width - 2 * t, y, x + Width - 1, y + 2 * t - 1, Corner);
        Draw.Rectangle(x, y + Height - 2 * t, x + 2 * t - 1, y + Height - 1, Corner);
        Draw.Rectangle(x + Width - 2 * t, y + Height - 2 * t, x + Width - 1, y + Height - 1, Corner);
        // The notch at the top and bottom middles: light left of the middle, purple right of it.
        double cx = x + Width / 2;
        Draw.Rectangle(cx - 2 * t, y, cx - 1, y + 2 * t - 1, NotchLight);
        Draw.Rectangle(cx, y, cx + 2 * t - 1, y + 2 * t - 1, NotchPurple);
        Draw.Rectangle(cx - 2 * t, y + Height - 2 * t, cx - 1, y + Height - 1, NotchLight);
        Draw.Rectangle(cx, y + Height - 2 * t, cx + 2 * t - 1, y + Height - 1, NotchPurple);
    }

    // The strip as the sleep panel draws it (o_skip_time_panel): the day's 24 hours across the face, moved
    // so the time it is sits at the face's middle and the hours before it wrap around the seam - smoothly,
    // with the day's own fraction and not the panel's hour at a time. At whole-pixel scale, never
    // fractionally blended: the smallest whole scale that covers the face, so the strip keeps the blocky
    // pixels of pixel art - and the face shows only that many of the day's pixels, cropped from its
    // middle. The dark face stands in while the game has no such sprite (or it's empty).
    private void DrawStrip(double x, double y, double w, double h)
    {
        if (_bg < 0)
            _bg = Gm.AssetGetIndex("s_skip_time_bg");
        if (_bg < 0 || !Draw.SpriteExists(_bg))
            return;
        double sw = Draw.SpriteWidth(_bg);
        double sh = Draw.SpriteHeight(_bg);
        if (sw <= 0 || sh <= 0)
            return;
        // A whole scale, as fine as covering the face allows and as coarse as whole pixels make it - and
        // the sprite's pixels the face shows of it, cropped from its middle. srcW stays within sw, so the
        // window below runs past at most one of the sprite's edges.
        double k = Math.Ceiling(Math.Max(w / sw, h / sh));
        double srcW = w / k;
        double srcH = h / k;
        double top = (sh - srcH) / 2;
        // The time it is at the face's middle: the window of the day the face shows runs from half a face
        // before it to half a face after.
        double fraction = DayFraction - Math.Floor(DayFraction);
        double left = sw * fraction - srcW / 2;
        if (left >= 0 && left + srcW <= sw)
        {
            Draw.SpritePart(_bg, 0, left, top, srcW, srcH, x, y, k, k, 1);
            return;
        }
        if (left < 0)
        {
            // The window runs off the sprite's left edge: the hours before midnight wrap in from the
            // sprite's end, to the face's left.
            Draw.SpritePart(_bg, 0, sw + left, top, -left, srcH, x, y, k, k, 1);
            Draw.SpritePart(_bg, 0, 0, top, left + srcW, srcH, x - left * k, y, k, k, 1);
            return;
        }
        // The window runs past the sprite's right edge: the rest of it wraps to the face's right, as the
        // panel's does.
        Draw.SpritePart(_bg, 0, left, top, sw - left, srcH, x, y, k, k, 1);
        Draw.SpritePart(_bg, 0, 0, top, left + srcW - sw, srcH, x + (sw - left) * k, y, k, k, 1);
    }

    // The game's own text call (as PartyFrame.Text): the digit font, its half size times the frame's scale.
    private void DrawText(double x, double y, int colour, int halign, int valign, double s)
        => Scripts.scr_drawText.Call(null, x, y, Label, colour, halign, valign,
            Game.Global["f_digits"], 0.5 * s, 1);
}
