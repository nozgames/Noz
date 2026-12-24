//
//  `MeshConvert rig weight <mesh> copy | fit | diff` and `MeshConvert rig versus`: weights copied
//  from a rigged reference character (AutoRig/WeightCopy.cs), the checks of the copy that need no
//  judge (AutoRig/WeightDiff.cs), and the sheet that shows rigged variants of a character side by
//  side in the same poses and views (README "Auto-rig", "Weights from a reference").
//

using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using NoZ;

namespace MeshConvert;

public static partial class Program
{
    private const string RigCopyUsage =
        "rig weight <rigged.mesh> copy --from <reference.mesh> [--only \"Bones\"] [--blend 0..1] [--side both|left|right] [--smooth 1] [--select \"...\"] [--feather 2] [--replace 1] [--apply 0]\n" +
        "rig weight <rigged.mesh> remove copy <index>\n" +
        "rig weight <rigged.mesh> fit --from <reference.mesh> [--side both] [--out png] [--json file]      (how the reference lies on this mesh's skeleton: each bone's map, what has a counterpart)\n" +
        "rig weight <rigged.mesh> diff --with <other.mesh> | --from <reference.mesh> [--solver 1] [--resolved 1] [--side both] [--smooth 1] [--out png] [--json file]\n" +
        "      (two rigged versions of one mesh compared; or what a copy from the reference would give against the weights the mesh has, with --solver 1 beside the solver's on the same skeleton;\n" +
        "       --resolved 1: both characters carry the solver's weights first, so what is left is the mapping's own error)";

    // The `rig weight` verbs of the copy (null: not one of them).
    private static int? RigCopyCommand(List<string> positional, Dictionary<string, string> opts)
    {
        if (positional.Count < 2) return null;
        var meshPath = positional[0];
        switch (positional[1])
        {
            case "list":
                if (File.Exists(AutoRigger.RecipePathFor(meshPath)))
                {
                    var copies = Recipe.Read(AutoRigger.RecipePathFor(meshPath)).Copies;
                    for (var k = 0; k < copies.Count; k++) Log.Info($"copy {k}: {copies[k].Describe()}");
                }
                return null;
            case "copy":
            {
                if (positional.Count != 2) throw new ArgumentException(RigCopyUsage);
                var (rig, recipe, recipePath) = LoadWithRecipe(meshPath);
                var rule = new CopyRule
                {
                    From = (Take(opts, "from") ?? throw new ArgumentException(RigCopyUsage)).Replace('\\', '/'), Only = Recipe.Words(Take(opts, "only") ?? ""),
                    Blend = (float)Num(opts, "blend", 1), Side = Take(opts, "side") ?? "both", Smooth = (int)Num(opts, "smooth", 1), Feather = (int)Num(opts, "feather", 2),
                    Where = Take(opts, "select") is { } select ? Recipe.ParseSelects(select) : [],
                };
                var replace = Num(opts, "replace", 0) != 0;
                var apply = Num(opts, "apply", 1) != 0;
                NoMore(opts);
                if (rule.Side is not ("both" or "left" or "right")) throw new ArgumentException("--side both | left | right");
                WeightCopy.Resolve(rule.From, recipe.Dir);
                foreach (var pattern in rule.Only)
                    if (!rig.Short.Any(s => pattern.EndsWith('*') ? s.StartsWith(pattern[..^1], StringComparison.Ordinal) : s == pattern))
                        throw new ArgumentException($"--only {pattern}: no such bone ({string.Join(" ", rig.Short.Where((_, b) => rig.Bones[b].Deform))})");
                if (replace) recipe.Copies.Clear();
                recipe.Copies.Add(rule);
                SaveAndApplyCopy(meshPath, recipe, recipePath, apply);
                return 0;
            }
            case "remove" when positional.Count == 4 && positional[2] == "copy":
            {
                var (_, recipe, recipePath) = LoadWithRecipe(meshPath);
                var apply = Num(opts, "apply", 1) != 0;
                NoMore(opts);
                if (!int.TryParse(positional[3], out var index) || (uint)index >= (uint)recipe.Copies.Count) throw new ArgumentException($"copy {positional[3]}: there are {recipe.Copies.Count}");
                recipe.Copies.RemoveAt(index);
                SaveAndApplyCopy(meshPath, recipe, recipePath, apply);
                return 0;
            }
            case "fit":
                return RigCopyFit(meshPath, opts);
            case "diff":
                return RigCopyDiff(meshPath, opts);
            default:
                return null;
        }
    }

    // As SaveAndApply, and says what each copy line did.
    private static void SaveAndApplyCopy(string meshPath, Recipe recipe, string recipePath, bool apply)
    {
        File.WriteAllText(recipePath, recipe.Write());
        if (!apply) { Log.Info($"wrote {recipePath} (not applied: run `MeshConvert rig {meshPath}`)"); return; }
        var result = AutoRigger.Run(new RigOptions { In = meshPath, Out = meshPath, Log = line => { if (line.StartsWith("copy ", StringComparison.Ordinal)) Log.Info(line); } });
        var rules = RigCheck.Run(Rigged.Load(meshPath));
        Log.Info($"wrote {recipePath} and {meshPath} ({result.Seconds:0.0} s); check score {RigCheck.Score(rules)}" +
                 (rules.Any(r => r.Status != "pass") ? ": " + string.Join("; ", rules.Where(r => r.Status != "pass").Select(r => $"{r.Status} {r.Name}")) : ""));
        Log.Info(result.Paint.Line());
    }

    private static string RecipeDirOf(string meshPath) => Path.GetDirectoryName(Path.GetFullPath(meshPath)) ?? "";

    private static string Mm(float metres) => float.IsNaN(metres) ? "-" : (metres * 1000).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);

    private static int RigCopyFit(string meshPath, Dictionary<string, string> opts)
    {
        var from = Take(opts, "from") ?? throw new ArgumentException(RigCopyUsage);
        var side = Take(opts, "side") ?? "both";
        var output = Take(opts, "out");
        var json = Take(opts, "json");
        NoMore(opts);
        var rig = Rigged.Load(meshPath);
        var reference = Rigged.Load(WeightCopy.Resolve(from, RecipeDirOf(meshPath)));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var field = WeightCopy.Transfer(reference, rig.Mesh, CopyBones.Of(rig), rig.Cx, side, WeightDiff.Dense(rig));
        var seconds = watch.Elapsed.TotalSeconds;

        var sb = new StringBuilder($"{Path.GetFileName(reference.Path)} ({reference.Mesh.H:0.###} m) on {Path.GetFileName(meshPath)} ({rig.Mesh.H:0.###} m), {seconds:0.00} s\n");
        sb.Append($"{"bone",-18} {"by",-20} {"along",6} {"across",7} {"front",6} {"half-widths mm: reference",26} {"mesh",12} {"centre off bone mm: ref",24} {"mesh",12}\n");
        var maps = new JsonArray();
        foreach (var fit in field.Fits)
        {
            if (WeightCopy.IsFinger(ClipNames.Canonical(fit.Name))) continue;
            var measured = fit.HalfR.X > 0;
            sb.Append($"{fit.Name,-18} {fit.By,-20} {fit.LengthT / fit.LengthR,6:0.00} {fit.Scale.X,7:0.00} {fit.Scale.Y,6:0.00} " +
                      $"{(measured ? $"{Mm(fit.HalfR.X)} x {Mm(fit.HalfR.Y)}" : "-"),26} {(measured ? $"{Mm(fit.HalfT.X)} x {Mm(fit.HalfT.Y)}" : "-"),12} " +
                      $"{(measured ? $"{Mm(fit.CentreR.X)} {Mm(fit.CentreR.Y)}" : "-"),24} {(measured ? $"{Mm(fit.CentreT.X)} {Mm(fit.CentreT.Y)}" : "-"),12}\n");
            maps.Add(new JsonObject
            {
                ["bone"] = fit.Name, ["by"] = fit.By, ["along"] = Math.Round(fit.LengthT / fit.LengthR, 3), ["across"] = Math.Round(fit.Scale.X, 3), ["front"] = Math.Round(fit.Scale.Y, 3),
            });
        }
        // What has a counterpart, by the part of the body the mesh's own weights put each vertex in.
        var parts = new SortedDictionary<string, List<int>>(StringComparer.Ordinal);
        for (var v = 0; v < rig.W.Length; v++)
        {
            var part = rig.Dominant(v) >= 0 ? PoseTest.Segment(rig, rig.Dominant(v)) : "none";
            if (!parts.TryGetValue(part, out var list)) parts[part] = list = [];
            list.Add(v);
        }
        sb.Append($"\n{"part",-14} {"vertices",8} {"with a counterpart",18} {"mean share",10} {"off it mm: median",17} {"95 %",6} {"worst",6}\n");
        var partRows = new JsonArray();
        foreach (var (part, list) in parts)
        {
            var found = list.Where(v => !float.IsNaN(field.Residual[v])).Select(v => field.Residual[v]).OrderBy(r => r).ToList();
            var share = list.Average(v => field.Share[v]);
            sb.Append($"{part,-14} {list.Count,8} {found.Count,18} {share,10:0.00} {(found.Count > 0 ? Mm(found[found.Count / 2]) : "-"),17} {(found.Count > 0 ? Mm(found[(int)(found.Count * 0.95f)]) : "-"),6} {(found.Count > 0 ? Mm(found[^1]) : "-"),6}\n");
            partRows.Add(new JsonObject { ["part"] = part, ["vertices"] = list.Count, ["found"] = found.Count, ["share"] = Math.Round(share, 3), ["medianMm"] = found.Count > 0 ? Math.Round(found[found.Count / 2] * 1000, 1) : null });
        }
        var take = field.Share;
        sb.Append($"\n{WeightCopy.Summary(field, rig.Mesh, take)}\n");
        sb.Append($"a vertex within {Mm(WeightCopy.FullWithin * rig.Mesh.H)} mm of the warped reference is copied whole, none beyond {Mm(field.Reach)} mm");
        Log.Info(sb.ToString());
        if (json != null)
            File.WriteAllText(json, new JsonObject { ["mesh"] = meshPath, ["reference"] = reference.Path, ["seconds"] = Math.Round(seconds, 2), ["maps"] = maps, ["parts"] = partRows }.ToJsonString(Indented));
        if (output != null)
        {
            // The mesh (grey) and the reference warped onto its skeleton (red), then the mesh alone: blue where the copy has no counterpart.
            var n = rig.Mesh.P.Length;
            var both = RigMesh.Build(rig.Mesh.P.Concat(field.Warped).ToList(), rig.Mesh.Faces.Concat(reference.Mesh.Faces.Select(f => f.Select(i => i + n).ToArray())));
            var tint = new float[both.P.Length];
            for (var i = both.Weld.Length - 1; i >= 0; i--) tint[both.Weld[i]] = i < n ? 1f : 2f;
            var overlay = new Rigged { Path = meshPath, Mesh = both, W = Enumerable.Range(0, both.P.Length).Select(_ => Array.Empty<(int, float)>()).ToArray() };
            var tiles = new List<Canvas>();
            foreach (var view in new[] { "front", "left", "back", "top" })
                tiles.Add(RigRender.Shot(overlay, RigRender.NamedView(overlay, view), new ShotOptions { Width = 620, Height = 760, Mode = "stretch", Scalar = tint, Bones = false, Caption = $"{view}: reference warped (red) over the mesh (grey)" }));
            var share = field.Share.Select(s => MathF.Pow(2, s - 1)).ToArray();
            foreach (var view in new[] { "front", "left", "back", "top" })
                tiles.Add(RigRender.Shot(rig, RigRender.NamedView(rig, view), new ShotOptions { Width = 620, Height = 760, Mode = "stretch", Scalar = share, Bones = true, Caption = $"{view}: blue = no counterpart (the solver's stay)" }));
            RigRender.Sheet($"{Path.GetFileNameWithoutExtension(reference.Path)} laid on {Path.GetFileNameWithoutExtension(meshPath)}'s skeleton", tiles, 4).Save(output);
            Log.Info($"wrote {output}");
        }
        return 0;
    }

    private static int RigCopyDiff(string meshPath, Dictionary<string, string> opts)
    {
        var with = Take(opts, "with");
        var from = Take(opts, "from");
        var side = Take(opts, "side") ?? "both";
        var smooth = (int)Num(opts, "smooth", 1);
        var solver = Num(opts, "solver", 0) != 0;
        var resolved = Num(opts, "resolved", 0) != 0;
        var output = Take(opts, "out");
        var json = Take(opts, "json");
        NoMore(opts);
        if (with == null == (from == null)) throw new ArgumentException(RigCopyUsage);
        var rig = Rigged.Load(meshPath);
        var own = WeightDiff.Dense(rig);
        var report = new JsonObject { ["mesh"] = meshPath };
        WeightDiff shown;
        if (with != null)
        {
            var other = Rigged.Load(with);
            if (other.Mesh.P.Length != rig.Mesh.P.Length) throw new ArgumentException($"{with} has {other.Mesh.P.Length} vertices, {meshPath} {rig.Mesh.P.Length}: not two versions of one mesh");
            var theirs = WeightDiff.Dense(other);
            var to = rig.Short.Select(s => Array.IndexOf(other.Short, s)).ToArray();
            var diff = WeightDiff.Compare(rig.Mesh, rig.Short, v => own[v], v =>
            {
                var w = new float[to.Length];
                for (var b = 0; b < to.Length; b++)
                    if (to[b] >= 0) w[b] = theirs[v][to[b]];
                return w;
            });
            Log.Info(diff.Line($"{Path.GetFileName(meshPath)} against {Path.GetFileName(with)}") + "\n" + WeightDiff.Table([("other", diff)]).TrimEnd());
            report["with"] = with;
            report["diff"] = diff.Json();
            shown = diff;
        }
        else
        {
            var reference = Rigged.Load(WeightCopy.Resolve(from!, RecipeDirOf(meshPath)));
            if (resolved)
            {
                // Both carry the solver's weights on their own skeletons: the two no longer differ in
                // how they were weighted, and what is left is the mapping's own error.
                own = WeightDiff.Solver(rig);
                reference.W = WeightDiff.Solver(reference).Select(w => w.Select((x, b) => (b, x)).Where(t => t.x > 0).ToArray()).ToArray();
            }
            // Which part of the body a vertex is comes from the solver, as in a rig run, never from the weights the copy is judged against.
            var solved = WeightDiff.Solver(rig);
            var field = WeightCopy.Transfer(reference, rig.Mesh, CopyBones.Of(rig), rig.Cx, side, resolved ? null : solved);
            WeightCopy.Relax(rig.Mesh, field, smooth);
            // Only what both have: the bones with a counterpart, each set's weights on them made 1 in sum, the
            // vertices the copy takes by half or more and whose own weights are mostly on those bones.
            float[]? Mapped(float[] w)
            {
                var sum = 0f;
                for (var b = 0; b < w.Length; b++)
                    if (field.Mapped[b]) sum += w[b];
                if (sum < 0.5f) return null;
                var result = new float[w.Length];
                for (var b = 0; b < w.Length; b++)
                    if (field.Mapped[b]) result[b] = w[b] / sum;
                return result;
            }
            float[]? Own(int v) => field.Share[v] >= 0.5f ? Mapped(own[v]) : null;
            var copy = WeightDiff.Compare(rig.Mesh, rig.Short, Own, v => field.W[v]);
            var columns = new List<(string, WeightDiff)> { ("copy", copy) };
            var text = new StringBuilder(copy.Line($"a copy from {Path.GetFileName(reference.Path)} against {Path.GetFileName(meshPath)}'s own weights") + "\n");
            report["from"] = reference.Path;
            report["copy"] = copy.Json();
            if (solver)
            {
                var heat = WeightDiff.Compare(rig.Mesh, rig.Short, Own, v => Mapped(solved[v]) ?? new float[rig.Short.Length]);
                columns.Add(("solver", heat));
                text.Append(heat.Line("the solver on the same skeleton against them") + "\n");
                report["solver"] = heat.Json();
            }
            Log.Info(text + WeightDiff.Table(columns).TrimEnd());
            shown = copy;
        }
        if (json != null) File.WriteAllText(json, report.ToJsonString(Indented));
        if (output != null)
        {
            var colour = shown.PerVertex.Select(d => float.IsNaN(d) ? 0.5f : MathF.Pow(2, MathF.Min(1, 2 * d))).ToArray();
            var tiles = new List<Canvas>();
            foreach (var view in new[] { "front", "left", "back" })
                tiles.Add(RigRender.Shot(rig, RigRender.NamedView(rig, view), new ShotOptions { Width = 700, Height = 860, Mode = "stretch", Scalar = colour, Wire = true, Caption = view }));
            RigRender.Sheet($"{Path.GetFileNameWithoutExtension(meshPath)}: weight on other bones (grey none, red half or more; blue: not compared)", tiles, 3).Save(output);
            Log.Info($"wrote {output}");
        }
        return 0;
    }

    // ---- rig versus ----

    private static readonly Dictionary<string, (string Pose, string View)[]> VersusGroups = new(StringComparer.Ordinal)
    {
        ["shoulders"] =
        [
            ("arms_overhead", "joint:LeftArm:front"), ("arms_overhead", "joint:LeftArm:back"), ("overhead_hard", "joint:LeftArm:front"),
            ("t_pose", "joint:LeftArm:front"), ("t_pose", "joint:LeftArm:back"), ("arms_forward", "joint:LeftArm:front"), ("arms_forward", "joint:LeftArm:left"),
        ],
        ["chest"] = [("arms_overhead", "armpit_l"), ("arms_overhead", "armpit_l_back"), ("arms_forward", "armpit_l"), ("stride", "armpit_l"), ("stride", "armpit_r_back"), ("twist_head", "armpit_l")],
        ["hips"] = [("squat", "crotch"), ("squat", "crotch_back"), ("squat", "joint:LeftUpLeg:left"), ("stride", "crotch"), ("stride", "crotch_back"), ("stride", "joint:LeftUpLeg:left")],
        ["knees"] = [("squat", "joint:LeftLeg:front"), ("squat", "joint:LeftLeg:left"), ("squat", "joint:LeftLeg:back"), ("stride", "joint:RightLeg:right"), ("stride", "joint:RightLeg:back")],
        ["neck"] = [("twist_head", "neck"), ("twist_head", "joint:Neck:left"), ("twist_head", "joint:Neck:back"), ("squat", "joint:Neck:left")],
        ["elbows"] = [("t_pose", "joint:LeftForeArm:front"), ("t_pose", "joint:LeftForeArm:back"), ("stride", "joint:RightForeArm:right"), ("stride", "joint:RightForeArm:front")],
        ["body"] = [("arms_overhead", "front"), ("arms_overhead", "back"), ("t_pose", "front"), ("squat", "threequarter"), ("stride", "left"), ("twist_head", "threequarter")],
    };

    private static int RigVersusCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        var usage = "rig versus [<label>=]<rigged.mesh> [<label>=]<rigged.mesh> ... --out <png> [--group " + string.Join("|", VersusGroups.Keys) + "] [--shots \"pose:view, ...\" | \"pose:at:x,y,z:front:0.2; ...\"] [--mode stretch|plain|weights|bone:<Bone>] [--size 480] [--poses file]\n" +
                    "      (rigged versions of a character, a row each, in the same poses and views; a tile's numbers are the worst edge stretch and squash among the vertices it shows)";
        var output = Take(opts, "out") ?? throw new ArgumentException(usage);
        var group = Take(opts, "group");
        var shotsText = Take(opts, "shots");
        var mode = Take(opts, "mode") ?? "stretch";
        var size = (int)Num(opts, "size", 480);
        var poses = PoseSet.Load(Take(opts, "poses"));
        NoMore(opts);
        if (positional.Count == 0) throw new ArgumentException(usage);
        var shots = new List<(string Pose, string View)>();
        if (shotsText != null)
            // A view by place (at:x,y,z:...) has commas of its own: a list with one is split on semicolons.
            foreach (var word in shotsText.Split(shotsText.Contains(';') || shotsText.Contains(":at:", StringComparison.Ordinal) ? ';' : ',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var cut = word.IndexOf(':');
                if (cut <= 0) throw new ArgumentException($"--shots `{word}`: <pose>:<view>");
                shots.Add((word[..cut], word[(cut + 1)..]));
            }
        else shots.AddRange(VersusGroups.TryGetValue(group ?? "shoulders", out var preset) ? preset : throw new ArgumentException($"--group {group}: {string.Join(" | ", VersusGroups.Keys)}"));
        var tiles = new List<Canvas>();
        var table = new StringBuilder();
        foreach (var entry in positional)
        {
            var cut = entry.IndexOf('=');
            var path = cut > 0 ? entry[(cut + 1)..] : entry;
            var label = cut > 0 ? entry[..cut] : Path.GetFileNameWithoutExtension(entry);
            var rig = Rigged.Load(path);
            table.Append($"{label,-16}");
            foreach (var (poseName, viewName) in shots)
            {
                // A pose by name, or a frame of one of the mesh's own clips: <clip>@<frame>.
                PoseDef pose;
                Posed posed;
                if (poseName.IndexOf('@') is var at and > 0)
                {
                    var play = ClipPlayback.Load(rig, ClipPlayback.Resolve(rig.Path, poseName[..at]));
                    var frame = int.Parse(poseName[(at + 1)..], System.Globalization.CultureInfo.InvariantCulture);
                    if (frame < 0 || frame >= play.Frames) throw new ArgumentException($"{poseName}: {label}'s clip has frames 0..{play.Frames - 1}");
                    pose = new PoseDef { Name = poseName };
                    posed = play.Skin(frame);
                }
                else
                {
                    pose = poses.Find(p => p.Name == poseName) ?? throw new ArgumentException($"no pose {poseName} ({string.Join(", ", poses.Select(p => p.Name))}; a clip's frame: <clip>@<frame>)");
                    posed = PoseTest.Apply(rig, pose);
                }
                var metrics = PoseTest.Measure(rig, pose, posed);
                var view = RigRender.NamedView(rig, viewName, posed.Heads, posed.Tails);
                var o = new ShotOptions { Width = size, Height = size, Mode = mode, Positions = posed.P, Heads = posed.Heads, Tails = posed.Tails, Wire = true, Labels = "none", Bones = mode != "stretch" };
                if (mode == "stretch") o.Scalar = metrics.VertexRatio;
                // The worst among what the tile shows (a body view: the whole mesh).
                float most = 1, least = 1;
                var under = 0;
                for (var v = 0; v < posed.P.Length; v++)
                {
                    if (view.Centre is { } centre && (posed.P[v] - centre).Length() > view.Radius) continue;
                    most = MathF.Max(most, metrics.VertexRatio[v]);
                    least = MathF.Min(least, metrics.VertexRatio[v]);
                    if (metrics.VertexRatio[v] < 0.5f) under++;
                }
                // A view by place is named by its direction alone: the place is the same down the column.
                var shown = viewName.StartsWith("at:", StringComparison.Ordinal) ? (viewName.Split(':') is { Length: > 2 } parts ? parts[2] : "") : viewName.Replace("joint:", "");
                o.Caption = $"{label}: {poseName} {shown}";
                var tile = RigRender.Shot(rig, view, o);
                tile.Text(8, size - 22, $"stretch x{most:0.00} squash x{least:0.00}, {under} under x0.5", new SixLabors.ImageSharp.PixelFormats.Rgba32(255, 255, 255), 2, new SixLabors.ImageSharp.PixelFormats.Rgba32(0, 0, 0));
                tiles.Add(tile);
                table.Append($"  {poseName} {viewName.Replace("joint:", "")}: x{most:0.00} / x{least:0.00} / {under}");
            }
            table.Append('\n');
        }
        RigRender.Sheet($"{group ?? (shotsText != null ? "shots" : "shoulders")}: a row a version, the same poses and views ({(mode == "stretch" ? "edge stretch red, squash blue" : mode)})", tiles, shots.Count).Save(output);
        Log.Info($"per tile: worst stretch / worst squash / vertices on an edge under x0.5, among the vertices it shows\n{table.ToString().TrimEnd()}\nwrote {output}");
        return 0;
    }
}
