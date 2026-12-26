//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  One project imported by two programs is the same files, byte for byte: what isn't the same comes from a byte nobody wrote, from the
//  order of a hash table (another one in each program) or of threads (the second has one processor), from a clock or a folder's name.
//

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace NoZ.Editor.MeshTools.Tests;

public sealed class TwoProgramsTests : IDisposable
{
    private const string Fixtures = "tests/NoZ.Editor.Graphics3D.Tests/fixtures/";
    private const int LimitMs = 120_000;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "noz_two_programs_tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private static string Engine([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    // A skinned figure with its clips, props, effects, a level, a palette, and the engine's own sprites, fonts and some shaders.
    private static void Project(string root)
    {
        void Copy(string from, string to, string which = "*")
        {
            var folder = Path.Combine(Engine(), from);
            var files = Directory.GetFiles(folder, which, SearchOption.AllDirectories);
            Assert.True(files.Length > 0, $"nothing in {folder}");
            foreach (var file in files)
            {
                var path = Path.Combine(root, "assets", to, Path.GetRelativePath(folder, file));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.Copy(file, path);
            }
        }
        Copy(Fixtures + "character", "character");
        File.Delete(Path.Combine(root, "assets", "character", "figure.mesh.meta"));       // says it is not to be exported
        Copy(Fixtures + "props", "props");
        Copy(Fixtures + "effects", "effects");
        Copy("assets/editor", "editor");
        Copy("assets/engine", "engine");
        Copy("assets/graphics3d/shader", "graphics3d/shader", "glow*");

        var assets = Path.Combine(root, "assets");
        var used = Directory.GetFiles(assets, "*.mesh", SearchOption.AllDirectories).SelectMany(f => Regex.Matches(File.ReadAllText(f), @"gradient=(\w+)").Select(m => m.Groups[1].Value)).Distinct().Order(StringComparer.Ordinal);
        File.WriteAllText(Path.Combine(assets, "palette.palette"), "version 2\nsize 1024\ngradient_size 256 8\nfilter linear\n" +
            string.Concat(used.Select((name, i) => $"\ngradient {i} {name}\n    stop 0 #{i * 9:x2}2018\n    stop 1 #a0{i * 9:x2}48\n")));
        File.WriteAllText(Path.Combine(assets, "yard.level"), """
            version 1
            environment {
                sky_horizon 0.9 0.7 0.5
                fog_start 22
                sun_direction 0 -1 -1
            }
            group kit {
                mesh one asset=shotgun { position 2 0 -16; yaw 90 }
                mesh two asset=magazine collide=#false { position -19.2 2.9 11.3; yaw 20; scale 1.5 }
                mesh three asset=arms { position 0 1 0; rotation 10 20 30 }
            }
            group collision {
                clip ceiling kind=clip { position 0 13.25 0; size 42 0.5 44 }
            }
            entity gun_1 asset=gun { position 3 0 -3; props fuse_ms=1500 }
            marker room type=cube { position 0 5 0; size 20 5 21; props enemies=32 mix=guard:50,digger:12 }
            light lamp_1 { position -7.5 2.2 -19.5; color 1 0.72 0.42; radius 6; intensity 0.9; flicker 0.1 }

            """.Replace("\r\n", "\n"));
        File.WriteAllText(Path.Combine(root, "editor.cfg"), "[editor]\noutput_path = ./out\n\n[source]\nassets\n");
    }

    private static Task<string> Import(string root, bool oneProcessor)
    {
        var start = new ProcessStartInfo("dotnet", [Path.Combine(AppContext.BaseDirectory, "ImportProgram.dll"), root]) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        if (oneProcessor) start.Environment["DOTNET_PROCESSOR_COUNT"] = "1";
        return Task.Run(() =>
        {
            using var import = Process.Start(start)!;
            var said = import.StandardOutput.ReadToEndAsync();
            if (!import.WaitForExit(LimitMs)) { import.Kill(); Assert.Fail("the import doesn't end"); }
            Assert.True(import.ExitCode == 0, said.Result);
            return said.Result;
        });
    }

    [Fact]
    public async Task TheSameProjectIsTheSameFiles()
    {
        string[] roots = [Path.Combine(_root, "one"), Path.Combine(_root, "a_second_one")];
        foreach (var root in roots) Project(root);
        var said = await Task.WhenAll(Import(roots[0], false), Import(roots[1], true));
        Assert.All(said, s => Assert.DoesNotContain("export(s) failed", s));

        // What it writes beside its sources too. The stamp and the lock beside out/ hold dates.
        string[] Files(string root) => [.. new[] { "assets", "out" }.SelectMany(f => Directory.GetFiles(Path.Combine(root, f), "*", SearchOption.AllDirectories)).Select(f => Path.GetRelativePath(root, f).Replace('\\', '/')).Order(StringComparer.Ordinal)];
        var files = Files(roots[0]);
        Assert.Equal(files, Files(roots[1]));
        foreach (var kind in new[] { "skinnedmesh/figure", "skinnedmesh/shotgun", "mesh/magazine", "level/yard", "vfx3d/sparks", "texture/palette" }) Assert.True(files.Contains("out/" + kind), $"no {kind} in: {string.Join(' ', files.Where(f => f.StartsWith("out/")))}\n{said[0]}");
        var unlike = new List<string>();
        foreach (var file in files)
        {
            var (a, b) = (File.ReadAllBytes(Path.Combine(roots[0], file)), File.ReadAllBytes(Path.Combine(roots[1], file)));
            if (a.AsSpan().SequenceEqual(b)) continue;
            var at = a.AsSpan().CommonPrefixLength(b);
            unlike.Add($"{file}: {a.Length} and {b.Length} bytes, {a.Zip(b).Count(p => p.First != p.Second)} unlike, the first at {at}");
        }
        Assert.True(unlike.Count == 0, string.Join('\n', unlike));
    }
}
