//
//  `MeshConvert rig <verb> ...`: the recipe's edit commands and the queries, checks and pose test
//  an agent works a rig with (AutoRig/; README "Auto-rig").
//

using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using NoZ;

namespace MeshConvert;

public static partial class Program
{
    private static float[] Floats(string text, int count, string what)
    {
        var parts = text.Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != count) throw new ArgumentException($"{what}: {count} numbers, got `{text}`");
        return parts.Select(p => float.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : throw new ArgumentException($"{what}: `{p}` is not a number")).ToArray();
    }

    private static Vector3 Vec(string text, string what) => Floats(text, 3, what) is var f ? new Vector3(f[0], f[1], f[2]) : default;

    private static string V(Vector3 p) => $"{p.X:0.####} {p.Y:0.####} {p.Z:0.####}";

    // A point given as a joint's name or as "x,y,z".
    private static Vector3 PointOf(Rigged rig, string text) =>
        rig.Find(text) is var b and >= 0 ? rig.Head[b] : text.Contains(',') || text.Contains(' ') ? Vec(text, "point") : throw new ArgumentException($"no bone {text} (or give a point as x,y,z)");

    private static (Rigged Rig, Recipe Recipe, string RecipePath) LoadWithRecipe(string meshPath)
    {
        var rig = Rigged.Load(meshPath);
        var path = AutoRigger.RecipePathFor(meshPath);
        if (rig.Parent.Length > 0) throw new ArgumentException($"{Path.GetFileName(meshPath)} is a variant of {Path.GetFileName(rig.Parent)}: its skeleton is that mesh's (a worn item's weights: `MeshConvert garment weight`)");
        if (rig.Recipe == null) throw Master.Refused(meshPath, "rig " + Path.GetFileName(meshPath) + " (a recipe edit that rigs it again)", $"no rig recipe {Path.GetFileName(path)}: accepted, or not rigged by `rig`");
        return (rig, rig.Recipe, path);
    }

    private static void SaveAndApply(string meshPath, Recipe recipe, string recipePath, bool apply, PaintedMode painted = PaintedMode.Default)
    {
        // Weights painted since the last run go into the recipe first, so a recipe written without
        // applying it (--apply 0) still has them when it is applied later.
        if (painted != PaintedMode.Replace && File.Exists(meshPath) && RigFile.Read(meshPath) is var file && (apply || RigPaint.Marked(recipe, file)))
        {
            var taken = RigPaint.TakeIn(file, recipe, painted, out var unmarked);
            if (unmarked)
            {
                // No marks yet: what differs from the recipe as it was (still on disk) is painted.
                // That run makes the marks; this command's change then applies over them.
                var first = AutoRigger.Run(new RigOptions { In = meshPath, Out = meshPath, Painted = PaintedMode.Keep, Log = _ => { } });
                Log.Info($"marked {meshPath} from its recipe as it was: {first.Paint.Line()}");
                var marked = Recipe.Read(recipePath);
                (recipe.Painted, recipe.Written) = (marked.Painted, marked.Written);
                painted = PaintedMode.Default;
            }
            else if (taken > 0) Log.Info($"painted by hand since the last run: {taken} vertices, taken into the recipe");
        }
        File.WriteAllText(recipePath, recipe.Write());
        if (!apply) { Log.Info($"wrote {recipePath} (not applied: run `MeshConvert rig {meshPath}`)"); return; }
        var result = AutoRigger.Run(new RigOptions { In = meshPath, Out = meshPath, Painted = painted, Log = _ => { } });
        var rules = RigCheck.Run(Rigged.Load(meshPath));
        Log.Info($"wrote {recipePath} and {meshPath} ({result.Seconds:0.0} s); check score {RigCheck.Score(rules)}" +
                 (rules.Any(r => r.Status != "pass") ? ": " + string.Join("; ", rules.Where(r => r.Status != "pass").Select(r => $"{r.Status} {r.Name}")) : ""));
        Log.Info(result.Paint.Line());
        if (Garment.GarmentFiles.WornItemsNote(meshPath) is { } worn) Log.Info(worn);
    }

    private static int RigJointCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        const string usage = "rig joint <rigged.mesh> <Joint> set <x> <y> <z> | nudge <dx> <dy> <dz> | lock | unlock | snap | along <JointA> <JointB> <0..1> | height <y>  [--mirror 1] [--apply 0]";
        if (positional.Count < 3) throw new ArgumentException(usage);
        var mirror = Num(opts, "mirror", 0) != 0;
        var apply = Num(opts, "apply", 1) != 0;
        var painted = PaintedOption(opts);
        NoMore(opts);
        var (rig, recipe, recipePath) = LoadWithRecipe(positional[0]);
        var name = Recipe.Resolve(rig.Template, positional[1]);
        var joint = recipe.Find(name) ?? throw new ArgumentException($"the recipe has no joint {positional[1]} ({string.Join(" ", recipe.Joints.Select(j => j.Name))})");
        var bone = rig.Need(name);
        var verb = positional[2];
        var rest = positional.Skip(3).ToList();
        float Number(int k) => k < rest.Count && float.TryParse(rest[k], NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : throw new ArgumentException(usage);
        var by = "set";
        var p = joint.P;
        bool? locked = true;
        switch (verb)
        {
            case "set": p = new Vector3(Number(0), Number(1), Number(2)); break;
            case "nudge": p += new Vector3(Number(0), Number(1), Number(2)); break;
            case "lock": break;
            case "unlock": locked = false; break;
            case "height": p.Y = Number(0); by = "height"; break;
            case "snap":
                var cut = RigProbe.Cut(rig, bone) ?? (rig.Head[bone], Vector3.UnitY);
                var section = RigProbe.Section(rig.Mesh, cut.Point, cut.Axis);
                if (section.Contour == null) throw new ArgumentException($"no section of the mesh at {name}");
                var move = section.Centre - cut.Point;
                var axis = Vector3.Normalize(cut.Axis);
                p += move - axis * Vector3.Dot(move, axis);
                by = "snap";
                Log.Info($"{name}: section radius {section.Radius * 100:0.##} cm, was {section.Off / MathF.Max(1e-6f, section.Radius):0.00} of it off the centre");
                break;
            case "along":
                if (rest.Count != 3) throw new ArgumentException(usage);
                Vector3 a = PointOf(rig, rest[0]), b = PointOf(rig, rest[1]);
                var t = Number(2);
                // The limb's own centre line where the cut is the limb's (its centre near the straight line); inside the trunk (a collar bone) the straight line.
                var near = 0.35f * (b - a).Length();
                var line = RigProbe.Limb(rig.Mesh, a, b, 24).Select(r => r.Section.Contour != null && r.Section.Contains && (r.Section.Centre - r.Point).Length() <= near ? r.Section.Centre : r.Point).ToList();
                var total = 0f;
                for (var k = 0; k + 1 < line.Count; k++) total += (line[k + 1] - line[k]).Length();
                var at = Math.Clamp(t, 0, 1) * total;
                p = line[^1];
                for (var k = 0; k + 1 < line.Count; k++)
                {
                    var step = (line[k + 1] - line[k]).Length();
                    if (at <= step) { p = Vector3.Lerp(line[k], line[k + 1], step > 0 ? at / step : 0); break; }
                    at -= step;
                }
                by = $"along:{rest[0]}:{rest[1]}:{t.ToString("0.###", CultureInfo.InvariantCulture)}";
                break;
            default:
                throw new ArgumentException(usage);
        }
        var moved = verb is not ("lock" or "unlock");
        if (moved) recipe.Set(name, p, by, locked);
        else joint.Locked = locked!.Value;
        Log.Info($"{name}: ({V(joint.P)}){(moved ? " by " + by : "")}, {(joint.Locked ? "locked" : "unlocked")}");
        var other = Recipe.Other(name);
        if (mirror && other != name && recipe.Find(other) is { } twin)
        {
            if (moved) recipe.Set(other, new Vector3(2 * rig.Cx - p.X, p.Y, p.Z), string.Join(':', by.Split(':').Select(Recipe.Other)), locked);
            else twin.Locked = locked!.Value;
            Log.Info($"{other}: ({V(twin.P)}), {(twin.Locked ? "locked" : "unlocked")} (mirror)");
        }
        SaveAndApply(positional[0], recipe, recipePath, apply && (moved || false), painted);
        return 0;
    }

    private static int RigExtraCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        const string usage = "rig extra <rigged.mesh> add <Name> --parent <Bone> --points \"x y z; x y z; ...\" [--blend 0.35] | move <Name> <index> <x> <y> <z> | blend <Name> <share> | remove <Name> | find ears | list  [--mirror 1] [--apply 0]";
        if (positional.Count < 2) throw new ArgumentException(usage);
        var (rig, recipe, recipePath) = LoadWithRecipe(positional[0]);
        var apply = Num(opts, "apply", 1) != 0;
        var mirror = Num(opts, "mirror", 0) != 0;
        Vector3 Flip(Vector3 p) => new(2 * rig.Cx - p.X, p.Y, p.Z);
        ExtraChain Chain(string name) => recipe.Extras.Find(c => c.Name == name) ?? throw new ArgumentException($"no extra chain {name} ({string.Join(" ", recipe.Extras.Select(c => c.Name))})");
        switch (positional[1])
        {
            case "list":
                foreach (var c in recipe.Extras) Log.Info($"chain {c.Name} parent {c.Parent} blend {c.Blend:0.##} by {(c.Finder.Length > 0 ? c.Finder : "set")}: {string.Join(" | ", c.Points.Select(V))}");
                return 0;
            case "add":
            {
                if (positional.Count != 3) throw new ArgumentException(usage);
                var chain = new ExtraChain
                {
                    Name = positional[2], Parent = Recipe.Resolve(rig.Template, Take(opts, "parent") ?? "Head"), Blend = (float)Num(opts, "blend", 0.35), Finder = "set",
                    Points = (Take(opts, "points") ?? throw new ArgumentException(usage)).Split(';', StringSplitOptions.RemoveEmptyEntries).Select(p => Vec(p, "--points")).ToList(),
                };
                if (chain.Points.Count < 2) throw new ArgumentException("--points: at least a base and a tip");
                recipe.Extras.RemoveAll(c => c.Name == chain.Name);
                recipe.Extras.Add(chain);
                var other = Recipe.Other(chain.Name);
                if (mirror && other != chain.Name)
                {
                    recipe.Extras.RemoveAll(c => c.Name == other);
                    recipe.Extras.Add(new ExtraChain { Name = other, Parent = Recipe.Other(chain.Parent), Blend = chain.Blend, Finder = "set", Points = chain.Points.Select(Flip).ToList() });
                }
                break;
            }
            case "move":
            {
                if (positional.Count != 7) throw new ArgumentException(usage);
                var chain = Chain(positional[2]);
                var index = int.Parse(positional[3]);
                if ((uint)index >= (uint)chain.Points.Count) throw new ArgumentException($"chain {chain.Name} has points 0..{chain.Points.Count - 1}");
                chain.Points[index] = Vec(string.Join(' ', positional.Skip(4)), "move");
                chain.Finder = "set";
                if (mirror && recipe.Extras.Find(c => c.Name == Recipe.Other(chain.Name) && c != chain) is { } twin && index < twin.Points.Count)
                {
                    twin.Points[index] = Flip(chain.Points[index]);
                    twin.Finder = "set";
                }
                break;
            }
            case "blend":
            {
                if (positional.Count != 4) throw new ArgumentException(usage);
                var chain = Chain(positional[2]);
                chain.Blend = Floats(positional[3], 1, "blend")[0];
                if (mirror && recipe.Extras.Find(c => c.Name == Recipe.Other(chain.Name) && c != chain) is { } twin) twin.Blend = chain.Blend;
                break;
            }
            case "remove":
                if (positional.Count != 3) throw new ArgumentException(usage);
                Chain(positional[2]);
                recipe.Extras.RemoveAll(c => c.Name == positional[2] || (mirror && c.Name == Recipe.Other(positional[2])));
                break;
            case "find":
            {
                if (positional.Count != 3 || positional[2] != "ears") throw new ArgumentException("rig extra <mesh> find ears");
                var scan = new BodyScan(rig.Mesh);
                var shoulder = (rig.Head[rig.Need("LeftArm")].Y + rig.Head[rig.Need("RightArm")].Y) * 0.5f;
                var found = ExtraFinders.Ears(rig.Mesh, scan, rig.Head[rig.Need("Neck")].Y, scan.Narrowest(shoulder, scan.Top - 0.05f * scan.H), line => Log.Info(line));
                if (found.Count == 0) throw new ArgumentException("no ears found");
                if (found.Count == 2 && rig.Mesh.Mirror(rig.Cx, rig.Mesh.MirrorTolerance) != null) found[1].Points = found[0].Points.Select(Flip).ToList();
                foreach (var chain in found)
                {
                    chain.Parent = "Head";
                    recipe.Extras.RemoveAll(c => c.Name == chain.Name);
                    recipe.Extras.Add(chain);
                }
                break;
            }
            default:
                throw new ArgumentException(usage);
        }
        var painted = PaintedOption(opts);
        NoMore(opts);
        SaveAndApply(positional[0], recipe, recipePath, apply, painted);
        return 0;
    }

    private static int RigWeightCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        const string usage =
            "rig weight <rigged.mesh> list\n" +
            "rig weight <rigged.mesh> bone <Bone> [--reach 1] [--falloff 1] [--smooth 0] [--priority 0]\n" +
            "rig weight <rigged.mesh> region --only \"Head Neck LeftEar*\" --select \"above Neck\"\n" +
            "rig weight <rigged.mesh> assign --bone <Bone> [--weight 1] [--mode replace|add] --select \"sphere x y z r\"\n" +
            "rig weight <rigged.mesh> smooth [--bone <Bone>] [--iterations 2] --select \"bone LeftArm 0.2; below LeftArm\"\n" +
            "rig weight <rigged.mesh> blend --bone <Bone> --width <m> [--select \"sphere x y z r\"]   (the bone and the bone above it share their weight again across the joint, handed over smoothly over <m>)\n" +
            "rig weight <rigged.mesh> mirror [--from left|right] [--select all]\n" +
            "rig weight <rigged.mesh> remove bone|region|edit <index>\n" +
            "selections: sphere x y z r | box x0 y0 z0 x1 y1 z1 | above <Bone|y> | below <Bone|y> | bone <Bone> [min weight] | side left|right | all, joined by `;`  [--apply 0]";
        if (positional.Count < 2) throw new ArgumentException(usage + "\n" + RigCopyUsage);
        if (RigWeightInPlace(positional, opts) is { } inPlace) return inPlace;
        if (RigCopyCommand(positional, opts) is { } copied) return copied;
        var (rig, recipe, recipePath) = LoadWithRecipe(positional[0]);
        var apply = Num(opts, "apply", 1) != 0;
        string Bone(string? name) => name == null ? throw new ArgumentException(usage) : rig.Short[rig.Need(name)];
        List<Select> Selection() => Recipe.ParseSelects(Take(opts, "select") ?? "all");
        switch (positional[1])
        {
            case "list":
                for (var k = 0; k < recipe.Bones.Count; k++) Log.Info($"bone {k}: {recipe.Bones[k].Bone} reach {recipe.Bones[k].Reach} falloff {recipe.Bones[k].Falloff} smooth {recipe.Bones[k].Smooth} priority {recipe.Bones[k].Priority}");
                for (var k = 0; k < recipe.Regions.Count; k++) Log.Info($"region {k}: only {string.Join(' ', recipe.Regions[k].Only)} where {string.Join("; ", recipe.Regions[k].Where.Select(s => s.Kind + " " + s.Name + string.Concat(s.N.Select(n => " " + n))))}");
                for (var k = 0; k < recipe.Edits.Count; k++) Log.Info($"edit {k}: {recipe.Edits[k].Op} {recipe.Edits[k].Bone} where {string.Join("; ", recipe.Edits[k].Where.Select(s => s.Kind + " " + s.Name + string.Concat(s.N.Select(n => " " + n))))}");
                return 0;
            case "bone":
            {
                if (positional.Count != 3) throw new ArgumentException(usage);
                var name = Bone(positional[2]);
                var existing = recipe.Bones.Find(b => b.Bone == name) ?? new BoneSetting { Bone = name };
                existing.Reach = (float)Num(opts, "reach", existing.Reach);
                existing.Falloff = (float)Num(opts, "falloff", existing.Falloff);
                existing.Smooth = (int)Num(opts, "smooth", existing.Smooth);
                existing.Priority = (float)Num(opts, "priority", existing.Priority);
                recipe.Bones.RemoveAll(b => b.Bone == name);
                if (existing.Reach != 1 || existing.Falloff != 1 || existing.Smooth != 0 || existing.Priority != 0) recipe.Bones.Add(existing);
                break;
            }
            case "region":
                recipe.Regions.Add(new RegionRule { Only = Recipe.Words(Take(opts, "only") ?? throw new ArgumentException(usage)), Where = Selection() });
                break;
            case "assign":
                recipe.Edits.Add(new WeightEdit { Op = "assign", Bone = Bone(Take(opts, "bone")), Weight = (float)Num(opts, "weight", 1), Mode = Take(opts, "mode") ?? "replace", Where = Selection() });
                break;
            case "smooth":
                recipe.Edits.Add(new WeightEdit { Op = "smooth", Bone = Take(opts, "bone") is { } b ? Bone(b) : "", Iterations = (int)Num(opts, "iterations", 2), Where = Selection() });
                break;
            case "blend":
            {
                var bone = Bone(Take(opts, "bone"));
                var width = (float)Num(opts, "width", 0);
                if (width <= 0) throw new ArgumentException("rig weight blend: --width <metres> (the stretch across the joint over which the bone above hands over to the bone)");
                // Unless told where, around the joint only: as far as the width and the joint's zone reach.
                var where = opts.ContainsKey("select") ? Selection() : null;
                if (where == null)
                {
                    var at = rig.Head[rig.Need(bone)];
                    var reach = MathF.Max(width, JointScan.Zones(rig).Find(z => z.Name == bone)?.Radius * JointScan.Reach ?? width);
                    where = [new Select { Kind = "sphere", N = [at.X, at.Y, at.Z, reach] }];
                }
                recipe.Edits.Add(new WeightEdit { Op = "blend", Bone = bone, Width = width, Where = where });
                break;
            }
            case "mirror":
                recipe.Edits.Add(new WeightEdit { Op = "mirror", From = Take(opts, "from") ?? "left", Where = Selection() });
                break;
            case "remove":
            {
                if (positional.Count != 4 || !int.TryParse(positional[3], out var index)) throw new ArgumentException(usage);
                var count = positional[2] switch { "bone" => recipe.Bones.Count, "region" => recipe.Regions.Count, "edit" => recipe.Edits.Count, _ => throw new ArgumentException(usage) };
                if ((uint)index >= (uint)count) throw new ArgumentException($"{positional[2]} {index}: there are {count}");
                if (positional[2] == "bone") recipe.Bones.RemoveAt(index);
                else if (positional[2] == "region") recipe.Regions.RemoveAt(index);
                else recipe.Edits.RemoveAt(index);
                break;
            }
            default:
                throw new ArgumentException(usage);
        }
        var painted = PaintedOption(opts);
        NoMore(opts);
        SaveAndApply(positional[0], recipe, recipePath, apply, painted);
        return 0;
    }

    private static JsonArray J(Vector3 p) => new(Math.Round(p.X, 4), Math.Round(p.Y, 4), Math.Round(p.Z, 4));

    private static int RigSectionCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 1) throw new ArgumentException("rig section <mesh> --y <height> | --joint <Bone> | --at \"x y z\" --normal \"x y z\"  [--json file]");
        var jointName = Take(opts, "joint");
        var y = Take(opts, "y");
        var atText = Take(opts, "at");
        var normalText = Take(opts, "normal");
        var json = Take(opts, "json");
        NoMore(opts);
        RigMesh mesh;
        Vector3 point, normal;
        if (jointName != null)
        {
            var rig = Rigged.Load(positional[0]);
            var bone = rig.Need(jointName);
            (point, normal) = RigProbe.Cut(rig, bone) ?? (rig.Head[bone], Vector3.UnitY);
            if (normalText != null) normal = Vec(normalText, "--normal");
            point = rig.Head[bone];
            mesh = rig.Mesh;
        }
        else
        {
            var file = RigFile.Read(positional[0]);
            mesh = RigMesh.Build(file.Vertices, file.Faces);
            normal = normalText != null ? Vec(normalText, "--normal") : Vector3.UnitY;
            point = atText != null ? Vec(atText, "--at") : y != null ? new Vector3((mesh.Min.X + mesh.Max.X) * 0.5f, Floats(y, 1, "--y")[0], (mesh.Min.Z + mesh.Max.Z) * 0.5f) : throw new ArgumentException("--y, --joint or --at");
        }
        normal = Vector3.Normalize(normal);
        var contours = mesh.Slice(normal, Vector3.Dot(point, normal)).OrderByDescending(c => MathF.Abs(c.Area)).ToList();
        var sb = new StringBuilder($"section through ({V(point)}) across ({V(normal)}): {contours.Count} contours\n");
        var list = new JsonArray();
        foreach (var c in contours)
        {
            var contains = RigProbe.Contains(c, point, normal);
            var radius = MathF.Sqrt(MathF.Abs(c.Area) / MathF.PI);
            sb.Append($"  centre ({V(c.Centroid)})  size ({V(c.Extent)})  around {c.Perimeter * 100:0.#} cm  radius {radius * 100:0.##} cm{(contains ? $"  holds the point, {(c.Centroid - point).Length() / MathF.Max(radius, 1e-6f):0.00} of the radius off its centre" : "")}\n");
            list.Add(new JsonObject { ["centre"] = J(c.Centroid), ["min"] = J(c.Min), ["max"] = J(c.Max), ["perimeter"] = Math.Round(c.Perimeter, 4), ["radius"] = Math.Round(radius, 4), ["holdsPoint"] = contains });
        }
        Log.Info(sb.ToString().TrimEnd());
        if (json != null) File.WriteAllText(json, new JsonObject { ["point"] = J(point), ["normal"] = J(normal), ["contours"] = list }.ToJsonString(Indented));
        return 0;
    }

    private static int RigLimbCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 3) throw new ArgumentException("rig limb <rigged.mesh> <JointA|x,y,z> <JointB|x,y,z> [--steps 20] [--json file]");
        var steps = (int)Num(opts, "steps", 20);
        var json = Take(opts, "json");
        NoMore(opts);
        var rig = Rigged.Load(positional[0]);
        Vector3 a = PointOf(rig, positional[1]), b = PointOf(rig, positional[2]);
        var rows = RigProbe.Limb(rig.Mesh, a, b, steps);
        var sb = new StringBuilder($"limb {positional[1]} -> {positional[2]}: {(b - a).Length() * 100:0.#} cm\n{"t",5} {"centre",26} {"radius cm",9} {"line off",8} {"contours",8}\n");
        var list = new JsonArray();
        foreach (var (t, p, s) in rows)
        {
            if (s.Contour == null) { sb.Append($"{t,5:0.00} (no section)\n"); continue; }
            var off = s.Off / MathF.Max(s.Radius, 1e-6f);
            sb.Append($"{t,5:0.00} {V(s.Centre),26} {s.Radius * 100,9:0.00} {off,8:0.00} {s.Contours,8}{(s.Contains ? "" : "  (the line is outside this section)")}\n");
            list.Add(new JsonObject { ["t"] = Math.Round(t, 3), ["centre"] = J(s.Centre), ["radius"] = Math.Round(s.Radius, 4), ["off"] = Math.Round(off, 3), ["inside"] = s.Contains, ["contours"] = s.Contours });
        }
        var good = rows.Where(r => r.Section.Contour != null && r.Section.Contains).ToList();
        if (good.Count > 2)
        {
            var thin = good.MinBy(r => r.Section.Radius);
            var away = good.MaxBy(r => r.Section.Off / MathF.Max(r.Section.Radius, 1e-6f));
            Vector3 first = good[0].Section.Centre, last = good[^1].Section.Centre;
            var chord = Vector3.Normalize(last - first);
            var bend = good.MaxBy(r => ((r.Section.Centre - first) - chord * Vector3.Dot(r.Section.Centre - first, chord)).Length());
            var bendBy = ((bend.Section.Centre - first) - chord * Vector3.Dot(bend.Section.Centre - first, chord)).Length();
            sb.Append($"thinnest at t {thin.T:0.00} (radius {thin.Section.Radius * 100:0.00} cm); the line is farthest off the centre at t {away.T:0.00} ({away.Section.Off / MathF.Max(away.Section.Radius, 1e-6f):0.00} of the radius); the centreline bends most at t {bend.T:0.00} ({bendBy * 100:0.0} cm off straight)\n");
        }
        Log.Info(sb.ToString().TrimEnd());
        if (json != null) File.WriteAllText(json, new JsonObject { ["from"] = J(a), ["to"] = J(b), ["rows"] = list }.ToJsonString(Indented));
        return 0;
    }

    private static int RigJointsCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 1) throw new ArgumentException("rig joints <rigged.mesh> [--json file]");
        var json = Take(opts, "json");
        NoMore(opts);
        var rig = Rigged.Load(positional[0]);
        var rows = RigProbe.Joints(rig);
        var sb = new StringBuilder($"{"joint",-20} {"position",-26} {"inside",6} {"off centre",10} {"length cm",9} {"x template",10} {"mirror cm",9}  placed\n");
        var list = new JsonArray();
        foreach (var r in rows)
        {
            var placed = rig.Recipe?.Find(r.Name) is { } j ? j.By + (j.Locked ? " locked" : "") : rig.Extra[r.Bone] ? "extra" : "";
            string N(float v, string format, float scale = 1) => float.IsNaN(v) ? "-" : (v * scale).ToString(format, CultureInfo.InvariantCulture);
            sb.Append($"{r.Name,-20} {V(r.P),-26} {(r.Inside ? "yes" : "NO"),6} {N(r.Off, "0.00"),10} {N(r.Length, "0.0", 100),9} {N(r.TemplateRatio, "0.00"),10} {N(r.Mirror, "0.00", 100),9}  {placed}\n");
            list.Add(new JsonObject
            {
                ["name"] = r.Name, ["position"] = J(r.P), ["inside"] = r.Inside, ["offCentre"] = float.IsNaN(r.Off) ? null : Math.Round(r.Off, 3), ["length"] = Math.Round(r.Length, 4),
                ["xTemplate"] = float.IsNaN(r.TemplateRatio) ? null : Math.Round(r.TemplateRatio, 3), ["mirror"] = float.IsNaN(r.Mirror) ? null : Math.Round(r.Mirror, 4), ["placed"] = placed,
            });
        }
        sb.Append("off centre: the joint's distance from the centre of its limb's section, as a share of the section's radius; x template: the bone's length against the template's, both as shares of the height");
        Log.Info(sb.ToString());
        if (json != null) File.WriteAllText(json, new JsonObject { ["mesh"] = rig.Path, ["height"] = Math.Round(rig.Mesh.H, 4), ["joints"] = list }.ToJsonString(Indented));
        return 0;
    }

    private static int RigShouldersCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 1) throw new ArgumentException("rig shoulders <rigged.mesh>");
        NoMore(opts);
        var rig = Rigged.Load(positional[0]);
        foreach (var r in ShoulderProbe.Run(rig))
        {
            var s = r.Shape;
            Log.Info($"{r.Side}Arm ({V(r.Joint)}): to the surface up {r.Up * 100:0.0} cm, out {r.Out * 100:0.0}, front {r.Front * 100:0.0}, back {r.Back * 100:0.0}" +
                     (s.Found
                         ? $"; arm radius {s.Radius * 100:0.0} cm, {s.Droop:0} deg under level (line from the {r.Line}); armpit ({V(s.Pit)}), shoulder top {s.Top:0.####} ({(s.Top - s.Pit.Y) / s.Radius:0.00} radii over it); " +
                           $"the joint is {r.Rise:0.00} of the way up from the armpit, {r.Outside:0.00} radii outside it, {r.OffLine:0.00} radii over the arm's line, {r.Over / s.Radius:0.00} r under the surface across it; up {r.Up / s.Radius:0.00} r, out {r.Out / s.Radius:0.00} r, half depth {(r.Front + r.Back) * 0.5f / s.Radius:0.00} r, {(r.Front - r.Back) * 0.5f / s.Radius:0.00} r behind the middle of the depth"
                         : "; the shoulder's shape was not read"));
        }
        return 0;
    }

    private static int RigTuneCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        const string usage = "rig tune <rigged.mesh> [--joint \"Bone ...\"] [--knobs \"above blend reach place\"] [--clips-from character.mesh] [--clips 0] [--poses file] [--mirror 0] [--hard guard|report] [--hard-slack 0.05] [--hard-drop 1] [--painted keep|replace] [--seconds 120] [--write 1] [--json file] [--sheet png]   (no --joint: every body joint the doctor fails; exit code 2 while a tuned joint still fails)";
        if (positional.Count != 1) throw new ArgumentException(usage);
        var o = new TuneOptions
        {
            Mesh = positional[0], Joints = Recipe.Words(Take(opts, "joint") ?? ""), Poses = PoseSet.Load(Take(opts, "poses")), Clips = Num(opts, "clips", 1) != 0, ClipsFrom = Take(opts, "clips-from"),
            Mirror = Num(opts, "mirror", 1) != 0, Seconds = Num(opts, "seconds", 120), Write = Num(opts, "write", 0) != 0, Sheet = Take(opts, "sheet"),
            Painted = PaintedOption(opts), Hard = Take(opts, "hard") ?? "guard", HardSlack = Num(opts, "hard-slack", RigTune.HardSlack), HardScoreDrop = (float)Num(opts, "hard-drop", RigTune.HardScoreDrop),
        };
        if (o.Hard is not ("guard" or "report")) throw new ArgumentException($"--hard {o.Hard}: guard (a setting that makes a pose marked hard worse is refused) or report (kept, and said)");
        if (Take(opts, "knobs") is { } knobs) o.Knobs = Recipe.Words(knobs);
        var json = Take(opts, "json");
        NoMore(opts);
        if (!File.Exists(AutoRigger.RecipePathFor(o.Mesh)))
            throw o.Write ? Master.Refused(o.Mesh, "rig tune --write 1", $"no rig recipe {Path.GetFileName(AutoRigger.RecipePathFor(o.Mesh))}")
                : new ArgumentException($"rig tune tries the rig recipe's settings: {Path.GetFileName(o.Mesh)} has none (a hand-edited master). Its weights are changed in place: {Master.InPlaceVerbs}");
        var result = RigTune.Run(o);
        foreach (var line in RigTune.Table(result).TrimEnd().Split('\n')) Log.Info(line);
        if (result.Sheet != null) Log.Info($"wrote {result.Sheet}");
        if (json != null) { File.WriteAllText(json, result.Json().ToJsonString(Indented)); Log.Info($"wrote {json}"); }
        return result.StillFails ? 2 : 0;
    }

    private static int RigDoctorCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        const string usage = "rig doctor <rigged.mesh> [--poses file] [--clips 0] [--check 0] [--joint \"Bone ...\"] [--top 12] [--json file] [--sheet png] [--crops dir] [--table 1] [--clips-from character.mesh]   (exit code 2 when a fault fails)";
        if (positional.Count != 1) throw new ArgumentException(usage);
        var o = new DoctorOptions { Poses = PoseSet.Load(Take(opts, "poses")), Clips = Num(opts, "clips", 1) != 0, Static = Num(opts, "check", 1) != 0, ThroughEvery = (int)Num(opts, "through-every", 4), ClipsFrom = Take(opts, "clips-from") };
        var only = Take(opts, "joint");
        var top = (int)Num(opts, "top", 12);
        var json = Take(opts, "json");
        var sheet = Take(opts, "sheet");
        var crops = Take(opts, "crops");
        var table = Num(opts, "table", 0) != 0;
        NoMore(opts);
        var rig = Rigged.Load(positional[0]);
        if (only != null)
        {
            o.Only = [.. Recipe.Words(only).Select(name => rig.Short[rig.Need(name)])];
            o.Static = false;
        }
        if (table)
        {
            // Every reading of the named joints (or of all), pose by pose: what the faults are picked from.
            var clips = o.Clips ? RigDoctor.ClipsOf(o.ClipsFrom ?? rig.Path).Select(c => (c.Name, Play: ClipPlayback.Load(rig, c.Path))).ToList() : [];
            foreach (var zone in JointScan.Zones(rig).Where(z => o.Only == null || o.Only.Contains(z.Name)))
            {
                Log.Info($"{zone.Name}: radius {zone.Radius * 100:0.0} cm, {zone.Vertices.Length} vertices, weight jump {zone.Jump:0.00} across an edge {zone.JumpLength:0.00} radii long");
                Log.Info($"  {"pose",-18} {"bend",5} {"volume",7} {"gain",12} {"loss",12} {"stretch",8} {"squash",7} {"crease",7} {"radii",5} {"ridge",6} {"radii",5}");
                void Row(string where, Posed posed)
                {
                    var r = JointScan.Read(rig, zone, posed);
                    if (r.Bend < JointScan.MinBend) return;
                    Log.Info($"  {where,-18} {r.Bend,5:0} {r.Volume,7:+0.00;-0.00} {r.Gain,6:0.00} {r.GainSide,-5} {r.Loss,6:0.00} {r.LossSide,-5} {r.Stretch,8:0.00} {r.Squash,7:0.00} {r.Crease,7:0} {r.CreaseLength,5:0.0} {r.Ridge,6:0} {r.RidgeLength,5:0.0}");
                }
                foreach (var pose in o.Poses) Row(pose.Name, PoseTest.Apply(rig, pose));
                foreach (var (name, play) in clips)
                {
                    // A clip's worst frame for this joint.
                    var worst = Enumerable.Range(0, play.Frames).MaxBy(f => JointScan.Read(rig, zone, play.Skin(f)) is var r && r.Bend >= JointScan.MinBend ? MathF.Abs(r.Volume) : -1);
                    Row($"{name}:{worst}", play.Skin(worst));
                }
            }
            return 0;
        }
        var report = RigDoctor.Run(rig, o);
        if (sheet != null) RigDoctor.Sheet(rig, report).Save(sheet);
        if (crops != null) RigDoctor.Crops(rig, report, crops, top);
        Log.Info(RigDoctor.Table(report, top).TrimEnd());
        if (sheet != null) Log.Info($"wrote {sheet}");
        if (crops != null) Log.Info($"wrote {report.Faults.Count(f => f.CropFile != null)} close-ups into {crops}");
        if (json != null) File.WriteAllText(json, RigDoctor.Json(rig, report, sheet == null ? null : Path.GetFullPath(sheet).Replace('\\', '/')).ToJsonString(Indented));
        return report.Fails > 0 ? 2 : 0;
    }

    private static int RigRomCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 1) throw new ArgumentException("rig rom <rigged.mesh> [--poses file] [--name rom] [--fps 2] [--json file] [--editor-script file]   (the test poses as one clip of the mesh: a pose a frame, one marker a pose, named after it)");
        var poses = PoseSet.Load(Take(opts, "poses"));
        var name = Take(opts, "name") ?? "rom";
        var fps = Num(opts, "fps", RigRom.DefaultFps);
        var json = Take(opts, "json");
        var script = Take(opts, "editor-script");
        NoMore(opts);
        var result = RigRom.Run(positional[0], poses, name, fps);
        Log.Info($"wrote {result.AnimPath}: {result.Markers.Count} frames at {fps:0.##} fps, a pose a frame ({string.Join(", ", result.Markers.Select(m => $"{m.Frame:0} {m.Name}"))}); read back, its frames are within {result.Error * 1000:0.###} mm of the poses" +
                 (result.MeshChanged ? $"; listed as clip {result.Name} in {Path.GetFileName(positional[0])}" : ""));
        for (var k = 0; k < result.Markers.Count; k++)
            Log.Info($"  {result.Markers[k].Name,-15} the editor's stretch overlay: squashed {result.Overlay[k].Squashed}, stretched {result.Overlay[k].Stretched} of {result.Overlay[k].Vertices} vertices ({result.Overlay[k].Near} within {EditorStretch.NearShare * 100:0.#} % of a mark)" +
                     (result.Posed[k].Squashed != result.Overlay[k].Squashed || result.Posed[k].Stretched != result.Overlay[k].Stretched ? $"; on the pose itself {result.Posed[k].Squashed}/{result.Posed[k].Stretched}" : ""));
        if (script != null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(script))!);
            File.WriteAllText(script, RigRom.EditorScript(result, Path.GetFileNameWithoutExtension(positional[0])));
            result.EditorScript = Path.GetFullPath(script);
            Log.Info($"wrote {script}: the editor holds each marker and asserts these counts (editor --project <root> --background --script {script} --quit-after 120; exit code 1 on a mismatch)");
        }
        if (json != null) File.WriteAllText(json, result.Json(positional[0]).ToJsonString(Indented));
        return 0;
    }

    private static int RigCarryCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 2) throw new ArgumentException("rig carry <from rigged.mesh> <into.mesh> [--out <mesh>] [--tolerance 0.0005] [--force 1]   (the bones and weights of one mesh into another with the same vertices; the rest of that file is kept)");
        var output = Take(opts, "out") ?? positional[1];
        var tolerance = (float)Num(opts, "tolerance", 0.0005);
        var force = Num(opts, "force", 0) != 0;
        var replace = Num(opts, "replace", 0) != 0;
        NoMore(opts);
        // Bones and weights carried over a rigged mesh without its recipe (a hand-edited master) replace its own: only on purpose.
        if (!replace && File.Exists(output) && !File.Exists(AutoRigger.RecipePathFor(output)) && RigFile.Read(output).HasBones)
            throw new RefusedException(Master.Message(output, "rig carry", $"no rig recipe {Path.GetFileName(AutoRigger.RecipePathFor(output))}") + " `rig carry ... --replace 1` replaces its bones and weights on purpose.");
        var result = RigCarry.Run(positional[0], positional[1], tolerance, force);
        File.WriteAllText(output, result.Text);
        Log.Info($"wrote {output}: {result.Vertices} vertices' weights and the bones of {Path.GetFileName(positional[0])} ({result.ByIndex} paired by index, {result.ByPlace} by place)" +
                 (result.Added.Count > 0 ? $"; new bones {string.Join(", ", result.Added)}" : "") + (result.Dropped.Count > 0 ? $"; dropped bones {string.Join(", ", result.Dropped)}" : ""));
        if (result.Moved > 0.0005f)
            Log.Warning($"joints moved, {result.MovedBone} the farthest ({result.Moved * 100:0.0} cm)" +
                        (result.Clips > 0 ? $": the {result.Clips} clips this mesh lists were keyed against the old rest pose. Make them again with the command that made them (`MeshConvert clip set <source.mesh> {output}`), and check a ragdoll or sockets placed from the old joints" : ""));
        return 0;
    }

    private static int RigCheckCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 1) throw new ArgumentException("rig check <rigged.mesh> [--json file]");
        var json = Take(opts, "json");
        NoMore(opts);
        var rig = Rigged.Load(positional[0]);
        var rules = RigCheck.Run(rig);
        Log.Info(RigCheck.Table(rules).TrimEnd());
        if (json != null) File.WriteAllText(json, RigCheck.Json(rig, rules).ToJsonString(Indented));
        return rules.Any(r => r.Status == "fail") ? 2 : 0;
    }

    private static int RigPoseCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 1) throw new ArgumentException("rig pose <rigged.mesh> [--poses file] [--json file] [--sheet png] [--stretch png]");
        var poses = PoseSet.Load(Take(opts, "poses"));
        var json = Take(opts, "json");
        var sheet = Take(opts, "sheet");
        var stretch = Take(opts, "stretch");
        NoMore(opts);
        var rig = Rigged.Load(positional[0]);
        var run = PoseTest.Run(rig, poses);
        Log.Info(PoseTest.Table(run).TrimEnd());
        if (json != null) File.WriteAllText(json, run.ToJsonString(Indented));
        if (sheet != null) RigSheets.Make(rig, "pose", poses).Save(sheet);
        if (stretch != null) RigSheets.Make(rig, "stretch", poses).Save(stretch);
        return 0;
    }

    private static int RigCompareCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 2 || opts.Count > 0) throw new ArgumentException("rig compare <before.json> <after.json>   (two `rig pose --json` runs)");
        Log.Info(PoseTest.Compare(JsonNode.Parse(File.ReadAllText(positional[0]))!, JsonNode.Parse(File.ReadAllText(positional[1]))!).TrimEnd());
        return 0;
    }

    private static int RigBipedCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 1) throw new ArgumentException("rig biped <out.mesh> [--height 1.7] [--cell 0.015] [--arms-down 45] [--joints json]");
        var o = new BipedOptions { Height = (float)Num(opts, "height", 1.7), Cell = (float)Num(opts, "cell", 0.015), ArmsDown = (float)Num(opts, "arms-down", 45) };
        var joints = Take(opts, "joints");
        var replace = Num(opts, "replace", 0) != 0;
        NoMore(opts);
        Master.Exists(positional[0], "rig biped", replace);
        var biped = BipedGen.Make(o);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(positional[0]))!);
        File.WriteAllText(positional[0], biped.MeshText());
        if (joints != null)
        {
            var json = new JsonObject();
            foreach (var (name, p) in biped.Joints) json[name] = new JsonArray(Math.Round(p.X, 5), Math.Round(p.Y, 5), Math.Round(p.Z, 5));
            File.WriteAllText(joints, json.ToJsonString(Indented));
        }
        Log.Info($"wrote {positional[0]} ({biped.Vertices.Count} vertices, {biped.Faces.Count} quads, {biped.Joints.Count} known joints)");
        return 0;
    }

    private static int RigBenchCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        var dir = Take(opts, "dir");
        if (positional.Count == 0 || dir == null) throw new ArgumentException("rig bench biped|[<name>=]<mesh> ... --dir <work dir> [--json file] [--poses file]");
        var json = Take(opts, "json");
        var poses = PoseSet.Load(Take(opts, "poses"));
        NoMore(opts);
        var rows = new JsonArray();
        foreach (var entry in positional)
        {
            var cut = entry.IndexOf('=');
            var source = cut > 0 ? entry[(cut + 1)..] : entry;
            var name = cut > 0 ? entry[..cut] : Path.GetFileNameWithoutExtension(entry);
            if (source != "biped" && !File.Exists(source)) throw new ArgumentException($"no {source}");
            Log.Info($"bench {name}: {source}");
            rows.Add(RigBench.Run(name, source, dir, poses, _ => { }));
        }
        Log.Info(RigBench.Table(rows).TrimEnd());
        if (json != null) File.WriteAllText(json, rows.ToJsonString(Indented));
        return 0;
    }
}
