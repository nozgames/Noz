//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  NoZ.Editor.Import and NoZ.Editor.MeshTools are no part of the game engine and need no editor:
//  which projects may reference them, and what they may reference, however far down. And what a game can
//  leave out comes with nothing it didn't ask for.
//

using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Xunit;

namespace NoZ.Editor.MeshTools.Tests;

public class ProjectReferencesTests
{
    private static readonly string[] Tools = ["NoZ.Editor.Import", "NoZ.Editor.MeshTools"];
    private static readonly string[] Editors = ["NoZ.Editor", "NoZ.Editor.Graphics3D"];

    private static string Engine([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    // The engine's projects and, when the engine lies in a game's src/, the game's beside it.
    private static IEnumerable<string> Projects(string engine)
    {
        foreach (var folder in new[] { "src", "tests", "tools" })
            foreach (var project in Under(Path.Combine(engine, folder), null)) yield return project;
        var src = Path.GetDirectoryName(engine)!;
        if (Path.GetFileName(src) == "src" && File.Exists(Path.Combine(src, "..", "editor.cfg")))
            foreach (var project in Under(src, engine)) yield return project;
    }

    private static IEnumerable<string> Under(string folder, string? except)
    {
        foreach (var project in Directory.EnumerateFiles(folder, "*.csproj")) yield return project;
        foreach (var child in Directory.EnumerateDirectories(folder))
        {
            if (child == except || Path.GetFileName(child) is "bin" or "obj" or "artifacts") continue;
            foreach (var project in Under(child, except)) yield return project;
        }
    }

    // Everything a project references, the projects those do too.
    private static HashSet<string> References(string project, HashSet<string>? found = null)
    {
        found ??= [];
        foreach (var reference in XDocument.Load(project).Descendants("ProjectReference"))
        {
            // $(NoZ...) paths of a game: the engine's folder under another name.
            var path = ((string)reference.Attribute("Include")!).Replace('\\', '/');
            var name = Path.GetFileNameWithoutExtension(path);
            if (!found.Add(name)) continue;
            path = path.Contains('$') ? Path.Combine(Engine(), "src", name, name + ".csproj") : Path.Combine(Path.GetDirectoryName(project)!, path);
            if (File.Exists(path)) References(path, found);
        }
        return found;
    }

    // NoZ.Editor*, the hosts, the tools and the tests may; a game's program and the engine may not.
    private static bool MayUseThem(string project)
    {
        var folders = project.Replace('\\', '/').Split('/');
        return Path.GetFileName(project).StartsWith("NoZ.Editor", StringComparison.Ordinal) ||
               folders.Any(f => f is "Hosts" or "tools" or "tests");
    }

    [Fact]
    public void NoEngineOrGameProjectReferencesThem()
    {
        var engine = Engine();
        var held = Projects(engine).Where(p => !MayUseThem(Path.GetRelativePath(engine, p))).ToList();
        Assert.Contains(held, p => Path.GetFileName(p) == "NoZ.Engine.csproj");
        Assert.Contains(held, p => Path.GetFileName(p) == "NoZ.Graphics3D.csproj");
        Assert.Empty(held.Where(p => References(p).Overlaps(Tools)).Select(p => Path.GetRelativePath(engine, p)));
    }

    [Theory]
    [InlineData("NoZ.Editor.Import")]
    [InlineData("NoZ.Editor.MeshTools")]
    public void TheyReferenceNoEditor(string name)
    {
        var references = References(Path.Combine(Engine(), "src", name, name + ".csproj"));
        Assert.Contains("NoZ.Engine", references);
        Assert.Empty(references.Intersect(Editors));
    }

    // Steam, and the 3D engine for a 2D game's diagnostics: only by a project that is named for it.
    [Fact]
    public void AGameGetsSteamOnlyByAskingForIt()
    {
        var engine = Path.Combine(Engine(), "src");
        var with = Under(engine, null).Where(p => References(p).Contains("NoZ.Steam")).Select(Path.GetFileNameWithoutExtension);
        Assert.Equal(["NoZ.Diagnostics.Steam"], with);
        Assert.DoesNotContain("NoZ.Graphics3D", References(Path.Combine(engine, "NoZ.Diagnostics", "NoZ.Diagnostics.csproj")));
    }

    // Nor how such a game is laid out: nothing of the engine's, its hosts' or its editor's is built on it.
    [Fact]
    public void AGameGetsNetGameOnlyByAskingForIt()
    {
        var engine = Path.Combine(Engine(), "src");
        Assert.True(File.Exists(Path.Combine(engine, "NoZ.NetGame", "NoZ.NetGame.csproj")));
        Assert.DoesNotContain(Under(engine, null), p => References(p).Contains("NoZ.NetGame"));
        Assert.DoesNotContain("NoZ.Graphics3D", References(Path.Combine(engine, "NoZ.NetGame", "NoZ.NetGame.csproj")));
    }

    // What lies beside a program that uses them.
    [Fact]
    public void NoEditorComesWithThem()
    {
        Assert.All(Tools, name => Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, name + ".dll"))));
        Assert.All(Editors, name => Assert.False(File.Exists(Path.Combine(AppContext.BaseDirectory, name + ".dll"))));
    }
}
