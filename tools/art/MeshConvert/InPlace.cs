//
//  Edits in place (README "Hand-edited masters"): the .mesh read as it is on disk and
//  written back with one change, every line the change does not touch left as it was, byte for byte.
//  They work on any mesh, a hand-edited master (one without its recipe, Master.cs) above all, where nothing is made from a
//  recipe any more:
//
//    weights   a selection's weights: set to named bones with shares, smoothed, blended across a
//              joint, mirrored from the other side, copied from a rigged reference, or (a worn item)
//              taken again from the body's skin with the selection's border smoothed into the rest.
//              Only the vertices that change are written (to 0.001, 4 a vertex, as the tools write).
//    move      a part's or a selection's vertices moved, turned or scaled about their middle.
//    gradient  faces' gradients renamed, every face or those of a part or a selection.
//    open      (a worn item) an opening cut where named bones' skin passes through it as it stands.
//
//  Selections use the tools' words, joined by `;`: all | part <n> | sphere x y z r | box x0 y0 z0 x1
//  y1 z1 | above <Bone|y> | below <Bone|y> | side left|right | plane x y z nx ny nz | bone <Bone> [min].
//  Each says what it changed (counts, the largest change, where) and notes uncommitted git changes
//  in the file first: git can't give those back.
//

using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text;
using MeshConvert.AutoRig;
using MeshConvert.Garment;
using MeshConvert.Rig;

namespace MeshConvert;

public sealed class InPlaceResult
{
    public string Text = "";
    public int Vertices, Changed, Faces;
    public float Largest;                   // weights: the largest change of one bone's share; moves: metres
    public Vector3 Min = new(float.MaxValue), Max = new(float.MinValue);
    public string What = "";

    public void At(Vector3 p)
    {
        Min = Vector3.Min(Min, p);
        Max = Vector3.Max(Max, p);
    }

    public string Where => Changed == 0 && Faces == 0 ? "" : $" in the box {V(Min)} .. {V(Max)}";

    private static string V(Vector3 p) => string.Create(CultureInfo.InvariantCulture, $"({p.X:0.###} {p.Y:0.###} {p.Z:0.###})");
}

public static class InPlace
{
    // ---- uncommitted changes: said before an edit in place writes the file (a note, not a refusal) ----

    public static string? GitNote(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            var start = new ProcessStartInfo("git", ["status", "--porcelain", "--", Path.GetFileName(full)])
            {
                WorkingDirectory = Path.GetDirectoryName(full)!, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            };
            using var git = Process.Start(start);
            if (git == null) return null;
            var output = git.StandardOutput.ReadToEnd();
            if (!git.WaitForExit(5000) || git.ExitCode != 0) return null;
            var line = output.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.TrimEnd('\r');
            if (line == null) return null;
            var state = line.Length >= 2 ? line[..2].Trim() : "?";
            return $"note: {Path.GetFileName(full)} has changes git has not committed ({(state == "??" ? "not in git yet" : state)}): git cannot give them back if this edit goes wrong";
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return null;
        }
    }

    // ---- selections on a mesh's welded vertices ----

    public sealed class Surface
    {
        public string Path = "";
        public RigFile File = new();
        public RigMesh Mesh = new();
        public GarmentMesh Parts = new();
        public Rigged? Rig;                 // a rigged mesh or a worn item (on its body's skeleton)
        public float Cx;

        public static Surface Load(string path)
        {
            var s = new Surface { Path = System.IO.Path.GetFullPath(path) };
            var file = RigFile.Read(s.Path);
            if (file.HasBones || Worn.Read(s.Path) is { IsKit: false })
            {
                s.Rig = Rigged.Load(s.Path);
                s.File = s.Rig.File;
                s.Mesh = s.Rig.Mesh;
                s.Cx = s.Rig.Cx;
            }
            else
            {
                s.File = file;
                s.Mesh = RigMesh.Build(file.Vertices, file.Faces);
                s.Cx = (s.Mesh.Min.X + s.Mesh.Max.X) * 0.5f;
            }
            if (Worn.Read(s.Path) is { IsKit: true }) throw new ArgumentException($"{s.Path} is a kit: edit the body or an item, never the kit");
            s.Parts = GarmentMesh.Build(s.File, s.Mesh);
            return s;
        }
    }

    public static List<Select> ParseSelects(string? text)
    {
        var list = new List<Select>();
        if (string.IsNullOrWhiteSpace(text)) return list;
        foreach (var part in text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var words = Recipe.Words(part);
            var select = new Select { Kind = words[0] };
            var numbers = new List<float>();
            foreach (var word in words.Skip(1))
                if (float.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) numbers.Add(number);
                else select.Name = word;
            select.N = [.. numbers];
            var need = select.Kind switch { "sphere" => 4, "box" => 6, "plane" => 6, "part" => 1, _ => 0 };
            if (select.Kind is not ("all" or "part" or "sphere" or "box" or "above" or "below" or "side" or "plane" or "bone"))
                throw new ArgumentException($"selection `{part}`: all | part <n> | sphere x y z r | box x0 y0 z0 x1 y1 z1 | above <Bone|y> | below <Bone|y> | side left|right | plane x y z nx ny nz | bone <Bone> [min]");
            if (numbers.Count < need) throw new ArgumentException($"selection `{part}`: {select.Kind} takes {need} numbers");
            list.Add(select);
        }
        return list;
    }

    // Per welded vertex: in every one of the selections.
    public static bool[] Selected(Surface s, List<Select> where)
    {
        var p = s.Mesh.P;
        var selected = new bool[p.Length];
        Array.Fill(selected, true);
        float Height(Select x)
        {
            if (x.Name.Length == 0) return x.N.Length > 0 ? x.N[0] : throw new ArgumentException($"selection {x.Kind}: a bone or a height");
            if (s.Rig == null) throw new ArgumentException($"selection {x.Kind} {x.Name}: {System.IO.Path.GetFileName(s.Path)} has no bones");
            return s.Rig.Head[s.Rig.Need(x.Name)].Y + (x.N.Length > 0 ? x.N[0] : 0);
        }
        foreach (var x in where)
        {
            Func<int, bool> test;
            switch (x.Kind)
            {
                case "all": continue;
                case "part":
                    var part = (int)x.N[0];
                    if ((uint)part >= (uint)s.Parts.PartCount) throw new ArgumentException($"part {part}: {System.IO.Path.GetFileName(s.Path)} has parts 0..{s.Parts.PartCount - 1}");
                    test = v => s.Parts.Part[v] == part;
                    break;
                case "sphere":
                    var centre = new Vector3(x.N[0], x.N[1], x.N[2]);
                    test = v => (p[v] - centre).Length() <= x.N[3];
                    break;
                case "box":
                    Vector3 lo = Vector3.Min(new(x.N[0], x.N[1], x.N[2]), new(x.N[3], x.N[4], x.N[5])), hi = Vector3.Max(new(x.N[0], x.N[1], x.N[2]), new(x.N[3], x.N[4], x.N[5]));
                    test = v => p[v].X >= lo.X && p[v].Y >= lo.Y && p[v].Z >= lo.Z && p[v].X <= hi.X && p[v].Y <= hi.Y && p[v].Z <= hi.Z;
                    break;
                case "above":
                    var floor = Height(x);
                    test = v => p[v].Y >= floor;
                    break;
                case "below":
                    var ceiling = Height(x);
                    test = v => p[v].Y <= ceiling;
                    break;
                case "side":
                    var sign = x.Name == "left" ? 1f : x.Name == "right" ? -1f : throw new ArgumentException("selection side left|right");
                    test = v => (p[v].X - s.Cx) * sign > 0;
                    break;
                case "plane":
                    var at = new Vector3(x.N[0], x.N[1], x.N[2]);
                    var normal = new Vector3(x.N[3], x.N[4], x.N[5]);
                    test = v => Vector3.Dot(p[v] - at, normal) >= 0;
                    break;
                case "bone":
                    if (s.Rig == null) throw new ArgumentException($"selection bone {x.Name}: {System.IO.Path.GetFileName(s.Path)} has no bones");
                    var bone = s.Rig.Need(x.Name);
                    var least = x.N.Length > 0 ? x.N[0] : 0.5f;
                    test = v => s.Rig.W[v].Any(w => w.Bone == bone && w.W >= least);
                    break;
                default:
                    throw new ArgumentException($"selection {x.Kind}");
            }
            for (var v = 0; v < selected.Length; v++) selected[v] = selected[v] && test(v);
        }
        return selected;
    }

    // ---- weights ----

    public static WeightSet SetOf(Rigged rig)
    {
        var bones = rig.Bones.Select((b, i) => new SkeletonBone
        {
            Name = b.Name, Short = rig.Short[i], Parent = b.ParentIndex, Head = rig.Head[i], Tail = rig.Tail[i], Deform = b.Deform, Template = rig.Joint(i)?.Name ?? "",
        }).ToList();
        var set = new WeightSet { Bones = bones, W = new float[rig.W.Length][] };
        for (var v = 0; v < rig.W.Length; v++)
        {
            set.W[v] = new float[bones.Count];
            foreach (var (bone, w) in rig.W[v]) set.W[v][bone] += w;
        }
        return set;
    }

    public sealed class WeightOp
    {
        public string Op = "";              // set | assign | smooth | blend | mirror | copy | skin
        public List<(string Bone, float W)> Shares = [];
        public string Bone = "";
        public float Weight = 1, Width;
        public string Mode = "replace";
        public int Iterations = 2;
        public string From = "left";        // mirror: the side copied from
        public CopyRule? Copy;
        public int Smooth = 3;              // skin: passes of the skin's own smoothing
        public int Border = 2;              // skin: rings of the selection's border smoothed into the weights around it
    }

    // The weights of the selection changed by `op`; only the vertices whose weights change are written.
    public static InPlaceResult Weights(Surface s, WeightOp op, List<Select> where, Action<string> log)
    {
        var rig = s.Rig ?? throw new ArgumentException($"{System.IO.Path.GetFileName(s.Path)} has no weights: a rigged mesh or a worn item");
        var mesh = s.Mesh;
        var n = mesh.P.Length;
        var selected = Selected(s, where);
        var set = SetOf(rig);
        var before = set.W.Select(w => (float[])w.Clone()).ToArray();
        int Bone(string name) => rig.Need(name);
        switch (op.Op)
        {
            case "set":
            {
                if (op.Shares.Count == 0) throw new ArgumentException("weights set <Bone> <share> [<Bone> <share> ...]");
                var total = op.Shares.Sum(x => x.W);
                if (total <= 0) throw new ArgumentException("weights set: the shares add up to more than 0");
                var shares = op.Shares.Select(x => (Bone: Bone(x.Bone), W: x.W / total)).ToList();
                for (var v = 0; v < n; v++)
                {
                    if (!selected[v]) continue;
                    Array.Clear(set.W[v]);
                    foreach (var (b, w) in shares) set.W[v][b] += w;
                }
                break;
            }
            case "assign":
                rig.Need(op.Bone);
                RigWeights.Edit(mesh, set, new WeightEdit { Op = "assign", Bone = rig.Short[Bone(op.Bone)], Weight = op.Weight, Mode = op.Mode }, s.Cx, selected);
                break;
            case "smooth":
                RigWeights.Edit(mesh, set, new WeightEdit { Op = "smooth", Bone = op.Bone.Length > 0 ? rig.Short[Bone(op.Bone)] : "", Iterations = op.Iterations }, s.Cx, selected);
                break;
            case "blend":
                if (op.Width <= 0) throw new ArgumentException("weights blend: --width <metres> over 0");
                RigWeights.Edit(mesh, set, new WeightEdit { Op = "blend", Bone = rig.Short[Bone(op.Bone)], Width = op.Width }, s.Cx, selected);
                break;
            case "mirror":
                RigWeights.Edit(mesh, set, new WeightEdit { Op = "mirror", From = op.From }, s.Cx, selected);
                break;
            case "copy":
            {
                var rule = op.Copy ?? throw new ArgumentException("weights copy --from <reference.mesh>");
                // The rule's own selection (its feathered edge) where the rig's words can say it; the mask below in any case.
                rule.Where = where.Where(x => x.Kind is "sphere" or "box" or "above" or "below" or "side" or "bone").ToList();
                var recipe = new Recipe { Dir = System.IO.Path.GetDirectoryName(s.Path)! };
                recipe.Copies.Add(rule);
                WeightCopy.Apply(mesh, set, recipe, s.Cx, log);
                break;
            }
            case "skin":
            {
                if (Worn.Read(s.Path) is not { IsKit: false } worn) throw new ArgumentException($"{System.IO.Path.GetFileName(s.Path)} is not a worn item: weights skin takes a worn item's weights from its body's skin");
                var body = Rigged.Load(worn.BodyPath);
                var g = GarmentMesh.Build(rig.File, mesh);
                var recipe = new GarmentRecipe { Adopted = true, SkinSmooth = op.Smooth };
                for (var p = 0; p < g.PartCount; p++) recipe.Rigid[p] = false;
                var fit = GarmentFit.Run(g, body, recipe, _ => { });
                var skinned = GarmentSkin.Run(fit, body, recipe, _ => { });
                for (var v = 0; v < n; v++)
                {
                    if (!selected[v]) continue;
                    Array.Clear(set.W[v]);
                    foreach (var (b, w) in skinned[v]) set.W[v][b] += w;
                }
                // The border: the selected vertices within `Border` rings of one that is not, relaxed toward the weights around them.
                if (op.Border > 0 && selected.Any(x => !x))
                {
                    var ring = new int[n];
                    Array.Fill(ring, int.MaxValue);
                    var queue = new Queue<int>();
                    for (var v = 0; v < n; v++)
                        if (!selected[v]) { ring[v] = 0; queue.Enqueue(v); }
                    while (queue.TryDequeue(out var v))
                        foreach (var w in mesh.Adj[v])
                            if (ring[w] == int.MaxValue) { ring[w] = ring[v] + 1; queue.Enqueue(w); }
                    var edge = Enumerable.Range(0, n).Select(v => selected[v] && ring[v] <= op.Border).ToArray();
                    var count = edge.Count(x => x);
                    for (var pass = 0; pass < op.Border; pass++) RigWeights.Relax(mesh, set, -1, edge);
                    log($"skin: the border of the selection ({count} vertices within {op.Border} rings of the rest) relaxed {op.Border} passes into the weights around it");
                }
                break;
            }
            default:
                throw new ArgumentException($"weights {op.Op}: set | assign | smooth | blend | mirror | copy | skin");
        }
        // Each welded vertex the edit reached, rounded as the tools write (4 a vertex, 0.001); the rest kept.
        RigWeights.Keep(set, null, mesh, s.Cx);
        var result = new InPlaceResult();
        var changed = new bool[n];
        for (var v = 0; v < n; v++)
        {
            if (!selected[v]) continue;
            var old = new float[set.Bones.Count];
            foreach (var (b, w) in rig.W[v]) old[b] += w;
            var now = new float[set.Bones.Count];
            foreach (var (b, w) in set.Kept[v]) now[b] += w;
            var most = 0f;
            for (var b = 0; b < old.Length; b++) most = MathF.Max(most, MathF.Abs(now[b] - old[b]));
            if (most < 5e-4f) continue;
            changed[v] = true;
            result.Changed++;
            result.Largest = MathF.Max(result.Largest, most);
            result.At(mesh.P[v]);
        }
        var weld = mesh.Weld;
        var only = new bool[rig.File.Vertices.Count];
        var named = rig.File.Weights();
        for (var v = 0; v < only.Length; v++)
        {
            if (!changed[weld[v]]) continue;
            only[v] = true;
            named[v] = set.Kept[weld[v]].Select(k => (rig.Bones[k.Bone].Name, k.W)).ToArray();
        }
        result.Vertices = only.Count(x => x);
        result.Text = rig.File.Write(rig.File.Node("bones") ?? "", named, null, null, only);
        result.What = $"weights {op.Op}: {result.Vertices} vertices' weights changed ({result.Changed} welded of {selected.Count(x => x)} selected), the largest change of one bone's share {result.Largest:0.###}{result.Where}; positions, faces and every other vertex as they were";
        return result;
    }

    // ---- moves ----

    // The selection's vertices moved about their middle: scaled, turned (degrees, X then Y then Z), then moved.
    public static InPlaceResult Move(Surface s, List<Select> where, Vector3 move, Vector3 turn, Vector3 scale)
    {
        var selected = Selected(s, where);
        var p = s.Mesh.P;
        var middle = Vector3.Zero;
        var count = 0;
        for (var v = 0; v < p.Length; v++)
            if (selected[v]) { middle += p[v]; count++; }
        if (count == 0) throw new ArgumentException("the selection holds no vertex");
        middle /= count;
        var q = GarmentPlace.Euler(turn);
        var result = new InPlaceResult();
        var positions = s.File.Vertices.ToArray();
        var only = new bool[positions.Length];
        for (var v = 0; v < positions.Length; v++)
        {
            if (!selected[s.Mesh.Weld[v]]) continue;
            var next = middle + move + Vector3.Transform((positions[v] - middle) * scale, q);
            var by = (next - positions[v]).Length();
            if (by < 5e-5f) continue;
            positions[v] = next;
            only[v] = true;
            result.Changed++;
            result.Largest = MathF.Max(result.Largest, by);
            result.At(next);
        }
        result.Vertices = result.Changed;
        result.Text = s.File.Write(s.File.Node("bones") ?? "", s.File.Weights(), positions, null, only);
        result.What = string.Create(CultureInfo.InvariantCulture, $"move: {result.Changed} vertices moved about their middle ({middle.X:0.###} {middle.Y:0.###} {middle.Z:0.###}), the farthest {result.Largest * 1000:0.#} mm{result.Where}; weights, faces and every other vertex as they were");
        return result;
    }

    // ---- gradients ----

    // Each face of a gradient (or every face: all=<new>) renamed, those of the selection when one is
    // given (a face in it when all its corners are).
    public static InPlaceResult Gradient(Surface s, List<(string From, string To)> swaps, List<Select> where)
    {
        var selected = where.Count > 0 ? Selected(s, where) : null;
        var text = s.File.Text;
        var result = new InPlaceResult();
        var edits = new List<(int Start, int End, string With)>();
        var block = RigMath.TopLevelSpans(text).FirstOrDefault(x => x.Name == "faces");
        if (block.Name != "faces") throw new ArgumentException($"{s.Path} has no faces");
        var at = block.Start;
        var f = -1;
        var counts = new Dictionary<string, int>();
        while (at < block.End)
        {
            var end = text.IndexOf('\n', at);
            if (end < 0 || end > block.End) end = block.End;
            var line = text[at..end].TrimEnd('\r');
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("f ", StringComparison.Ordinal))
            {
                f++;
                var corners = s.File.Faces[f];
                if (selected == null || corners.All(c => selected[s.Mesh.Weld[c]]))
                {
                    var now = s.File.FaceGradients[f];
                    var to = swaps.FirstOrDefault(x => x.From == now || x.From == "all").To;
                    if (to != null && to != now)
                    {
                        var words = line.Split(' ');
                        var k = Array.FindIndex(words, w => w.StartsWith("gradient=", StringComparison.Ordinal));
                        var quoted = to.Any(ch => !char.IsLetterOrDigit(ch) && ch != '_') ? $"\"{to}\"" : to;
                        string next;
                        if (k >= 0) { words[k] = "gradient=" + quoted; next = string.Join(' ', words); }
                        else
                        {
                            var brace = line.IndexOf('{');
                            next = brace < 0 ? line + " gradient=" + quoted : line[..brace].TrimEnd() + " gradient=" + quoted + " " + line[brace..];
                        }
                        edits.Add((at, at + line.Length, next));
                        counts[$"{(now.Length > 0 ? now : "(none)")} -> {to}"] = counts.GetValueOrDefault($"{(now.Length > 0 ? now : "(none)")} -> {to}") + 1;
                        result.Faces++;
                        foreach (var c in corners) result.At(s.File.Vertices[c]);
                    }
                }
            }
            at = end + 1;
        }
        var sb = new StringBuilder(text);
        foreach (var (start, end, with) in edits.OrderByDescending(e => e.Start)) sb.Remove(start, end - start).Insert(start, with);
        result.Text = sb.ToString();
        result.What = $"gradient: {result.Faces} faces' gradient renamed ({(counts.Count == 0 ? "none matched" : string.Join(", ", counts.Select(kv => $"{kv.Key} {kv.Value}")))}){result.Where}; vertices, weights and every other face as they were";
        return result;
    }

    // ---- an opening, on a worn item as it stands ----

    public static InPlaceResult Open(string item, OpenRule rule)
    {
        var worn = Worn.Read(item) is { IsKit: false } w ? w : throw new ArgumentException($"{item} is not a worn item");
        var body = Rigged.Load(worn.BodyPath);
        var text = File.ReadAllText(item);
        var before = RigFile.Parse(text, item);
        var recipe = new GarmentRecipe();
        rule.Margin ??= recipe.Gap;
        rule.Edge ??= rule.EdgeFor(body.Mesh.H);
        recipe.Openings.Add(rule);
        var opened = GarmentOpen.Run(text, item, body, recipe);
        var after = RigFile.Parse(opened.Text, item);
        var result = new InPlaceResult { Text = opened.Text, Vertices = after.Vertices.Count - before.Vertices.Count, Faces = after.Faces.Count - before.Faces.Count };
        result.What = $"open {rule.Key}: {before.Vertices.Count} -> {after.Vertices.Count} vertices, {before.Faces.Count} -> {after.Faces.Count} faces (cut where their skin passes through the item as it stands, {rule.Margin * 1000:0.#} mm round it); " +
                      $"the vertices kept keep their places and weights ({opened.Map.Kept.Length} of {before.Vertices.Count})" + (opened.Lines.Count > 0 ? "; " + string.Join("; ", opened.Lines) : "");
        return result;
    }

    // ---- writing ----

    public static void Write(string path, InPlaceResult result, Action<string> log)
    {
        var full = Path.GetFullPath(path);
        var before = File.ReadAllText(full);
        if (before == result.Text)
        {
            log($"{Path.GetFileName(full)}: nothing changed, nothing written ({result.What})");
            return;
        }
        // The faces this edit bent off their plane (the editor's `face is not planar`), cut; a face
        // that was off its plane as it stood before is left (MeshConvert planar is for those).
        var cut = Bent(before, result.Text, full);
        if (GitNote(full) is { } note) log(note);
        File.WriteAllText(full, cut?.Text ?? result.Text);
        log($"wrote {full} in place (the file as it was, with this change): {result.What}");
        if (cut == null) return;
        log("planar: " + cut.Line.Replace("faces cut", "faces this edit bent cut", StringComparison.Ordinal));
        if (Planar.Record(full, result.Text, cut) is { } recorded) log("planar: " + recorded);
    }

    // The cut of the faces off their plane in `after` that were not so in `before` (by their corners'
    // places); null when there is none.
    public static PlanarCut? Bent(string before, string after, string path)
    {
        try
        {
            static string Key(IEnumerable<Vector3> points) => string.Join(";", points.Select(GarmentFiles.PositionKey));
            var was = RigFile.Parse(before, path);
            var off = new HashSet<string>();
            foreach (var face in was.Faces)
                if (face.Length > 3 && face.Select(v => was.Vertices[v]).ToList() is var points && Geometry.OffPlane(points)) off.Add(Key(points));
            var cut = Planar.Cut(after, path, (_, points) => !off.Contains(Key(points)));
            return cut.Faces > 0 ? cut : null;
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }
}
