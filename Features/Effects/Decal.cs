using StoneForge;

namespace StoneshardMP.Features.Effects;

// A mark a blast left. The game draws a 26x26 quarter of its 2x2 sprite - draw_sprite_part_ext at (xx, yy), one of the
// four picked when it was made - so this echo draws that same quarter, not the whole sprite.
public sealed class Decal : GameObject
{
    private readonly EffectManager _manager;

    public Decal(EffectManager manager) : base("decal", "") => _manager = manager;

    protected override bool ReplacesDraw => true;

    protected override void OnCreate(Instance self)
    {
        self["image_speed"] = 0;
        // (It ends when its game says so, not after the effects' short life.)
        self["mp_life"] = int.MaxValue / 4;
    }

    protected override void OnStep(Instance self) => _manager.Step(self);

    protected override void OnDraw(Instance self)
    {
        int sprite = self["sprite_index"].AsInt;
        if (!Draw.SpriteExists(sprite))
            return;
        Draw.SpritePart(sprite, (int)self["image_index"].AsReal,
            self["mp_xx"].AsReal, self["mp_yy"].AsReal, 26, 26,
            self["x"].AsReal, self["y"].AsReal, 1, 1, self["image_alpha"].AsReal);
    }
}
