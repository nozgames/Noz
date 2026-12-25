//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  look each=: whatever takes a prop's place, all on one sheet.
//

using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class SwapTests(TestGame game) : IClassFixture<TestGame>
{
    private static string Box(string head, string gradient) => $"version 1\npalette paint\n{head}vertices {{\n    v -0.1 0 0.1{Weight(head)}\n    v 0.1 0 0.1{Weight(head)}\n    v 0.1 0.2 0.1{Weight(head)}\n    v -0.1 0.2 0.1{Weight(head)}\n}}\nfaces {{\n    f 0 1 2 3 gradient={gradient}\n}}\n";
    private static string Weight(string head) => head.Length > 0 ? " { w Head 1 }" : "";

    [Fact]
    public void Every_mesh_named_as_the_one_it_holds_is_shown_in_its_place()
    {
        game.Write("assets/doll.mesh", Box("bones {\n    bone Head { head 0 0 0; length 0.2 }\n}\nprops {\n    prop face \"doll_calm.mesh\" bone=Head { position 0 0 0.05 }\n}\n", "red"));
        foreach (var (mood, gradient) in new[] { ("calm", "red"), ("joy", "green"), ("shock", "red") }) game.Write($"assets/doll_{mood}.mesh", Box("", gradient));
        var before = File.ReadAllText(Path.Combine(game.Root, "assets", "doll.mesh"));
        Answer Look(params string[] words) => global::NoZ.Art.Look.Run(game.Studio, new Args(Args.FromWords(global::NoZ.Art.Look.Call, words), game.Root));

        var answer = Look("doll", "each=face");
        Assert.Contains("each of 3 as its `face`: doll_calm, doll_joy, doll_shock", answer.Text);
        Assert.Single(answer.Pictures);
        Assert.Contains("each of 1 as its `face`: doll_joy", Look("doll", "each=face:doll_joy").Text);
        Assert.Contains("holds no `hat`", Assert.Throws<ArtException>(() => Look("doll", "each=hat")).Message);
        Assert.Equal(before, File.ReadAllText(Path.Combine(game.Root, "assets", "doll.mesh")));
    }
}
