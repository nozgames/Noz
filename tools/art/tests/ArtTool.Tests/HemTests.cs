//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  hem: a sleeve longer, shorter, wider and even as one shape, on arms that are tubes with a cloth over them.
//

using System.Numerics;
using NoZ.Art;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace ArtTool.Tests;

public sealed class HemTests(TestGame game) : IClassFixture<TestGame>
{
    private static int _next;

    private const string Cloth = "do=cloth bone:LeftArm,RightArm not:bone:LeftForeArm,RightForeArm off=0.03 edge=0.008 to=sleeve gradient=red part=shirt";

    private string Sleeved()
    {
        var name = $"hem_{_next++}";
        game.Write($"assets/{name}.mesh", RigTests.Tubes(clips: ""));
        var answer = game.Call("edit", name, "picture=0", Cloth);
        Assert.False(answer.Failed, answer.Text);
        return name;
    }

    private MeshFile Of(string name) => game.Studio.Model(name, game.Root).Source;

    // Vertices of the shirt on one side, the farthest down the arm first.
    private static (int V, float Along, float Off)[] Arm(MeshFile mesh, int side)
    {
        var shoulder = MotionTests.Bones.First(b => b.Name == (side > 0 ? "LeftArm" : "RightArm")).Head;
        var way = Vector3.Normalize(MotionTests.Bones.First(b => b.Name == (side > 0 ? "LeftForeArm" : "RightForeArm")).Head - shoulder);
        return [.. mesh.Groups.Where(g => g.Part == "shirt").SelectMany(g => g.Faces).SelectMany(f => f.Vertices).Distinct().Where(v => mesh.Vertices[v].X * side > 0f)
            .Select(v => (v, Vector3.Dot(mesh.Vertices[v] - shoulder, way), Vector3.Cross(mesh.Vertices[v] - shoulder, way).Length())).OrderByDescending(v => v.Item2)];
    }

    [Fact]
    public void A_sleeve_goes_longer_and_wider_with_its_lining_on_both_sides()
    {
        var name = Sleeved();
        var before = Of(name);
        var answer = game.Call("edit", name, "picture=0", "do=hem part:shirt longer=8 wider=2 both=on");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("both sides alike", answer.Text);
        Assert.DoesNotContain("without a twin", answer.Text);
        var after = Of(name);
        Assert.Equal((before.Vertices.Count, before.FaceCount), (after.Vertices.Count, after.FaceCount));
        foreach (var side in new[] { 1, -1 })
        {
            var (was, now) = (Arm(before, side), Arm(after, side));
            Assert.InRange(now[0].Along - was[0].Along, 0.075f, 0.085f);
            Assert.InRange(now.Take(8).Max(v => v.Off) - was.Take(8).Max(v => v.Off), 0.015f, 0.05f);
            // Where it closes round the shoulder nothing goes.
            Assert.Equal(was[^1].Along, now[^1].Along, 3);
            // Every place of the hem went alike, the lining too.
            var end = was.Where(v => v.Along > was[0].Along - 0.002f).Select(v => v.V).ToHashSet();
            Assert.All(now.Where(v => end.Contains(v.V)), v => Assert.InRange(v.Along - now[0].Along, -0.004f, 0.001f));
        }
        // What isn't its own stays.
        var shirt = before.Groups.Where(g => g.Part == "shirt").SelectMany(g => g.Faces).SelectMany(f => f.Vertices).ToHashSet();
        Assert.All(Enumerable.Range(0, before.Vertices.Count).Where(v => !shirt.Contains(v)), v => Assert.Equal(before.Vertices[v], after.Vertices[v]));
    }

    [Fact]
    public void Over_the_elbow_its_hem_hangs_on_the_forearm_all_round_alike()
    {
        var name = Sleeved();
        Assert.False(game.Call("edit", name, "picture=0", "do=hem part:shirt longer=12 both=on").Failed);
        var mesh = Of(name);
        var arm = Arm(mesh, 1);
        var shares = arm.Where(v => v.Along > arm[0].Along - 0.002f).Select(v => mesh.WeightsOf(v.V)!.Where(w => w.Bone == "LeftForeArm").Sum(w => w.Weight)).ToArray();
        Assert.All(shares, s => Assert.InRange(s, 0.4f, 1f));
        Assert.InRange(shares.Max() - shares.Min(), 0f, 0.08f);
    }

    [Fact]
    public void Shorter_goes_back_up()
    {
        var name = Sleeved();
        var before = Arm(Of(name), 1);
        Assert.False(game.Call("edit", name, "picture=0", "do=hem part:shirt longer=-5 both=on").Failed);
        Assert.InRange(before[0].Along - Arm(Of(name), 1)[0].Along, 0.045f, 0.055f);
    }

    [Fact]
    public void What_it_cannot_do_it_says()
    {
        var name = Sleeved();
        Assert.Contains("longer= or wider=", game.Call("edit", name, "picture=0", "do=hem part:shirt").Text);
        Assert.Contains("at most can go", game.Call("edit", name, "picture=0", "do=hem part:shirt longer=-60 both=on").Text);
        // The outside has no plane where the skin has none: its lining alone is told what to name.
        Assert.Contains("part:shirt layer:outer", game.Call("edit", name, "picture=0", "do=hem plane:sleeve_lining longer=3 both=on").Text);
        // Skin painted as a sleeve ends nowhere.
        Assert.Contains("goes on in the same skin", game.Call("edit", name, "picture=0", "do=hem bone:LeftArm not:part:shirt not:bone:LeftForeArm longer=3").Text);
    }
}
