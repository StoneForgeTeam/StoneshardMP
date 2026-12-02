using System;
using StoneForge;

namespace StoneshardMP.Features.Death;

// The death screen's choices while playing together (in place of the game's Load, log and Exit, under its "You died").
// A client: Respawn - back as you were at the host's last save, where they saved; what you picked up since lies where
// you died - and Disconnect. The host: Respawn - back as you were at your last save, the world as it is now - Load (the
// game's save menu: everyone comes along) and Disconnect. They come in as the game's own would, a moment after the screen.
public sealed class DeathScreen : UIElement
{
    public enum Choice { Respawn, Load, Disconnect }

    private const double ButtonWidth = 160, ButtonHeight = 26, Gap = 6;
    // (The game's own buttons fade in about a second in.)
    private const double AppearAfter = 1.1;

    private readonly ModLocalization _texts;
    private readonly Func<string> _host;
    private readonly UIButton _respawn, _load, _disconnect;
    private double _shownFor;
    private bool _isHost;

    public DeathScreen(ModLocalization texts, Func<string> host, Action<Choice> choose)
    {
        _texts = texts;
        _host = host;
        Anchor = UIAnchor.Center;
        Width = ButtonWidth;
        Height = ButtonHeight * 3 + Gap * 2;
        // (A little below the middle: under the game's "You died".)
        Y = 40;
        Visible = false;
        _respawn = Add(new UIButton("", 0, 0, ButtonWidth, ButtonHeight, () => choose(Choice.Respawn)));
        _load = Add(new UIButton("", 0, ButtonHeight + Gap, ButtonWidth, ButtonHeight, () => choose(Choice.Load)));
        _disconnect = Add(new UIButton("", 0, ButtonHeight + Gap, ButtonWidth, ButtonHeight, () => choose(Choice.Disconnect)));
    }

    /// <summary>Shown, for a client or the host; canRespawn: whether there's a save to come back to (the host may have
    /// none - a world never saved).</summary>
    public void Show(bool isHost, bool canRespawn)
    {
        _isHost = isHost;
        _shownFor = 0;
        _respawn.Text = _texts.Get("death.respawn");
        _load.Text = _texts.Get("death.load");
        _disconnect.Text = _texts.Get("button.disconnect");
        _respawn.Enabled = canRespawn;
        _respawn.Tooltip = !canRespawn ? _texts.Get("death.respawn.none")
            : isHost ? _texts.Get("death.respawn.host")
            : _texts.Get("death.respawn.client", _host());
        _load.Tooltip = _texts.Get("death.load.tooltip");
        _disconnect.Tooltip = isHost
            ? _texts.Get("death.disconnect.host")
            : _texts.Get("death.disconnect.client");
        _disconnect.Y = (isHost ? 2 : 1) * (ButtonHeight + Gap);
        Visible = true;
        _respawn.Visible = _load.Visible = _disconnect.Visible = false;
    }

    public void Hide() => Visible = false;

    protected override void OnUpdate(double deltaTime)
    {
        // (Gone with the death screen - a room change, a load. Hidden under the save menu too, which ours would sit
        // on - and its buttons catch: the list is above us, but our hit test would still be in the way.)
        if (!Gm.InstanceExists(GameObjectId.o_dead_panel) || Gm.InstanceExists(GameObjectId.o_saveMenu))
        {
            Visible = false;
            return;
        }
        _shownFor += deltaTime;
        bool shown = _shownFor >= AppearAfter;
        _respawn.Visible = _disconnect.Visible = shown;
        _load.Visible = shown && _isHost;
    }
}
