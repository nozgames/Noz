//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The rumble (PadRumble), as a pad fed by hand is told it, and the fitting of the zones (PadFit).
//

using System.Numerics;
using Xunit;

namespace NoZ.Tests;

[Collection("Alone")]
public class PadRumbleTests : IDisposable
{
    private static readonly Rumble Knock = new() { Low = 1f, High = 0.6f, HoldMs = 100, Ms = 300, Pulses = 1 };
    private static readonly Rumble Tap = new() { Low = 0.2f, High = 0.8f, HoldMs = 60, Ms = 100, Pulses = 2, GapMs = 40 };

    public PadRumbleTests()
    {
        VirtualGamepad.Set(default);
        PadRumble.Stop();
    }

    public void Dispose()
    {
        PadRumble.Stop();
        VirtualGamepad.Unplug();
    }

    private static (float Low, float High) At(int ms, float strength = 1f)
    {
        PadRumble.Update(ms, strength);
        Assert.Equal((PadRumble.Low, PadRumble.High), (VirtualGamepad.RumbleLow, VirtualGamepad.RumbleHigh));
        return (PadRumble.Low, PadRumble.High);
    }

    [Fact]
    public void WithoutANumberOfPulsesItIsFeltOnce()
    {
        PadRumble.Play(1, new Rumble { Low = 1f, HoldMs = 100, Ms = 300, GapMs = 50 }, 1000);
        Assert.Equal(1f, At(1050).Low);
        Assert.Equal(0f, At(1300).Low);
        Assert.False(PadRumble.Runs(1, 1360));
    }

    [Fact]
    public void ItIsFullThenFallsAndEndsByItself()
    {
        PadRumble.Play(3, Knock, 1000);
        Assert.Equal((1f, 0.6f), At(1000));
        Assert.Equal((1f, 0.6f), At(1100));
        Assert.Equal(0.5f, At(1200).Low, 3);
        Assert.True(PadRumble.Runs(3, 1299));
        Assert.False(PadRumble.Runs(3, 1300));
        Assert.Equal((0f, 0f), At(1300));
        Assert.Equal((0f, 0f), At(1000));       // over: the clock going back doesn't bring it back
    }

    [Fact]
    public void PulsesHaveNothingBetweenThem()
    {
        Assert.Equal(240, Tap.TotalMs);
        Assert.Equal((1f, 0f, 1f, 0f), (Tap.LevelAt(50), Tap.LevelAt(120), Tap.LevelAt(150), Tap.LevelAt(240)));
        Assert.Equal(0f, Tap.LevelAt(-1));
    }

    [Fact]
    public void OfTwoTheStrongerIsFeltByEachMotor()
    {
        PadRumble.Play(0, Knock, 0, 0.5f);
        PadRumble.Play(1, Tap, 0);
        Assert.Equal((0.5f, 0.8f), At(0));
        PadRumble.Stop(1);
        Assert.Equal((0.5f, 0.3f), At(0));
        Assert.Equal((0.25f, 0.15f), At(0, 0.5f));
        Assert.Equal((0f, 0f), At(0, 0f));
        PadRumble.Stop();
        Assert.Equal((0f, 0f), At(0));
    }

    [Fact]
    public void BetweenTwoIsAsFarInStrengthAndLength()
    {
        var half = Rumble.Between(Tap, Knock, 0.5f);
        Assert.Equal((0.6f, 0.7f), (MathF.Round(half.Low, 3), MathF.Round(half.High, 3)));
        Assert.Equal((80, 200, 2, 40), (half.HoldMs, half.Ms, half.Pulses, half.GapMs));
        Assert.Equal(Tap, Rumble.Between(Tap, Knock, 0f));
    }

    [Fact]
    public void AFrameAllocatesNothing()
    {
        long before = 0;
        for (var i = 0; i < 100; i++)
        {
            if (i == 10) before = GC.GetAllocatedBytesForCurrentThread();
            if (i % 20 == 0) PadRumble.Play(2, Tap, i);
            PadRumble.Update(i);
        }
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, bytes);
    }

    // ------------------------------------------------------------------ fitting

    private const float Dt = 1f / 60f;
    private static readonly PadFitLimits Limits = new() { MinDeadZone = 0.02f, MaxDeadZone = 0.35f, MinOuterZone = 0.7f, MaxOuterZone = 1f };

    // For so many seconds; the frames in which it said it was fitted.
    private static int Hold(float seconds, Func<float, (Vector2 Move, Vector2 Look)> sticks)
    {
        var fitted = 0;
        for (var t = 0f; t < seconds; t += Dt)
        {
            var (move, look) = sticks(t);
            if (PadFit.Update(true, move, look, Dt, Limits)) fitted++;
        }
        return fitted;
    }

    private static Vector2 Round(float t, float reach) => new Vector2(MathF.Cos(t * 2f), MathF.Sin(t * 2f)) * reach;

    [Fact]
    public void TheZonesAreFittedToHowTheSticksRestAndReach()
    {
        PadFit.Start();
        Assert.Equal(PadFitState.LetGo, PadFit.State);
        // The thumbs come off in the first second: that doesn't count.
        Assert.Equal(0, Hold(2.6f, t => t < 0.8f ? (Vector2.One, Vector2.One) : (new Vector2(0.06f, 0f), new Vector2(0f, -0.09f))));
        Assert.Equal(PadFitState.Roll, PadFit.State);
        Assert.Equal(1, Hold(10f, t => (Round(t, 0.97f), Round(t, 0.91f))));
        Assert.Equal(PadFitState.Fitted, PadFit.State);
        Assert.False(PadFit.Running);
        Assert.Equal((0.11f, 0.12f, 0.88f), (PadFit.MoveDeadZone, PadFit.LookDeadZone, PadFit.OuterZone));
    }

    [Fact]
    public void AStickHeldOrNotRolledRoundGivesNothing()
    {
        PadFit.Start();
        Hold(3f, _ => (new Vector2(0.5f, 0f), default));
        Assert.Equal(PadFitState.Held, PadFit.State);

        PadFit.Start();
        Hold(2.6f, _ => default);
        Assert.Equal(0, Hold(16f, t => (Round(t, 1f), new Vector2(MathF.Sin(t), 0f))));    // the look stick only sideways
        Assert.Equal(PadFitState.NotRound, PadFit.State);

        PadFit.Start();
        PadFit.Update(false, default, default, Dt, Limits);         // unplugged
        Assert.Equal(PadFitState.Off, PadFit.State);
    }
}
