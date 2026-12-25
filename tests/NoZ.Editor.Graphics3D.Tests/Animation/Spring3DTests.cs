//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class Spring3DTests
{
    private const float Dt = 1f / 60f;

    private static Quaternion Turned(float angle) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, angle);

    [Fact]
    public void ATurnKnowsHowFastItGoes()
    {
        TurnInertia turn = default;
        turn.Reset(Turned(0f));
        Assert.Equal(Vector3.Zero, turn.Speed);
        for (var i = 1; i <= 10; i++) turn.Step(Turned(3f * i * Dt), 10f, Dt);
        Assert.True(Vector3.Distance(turn.Speed, new Vector3(0f, 3f, 0f)) < 0.01f, $"{turn.Speed}");
        // A step of no time changes nothing of it, whatever is shown.
        turn.Step(Turned(1.4f), 10f, 0f);
        Assert.True(Vector3.Distance(turn.Speed, new Vector3(0f, 3f, 0f)) < 0.01f, $"{turn.Speed}");
    }

    // Switched to a pose that stands still, it goes on as it went and ends there.
    [Fact]
    public void ASwitchedTurnGoesOnAsItWent()
    {
        TurnInertia turn = default;
        turn.Reset(Turned(0f));
        for (var i = 1; i <= 10; i++) turn.Step(Turned(3f * i * Dt), 10f, Dt);
        turn.Switch(Turned(2f), Vector3.Zero, Dt);
        var shown = turn.Step(Turned(2f), 10f, Dt);
        Assert.True(Spring3D.Between(Turned(3f * 11 * Dt), shown).Length() < 0.001f, $"{shown}");
        for (var i = 0; i < 120; i++) shown = turn.Step(Turned(2f), 10f, Dt);
        Assert.True(Spring3D.Between(Turned(2f), shown).Length() < 0.001f, $"{shown}");
    }
}
