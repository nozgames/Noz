//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The drawn feet's meter (DrawnFeet.cs) on two made-up feet over a floor at 0 (no assets, no
//  level: the ground is the body's own height): a foot standing still slides nothing; one carried
//  along by a moving body skates as far as the body went; one kept still in the world while the
//  body goes over it slides nothing; one turned round with the body slides by the arc; a toe
//  skimming the floor faster than the body is no contact; a paw needs only one end down; a joint's
//  one-frame jump is a pop, a steady fast turn none; and nothing allocates.
//

using System.Numerics;
using Xunit;
using Meter = NoZ.DrawnFeet<NoZ.Editor.Graphics3D.Tests.DrawnFeetTests.Doing>;

namespace NoZ.Editor.Graphics3D.Tests;

public class DrawnFeetTests
{
    public struct Doing : IDrawnDoing<Doing>
    {
        public int Act;
        public readonly bool Differs(in Doing other) => Act != other.Act;
    }

    private const int FrameMs = 16;
    private const float Height = 1.8f;
    private const int Knee = 1;
    private static readonly Vector3 Back = new(0.1f, 0f, -0.1f), Tip = new(0.1f, 0f, -0.2f);

    private static SkinnedMesh Leg()
    {
        string[] names = ["hips", "knee"];
        JointPose[] rest = [new(new Vector3(0f, 0.9f, 0f), Quaternion.Identity, Vector3.One), new(new Vector3(0f, -0.4f, 0f), Quaternion.Identity, Vector3.One)];
        using var stream = new MemoryStream();
        SkinnedMesh.Write(stream, [], [], names, [-1, 0], [Matrix4x4.Identity, Matrix4x4.Identity], rest, Matrix4x4.Identity, [],
            new Vector3(-0.3f, 0f, -0.2f), new Vector3(0.3f, Height, 0.2f), null);
        stream.Position = 0;
        return SkinnedMesh.Read(stream, "leg");
    }

    private static Matrix4x4[] World(SkinnedMesh mesh, float kneeDegrees = 0f)
    {
        var pose = (JointPose[])mesh.RestPose.Clone();
        pose[Knee].Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, kneeDegrees * MathF.PI / 180f);
        var world = new Matrix4x4[mesh.JointCount];
        mesh.ComputeWorld(pose, world);
        return world;
    }

    private static Matrix4x4 Place(Vector3 at, float yawDegrees = 0f) =>
        Matrix4x4.CreateRotationY(yawDegrees * MathF.PI / 180f) * Matrix4x4.CreateTranslation(at);

    private static DrawnSole Sole(Vector3 back, Vector3 tip, in Matrix4x4 place) => new() { Back = Vector3.Transform(back, place), Tip = Vector3.Transform(tip, place) };

    // Frames of a body and its one foot (given in the body's own space), then the foot lifted so
    // that its contact ends: the contact, if there was one.
    private static Meter.Contact? Run(int frames, Func<float, (Matrix4x4 Place, Vector3 Back, Vector3 Tip)> at, FootKind kind = FootKind.Foot, int foot = 0)
    {
        var mesh = Leg();
        var world = World(mesh);
        var body = new DrawnBody(7, mesh, -Vector3.UnitZ, Height);
        Meter.Enable(true);
        Meter.Only = -1;
        for (var f = 0; f < frames + 4; f++)
        {
            var (place, back, tip) = at(Math.Min(f, frames - 1) * FrameMs * 0.001f);
            if (f >= frames)
            {
                var up = new Vector3(0f, 0.3f * (f - frames + 1), 0f);
                (back, tip) = (back + up, tip + up);
            }
            var soles = new DrawnSole[foot + 1];
            for (var i = 0; i < foot; i++) soles[i].Missing = true;
            soles[foot] = Sole(back, tip, place);
            Meter.Note(body, soles, place, world, 1000 + f * FrameMs, default, kind);
        }
        Assert.InRange(Meter.WorstCount, 0, 1);
        Meter.Contact? contact = Meter.WorstCount > 0 ? Meter.Worst[0] : null;
        Meter.Enable(false);
        return contact;
    }

    [Fact]
    public void StandingStillSlidesNothing()
    {
        var c = Run(30, _ => (Place(new Vector3(2f, 0f, 3f)), Back, Tip))!.Value;
        Assert.True(c.Slide < 0.001f, $"{c.Slide}");
        Assert.InRange(c.UpMs - c.DownMs, 30 * FrameMs - 40, 30 * FrameMs + 40);
    }

    [Fact]
    public void AFootCarriedByTheBodySkatesAsFarAsItGoes()
    {
        // At 1 m/s for half a second: a foot locked to the body. (The body's speed is measured over
        // the last frames: the first few, before it is known, are not counted.)
        var c = Run(32, t => (Place(new Vector3(0f, 0f, -t)), Back, Tip))!.Value;
        Assert.InRange(c.Slide, 0.42f, 0.53f);
        Assert.InRange(c.Body, 0.42f, 0.53f);
        Assert.InRange(c.Peak, 0.9f, 1.1f);
    }

    [Fact]
    public void AFootKeptStillWhileTheBodyGoesOverItSlidesNothing()
    {
        var c = Run(32, t => (Place(new Vector3(0f, 0f, -t)), Back + new Vector3(0f, 0f, t), Tip + new Vector3(0f, 0f, t)))!.Value;
        Assert.True(c.Slide < 0.005f, $"{c.Slide}");
        Assert.InRange(c.Body, 0.45f, 0.53f);
    }

    [Fact]
    public void ATurnOnTheSpotSwingsTheFootRoundAndIsNamed()
    {
        // 90 degrees a second for half a second, about the body's own axis.
        var c = Run(32, t => (Place(Vector3.Zero, 90f * t), Back, Tip))!.Value;
        Assert.InRange(c.Turn, 40f, 50f);
        Assert.True(c.Slide > 0.05f, $"{c.Slide}");
        Assert.True(c.Body < 0.001f);
    }

    [Fact]
    public void AToeSkimmingTheFloorFasterThanTheBodyIsNoContact()
    {
        // The body goes at 1 m/s, the foot swings forward at 3, a centimetre over the floor.
        var skim = (float t) => new Vector3(0f, 0.008f, 0.3f - 2f * t);
        Assert.Null(Run(20, t => (Place(new Vector3(0f, 0f, -t)), Back + skim(t), Tip + skim(t))));
    }

    [Fact]
    public void AFootNeedsBothEndsDownToStartAPawOnlyOne()
    {
        var raised = Tip + new Vector3(0f, 0.1f, 0f);
        Assert.Null(Run(30, _ => (Place(Vector3.Zero), Back, raised)));
        var c = Run(30, _ => (Place(Vector3.Zero), Back, raised), FootKind.Paw, foot: 3)!.Value;     // the hind right one
        Assert.Equal(3, c.Foot);
        Assert.True(c.Slide < 0.001f);
    }

    [Fact]
    public void AOneFrameJumpIsAPopAndASteadyFastTurnIsNot()
    {
        var mesh = Leg();
        var body = new DrawnBody(9, mesh, -Vector3.UnitZ, Height);
        var place = Place(Vector3.Zero);
        Meter.Enable(true);
        var now = 1000;
        // The knee bends at 300 degrees a second (5 a frame), down and back up.
        for (var f = 0; f < 20; f++, now += FrameMs)
            Meter.Note(body, [], place, World(mesh, -5f * (f < 10 ? f : 20 - f)), now, default);
        Assert.Equal(0, Meter.PopCount);
        // Still for a while, then 45 degrees in one frame, with a change of what the body does.
        for (var f = 0; f < 30; f++, now += FrameMs)
            Meter.Note(body, [], place, World(mesh, f >= 20 ? -45f : 0f), now, new Doing { Act = f >= 20 ? 1 : 0 });
        Assert.Equal(1, Meter.PopCount);
        Assert.Equal(Knee, Meter.Pops[0].Joint);
        Assert.InRange(Meter.Pops[0].Degrees, 44f, 46f);
        Assert.True(Meter.Pops[0].Changed);
        Assert.Equal((0, 1), (Meter.Pops[0].Before.Act, Meter.Pops[0].After.Act));
        Meter.Enable(false);
    }

    [Fact]
    public void NothingIsAllocatedOnceItIsOnAndANumberTooHighIsLeftOut()
    {
        var mesh = Leg();
        var (world, place) = (World(mesh), Place(Vector3.Zero));
        DrawnSole[] soles = [Sole(Back, Tip, place), Sole(Back, Tip, place)];
        Meter.Enable(true);
        Meter.Note(new DrawnBody(1, mesh, -Vector3.UnitZ, Height), soles, place, world, 1000, default);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var f = 1; f < 100; f++)
            Meter.Note(new DrawnBody(1, mesh, -Vector3.UnitZ, Height), soles, place, world, 1000 + f * FrameMs, default);
        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
        Assert.Equal(100, Meter.Frames);
        Meter.Note(new DrawnBody(DrawnFeet.Entities, mesh, -Vector3.UnitZ, Height), soles, place, world, 5000, default);
        Assert.Equal(100, Meter.Frames);
        Meter.Enable(false);
    }

    private struct Unused : IDrawnDoing<Unused>
    {
        public readonly bool Differs(in Unused other) => false;
    }

    // A game that never turns it on pays nothing for it, in any frame.
    [Fact]
    public void OffItHasNoTables()
    {
        var mesh = Leg();
        DrawnFeet<Unused>.Note(new DrawnBody(1, mesh, -Vector3.UnitZ, Height), [], Matrix4x4.Identity, World(mesh), 1000, default);
        DrawnFeet<Unused>.Reset();
        Assert.Empty(DrawnFeet<Unused>.Trace);
        Assert.Empty(DrawnFeet<Unused>.Worst);
        Assert.Empty(DrawnFeet<Unused>.Pops);
        Assert.Empty(DrawnFeet<Unused>.Recent);
    }

    [Fact]
    public void TheCommandIsItsOwnAlone()
    {
        Assert.False(Meter.TryCommand("gfx", out _));
        Assert.True(Meter.TryCommand("footslide only 5", out var reply));
        Assert.Contains("(entity 5)", reply);
        Assert.True(Meter.TryCommand("footslide sideways", out reply));
        Assert.StartsWith("usage", reply);
        Meter.TryCommand("footslide all", out _);
        Assert.Equal(-1, Meter.Only);
    }
}
