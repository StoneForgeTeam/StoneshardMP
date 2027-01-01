using System;
using StoneForge;

namespace StoneshardMP.Features.Caravan;

// Only the coachman's destination map. The caravan's fodder and Verren's free rides use different events.
internal sealed class CartFare
{
    private readonly ModContext _context;
    private readonly Func<int> _riderCount;
    private Instance _map;
    private int _basePrice, _count;

    public CartFare(ModContext context, Func<int> riderCount)
    {
        _context = context;
        _riderCount = riderCount;

        // The game compares the map's cached gold with the cost of one seat. Give it the budget per seat
        // for that check so it keeps its own red price, insufficient-gold message and disabled route.
        int? gold = null;
        context.OnCode("gml_Object_o_globalmapInteractiveCoachman_Other_12", before: (map, _) =>
        {
            // A click clears the highlight (-1) while keeping the selected path for confirmation.
            int count = _riderCount();
            if (count == 0 || map["highlightGridX"].AsInt < 0)
                return false;
            _count = count;
            _map = map.Persist();
            _basePrice = 0;
            gold = map["gold"].AsInt;
            map["gold"] = gold.Value / _count;
            return false;
        }, after: (map, _) =>
        {
            if (gold is not { } balance)
                return;
            gold = null;
            map["gold"] = balance;
            ShowFare(map);
        });
        context.OnCode("gml_Object_o_globalmapInteractiveCoachman_Other_22", before: (map, _) => Confirm(map));
    }

    // scr_hoversCartPathTextDataGenerate returns [error, rows], each row [label, value, colour, icon].
    // Change only the price text so the game keeps its colour, spacing and gold icon.
    private void ShowFare(Instance map)
    {
        Instance highlight = Instance.Of(map["highlightID"]);
        using GmArray? data = highlight["cartPathTextDataArray"].AsArray;
        using GmArray? rows = data is { Length: >= 2 } ? data[1].AsArray : null;
        if (rows is not { Length: >= 4 } || rows[3].AsInt != (int)Sprite.s_gold_icon
            || !int.TryParse(rows[1].AsString, out _basePrice))
            return;
        rows[1] = $"{_basePrice} x {_count}";
    }

    // The game normally rebuilds the route only when the mouse moves to a different tile.
    public void Tick()
    {
        if (_map.IsNone)
            return;
        int count = _riderCount();
        if (count == 0 || !_map.Exists)
            Clear();
        else if (_basePrice > 0 && _count != count && _map["highlightGridX"].AsInt >= 0)
            Game.CallBuiltinAs("event_user", _map, _map, 2);
    }

    private bool Confirm(Instance map)
    {
        int count = _riderCount();
        if (count == 0)
            return false;

        // Never silently charge a different fare if someone moved while the confirmation was open.
        int total = _basePrice * count;
        int gold = Game.CallScript("scr_gold_count", map, false).AsInt;
        if (!_map.Equals(map) || _basePrice <= 0 || count != _count || gold < total)
        {
            map["gold"] = gold;
            Gm.AudioPlaySound(Sound.snd_mouse_skill_denied, 4);
            Game.CallScript("scr_actionsLogAddMessage", default, _context.Localization.Get("cart.reselect"));
            return true;
        }
        if (count == 1)
            return false;

        // Other_22 keeps the price in a local. Do its payment once at the group price, including the
        // spending statistic and the coachman's purse, then start the usual type-2 ride (CartRide).
        using GmStruct? path = map["coachmanPath"].AsStruct;
        if (path == null || path["tilesCount"].AsInt <= 0)
            return true;
        try
        {
            Game.CallScript("scr_gold_write_off", map, total, -4, false);
            Game.CallScript("scr_characterGoldSpend", map, "spentCabs", total);
            if (Game.CallScript("scr_trade_find_item_data", map, (int)GameObjectId.o_npc_tott,
                    (int)GameObjectId.o_inv_moneybag_trade).AsDsMap is { } purse)
                purse["Stack"] = purse["Stack"].AsInt + total;
            Game.CallScript("scr_globalmapCutsceneCartCreate", map, 2, path);
            if (map.Exists)
                map["coachmanPath"] = -1;
        }
        catch (Exception e)
        {
            // A thrown before-hook lets the original event run, which could charge the rider twice.
            _context.Log($"Coachman payment or departure failed: {e.Message}");
        }
        return true;
    }

    public void Clear() => _map = default;
}
