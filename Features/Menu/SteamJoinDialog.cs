using System;
using System.Linq;
using StoneForge;
using StoneshardMP.Net;
using StoneshardMP.Net.Steam;

namespace StoneshardMP.Features.Menu;

// Join a Friend's dialog: the Steam friends hosting StoneshardMP (in a lobby of Stoneshard's - SteamLink), a Join for
// each, Refresh and Cancel. Joining goes through Steam: no address, no ports.
public sealed class SteamJoinDialog : UIWindow
{
    private const int Shown = 8;
    private const double Row = 30;

    private readonly Session _session;
    private readonly ModLocalization _texts;
    private readonly Func<string> _playerName;

    public SteamJoinDialog(Session session, ModLocalization texts, Func<string> playerName)
    {
        _session = session;
        _texts = texts;
        _playerName = playerName;
        FrameWidth = 320;
        FrameHeight = 120 + Shown * Row;
    }

    protected override void OnOpen()
    {
        // (Each open: the title as the game's language has it now.)
        Title = _texts.Get("steam.title");
        double y = 4;
        if (!SteamLink.Available)
        {
            Content.Add(new UILabel(_texts.Get("steam.notRunning"), 0, y) { Width = Content.Width, Align = Draw.AlignCenter });
            y += Row;
        }
        else
        {
            var friends = SteamLink.Friends().OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).Take(Shown).ToArray();
            if (friends.Length == 0)
            {
                Content.Add(new UILabel(_texts.Get("steam.noFriends"), 0, y) { Width = Content.Width, Align = Draw.AlignCenter, Colour = Draw.Muted });
                y += Row;
            }
            foreach (FriendLobby friend in friends)
            {
                Content.Add(new UILabel(friend.Name, 8, y + 6) { Width = Content.Width - 120 });
                Content.Add(new UIButton(_texts.Get("button.join"), Content.Width - 104, y, 100, 26, () => Join(friend)));
                y += Row;
            }
        }
        var buttons = Content.Add(new UIButtonRow(0, Math.Max(y + 8, Content.Height - 34), Content.Width) { Positions = new double[] { 27, 129 } });
        buttons.Add(_texts.Get("button.refresh"), () => { Close(); Open(); });
        buttons.Add(_texts.Get("button.cancel"), Close);
    }

    private void Join(FriendLobby friend)
    {
        Close();
        _session.JoinSteam(friend, _playerName());
    }
}
