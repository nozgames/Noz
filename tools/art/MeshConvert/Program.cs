//
//  MeshConvert: art made elsewhere to native NoZ files, and the tools that rig, dress, animate,
//  look at and judge them, outside the engine and the editor (the editor imports only .mesh).
//  Usage() prints every command; README.md says what each is for and which file it is in.
//
//  glb and fbx options:
//    --name <n> --kind prop|weapon|character --height <m> | --length <m> [--grip 0.25]
//    character: --strip-prefix 1 (mixamorig:Hips -> Hips) --fps 24 --clips 0 (no .anim files)
//    --materials 6 --merge 7 --cavity 0.4 --hints row,row --reference a.png,b.png --project 0|1
//    --prefer row,row --penalty 5 --over 14 --over-min-share 0.004 --passes 3 --min-region 0.003
//    --median 1 --texture-cap 512 --smooth-angle 30 --report <json> --work <dir>
//    --rows <rows.json> --palette <palette.palette> (default: art.cfg's [paths])
//
//  Exit code 0 on success, 1 without a command, 2 for an error or a check that fails, 3 for a
//  file that is not written over (Master.cs).
//

using System.Globalization;
using System.Numerics;
using System.Text.Json;
using NoZ;
using SixLabors.ImageSharp;

namespace MeshConvert;

public static partial class Program
{
    public static int Main(string[] args)
    {
        Log.ConsoleOutput = true;
        return args.Length > 0 && args[0] == "serve" ? Run(() => ServeCommand(args[1..])) : Run(args);
    }

    // One command line to its exit code: what a process runs once, and `serve` again and again
    // (Program.Serve.cs), so nothing here or below may exit the process or keep state in statics.
    public static int Run(string[] args) => Run(() => Dispatch(args));

    private static int Dispatch(string[] args)
    {
        Project.Forget();
        {
            if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
            {
                Usage();
                return args.Length == 0 ? 1 : 0;
            }
            return args[0] switch
            {
                "glb" => Glb(args[1..]),
                "fbx" => Glb(args[1..], fbx: true),
                "fbx-info" => FbxInfoCommand(args[1..]),
                "stats" => Stats(args[1..]),
                "render" => RenderCommand(args[1..]),
                "icon" => IconCommand(args[1..]),
                "weapon-icon" => WeaponIconCommand(args[1..]),
                "sprite-render" => SpriteRenderCommand(args[1..]),
                "clip" => ClipCommand(args[1..]),
                "anim-diff" => AnimDiffCommand(args[1..]),
                "roundness" => RoundnessCommand(args[1..]),
                "picture-box" => PictureBoxCommand(args[1..]),
                "front-check" => FrontCheckCommand(args[1..]),
                "arms" => ArmsCommand(args[1..]),
                "hand" => HandCommand(args[1..]),
                "pose" => PoseCommand(args[1..]),
                "rig" => RigCommand(args[1..]),
                "garment" => GarmentCommand(args[1..]),
                "measure" => MeasureCommand(args[1..]),
                "accept" => AcceptCommand(args[1..]),
                "weights" => WeightsCommand(args[1..]),
                "move" => MoveCommand(args[1..]),
                "gradient" => GradientCommand(args[1..]),
                "close" => CloseCommand(args[1..]),
                "planar" => PlanarCommand(args[1..]),
                "weld" => WeldCommand(args[1..]),
                "islands" => IslandsCommand(args[1..]),
                "surface" => SurfaceCommand(args[1..]),
                "join" => JoinCommand(args[1..]),
                "shade" => ShadeCommand(args[1..]),
                "gate" => GateCommand(args[1..]),
                "concept" => ConceptCommand(args[1..]),
                "judge" => JudgeCommand(args[1..]),
                "silhouettes" => SilhouettesCommand(args[1..]),
                _ => throw new ArgumentException($"unknown command {args[0]} (glb, fbx, fbx-info, clip, rig, garment, measure, stats, render, icon, weapon-icon, sprite-render, roundness, picture-box, front-check, accept, weights, move, gradient, close, planar, weld, surface, join, shade, gate, concept, judge, silhouettes)"),
            };
        }
    }

    private static int Run(Func<int> command)
    {
        try
        {
            return command();
        }
        catch (Exception e) when (e is ArgumentException or InvalidDataException or NotSupportedException or IOException or KdlException or FormatException or UnknownImageFormatException)
        {
            Log.Error(e.Message);
            return 2;
        }
        catch (RefusedException e)
        {
            // A hand-edited master a regenerating command would write, or a generator onto a file
            // that exists (Master.cs): nothing written.
            Log.Error(e.Message);
            return Master.Exit;
        }
    }

    private static void Usage() => Log.Info(
        "MeshConvert glb <in.glb> <out.mesh> [--name n] [--kind prop|weapon|character] [--height m | --length m --grip 0.25] [--materials 6] " +
        "[--merge 7] [--cavity 0.4] [--hints rows] [--large-accents 0|1] [--reference pngs] [--project 0|1] [--report json] ...\n" +
        "MeshConvert fbx <in.fbx> <out.mesh> [glb's options]   (a static FBX model, its polygons kept; render takes an .fbx and --modes wire too)\n" +
        "    glb, fbx: " + Paint.Usage + " | --paint @<file> (a rule a line)\n" +
        "    glb, fbx: " + Cut.Usage + "; --view front|left|back|right (the side of the character its one picture showed)\n" +
        "MeshConvert fbx-info <in.fbx>\n" +
        "MeshConvert stats <file.mesh> [--json out.json]\n" +
        "MeshConvert render <in.glb|in.fbx|in.mesh> <out_prefix> [--size 512] [--modes textured,clay,wire] [--views a,b,c,d,t] [--palette p]\n" +
        "MeshConvert render <model> [<model> ...] --sheet <png> [--labels a,b] [--tiles <prefix>] [--modes ...] [--views ...] [--size 320] [--close \"<box|point> [views]; ...\"]   (one labelled picture; RESULT {json})\n" +
        "    render: --views " + Render.ViewsText + " (or front, right, back, left, front34, back34, top); default a,b,c,d,t\n" +
        "    render: <model>@x,y,z[,yaw] or <model>@<box.json> placed together as one scene (an unfitted item on a body); --box x0,y0,z0,x1,y1,z1 or --at x,y,z [--span 0.1]: a close-up there (only what is near drawn);\n" +
        "            --close: close-up rows under each model's rows (a box x0,y0,z0,x1,y1,z1 or a point x,y,z[,span], its own views), several apart by ;\n" +
        "            a point may be a landmark of the first model (measure <body> landmarks): --at ear_tip_l --span 0.2, --close \"eye_l,0.12 front,left\"\n" +
        "            a kit is drawn as composed (the body under its items, the items); --pose <name> | --clip <name>@<frame> [--poses <file>]: every rigged\n" +
        "            .mesh, worn item or kit of the call posed (its landmarks too): render guard.mesh --sheet head.png --close \"head_top,0.3 front,left,front34\" --pose squat\n" +
        "    render: --range 8,15,20 [--views front,front34] [--fov 74] [--screen 1440] [--eye 1.5625] [--ground 154,136,126]: the models side by side as the\n" +
        "            game shows them at those distances (true size on a --screen px tall screen, --fov degrees vertical, eye --eye m above the floor), a row a\n" +
        "            distance, drawn straight onto the ground colour (nothing cut from a backdrop); one --modes (default textured)\n" +
        "            --front +x|-x|+z|-z: an .fbx/.glb turned so that side faces +z, its views those of its converted .mesh\n" +
        "MeshConvert icon <icon.png> <name|out.sprite> [--pixels 256|WxH] [--ppu 256] [--tolerance 0.5] [--alphamax 1] [--turdsize 16] [--simplify 0.25] [--fit 0.1] [--dir assets/texture/ui]\n" +
        "MeshConvert weapon-icon <weapon.mesh> <name|out.sprite> [--view side|left|top] [--props all|a,b] [--attach part.mesh@mount,...] [--pixels 512x238] [--margin 8] [--png out.png] [--dir assets/texture/ui] [icon's trace options]\n" +
        "MeshConvert sprite-render <x.sprite> <out.png> [--size 256]\n" +
        "MeshConvert roundness <in.glb|in.mesh> [--json out.json]\n" +
        "MeshConvert " + PictureBoxUsage + "\n" +
        "MeshConvert " + FrontCheckUsage + "   (which --front the pictures say)\n" +
        BodyKeysUsage + BodyGuideUsage + ConceptUsage + JudgeUsage +
        RigUsage + "MeshConvert garment: worn items and kits" + (char)10 + GarmentUsage + GarmentTryUsage + MeasureUsage + InPlaceUsage + PlanarUsage + "\n" + WeldUsage + "\n" + SurfaceUsage + "\n" + Close.Usage + Join.Usage + "\n" + ShadeUsage + "\n" + GateUsage + "\n" + RigFixUsage);

    // An item's box on the body from its "in place" pictures (PictureBox.cs).
    private static int PictureBoxCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count > 0) throw new ArgumentException($"picture-box: {PictureBoxUsage}");
        var height = Num(opts, "height", 0);
        var threshold = Num(opts, "threshold", PictureBox.DefaultThreshold);
        var pairs = new List<(string, string, string)>();
        var skip = Take(opts, "skip") is { } skipped ? List(skipped) : [];
        foreach (var name in skip)
            if (!PictureBox.Views.Contains(name)) throw new ArgumentException($"picture-box --skip {name}: {string.Join(", ", PictureBox.Views)}");
        foreach (var view in PictureBox.Views)
        {
            if (Take(opts, view) is not { } pair) continue;
            if (skip.Contains(view)) continue;
            var files = List(pair);
            if (files.Count != 2) throw new ArgumentException($"picture-box --{view} <item.png>,<body.png>, not `{pair}`");
            foreach (var f in files)
                if (!File.Exists(f)) throw new ArgumentException($"picture-box --{view}: no {f}");
            pairs.Add((view, files[0], files[1]));
        }
        var json = Take(opts, "json");
        var png = Take(opts, "png");
        if (opts.Count > 0) throw new ArgumentException($"unknown option(s): {string.Join(", ", opts.Keys.Select(k => "--" + k))}");
        var result = PictureBox.Run(height, pairs, threshold, json, png, text => Log.Info("[picture-box] " + text));
        Log.Info($"RESULT {result.ToJsonString()}");
        return 0;
    }

    // Which side of a model its pictures show: the --front (FrontCheck.cs).
    private static int FrontCheckCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count < 2) throw new ArgumentException(FrontCheckUsage);
        if (!File.Exists(positional[0])) throw new ArgumentException($"front-check: no {positional[0]}");
        var pictures = new List<(string, string)>();
        foreach (var arg in positional.Skip(1))
        {
            var at = arg.IndexOf('=');
            var (view, path) = at > 0 && PictureBox.Views.Contains(arg[..at]) ? (arg[..at], arg[(at + 1)..]) : ("front", arg);
            if (!File.Exists(path)) throw new ArgumentException($"front-check: no {path}");
            pictures.Add((view, path));
        }
        var threshold = Num(opts, "threshold", PictureBox.DefaultThreshold);
        var png = Take(opts, "png");
        if (opts.Count > 0) throw new ArgumentException($"unknown option(s): {string.Join(", ", opts.Keys.Select(k => "--" + k))}");
        var result = FrontCheck.Run(positional[0], pictures, threshold, png, text => Log.Info("[front-check] " + text));
        Log.Info($"RESULT {result.ToJsonString()}");
        return 0;
    }

    private const string FrontCheckUsage = "front-check <model.fbx|.glb|.mesh> [front|left|back|right=]<picture.png> ... [--png check.png] [--threshold 40]";

    private const string PictureBoxUsage = "picture-box --height <m> --front <item.png>,<body.png> [--left ...] [--back ...] [--right ...] [--skip back,left] [--json box.json] [--png check.png] [--threshold 40]   (a view showing only part of the item is left out of the box, and said so)";

    private static int RoundnessCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 1) throw new ArgumentException("roundness <in.glb|in.mesh>");
        if (!File.Exists(positional[0])) throw new ArgumentException($"no {positional[0]}");
        var json = Take(opts, "json");
        if (opts.Count > 0) throw new ArgumentException($"unknown option(s): {string.Join(", ", opts.Keys.Select(k => "--" + k))}");
        var r = Roundness.MeasureFile(positional[0]);
        Log.Info(Roundness.Describe(r));
        Log.Info($"ROUNDNESS {r.ToJsonString()}");
        if (json != null) File.WriteAllText(json, r.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }

    private static int FbxInfoCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 1 || opts.Count > 0) throw new ArgumentException("fbx-info <in.fbx>");
        if (!File.Exists(positional[0])) throw new ArgumentException($"no {positional[0]}");
        Log.Info(Fbx.FbxInfo.Describe(positional[0]));
        return 0;
    }

    // glb, and fbx (the same conversion from the other reader).
    private static int Glb(string[] args, bool fbx = false)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 2) throw new ArgumentException(fbx ? "fbx <in.fbx> <out.mesh>" : "glb <in.glb> <out.mesh>");
        var o = new ConvertOptions { Glb = fbx ? "" : positional[0], Fbx = fbx ? positional[0] : "", Out = positional[1] };
        if (!File.Exists(positional[0])) throw new ArgumentException($"no {positional[0]}");
        o.Name = Take(opts, "name") ?? Path.GetFileNameWithoutExtension(o.Out);
        o.Kind = Take(opts, "kind") ?? o.Kind;
        o.Height = Num(opts, "height", o.Height);
        o.Length = Num(opts, "length", o.Length);
        o.Grip = Num(opts, "grip", o.Grip);
        o.Orient = Take(opts, "orient") ?? o.Orient;
        o.Front = Take(opts, "front") ?? o.Front;
        o.StripPrefix = Num(opts, "strip-prefix", 0) != 0;
        o.Fps = Num(opts, "fps", o.Fps);
        o.Clips = Num(opts, "clips", 1) != 0;
        o.Materials = (int)Num(opts, "materials", o.Materials);
        o.Merge = Num(opts, "merge", o.Merge);
        o.Cavity = Num(opts, "cavity", o.Cavity);
        o.Penalty = Num(opts, "penalty", o.Penalty);
        o.Over = (int)Num(opts, "over", o.Over);
        o.OverMinShare = Num(opts, "over-min-share", o.OverMinShare);
        o.Passes = (int)Num(opts, "passes", o.Passes);
        o.MinRegion = Num(opts, "min-region", o.MinRegion);
        o.Median = (int)Num(opts, "median", o.Median);
        o.TextureCap = (int)Num(opts, "texture-cap", o.TextureCap);
        o.SmoothAngle = Num(opts, "smooth-angle", o.SmoothAngle);
        o.Project = Num(opts, "project", 0) != 0;
        o.Hints = List(Take(opts, "hints"));
        o.LargeAccents = Num(opts, "large-accents", 0) != 0;
        o.Prefer = List(Take(opts, "prefer"));
        o.Reference = List(Take(opts, "reference")).Select(Path.GetFullPath).ToList();
        o.Report = Take(opts, "report") ?? "";
        o.Work = Take(opts, "work") ?? "";
        o.Paint = PaintRules(Take(opts, "paint") ?? "");
        o.Cut = RuleFile(Take(opts, "cut") ?? "", "--cut");
        o.View = Take(opts, "view") ?? o.View;
        var replace = Num(opts, "replace", 0) != 0;
        o.Rows = Take(opts, "rows") ?? Project.Current.PaletteRows ?? "";
        o.Palette = Take(opts, "palette") ?? Project.Current.Palette;
        if (opts.Count > 0) throw new ArgumentException($"unknown option(s): {string.Join(", ", opts.Keys.Select(k => "--" + k))}");
        // Never onto a file that exists under a project's assets (the mesh, a character's clips <out folder>/<name>/*.anim) unless replaced on purpose; a draft elsewhere is written over.
        Master.Exists(o.Out, fbx ? "fbx" : "glb", replace);
        var clipsDir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(o.Out))!, o.Name);
        if (o.Kind == "character" && o.Clips && Directory.Exists(clipsDir))
            foreach (var anim in Directory.GetFiles(clipsDir, "*.anim")) Master.Exists(anim, fbx ? "fbx" : "glb", replace);
        if (o.Rows.Length > 0 && !File.Exists(o.Rows)) throw new ArgumentException($"no palette rows at {o.Rows} (--rows, or {Project.FileName} [paths] palette_rows)");
        if (!File.Exists(o.Palette)) throw new ArgumentException($"no palette at {o.Palette} (--palette, or {Project.FileName} [paths] palette)");
        if (o.Work.Length > 0) Directory.CreateDirectory(o.Work);
        var result = Converter.Run(o);
        Log.Info($"RESULT {result.ToJsonString()}");
        return 0;
    }

    // --paint's rules as given, or from a file (@<file>: a rule a line, or `;` between them; `//`
    // starts a comment), so a model's rules can be kept beside it.
    private static string PaintRules(string value) => RuleFile(value, "--paint");

    private static string RuleFile(string value, string option)
    {
        if (!value.StartsWith('@')) return value;
        var path = value[1..];
        if (!File.Exists(path)) throw new ArgumentException($"{option}: no {path}");
        var rules = File.ReadAllLines(path).Select(line => line.IndexOf("//", StringComparison.Ordinal) is >= 0 and var at ? line[..at] : line);
        return string.Join(';', rules.Select(r => r.Trim()).Where(r => r.Length > 0));
    }

    // Parity checks: how far apart two clips of one character pose its joints.
    private static int AnimDiffCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 3 || opts.Count > 0) throw new ArgumentException("anim-diff <character.mesh> <a.anim> <b.anim>");
        var bones = Rig.RigMath.ReadBones(positional[0]);
        var a = Rig.RigMath.ReadAnim(positional[1]);
        var b = Rig.RigMath.ReadAnim(positional[2]);
        var (max, at, bone, mean) = Rig.RigMath.AnimDistance(bones, positional[1], positional[2]);
        Log.Info($"RESULT {{\"max_mm\":{max * 1000:0.###},\"frame\":{at},\"bone\":\"{bone}\",\"mean_mm\":{mean * 1000:0.###}," +
                 $"\"end\":[{a.End},{b.End}],\"fps\":[{a.Fps},{b.Fps}],\"root_speed\":[{a.RootSpeed:0.####},{b.RootSpeed:0.####}]}}");
        return 0;
    }

    private static int Stats(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 1) throw new ArgumentException("stats <file.mesh>");
        var json = Take(opts, "json");
        var stats = MeshText.Read(positional[0]).Stats();
        var text = stats.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        if (json != null) File.WriteAllText(json, text);
        Log.Info(text);
        return 0;
    }

    private static int RenderCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        var opts0 = opts.Keys.ToHashSet();
        var optsViews = opts.TryGetValue("views", out var vv) ? vv : null;
        var sheet = Take(opts, "sheet");
        // Models placed together (<model>@x,y,z): one scene, drawn as one model.
        if (positional.Count(p => Render.Placed(p).At != null) > 0)
        {
            var models = positional.Where(p => Render.Placed(p).At != null || (sheet != null && File.Exists(p))).ToList();
            var rest = positional.Except(models).ToList();
            positional = [string.Join('|', models), .. rest];
        }
        if (sheet == null && positional.Count != 2) throw new ArgumentException("render <in.glb|in.mesh> <out_prefix>, or render <model> [<model> ...] --sheet <png>, or models placed together: render <a.mesh>@x,y,z <b.mesh>@x,y,z ... --sheet <png>");
        if (sheet != null && positional.Count == 0) throw new ArgumentException("render <model> [<model> ...] --sheet <png>");
        foreach (var input in sheet != null ? positional : positional.Take(1))
            foreach (var one in input.Split('|'))
                if (!File.Exists(Render.Placed(one).Path)) throw new ArgumentException($"no {Render.Placed(one).Path}");
        var options = new Render.Options
        {
            Front = Take(opts, "front"),
            Pose = Take(opts, "pose"),
            Clip = Take(opts, "clip"),
            PosesFile = Take(opts, "poses"),
            Bare = Take(opts, "props") == "0",
            Islands = Take(opts, "islands") is { } islands ? float.Parse(islands, CultureInfo.InvariantCulture) : null,
        };
        if (Take(opts, "box") is { } boxText)
        {
            var n = List(boxText).Select(w => float.Parse(w, CultureInfo.InvariantCulture)).ToArray();
            if (n.Length != 6) throw new ArgumentException("--box x0,y0,z0,x1,y1,z1");
            options.Box = (Vector3.Min(new Vector3(n[0], n[1], n[2]), new Vector3(n[3], n[4], n[5])), Vector3.Max(new Vector3(n[0], n[1], n[2]), new Vector3(n[3], n[4], n[5])));
        }
        // A landmark of the first model (measure <body> landmarks) where a point is asked.
        Vector3? Landmark(string word)
        {
            if (word.Length == 0 || !char.IsLetter(word[0])) return null;
            var first = positional[0].Split('|')[0];
            var (marks, missing) = Landmarks.Find(MeasureMesh.Load(first, options.Pose, options.Clip, options.PosesFile));
            return marks.FirstOrDefault(x => x.Name == word)?.At
                   ?? throw new ArgumentException($"no landmark {word} on {Render.Placed(first).Path} (it has {string.Join(", ", marks.Select(x => x.Name))}" +
                                                  (missing.Count > 0 ? $"; missing: {string.Join("; ", missing)}" : "") + ")");
        }
        if (Take(opts, "at") is { } atText)
        {
            var at = Landmark(atText) ?? Vec(atText, "--at");
            var span = (float)Num(opts, "span", 0.1);
            options.Box = (at - new Vector3(0.5f * span), at + new Vector3(0.5f * span));
        }
        else if (opts.ContainsKey("span")) throw new ArgumentException("--span goes with --at x,y,z");
        var size = (int)Num(opts, "size", sheet != null ? 320 : 512);
        if (size < 32) throw new ArgumentException("--size: at least 32");
        var modes = List(Take(opts, "modes") ?? "textured,clay");
        if (modes.Count == 0 || modes.Any(m => m is not ("textured" or "clay" or "wire" or "islands"))) throw new ArgumentException("--modes: textured, clay, wire, islands");
        var views = RenderViews(Take(opts, "views") ?? string.Join(',', Render.DefaultViews), "--views");
        var closes = new List<Render.Close>();
        if (Take(opts, "close") is { } closeText)
            foreach (var entry in closeText.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var words = entry.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var named = words[0].Split(',');
                if (Landmark(named[0]) is { } mark)
                    words[0] = FormattableString.Invariant($"{mark.X},{mark.Y},{mark.Z}") + (named.Length > 1 ? "," + named[1] : "");
                var n = Floats(words[0], words[0].Split(',').Length, "--close");
                (Vector3 Lo, Vector3 Hi) box = n.Length switch
                {
                    6 => (Vector3.Min(new Vector3(n[0], n[1], n[2]), new Vector3(n[3], n[4], n[5])), Vector3.Max(new Vector3(n[0], n[1], n[2]), new Vector3(n[3], n[4], n[5]))),
                    3 or 4 => (new Vector3(n[0], n[1], n[2]) - new Vector3(0.5f * (n.Length == 4 ? n[3] : 0.1f)), new Vector3(n[0], n[1], n[2]) + new Vector3(0.5f * (n.Length == 4 ? n[3] : 0.1f))),
                    _ => throw new ArgumentException($"--close `{entry}`: x0,y0,z0,x1,y1,z1 (a box), x,y,z[,span] or <landmark>[,span] (a point), then its views (default --views)"),
                };
                if (words.Length > 2) throw new ArgumentException($"--close `{entry}`: <box or point> [views]; close-ups apart by ;");
                closes.Add(new Render.Close(box.Lo, box.Hi, words.Length > 1 ? RenderViews(words[1], "--close") : views, $"close{closes.Count + 1}"));
            }
        var palette = Take(opts, "palette") ?? Project.Current.Palette;
        var labels = List(Take(opts, "labels"));
        var tiles = Take(opts, "tiles");
        // --range 8,15,20: the models as seen in the game at those distances (Render.Range).
        var rangeText = Take(opts, "range");
        var fov = (float)Num(opts, "fov", 74);
        var screen = (int)Num(opts, "screen", 1440);
        var eye = (float)Num(opts, "eye", 1.5625);
        var groundText = Take(opts, "ground");
        if (opts.Count > 0) throw new ArgumentException($"unknown option(s): {string.Join(", ", opts.Keys.Select(k => "--" + k))}");
        if (sheet == null)
        {
            if (labels.Count > 0 || tiles != null || closes.Count > 0) throw new ArgumentException("--labels, --tiles and --close go with --sheet");
            var stats = Render.Run(positional[0], positional[1], size, modes, palette, views, options);
            Log.Info($"STATS {stats.ToJsonString()}");
            return 0;
        }
        if (rangeText == null && (opts0.Contains("fov") || opts0.Contains("screen") || opts0.Contains("eye") || groundText != null))
            throw new ArgumentException("--fov, --screen, --eye and --ground go with --range");
        if (labels.Count == 0) labels = positional.Select(p => p.Contains('|') ? "placed together" : p).ToList() is var named && named.Any(n => n == "placed together") ? named.Select(n => n == "placed together" ? n : Path.GetFileNameWithoutExtension(n)!).ToList() : SheetLabels(positional);
        if (labels.Count != positional.Count) throw new ArgumentException($"--labels: {labels.Count} names for {positional.Count} models");
        if (rangeText != null)
        {
            var distances = List(rangeText).Select(w => float.Parse(w, CultureInfo.InvariantCulture)).ToList();
            if (distances.Count == 0 || distances.Any(d => d <= 0.5f)) throw new ArgumentException("--range: distances in m, over 0.5, e.g. 8,15,20");
            if (closes.Count > 0 || tiles != null || options.Box != null) throw new ArgumentException("--range: no --close, --tiles, --box or --at");
            if (fov is < 10 or > 150 || screen < 100) throw new ArgumentException("--fov 10..150 degrees, --screen at least 100 px");
            var ground = groundText == null ? new Vector3(154, 136, 126) / 255f : Vec(groundText, "--ground") / 255f;
            var rangeViews = optsViews == null ? ["d", "a"] : views;
            var rangeMode = modes.Count == 1 ? modes[0] : "textured";
            var ranged = Render.Range(positional, labels, sheet, distances, rangeViews, rangeMode, palette, fov, screen, eye, ground, options);
            Log.Info($"RESULT {ranged.ToJsonString()}");
            return 0;
        }
        var result = Render.Sheet(positional, labels, sheet, size, modes, views, palette, tiles, closes, options);
        Log.Info($"RESULT {result.ToJsonString()}");
        return 0;
    }

    // --views as letters or words (front, right, back, left, front34, back34, top).
    private static List<string> RenderViews(string text, string what)
    {
        var views = List(text).Select(Render.ViewName).ToList();
        if (views.Count == 0 || views.Any(v => !Render.ViewNames.Contains(v)))
            throw new ArgumentException($"{what}: {string.Join(", ", Render.ViewNames)} ({Render.ViewsText}), or {string.Join(", ", Render.ViewWords.Keys)}");
        return views;
    }

    // A row's name: the file's name; where two models share it, with the folder it is in.
    private static List<string> SheetLabels(List<string> inputs)
    {
        var names = inputs.Select(Path.GetFileNameWithoutExtension).Select(n => n!).ToList();
        return names.Select((n, i) => names.Count(m => m == n) > 1
            ? $"{Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath(inputs[i])))}/{n}" : n).ToList();
    }

    private static int IconCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 2) throw new ArgumentException("icon <icon.png> <name|out.sprite>");
        if (!File.Exists(positional[0])) throw new ArgumentException($"no {positional[0]}");
        var o = TraceOptions(opts);
        o.Pixels = Take(opts, "pixels");
        var replace = Num(opts, "replace", 0) != 0;
        var sprite = SpritePath(positional[1], opts);
        if (opts.Count > 0) throw new ArgumentException($"unknown option(s): {string.Join(", ", opts.Keys.Select(k => "--" + k))}");
        Master.Exists(sprite, "icon", replace);
        var (stats, points, w, h) = Icon.IconTrace.Run(positional[0], sprite, o);
        Log.Info($"{sprite}: {stats.Contours} contours ({stats.Holes} holes), {points} Bezier points -> {stats.Anchors} anchors " +
                 $"({stats.Curved} curved), max error {stats.ErrorPx:0.000} px, canvas {w}x{h} px");
        return 0;
    }

    // The tracer's options (icon, weapon-icon), without --pixels.
    private static Icon.IconOptions TraceOptions(Dictionary<string, string> opts) => new()
    {
        Ppu = (int)Num(opts, "ppu", Icon.SpriteWriter.DefaultPpu),
        Tolerance = Num(opts, "tolerance", 0.5),
        AlphaMax = Num(opts, "alphamax", 1.0),
        TurdSize = (int)Num(opts, "turdsize", 16),
        Simplify = Num(opts, "simplify", 0.25),
        Fit = Num(opts, "fit", 0.1),
    };

    // name -> <--dir, else art.cfg's icons, else assets/texture/ui>/name.sprite; a path ending in .sprite as given.
    private static string SpritePath(string name, Dictionary<string, string> opts)
    {
        var dir = Take(opts, "dir") ?? Project.Current.Icons;
        return Path.GetFullPath(name.EndsWith(".sprite", StringComparison.OrdinalIgnoreCase) ? name : Path.Combine(dir, name + ".sprite"));
    }

    private static int WeaponIconCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 2) throw new ArgumentException("weapon-icon <weapon.mesh> <name|out.sprite>");
        if (!File.Exists(positional[0])) throw new ArgumentException($"no {positional[0]}");
        var o = new Icon.WeaponIconOptions
        {
            View = Take(opts, "view") ?? "side",
            Margin = Num(opts, "margin", 8),
            Props = List(Take(opts, "props")),
            Attach = List(Take(opts, "attach")),
            HideBones = List(Take(opts, "hide-bones")),
        };
        if (!Icon.WeaponIcon.Views.Contains(o.View)) throw new ArgumentException($"--view {o.View}: {string.Join(", ", Icon.WeaponIcon.Views)}");
        if (Take(opts, "pixels") is { } pixels)
        {
            var (w, h) = Icon.IconTrace.ParsePixels(pixels, o.Width, o.Height);
            if (w < 16 || h < 16) throw new ArgumentException($"--pixels {pixels}: at least 16x16");
            (o.Width, o.Height) = (w, h);
        }
        var png = Take(opts, "png");
        var trace = TraceOptions(opts);
        var replace = Num(opts, "replace", 0) != 0;
        var sprite = SpritePath(positional[1], opts);
        if (opts.Count > 0) throw new ArgumentException($"unknown option(s): {string.Join(", ", opts.Keys.Select(k => "--" + k))}");
        Master.Exists(sprite, "weapon-icon", replace);
        var (stats, points, triangles, notes) = Icon.WeaponIcon.Run(positional[0], sprite, png, o, trace);
        foreach (var note in notes) Log.Info(note);
        if (png != null) Log.Info($"silhouette: {Path.GetFullPath(png)}");
        Log.Info($"{sprite}: {triangles} triangles, {o.View} view -> {stats.Contours} contours ({stats.Holes} holes), {points} Bezier points -> " +
                 $"{stats.Anchors} anchors ({stats.Curved} curved), max error {stats.ErrorPx:0.000} px, canvas {o.Width}x{o.Height} px");
        return 0;
    }

    private static int SpriteRenderCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 2) throw new ArgumentException("sprite-render <x.sprite> <out.png>");
        if (!File.Exists(positional[0])) throw new ArgumentException($"no {positional[0]}");
        var size = (int)Num(opts, "size", 256);
        if (opts.Count > 0) throw new ArgumentException($"unknown option(s): {string.Join(", ", opts.Keys.Select(k => "--" + k))}");
        var (w, h) = Icon.SpriteRaster.Render(positional[0], positional[1], size);
        Log.Info($"wrote {positional[1]} ({w}x{h})");
        return 0;
    }

    private static (List<string> Positional, Dictionary<string, string> Options) Parse(string[] args)
    {
        var positional = new List<string>();
        var options = new Dictionary<string, string>();
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i].StartsWith("--", StringComparison.Ordinal))
            {
                if (i + 1 >= args.Length) throw new ArgumentException($"{args[i]} needs a value");
                options[args[i][2..]] = args[++i];
            }
            else positional.Add(args[i]);
        }
        return (positional, options);
    }

    private static bool? Flag(Dictionary<string, string> opts, string key)
    {
        var text = Take(opts, key);
        return text == null ? null : text is "1" or "true" ? true : text is "0" or "false" ? false : throw new ArgumentException($"--{key} 1|0");
    }

    private static string? Take(Dictionary<string, string> opts, string key) => opts.Remove(key, out var v) ? v : null;

    private static double Num(Dictionary<string, string> opts, string key, double fallback)
    {
        var v = Take(opts, key);
        if (v == null) return fallback;
        return double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : throw new ArgumentException($"--{key} {v}: not a number");
    }

    private static List<string> List(string? value) =>
        string.IsNullOrWhiteSpace(value) ? [] : value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
}
