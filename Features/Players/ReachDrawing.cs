using System;
using System.Collections.Generic;
using StoneForge;

namespace StoneshardMP.Features.Players;

// The rides' reach drawn on the ground (Reacher's reach layer): the game's own ground overlay for a ranged
// weapon's attack mode (o_aoe_range) - its autotiled tile (s_aoe_area, the frames from Autotiling) at the
// o_aoe_range's own half opacity, under the units standing in the square and over the floor (its depth, DepthFor).
// The tiles come from Reacher (CollectReach): a square around whoever here is talking to the coachman.
internal static class ReachDrawing
{
    // (The reach's opacity: the o_aoe_range's own - its Create: image_alpha = 0.5.)
    private const double Alpha = 0.5;
    // (The game's tile for the reach (Draw): o_aoe_range's - s_aoe_area, autotiled - looked up once, like the
    // speech cloud's.)
    private static int _tile = -1;

    // One square's tiles: every cell as far from the centre as given (the ride's reach, CartRide.Reach, a
    // diagonal counting as one step), each added once - squares that touch or overlap merge into one reach, as
    // the game's own tiles do: one instance per cell however many skills laid it, and the autotiling reads the
    // reach as a whole (Draw).
    public static void AddSquare(List<(int X, int Y)> into, int cellX, int cellY, int radius)
    {
        for (int dx = -radius; dx <= radius; dx++)
            for (int dy = -radius; dy <= radius; dy++)
            {
                var tile = (cellX + dx, cellY + dy);
                if (!into.Contains(tile))
                    into.Add(tile);
            }
    }

    // The reach layer's depth for this frame's squares, set from the Tick before the game's draw sorts by it:
    // the game lays its own ground overlays 18 under a unit's depth (o_aoe_range's Create: depth = -y + 18, a
    // unit's scr_unit_depth_update: -ceil(draw_y) + depth_add), and the game draws a lower depth over a higher -
    // so from the squares' highest tile the layer sits under every unit standing in them and over the floor.
    // (No squares, nothing to set: null.)
    public static int? DepthFor(List<(int X, int Y)> reaches)
    {
        if (reaches.Count == 0)
            return null;
        int top = int.MaxValue;
        foreach (var (_, y) in reaches)
            top = Math.Min(top, y * Cell.Size + 13);
        return 18 - top;
    }

    // The squares' tiles, as the game draws a ranged weapon's attack mode: o_aoe_range's autotiled tile at the
    // o_aoe_range's own half opacity, on the cell's middle - the sprite's origin is its middle (13, 13), where
    // the game's own instances sit (o_skill_Other_10: the cells are made at cell * 26 + 13). Each tile's frame
    // comes from the reach as a whole (InReach): the eight neighbours are probed where the game probes them
    // (scr_autotiling: each on its own, corners included, not read off the sides), so squares that touch merge
    // seamlessly.
    public static void Draw(List<(int X, int Y)> reaches)
    {
        if (_tile < 0)
            _tile = Gm.AssetGetIndex("s_aoe_area");
        foreach (var (cellX, cellY) in reaches)
        {
            bool up = InReach(reaches, cellX, cellY - 1), down = InReach(reaches, cellX, cellY + 1);
            bool left = InReach(reaches, cellX - 1, cellY), right = InReach(reaches, cellX + 1, cellY);
            StoneForge.Draw.SpriteExt(_tile,
                Autotiling.Frame(up, down, left, right,
                    InReach(reaches, cellX - 1, cellY - 1), InReach(reaches, cellX + 1, cellY - 1),
                    InReach(reaches, cellX - 1, cellY + 1), InReach(reaches, cellX + 1, cellY + 1)),
                cellX * Cell.Size + 13, cellY * Cell.Size + 13, 1, 1, 0, null, Alpha);
        }
    }

    // Whether a cell is one of this frame's reach tiles (Draw): the reach as a whole, squares and all.
    private static bool InReach(List<(int X, int Y)> reaches, int cellX, int cellY) => reaches.Contains((cellX, cellY));
}