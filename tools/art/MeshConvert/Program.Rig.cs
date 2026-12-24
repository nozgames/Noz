//
//  `MeshConvert rig ...`: the command line of the auto-rig (AutoRig/, README "Auto-rig").
//

using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using NoZ;

namespace MeshConvert;

public static partial class Program
{
    private const string RigUsage =
        "MeshConvert rig <in.mesh> [<out.mesh>] [--template human] [--height m] [--fingers n] [--extra ears] [--refit 1] [--recipe file] [--report json] [--check 0] [--start-over 1]\n" +
        "  (rigged again from its recipe; a mesh rigged without one is a hand-edited master, refused (exit 3) unless --start-over 1: its weights change in place, MeshConvert weights / rig weight assign|smooth|blend|mirror|copy)\n" +
        "MeshConvert rig accept <rigged.mesh> [--work <folder>]   (= MeshConvert accept: the rig's recipe removed; in place only from then on)\n" +
        "MeshConvert rig joint <rigged.mesh> <Joint> set <x> <y> <z> | nudge <dx> <dy> <dz> | lock | unlock | snap | along <A> <B> <0..1> | height <y>  [--mirror 1] [--apply 0]\n" +
        "MeshConvert rig extra <rigged.mesh> add <Name> --parent <Bone> --points \"x y z; ...\" | move <Name> <i> <x> <y> <z> | blend <Name> <share> | remove <Name> | find ears | list  [--mirror 1]\n" +
        "MeshConvert rig weight <rigged.mesh> bone <Bone> [--reach --falloff --smooth --priority] | region --only \"Bones\" --select \"...\" | assign --bone <Bone> --select \"...\" | smooth --select \"...\" | blend --bone <Bone> --width <m> | mirror | list | remove bone|region|edit <i>\n" +
        "MeshConvert rig section <mesh> --y <height> | --joint <Bone> | --at \"x y z\" --normal \"x y z\"  [--json file]\n" +
        "MeshConvert rig limb <rigged.mesh> <JointA|x,y,z> <JointB|x,y,z> [--steps 20] [--json file]\n" +
        "MeshConvert rig joints <rigged.mesh> [--json file]\n" +
        "MeshConvert rig shoulders <rigged.mesh>   (where each upper arm's joint sits in its shoulder)\n" +
        "MeshConvert rig doctor <rigged.mesh> [--poses file] [--clips 0] [--check 0] [--crops dir] [--joint \"Bone ...\"] [--top 12] [--json file] [--sheet png] [--table 1]   (every joint's worst case over the poses and the mesh's clips; exit code 2 when a fault fails)\n" +
        "MeshConvert rig tune <rigged.mesh> [--joint \"Bone ...\"] [--knobs \"above blend reach place\"] [--clips-from character.mesh] [--hard guard|report] [--seconds 120] [--write 1] [--json file] [--sheet png]   (settings at a joint tried against the doctor; exit code 2 while it still fails)\n" +
        "MeshConvert rig twist|faces|through|feet|heft|rings|flicker <rigged.mesh> ...   (what the eye sees on the posed character; each alone prints its usage; README \"Scoring a posed character\")\n" +
        "MeshConvert rig score <rigged.mesh> [--against <mesh | git rev>] [--sheet png]   (all of them, before and after, row by row)\n" +
        "MeshConvert rig fix <rigged.mesh> faces|through <rank> [--plan 1]   (a ranked patch fixed in place through gate; README \"Fixing by the score\")\n" +
        "MeshConvert rig ready <rigged.mesh> [--game foot_run.json] [--all 1]   (the character's checklist: PASS, FAIL or LOOK a row, worst first; README \"Is a character ready\")\n" +
        "MeshConvert rig ready look|waive <rigged.mesh> <row id> ...   (somebody's look at a LOOK row, a waiver of a row: recorded against the files' hash)\n" +
        "MeshConvert rig check <rigged.mesh> [--json file]   (exit code 2 when a rule fails)\n" +
        "MeshConvert rig pose <rigged.mesh> [--poses file] [--json file] [--sheet png] [--stretch png]\n" +
        "MeshConvert rig compare <before.json> <after.json>   (two `rig pose --json` runs)\n" +
        "MeshConvert rig rom <rigged.mesh> [--poses file] [--name rom] [--fps 2] [--json file] [--editor-script file]   (the test poses as one clip of the mesh: a pose a frame, one marker a pose named after it)\n" +
        "MeshConvert rig painted <rigged.mesh> [--select \"...\"] [--json file]   (the weights painted by hand that every rig run keeps: how many, which bones, where)\n" +
        "MeshConvert rig unpaint <rigged.mesh> [--select \"...\"] [--apply 0]   (drop painted weights there, everywhere without --select: the recipe's weights again)\n" +
        "  every run that rigs (rig, joint, extra, weight, tune --write 1) keeps weights painted by hand; --painted keep|replace on a mesh rigged before the marks (exit code 3 until told)\n" +
        "MeshConvert rig carry <from rigged.mesh> <into.mesh> [--out mesh] [--tolerance 0.0005] [--force 1]   (the bones and weights into a file with the same vertices; the rest of it is kept)\n" +
        "MeshConvert rig shot <rigged.mesh> --view <name> --out <png> [--mode plain|weights|stretch|bone:<Bone>] [--pose <name> | --clip <name|file.anim> --frame <n>] [--labels none|main|all] [--wire 1] [--bones 0] [--size WxH]\n" +
        "MeshConvert rig sheet <rigged.mesh> --kind rest|pose|weights|closeups|stretch|shoulders|clip --out <png> [--poses file] [--against <other rigged.mesh> --labels \"before after\"] [--clip <name|file.anim> --view <name> --frames 8 --range first-last]\n" +
        "MeshConvert rig bench biped|[<name>=]<mesh> ... --dir <work dir> [--json file] [--poses file]   (the auto-rig from nothing on each; a rigged mesh is stripped first and its own rig is the reference)\n" +
        "MeshConvert rig biped <out.mesh> [--height 1.7] [--cell 0.015] [--arms-down 45] [--joints json]   (a generated A-posed figure with known joints)\n" +
        "MeshConvert rig template <skeleton.glb> <model.glb> <out.rig> [--name human] [--prefix mixamorig:]\n" +
        "MeshConvert rig weight <rigged.mesh> copy | fit | diff --from <reference.mesh> ...   (weights from a rigged reference; `rig weight` alone lists them)\n" +
        "MeshConvert rig versus [<label>=]<rigged.mesh> ... --out <png> [--group shoulders|chest|hips|knees|neck|elbows|body] [--shots \"pose:view, ...\"] [--mode stretch|plain|weights]";

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // Exit codes of every rig command: 0 done (and no rule fails), 2 a rule fails (doctor, check), 1 an error.
    private static int RigCommand(string[] args)
    {
        try
        {
            return RigDispatch(args);
        }
        catch (Exception e) when (e is ArgumentException or InvalidDataException or NotSupportedException or IOException or KdlException or FormatException)
        {
            Log.Error(e.Message);
            return 1;
        }
        catch (RigPaintedException e)
        {
            // Weights that may be painted by hand and can't be told from the tool's: nothing written, the run has to say.
            Log.Error(e.Message);
            return RigPaintedExit;
        }
    }

    private const int RigPaintedExit = 3;

    // --painted keep|replace (absent: the default rule, keep what was painted since the last run).
    private static PaintedMode PaintedOption(Dictionary<string, string> opts) => Take(opts, "painted") switch
    {
        null => PaintedMode.Default,
        "keep" => PaintedMode.Keep,
        "replace" => PaintedMode.Replace,
        var other => throw new ArgumentException($"--painted {other}: keep (weights painted by hand stay; on a mesh without marks, those that differ from what the recipe gives) or replace (the recipe's weights everywhere)"),
    };

    private static int RigDispatch(string[] args)
    {
        if (args.Length == 0) throw new ArgumentException(RigUsage);
        return args[0] switch
        {
            "template" => RigTemplateCommand(args[1..]),
            "shot" => RigShotCommand(args[1..]),
            "sheet" => RigSheetCommand(args[1..]),
            "joint" => RigJointCommand(args[1..]),
            "extra" => RigExtraCommand(args[1..]),
            "weight" => RigWeightCommand(args[1..]),
            "section" => RigSectionCommand(args[1..]),
            "limb" => RigLimbCommand(args[1..]),
            "joints" => RigJointsCommand(args[1..]),
            "shoulders" => RigShouldersCommand(args[1..]),
            "doctor" => RigDoctorCommand(args[1..]),
            "twist" => RigTwistCommand(args[1..]),
            "faces" => RigFacesCommand(args[1..]),
            "through" => RigThroughCommand(args[1..]),
            "feet" => RigFeetCommand(args[1..]),
            "heft" => RigHeftCommand(args[1..]),
            "carriage" => RigCarriageCommand(args[1..]),
            "outline" => RigOutlineCommand(args[1..]),
            "rings" => RigRingsCommand(args[1..]),
            "arms" => RigArmsCommand(args[1..]),
            "flicker" => RigFlickerCommand(args[1..]),
            "score" => RigScoreCommand(args[1..]),
            "fix" => RigFixCommand(args[1..]),
            "ready" => RigReadyCommand(args[1..]),
            "tune" => RigTuneCommand(args[1..]),
            "check" => RigCheckCommand(args[1..]),
            "carry" => RigCarryCommand(args[1..]),
            "painted" => RigPaintedCommand(args[1..]),
            "unpaint" => RigUnpaintCommand(args[1..]),
            "rom" => RigRomCommand(args[1..]),
            "pose" => RigPoseCommand(args[1..]),
            "compare" => RigCompareCommand(args[1..]),
            "biped" => RigBipedCommand(args[1..]),
            "accept" => AcceptCommand(args[1..]),
            // The edits in place, as rig verbs too.
            "weights" => WeightsCommand(args[1..]),
            "move" => MoveCommand(args[1..]),
            "gradient" => GradientCommand(args[1..]),
            "bench" => RigBenchCommand(args[1..]),
            "versus" => RigVersusCommand(args[1..]),
            _ => RigRunCommand(args),
        };
    }

    private static void NoMore(Dictionary<string, string> opts)
    {
        if (opts.Count > 0) throw new ArgumentException($"unknown option(s): {string.Join(", ", opts.Keys.Select(k => "--" + k))}");
    }

    private static int RigRunCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count is < 1 or > 2) throw new ArgumentException(RigUsage);
        var o = new RigOptions
        {
            In = positional[0], Out = positional.Count > 1 ? positional[1] : positional[0],
            Template = Take(opts, "template") ?? "", Height = Num(opts, "height", 0), Digits = (int)Num(opts, "fingers", 0),
            Finders = List(Take(opts, "extra")), Refit = Num(opts, "refit", 0) != 0, RecipePath = Take(opts, "recipe"), Log = line => Log.Info(line),
            Painted = PaintedOption(opts),
        };
        var report = Take(opts, "report");
        var check = Num(opts, "check", 1) != 0;
        var startOver = Num(opts, "start-over", 0) != 0;
        NoMore(opts);
        if (!File.Exists(o.In)) throw new ArgumentException($"no {o.In}");
        // Rigged again from its recipe; a static mesh rigged in place the first time; anything else onto a file that exists only on purpose.
        if (!startOver && o.RecipePath == null && File.Exists(o.Out) && !File.Exists(AutoRigger.RecipePathFor(o.Out)))
        {
            var sameFile = string.Equals(Path.GetFullPath(o.In), Path.GetFullPath(o.Out), StringComparison.OrdinalIgnoreCase);
            var rigged = RigFile.Read(o.Out).HasBones;
            if (rigged) throw new RefusedException(Master.Message(o.Out, "rig", $"no rig recipe {Path.GetFileName(AutoRigger.RecipePathFor(o.Out))}"));
            if (!sameFile) Master.Exists(o.Out, "rig", false, $"MeshConvert rig {o.In} {o.Out} --start-over 1");
        }
        var result = AutoRigger.Run(o);
        foreach (var note in result.Notes) Log.Warning(note);
        Log.Info($"wrote {o.Out} ({result.Bones.Count} bones, {result.Recipe.Digits} digits a hand, {result.Seconds:0.0} s) and {result.RecipePath}");
        if (Garment.GarmentFiles.WornItemsNote(o.Out) is { } worn) { Log.Info(worn); result.Report["wornItems"] = worn; }
        if (check)
        {
            var rig = Rigged.Load(o.Out);
            var rules = RigCheck.Run(rig);
            result.Report["check"] = RigCheck.Json(rig, rules);
            Log.Info(RigCheck.Table(rules).TrimEnd());
        }
        if (report != null) File.WriteAllText(report, result.Report.ToJsonString(Indented));
        return 0;
    }

    private static int RigTemplateCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 3) throw new ArgumentException("rig template <skeleton.glb> <model.glb> <out.rig> [--name human] [--prefix mixamorig:]");
        var name = Take(opts, "name") ?? "human";
        var prefix = Take(opts, "prefix") ?? "mixamorig:";
        var replace = Num(opts, "replace", 0) != 0;
        NoMore(opts);
        Master.Exists(positional[2], "rig template", replace);
        var skin = MeshConvert.Glb.LoadSkeleton(positional[0]);
        var model = MeshConvert.Glb.Load(positional[1]);
        var faces = new List<int[]>();
        for (var k = 0; k + 2 < model.Triangles.Count; k += 3) faces.Add([model.Triangles[k], model.Triangles[k + 1], model.Triangles[k + 2]]);
        var template = TemplateBuilder.Build(name, prefix, "Mesh2Motion human skeleton and reference mesh (https://github.com/scottpetrovic/mesh2motion-app), CC0 1.0",
            skin.Names, skin.Parents, skin.Bind, model.Positions, faces, RigTemplate.HumanGameName, RigTemplate.HumanAim);
        File.WriteAllText(positional[2], template.Write());
        Log.Info($"wrote {positional[2]}: {template.Joints.Count} joints ({template.Joints.Count(j => j.Game.Length > 0)} named for the game), {template.Measures.Count + template.Points.Count} measures");
        return 0;
    }

    private static (int W, int H) Size(string? text, int w, int h)
    {
        if (text == null) return (w, h);
        var parts = text.Split('x');
        return parts.Length == 2 && int.TryParse(parts[0], out var a) && int.TryParse(parts[1], out var b) ? (a, b) : throw new ArgumentException("--size <w>x<h>");
    }

    private static int RigShotCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 1) throw new ArgumentException(RigUsage);
        var rig = Rigged.Load(positional[0]);
        var viewName = Take(opts, "view") ?? "front";
        var output = Take(opts, "out") ?? throw new ArgumentException("--out <png>");
        var poseName = Take(opts, "pose");
        var clipName = Take(opts, "clip");
        var frame = (int)Num(opts, "frame", 0);
        var poses = PoseSet.Load(Take(opts, "poses"));
        var mode = Take(opts, "mode") ?? "plain";
        var close = !RigRender.BodyViews.Contains(viewName);
        var (w, h) = Size(Take(opts, "size"), close ? 720 : 640, close ? 720 : 800);
        var o = new ShotOptions
        {
            Width = w, Height = h, Mode = mode, Labels = Take(opts, "labels") ?? (close ? "all" : "none"),
            Wire = Num(opts, "wire", close ? 1 : 0) != 0, Bones = Num(opts, "bones", 1) != 0,
        };
        NoMore(opts);
        if (poseName != null && poseName != "rest")
        {
            var pose = poses.Find(p => p.Name == poseName) ?? throw new ArgumentException($"no pose {poseName} ({string.Join(", ", poses.Select(p => p.Name))})");
            var posed = PoseTest.Apply(rig, pose);
            o.Positions = posed.P; o.Heads = posed.Heads; o.Tails = posed.Tails;
            if (mode == "stretch") o.Scalar = PoseTest.Measure(rig, pose, posed).VertexRatio;
        }
        if (clipName != null)
        {
            if (poseName != null) throw new ArgumentException("--pose or --clip, not both");
            var play = ClipPlayback.Load(rig, ClipPlayback.Resolve(positional[0], clipName));
            if ((uint)frame >= (uint)play.Frames) throw new ArgumentException($"--frame {frame}: {clipName} has frames 0..{play.Frames - 1}");
            var posed = play.Skin(frame);
            o.Positions = posed.P; o.Heads = posed.Heads; o.Tails = posed.Tails;
            if (mode == "stretch") o.Scalar = PoseTest.Measure(rig, new PoseDef { Name = clipName }, posed, []).VertexRatio;
            poseName = $"{Path.GetFileNameWithoutExtension(clipName)}:{frame}";
        }
        o.Caption = $"{viewName}{(poseName != null ? " " + poseName : "")}{(mode != "plain" ? " " + mode : "")}";
        RigRender.Shot(rig, RigRender.NamedView(rig, viewName, o.Heads, o.Tails), o).Save(output);
        Log.Info($"wrote {output} ({w}x{h})");
        return 0;
    }

    private static int RigSheetCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 1) throw new ArgumentException(RigUsage);
        var rig = Rigged.Load(positional[0]);
        var kind = Take(opts, "kind") ?? "rest";
        var output = Take(opts, "out") ?? throw new ArgumentException("--out <png>");
        var poses = PoseSet.Load(Take(opts, "poses"));
        var against = Take(opts, "against");
        var labels = Recipe.Words(Take(opts, "labels") ?? "before after");
        var clip = Take(opts, "clip");
        var view = Take(opts, "view") ?? "threequarter";
        var frames = (int)Num(opts, "frames", 8);
        var range = Take(opts, "range");
        NoMore(opts);
        Canvas sheet;
        if (kind == "clip")
        {
            var play = ClipPlayback.Load(rig, ClipPlayback.Resolve(positional[0], clip ?? throw new ArgumentException("--kind clip: --clip <name|file.anim> [--view <name>] [--frames 8] [--range first-last]")));
            int first = 0, last = play.Frames - 1;
            if (range != null)
            {
                var ends = range.Split('-');
                if (ends.Length != 2 || !int.TryParse(ends[0], out first) || !int.TryParse(ends[1], out last) || last < first) throw new ArgumentException($"--range {range}: first-last, frames");
            }
            sheet = RigSheets.Clip(rig, play, view, frames, first, last);
        }
        else if (against != null)
        {
            if (kind != "shoulders" || labels.Count != 2) throw new ArgumentException("--against <other rigged.mesh> [--labels \"before after\"] goes with --kind shoulders: the other mesh's row over this one's");
            sheet = RigSheets.Shoulders(rig, poses, Rigged.Load(against), [.. labels]);
        }
        else sheet = RigSheets.Make(rig, kind, poses);
        sheet.Save(output);
        Log.Info($"wrote {output} ({sheet.W}x{sheet.H})");
        return 0;
    }
}
