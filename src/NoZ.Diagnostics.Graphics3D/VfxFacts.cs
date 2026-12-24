//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What an effect's emitters are made of, read from the asset: sizes and colours as they are drawn before
//  light and grade. For a film's facts (MomentFacts.cs) and for tools that hold an effect to a style.
//

using System.Numerics;

namespace NoZ.Diagnostics;

public static class VfxFacts
{
    // The start size's least and most, across and along (m), and the share of its largest it has as it is born and as it dies.
    public readonly record struct Sizes(float AcrossLeast, float AcrossMost, float AlongLeast, float AlongMost, float Born, float Dies);

    public static float Most(Vfx3D effect, in VfxCurve3D c)
    {
        var most = 0f;
        for (var k = 0; k <= 8; k++) most = MathF.Max(most, MathF.Max(VfxMath3D.Evaluate(c, effect.Curves, k / 8f, 0f), VfxMath3D.Evaluate(c, effect.Curves, k / 8f, 1f)));
        return most;
    }

    // How far a ring is open at the end of its life; 1: nothing of it is left.
    public static float Opens(Vfx3D effect, in VfxEmitter3D e) => VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.Hollow], effect.Curves, 1f, 0.5f);

    public static Sizes SizesOf(Vfx3D effect, in VfxEmitter3D e)
    {
        var along = e.StartSize3D != 0 ? VfxCurveId3D.StartSizeY : VfxCurveId3D.StartSizeX;
        float Start(in VfxEmitter3D e, VfxCurveId3D id, float pick) => VfxMath3D.Evaluate(e.Curves[(int)id], effect.Curves, 0f, pick);
        float Over(in VfxEmitter3D e, float t) => !e.Has(VfxModules3D.SizeOverLifetime) ? 1f
            : VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.SizeX], effect.Curves, t, 0.5f) *
              VfxMath3D.Evaluate(e.Curves[(int)(e.SizeSeparateAxes != 0 ? VfxCurveId3D.SizeY : VfxCurveId3D.SizeX)], effect.Curves, t, 0.5f);
        var most = 1e-6f;
        for (var k = 0; k <= 20; k++) most = MathF.Max(most, Over(e, k / 20f));
        return new Sizes(Start(e, VfxCurveId3D.StartSizeX, 0f), Start(e, VfxCurveId3D.StartSizeX, 1f), Start(e, along, 0f), Start(e, along, 1f),
            MathF.Sqrt(Over(e, 0f) / most), MathF.Sqrt(Over(e, 1f) / most));
    }

    // The colours a particle, or its trail, goes through: its start colours over its life, eleven moments of each.
    public static Vector4[] ColoursOf(Vfx3D effect, in VfxEmitter3D e, bool trail)
    {
        var colours = new Vector4[22];
        for (var pick = 0; pick <= 1; pick++)
            for (var k = 0; k <= 10; k++)
            {
                var t = k / 10f;
                var c = VfxMath3D.Evaluate(e.Colors[(int)VfxColorId3D.StartColor], effect.Gradients, 0f, pick);
                if (e.Has(VfxModules3D.ColorOverLifetime)) c *= VfxMath3D.Evaluate(e.Colors[(int)VfxColorId3D.ColorOverLifetime], effect.Gradients, trail ? 0f : t, pick);
                if (trail)
                {
                    if (e.TrailInheritParticleColor == 0) c = Vector4.One;
                    c *= VfxMath3D.Evaluate(e.Colors[(int)VfxColorId3D.TrailColorOverTrail], effect.Gradients, t, 0.5f) *
                         VfxMath3D.Evaluate(e.Colors[(int)VfxColorId3D.TrailColorOverLifetime], effect.Gradients, t, 0.5f);
                }
                colours[pick * 11 + k] = c;
            }
        return colours;
    }
}
