//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  band along=: a strap flat on a body along a path, on a trunk that is a tube; and a tube's one value for all of its places.
//

using System.Numerics;
using NoZ.Art;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace ArtTool.Tests;

public sealed class StrapTests(TestGame game) : IClassFixture<TestGame>
{
    private string Body(string name)
    {
        game.Write($"assets/{name}.mesh", RigTests.Tubes(clips: ""));
        return name;
    }

    // Beside the front of its trunk, wherever that lies.
    private static string Along(MeshFile body, float x = 0f)
    {
        var front = body.Vertices.Where(v => MathF.Abs(v.X) < 0.1f && v.Y is > 1.05f and < 1.35f).Max(v => v.Z);
        return FormattableString.Invariant($"along={x},1.05,{front + 0.01f}:{x + 0.01f},1.2,{front}:{x},1.35,{front + 0.01f}");
    }

    private Answer Do(string mesh, params string[] steps) => game.Call("edit", [mesh, "picture=0", .. steps.Select(s => "do=" + s)]);
    private MeshFile Of(string name) => game.Studio.Model(name, game.Root).Source;
    private static int[] On(MeshFile mesh, string part) => [.. mesh.Groups.Where(g => g.Part == part).SelectMany(g => g.Faces).SelectMany(f => f.Vertices).Distinct()];

    [Fact]
    public void It_lies_on_the_surface_at_its_height_and_hangs_as_what_is_under_it()
    {
        var name = Body("strap_a");
        var before = Of(name);
        var answer = Do(name, $"band {Along(before)} wide=0.03 off=0.01 to=strap gradient=red part=strap");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("on the surface", answer.Text);
        var mesh = Of(name);
        MeshFace[] skin = [.. before.Faces];
        var its = On(mesh, "strap");
        Assert.NotEmpty(its);
        foreach (var v in its)
        {
            // Its inner corners in the skin, its outer ones a centimetre off it, and a little more where the trunk is round.
            var near = Choice.Nearest(before, skin, mesh.Vertices[v]);
            Assert.InRange(near.Distance, 0f, 0.02f);
            var bones = skin[near.Face].Vertices.SelectMany(c => before.WeightsOf(c)!).Select(w => w.Bone).ToHashSet();
            Assert.Contains(mesh.WeightsOf(v)!, w => bones.Contains(w.Bone));
        }
        Assert.Contains(its, v => Choice.Nearest(before, skin, mesh.Vertices[v]).Distance > 0.008f);
        Assert.All(mesh.Groups.Where(g => g.Part == "strap").SelectMany(g => g.Faces), f => Assert.StartsWith("strap_", f.Plane));
    }

    [Fact]
    public void Both_sides_are_mirror_images()
    {
        var name = Body("strap_b");
        var answer = Do(name, $"band {Along(Of(name), 0.03f)} wide=0.02 to=strap gradient=red part=strap both=on");
        Assert.False(answer.Failed, answer.Text);
        var mesh = Of(name);
        var places = On(mesh, "strap").Select(v => mesh.Vertices[v]).ToArray();
        Assert.All(places, p => Assert.Contains(places, o => Vector3.Distance(o, p with { X = -p.X }) < 2e-4f));
    }

    [Fact]
    public void What_is_wrong_is_said_with_what_would_be_right()
    {
        var name = Body("strap_c");
        Assert.Contains("cm off the surface", Do(name, "band along=0,1.2,0.6:0,1.3,0.6 wide=0.03 to=strap gradient=red").Text);
        Assert.Contains("not both", Do(name, "band LeftForeArm@0.5 along=0,1.2,0.1:0,1.3,0.1 wide=0.03 to=strap gradient=red").Text);
        Assert.Contains("go with along=", Do(name, "band LeftForeArm@0.5 wide=0.03 ends=open to=strap gradient=red").Text);
    }

    [Fact]
    public void One_value_of_rows_is_for_every_place()
    {
        string[] names = [Body("strap_d"), Body("strap_e")];
        Assert.False(Do(names[0], "tube along=0,1,0.3:0,1.2,0.35:0,1.4,0.3 rows=0.03x0.02 sides=4 to=pipe gradient=red").Failed);
        Assert.False(Do(names[1], "tube along=0,1,0.3:0,1.2,0.35:0,1.4,0.3 rows=0.03x0.02,0.03x0.02,0.03x0.02 sides=4 to=pipe gradient=red").Failed);
        Assert.Equal(Of(names[1]).Vertices, Of(names[0]).Vertices);
        Assert.Contains("for all of them", Do(names[0], "tube along=0,1,0.3:0,1.4,0.3 rows=0.5:0.03 to=pipe2 gradient=red").Text);
    }
}
