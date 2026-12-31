using System.Linq;
using StoneForge;
using StoneshardMP.Features.Players;

// The game marks a unit for Shift-click inspection and offers Explore on its right-click menu only when
// is_allow_actions() says the player is free. In a shared round, that says "busy" all the time it isn't our turn
// (TurnRounds), so waiting players couldn't look at anyone - including another player, whose stand-in is an o_enemy
// child and goes through the very same events. Inspecting spends no turn: hold the gate open for just the game's
// cursor and menu code, and leave only Explore on the menu - talking, trading, following or attacking from it would
// take the turn that belongs to someone else.
//
// The hold does more than keep the mod's own busy word off: in battle the game's cursor skips enemies outright
// while is_allow_actions() says busy (no magnifier on a Shift-hover, no unit_inspect_id, and the right-click menu
// never builds), and the game's own word can say busy all round - the place's owner carries the held units' turn
// (alarm 4) on its player. So while the hold is on and the gate is shut, the game's two questions read free
// (TurnRounds): the cursor sees the enemies, the card opens - and nothing that acts runs under the hold.
[assembly: HookScript(nameof(Scripts.scr_cursorInteractionSpriteUpdate))]
[assembly: HookScript(nameof(Scripts.scr_create_context_menu))]

namespace StoneshardMP.Features.Rounds;

public sealed class InspectInRound
{
    private const string Explore = "Explore";
    private readonly TurnRounds _rounds;

    public InspectInRound(ModContext context, TurnRounds rounds, PlayerManager players)
    {
        _rounds = rounds;
        // (The cursor clears and sets unit_inspect_id; the game skips enemies in battle when actions are disallowed.)
        Scripts.scr_cursorInteractionSpriteUpdate.Before(context, _ => Hold());
        Scripts.scr_cursorInteractionSpriteUpdate.After(context, _ => Release());

        // (Right-click: both units build their menu behind the same gate, inside the event itself.)
        HookMenu(context, "gml_Object_o_enemy_Mouse_5");
        HookMenu(context, "gml_Object_o_NPC_Mouse_5");
        // Another player's stand-in inherits these events from o_enemy; hook its generated events too, so the menu
        // opens even if StoneForge routes a child's event to its own script rather than through the parent's.
        string player = $"gml_Object_{players.ObjectName}";
        HookMenu(context, $"{player}_Mouse_5");
        // (Shift-click on a stand-in: its generated Mouse_4 calls event_inherited(), which opens the inspect card. Only
        // that - teamkill on, the very same event carries the click-attack too, and holding the gate open for it would
        // let a blow land outside our turn. The game marks the card to open before the click - the cursor's shift or
        // KO hover sets unit_inspect_id - so an attack click leaves the gate to the round, as any action's.)
        context.OnCode($"{player}_Mouse_4", before: (self, _) =>
        {
            if (Instance.Of(Game.Global["unit_inspect_id"]).Equals(self))
                Hold();
            return false;
        }, after: (_, _) => Release());

        // Only Explore while we wait. The game leaves an empty argument out of the menu (case "": break).
        Scripts.scr_create_context_menu.Before(context, call =>
        {
            if (_rounds.GateShut && call.Args.Any(arg => arg.AsString == Explore))
                for (int i = 0; i < call.Args.Length; i++)
                    if (call.Args[i].AsString != Explore)
                        call.Args[i] = "";
            return false;
        });
        // Mods (Follow) add their options after the game builds the menu, past the argument stripper above. This runs
        // after theirs, so right-clicking another player while we wait offers Explore alone - not Follow either.
        ContextMenus.OnOpen(context, menu =>
        {
            if (!_rounds.GateShut || !menu.Has(Explore))
                return;
            foreach (ContextMenuItem item in menu.Items.ToArray())
                if (item.Key != Explore)
                    menu.Remove(item.Key);
        });
    }

    // A held-open gate lets the game's own inspect code run; false always lets the original event run as well.
    private bool Hold()
    {
        _rounds.HoldInspect(true);
        return false;
    }

    private void Release() => _rounds.HoldInspect(false);

    private void HookMenu(ModContext context, string script)
        => context.OnCode(script, before: (_, _) => Hold(), after: (_, _) => Release());
}
