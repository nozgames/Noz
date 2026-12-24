//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Baking a level's light: what the `bake` command and the level editor's button both call. The
//  .level as it is on disk in, `<level>.lighting` beside it out. Runs on the caller's thread and its
//  own workers (a window calls it from a Task), says how far it is and stops when asked.
//

using System.Diagnostics;
using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed class LevelBakeReport
{
    public required LevelBakeInput Input;
    public required BakeResult Result;
    public required string Path;
    public long Bytes;
    public double LoadMilliseconds, WriteMilliseconds;

    public override string ToString()
    {
        var s = Result.Stats;
        var total = LoadMilliseconds + s.Milliseconds + WriteMilliseconds;
        return FormattableString.Invariant($"{total / 1000.0:0.0} s: {s.Triangles:n0} triangles, {s.Charts:n0} charts, {s.TexelsRead:n0} texels ({Result.Charts.AtlasWidth}x{Result.Charts.AtlasHeight}), ") +
               FormattableString.Invariant($"{s.ProbesValid:n0} of {s.Probes:n0} probes, {Input.Scene.Lamps.Length} lamps, {s.Rays / 1e6:n0} M rays; {Bytes / 1048576.0:0.00} MB");
    }
}

public static class LevelBake
{
    // Writes the level's lighting file (or <output>) at the end and only then (a bake cancelled or
    // failed leaves the old file as it was).
    public static LevelBakeReport Run(string level, EditorConfig? project, BakeSettings settings, IProgress<BakeProgress>? progress = null,
        CancellationToken token = default, string? output = null)
    {
        var watch = Stopwatch.StartNew();
        progress?.Report(new BakeProgress("reading the level", 0f));
        var input = LevelBakeInput.Load(level, project, token);
        var loaded = watch.Elapsed.TotalMilliseconds;
        BakeProbes.Layout(input.Scene, settings);      // too many: says so now, not after the bake
        var result = LightBaker.Bake(input.Scene, settings, progress, token);
        watch.Restart();
        var path = output ?? LevelBakeFile.PathFor(level);
        var temporary = path + ".tmp";
        long bytes;
        try
        {
            using (var stream = File.Create(temporary)) bytes = LevelBakeFile.Write(stream, input.Scene, result);
            // As the import will read it: one it could not use replaces no other.
            LevelBakeFile.Load(level, temporary)!.Fit(input.Scene, token);
            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
        return new LevelBakeReport
        {
            Input = input, Result = result, Path = path, Bytes = bytes, LoadMilliseconds = loaded, WriteMilliseconds = watch.Elapsed.TotalMilliseconds,
        };
    }

    // How the lighting file beside a level stands to the level as it is now: for the import's one line, the
    // editor's button and publish.
    public static (LevelBakeState State, bool Draft, string Text) Check(string level, EditorConfig? project, string? path = null)
    {
        var name = Path.GetFileNameWithoutExtension(level);
        LevelBakeFile? file;
        try
        {
            file = LevelBakeFile.Load(level, path);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return (LevelBakeState.Unreadable, false, $"{name}: its lighting file can't be read: {e.Message}");
        }
        if (file == null) return (LevelBakeState.Missing, false, $"{name}: no lighting file");
        var input = LevelBakeInput.Load(level, project);
        var state = file.StateFor(input.Scene);
        if (state == LevelBakeState.Current) return (state, file.IsDraft, $"{name}: its lighting file is current{(file.IsDraft ? $", but a draft: run `editor bake {name}`" : "")}");
        return (state, file.IsDraft, StaleText(name, file, input.Scene));
    }

    // What an import, the editor and publish say of a stale one.
    public static string StaleText(string name, LevelBakeFile file, BakeScene scene)
    {
        var keys = file.Pieces.Select(p => p.Key).ToHashSet();
        var changed = scene.Instances.Where(i => !keys.Contains(i.Key)).Select(i => i.Name).ToList();
        var why = file.BakerVersion != LightBaker.Version ? "made by an older baker"
            : changed.Count == 0 ? "its colours, lamps, sun, sky or collision changed, or pieces were removed"
            : $"{changed.Count} piece(s) moved or new ({string.Join(", ", changed.Take(3))}{(changed.Count > 3 ? ", ..." : "")})";
        return $"{name}: its lighting file is stale: {why}; run `editor bake {name}`";
    }

    // The environment's part of the look (BakeLook), from a level.
    public static BakeLook Look(in LevelEnvironment e)
    {
        var look = BakeLook.Defaults;
        if (!e.Enabled) return look;
        look.AmbientUp = e.AmbientUp;
        look.Sun = e.SunColor * (e.SunIntensity * SunLevel);
        return look;
    }

    // The share of full sun the sun's bounce is composed from: 0.75, what the game's toon bands
    // (removed 2026-12-20) made of full sun. Kept so every level's bake_bounce looks as tuned;
    // it is applied at import (LevelBakePack), not written into a .lighting file.
    private const float SunLevel = 0.75f;

    public static BakePreviewWorld PreviewWorld(in LevelEnvironment e) => new()
    {
        AmbientUp = e.AmbientUp, AmbientDown = e.AmbientDown, SunDirection = e.SunDirection, SunColor = e.SunColor * e.SunIntensity,
        SkyHorizon = e.SkyHorizon, SkyZenith = e.SkyZenith, SkyGround = e.SkyGround, SkyCurve = e.SkyCurve,
        FogColor = e.FogColor, FogStart = e.FogStart, FogDensity = e.FogDensity, FogSunScatter = e.FogSunScatter,
        HeightFogDensity = e.HeightFogDensity, HeightFogBase = e.HeightFogBase, HeightFogFalloff = e.HeightFogFalloff,
        Tint = e.Tint, Exposure = e.Exposure, Saturation = e.Saturation, Contrast = e.Contrast, SplitTone = e.SplitTone, ShadowTone = e.ShadowTone,
        HueTonemap = e.Tonemap == LevelTonemap.Hue, TonemapKnee = e.TonemapKnee, ShadowStrength = e.ShadowStrength, ShadeDesaturation = e.ShadeDesaturation,
    };
}
