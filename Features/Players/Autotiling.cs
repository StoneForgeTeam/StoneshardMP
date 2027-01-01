namespace StoneshardMP.Features.Players;

// The autotiling of a ground overlay's tiles - the game's own: scr_autotiling's mapping, which o_aoe_range draws
// a ranged weapon's attack mode's tiles with, so an area's edges and corners come out as the game's do.
internal static class Autotiling
{
    // The frame for which of the eight neighbours - the four sides (up, down, left, right) and the four corners
    // (upleft, upright, downleft, downright) - are also in the area. The frames are the game's own chain, tile
    // for tile, run once over every neighbour mask: bit 0 up, 1 down, 2 left, 3 right, 4 upleft, 5 upright,
    // 6 downleft, 7 downright (Frame below).
    private static readonly int[] Frames =
    {
        44,  0,  2, 45,  3,  7,  6, 14,  1,  4,  5, 12, 46, 15, 13, 28,
        44,  0,  2, 45,  3, 11,  6, 23,  1,  4,  5, 12, 46, 26, 13, 32,
        44,  0,  2, 45,  3,  7,  6, 14,  1,  8,  5, 16, 46, 25, 13, 29,
        44,  0,  2, 45,  3, 11,  6, 23,  1,  8,  5, 16, 46, 27, 13, 36,
        44,  0,  2, 45,  3,  7, 10, 22,  1,  4,  5, 12, 46, 15, 20, 31,
        44,  0,  2, 45,  3, 11, 10, 24,  1,  4,  5, 12, 46, 26, 20, 35,
        44,  0,  2, 45,  3,  7, 10, 22,  1,  8,  5, 16, 46, 25, 20, 37,
        44,  0,  2, 45,  3, 11, 10, 24,  1,  8,  5, 16, 46, 27, 20, 41,
        44,  0,  2, 45,  3,  7,  6, 14,  1,  4,  9, 17, 46, 15, 19, 30,
        44,  0,  2, 45,  3, 11,  6, 23,  1,  4,  9, 17, 46, 26, 19, 38,
        44,  0,  2, 45,  3,  7,  6, 14,  1,  8,  9, 18, 46, 25, 19, 33,
        44,  0,  2, 45,  3, 11,  6, 23,  1,  8,  9, 18, 46, 27, 19, 40,
        44,  0,  2, 45,  3,  7, 10, 22,  1,  4,  9, 17, 46, 15, 21, 34,
        44,  0,  2, 45,  3, 11, 10, 24,  1,  4,  9, 17, 46, 26, 21, 42,
        44,  0,  2, 45,  3,  7, 10, 22,  1,  8,  9, 18, 46, 25, 21, 39,
        44,  0,  2, 45,  3, 11, 10, 24,  1,  8,  9, 18, 46, 27, 21, 43,
    };

    public static int Frame(bool up, bool down, bool left, bool right,
        bool upleft, bool upright, bool downleft, bool downright)
    {
        int mask = (up ? 1 : 0) | (down ? 2 : 0) | (left ? 4 : 0) | (right ? 8 : 0)
            | (upleft ? 16 : 0) | (upright ? 32 : 0) | (downleft ? 64 : 0) | (downright ? 128 : 0);
        return Frames[mask];
    }
}