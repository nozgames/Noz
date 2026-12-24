//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A mesh that lies outside the game's folders: what it names is found in them.
//

using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class DraftTests(TestGame game) : IClassFixture<TestGame>
{
    // A hat on the figure's head.
    private static string Hat(string parent) => $"version 1\nparent \"{parent}\"\npalette paint\nprops {{\n    prop crate \"../things/crate.mesh\" bone=Head\n}}\nclips {{\n    clip own \"hat/own.anim\"\n}}\n" +
        "vertices {\n    v -0.3 1.5 0 { w Head 1 }\n    v 0.3 1.5 0 { w Head 1 }\n    v 0 1.9 0 { w Head 1 }\n}\nfaces part=hat {\n    f 0 1 2 gradient=red\n}\n";

    [Fact]
    public void Its_parent_props_and_clips_are_the_games()
    {
        const string anim = "version 1\nanim fps=30 end=30\nbone Head {\n    r 0 0 0 0; r 30 20 0 0\n}\n";
        game.Write("assets/people/figure.mesh", TestGame.Rigged());
        game.Write("assets/people/nod.anim", anim);
        game.Write("assets/people/tall.mesh", TestGame.Rigged().Replace("Head parent=Hips { head 0 1 0", "Head parent=Hips { head 0 1.2 0", StringComparison.Ordinal));
        game.Write("assets/people/hat/own.anim", anim);
        game.Write("assets/things/crate.mesh", TestGame.Box(0.2f));
        var outside = Directory.CreateTempSubdirectory("art_draft_").FullName;
        try
        {
            var file = Path.Combine(outside, "hat.mesh");
            File.WriteAllText(file, Hat("figure.mesh"));
            var model = game.Studio.Model(file, game.Root);
            Assert.Equal(Path.Combine(game.Root, "assets", "people", "figure.mesh"), model.Source.ParentPath);
            Assert.Equal(["nod", "own"], model.Clips.Order());
            Assert.Equal(["crate"], model.Props);
            Assert.Contains("assets/people/figure.mesh", model.Found);
            Assert.NotEmpty(model.Pose("own", 10));
            Assert.NotEmpty(model.Pose("nod", 10));

            // Another parent for one call; the file, and the next call, are as they were.
            var other = game.Studio.Model(file, game.Root, new Args(Args.FromWords(Look.Call, ["hat", "parent=tall"]), game.Root));
            Assert.Equal("tall.mesh", Path.GetFileName(other.Source.ParentPath));
            Assert.Equal("figure.mesh", Path.GetFileName(game.Studio.Model(file, game.Root).Source.ParentPath));
            Assert.Contains("names no parent", game.Call("look", "box", "parent=tall").Text);

            // One beside it comes first, and what is nowhere is said.
            File.WriteAllText(Path.Combine(outside, "figure.mesh"), TestGame.Rigged().Replace("    clip nod \"nod.anim\"\n", "", StringComparison.Ordinal));
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(2));
            Assert.Equal(outside, Path.GetDirectoryName(game.Studio.Model(file, game.Root).Source.ParentPath));
            File.WriteAllText(file, Hat("nobody.mesh"));
            Assert.Contains("nobody.mesh", Assert.Throws<ArtException>(() => game.Studio.Model(file, game.Root)).Message);
        }
        finally { Directory.Delete(outside, recursive: true); }

        // In the game's folders a wrong parent stays an error: the importer would not find it either.
        game.Write("assets/things/hat.mesh", Hat("figure.mesh"));
        Assert.Throws<ArtException>(() => game.Studio.Model("assets/things/hat.mesh", game.Root));
    }
}
