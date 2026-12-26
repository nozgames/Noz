using System.Numerics;
using MeshConvert.AutoRig;
using MeshConvert.Hands;
using MeshConvert.Rig;
using Xunit;

namespace MeshConvert.Tests;

// What goes through what (Score/ThroughScan.cs, Score/Held.cs) on the generated biped: a clip that holds
// still finds nothing; an arm swung into the chest is the body through the body, the clip's; a
// thigh kicked up through a worn tunic is skin through cloth; a stick held in the hand and
// reaching under the feet is a prop under the floor, and not while the game has it thrown. And the other hand
// through that stick (Score/HandThrough.cs).
public class ThroughScanTests(ScoreFixture figure, TunicFixture tunic) : IClassFixture<ScoreFixture>, IClassFixture<TunicFixture>
{
    private static ThroughReport Scan(string mesh, string? only = null) => ThroughScan.Run(ThroughScan.Scene.Load(mesh), only, 1);

    [Fact]
    public void AStillClipFindsNothing()
    {
        var mesh = figure.With("through_still", new() { ["still"] = new() { ["Spine"] = [(0, 0, 0, 0)] } });
        var report = Scan(mesh);
        Assert.DoesNotContain(report.Patches, p => p.Level != "pass");
    }

    [Fact]
    public void AnArmSwungIntoTheChestIsTheBodyThroughTheBody()
    {
        var mesh = figure.With("through_arm", new() { ["swing"] = new() { ["LeftArm"] = [(0, 0, 0, 0), (10, 0, 0, -90)] } });
        var report = Scan(mesh);
        var row = report.Patches.OrderByDescending(p => p.Score).First();
        Assert.Equal("body_through", row.Kind);
        Assert.Contains(row.Part, new[] { "forearm_l", "upperarm_l", "hand_l" });
        Assert.Equal("torso", row.Other);
        Assert.Equal("clip", row.Whose);
        Assert.Equal("fail", row.Level);
        Assert.NotEqual("swing:0", row.Where);
    }

    [Fact]
    public void AThighKickedUpThroughATunicIsSkinThroughCloth()
    {
        var rig = Rigged.Load(tunic.Body);
        var folder = Path.Combine(Path.GetDirectoryName(tunic.Body)!, "body");
        Directory.CreateDirectory(folder);
        var leg = rig.Bones[rig.Need("LeftUpLeg")].Name;
        File.WriteAllText(Path.Combine(folder, "kick.anim"), $"version 1\nanim fps=24 end=10\nbone \"{leg}\" {{\n    r 0 0 0 0\n    r 10 -100 0 0\n}}\n");
        File.WriteAllText(Path.Combine(folder, "stand.anim"), $"version 1\nanim fps=24 end=10\nbone \"{leg}\" {{\n    r 0 0 0 0\n}}\n");
        var text = File.ReadAllText(tunic.Body).Replace("\r\n", "\n");
        File.WriteAllText(tunic.Body, RigMath.SetClip(RigMath.SetClip(text, "kick", "body/kick.anim"), "stand", "body/stand.anim"));
        Assert.Equal(0, Program.Main(["garment", "kit", tunic.Kit, tunic.Body, tunic.Item]));

        var kick = Scan(tunic.Kit, "kick");
        Assert.Equal(1, kick.Items);
        Assert.Contains(kick.Patches, p => p.Kind == "skin_through" && p.Part == "thigh_l" && p.Other == "tunic" && p.Where.StartsWith("kick:", StringComparison.Ordinal));
        var stand = Scan(tunic.Kit, "stand");
        Assert.DoesNotContain(stand.Patches, p => p.Kind is "skin_through" or "sunk" or "cloth_through");
    }

    // A character in one mesh wears no items: without --cloth its tunic is body, and a thigh through it a crease or nothing.
    [Fact]
    public void ClothInTheBodysOwnMeshIsFoundByItsPaletteRow()
    {
        AThighKickedUpThroughATunicIsSkinThroughCloth();
        var kit = ThroughScan.Scene.Load(tunic.Kit);
        var row = kit.Items[0].File.FaceGradients[0];
        Assert.DoesNotContain(row, kit.Body.File.FaceGradients);
        ThroughScan.Scene One(params string[] cloth) => new() { Rig = kit.Rig, Body = kit.Rig, BodyVertices = kit.Rig.File.Vertices.Count, Cloth = cloth };

        var told = ThroughScan.Run(One(row), "kick", 1);
        Assert.Equal(1, told.Items);
        Assert.True(told.Found["skin_through"] > 0);
        Assert.Contains(told.Patches, p => p.Other == "clothes" || p.Also.Any(a => a.StartsWith("skin_through thigh_l", StringComparison.Ordinal)));
        Assert.Equal(0, ThroughScan.Run(One(), "kick", 1).Found["skin_through"]);
        Assert.Throws<ArgumentException>(() => ThroughScan.Run(One("no_such_row"), "kick", 1));
    }

    // The figure holding a stick 1.4 m long in its left hand, pointing down past its feet. under: so long that it ends that far under the floor.
    private string WithStick(string name, bool released, float? under = null)
    {
        var mesh = figure.With(name, new() { ["hold"] = new() { ["LeftForeArm"] = [(0, 0, 0, 0), (10, 0, 0, 0)] } });
        var rig = Rigged.Load(mesh);
        var hand = rig.Bones[rig.Need("LeftHand")];
        var at = hand.Model.Translation;
        var folder = Path.GetDirectoryName(mesh)!;
        var vertices = new List<Vector3>();
        var length = under is { } deep ? at.Y - rig.Mesh.P.Min(p => p.Y) + deep : 1.4f;
        // Straight down in the world at rest, written in the hand's own frame.
        Matrix4x4.Invert(hand.Model, out var toHand);
        for (var k = 0; k < 8; k++)
            vertices.Add(Vector3.TransformNormal(new Vector3((k & 1) == 0 ? -0.02f : 0.02f, (k & 2) == 0 ? -length : 0f, (k & 4) == 0 ? -0.02f : 0.02f), toHand));
        int[][] faces = [[0, 2, 3, 1], [4, 5, 7, 6], [0, 1, 5, 4], [2, 6, 7, 3], [0, 4, 6, 2], [1, 3, 7, 5]];
        File.WriteAllText(Path.Combine(folder, "stick.mesh"), RigBench.StaticText(vertices, faces));
        var text = File.ReadAllText(mesh).Replace("\r\n", "\n").TrimEnd('\n');
        File.WriteAllText(mesh, text + FormattableString.Invariant($"\nprops {{\n    prop stick \"stick.mesh\" bone=\"{hand.Name}\" {{ position 0 0 0 }}\n}}\n"));
        if (released)
        {
            var anim = Path.Combine(folder, name, "hold.anim");
            var lines = File.ReadAllText(anim).Replace("\r\n", "\n").Split('\n').ToList();
            lines.Insert(2, "markers {\n    marker release 0\n}");
            File.WriteAllText(anim, string.Join('\n', lines));
        }
        Assert.True(at.Y < 1.3f, $"the hand at {at.Y}");
        return mesh;
    }

    [Fact]
    public void AStickHeldUnderTheFeetIsUnderTheFloorAndNotWhileThrown()
    {
        var held = Scan(WithStick("through_stick", released: false));
        Assert.Equal(1, held.Props);
        var row = Assert.Single(held.Patches, p => p.Kind == "prop_floor");
        Assert.Equal("stick", row.Part);
        Assert.Equal("clip", row.Whose);

        // It throws the stick (`throws` in art.cfg).
        var thrown = Scan(WithStick("through_thrown", released: true));
        Assert.DoesNotContain(thrown.Patches, p => p.Kind == "prop_floor" || p.Part == "stick");
    }

    // Two triangles a side, as long as it is: their middles are far above the floor.
    [Fact]
    public void OnlyTheEndOfALongStickUnderTheFloorIsToldAndNoMoreThanThat()
    {
        var row = Assert.Single(Scan(WithStick("through_tip", released: false, under: 0.15f)).Patches, p => p.Kind == "prop_floor");
        Assert.InRange(row.Depth, 0.1f, 0.15f);
        // Four sides 4 cm wide and the end: not the whole stick's.
        Assert.InRange(row.AreaCm2, 150f, 4 * 4 * 21f + 16f);
        Assert.DoesNotContain(Scan(WithStick("through_above", released: false, under: -0.02f)).Patches, p => p.Kind == "prop_floor");
    }

    [Fact]
    public void AStickCutIntoShortFacesIsClosedStillAndTheSameStick()
    {
        var scene = ThroughScan.Scene.Load(WithStick("through_cut", released: false));
        var (prop, mesh) = (scene.Props.Single(), scene.Rig.Mesh);
        Vector3 At(int v) => mesh.P[mesh.Weld[v + prop.Start]];
        var edges = prop.Faces.SelectMany(f => f.Select((v, k) => (A: mesh.Weld[v + prop.Start], B: mesh.Weld[f[(k + 1) % f.Length] + prop.Start]))).ToArray();
        Assert.All(edges, e => Assert.True(Vector3.Distance(mesh.P[e.A], mesh.P[e.B]) <= ThroughLimits.PropStep + 1e-5f));
        Assert.Equal(edges.Length, edges.Distinct().Count());
        Assert.All(edges, e => Assert.Contains((e.B, e.A), edges));
        var area = prop.Faces.Sum(f => Enumerable.Range(1, f.Length - 2).Sum(k => Vector3.Cross(At(f[k]) - At(f[0]), At(f[k + 1]) - At(f[0])).Length() * 0.5f));
        Assert.Equal(4 * 0.04f * 1.4f + 2 * 0.04f * 0.04f, area, 3);
    }

    [Theory]
    [InlineData(17, false)]
    [InlineData(18, true)]
    [InlineData(30, true)]
    public void AThrownPropIsOutOfTheHandFromItsReleaseToItsGrab(int frame, bool away)
    {
        Assert.Equal(away, Held.Away([("lock", 13), ("release", 18)], frame));
        Assert.Equal(frame < 7, Held.Away([("grab", 7)], frame));
        Assert.False(Held.Away([("hit", 10)], frame));
    }

    // The right hand beside the stick in the left one, `along` its own way from the wrist (metres), the stick going from
    // `from` to `to` on its palm's side (under 0 it is behind the hand) in four frames.
    [Theory]
    [InlineData(0.05f, 0.15f, 0.034f, false, false)]        // it comes into the palm and lies there
    [InlineData(0.05f, -0.15f, 0.15f, true, false)]         // through the hand from behind
    [InlineData(0.05f, 0.15f, -0.15f, true, false)]         // ... and out behind it
    [InlineData(0.05f, -0.15f, -0.06f, false, false)]       // beside its back
    [InlineData(-0.12f, 0.15f, -0.15f, false, true)]        // through the forearm
    public void AHandGoesThroughWhatTheOtherHoldsAndAGripDoesNot(float along, float from, float to, bool hand, bool arm)
    {
        var scene = ThroughScan.Scene.Load(WithStick(FormattableString.Invariant($"hand_through_{along}_{from}_{to}"), released: false));
        var rig = scene.Rig;
        var other = HandRig.Find(rig.Bones).Hands.Single(h => h.Side == "right");
        var stick = rig.Bones[scene.Props.Single().Joint].Model.Translation - 0.7f * Vector3.UnitY;
        Vector3 Out(Vector3 v) => new(Vector3.Dot(v, other.Along), Vector3.Dot(v, other.Radial), Vector3.Dot(v, other.Volar));
        var frames = Enumerable.Range(0, 5).Select(f =>
        {
            var world = rig.Bones.Select(b => b.Model).ToArray();
            var wrist = stick - new Vector3(along, 0, from + (to - from) * f / 4);
            Vector3 x = Out(Vector3.UnitX), y = Out(Vector3.UnitY), z = Out(Vector3.UnitZ);
            world[other.Bone] = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, wrist.X, wrist.Y, wrist.Z, 1);
            world[rig.Bones[other.Bone].ParentIndex] = Matrix4x4.CreateTranslation(wrist - 0.25f * Vector3.UnitX);
            return world;
        }).ToArray();
        var found = HandThrough.Of(scene, new ClipPlayback { Rig = rig, World = frames }, "hold");
        Assert.All(found, x => Assert.Equal(("right", "stick"), (x.Side, x.Prop)));
        Assert.Equal(hand, found.Exists(x => !x.Arm));
        Assert.Equal(arm, found.Exists(x => x.Arm));
        // Between the frames as well: it is through the middle at the second one.
        if (hand || arm) Assert.InRange(found[0].From, 1.01f, 2f);
    }
}
