//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The command line's `bake` (docs/BakedLight.md "The command"):
//
//      bake <level>... [--check] [--draft] [--texel <m>] [--threads <n>] [--out <file>]
//          [--compare <file>] [--preview <folder> [--views <file>] [--size <w>x<h>] [--figures "x,y,z; ..."] [--look <key>=<n>,...]] [--use]
//
//  A level by name (looked for in the project's sources) or path; baked, its `<level>.lighting`
//  written beside it (or at --out). --check only says whether each one's is current, and ends
//  with 1 when one is not, is a draft or can't be read. --preview draws the level from each camera of --views (`<name> <x>
//  <y> <z> <pitch> <yaw> <fov>` a line) three times: as it is lit today, the baked light alone,
//  and both the baked light and everything else. --look tries settings of the environment block
//  (`bake_min=0.4,bake_bounce=1.2`) without writing them. --pick "<view>:<x>,<y>; ..."
//  says what those pixels are instead of drawing. --use reads the bake there is, instead of making one.
//  --compare <file> bakes nothing either: how far the level's lighting file (or --out) is from
//  that one, on screen (LevelBakeCompare); 1 when somebody could see it.
//

using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace NoZ.Editor.Graphics3D;

public static class LevelBakeCommand
{
    // args: after the word `bake`. The exit code: 0 done, 1 failed or not current, 2 bad arguments.
    public static int Run(string[] args, string projectPath, EditorConfig config, CancellationToken token)
    {
        var levels = new List<string>();
        var settings = new BakeSettings();
        string? output = null, preview = null, views = null, figures = null, looks = null, picks = null, compare = null;
        bool check = false, all = false, use = false;
        int width = 1280, height = 720;
        var ci = CultureInfo.InvariantCulture;
        for (var i = 0; i < args.Length; i++)
        {
            var value = i + 1 < args.Length ? args[i + 1] : "";
            switch (args[i])
            {
                case "--project": i++; break;
                case "--check": check = true; break;
                case "--all": all = true; break;
                case "--use": use = true; break;
                case "--draft": settings = BakeSettings.Draft with { MaxThreads = settings.MaxThreads }; break;
                case "--texel": settings = settings with { Texel = float.Parse(value, ci) }; i++; break;
                case "--threads": settings = settings with { MaxThreads = int.Parse(value, ci) }; i++; break;
                case "--compare": compare = value; i++; break;
                case "--out": output = value; i++; break;
                case "--preview": preview = value; i++; break;
                case "--views": views = value; i++; break;
                case "--pick": picks = value; i++; break;
                case "--look": looks = value; i++; break;
                case "--figures": figures = value; i++; break;
                case "--size":
                    var size = value.Split('x');
                    (width, height) = (int.Parse(size[0], ci), int.Parse(size[1], ci));
                    i++;
                    break;
                default:
                    if (args[i].StartsWith('-'))
                    {
                        Log.Error($"bake: unknown option {args[i]}");
                        return 2;
                    }
                    levels.Add(args[i]);
                    break;
            }
        }
        if ((levels.Count == 0 && !all) || (all && (!check || output != null)) || ((output != null || compare != null) && levels.Count > 1) || (preview != null && views == null))
        {
            Log.Error("usage: bake <level>...|--all --check [--check] [--draft] [--texel <m>] [--threads <n>] [--out <file>] [--compare <file>] [--preview <folder> --views <file> [--size <w>x<h>] [--figures \"x,y,z; ...\"] [--look <key>=<n>,...]] [--use]");
            return 2;
        }

        using var sources = new Sources(projectPath, config);
        if (all) levels.AddRange(sources.Levels.Where(l => File.Exists(LevelBakeFile.PathFor(l))).Order(StringComparer.OrdinalIgnoreCase));
        var result = 0;
        foreach (var name in levels)
        {
            var level = File.Exists(name) ? Path.GetFullPath(name) : sources.Find(name, LevelFile.Extension);
            if (level == null)
            {
                Log.Error($"bake: no level {name}");
                result = 1;
                continue;
            }
            try
            {
                if (check)
                {
                    var (state, draft, text) = LevelBake.Check(level, config, output);
                    if (state == LevelBakeState.Current && !draft) Log.Info(text);
                    else if (state == LevelBakeState.Unreadable)
                    {
                        Log.Error(text);
                        result = 1;
                    }
                    else
                    {
                        Log.Warning(text);
                        result = 1;
                    }
                    continue;
                }
                if (compare != null)
                {
                    if (!Compare(level, output, config, compare, token)) result = 1;
                    continue;
                }
                if (!use)
                {
                    var stage = "";
                    var watch = Stopwatch.StartNew();
                    var said = 0.0;
                    var progress = new Reporter(p =>
                    {
                        // Each stage as it starts, and how far a long one is.
                        if (p.Stage == stage && watch.Elapsed.TotalSeconds < said + 10) return;
                        stage = p.Stage;
                        said = watch.Elapsed.TotalSeconds;
                        Log.Info(string.Format(ci, "{0,5:0.0} s  {1,3:0}%  {2}", watch.Elapsed.TotalSeconds, p.Fraction * 100f, p.Stage));
                    });
                    var report = LevelBake.Run(level, config, settings, progress, token, output);
                    foreach (var warning in report.Input.Warnings) Log.Warning(warning);
                    Log.Info($"{Path.GetFileNameWithoutExtension(level)}: {report}");
                    Log.Info("  " + string.Join(", ", report.Result.Stats.Stages.Select(s => string.Format(ci, "{0} {1:0} ms", s.Stage, s.Milliseconds))));
                    Log.Info(string.Format(ci, "  {0:n0} texels with no free place, {1} lamp(s) sharing a channel; {2}",
                        report.Result.Stats.TexelsInside, report.Result.Stats.LampChannelsShared, report.Path));
                }
                if (preview != null) Preview(level, output, config, preview, views!, figures, looks, picks, width, height);
            }
            catch (OperationCanceledException)
            {
                Log.Warning("bake: cancelled; nothing written");
                return 1;
            }
            catch (Exception e)     // this level's; the others go on
            {
                Log.Error($"{Path.GetFileNameWithoutExtension(level)}: {(check ? "its lighting file can't be checked" : compare != null ? "not compared" : use ? "no preview" : "not baked")}: {e.Message}");
                result = 1;
            }
        }
        return result;
    }

    private static bool Compare(string level, string? bake, EditorConfig config, string other, CancellationToken token)
    {
        var name = Path.GetFileNameWithoutExtension(level);
        var input = LevelBakeInput.Load(level, config, token);
        LevelBakeFile Open(string? path)
        {
            path ??= LevelBakeFile.PathFor(level);
            var file = LevelBakeFile.Load(level, path) ?? throw new FileNotFoundException($"no lighting file {path}");
            if (file.IsDraft) Log.Warning($"{name}: {path} is a draft");
            return file;
        }
        var found = LevelBakeCompare.Run(input.Scene, input.Look, LevelBake.PreviewWorld(input.Environment), Open(bake), Open(other), token);
        var text = $"{name}: {(found.Same ? "the same light" : "NOT the same light")}, in steps of 255 on screen";
        if (found.Same) Log.Info(text);
        else Log.Warning(text);
        Log.Info($"  texels: {found.Seen}");
        Log.Info($"  texels inside something, unseen: {found.Inside}");
        Log.Info($"  probes: {found.Probes}; {found.ProbesInOne} valid in only one");
        if (found.ChartsApart > 0) Log.Info($"  {found.ChartsApart} chart(s) of different sizes");
        if (found.NotInBoth.Count > 0) Log.Warning($"  only one was baked with: {string.Join(", ", found.NotInBoth.Take(5))}{(found.NotInBoth.Count > 5 ? $" and {found.NotInBoth.Count - 5} more" : "")}");
        return found.Same;
    }

    private static void Preview(string level, string? bake, EditorConfig config, string folder, string views, string? figures, string? looks, string? picks, int width, int height)
    {
        var ci = CultureInfo.InvariantCulture;
        Directory.CreateDirectory(folder);
        var input = LevelBakeInput.Load(level, config);
        using var stream = File.OpenRead(bake ?? LevelBakeFile.PathFor(level));
        var watch = Stopwatch.StartNew();
        var file = LevelBakeFile.Read(stream);
        var read = watch.Elapsed.TotalMilliseconds;
        var fitted = file.Fit(input.Scene);
        var fit = watch.Elapsed.TotalMilliseconds - read;
        var look = input.Look;
        foreach (var pair in (looks ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
            if (!LevelBakeKeys.Set(ref look, pair[..pair.IndexOf('=')].Trim(), float.Parse(pair[(pair.IndexOf('=') + 1)..], ci)))
                Log.Warning($"bake: no look setting {pair}");
        var light = fitted.Light(file.Probes, look);
        Log.Info(string.Format(ci, "  read {0:0} ms, fitted {1:0} ms, put together {2:0} ms; {3}, {4} piece(s) from the probes; scale {5:0.00}",
            read, fit, watch.Elapsed.TotalMilliseconds - read - fit, fitted.State, fitted.Plain.Count, light.Scale));
        using var picture = new BakePreview(input.Scene, LevelBake.PreviewWorld(input.Environment), light);
        foreach (var f in (figures ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var v = f.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries).Select(x => float.Parse(x, ci)).ToArray();
            picture.Figures.Add(new Vector3(v[0], v[1], v[2]));
        }
        foreach (var line in File.ReadLines(views))
        {
            var w = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (w.Length < 7 || w[0].StartsWith('#')) continue;
            var n = w.Skip(1).Select(x => float.Parse(x, ci)).ToArray();
            var view = new BakePreviewView { Name = w[0], Eye = new Vector3(n[0], n[1], n[2]), Pitch = n[3], Yaw = n[4], Fov = n[5] };
            foreach (var pick in (picks ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (pick.Split([':', ',']) is { Length: 3 } at && at[0] == view.Name)
                    Log.Info($"  {pick}: {picture.Pick(view, width, height, int.Parse(at[1], ci), int.Parse(at[2], ci))}");
            if (picks != null) continue;
            foreach (var mode in Enum.GetValues<BakePreviewMode>())
            {
                var pixels = picture.Render(view, mode, width, height);
                using var image = Image.LoadPixelData<Rgb24>(pixels, width, height);
                image.SaveAsPng(Path.Combine(folder, $"{view.Name}_{mode.ToString().ToLowerInvariant()}.png"));
            }
        }
        Log.Info($"  pictures in {Path.GetFullPath(folder)}");
    }

    // On the worker that calls it, in order enough for a log.
    private sealed class Reporter(Action<BakeProgress> report) : IProgress<BakeProgress>
    {
        public void Report(BakeProgress value)
        {
            lock (this) report(value);
        }
    }

    // A level's pieces, entities and palettes by name, without loading the project.
    private sealed class Sources : IDisposable
    {
        private readonly Dictionary<string, string> _files = new(StringComparer.OrdinalIgnoreCase);
        private readonly Func<string, string?>? _pieces = LevelDocument.PieceSources, _entities = LevelDocument.EntitySources;
        private readonly Func<string, MeshPalette?>? _palettes = MeshDocument.Palettes;

        public Sources(string projectPath, EditorConfig config)
        {
            // The command has no editor (EditorApplication.Config): the project's flat switch from its config.
            MeshNormals.ForceFlat = config.FlatNormals;
            foreach (var root in config.SourcePaths.Select(p => Path.Combine(projectPath, p)).Where(Directory.Exists))
                foreach (var file in Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories))
                    if (Path.GetExtension(file) is MeshExtension or LevelFile.Extension or PaletteExtension)
                        _files.TryAdd(Path.GetFileName(file), file);
            var palettes = new Dictionary<string, MeshPalette?>(StringComparer.Ordinal);
            LevelDocument.PieceSources = name => Find(name, MeshExtension);
            LevelDocument.EntitySources = name => Find(name, MeshExtension) is { } file && EntityMeta.LoadFile(file + ".meta") != null ? file : null;
            MeshDocument.Palettes = name =>
            {
                lock (palettes)
                    return palettes.TryGetValue(name, out var palette) ? palette
                        : palettes[name] = Find(name, PaletteExtension) is { } file ? MeshPalette.Load(file, name) : null;
            };
        }

        private const string MeshExtension = ScenePieceLibrary.MeshExtension;
        private const string PaletteExtension = ".palette";

        public IEnumerable<string> Levels => _files.Values.Where(f => Path.GetExtension(f) == LevelFile.Extension);
        public string? Find(string name, string extension) => _files.GetValueOrDefault(name + extension);

        public void Dispose()
        {
            LevelDocument.PieceSources = _pieces;
            LevelDocument.EntitySources = _entities;
            MeshDocument.Palettes = _palettes;
            MeshNormals.ResetForceFlat();
        }
    }
}
