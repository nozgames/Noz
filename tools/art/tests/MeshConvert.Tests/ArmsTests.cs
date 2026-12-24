//
//  The first-person arms' own sums, on made paths and limbs: an elbow bends one way, a shake is told
//  from a shove, a clip changed by hand from one the tool wrote. What needs arms and guns to look at is
//  tested by the game that has them.
//

using System.Numerics;
using MeshConvert.Arms;
using Xunit;

namespace MeshConvert.Tests;

public class ArmsTests
{
    // Wherever the shoulder would sit, the elbow behind the hand bends its own way, and a small move of the shoulder
    // never throws the upper arm (the elbow went backward through straight, and rolled over in a frame).
    [Fact]
    public void AnElbowBendsOnlyForward()
    {
        Vector3 fore = -Vector3.UnitZ, front = Vector3.UnitY;
        var along = Vector3.Normalize(fore + front * 0.05f);
        Vector3? last = null;
        for (var bend = 4; bend <= 100; bend += 8, last = null)
            for (var around = 0; around <= 360; around += 2)
            {
                var (sin, cos) = MathF.SinCos(around * MathF.PI / 180);
                var (s, c) = MathF.SinCos(bend * MathF.PI / 180);
                var way = fore * c + (front * cos + Vector3.UnitX * sin) * s;
                var (upper, bent) = ArmsSolve.Hinged(fore, Quaternion.Identity, along, way);
                var ahead = Vector3.Transform(front, upper);
                var angle = MathF.Atan2(Vector3.Dot(bent, ahead), Vector3.Dot(bent, fore)) * 180 / MathF.PI;
                Assert.True(angle >= 10, $"bent {angle:0} degrees with the shoulder {bend} off, {around} round");
                var side = MathF.Asin(Math.Clamp(Vector3.Dot(bent, Vector3.Cross(fore, ahead)), -1, 1)) * 180 / MathF.PI;
                Assert.True(MathF.Abs(side) <= 25, $"{side:0} degrees beside its hinge with the shoulder {bend} off, {around} round");
                if (last is { } from) Assert.True(Vector3.Dot(from, bent) > MathF.Cos(12 * MathF.PI / 180), $"jumps with the shoulder {bend} off, {around} round");
                last = bent;
            }
    }

    // The measures alone, on made paths: a blow is one change of the step and no shake, a sweep that wavers is none
    // either; an overshoot is one turn back, a wobble is more.
    [Fact]
    public void AShakeGoesBackAndForthAndAnOvershootTurnsBackOnce()
    {
        static System.Numerics.Vector3[] Path(params float[] cm) => [.. cm.Select(x => new System.Numerics.Vector3(0, 0, x / 100))];
        Assert.True(ArmsMotion.Zigzag(Path(0, 0, 1, -1, 1, -1, 0, 0)).Max() > ArmsMotion.Shake);
        Assert.Equal(0, ArmsMotion.Zigzag(Path(0, 0, 0, 3, 6, 5, 4, 3, 2, 1, 0)).Max());                    // shoved, and home
        Assert.Equal(0, ArmsMotion.Zigzag(Path(0, 5.5f, 10, 15.5f, 20, 25.5f, 30, 35.5f, 40)).Max());       // half a centimetre on five a frame
        Assert.Equal(0, ArmsMotion.TurnsBack(Path(0, 5, 7, 5, 3, 1, 0, 0)).Count);
        Assert.Equal(1, ArmsMotion.TurnsBack(Path(0, 5, 7, 4, 1, -0.5f, -0.3f, 0)).Count);
        Assert.Equal(3, ArmsMotion.TurnsBack(Path(0, 7, 3, -1, 1, -0.5f, 0)).Count);
        Assert.Equal(1, ArmsMotion.Stop(Path(0, 5, 7, 6.5f, 5.5f, 4, 2.5f, 1.5f, 1)).Share);
        Assert.True(ArmsMotion.Stop(Path(0, 5, 7, 6, 5.9f, 4.5f, 3, 1.5f)).Share < ArmsMotion.StopShare);
    }

    [Fact]
    public void AClipChangedByHandIsNoLongerTheTools()
    {
        const string body = "version 1\nanim fps=30 end=1\n";
        var keyed = $"{Program.KeyedLine}{Program.KeyedSum(body)}\n{body}";
        Assert.True(Program.KeyedUntouched(keyed));
        Assert.True(Program.KeyedUntouched(keyed.Replace("\n", "\r\n")));       // a checkout's line ends are no change
        Assert.False(Program.KeyedUntouched(keyed.Replace("end=1", "end=2")));
        Assert.False(Program.KeyedUntouched(body));
    }
}
