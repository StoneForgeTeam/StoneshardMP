using StoneForge;

namespace StoneshardMP.Features.Menu;

// A button-held drag over a region of the screen: press the button over the region and it's held - a pair of
// settings (an X/Y offset pair) read at the grab follow the mouse from there, their setters snapping and saving
// as the settings page's sliders do - and it's let go with the button, or when the region stops being grabbable.
// (A press over the game's own GUI - a window, the bottom panel - or over a mod's UI is that UI's, not ours to
// take; and the window must have the focus, a click made to give it one not counting.) The region is the
// caller's to give - as last drawn, usually - and grabbable says whether there's anything to take.
internal sealed class MouseDrag
{
    private readonly int _button;
    private readonly SliderSetting _x, _y;
    private bool _held;
    private double _grabX, _grabY, _startX, _startY;

    public MouseDrag(int button, SliderSetting x, SliderSetting y)
    {
        _button = button;
        _x = x;
        _y = y;
    }

    // Each frame: the region, in GUI coordinates, and whether it can be grabbed - false lets a held drag go,
    // and takes no new one.
    public void Update(bool grabbable, double x, double y, double width, double height)
    {
        if (!grabbable)
        {
            _held = false;
            return;
        }
        if (_held)
        {
            if (Mouse.Down(_button))
            {
                _x.Value = _startX + Mouse.X - _grabX;
                _y.Value = _startY + Mouse.Y - _grabY;
            }
            else
                _held = false;
        }
        else if (Mouse.Pressed(_button) && Mouse.HasFocus && !Mouse.OverUI && Mouse.Over(x, y, width, height))
        {
            _startX = _x.Value;
            _startY = _y.Value;
            _grabX = Mouse.X;
            _grabY = Mouse.Y;
            _held = true;
        }
    }
}