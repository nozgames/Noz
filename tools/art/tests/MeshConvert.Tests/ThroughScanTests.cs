using System.Numerics;
using MeshConvert.AutoRig;
using MeshConvert.Rig;
using Xunit;

namespace MeshConvert.Tests;

// What goes through what (Score/ThroughScan.cs, Score/Held.cs) on the generated biped: a clip that holds
// still finds nothing; an arm swung into the chest is the body through the body, the clip's; a
// thigh kicked up through a worn tunic is skin through cloth; a stick held in the hand and
// reaching under the feet is a prop under the floor, and not while the game has it thrown.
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

    // The figure holding a stick 1.4 m long in its left hand, pointing down past its feet.
    private string WithStick(string name, bool released)
    {
        var mesh = figure.With(name, new() { ["hold"] = new() { ["LeftForeArm"] = [(0, 0, 0, 0), (10, 0, 0, 0)] } });
        var rig = Rigged.Load(mesh);
        var hand = rig.Bones[rig.Need("LeftHand")];
        var at = hand.Model.Translation;
        var folder = Path.GetDirectoryName(mesh)!;
        var vertices = new List<Vector3>();
        // Straight down in the world at rest, written in the hand's own frame.
        Matrix4x4.Invert(hand.Model, out var toHand);
        for (var k = 0; k < 8; k++)
            vertices.Add(Vector3.TransformNormal(new Vector3((k & 1) == 0 ? -0.02f : 0.02f, (k & 2) == 0 ? -1.4f : 0f, (k & 4) == 0 ? -0.02f : 0.02f), toHand));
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
}
