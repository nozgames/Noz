//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A level's gloss and upper tint go to lit3d in the parameters that hold the tint, the flash and the
//  dissolve for the textured shaders. A flash set for a character must not make an untextured mesh, or
//  the shapes, drawn after it glossy.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class LevelGlossTests
{
    private static readonly Lit3DParams Flashing = new() { Tint = new Vector4(1, 0, 0, 1), Flash = new Vector4(1, 1, 1, 0.8f), Dissolve = new Vector4(0.5f, 0.1f, 4, 0) };

    [Fact]
    public void AFlashIsNoGloss()
    {
        var p = Flashing;
        Shapes3D.SetGloss(ref p, level: false);
        Assert.Equal(0f, p.Flash.W);        // lit3d: gloss where flash.w > 0
        Assert.Equal(0f, p.Tint.W);         // and the upper tint where tint.a > 0
    }

    [Fact]
    public void ALevelTakesOnlyItsOwn()
    {
        var p = Flashing;
        Shapes3D.SetGloss(ref p, level: true);
        Assert.Equal(Shapes3D.LevelUpper, p.Tint);
        Assert.Equal(new Vector4(Shapes3D.LevelGloss.Floor, Shapes3D.LevelGloss.Strength), p.Flash);
        Assert.Equal(new Vector4(Shapes3D.LevelGloss.Level, 0f), p.Dissolve);
    }
}
