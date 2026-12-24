//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The stick's maths (PadStick), with numbers a game might have.
//

using System.Numerics;
using Xunit;

namespace NoZ.Tests;

public class PadStickTests
{
    private static readonly PadTurn Turning = new()
    {
        Power = 1f, YawDegPerSec = 260f, PitchDegPerSec = 170f,
        BoostDegPerSec = 180f, BoostFrom = 0.95f, BoostUntil = 0.85f, BoostDelayMs = 150, BoostRampMs = 250,
    };

    private static Vector2 Shape(float x, float y) => PadStick.Shape(new Vector2(x, y), 0.1f, 0.92f, 0.08f);
    private static Vector2 Way(float degrees, float tilt) => new Vector2(MathF.Cos(degrees * MathF.PI / 180f), MathF.Sin(degrees * MathF.PI / 180f)) * tilt;

    private static Vector2 Turn(Vector2 shaped, float dt, ref float held, bool invert = false, float across = 1f, float up = 1f) =>
        PadStick.Look(shaped, Turning, new Vector2(across, up), invert, dt, ref held);

    [Fact]
    public void TheDeadZoneReadsNothingAndTheOuterZoneReadsFullEveryWay()
    {
        for (var way = 0; way < 360; way += 5)
        {
            Assert.Equal(Vector2.Zero, PadStick.Shape(Way(way, 0.149f), 0.15f, 0.92f, 0.08f));
            Assert.Equal(1f, PadStick.Shape(Way(way, 0.93f), 0.15f, 0.92f, 0.08f).Length(), 3);
            // Halfway between the two reads half.
            Assert.Equal(0.5f, PadStick.Shape(Way(way, 0.535f), 0.15f, 0.92f, 0.08f).Length(), 3);
        }
    }

    // From the middle out in small steps, any way: what it asks for grows from nothing without a jump.
    [Fact]
    public void NothingJumpsAtTheDeadZonesEdge()
    {
        foreach (var way in new[] { 0f, 3f, 17f, 45f, 88f, 200f })
        {
            var last = 0f;
            for (var tilt = 0f; tilt <= 1f; tilt += 0.001f)
            {
                var v = PadStick.Shape(Way(way, tilt), 0.15f, 0.92f, 0.08f);
                Assert.InRange(v.Length() - last, -1e-5f, 0.0015f);
                last = v.Length();
            }
            Assert.Equal(1f, last, 3);
        }
    }

    [Fact]
    public void ASidewaysPushDoesNotDriftUpOrDownAndTheWayOutOfItIsSmooth()
    {
        var pushed = Shape(0.5f, -0.03f);       // a real stick wobbles a little across
        Assert.True(pushed.X > 0f);
        Assert.Equal(0f, pushed.Y);
        Assert.True(Shape(0.5f, -0.3f).Y < 0f);
        var last = 0f;
        for (var y = 0f; y < 0.4f; y += 0.001f)
        {
            var now = Shape(0.5f, y).Y;
            Assert.InRange(now - last, 0f, 0.003f);
            last = now;
        }
    }

    // The quick turn's delay and rise included, and with frames of uneven length.
    [Theory]
    [InlineData(0.6f)]
    [InlineData(1f)]
    public void TheLookTurnsAsFarASecondAtAnyFrameRate(float tilt)
    {
        float Second(params float[] frames)
        {
            var (sum, held, time) = (0f, 0f, 0f);
            for (var i = 0; time < 1f - 1e-5f; i++)
            {
                var dt = MathF.Min(frames[i % frames.Length], 1f - time);
                sum += Turn(new Vector2(tilt, 0f), dt, ref held).X;
                time += dt;
            }
            return sum;
        }
        var expected = Second(0.0005f);
        Assert.Equal(expected, Second(1f / 30f), 1);
        Assert.Equal(expected, Second(1f / 60f), 1);
        Assert.Equal(expected, Second(1f / 144f), 1);
        Assert.Equal(expected, Second(0.004f, 0.021f, 0.009f), 1);
    }

    [Fact]
    public void FullRightTurnsRightAtItsSpeedAndInvertFlipsPitch()
    {
        var held = 0f;
        var right = Turn(new Vector2(0.5f, 0f), 1f, ref held);
        Assert.Equal(-0.5f * Turning.YawDegPerSec, right.X, 2);         // yaw > 0 is left
        var up = Turn(new Vector2(0f, -1f), 1f, ref held);
        Assert.Equal(Turning.PitchDegPerSec, up.Y, 2);                   // stick up looks up
        Assert.Equal(-up.Y, Turn(new Vector2(0f, -1f), 1f, ref held, invert: true).Y, 3);
        // Across and up have a sensitivity each.
        var v = Vector2.Normalize(new Vector2(1f, 1f)) * 0.5f;
        var one = Turn(v, 1f, ref held);
        var set = Turn(v, 1f, ref held, across: 0.5f, up: 2f);
        Assert.Equal(one.X * 0.5f, set.X, 2);
        Assert.Equal(one.Y * 2f, set.Y, 2);
    }

    [Fact]
    public void TheQuickTurnComesOnlyHeldFullAndGoesWithTheStick()
    {
        var full = new Vector2(1f, 0f);
        var held = 0f;
        Assert.Equal(-Turning.YawDegPerSec * 0.1f, Turn(full, 0.1f, ref held).X, 2);
        Turn(full, 1f, ref held);
        Assert.Equal(-(Turning.YawDegPerSec + Turning.BoostDegPerSec) * 0.1f, Turn(full, 0.1f, ref held).X, 2);
        // A little less keeps it, clearly less ends it.
        Turn(new Vector2(0.9f, 0f), 0.1f, ref held);
        Assert.True(held > 1f);
        Turn(new Vector2(0.8f, 0f), 0.1f, ref held);
        Assert.Equal(0f, held);
    }

    // Any power, and a bend up to where it would fall.
    [Theory]
    [InlineData(1f, 0f)]
    [InlineData(1.8f, 0f)]
    [InlineData(1.3f, 0.6f)]
    [InlineData(1f, 0.95f)]
    public void ACurveGoesFromNothingToFullAndNeverBack(float power, float bend)
    {
        Assert.Equal(0f, PadStick.Curve(0f, power, bend));
        Assert.Equal(1f, PadStick.Curve(1f, power, bend));
        var last = 0f;
        for (var t = 0.002f; t <= 1f; t += 0.002f)
        {
            var v = PadStick.Curve(t, power, bend);
            Assert.True(v >= last, $"falls at {t}");
            Assert.True(v - last < 0.01f, $"jumps at {t}");
            last = v;
        }
    }

    [Fact]
    public void AsKeysFullTiltIsFullEveryWay()
    {
        for (var way = 0; way < 360; way++)
        {
            var keys = PadStick.AsKeys(Way(way, 1f), 127f);
            Assert.Equal(127f, MathF.Max(MathF.Abs(keys.X), MathF.Abs(keys.Y)), 2);
        }
        Assert.Equal(new Vector2(-0.5f, 0f), PadStick.AsKeys(new Vector2(-0.5f, 0f), 1f));
        Assert.Equal(Vector2.Zero, PadStick.AsKeys(Vector2.Zero, 1f));
    }
}
