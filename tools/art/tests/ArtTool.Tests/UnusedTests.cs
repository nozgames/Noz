//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using Xunit;

namespace NoZ.Art.Tests;

// Which assets nobody uses, on a made-up game.
public sealed class UnusedTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("art-unused").FullName;

    public void Dispose() => Directory.Delete(_root, true);

    private void Put(string file, string text)
    {
        var path = Path.Combine(_root, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private void Asset(string file, string text = "") { Put("assets/" + file, text); Put("assets/" + file + ".meta", ""); }

    private Dictionary<string, Unused.Use> Find() =>
        Unused.Find([Path.Combine(_root, "assets")], [Path.Combine(_root, "src"), Path.Combine(_root, "tests")], ["diagnostics", "tests"], Path.Combine(_root, "src", "Assets.cs"))
            .ToDictionary(a => Path.GetFileName(a.File), a => a.Use);

    [Fact]
    public void NamesAreFollowedFromTheCodeThroughTheAssets()
    {
        Put("src/Assets.cs", """public static class Assets { public static class Names { public const string OldCart = "old_cart"; } public static class Meshes { } }""");
        Put("src/Game.cs", """
            // Not a use: "in_a_comment"
            var a = Assets.Meshes.BigCart; var b = Load("harbour"); var c = Other.OldCart; /* "in_a_comment" */
            """);
        Put("src/diagnostics/Film.cs", """Play("test_burst");""");
        Put("tests/CartTests.cs", """Load("test_level");""");
        Asset("big_cart.mesh", """parent "../wheel.mesh"  clip roll file="clips/roll.anim" """);
        Asset("wheel.mesh");
        Put("assets/clips/roll.anim", "");
        Put("assets/clips/skid.anim", "");
        Asset("harbour.level", "marker gulls { props sound=gull_cry }\n mesh crate { }");
        Asset("crate.mesh", "palette 1 2.5 3");
        Asset("gull_cry_01.wav");
        Asset("in_a_comment.mesh");
        Asset("old_cart.mesh", "mesh old_wheel");       // named only by the generated class and by what is unused itself
        Asset("old_wheel.mesh", "mesh old_cart");
        Asset("test_burst.vfx3d");
        Asset("test_level.level");

        var found = Find();
        foreach (var used in new[] { "big_cart.mesh", "wheel.mesh", "roll.anim", "harbour.level", "crate.mesh" }) Assert.Equal(Unused.Use.Used, found[used]);
        foreach (var none in new[] { "skid.anim", "in_a_comment.mesh", "old_cart.mesh", "old_wheel.mesh" }) Assert.Equal(Unused.Use.None, found[none]);
        foreach (var aside in new[] { "test_burst.vfx3d", "test_level.level" }) Assert.Equal(Unused.Use.Aside, found[aside]);
        Assert.Equal(Unused.Use.Maybe, found["gull_cry_01.wav"]);
    }

    [Fact]
    public void ANamePutTogetherInTheCodeIsToldApart()
    {
        Put("src/Game.cs", """
            var a = Get("view_" + place); var b = Get(pot + "_broken"); var c = Get($"{who}_{face}"); string[] faces = ["joy", "of"];
            Get("pot"); Get("zebra"); Get("step_01");
            """);
        foreach (var name in new[] { "view_harbour", "pot", "pot_broken", "jug_broken", "zebra", "zebra_joy", "zebra_of", "zebra_sad", "step_01", "step_02", "stepped_01" }) Asset(name + ".mesh");

        var found = Find();
        foreach (var maybe in new[] { "view_harbour", "pot_broken", "zebra_joy", "step_02" }) Assert.Equal(Unused.Use.Maybe, found[maybe + ".mesh"]);
        foreach (var none in new[] { "jug_broken", "zebra_of", "zebra_sad", "stepped_01" }) Assert.Equal(Unused.Use.None, found[none + ".mesh"]);
        Assert.Contains("nothing names them: 4", Unused.Tell(Unused.Find([Path.Combine(_root, "assets")], [Path.Combine(_root, "src")], [], null), f => f, 40));
    }
}
