//
//  Weights copied from a rigged reference (AutoRig/WeightCopy.cs, `rig weight <mesh> copy`): the
//  generated biped as the reference, itself and a smaller one with its arms held higher as the
//  target. Both carry the solver's weights, so what a copy differs by is the mapping's own error.
//

using System.Numerics;
using MeshConvert.AutoRig;
using Xunit;

namespace MeshConvert.Tests;

public class WeightCopyTests(BipedFixture biped) : IClassFixture<BipedFixture>
{
    // A biped of another build, rigged by the solver.
    private static Rigged Other(string name, float height, float armsDown)
    {
        var source = TestPaths.Scratch(name + "_static.mesh");
        var mesh = Path.Combine(Path.GetDirectoryName(source)!, name + ".mesh");
        File.WriteAllText(source, BipedGen.Make(new BipedOptions { Height = height, ArmsDown = armsDown }).MeshText());
        AutoRigger.Run(new RigOptions { In = source, Out = mesh });
        return Rigged.Load(mesh);
    }

    private static WeightDiff Against(Rigged rig, CopyField field)
    {
        var own = WeightDiff.Dense(rig);
        return WeightDiff.Compare(rig.Mesh, rig.Short, v => field.Share[v] >= 0.5f ? own[v] : null, v => field.W[v]);
    }

    [Fact]
    public void Diff_OfWeightsWithThemselves_IsNothing()
    {
        var own = WeightDiff.Dense(biped.Rig);
        var diff = WeightDiff.Compare(biped.Rig.Mesh, biped.Rig.Short, v => own[v], v => own[v]);
        Assert.Equal(biped.Rig.Mesh.P.Length, diff.Compared);
        Assert.Equal(0, diff.Max);
        Assert.Equal(1, diff.SameStrongest);
    }

    [Fact]
    public void Copy_OntoItself_GivesItsOwnWeights()
    {
        var rig = biped.Rig;
        var field = WeightCopy.Transfer(rig, rig.Mesh, CopyBones.Of(rig), rig.Cx, "both", WeightDiff.Dense(rig));
        Assert.Empty(field.Unmet);
        Assert.Empty(field.Lost);
        Assert.All(field.Residual, r => Assert.True(r < 1e-3f, $"a vertex {r} m off its own surface"));
        Assert.All(field.Share, s => Assert.True(s > 0.99f));
        var diff = Against(rig, field);
        Assert.Equal(rig.Mesh.P.Length, diff.Compared);
        Assert.True(diff.Mean < 0.005f, diff.Line("itself"));
        Assert.True(diff.Max < 0.05f, diff.Line("itself"));
    }

    [Fact]
    public void Copy_OntoAnotherBuild_IsNearWhatTheSolverGivesIt()
    {
        // Smaller, and the arms 20 degrees higher: nothing lies where the reference has it.
        var target = Other("copy_small", 1.2f, 25);
        var field = WeightCopy.Transfer(biped.Rig, target.Mesh, CopyBones.Of(target), target.Cx, "both", WeightDiff.Dense(target));
        Assert.Empty(field.Unmet);
        Assert.True(field.Share.Count(s => s >= 0.5f) > 0.97f * target.Mesh.P.Length, $"{field.Share.Count(s => s >= 0.5f)} of {target.Mesh.P.Length} vertices copied");
        var diff = Against(target, field);
        Assert.True(diff.Mean < 0.05f, diff.Line("another build"));
        Assert.True(diff.SameStrongest > 0.93f, diff.Line("another build"));
        // No bone is off by much on average: an arm's weights have followed the arm.
        Assert.All(diff.Bones, b => Assert.True(b.Mean < 0.12f, $"{b.Name}: mean {b.Mean:0.000}, worst {b.Max:0.00} at {b.At}"));
    }

    [Fact]
    public void Reach_FindsTheClothsBones_BesideABodyOfAnotherBuild()
    {
        // Smaller, the arms higher, and 3 cm off the skin; nothing is known of its own weights.
        var target = Other("reach_small", 1.2f, 25);
        var mesh = target.Mesh;
        var cloth = RigMesh.Build([.. mesh.P.Select((p, v) => p + mesh.Normal[v] * 0.03f)], mesh.Faces, 1e-9f);
        Assert.Equal(mesh.P.Length, cloth.P.Length);
        var own = WeightDiff.Dense(target);
        // Fingers so far off are no fingers any more.
        var taken = own.Select((w, v) => !WeightCopy.IsHand(ClipNames.Canonical(target.Short[target.Dominant(v)]))).ToArray();
        var field = WeightReach.Find(biped.Rig, cloth, CopyBones.Of(target), target.Cx, taken);
        var diff = WeightDiff.Compare(mesh, target.Short, v => taken[v] ? own[v] : null, v => field.W[v]);
        Assert.Equal(taken.Count(t => t), diff.Compared);
        Assert.True(diff.SameStrongest > 0.85f && diff.Mean < 0.12f, diff.Line("beside another build"));
    }

    [Fact]
    public void Copy_Left_GivesBothSidesTheReferencesLeft()
    {
        var rig = biped.Rig;
        var field = WeightCopy.Transfer(rig, rig.Mesh, CopyBones.Of(rig), rig.Cx, "left", WeightDiff.Dense(rig));
        int arm = rig.Need("LeftArm"), other = rig.Need("RightArm");
        var twin = rig.Mesh.Mirror(rig.Cx, rig.Mesh.MirrorTolerance);
        Assert.NotNull(twin);
        var twins = 0;
        for (var v = 0; v < rig.Mesh.P.Length; v++)
        {
            if (twin[v] < 0 || rig.Mesh.P[v].X < rig.Cx + 0.05f) continue;
            Assert.Equal(field.W[v][arm], field.W[twin[v]][other], 2);
            twins++;
        }
        Assert.True(twins > 100);
    }

    [Fact]
    public void Recipe_CopyLine_RoundTrips()
    {
        var text = "recipe template=human\nweights {\n" +
                   "    copy from=\"assets/character/guard.mesh\" only=\"LeftShoulder LeftArm\" blend=0.5 side=left smooth=2 feather=3 { sphere 0.2 1.4 0 0.15; above Spine2 }\n" +
                   "    copy from=\"other.mesh\" blend=1 side=both smooth=1 feather=2\n}\n";
        var recipe = Recipe.Parse(text, "");
        Assert.Equal(2, recipe.Copies.Count);
        var rule = recipe.Copies[0];
        Assert.Equal("assets/character/guard.mesh", rule.From);
        Assert.Equal(["LeftShoulder", "LeftArm"], rule.Only);
        Assert.Equal(0.5f, rule.Blend);
        Assert.Equal("left", rule.Side);
        Assert.Equal(2, rule.Smooth);
        Assert.Equal(3, rule.Feather);
        Assert.Equal(2, rule.Where.Count);
        var again = Recipe.Parse(recipe.Write(), "");
        Assert.Equal(recipe.Write(), again.Write());
        Assert.Equal(2, again.Copies.Count);
        Assert.ThrowsAny<Exception>(() => Recipe.Parse("recipe template=human\nweights {\n    copy blend=1\n}\n", ""));
    }

    [Fact]
    public void Rig_WithACopyLine_RepeatsAndLeavesTheRestToTheSolver()
    {
        var reference = Other("copy_reference", 1.2f, 25);
        var mesh = biped.Copy("copy_arm");
        var recipePath = AutoRigger.RecipePathFor(mesh);
        var recipe = Recipe.Read(recipePath);
        recipe.Copies.Add(new CopyRule { From = reference.Path, Only = ["LeftArm", "RightArm"] });
        File.WriteAllText(recipePath, recipe.Write());
        var log = new List<string>();
        AutoRigger.Run(new RigOptions { In = mesh, Out = mesh, Log = log.Add });
        Assert.Contains(log, line => line.StartsWith("copy from copy_reference.mesh", StringComparison.Ordinal));
        var first = File.ReadAllText(mesh);
        AutoRigger.Run(new RigOptions { In = mesh, Out = mesh });
        Assert.Equal(first, File.ReadAllText(mesh));
        Assert.Single(Recipe.Read(recipePath).Copies);

        // The arms changed; a leg, which the listed bones do not reach, is the solver's to the last digit.
        var copied = Rigged.Load(mesh);
        var solved = biped.Rig;
        int changed = 0, legs = 0;
        for (var v = 0; v < solved.W.Length; v++)
        {
            var part = PoseTest.Segment(solved, solved.Dominant(v));
            if (part.StartsWith("calf", StringComparison.Ordinal) || part.StartsWith("foot", StringComparison.Ordinal))
            {
                Assert.Equal(solved.W[v], copied.W[v]);
                legs++;
            }
            else if (part.StartsWith("upperarm", StringComparison.Ordinal) && !solved.W[v].SequenceEqual(copied.W[v])) changed++;
        }
        Assert.True(legs > 100);
        Assert.True(changed > 20, $"{changed} upper arm vertices changed");
    }
}
