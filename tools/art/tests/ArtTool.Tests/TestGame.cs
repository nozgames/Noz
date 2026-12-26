//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A game of its own in a scratch folder: a palette, boxes and a rigged figure of two boxes, in git.
//

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using NoZ.Art;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

// One engine a process, and one git.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace ArtTool.Tests;

public sealed class TestGame : IDisposable
{
    public readonly string Root = Directory.CreateTempSubdirectory("art_test_").FullName;
    public readonly Studio Studio;

    // Four folders above this file: in a game's checkout the build lies outside the engine, and no way up from it leads there.
    public static readonly string Engine = Above();
    private static string Above([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "..", ".."));

    // The faces of a box, looking outward.
    public static readonly int[][] Sides = [[0, 1, 2, 3], [7, 6, 5, 4], [4, 5, 1, 0], [3, 2, 6, 7], [1, 5, 6, 2], [4, 0, 3, 7]];

    public TestGame()
    {
        Write("editor.cfg", "[editor]\noutput_path = ./artifacts/assets\nsave_path = ./assets\n\n[source]\nassets\n");
        Write("assets/paint.palette", "version 2\nsize 1024\ngradient_size 256 8\nfilter linear\n\ngradient 0 red\n  stop 0 #400000\n  stop 1 #ff2020\n\ngradient 1 green\n  stop 0 #004000\n  stop 1 #20ff20\n");
        Write("assets/box.mesh", Box());
        Git("init", "-q");
        // What the tool keeps for itself is in no game's git: it has the time in it, and a branch taken a minute later would find it changed.
        File.AppendAllText(Path.Combine(Root, ".git", "info", "exclude"), "/.noz/art/\n");
        Git("add", ".");
        Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "a box");
        Studio = new Studio(new Game(Root));
        Studio.Game.Use();
    }

    // A box of 1 x 2 x 1 m on the ground, in front (+Z) red, elsewhere green.
    public static string Box(float height = 2f, string front = "red", int turned = -1, string more = "")
    {
        var text = new StringBuilder("version 1\npalette paint\n" + more + "vertices {\n");
        foreach (var z in new[] { 0.5f, -0.5f })
            foreach (var (x, y) in new[] { (-0.5f, 0f), (0.5f, 0f), (0.5f, height), (-0.5f, height) })
                text.Append(FormattableString.Invariant($"    v {x} {y} {z}\n"));
        text.Append("}\nfaces part=body {\n");
        for (var f = 0; f < Sides.Length; f++)
            text.Append($"    f {string.Join(' ', f == turned ? Sides[f].Reverse() : Sides[f])} gradient={(f == 0 ? front : "green")}\n");
        return text.Append("}\n").ToString();
    }

    public static string Rigged()
    {
        var text = new StringBuilder("version 1\npalette paint\nbones {\n    bone Hips { head 0 0 0; length 1 }\n    bone Head parent=Hips { head 0 1 0; length 1 }\n}\nclips {\n    clip nod \"nod.anim\"\n}\nvertices {\n");
        foreach (var (bone, y0, y1, half) in new[] { ("Hips", 0f, 1f, 0.3f), ("Head", 1f, 1.5f, 0.2f) })
            foreach (var z in new[] { half, -half })
                foreach (var (x, y) in new[] { (-half, y0), (half, y0), (half, y1), (-half, y1) })
                    text.Append(FormattableString.Invariant($"    v {x} {y} {z} {{ w {bone} 1 }}\n"));
        text.Append("}\nfaces part=figure {\n");
        for (var box = 0; box < 2; box++)
            foreach (var side in Sides) text.Append($"    f {string.Join(' ', side.Select(v => v + box * 8))} gradient={(box == 0 ? "green" : "red")}\n");
        return text.Append("}\n").ToString();
    }

    // A cart without a face of its own: a bed and two wheels of one file, the second turned round.
    public static string Cart() => "version 1\npalette paint\nbones {\n    bone root { head 0 0 0; length 1 }\n    bone axle parent=root { head 0 0 2; length 1 }\n}\nprops {\n    prop bed \"bed.mesh\" bone=root\n    prop near \"wheel.mesh\" bone=axle { position 2 0 0 }\n    prop far \"wheel.mesh\" bone=axle { position -2 0 0; rotation 0 180 0 }\n}\n";

    public string Write(string path, string text)
    {
        var full = Path.Combine(Root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
        return full;
    }

    public void Git(params string[] arguments)
    {
        var (code, _, error) = Studio.Git(Root, arguments);
        Assert.True(code == 0, error);
    }

    public Answer Call(string name, params string[] words) => Calls.Run(Studio, name, Args.FromWords(Calls.Find(name), words), Root);

    // The program itself, as somebody calls it: the first call starts the one that stays, `stop` ends it.
    public (int Code, string Text) Art(params string[] words)
    {
        using var call = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "art.exe"), words) { WorkingDirectory = Root, UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true })!;
        var error = call.StandardError.ReadToEndAsync();
        var text = call.StandardOutput.ReadToEnd();
        call.WaitForExit();
        return (call.ExitCode, text + error.Result);
    }

    public Image<Rgba32> Picture(string name, params string[] words)
    {
        var answer = Call(name, words);
        Assert.False(answer.Failed, answer.Text);
        return Image.Load<Rgba32>(Assert.Single(answer.Pictures));
    }

    public static readonly bool HasGpu = OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("ART_NO_GPU") == null;

    public void Dispose()
    {
        Studio.Dispose();
        try
        {
            foreach (var file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException) { }
    }
}

public sealed class PictureFactAttribute : FactAttribute
{
    public PictureFactAttribute() { if (!TestGame.HasGpu) Skip = "pictures need a GPU"; }
}

public sealed class PictureTheoryAttribute : TheoryAttribute
{
    public PictureTheoryAttribute() { if (!TestGame.HasGpu) Skip = "pictures need a GPU"; }
}
