//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using Xunit;

namespace NoZ.Drive.Tests;

// The docs check (tools/SampleDrive/Docs.cs; docs/README.md "Keeping the docs current"): the repository's
// docs hold (DocsAreCurrent, in every worker's targeted tests: drive.cmd test mcp --filter Docs), and the
// check reads the forms it must on a made-up tree.
public sealed class DocsCheckTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "docs-check-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        foreach (var dir in new[] { _dir, _dir + "-site" })
            try { Directory.Delete(dir, true); } catch (IOException) { }
    }

    void Put(string rel, string text)
    {
        var path = Path.Combine(_dir, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    void Basics(string extraIndexRows = "")
    {
        Put("docs/README.md", $"""
            # Docs

            ## The docs

            | Doc | Kind | What it covers | Code |
            |---|---|---|---|
            | [README.md](README.md) | index | this | |
            | [a.md](a.md) | technical | a | `src/**` |
            | [tests](../tests/Sample.Tests/README.md) | process | the tests | |
            {extraIndexRows}

            ## Keeping the docs current

            words
            """);
        Put("docs/a.md", """
            # A thing

            ## As built (2026-12-19, protocol 55)

            **Doors** (oak) are small.

            ## Other

            See [above](#as-built-2026-12-19-protocol-55) and [the index](README.md#the-docs).
            """);
        Put("tests/Sample.Tests/README.md", "# Tests\n\n<!-- generated:knobs (docs generate; do not edit by hand) -->\n<!-- /generated:knobs -->\n");
    }

    List<string> Problems() => Docs.Check(_dir).Select(p => p.ToString()).ToList();

    [Fact]
    public void ResolvesHeadingsLabelsAndPrefixes()
    {
        Basics("| [b.md](b.md) | technical | b | |");
        Put("docs/b.md", "# B\n\n<a id=\"the-spot\"></a>\n\nSee [the spot](#the-spot), and docs/a.md \"As built (2026-12-19)\".\n");
        Put("src/x.cs", """
            // docs/a.md "As built", "Doors" and "Other"
            // (a.md "As built (2026-12-19", and docs/a.md "As built (2026-12-19)")
            var s = "docs/a.md \"Other\"";
            // a wrapped one: docs/a.md "As
            // built"
            """);
        Docs.Generate(_dir);
        Assert.Empty(Problems());
    }

    [Fact]
    public void ReportsAMissingHeadingFileAndIndexRow()
    {
        Basics();
        Put("src/x.cs", "// docs/a.md \"Nowhere\"; docs/b.md \"Gone\"; see docs/c.md\n");
        Put("docs/d.md", "# D\n");
        Docs.Generate(_dir);
        var p = Problems();
        Assert.Contains(p, l => l.StartsWith("src/x.cs:1:") && l.Contains("\"Nowhere\"") && l.Contains("no such heading"));
        Assert.Contains(p, l => l.Contains("docs/b.md \"Gone\"") && l.Contains("no such file"));
        Assert.Contains(p, l => l.Contains("names docs/c.md"));
        Assert.Contains(p, l => l.Contains("docs/d.md is not in the index"));
    }

    [Fact]
    public void ReportsBrokenLinksAndAnchors()
    {
        Basics();
        Put("docs/a.md", "# A\n\n[x](missing.md) [y](README.md#nope) [z](https://example.com)\n");
        Docs.Generate(_dir);
        var p = Problems();
        Assert.Contains(p, l => l.Contains("links to missing.md"));
        Assert.Contains(p, l => l.Contains("#nope"));
        Assert.DoesNotContain(p, l => l.Contains("example.com"));
    }

    [Fact]
    public void AMovedDocSaysWhereItWent()
    {
        Basics();
        Put("docs/check-allow.txt", "moved | docs/old.md | src/game/README.md\n");
        Put("src/x.cs", "// docs/old.md \"Anything\"\n// old.md too\n");
        Docs.Generate(_dir);
        var p = Problems();
        Assert.Contains(p, l => l.StartsWith("src/x.cs:1:") && l.Contains("moved: src/game/README.md"));
        Assert.Contains(p, l => l.StartsWith("src/x.cs:2:") && l.Contains("moved"));
    }

    [Fact]
    public void AGlobThatMatchesNothingAndAStaleGeneratedBlockFail()
    {
        Basics("| [b.md](b.md) | technical | b | `src/nothing/**` |");
        Put("docs/b.md", "# B\n");
        Put("src/y.cs", "// nothing\n");
        var p = Problems();
        Assert.Contains(p, l => l.Contains("`src/nothing/**` matches no file"));
        Put("tests/Sample.Tests/T.cs", "var s = Environment.GetEnvironmentVariable(\"SAMPLE_NEW_KNOB\");\n");
        Assert.Contains(Problems(), l => l.Contains("generated block 'knobs' is out of date"));
        Docs.Generate(_dir);
        Assert.DoesNotContain(Problems(), l => l.Contains("knobs"));
        Assert.Contains("SAMPLE_NEW_KNOB", File.ReadAllText(Path.Combine(_dir, "tests/Sample.Tests/README.md")));
    }

    // The design site's folder, out of the tree and named by its design.cmd: a page, and what it names in the tree.
    string SiteFolder(string page)
    {
        var site = _dir.Replace('\\', '/') + "-site";
        Put("design.cmd", $"@echo off\r\nset \"DESIGN_SITE={site.Replace('/', '\\')}\"\r\n");
        if (page.Length > 0) Put($"{site}/content/pages/run.md", page);
        return site;
    }

    [Fact]
    public void ReadsTheDesignSitesFolder()
    {
        if (!OperatingSystem.IsWindows()) return;   // it is on the user's PC only, its files named by a drive's path
        Basics();
        var site = SiteFolder("# The run\n\n## Rooms\n\nBuilt by docs/a.md \"Other\" and docs/a.md \"Nowhere\", src/x.cs.\n");
        Put("src/x.cs", $"// {site}/content/pages/run.md \"Rooms\"\n// {site}/content/pages/run.md \"Gone\"\n// {site}/content/pages/missing.md\n");
        Docs.Generate(_dir);

        var p = Problems();
        Assert.DoesNotContain(p, l => l.Contains("\"Rooms\"") || l.Contains("\"Other\""));
        Assert.Contains(p, l => l.StartsWith("src/x.cs:2:") && l.Contains("\"Gone\""));
        Assert.Contains(p, l => l.StartsWith("src/x.cs:3:") && l.Contains("missing.md"));
        Assert.Contains(p, l => l.StartsWith(site) && l.Contains("\"Nowhere\""));

        // A worktree (its .git a file) may lack what the pages name: said, not counted. Its own files still count.
        Put(".git", "gitdir: elsewhere\n");
        var look = Docs.Look(_dir);
        Assert.DoesNotContain(look.Problems, x => x.File.StartsWith(site));
        Assert.Contains(look.Elsewhere, x => x.File.StartsWith(site) && x.Message.Contains("Nowhere"));
        Assert.Contains(look.Problems, x => x.File == "src/x.cs");
    }

    [Fact]
    public void WithoutTheDesignSiteItSaysSo()
    {
        Basics();
        Put("design.cmd", "set \"DESIGN_SITE=Q:\\nowhere\\site\"\r\n");
        Put("src/x.cs", "// Q:/nowhere/site/content/pages/run.md \"Rooms\"; Q:/nowhere/site/content/pages/x.md\n");
        Put("docs/a.md", "# A\n\n[the run](Q:/nowhere/site/content/pages/run.md)\n");
        Docs.Generate(_dir);
        var look = Docs.Look(_dir);
        Assert.Empty(look.Problems);
        Assert.Contains("Q:/nowhere/site/", look.Note);
    }

    [Fact]
    public void GlobsMatchAsGitDoes()
    {
        Assert.Matches(Docs.GlobRx("src/game/**/Pressure*.cs"), "src/game/shared/Pressure.cs");
        Assert.Matches(Docs.GlobRx("src/game/**/Pressure*.cs"), "src/game/Pressure.cs");
        Assert.DoesNotMatch(Docs.GlobRx("src/*.cs"), "src/game/x.cs");
    }
}
