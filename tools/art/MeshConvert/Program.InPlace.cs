//
//  The commands that change a mesh in place (InPlace.cs) and `accept` (Master.cs): what a
//  hand-edited master (an asset with no recipe beside it) is changed by. The garment and rig verbs
//  that have an in-place form come here when their item or body has no recipe (GarmentInPlace,
//  RigWeightInPlace).
//

using System.Globalization;
using System.Numerics;
using MeshConvert.AutoRig;
using MeshConvert.Garment;
using NoZ;

namespace MeshConvert;

public static partial class Program
{
    private const string InPlaceUsage =
        "MeshConvert accept <asset> [--work <folder>]   the traces of how it was built removed (recipe, source, a mirror's record, cached checks; --work: that folder too):\n" +
        "          from then on it is a hand-edited master, changed only in place (also garment accept, rig accept)\n" +
        "MeshConvert weights <mesh> set <Bone> <share> [<Bone> <share> ...] | assign <Bone> <w> [--mode replace|add] | smooth [<passes>] [--bone B]\n" +
        "          | blend <Bone> --width <m> | mirror [--from left|right] | copy --from <reference.mesh> [--only \"A B*\"] [--blend 1] [--side both] [--smooth 1]\n" +
        "          | skin [--smooth 3] [--border 2]   (a worn item: from its body's skin, the selection's border relaxed into the rest)   [--where \"<selection>\"]\n" +
        "MeshConvert move <mesh> --where \"<selection>\" [--move \"x y z\"] [--turn \"x y z\"] [--scale \"x y z\" | s]   about the selection's middle\n" +
        "MeshConvert gradient <mesh> <old>=<new> [...] | all=<new> [--where \"<selection>\"]\n" +
        "          in place: the file read as it is, only the change written; it says what changed (counts, the largest change, where)\n" +
        "          selection: all | part <n> | sphere x y z r | box x0 y0 z0 x1 y1 z1 | above <Bone|y> | below <Bone|y> | side left|right | plane x y z nx ny nz | bone <Bone> [min], joined by ;\n";

    // ---- accept ----

    private static int AcceptCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        var work = Take(opts, "work");
        NoMore(opts);
        if (positional.Count != 1) throw new ArgumentException("accept <asset> [--work <folder>]");
        return Accept(positional[0], work);
    }

    private static int Accept(string asset, string? work)
    {
        var full = Path.GetFullPath(asset);
        if (!File.Exists(full)) throw new ArgumentException($"no {full}");
        if (Worn.Read(full) is { IsKit: true }) throw new ArgumentException($"{full} is a kit: accept the body and the items it wears, not the kit");
        var before = File.ReadAllBytes(full);
        var meta = File.Exists(full + ".meta") ? File.ReadAllBytes(full + ".meta") : null;
        var removed = new List<string>();
        foreach (var trace in Master.Traces(full))
        {
            if (Directory.Exists(trace))
            {
                var (bytes, files) = Master.Size(trace);
                Directory.Delete(trace, true);
                removed.Add($"{Path.GetFileName(trace)}/ ({files} files, {bytes / 1024.0:0} KB)");
            }
            else
            {
                File.Delete(trace);
                removed.Add(Path.GetFileName(trace));
            }
        }
        if (work != null)
        {
            var folder = Path.GetFullPath(work);
            if (!Directory.Exists(folder)) throw new ArgumentException($"--work {folder}: no such folder");
            var root = Path.GetDirectoryName(full)!;
            if (root.StartsWith(folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || string.Equals(root, folder, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"--work {folder} holds {Path.GetFileName(full)} itself: not deleted");
            var (bytes, files) = Master.Size(folder);
            Log.Info($"--work {folder}: {files} files, {bytes / 1048576.0:0.0} MB: deleted");
            Directory.Delete(folder, true);
            removed.Add($"{folder} ({files} files, {bytes / 1048576.0:0.0} MB)");
        }
        if (!File.ReadAllBytes(full).AsSpan().SequenceEqual(before) || (meta != null && !File.ReadAllBytes(full + ".meta").AsSpan().SequenceEqual(meta)))
            throw new IOException($"{full} changed while accepted");
        Log.Info(removed.Count == 0
            ? $"{Path.GetFileName(full)} has nothing beside it that builds it again: a hand-edited master already. Nothing removed."
            : $"accepted {Path.GetFileName(full)}: removed {string.Join(", ", removed)}; {Path.GetFileName(full)}{(meta != null ? " and its .meta" : "")} byte for byte as they were. " +
              $"It is a hand-edited master now: tools change it only in place ({Master.InPlaceVerbs}); nothing rebuilds it. git has the removed files.");
        return 0;
    }

    // ---- weights, move, gradient ----

    private static List<Select> WhereOf(Dictionary<string, string> opts) => InPlace.ParseSelects(Take(opts, "where") ?? Take(opts, "select"));

    private static int WeightsCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count < 2) throw new ArgumentException(InPlaceUsage);
        var mesh = positional[0];
        var where = WhereOf(opts);
        var op = WeightOpOf(positional[1], positional.Skip(2).ToList(), opts, mesh);
        NoMore(opts);
        return InPlaceWeights(mesh, op, where);
    }

    private static InPlace.WeightOp WeightOpOf(string verb, List<string> rest, Dictionary<string, string> opts, string mesh)
    {
        float Number(string text, string what) => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : throw new ArgumentException($"{what}: `{text}` is not a number");
        var op = new InPlace.WeightOp { Op = verb };
        switch (verb)
        {
            case "set":
                if (rest.Count == 0 || rest.Count % 2 != 0) throw new ArgumentException("weights set <Bone> <share> [<Bone> <share> ...]");
                for (var k = 0; k < rest.Count; k += 2) op.Shares.Add((rest[k], Number(rest[k + 1], "a share")));
                break;
            case "assign":
                if (rest.Count is < 1 or > 2) throw new ArgumentException("weights assign <Bone> [<weight>] [--mode replace|add]");
                op.Bone = rest[0];
                op.Weight = rest.Count > 1 ? Number(rest[1], "the weight") : (float)Num(opts, "weight", 1);
                op.Mode = Take(opts, "mode") ?? "replace";
                break;
            case "smooth":
                op.Iterations = rest.Count > 0 ? (int)Number(rest[0], "the passes") : (int)Num(opts, "iterations", 2);
                op.Bone = Take(opts, "bone") ?? "";
                break;
            case "blend":
                op.Bone = rest.Count > 0 ? rest[0] : Take(opts, "bone") ?? throw new ArgumentException("weights blend <Bone> --width <m>");
                op.Width = (float)Num(opts, "width", 0);
                break;
            case "mirror":
                op.From = Take(opts, "from") ?? "left";
                break;
            case "copy":
                op.Copy = new CopyRule
                {
                    From = (Take(opts, "from") ?? throw new ArgumentException("weights copy --from <reference.mesh>")).Replace('\\', '/'), Only = Recipe.Words(Take(opts, "only") ?? ""),
                    Blend = (float)Num(opts, "blend", 1), Side = Take(opts, "side") ?? "both", Smooth = (int)Num(opts, "smooth", 1), Feather = (int)Num(opts, "feather", 2),
                };
                break;
            case "skin":
                op.Smooth = (int)Num(opts, "smooth", 3);
                op.Border = (int)Num(opts, "border", 2);
                break;
            default:
                throw new ArgumentException($"weights {verb}: set | assign | smooth | blend | mirror | copy | skin\n" + InPlaceUsage);
        }
        return op;
    }

    private static int InPlaceWeights(string mesh, InPlace.WeightOp op, List<Select> where)
    {
        var s = InPlace.Surface.Load(mesh);
        // blend without a selection: around the joint, as far as the width and the joint's zone reach.
        if (op.Op == "blend" && where.Count == 0 && s.Rig != null && Worn.Read(s.Path) == null)
        {
            var bone = s.Rig.Short[s.Rig.Need(op.Bone)];
            var at = s.Rig.Head[s.Rig.Need(op.Bone)];
            var reach = MathF.Max(op.Width, JointScan.Zones(s.Rig).Find(z => z.Name == bone)?.Radius * JointScan.Reach ?? op.Width);
            where = [new Select { Kind = "sphere", N = [at.X, at.Y, at.Z, reach] }];
        }
        var result = InPlace.Weights(s, op, where, line => Log.Info(line));
        InPlace.Write(s.Path, result, line => Log.Info(line));
        Log.Info($"RESULT {{\"mesh\":{System.Text.Json.JsonSerializer.Serialize(s.Path)},\"op\":\"{op.Op}\",\"vertices\":{result.Vertices},\"welded\":{result.Changed},\"largest\":{result.Largest.ToString("0.###", CultureInfo.InvariantCulture)}}}");
        return 0;
    }

    private static Vector3 Three(string? text, Vector3 fallback, string what) =>
        text == null ? fallback : Floats(text, 3, what) is var f ? new Vector3(f[0], f[1], f[2]) : fallback;

    private static int MoveCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 1) throw new ArgumentException(InPlaceUsage);
        var where = WhereOf(opts);
        if (where.Count == 0) throw new ArgumentException("move: --where \"<selection>\" (part <n>, a box, ...): what is moved");
        var move = Three(Take(opts, "move"), Vector3.Zero, "--move");
        var turn = Three(Take(opts, "turn"), Vector3.Zero, "--turn");
        var scaleText = Take(opts, "scale");
        var scale = scaleText == null ? Vector3.One : scaleText.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries).Length == 1 ? new Vector3(Floats(scaleText, 1, "--scale")[0]) : Three(scaleText, Vector3.One, "--scale");
        NoMore(opts);
        return InPlaceMove(positional[0], where, move, turn, scale);
    }

    private static int InPlaceMove(string mesh, List<Select> where, Vector3 move, Vector3 turn, Vector3 scale)
    {
        var s = InPlace.Surface.Load(mesh);
        var result = InPlace.Move(s, where, move, turn, scale);
        InPlace.Write(s.Path, result, line => Log.Info(line));
        return 0;
    }

    private static int GradientCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count < 2) throw new ArgumentException(InPlaceUsage);
        var where = WhereOf(opts);
        NoMore(opts);
        return InPlaceGradient(positional[0], positional.Skip(1).ToList(), where);
    }

    private static int InPlaceGradient(string mesh, List<string> words, List<Select> where)
    {
        var swaps = words.Select(w => w.Split('=', 2)).Select(p => p.Length == 2 && p[1].Length > 0 ? (From: p[0], To: p[1].Trim('"')) : throw new ArgumentException("gradient <mesh> <old>=<new> [...] | all=<new>")).ToList();
        var s = InPlace.Surface.Load(mesh);
        var result = InPlace.Gradient(s, swaps, where);
        InPlace.Write(s.Path, result, line => Log.Info(line));
        return 0;
    }

    // ---- planar: the faces the editor calls not planar, cut in place (Planar.cs) ----

    private const string PlanarUsage =
        "MeshConvert planar <mesh> [--dry 1]   the faces the editor's importer calls not planar (a corner off the face's plane by more than a tenth of its size and 0.1 mm)\n" +
        "          cut into planar faces in place (Geometry.CutPlanar: no vertex added or moved; each piece keeps the face's line); every other line byte for byte.\n" +
        "          --dry 1: list them, write nothing. A worn item with its recipe: the cut recorded there as the tool's own. A kit or a variant with no surface: refused";

    private static int PlanarCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        var dry = Num(opts, "dry", 0) != 0;
        NoMore(opts);
        if (positional.Count != 1) throw new ArgumentException(PlanarUsage);
        var mesh = Path.GetFullPath(positional[0]);
        if (!File.Exists(mesh)) throw new ArgumentException($"no {mesh}");
        var name = Path.GetFileName(mesh);
        if (Worn.Read(mesh) is { IsKit: true } kit)
            throw new ArgumentException($"{name} is a kit: it has no faces of its own (the import composes its body and items). Run planar on those: " +
                                        string.Join("; ", new[] { kit.BodyPath }.Concat(kit.Items).Select(f => $"MeshConvert planar {Path.GetRelativePath(Path.GetDirectoryName(mesh)!, f)}")));
        var text = File.ReadAllText(mesh);
        var spans = Rig.RigMath.TopLevelSpans(text);
        if (!spans.Any(s => s.Name == "faces"))
        {
            var parent = GarmentFiles.Node(text, mesh, "parent")?.GetString(0);
            throw new ArgumentException(parent != null
                ? $"{name} is a variant with no surface of its own (its faces are its parent's): run planar on {parent} (MeshConvert planar {GarmentFiles.Resolve(mesh, parent)})"
                : $"{name} has no faces");
        }
        var cut = Planar.Cut(text, mesh);
        foreach (var face in cut.Cut) Log.Info("  " + face.Text);
        foreach (var left in cut.Left) Log.Info("  not cut: " + left);
        var written = false;
        string? recorded = null;
        if (cut.Faces == 0) Log.Info($"{name}: no face is off its plane (the editor's `face is not planar`): nothing to cut, nothing written");
        else if (dry) Log.Info($"{name}: {cut.Faces} faces off their plane would be cut into {cut.Into} planar (--dry: nothing written)");
        else
        {
            // A worn item with its recipe: refused when its faces were changed by hand (the cut could not be told from that).
            if (Planar.HandTopology(mesh, text) is { } hand) throw new RefusedException($"planar refused, nothing written: {hand}");
            if (InPlace.GitNote(mesh) is { } note) Log.Info(note);
            File.WriteAllText(mesh, cut.Text);
            written = true;
            Log.Info($"wrote {mesh} in place: {cut.Line}; every other line as it was");
            recorded = Planar.Record(mesh, text, cut);
            if (recorded != null) Log.Info("planar: " + recorded);
            if (File.Exists(AutoRigger.RecipePathFor(mesh)) && !GarmentRecipe.IsGarment(AutoRigger.RecipePathFor(mesh)))
                Log.Info($"note: {name} has its rig recipe: a re-rig makes it again from its static mesh and does not keep this cut (cut that one too, or run planar again after)");
        }
        var report = cut.Json();
        report["mesh"] = mesh;
        report["dry"] = dry;
        report["written"] = written;
        if (recorded != null) report["recorded"] = recorded;
        Log.Info("RESULT " + report.ToJsonString());
        return 0;
    }

    // ---- close: a C's gap bridged (Close.cs) ----

    // close <mesh> --part <n> [--blend m] [--trim m] [--clear m]; `garment close <item> [<n>] --part <n>` the same.
    private static int CloseCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count is < 1 or > 2) throw new ArgumentException(Close.Usage);
        var o = new CloseOptions
        {
            Part = Take(opts, "part") is { } n ? int.Parse(n, CultureInfo.InvariantCulture) : positional.Count == 2 && int.TryParse(positional[1], out var k) ? k : throw new ArgumentException("close <mesh> --part <n>: which part is the C (measure <mesh> bounds --by part, or the conversion report's loops by part)"),
            Blend = (float)Num(opts, "blend", 0.02),
            Trim = (float)Num(opts, "trim", 0),
            Clear = (float)Num(opts, "clear", 0.0015),
            Section = Take(opts, "section") ?? "belt",
        };
        if (o.Section is not ("belt" or "ends")) throw new ArgumentException("close --section belt | ends");
        NoMore(opts);
        if (o.Blend < 0 || o.Trim < 0 || o.Clear < 0) throw new ArgumentException("close: --blend, --trim and --clear are metres, 0 or more");
        var mesh = positional[0];
        if (!File.Exists(mesh)) throw new ArgumentException($"no {Path.GetFullPath(mesh)}");
        var (result, report) = Close.Run(mesh, o, line => Log.Info(line));
        if (Worn.Read(Path.GetFullPath(mesh)) is { IsKit: false } && !GarmentFinal.Is(mesh))
            Log.Info($"note: {Path.GetFileName(mesh)} has its garment recipe: the next build makes it again from its source without this bridge (and sees it as a hand edit); close the static mesh before the fit, or `garment source {Path.GetFileName(mesh)}` adopts the item as it is now");
        InPlace.Write(mesh, result, line => Log.Info(line));
        Log.Info("RESULT " + report.Json.ToJsonString());
        return 0;
    }

    // ---- the garment verbs on a final item (no recipe): in place, or refused ----

    // Null: not a final item (its recipe builds it as before).
    private static int? GarmentInPlace(string[] args)
    {
        if (args.Length < 2 || args[0] is "mirror" or "accept" or "kit" or "check" or "shot" or "sheet" or "sheets" or "try" or "colours" or "colors") return null;
        // `garment <static> <body> <item>` (a fit from a model) and `garment <item>` (a build): GarmentMake's own refusals.
        if (args[0] is not ("place" or "fit" or "hang" or "part" or "skirt" or "skin" or "weight" or "hold" or "touch" or "open" or "lay" or "limit" or "unpaint" or "unpin" or "source" or "set" or "reskin" or "gradient" or "weights")) return null;
        var item = args[1];
        if (!GarmentFinal.Is(item)) return args[0] is "gradient" or "weights" ? throw new ArgumentException($"garment {args[0]}: for an item with no recipe (a hand-edited master); {Path.GetFileName(item)} has its recipe: `garment set {Path.GetFileName(item)} \"gradient a=b\"` or `garment weight`") : null;
        var (positional, opts) = Parse(args);
        var rest = positional.Skip(2).ToList();
        var where = WhereOf(opts);
        switch (args[0])
        {
            case "reskin":
            {
                var op = WeightOpOf("skin", [], opts, item);
                NoMore(opts);
                if (where.Count == 0)
                {
                    // A held item (every vertex on one bone alone) keeps its bone.
                    var weights = RigFile.Read(item).Weights();
                    var bones = weights.SelectMany(w => w.Select(x => x.Bone)).Distinct().ToList();
                    if (bones.Count == 1 && weights.All(w => w.Length == 1))
                    {
                        Log.Info($"{Path.GetFileName(item)} is held by {bones[0]} (every vertex on it alone): it keeps its bone; nothing written (--where takes a selection from the skin anyway)");
                        return 0;
                    }
                }
                return InPlaceWeights(item, op, where);
            }
            case "weights":
            {
                if (rest.Count == 0) throw new ArgumentException(InPlaceUsage);
                var op = WeightOpOf(rest[0], rest.Skip(1).ToList(), opts, item);
                NoMore(opts);
                return InPlaceWeights(item, op, where);
            }
            case "weight" when rest.Count > 0 && rest[0] is "assign" or "smooth":
            {
                // garment weight <item> assign <Bone> <w> [--mode] | smooth <passes>   [--where]
                var op = WeightOpOf(rest[0], rest.Skip(1).ToList(), opts, item);
                NoMore(opts);
                return InPlaceWeights(item, op, where);
            }
            case "part" when rest.Count >= 2 && int.TryParse(rest[0], out var part) && rest[1] is "weights" or "move" or "turn" or "scale":
            {
                var selection = new List<Select> { new() { Kind = "part", N = [part] } };
                selection.AddRange(where);
                if (rest[1] == "weights")
                {
                    if (rest.Count == 3 && rest[2] == "off") break;
                    var op = WeightOpOf("set", rest.Skip(2).ToList(), opts, item);
                    NoMore(opts);
                    return InPlaceWeights(item, op, selection);
                }
                NoMore(opts);
                var v = rest.Count == 5 ? Three(string.Join(' ', rest.Skip(2)), Vector3.Zero, $"part {rest[1]}") : throw new ArgumentException($"garment part <item> <n> {rest[1]} <x> <y> <z>");
                return rest[1] switch
                {
                    "move" => InPlaceMove(item, selection, v, Vector3.Zero, Vector3.One),
                    "turn" => InPlaceMove(item, selection, Vector3.Zero, v, Vector3.One),
                    _ => InPlaceMove(item, selection, Vector3.Zero, Vector3.Zero, v),
                };
            }
            case "open" when rest.Count > 0 && rest[0] is not ("off" or "none"):
            {
                var rule = new OpenRule
                {
                    Bones = rest.SelectMany(List).ToList(),
                    Margin = Take(opts, "margin") is { } m ? float.Parse(m, CultureInfo.InvariantCulture) : null,
                    Edge = Take(opts, "edge") is { } e ? float.Parse(e, CultureInfo.InvariantCulture) : null,
                    Swing = Take(opts, "swing") is { } sw ? float.Parse(sw, CultureInfo.InvariantCulture) : null,
                };
                if (Take(opts, "smooth") is { } smooth) rule.Smooth = int.Parse(smooth, CultureInfo.InvariantCulture);
                NoMore(opts);
                var body = Rigged.Load(Worn.Read(item)!.BodyPath);
                foreach (var name in rule.Bones)
                    if (!body.Short.Any(new OpenRule { Bones = [name] }.Names)) throw new ArgumentException($"garment open: no bone of {Path.GetFileName(body.Path)} is named {name}");
                var result = InPlace.Open(Path.GetFullPath(item), rule);
                InPlace.Write(item, result, line => Log.Info(line));
                return 0;
            }
            case "gradient":
                NoMore(opts);
                return InPlaceGradient(item, rest, where);
        }
        throw new GarmentFinalException(GarmentFinal.Message(item, $"garment {string.Join(' ', args.Take(2).Select(Path.GetFileName))}{(rest.Count > 0 ? " " + string.Join(' ', rest) : "")}"));
    }

    // ---- `rig weight` on a body without its recipe: in place, or refused ----

    private static int? RigWeightInPlace(List<string> positional, Dictionary<string, string> opts)
    {
        var mesh = positional[0];
        if (File.Exists(AutoRigger.RecipePathFor(mesh)) || Worn.Read(mesh) != null) return null;
        if (positional[1] is not ("assign" or "smooth" or "blend" or "mirror" or "copy")) return null;
        var where = WhereOf(opts);
        var verb = positional[1];
        // rig weight's own words: assign --bone B [--weight 1] [--mode], smooth [--bone] [--iterations 2], blend --bone B --width m, mirror [--from], copy --from ...
        var rest = new List<string>();
        if (verb is "assign" && Take(opts, "bone") is { } bone) rest.Add(bone);
        if (verb is "blend" && Take(opts, "bone") is { } joint) rest.Add(joint);
        var op = WeightOpOf(verb, rest, opts, mesh);
        Take(opts, "apply");
        Take(opts, "painted");
        NoMore(opts);
        Log.Info($"{Path.GetFileName(mesh)} has no rig recipe (a hand-edited master): `rig weight {verb}` acts on its weights as they are, in place");
        return InPlaceWeights(mesh, op, where);
    }
}
