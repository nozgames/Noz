//
//  `rig`: a .mesh and its recipe to the rigged .mesh.
//
//    RigFile     the .mesh as text: its vertices and polygons read, and written back with only the
//                `bones` node and each vertex's weights replaced (every other byte as it was:
//                polygons, gradients, tones, parts, sharp edges, clips, ragdoll, sockets);
//    AutoRigger  placement (a mesh not yet standing as a character: lateral axis onto X, facing
//                +Z, feet on y = 0, centred, --height), the fit of whatever joints the recipe
//                lacks (all that are not locked with refit), the bones, the weights, the files;
//    Rigged      a rigged .mesh read back for the queries, the checks, the pose test and the
//                renders: what they see is what the file holds.
//
//  A mesh rigged here is marked in its .meta: `[rig]` `template = <name>` (the editor keeps
//  groups it does not know when it saves a .meta).
//

using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using MeshConvert.Rig;
using NoZ;

namespace MeshConvert.AutoRig;

public sealed partial class RigFile
{
    public string Text = "";
    public string Path = "";
    public List<Vector3> Vertices = [];
    public List<int[]> Faces = [];
    public List<string> FaceGradients = [];
    public List<float> FaceTones = [];      // one a face (its first corner's when its corners differ), NaN when it names none
    private readonly List<(int Start, int End, string Indent, string[] Xyz)> _lines = [];
    private List<(string Name, int Start, int End)> _spans = [];

    [GeneratedRegex(@"\bw\s+(""[^""]*""|\S+)\s+([-+0-9.eE]+)")]
    private static partial Regex WeightPattern();

    public bool HasBones => _spans.Any(s => s.Name == "bones");

    // A top-level node's text as written (null: the file has none).
    public string? Node(string name) => _spans.FindIndex(s => s.Name == name) is var k and >= 0 ? Text[_spans[k].Start.._spans[k].End] : null;

    public static RigFile Read(string path) => Parse(File.ReadAllText(path), path);

    public static RigFile Parse(string text, string path)
    {
        var file = new RigFile { Text = text, Path = path, _spans = RigMath.TopLevelSpans(text) };
        static float F(string s) => float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
        foreach (var (name, start, end) in file._spans)
        {
            if (name is not ("vertices" or "faces")) continue;
            var at = text.IndexOf('\n', start) + 1;
            while (at > 0 && at < end)
            {
                var stop = text.IndexOf('\n', at);
                if (stop < 0 || stop > end) stop = end;
                var line = text[at..stop].TrimEnd('\r');
                var trimmed = line.TrimStart();
                if (name == "vertices" && trimmed.StartsWith("v ", StringComparison.Ordinal))
                {
                    var words = trimmed.Split([' ', '\t'], 5, StringSplitOptions.RemoveEmptyEntries);
                    if (words.Length < 4) throw new InvalidDataException($"{path}: vertex line `{trimmed}`");
                    if (trimmed.Contains('{') && !trimmed.Contains('}')) throw new InvalidDataException($"{path}: a vertex over several lines is not read (`{trimmed}`)");
                    file.Vertices.Add(new Vector3(F(words[1]), F(words[2]), F(words[3])));
                    file._lines.Add((at, at + line.Length, line[..(line.Length - trimmed.Length)], [words[1], words[2], words[3]]));
                }
                else if (name == "faces" && trimmed.StartsWith("f ", StringComparison.Ordinal))
                {
                    var corners = new List<int>();
                    var gradient = "";
                    var tone = float.NaN;
                    foreach (var word in trimmed.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries).Skip(1))
                    {
                        if (word.StartsWith("gradient=", StringComparison.Ordinal)) gradient = word[9..].Trim('"');
                        if (word.StartsWith("tone=", StringComparison.Ordinal)) tone = F(word[5..]);
                        if (word.Contains('=') || word.StartsWith('{')) { if (word.StartsWith('{')) break; continue; }
                        if (int.TryParse(word, out var corner)) corners.Add(corner);
                    }
                    file.Faces.Add([.. corners]);
                    if (trimmed.IndexOf('{') is var brace and >= 0 && trimmed[(brace + 1)..].Split([' ', '\t', ';', '}'], StringSplitOptions.RemoveEmptyEntries) is ["tone", var first, ..]) tone = F(first);
                    file.FaceGradients.Add(gradient);
                    file.FaceTones.Add(tone);
                }
                at = stop + 1;
            }
        }
        if (file.Vertices.Count == 0 || file.Faces.Count == 0) throw new InvalidDataException($"{path}: no vertices or no faces (a .mesh with `vertices` and `faces` nodes)");
        return file;
    }

    // A face's colour as its line writes it (" gradient=... tone=..."), for a surface composed of several files.
    public string FacePaint(int face)
    {
        var text = face < FaceGradients.Count && FaceGradients[face].Length > 0 ? " gradient=" + RigMath.KdlString(FaceGradients[face]) : "";
        return face < FaceTones.Count && !float.IsNaN(FaceTones[face]) ? text + " tone=" + FaceTones[face].ToString("R", CultureInfo.InvariantCulture) : text;
    }

    // Each vertex's weights as the file has them (bone names as written).
    public (string Bone, float W)[][] Weights()
    {
        var result = new (string, float)[_lines.Count][];
        for (var v = 0; v < _lines.Count; v++)
        {
            var line = Text[_lines[v].Start.._lines[v].End];
            var brace = line.IndexOf('{');
            result[v] = brace < 0
                ? []
                : WeightPattern().Matches(line, brace).Select(m => (m.Groups[1].Value.Trim('"'), float.Parse(m.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture))).ToArray();
        }
        return result;
    }

    // The text with the bones node and the vertices' weights replaced (positions too when given).
    // An `exact` vertex's weights are written as they are (painted by hand), the others to 0.001.
    // `only`: the vertices whose lines are written (the others left as they are, byte for byte).
    public string Write(string bonesText, IReadOnlyList<(string Bone, float W)[]> weights, IReadOnlyList<Vector3>? positions, bool[]? exact = null, bool[]? only = null)
    {
        var newline = Text.Contains("\r\n") ? "\r\n" : "\n";
        var edits = new List<(int Start, int End, string With)>();
        var bones = _spans.FindIndex(s => s.Name == "bones");
        var text = bonesText.Replace("\r\n", "\n").Replace("\n", newline);
        if (bones >= 0) edits.Add((_spans[bones].Start, _spans[bones].End, text));
        else
        {
            var before = _spans.FindIndex(s => s.Name is "clips" or "props" or "cameras" or "ragdoll" or "swing" or "vertices" or "faces" or "edges" or "sockets");
            var at = before >= 0 ? _spans[before].Start : Text.Length;
            edits.Add((at, at, text));
        }
        for (var v = 0; v < _lines.Count; v++)
        {
            if (only != null && !only[v]) continue;
            var (start, end, indent, xyz) = _lines[v];
            var sb = new StringBuilder(indent).Append("v ");
            if (positions != null) sb.Append(RigMath.Num(positions[v].X, 4)).Append(' ').Append(RigMath.Num(positions[v].Y, 4)).Append(' ').Append(RigMath.Num(positions[v].Z, 4));
            else sb.Append(xyz[0]).Append(' ').Append(xyz[1]).Append(' ').Append(xyz[2]);
            // A corner's name stays (docs/MeshFormat.md "Corners").
            if (Text[start..end].Split('{')[0].Split([' ', '\t'], 5, StringSplitOptions.RemoveEmptyEntries) is { Length: 5 } words) sb.Append(' ').Append(words[4].TrimEnd());
            if (weights[v].Length > 0)
                sb.Append(" { ").Append(string.Join("; ", weights[v].Select(w => $"w {RigMath.KdlString(w.Bone)} {(exact != null && exact[v] ? RigPaint.Format(w.W) : RigMath.Num(w.W, RigMath.WeightDecimals))}"))).Append(" }");
            edits.Add((start, end, sb.ToString()));
        }
        var result = new StringBuilder(Text.Length + 64 * _lines.Count);
        var cursor = 0;
        foreach (var (start, end, with) in edits.OrderBy(e => e.Start).ThenBy(e => e.End))
        {
            result.Append(Text, cursor, start - cursor).Append(with);
            cursor = end;
        }
        return result.Append(Text, cursor, Text.Length - cursor).ToString();
    }
}

public sealed class RigOptions
{
    public string In = "", Out = "";
    public string? RecipePath;
    public string Template = "";            // "" = the recipe's, else human
    public double Height;
    public int Digits;
    public List<string> Finders = [];
    public bool Refit;
    public PaintedMode Painted = PaintedMode.Default;  // weights painted by hand in the mesh written before (RigPaint.cs)
    public Action<string> Log = _ => { };
}

public sealed class RigResult
{
    public Recipe Recipe = new();
    public string RecipePath = "";
    public Fit? Fit;
    public WeightSet Weights = new();
    public List<RigBone> Bones = [];
    public string Placed = "";
    public double Seconds;
    public List<string> Notes = [];
    public PaintReport Paint = new();
    public JsonObject Report = new();
}

public static class AutoRigger
{
    public const string MetaGroup = "rig";

    public static string RecipePathFor(string meshPath) => Path.ChangeExtension(meshPath, ".recipe");

    // The template a mesh was rigged with, from its .meta ("" = not rigged by this tool).
    public static string MarkedTemplate(string meshPath)
    {
        var meta = meshPath + ".meta";
        if (!File.Exists(meta)) return "";
        var inGroup = false;
        foreach (var raw in File.ReadLines(meta))
        {
            var line = raw.Trim();
            if (line.StartsWith('[')) inGroup = line == $"[{MetaGroup}]";
            else if (inGroup && line.StartsWith("template", StringComparison.Ordinal) && line.Contains('=')) return line[(line.IndexOf('=') + 1)..].Trim();
        }
        return "";
    }

    private static void Mark(string inPath, string outPath, string template)
    {
        var meta = outPath + ".meta";
        var text = File.Exists(meta) ? File.ReadAllText(meta) : File.Exists(inPath + ".meta") ? File.ReadAllText(inPath + ".meta") : Rig.Character.Meta;
        if (MarkedTemplate(outPath) == template && File.Exists(meta)) return;
        var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
        var start = lines.FindIndex(l => l.Trim() == $"[{MetaGroup}]");
        if (start >= 0)
        {
            var end = lines.FindIndex(start + 1, l => l.TrimStart().StartsWith('['));
            lines.RemoveRange(start, (end < 0 ? lines.Count : end) - start);
        }
        while (lines.Count > 0 && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
        lines.Add("");
        lines.Add($"[{MetaGroup}]");
        lines.Add($"template = {template}");
        File.WriteAllText(meta, string.Join("\n", lines) + "\n");
    }

    // A mesh that does not stand as a character does: its widest horizontal axis onto X, facing
    // +Z (the feet point forward), feet on y = 0, centred by its bounds, scaled to `height`.
    // Returns null when nothing had to change.
    public static List<Vector3>? Place(IReadOnlyList<Vector3> vertices, double height, out string how)
    {
        var p = vertices.ToList();
        var notes = new List<string>();
        (Vector3 Min, Vector3 Max) Bounds()
        {
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var v in p) { lo = Vector3.Min(lo, v); hi = Vector3.Max(hi, v); }
            return (lo, hi);
        }
        var (min, max) = Bounds();
        if (max.Z - min.Z > 1.3f * (max.X - min.X))
        {
            for (var i = 0; i < p.Count; i++) p[i] = new Vector3(p[i].Z, p[i].Y, -p[i].X);
            notes.Add("turned a quarter (its width was along Z)");
            (min, max) = Bounds();
        }
        var h = max.Y - min.Y;
        Vector3 foot = Vector3.Zero, shin = Vector3.Zero;
        int feet = 0, shins = 0;
        foreach (var v in p)
        {
            var at = (v.Y - min.Y) / h;
            if (at < 0.05f) { foot += v; feet++; }
            else if (at is > 0.1f and < 0.2f) { shin += v; shins++; }
        }
        if (feet > 0 && shins > 0 && foot.Z / feet < shin.Z / shins - 0.01f * h)
        {
            for (var i = 0; i < p.Count; i++) p[i] = new Vector3(-p[i].X, p[i].Y, -p[i].Z);
            notes.Add("turned about (it faced -Z)");
            (min, max) = Bounds();
        }
        var scale = height > 0 && Math.Abs(height / h - 1) > 0.005 ? (float)(height / h) : 1f;
        var centre = new Vector3((min.X + max.X) * 0.5f, min.Y, (min.Z + max.Z) * 0.5f);
        if (MathF.Abs(centre.X) < 0.02f * h) centre.X = 0;
        if (MathF.Abs(centre.Z) < 0.05f * h) centre.Z = 0;
        if (MathF.Abs(centre.Y) < 0.002f * h) centre.Y = 0;
        if (scale != 1 || centre != Vector3.Zero)
        {
            for (var i = 0; i < p.Count; i++) p[i] = (p[i] - centre) * scale;
            if (scale != 1) notes.Add($"scaled x{scale:0.####} to {height:0.###} m");
            if (centre != Vector3.Zero) notes.Add($"moved by ({-centre.X:0.####} {-centre.Y:0.####} {-centre.Z:0.####})");
        }
        how = notes.Count == 0 ? "as it stood" : string.Join(", ", notes);
        return notes.Count == 0 ? null : p;
    }

    public static RigResult Run(RigOptions o)
    {
        var watch = Stopwatch.StartNew();
        var log = o.Log;
        if (o.Out.Length == 0) o.Out = o.In;
        var result = new RigResult { RecipePath = o.RecipePath ?? RecipePathFor(o.Out) };
        var file = RigFile.Read(o.In);
        var hadRecipe = File.Exists(result.RecipePath);
        var recipe = hadRecipe ? Recipe.Read(result.RecipePath) : new Recipe();
        if (o.Template.Length > 0) recipe.Template = o.Template;

        // ---- weights painted by hand in the mesh written before (RigPaint.cs) ----
        var paint = result.Paint;
        var before = Path.GetFullPath(o.Out) == Path.GetFullPath(o.In) ? file : File.Exists(o.Out) ? RigFile.Read(o.Out) : null;
        var unmarked = false;
        if (o.Painted == PaintedMode.Replace)
        {
            var gone = new HashSet<int>(recipe.Painted.Keys);
            if (before != null && hadRecipe && RigPaint.Marked(recipe, before))
            {
                var fresh = new Recipe { Written = recipe.Written };
                RigPaint.TakeIn(before, fresh, PaintedMode.Default, out _);
                gone.UnionWith(fresh.Painted.Keys);
            }
            paint.Replaced = gone.Count;
            recipe.Painted.Clear();
        }
        else if (before != null && hadRecipe)
            paint.Taken = RigPaint.TakeIn(before, recipe, o.Painted, out unmarked);
        else if (before != null && RigPaint.HasWeights(before) && o.Painted != PaintedMode.Recipe)
            result.Notes.Add($"{Path.GetFileName(o.Out)} had weights from elsewhere (no recipe beside it): replaced by the auto-rig's");
        paint.Unmarked = unmarked;
        var template = RigTemplate.Load(recipe.Template);
        result.Recipe = recipe;

        List<Vector3>? placed = null;
        result.Placed = "as it stood";
        if (recipe.Joints.Count == 0) placed = Place(file.Vertices, o.Height, out result.Placed);
        else if (o.Height > 0) result.Notes.Add("--height ignored: the recipe already has joints (they are in the mesh's space as it stands)");
        log($"placement: {result.Placed}");
        var mesh = RigMesh.Build(placed ?? file.Vertices, file.Faces);

        // ---- joints: the recipe's, the rest fitted ----
        var core = template.Joints.Where(j => j.Game.Length > 0 && !RigFit.FingerNames.Any(f => j.Name.StartsWith(f + "_", StringComparison.Ordinal))).ToList();
        var fitNeeded = o.Refit || core.Any(j => recipe.Find(j.Game) == null);
        int[]? mirror;
        float cx;
        if (fitNeeded)
        {
            var finders = o.Finders.Concat(o.Refit ? recipe.Extras.Where(c => c.Finder.Length > 0 && c.Finder != "set").Select(c => c.Finder) : []).Distinct().ToList();
            var fit = RigFit.Run(mesh, template, new FitOptions { Digits = o.Digits > 0 ? o.Digits : o.Refit ? 0 : recipe.Digits, Finders = finders, Log = log });
            result.Fit = fit;
            result.Notes.AddRange(fit.Notes);
            var fitted = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (name, p) in fit.Joints)
            {
                var game = template[name].Game;
                if (game.Length == 0) continue;
                fitted.Add(game);
                var existing = recipe.Find(game);
                if (existing != null && (existing.Locked || !o.Refit)) continue;
                recipe.Set(game, p, fit.How.GetValueOrDefault(name, "fit"));
            }
            if (o.Refit || recipe.Digits == 0)
            {
                recipe.Joints.RemoveAll(j => !j.Locked && !fitted.Contains(j.Name) && template.Joints.Any(t => t.Game == j.Name));
                recipe.Digits = fit.Digits;
            }
            foreach (var chain in fit.Extras)
            {
                chain.Parent = template.Find(chain.Parent) >= 0 ? template[chain.Parent].Game : chain.Parent;
                recipe.Extras.RemoveAll(c => c.Name == chain.Name);
                recipe.Extras.Add(chain);
            }
            mirror = fit.Mirror;
            cx = fit.Cx;
        }
        else
        {
            cx = recipe.Find(template["pelvis"].Game)?.P.X ?? 0;
            mirror = mesh.Mirror(cx, mesh.MirrorTolerance);
            if (o.Finders.Count > 0) result.Notes.Add("--extra ignored: the recipe already has every joint (use --refit 1, or `rig extra`)");
        }
        recipe.Sort(template);
        // Through its text, so a first run builds from the same numbers as every run after it.
        recipe = Recipe.Parse(recipe.Write(), result.RecipePath);

        // ---- bones and weights ----
        var skeleton = RigSkeleton.Build(template, recipe);
        var bones = RigSkeleton.ToRigBones(skeleton);
        result.Bones = bones;
        mesh.Prepare();
        var weights = RigWeights.Solve(mesh, skeleton, recipe, mirror, cx, log);
        result.Weights = weights;
        var perVertex = new (string, float)[file.Vertices.Count][];
        for (var v = 0; v < perVertex.Length; v++)
            perVertex[v] = weights.Kept[mesh.Weld[v]].Select(k => (bones[k.Bone].Name, k.W)).ToArray();

        // Painted by hand, the last weight step. An unmarked mesh told to keep its paint: what
        // differs from what the recipe gives is painted.
        var positions = (IReadOnlyList<Vector3>?)placed ?? file.Vertices;
        if (unmarked && before != null && before.Vertices.Count == perVertex.Length)
        {
            var had = before.Weights();
            for (var v = 0; v < perVertex.Length; v++)
                if (had[v].Length > 0 && RigPaint.WeightKey(had[v]) != RigPaint.WeightKey(perVertex[v]))
                {
                    recipe.Painted[v] = new PaintedVertex { At = before.Vertices[v], W = had[v] };
                    paint.Taken++;
                }
        }
        var exact = new bool[perVertex.Length];
        RigPaint.Apply(recipe, positions, bones.Select(b => b.Name).ToHashSet(StringComparer.Ordinal), perVertex, exact, paint);
        o.Log(paint.Line());

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(o.Out))!);
        var text = file.Write(RigSkeleton.BonesText(bones), perVertex, placed, exact);
        recipe.Written = RigPaint.Marks(RigFile.Parse(text, o.Out).Weights());
        File.WriteAllText(o.Out, text);
        File.WriteAllText(result.RecipePath, recipe.Write());
        Mark(o.In, o.Out, recipe.Template);
        result.Seconds = watch.Elapsed.TotalSeconds;

        var joints = new JsonObject();
        foreach (var j in recipe.Joints) joints[j.Name] = new JsonArray(Math.Round(j.P.X, 5), Math.Round(j.P.Y, 5), Math.Round(j.P.Z, 5));
        result.Report = new JsonObject
        {
            ["mesh"] = o.Out, ["recipe"] = result.RecipePath, ["template"] = recipe.Template, ["placement"] = result.Placed,
            ["vertices"] = file.Vertices.Count, ["faces"] = file.Faces.Count, ["quads"] = file.Faces.Count(f => f.Length == 4), ["triangles"] = file.Faces.Count(f => f.Length == 3),
            ["bones"] = bones.Count, ["deformBones"] = bones.Count(b => b.Deform), ["digits"] = recipe.Digits, ["hands"] = result.Fit?.Hands ?? "recipe",
            ["extras"] = new JsonArray(recipe.Extras.Select(c => (JsonNode)c.Name).ToArray()),
            ["symmetric"] = mirror != null, ["fitted"] = fitNeeded, ["unseenVertices"] = weights.Unseen, ["seconds"] = Math.Round(result.Seconds, 2),
            ["notes"] = new JsonArray(result.Notes.Select(n => (JsonNode)n).ToArray()), ["painted"] = paint.Json(), ["joints"] = joints,
        };
        return result;
    }
}

// A rigged .mesh as its file holds it.
public sealed class Rigged
{
    public string Path = "";
    public RigFile File = new();
    public RigMesh Mesh = new();
    public RigTemplate Template = new();
    public Recipe? Recipe;
    public List<RigBone> Bones = [];
    public string[] Short = [];             // bone names without the prefix
    public Vector3[] Head = [], Tail = [];
    public (int Bone, float W)[][] W = [];  // per welded vertex
    public float Cx;
    public bool[] Extra = [];               // a bone the template does not have
    public string Parent = "";              // a variant (a worn item, a kit): the mesh whose skeleton this is
    public Vector3[]? Tint;                 // a kit: a colour per welded vertex for the plain pictures (skin, cloth)
    public bool[] Painted = [];             // per welded vertex: its weights were painted by hand (RigPaint.cs)
    public int PaintedCount, PaintedFresh;  // file vertices painted; of them, painted since the last `rig` run

    public int Find(string name)
    {
        var bare = name.Contains(':') ? name[(name.LastIndexOf(':') + 1)..] : name;
        var k = Array.FindIndex(Short, s => string.Equals(s, bare, StringComparison.OrdinalIgnoreCase));
        if (k >= 0) return k;
        var joint = Template.Joints.Find(j => string.Equals(j.Name, bare, StringComparison.OrdinalIgnoreCase));
        return joint == null ? -1 : Array.IndexOf(Short, joint.Game);
    }

    private BoneSides? _sides;
    public BoneSides Sides => _sides ??= new(Short, Head, [.. Bones.Select(b => b.ParentIndex)]);

    // The other side's bone, by name: the same name for one of the middle, or whose pair cannot be told.
    public string Other(string name) => Find(name) is >= 0 and var b && Sides[b] is >= 0 and var o ? Short[o] : name;

    public int Need(string name) => Find(name) is var k and >= 0 ? k : throw new ArgumentException($"no bone {name} in {System.IO.Path.GetFileName(Path)}");

    // The template joint a bone came from (null for an extra bone).
    public TemplateJoint? Joint(int bone) => Template.Joints.Find(j => j.Game == Short[bone]);

    public int Dominant(int vertex) => W[vertex].Length > 0 ? W[vertex][0].Bone : -1;

    // A worn item or a kit (a variant: Garment/Worn.cs) comes on its parent's skeleton. In `serve`
    // the same loaded mesh is handed to every command until one of its files changes (Kept); a worn
    // item or a kit is read each time (its parent and its items are files of their own), its
    // parent's body kept as any mesh is.
    public static Rigged Load(string path) => Garment.Worn.Read(path) is { } worn ? worn.Rig() : Kept.Rig(path, Read);

    private static Rigged Read(string path)
    {
        var file = RigFile.Read(path);
        if (!file.HasBones) throw new InvalidDataException($"{path} has no bones: rig it first (MeshConvert rig {System.IO.Path.GetFileName(path)})");
        return Load(path, file, path);
    }

    // `file` as the surface, rigged as the mesh at `skeleton` is (itself, or its parent). bones: the whole
    // skeleton where the caller has it, else that of the mesh at `path` when it is a variant (its parent's
    // bones and its own), else `skeleton`'s.
    public static Rigged Load(string path, RigFile file, string skeleton, List<RigBone>? bones = null)
    {
        bones ??= RigMath.ReadBones(skeleton != path && Garment.Worn.Read(path) != null ? path : skeleton);
        var recipePath = AutoRigger.RecipePathFor(skeleton);
        var recipe = System.IO.File.Exists(recipePath) ? Recipe.Read(recipePath) : null;
        var marked = AutoRigger.MarkedTemplate(skeleton);
        var rig = new Rigged
        {
            Path = path, File = file, Mesh = RigMesh.Build(file.Vertices, file.Faces), Recipe = skeleton == path ? recipe : null,
            Parent = skeleton == path ? "" : skeleton,
            Template = RigTemplate.Load(recipe?.Template ?? (marked.Length > 0 ? marked : "human")), Bones = bones,
        };
        var count = rig.Bones.Count;
        rig.Short = rig.Bones.Select(b => b.Name.Contains(':') ? b.Name[(b.Name.LastIndexOf(':') + 1)..] : b.Name).ToArray();
        rig.Head = rig.Bones.Select(b => b.Model.Translation).ToArray();
        rig.Tail = new Vector3[count];
        rig.Extra = rig.Short.Select(s => rig.Template.Joints.All(j => j.Game != s)).ToArray();
        for (var b = 0; b < count; b++)
            rig.Tail[b] = rig.Head[b] + Vector3.TransformNormal(Vector3.UnitY, rig.Bones[b].Model) * rig.Bones[b].Length;
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var b = 0; b < count; b++) index[rig.Bones[b].Name] = b;
        var weights = file.Weights();
        rig.W = new (int, float)[rig.Mesh.P.Length][];
        for (var v = weights.Length - 1; v >= 0; v--)
            rig.W[rig.Mesh.Weld[v]] = weights[v].Where(w => index.ContainsKey(w.Bone)).Select(w => (index[w.Bone], w.W)).OrderByDescending(w => w.W).ToArray();
        for (var v = 0; v < rig.W.Length; v++) rig.W[v] ??= [];
        var painted = RigPaint.Of(file, recipe, out rig.PaintedFresh);
        rig.Painted = new bool[rig.Mesh.P.Length];
        for (var v = 0; v < painted.Length; v++)
            if (painted[v]) { rig.Painted[rig.Mesh.Weld[v]] = true; rig.PaintedCount++; }
        rig.Cx = rig.Find("Hips") is var hips and >= 0 ? rig.Head[hips].X : (rig.Mesh.Min.X + rig.Mesh.Max.X) * 0.5f;
        rig.Mesh.Prepare();
        return rig;
    }
}
