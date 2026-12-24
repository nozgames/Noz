//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The native level editor's edits on the model (LevelEdit): object transforms about the median
//  point with exact quarter turns, the absolute snap anchor (View3DTransformMath.SnapAbsolute),
//  names with free `_N` suffixes, duplicate and its undo (a deep copy restored), paste anchoring
//  and an inspector-style edit written and read back.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class LevelEditTests
{
    [Fact]
    public void SeamsRequireSameFacingSurfacesWithSharedArea()
    {
        var a = new SurfaceTriangle(new(2, 3, 4), new(2, 3, 6), new(4, 3, 4));
        var b = new SurfaceTriangle(new(2, 3, 6), new(4, 3, 6), new(4, 3, 4));
        var offset = Vector3.UnitY * 0.0003f;
        var close = new SurfaceTriangle(a.A + offset, a.B + offset, a.C + offset);
        Assert.Equal(0, a.CoplanarArea(b, 0.001f, out _, out _));
        Assert.Equal(0, a.CoplanarArea(new(a.A, a.C, a.B), 0.001f, out _, out _));
        Assert.Equal(0, a.CoplanarArea(close, 0.0001f, out _, out _));
        Assert.Equal(2, a.CoplanarArea(close, 0.0005f, out var point, out var gap), 5);
        Assert.InRange(gap, 0.00029f, 0.00031f);
        Assert.InRange(Vector3.Distance(point, (close.A + close.B + close.C) / 3f), 0, 0.00001f);
    }

    private static readonly LevelObject[] PitPlacements =
    [
        new() { Kind = LevelObjectKind.Group, Name = "pit_low_cover" },
        new() { Kind = LevelObjectKind.Mesh, Name = "pit_low_nw" },
        new() { Kind = LevelObjectKind.Mesh, Name = "pit_low_se" },
        new() { Kind = LevelObjectKind.Light, Name = "lamp_hearth" },
        new() { Kind = LevelObjectKind.Mesh, Name = "lamp_west" },
        new() { Kind = LevelObjectKind.Marker, Name = "spawn_player_1" },
    ];

    private static string? Placements(string selector, out string names)
    {
        var error = LevelEdit.SelectPlacements(PitPlacements, selector, o => o.Kind != LevelObjectKind.Mesh, out var found);
        names = string.Join(",", found.Select(o => o.Name));
        return error;
    }

    // `pit_low_*` beside a group pit_low_cover: the group (or a lamp's light) has no surface to check.
    [Theory]
    [InlineData("pit_low_*", "pit_low_nw,pit_low_se")]
    [InlineData("lamp_*, pit_low_se,pit_low_*", "lamp_west,pit_low_se,pit_low_nw")]
    [InlineData("all", "pit_low_nw,pit_low_se,lamp_west")]
    [InlineData("pit_low_cover", "pit_low_cover")]          // by its own name: the check says it has no geometry
    public void APrefixSelectsTheDrawnPlacements(string selector, string expected)
    {
        Assert.Null(Placements(selector, out var names));
        Assert.Equal(expected, names);
    }

    [Theory]
    [InlineData("pit_low_*,pit_hi_*", "pit_hi_*")]
    [InlineData("pit_low_nw,pit_low_n", "pit_low_n")]
    [InlineData("spawn_*", "nothing drawn")]
    [InlineData("*", "prefix")]
    [InlineData("all,pit_low_nw", "missing placement all")]
    [InlineData("al", "missing placement al")]
    public void ASelectorThatResolvesToNothingIsAnError(string selector, string problem) =>
        Assert.Contains(problem, Placements(selector, out _));

    [Fact]
    public void SupportRequiresAnUpwardSurfaceWithinTheVerticalTolerance()
    {
        var deck = new SurfaceTriangle(new(0, 4, 0), new(0, 4, 1), new(1, 4, 0));
        Assert.True(LevelEdit.Supports(deck, new(0.4f, 4.001f, 0.4f), 0.002f));
        Assert.True(LevelEdit.Supports(deck, new(0.5f, 4, 0.5f), 0));
        Assert.False(LevelEdit.Supports(deck, new(0.6f, 4, 0.6f), 0.002f));
        Assert.False(LevelEdit.Supports(deck, new(0.4f, 4.02f, 0.4f), 0.002f));
        var foot = new SurfaceTriangle(deck.A, deck.C, deck.B);
        Assert.False(LevelEdit.Supports(foot, deck.A, 0.002f));
        var ramp = new SurfaceTriangle(deck.A, deck.B, deck.C + Vector3.UnitY);
        Assert.True(LevelEdit.Supports(ramp, new(0.3f, 4.3f, 0.2f), 0.002f));
        var bevel = new SurfaceTriangle(deck.A, new(0, 4, 0.001f), new(0.001f, 4, 0));
        Assert.True(LevelEdit.Supports(bevel, new(0.0005f, 4, 0.0005f), 0));
        Assert.False(LevelEdit.Supports(bevel, new(0.0009f, 4, 0.0009f), 0));
    }

    [Fact]
    public void WallAndCeilingChecksRequireTheOutwardFace()
    {
        var wall = new SurfaceTriangle(new(3, 0, 0), new(3, 1, 0), new(3, 0, 1));
        var back = new SurfaceTriangle(wall.A, wall.C, wall.B);
        var at = new Vector3(3, 0.2f, 0.3f);
        Assert.True(LevelEdit.Supports(wall, at + Vector3.UnitX * 0.002f, 0.003f, Vector3.UnitX));
        Assert.True(LevelEdit.Supports(wall, at - Vector3.UnitX * 0.002f, 0.003f, Vector3.UnitX));
        Assert.False(LevelEdit.Supports(wall, at + Vector3.UnitX * 0.004f, 0.003f, Vector3.UnitX));
        Assert.False(LevelEdit.Supports(wall, at, 0, -Vector3.UnitX));
        Assert.True(LevelEdit.Supports(back, at, 0, -Vector3.UnitX));
        Assert.False(LevelEdit.Supports(wall, at, 0));
        Assert.False(LevelEdit.Supports(wall, new(3, 0.8f, 0.8f), 0, Vector3.UnitX));

        var ceiling = new SurfaceTriangle(Vector3.Zero, Vector3.UnitX, Vector3.UnitZ);
        Assert.True(LevelEdit.Supports(ceiling, new(0.5f, -0.01f, 0.5f), 0.01f, -Vector3.UnitY));
        Assert.False(LevelEdit.Supports(ceiling, Vector3.Zero, 0, Vector3.UnitY));
    }

    [Fact]
    public void ObliqueContactUsesTheProjectedPointAndDistanceAlongTheNormal()
    {
        var wall = new SurfaceTriangle(new(3, 0, 0), new(3, 1, 0), new(3, 0, 1));
        var normal = Vector3.Normalize(new Vector3(1, 1, 0));
        var contact = new Vector3(3, 0.1f, 0.4f);
        var sample = contact - normal * 0.5f; // Below the wall, but projects inside it.
        Assert.True(LevelEdit.Supports(wall, sample, 0.501f, normal));
        Assert.False(LevelEdit.Supports(wall, sample, 0.4f, normal));
        Assert.True(LevelEdit.Supports(wall, contact, 0, new Vector3(0.5f, 0, MathF.Sqrt(0.75f))));
        Assert.False(LevelEdit.Supports(wall, contact, 0, Vector3.Normalize(new Vector3(1, 2, 0))));
    }

    [Fact]
    public void SupportFramePreservesFloorCornersAndNormalizesFiniteDirections()
    {
        Assert.True(LevelEdit.TrySupportFrame(Vector3.UnitY, out var normal, out var x, out var z));
        Assert.Equal((Vector3.UnitY, Vector3.UnitX, Vector3.UnitZ), (normal, x, z));
        foreach (var direction in new[] { Vector3.UnitX, -Vector3.UnitY, -Vector3.UnitZ,
                     new Vector3(1, 2, -3), new Vector3(1e-30f, 0, 0), new Vector3(0, 0, float.MaxValue) })
        {
            Assert.True(LevelEdit.TrySupportFrame(direction, out normal, out x, out z));
            Assert.Equal(1, normal.Length(), 5);
            Assert.Equal(1, x.Length(), 5);
            Assert.Equal(1, z.Length(), 5);
            Near(normal, Vector3.Cross(z, x));
            Assert.Equal(0, Vector3.Dot(normal, x + z), 5);
        }
        Assert.False(LevelEdit.TrySupportFrame(Vector3.Zero, out _, out _, out _));
        Assert.False(LevelEdit.TrySupportFrame(new(float.NaN, 1, 2), out _, out _, out _));
        Assert.False(LevelEdit.TrySupportFrame(new(1, 2, float.PositiveInfinity), out _, out _, out _));
    }

    private const string Text = """
        version 1
        group kit {
            mesh wall_n_05 asset=kit_wall { position 4 0 -10 }
            mesh wall_n_06 asset=kit_wall { position 8 0 -10 }
        }
        mesh tower asset=kit_tower { position -2 0 3; yaw 90 }
        clip floor kind=playerclip { position 0 -0.5 0; size 20 1 20 }
        light lamp { position 1 3 1; radius 5 }
        marker spawn_1 { position 0 0 6; yaw 180 }

        """;

    private static LevelFile Level() => LevelFile.Parse(Text, "test.level");

    private static void Near(Vector3 expected, Vector3 actual, float epsilon = 1e-4f) =>
        Assert.True(Vector3.Distance(expected, actual) <= epsilon, $"expected {expected}, got {actual}");

    private static View3DTransformDelta Turn(Vector3 pivot, Vector3 axis, float degrees) =>
        View3DTransformDelta.None(pivot) with { Rotation = Quaternion.CreateFromAxisAngle(axis, degrees * MathF.PI / 180f) };

    // ---- transforms ----

    [Fact]
    public void RotationTurnsObjectsAboutTheirMedianPoint()
    {
        var level = Level();
        var a = level.Find("wall_n_05")!;
        var b = level.Find("wall_n_06")!;
        // The view's pivot for two origins: their mean (Median Point).
        var pivot = (a.Position + b.Position) * 0.5f;
        Assert.Equal(new Vector3(6, 0, -10), pivot);
        var delta = Turn(pivot, Vector3.UnitY, 90f);
        var pa = LevelTransform.Apply(a.Kind, LevelObjectPose.Of(a), delta);
        var pb = LevelTransform.Apply(b.Kind, LevelObjectPose.Of(b), delta);
        // +90 about +Y takes +X to -Z: the pair stands along Z, either side of the pivot.
        Assert.Equal(new Vector3(6, 0, -8), pa.Position);
        Assert.Equal(new Vector3(6, 0, -12), pb.Position);
        Assert.Equal(90f, pa.Yaw);
        Assert.Null(pa.Rotation);
    }

    [Fact]
    public void QuarterTurnsAreExact()
    {
        var level = Level();
        var tower = level.Find("tower")!;
        var start = LevelObjectPose.Of(tower);
        var pose = start;
        for (var i = 0; i < 4; i++)
        {
            var pivot = new Vector3(0.3f, 0f, 0.7f);
            pose = LevelTransform.Apply(tower.Kind, pose, Turn(pivot, Vector3.UnitY, 90f));
        }
        // Four quarter turns: exactly where it began, bit for bit.
        Assert.Equal(start.Position, pose.Position);
        Assert.Equal(start.Yaw, pose.Yaw);
        Assert.Equal(new Vector3(-2, 0, 3), pose.Position);
    }

    [Theory]
    [InlineData(0, 90f)]
    [InlineData(0, -90f)]
    [InlineData(1, 90f)]
    [InlineData(1, 180f)]
    [InlineData(2, 90f)]
    [InlineData(2, -180f)]
    public void ExactRotationMatchesTheQuaternion(int axis, float degrees)
    {
        var v = axis switch { 0 => Vector3.UnitX, 1 => Vector3.UnitY, _ => Vector3.UnitZ };
        var q = Quaternion.CreateFromAxisAngle(v, degrees * MathF.PI / 180f);
        Assert.True(LevelEdit.TryAxisAngle(q, out var a, out var d));
        Assert.Equal(axis, a);
        // The same turn (a half turn is +-180).
        Assert.Equal(LevelEdit.NormalizeDegrees(degrees), LevelEdit.NormalizeDegrees(d), 3);
        var exact = LevelEdit.ExactRotation(q);
        var numeric = Matrix4x4.CreateFromQuaternion(q);
        foreach (var p in new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, new Vector3(1, 2, 3) })
            Near(Vector3.Transform(p, numeric), Vector3.Transform(p, exact));
        // Its entries are 0 and +-1 exactly.
        foreach (var e in new[] { exact.M11, exact.M12, exact.M13, exact.M21, exact.M22, exact.M23, exact.M31, exact.M32, exact.M33 })
            Assert.Contains(e, new[] { -1f, 0f, 1f });
    }

    [Fact]
    public void ATiltIsWrittenAsEulerAnglesThatComposeBack()
    {
        var level = Level();
        var tower = level.Find("tower")!;
        var start = LevelObjectPose.Of(tower);
        var delta = Turn(tower.Position, Vector3.UnitX, 30f);
        var pose = LevelTransform.Apply(tower.Kind, start, delta);
        Assert.NotNull(pose.Rotation);
        var want = LevelFile.RotationMatrix(start.Yaw, start.Rotation) * Matrix4x4.CreateFromQuaternion(delta.Rotation);
        var got = LevelFile.RotationMatrix(pose.Yaw, pose.Rotation);
        foreach (var p in new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ })
            Near(Vector3.Transform(p, want), Vector3.Transform(p, got), 1e-4f);
    }

    [Fact]
    public void UniformScaleScalesAClipsSize()
    {
        var level = Level();
        var clip = level.Find("floor")!;
        var delta = View3DTransformDelta.None(clip.Position) with { Scale = new Vector3(2f) };
        var pose = LevelTransform.Apply(clip.Kind, LevelObjectPose.Of(clip), delta);
        Assert.Equal(new Vector3(40, 2, 40), pose.Size);
        Assert.Equal(clip.Position, pose.Position);
    }

    [Fact]
    public void AxisScaleGoesOntoTheNearestLocalAxis()
    {
        // A mesh turned 90 degrees: scaling world X scales its local Z.
        var obj = new LevelObject { Kind = LevelObjectKind.Mesh, Yaw = 90f };
        var delta = View3DTransformDelta.None(Vector3.Zero) with { Scale = new Vector3(2f, 1f, 1f) };
        var pose = LevelTransform.Apply(obj.Kind, LevelObjectPose.Of(obj), delta);
        Assert.Equal(new Vector3(1, 1, 2), pose.Scale);
    }

    [Fact]
    public void PositionsAreRoundedToATenthOfAMillimetre()
    {
        var obj = new LevelObject { Kind = LevelObjectKind.Mesh };
        var delta = View3DTransformDelta.None(Vector3.Zero) with { Translation = new Vector3(0.123456f, 0f, 1.000049f) };
        var pose = LevelTransform.Apply(obj.Kind, LevelObjectPose.Of(obj), delta);
        Assert.Equal(new Vector3(0.1235f, 0f, 1f), pose.Position);
    }

    // ---- snapping ----

    [Theory]
    [InlineData(0.3f, 0.2f, 0.5f, 0.3f)]      // anchor 0.2 + 0.3 = 0.5: on the grid already
    [InlineData(0.4f, 0.2f, 0.5f, 0.3f)]      // 0.6 -> 0.5: T' = 0.3
    [InlineData(1.1f, 0.2f, 0.5f, 1.3f)]      // 1.3 -> 1.5
    [InlineData(-0.4f, 0.2f, 0.5f, -0.2f)]    // -0.2 -> 0
    [InlineData(0.7f, 0f, 0.5f, 0.5f)]        // anchor on the grid: plain snapping
    public void TheSnapAnchorLandsOnTheGrid(float move, float anchor, float step, float expected)
    {
        var snapped = View3DTransformMath.SnapAbsolute(move, anchor, step);
        Assert.Equal(expected, snapped, 4);
        // T' = snap(anchor + T) - anchor: the anchor ends on a multiple of the step.
        var landed = anchor + snapped;
        Assert.Equal(0f, MathF.Abs(landed / step - MathF.Round(landed / step)), 4);
    }

    [Fact]
    public void ATargetSnapsByDefaultOnlyWhenItSaysSo()
    {
        IView3DTransformTarget target = new NoSnapTarget();
        Assert.False(target.Snap.ByDefault);
        Assert.Null(target.SnapAnchor);
    }

    private sealed class NoSnapTarget : IView3DTransformTarget
    {
        public void CollectTransformPoints(List<Vector3> points) { }
        public void PreviewTransform(in View3DTransformDelta delta) { }
        public void CommitTransform(in View3DTransformDelta delta) { }
        public void CancelTransform() { }
    }

    [Fact]
    public void PlacementSnapsAcrossAndKeepsAFloorsHeight()
    {
        Assert.Equal(new Vector3(1.5f, 0.37f, -2f), LevelTransform.SnapPlacement(new Vector3(1.4f, 0.37f, -2.2f), Vector3.UnitY, 0.5f));
        // On a wall the height snaps too.
        Assert.Equal(new Vector3(1.5f, 1f, -2f), LevelTransform.SnapPlacement(new Vector3(1.4f, 1.1f, -2.2f), Vector3.UnitX, 0.5f));
    }

    // ---- names ----

    [Theory]
    [InlineData("wall_5", "wall_6")]
    [InlineData("wall_n_05", "wall_n_05_2")]
    [InlineData("wall_n_1", "wall_n_1_2")]
    [InlineData("lamp_2", "lamp_3")]
    [InlineData("lamp_1", "lamp_1_2")]
    [InlineData("tower", "tower_2")]
    public void CopiesTakeTheNextFreeSuffix(string name, string expected)
    {
        var used = new HashSet<string> { name };
        Assert.Equal(expected, LevelEdit.UniqueName(name, used));
        Assert.Contains(expected, used);
    }

    [Fact]
    public void SuffixesSkipNamesInUse()
    {
        var used = new HashSet<string> { "wall", "wall_2", "wall_3", "wall_5" };
        Assert.Equal("wall_4", LevelEdit.UniqueName("wall", used));
        Assert.Equal("wall_6", LevelEdit.UniqueName("wall_5", used));
        Assert.Equal("wall_7", LevelEdit.UniqueName("wall_2", used));
    }

    // ---- duplicate and undo ----

    [Fact]
    public void DuplicatePutsCopiesAfterTheirSourcesAndAnUndoCopyRestores()
    {
        var level = Level();
        var before = level.Write();
        var snapshot = LevelEdit.Clone(level);          // what Undo.Record keeps
        var roots = new List<LevelObject> { level.Find("wall_n_05")!, level.Find("tower")! };
        var copies = LevelEdit.Duplicate(level, roots);
        Assert.Equal(["wall_n_05_2", "tower_2"], copies.Select(c => c.Name));
        var kit = level.Find("kit")!.Children!;
        Assert.Equal(["wall_n_05", "wall_n_05_2", "wall_n_06"], kit.Select(c => c.Name));
        Assert.Equal(level.Objects.IndexOf(level.Find("tower")!) + 1, level.Objects.IndexOf(copies[1]));
        Assert.Equal(level.Find("wall_n_05")!.Position, copies[0].Position);
        // The copies move on their own.
        copies[0].Position += new Vector3(4, 0, 0);
        Assert.Equal(new Vector3(4, 0, -10), level.Find("wall_n_05")!.Position);
        // Undo: the snapshot, unchanged by the edits.
        Assert.Equal(before, snapshot.Write());
        Assert.NotEqual(before, level.Write());
        var lines = level.Write().Split('\n');
        Assert.Contains(lines, l => l.Trim() == "mesh wall_n_05_2 asset=kit_wall { position 8 0 -10 }");
    }

    [Fact]
    public void RemoveGroupAndMove()
    {
        var level = Level();
        var lamp = level.Find("lamp")!;
        var marker = level.Find("spawn_1")!;
        var group = LevelEdit.Group(level, [lamp, marker]);
        Assert.Equal("group", group.Name);
        Assert.Equal([lamp, marker], group.Children!);
        Assert.Same(group, LevelEdit.ParentOf(level, lamp));
        Assert.True(LevelEdit.Move(level, [lamp], level.Objects, level.Find("kit")));
        Assert.Same(lamp, level.Objects[0]);
        // A group never goes into itself.
        Assert.False(LevelEdit.Move(level, [group], group.Children!, null));
        LevelEdit.Remove(level, [group]);
        Assert.Null(level.Find("spawn_1"));
        Assert.Equal(["lamp", "wall_n_05", "wall_n_06", "tower", "floor"], LevelEdit.Leaves(level.Objects).Select(o => o.Name));
    }

    // ---- copy and paste ----

    [Fact]
    public void PasteKeepsTheLayoutWithTheAnchorAtThePoint()
    {
        var level = Level();
        var text = LevelEdit.CopyText([level.Find("wall_n_05")!, level.Find("wall_n_06")!]);
        var anchor = LevelEdit.PasteAnchor(text, "wall_n_06");
        Assert.NotNull(anchor);
        Assert.Equal(new Vector3(8, 0, -10), anchor!.Position);
        var target = new Vector3(20, 0, 5);
        var roots = LevelEdit.Paste(level, text, level.Objects, target - anchor.Position, "wall_n_06", out var pasted);
        Assert.Equal(["wall_n_05_2", "wall_n_06_2"], roots.Select(r => r.Name));
        Assert.Same(roots[1], pasted);
        Assert.Equal(target, pasted!.Position);
        Assert.Equal(new Vector3(16, 0, 5), roots[0].Position);
        // In place: the same positions, new names again.
        var again = LevelEdit.Paste(level, text, level.Objects, Vector3.Zero, null, out _);
        Assert.Equal(["wall_n_05_3", "wall_n_06_3"], again.Select(r => r.Name));
        Assert.Equal(new Vector3(4, 0, -10), again[0].Position);
    }

    [Fact]
    public void PasteOfAGroupRenamesWhatItHolds()
    {
        var level = Level();
        var text = LevelEdit.CopyText([level.Find("kit")!]);
        var roots = LevelEdit.Paste(level, text, level.Objects, new Vector3(0, 0, 10), null, out _);
        Assert.Equal("kit_2", roots[0].Name);
        Assert.Equal(["wall_n_05_2", "wall_n_06_2"], roots[0].Children!.Select(c => c.Name));
        Assert.Equal(new Vector3(4, 0, 0), roots[0].Children![0].Position);
        Assert.Null(LevelEdit.PasteAnchor("not { level", null));
    }

    // ---- an inspector edit, written and read back ----

    [Fact]
    public void AnEditRoundTripsThroughTheText()
    {
        var level = Level();
        var lamp = level.Find("lamp")!;
        lamp.Color = new Vector3(1f, 0.5f, 0.25f);
        lamp.Radius = 7.5f;
        lamp.Intensity = 2f;
        var tower = level.Find("tower")!;
        tower.Props.Add(new KdlProperty("noshot", KdlValue.FromBool(true)));
        tower.Scale = new Vector3(2f);
        var marker = level.Find("spawn_1")!;
        marker.MarkerType = "cube";
        marker.Size = new Vector3(1f, 2f, 1f);
        var text = level.Write();
        var read = LevelFile.Parse(text, "test.level");
        Assert.Empty(read.Diagnostics);
        Assert.Equal(text, read.Write());
        var l = read.Find("lamp")!;
        Assert.Equal(new Vector3(1f, 0.5f, 0.25f), l.Color);
        Assert.Equal(7.5f, l.Radius);
        Assert.Equal(2f, l.Intensity);
        var t = read.Find("tower")!;
        Assert.Equal(new Vector3(2f), t.Scale);
        Assert.Contains(t.PropertyText(), p => p.Key == "noshot" && p.Value == "true");
        Assert.Equal("cube", read.Find("spawn_1")!.MarkerType);
        // Only the edited lines differ.
        var original = Level().Write().Split('\n');
        var edited = text.Split('\n');
        Assert.Equal(original.Length, edited.Length);
        Assert.Equal(3, original.Zip(edited).Count(p => p.First != p.Second));
    }

    // ---- picking ----

    [Fact]
    public void ClearanceClipsSurfacesSpanningTheVolumeAndRejectsEmptyCorners()
    {
        // All three vertices are outside. The face covers the middle.
        var min = -Vector3.One;
        var max = Vector3.One;
        Assert.True(LevelEdit.TriangleInBox(new(-4, 0, -4), new(4, 0, -4), new(0, 0, 4), min, max, out var hit));
        Near(hit, Vector3.Clamp(hit, min, max));
        Assert.Equal(0f, hit.Y);
        // Bounds overlap but the face crosses neither of the two positive sides.
        Assert.False(LevelEdit.TriangleInBox(new(0, 0, 3), new(3, 0, 0), new(3, 0, 3), min, max, out _));
        Assert.False(LevelEdit.TriangleInBox(new(-4, 2, -4), new(4, 2, -4), new(0, 2, 4), min, max, out _));
        // Contact with a single corner counts.
        Assert.True(LevelEdit.TriangleInBox(max, new(3, 1, 1), new(1, 3, 1), min, max, out hit));
        Near(max, hit);
    }

    [Fact]
    public void RayHitsTheNearestTriangle()
    {
        Vector3[] positions = [new(-1, 0, -1), new(1, 0, -1), new(0, 0, 1), new(-1, 2, -1), new(1, 2, -1), new(0, 2, 1)];
        uint[] indices = [0, 1, 2, 3, 4, 5];
        Assert.True(LevelEdit.RayTriangles(new Vector3(0, 5, 0), -Vector3.UnitY, positions, indices, out var distance, out var normal));
        Assert.Equal(3f, distance, 4);
        Near(Vector3.UnitY, normal);
        Assert.False(LevelEdit.RayTriangles(new Vector3(5, 5, 0), -Vector3.UnitY, positions, indices, out _, out _));
        Assert.True(LevelEdit.RayBox(new Vector3(0, 5, 0), -Vector3.UnitY, new Vector3(-1), new Vector3(1), out var enter));
        Assert.Equal(4f, enter, 4);
    }
}
