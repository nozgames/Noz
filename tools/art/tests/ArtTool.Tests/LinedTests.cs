//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  weights from= for a garment with a lining: the outside as the body, the lining as its outside, in one step.
//

using System.Numerics;
using NoZ.Art;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace ArtTool.Tests;

public sealed class LinedTests(TestGame game) : IClassFixture<TestGame>
{
    private MeshFile Sleeve(string name, string options, out string said)
    {
        game.Write($"assets/{name}.mesh", RigTests.Tubes(clips: ""));
        game.Write("assets/lined_from.mesh", RigTests.Tubes(clips: ""));
        // All of it on one bone first, as a new cloth may hang.
        var answer = game.Call("edit", name, "picture=0", "do=cloth bone:LeftArm,LeftForeArm off=0.012 edge=0.008 to=sleeve gradient=red lining=red/0.2",
            "do=weights part:sleeve to=LeftArm", $"do=weights part:sleeve from=lined_from like=bone:LeftArm,LeftForeArm {options}".TrimEnd());
        Assert.False(answer.Failed, answer.Text);
        said = answer.Text;
        return game.Studio.Model(name, game.Root).Source;
    }

    [Fact]
    public void The_lining_hangs_as_its_outside_does()
    {
        var mesh = Sleeve("lined_a", "", out var said);
        Assert.Contains("of its lining as its outside is there (lining=off: as lined_from too)", said);
        MeshFace[] sleeve = [.. mesh.Groups.Where(g => g.Part == "sleeve").SelectMany(g => g.Faces)];
        int[] Of(bool lining) => [.. sleeve.Where(f => (f.Plane == "sleeve_lining") == lining).SelectMany(f => f.Vertices).Distinct()];
        var (inside, outside) = (Of(true), Of(false));
        Assert.NotEmpty(inside);
        foreach (var v in inside)
        {
            var o = outside.MinBy(o => Vector3.DistanceSquared(mesh.Vertices[o], mesh.Vertices[v]));
            float On(int at) => mesh.WeightsOf(at)!.Where(w => w.Bone.EndsWith("LeftForeArm", StringComparison.Ordinal)).Sum(w => w.Weight);
            Assert.InRange(On(v) - On(o), -0.12f, 0.12f);
        }
        // And bends at the elbow, both of them.
        Assert.Contains(inside, v => mesh.WeightsOf(v)!.Any(w => w.Bone.EndsWith("LeftForeArm", StringComparison.Ordinal) && w.Weight > 0.5f));
    }

    [Fact]
    public void A_step_that_takes_neighbours_apart_is_known_by_its_copy()
    {
        game.Write("assets/apart.mesh", RigTests.Tubes(clips: ""));
        var model = game.Studio.Model("apart", game.Root);
        Assert.True(Tried.Tears(Tried.Made(game.Studio, model, "edit apart do=\"weights bone:LeftArm like=bone:LeftHand limb=off\"")!));
        Assert.False(Tried.Tears(Tried.Made(game.Studio, model, "edit apart do=\"weights bone:LeftArm smooth=2\"")!));
    }

    [Fact]
    public void Whether_the_other_side_is_the_same_is_known_by_places_and_weights()
    {
        game.Write("assets/both.mesh", RigTests.Tubes(clips: ""));
        int[] Of(MeshFile mesh) => [.. Enumerable.Range(0, mesh.Vertices.Count).Where(v => mesh.Vertices[v].X > 0.15f)];
        var mesh = game.Studio.Model("both", game.Root).Source;
        Assert.True(BothSides.Are(mesh, Of(mesh)));
        Assert.False(game.Call("edit", "both", "picture=0", "do=weights points x>0.15 to=Hips").Failed);
        mesh = game.Studio.Model("both", game.Root).Source;
        Assert.False(BothSides.Are(mesh, Of(mesh)));
    }

    [Fact]
    public void It_can_be_left_to_the_body_as_well()
    {
        Sleeve("lined_b", "lining=off", out var said);
        Assert.DoesNotContain("of its lining", said);
        Assert.Contains("lining=off goes with from=", game.Call("edit", "lined_b", "picture=0", "do=weights part:sleeve to=LeftArm lining=off").Text);
    }
}
