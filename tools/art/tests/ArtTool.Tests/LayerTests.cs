//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  layer:, weights even=, move by=<one number> soft=, undo= with try=, the test poses by name, and what an empty selection says.
//

using System.Numerics;
using NoZ.Art;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace ArtTool.Tests;

public sealed class LayerTests(TestGame game) : IClassFixture<TestGame>
{
    private static int _next;

    private string Body(params string[] steps)
    {
        var name = $"layer_{_next++}";
        game.Write($"assets/{name}.mesh", RigTests.Tubes(clips: ""));
        if (steps.Length > 0 && Do(name, steps) is var answer) Assert.False(answer.Failed, answer.Text);
        return name;
    }

    private Answer Do(string mesh, params string[] steps) => game.Call("edit", [mesh, "picture=0", .. steps.Select(s => s.Contains("undo=") || s.StartsWith("try=", StringComparison.Ordinal) ? s : "do=" + s)]);
    private MeshFile Of(string name) => game.Studio.Model(name, game.Root).Source;

    [Fact]
    public void A_cloth_its_lining_and_the_skin_under_it_are_named_apart()
    {
        var name = Body("cloth bone:LeftArm not:bone:LeftForeArm off=0.03 edge=0.008 to=sleeve gradient=red lining=red/0.2 part=shirt");
        var mesh = Of(name);
        MeshFace[] all = [.. mesh.Faces];
        // The middle of the sleeve: at its ends one looks in.
        var arm = MotionTests.Bones.First(b => b.Name == "LeftArm").Head;
        const string Where = "x>0.12 y<1.38 y>1.27 bone:LeftArm";
        bool[] Shirt(string words) => new Choice(mesh, words).Faces;
        var shirt = new Choice(mesh, "part:shirt").Faces;
        Assert.True(arm.Y > 1.38f);
        Assert.All(Enumerable.Range(0, all.Length).Where(f => Shirt($"{Where} layer:outer")[f]), f => Assert.True(shirt[f]));
        Assert.All(Enumerable.Range(0, all.Length).Where(f => Shirt($"{Where} layer:lining")[f]), f => Assert.True(shirt[f]));
        Assert.All(Enumerable.Range(0, all.Length).Where(f => Shirt($"{Where} layer:2")[f]), f => Assert.False(shirt[f]));
        Assert.Equal(new Choice(mesh, Where).Count, new Choice(mesh, $"{Where} layer:outer").Count + new Choice(mesh, $"{Where} layer:inner").Count);
        Assert.Contains("LeftArm outer", game.Call("list", name).Text);
        Assert.Contains("a layer is outer", Assert.ThrowsAny<ArtException>(() => new Choice(mesh, "layer:middle")).Message);
    }

    [Fact]
    public void One_that_hangs_otherwise_takes_after_its_ring()
    {
        var name = Body();
        var mesh = Of(name);
        var arm = Enumerable.Range(0, mesh.Vertices.Count).Where(v => mesh.Vertices[v].X > 0.1f && mesh.Vertices[v].Y is > 1.15f and < 1.4f).ToArray();
        var odd = arm.MinBy(v => MathF.Abs(mesh.Vertices[v].Y - 1.3f));
        Assert.False(Do(name, $"weights vertices:{odd} to=Head").Failed);
        var answer = Do(name, "weights points x>0.1 y>1.15 y<1.4 bone:LeftArm,Head even=on");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("with the same shares", answer.Text);
        mesh = Of(name);
        var ring = arm.Where(v => MathF.Abs(mesh.Vertices[v].Y - mesh.Vertices[odd].Y) < 1e-3f && v != odd).ToArray();
        Assert.NotEmpty(ring);
        float Share(int v, string bone) => mesh.WeightsOf(v)!.Where(w => w.Bone == bone).Sum(w => w.Weight);
        foreach (var v in ring) Assert.Equal(Share(ring[0], "LeftArm"), Share(v, "LeftArm"), 0.06f);
    }

    [Fact]
    public void Outward_by_one_number_takes_its_neighbours_along_their_own_way()
    {
        var name = Body();
        var before = Of(name);
        var top = before.Vertices.Where(v => v.X > 0.1f && v.Y is > 1.25f and < 1.35f).MaxBy(v => v.Z);
        var answer = Do(name, FormattableString.Invariant($"move points near:{top.X},{top.Y},{top.Z},0.005 by=0.01 soft=0.06"));
        Assert.False(answer.Failed, answer.Text);
        var after = Of(name);
        var ways = Enumerable.Range(0, after.Vertices.Count).Select(v => after.Vertices[v] - before.Vertices[v]).Where(w => w.Length() > 1e-4f).ToArray();
        Assert.True(ways.Length > 4);
        Assert.InRange(ways.Max(w => w.Length()), 0.0095f, 0.0105f);
        Assert.Contains(ways, w => Vector3.Dot(Vector3.Normalize(w), Vector3.UnitZ) < 0.9f);
    }

    [Fact]
    public void Values_are_tried_from_before_the_last_call_which_stands()
    {
        var name = Body("move points y>1 by=0,0.1,0");
        var path = Path.Combine(game.Root, "assets", name + ".mesh");
        var draft = game.Studio.Drafts.Of(path).Unsaved;
        var said = Do(name, "undo=1", "weights bone:LeftForeArm smooth=1", "try=smooth=2|5");
        Assert.False(said.Failed, said.Text);
        Assert.Contains("from before the last call", said.Text);
        Assert.Contains(" undo=1 do=\"weights", said.Text);
        Assert.Equal(draft, game.Studio.Drafts.Of(path).Unsaved);
        Assert.Contains("nothing to undo", Do(Body(), "undo=1", "weights bone:LeftForeArm smooth=1", "try=smooth=2|5").Text);
    }

    [Fact]
    public void The_test_poses_are_shown_by_name()
    {
        var name = Body();
        var model = game.Studio.Model(name, game.Root);
        var names = TestPoses.Names(game.Studio.Game, model);
        string[] Shots(string shots) => PoseShots.Spelt(game.Studio, [model], new Args(Args.FromWords(Look.Call, [name, $"shots={shots}"]), game.Root)).Lines("shots");
        Assert.Contains($"poses:{Array.IndexOf(names, "elbows bent 90") * TestPoses.Step} left close=LeftForeArm", Shots("elbows"));
        Assert.Equal(["front34", $"poses:{Array.IndexOf(names, "arms up") * TestPoses.Step} back34"], Shots("front34; poses:arms_up back34"));
        Assert.Contains("no test pose is called `arms_off`", Assert.ThrowsAny<ArtException>(() => Shots("poses:arms_off")).Message);
    }

    [Fact]
    public void A_selection_that_meets_nothing_says_what_is_nearest()
    {
        var mesh = Of(Body());
        Assert.Contains("the nearest to `near:0,3,0,0.01` is face ", Assert.ThrowsAny<ArtException>(() => new Choice(mesh, "gradient:green near:0,3,0,0.01")).Message);
        Assert.Contains("the tones nearest to", Assert.ThrowsAny<ArtException>(() => new Choice(mesh, "tone:0.01")).Message);
        Assert.Matches("`y>5` leaves none of [0-9]+ faces: they lie from .* gradients ", Assert.ThrowsAny<ArtException>(() => new Choice(mesh, "gradient:green y>5")).Message);
    }
}
