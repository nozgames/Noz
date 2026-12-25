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
        Asset("old_cart.mesh", "mesh old_wheel");       // another class has a word like it, and the wheel is named by the cart alone
        Asset("old_wheel.mesh", "mesh old_cart");
        Asset("test_burst.vfx3d");
        Asset("test_level.level");

        var found = Find();
        foreach (var used in new[] { "big_cart.mesh", "wheel.mesh", "roll.anim", "harbour.level", "crate.mesh" }) Assert.Equal(Unused.Use.Used, found[used]);
        foreach (var none in new[] { "skid.anim", "in_a_comment.mesh" }) Assert.Equal(Unused.Use.None, found[none]);
        foreach (var aside in new[] { "test_burst.vfx3d", "test_level.level" }) Assert.Equal(Unused.Use.Aside, found[aside]);
        foreach (var maybe in new[] { "gull_cry_01.wav", "old_cart.mesh", "old_wheel.mesh" }) Assert.Equal(Unused.Use.Maybe, found[maybe]);
    }

    private Unused.Asset Of(string name) =>
        Unused.Find([Path.Combine(_root, "assets")], [Path.Combine(_root, "src"), Path.Combine(_root, "tests")], ["diagnostics", "tests"], null, root: _root).Single(a => a.Name == name);

    [Fact]
    public void ANamePutTogetherInTheCodeIsToldApart()
    {
        Put("src/Game.cs", """
            var a = Get("view_" + place); var b = Get(pot + "_broken"); var c = Get($"face_{who}"); string[] faces = ["joy"];
            Get("pot"); Get("zebra"); Get("step_01"); Log($"{who} has {n} of_these"); Load(Cup.ToString());
            """);
        foreach (var name in new[] { "view_harbour", "pot", "pot_broken", "jug_broken", "zebra", "zebra_joy", "zebra_sad", "face_sad", "step_01", "step_02", "stepped_01", "cup" }) Asset(name + ".mesh");

        var found = Find();
        foreach (var maybe in new[] { "view_harbour", "pot_broken", "jug_broken", "face_sad", "zebra_joy", "step_02", "cup" }) Assert.Equal(Unused.Use.Maybe, found[maybe + ".mesh"]);
        foreach (var none in new[] { "zebra_sad", "stepped_01" }) Assert.Equal(Unused.Use.None, found[none + ".mesh"]);
        Assert.Contains("nothing names them: 2", Unused.Tell(Unused.Find([Path.Combine(_root, "assets")], [Path.Combine(_root, "src")], [], null), f => f, 40));
    }

    // A game's kit, whose pieces and their takes b, c are named in one string with a string inside. Nothing that fits it is
    // told as unused, whatever would have to fill the holes, and the line is told.
    [Fact]
    public void WhateverFitsAnyHoleMayBeInUse()
    {
        Put("src/client/Kit.cs", """
            string[] PieceNames = ["block_2"];
            var name = $"{biome.Name}_{PieceNames[p]}{(v == 0 ? "" : $"_{(char)('a' + v - 1)}")}";
            """);
        foreach (var name in new[] { "arena_block_2", "arena_block_2_c", "snow_cactus" }) Asset(name + ".mesh", name == "snow_cactus" ? "parent ../stem.mesh" : "");
        Asset("stem.mesh");
        Asset("lonely.mesh");
        foreach (var name in new[] { "arena_block_2", "arena_block_2_c", "snow_cactus" })
        {
            Assert.Equal(name == "snow_cactus" ? Unused.Use.Unlikely : Unused.Use.Maybe, Of(name).Use);
            Assert.Contains("src/client/Kit.cs:2  $\"{biome.Name}_{", Of(name).By);
        }
        Assert.Contains("\"cactus\"", Of("snow_cactus").Why);
        Assert.Equal(Unused.Use.Unlikely, Of("stem").Use);       // named only by that one
        Assert.Equal(Unused.Use.None, Of("lonely").Use);
    }

    // The engine puts names together too, but what else it says is no sign of a game's asset.
    [Fact]
    public void AWordInTheEngineChangesNothing()
    {
        Put("src/Game.cs", """Get($"{a}_{b}"); Get($"{a}{b}");""");
        foreach (var name in new[] { "snow_cactus", "bigrock", "pot_broken" }) Asset(name + ".mesh");
        string Told() => string.Join(' ', Unused.Find([Path.Combine(_root, "assets")], [Path.Combine(_root, "src")], [], null, engine: [Path.Combine(_root, "engine")], root: _root)
            .OrderBy(a => a.Name, StringComparer.Ordinal).Select(a => $"{a.Name}={a.Use}"));
        Put("engine/Mesh.cs", """var broken = Get(name + "_broken");""");
        var before = Told();
        Assert.Equal("bigrock=None pot_broken=Maybe snow_cactus=Unlikely", before);
        Put("engine/Words.cs", """string[] words = ["cactus", "snow", "rock", "big", "pot"]; var snowCactus = bigrock;""");
        Assert.Equal(before, Told());
    }

    [Theory]
    [InlineData("""Get(kind + "_" + size)""", "crate_big", true)]
    [InlineData("""Get(kind + '_' + size)""", "crate_big", true)]
    [InlineData("""Get("crate" + (big ? Big() : ""))""", "crate_big", true)]
    [InlineData("""Get("crate" + size)""", "box_big", false)]
    [InlineData("""Get("box_" + size + "_old")""", "box_big_old", true)]
    [InlineData("""Get("box_" + size + "_old")""", "box_big_new", false)]
    [InlineData("""Get(string.Format("box_{0}_old", size))""", "box_big_old", true)]
    [InlineData("""Get("box_{size}".Replace("{size}", size))""", "box_big", true)]
    [InlineData("""Get(string.Join('_', kind, size))""", "crate_big", true)]
    [InlineData("""name.Append("box").Append('_').Append(size)""", "crate_big", true)]
    [InlineData("""name += "_big";""", "crate_big", true)]
    [InlineData("""name.Split('_')""", "crate_big", false)]
    [InlineData("""Get($"props/{kind}/{kind}-{size:00}.mesh")""", "crate-02", true)]
    [InlineData("""Get($"props/{kind}.mesh")""", "crate_big", false)]           // the name comes whole from elsewhere
    [InlineData("""Get($@"props\{kind}_{size}")""", "crate_big", true)]
    [InlineData("""Log($"{kind} is {size}"); Log(kind + ": " + size);""", "crate_big", false)]
    [InlineData("""string[] all = ["crate"]; Get($"{kind}{size}");""", "crate_big", true)]
    [InlineData("""string[] all = ["box"]; Get($"{kind}{size}");""", "crate_big", false)]
    [InlineData("""// Get(kind + "_" + size)""", "crate_big", false)]
    public void HowANameIsPutTogether(string code, string name, bool maybe)
    {
        Put("src/Game.cs", code);
        Asset(name + ".mesh");
        if (maybe) Assert.True(Of(name).Use is Unused.Use.Maybe or Unused.Use.Unlikely);
        else Assert.Equal(Unused.Use.None, Of(name).Use);
    }

    // What stands surely in the code goes before a line that fits everything; and what a likely one names is likely too.
    [Fact]
    public void WhatIsLikelyIsNotCalledUnlikely()
    {
        Put("src/Game.cs", """Play("bell"); Get("hall_" + n); Get($"{a}_{b}");""");
        Asset("bell_01.wav");
        Asset("hall_big.mesh", "parent ../old_beam.mesh");
        Asset("old_beam.mesh");
        Asset("old_post.mesh");
        foreach (var name in new[] { "bell_01", "hall_big", "old_beam" }) Assert.Equal(Unused.Use.Maybe, Of(name).Use);
        Assert.Equal(Unused.Use.Unlikely, Of("old_post").Use);
        Assert.Contains("src/Game.cs:1  $\"{a}_{b}\"", Unused.Tell([Of("old_post")], f => f, 40));
    }

    [Fact]
    public void ATestThatPutsANameTogetherIsATest()
    {
        Put("tests/KitTests.cs", """Load($"{kind}_{size}");""");
        Asset("crate_big.mesh");
        Assert.Equal(Unused.Use.Aside, Of("crate_big").Use);
        Assert.Contains("tests/KitTests.cs:1", Of("crate_big").Why);
    }

    [Fact]
    public void EveryStringOfCSharpIsRead()
    {
        var names = CodeNames.Read(""""
            var a = "one \" two"; var b = @"C:\x""y"; var c = $$"""a "b" {no} {{Yes("in")}} c"""; var d = '"'; var e = '\''; /* "gone" */
            var f = $"{(x ? "p" : $"{Deep("q")}")}{{z}}"; Assets.BigCart.Load(); // "gone"
            """", "a.cs");
        Assert.Equal(["one   two", "C:\\x\"y", "in", "a \"b\" {no} \0 c", "p", "q", "\0", "\0{z}"], names.Strings);
        Assert.Contains(("Assets", "BigCart"), names.Members);
        Assert.Contains(names.Words, w => w.Text == "Deep");
        Assert.DoesNotContain(names.Words, w => w.Text == "gone");
    }
}
