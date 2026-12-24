//
//  The files of worn items and kits, read the way the editor's importer reads them
//  (docs/MeshFormat.md "Variants", "Kits"):
//
//    an item   a variant of the body (`parent "<body.mesh>"`) holding only the garment's surface
//              and its weights on the body's bones. Beside it <name>.recipe (GarmentRecipe.cs) and
//              <name>.source: the garment as it was modelled, before the fit.
//    a kit     a variant with no surface of its own that lists its items (`items { item "<path>" }`).
//              What the game draws is the body's faces that show past the items (SurfaceCover),
//              then each item's.
//
//  Worn.Read gives either as a Rigged on the body's skeleton, so `rig pose|sheet|shot` and
//  `clip check|strip` take an item or a kit as they take the body.
//

using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using MeshConvert.AutoRig;
using MeshConvert.Rig;
using NoZ;

namespace MeshConvert.Garment;

// A garment's surface with its connected parts, the largest first.
public sealed class GarmentMesh
{
    public RigFile File = new();
    public RigMesh Mesh = new();
    public int[] Part = [];                 // per welded vertex
    public int PartCount;
    public int[] PartFaces = [];
    public int[] PartVertices = [];
    public bool[] PartClosed = [];
    public int[] FacePart = [];             // per Mesh.Faces entry

    public static GarmentMesh Build(RigFile file, RigMesh? built = null)
    {
        var mesh = built ?? RigMesh.Build(file.Vertices, file.Faces);
        var n = mesh.P.Length;
        var root = new int[n];
        for (var i = 0; i < n; i++) root[i] = i;
        int Find(int v)
        {
            while (root[v] != v) v = root[v] = root[root[v]];
            return v;
        }
        foreach (var face in mesh.Faces)
            for (var k = 1; k < face.Length; k++)
            {
                int a = Find(face[0]), b = Find(face[k]);
                if (a != b) root[Math.Max(a, b)] = Math.Min(a, b);
            }
        var faces = new Dictionary<int, int>();
        foreach (var face in mesh.Faces) faces[Find(face[0])] = faces.GetValueOrDefault(Find(face[0])) + 1;
        // The largest first; equal parts by their first vertex.
        var order = faces.Keys.OrderByDescending(r => faces[r]).ThenBy(r => r).ToList();
        var index = new Dictionary<int, int>();
        for (var k = 0; k < order.Count; k++) index[order[k]] = k;
        var g = new GarmentMesh
        {
            File = file, Mesh = mesh, PartCount = order.Count, Part = new int[n],
            PartFaces = order.Select(r => faces[r]).ToArray(), PartVertices = new int[order.Count], PartClosed = new bool[order.Count],
            FacePart = new int[mesh.Faces.Length],
        };
        for (var v = 0; v < n; v++)
        {
            g.Part[v] = index.TryGetValue(Find(v), out var p) ? p : 0;
            g.PartVertices[g.Part[v]]++;
        }
        var edges = new Dictionary<(int, int), int>();
        for (var f = 0; f < mesh.Faces.Length; f++)
        {
            var face = mesh.Faces[f];
            g.FacePart[f] = g.Part[face[0]];
            for (var k = 0; k < face.Length; k++)
            {
                int a = face[k], b = face[(k + 1) % face.Length];
                var key = a < b ? (a, b) : (b, a);
                edges[key] = edges.GetValueOrDefault(key) + 1;
            }
        }
        Array.Fill(g.PartClosed, true);
        foreach (var ((a, _), count) in edges)
            if (count == 1) g.PartClosed[g.Part[a]] = false;
        return g;
    }

    // Which parts keep their shape: the recipe's word, else every part but the largest that is
    // closed or small (a pouch, a buckle, a stitch).
    public bool[] RigidParts(GarmentRecipe recipe)
    {
        var rigid = new bool[PartCount];
        if (recipe.AllRigid)
        {
            Array.Fill(rigid, true);
            return rigid;
        }
        var total = PartFaces.Sum();
        for (var p = 0; p < PartCount; p++)
            rigid[p] = !recipe.Ropes.Contains(p) && !recipe.PartRide.ContainsKey(p) && (recipe.Rigid.TryGetValue(p, out var set) ? set : p > 0 && (PartClosed[p] || PartFaces[p] < 0.1f * total));
        return rigid;
    }
}

public static class GarmentFiles
{
    public static string RecipePathFor(string item) => Path.ChangeExtension(item, ".recipe");

    // The worn items of a body (variants of it with a surface of their own, under its folder), as
    // a line for a command that changed the body: none of them is written by it.
    public static string? WornItemsNote(string body)
    {
        body = Path.GetFullPath(body);
        var folder = Path.GetDirectoryName(body)!;
        List<string> final = [], fitted = [];
        foreach (var mesh in Directory.EnumerateFiles(folder, "*.mesh", SearchOption.AllDirectories).Take(4000))
        {
            if (string.Equals(mesh, body, StringComparison.OrdinalIgnoreCase)) continue;
            string? parent;
            try { parent = Node(File.ReadAllText(mesh), mesh, "parent")?.GetString(0); }
            catch (Exception e) when (e is IOException or KdlException or InvalidDataException) { continue; }
            if (parent == null || !string.Equals(Resolve(mesh, parent), body, StringComparison.OrdinalIgnoreCase)) continue;
            if (Worn.Read(mesh) is not { IsKit: false }) continue;
            (GarmentRecipe.IsGarment(RecipePathFor(mesh)) ? fitted : final).Add(Path.GetRelativePath(folder, mesh).Replace('\\', '/'));
        }
        if (final.Count + fitted.Count == 0) return null;
        return $"worn items of {Path.GetFileName(body)}, none written by this: " +
               (final.Count > 0 ? $"{final.Count} final ({string.Join(", ", final)}): left as they are, `MeshConvert garment reskin <item>` takes their weights from this body when asked; " : "") +
               (fitted.Count > 0 ? $"{fitted.Count} fitted ({string.Join(", ", fitted)}): `MeshConvert garment <item>` takes their weights from this body again" : "");
    }
    public static string SourcePathFor(string item) => Path.ChangeExtension(item, ".source");

    // `to` as written in a file at `from`: relative, forward slashes.
    public static string Relative(string from, string to) =>
        Path.GetRelativePath(Path.GetDirectoryName(Path.GetFullPath(from))!, Path.GetFullPath(to)).Replace('\\', '/');

    public static string Resolve(string from, string written) =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(from))!, written));

    // The top-level node `name` of a .mesh's text, parsed alone (null: the file has none).
    public static KdlNode? Node(string text, string path, string name)
    {
        foreach (var (node, start, end) in RigMath.TopLevelSpans(text))
            if (node == name)
                return KdlDocument.Parse(text[start..end], path).Node(name);
        return null;
    }

    // A top-level node's text as written, its lines whole (null: the file has none).
    public static string? Block(string text, string name)
    {
        foreach (var (node, start, end) in RigMath.TopLevelSpans(text))
            if (node == name)
            {
                var block = text[start..end];
                return block.EndsWith('\n') ? block : block + "\n";
            }
        return null;
    }

    // An item's text with its `parent` before its `palette`, the order the editor writes a
    // variant in: a save there then changes no line of a file this tool wrote.
    public static string ParentFirst(string text)
    {
        var spans = RigMath.TopLevelSpans(text);
        var parent = spans.FindIndex(s => s.Name == "parent");
        var palette = spans.FindIndex(s => s.Name == "palette");
        if (parent < 0 || palette < 0 || parent < palette) return text;
        var (_, from, to) = spans[parent];
        var at = spans[palette].Start;
        return string.Concat(text.AsSpan(0, at), text.AsSpan(from, to - from), text.AsSpan(at, from - at), text.AsSpan(to));
    }

    // A mark per vertex (6 hex digits each) of what a line of the item holds: the same marks
    // after a save by the editor that changed nothing there.
    public static string Marks(IEnumerable<string> keys)
    {
        var sb = new StringBuilder();
        foreach (var key in keys)
        {
            var hash = 2166136261u;
            foreach (var c in key) hash = (hash ^ c) * 16777619u;
            sb.Append(((hash ^ (hash >> 24)) & 0xFFFFFF).ToString("x6", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    public static string WeightKey((string Bone, float W)[] weights) =>
        string.Join(";", weights.Where(w => MathF.Round(w.W * 1000) != 0).OrderBy(w => w.Bone, StringComparer.Ordinal).Select(w => $"{w.Bone}={RigMath.Num(w.W, RigMath.WeightDecimals)}"));

    public static string PositionKey(Vector3 p) => $"{RigMath.Num(p.X, 4)} {RigMath.Num(p.Y, 4)} {RigMath.Num(p.Z, 4)}";

    // A source vertex an opening took away has no place: a mark of its own.
    public static string PositionKey(Vector3? p) => p is { } v ? PositionKey(v) : "-";

    // Vertices whose mark differs from the one written (every vertex when the count differs).
    public static List<int> Changed(string written, string now)
    {
        var changed = new List<int>();
        if (written.Length != now.Length) return Enumerable.Range(0, now.Length / 6).ToList();
        for (var v = 0; v * 6 < now.Length; v++)
            if (string.CompareOrdinal(written, v * 6, now, v * 6, 6) != 0) changed.Add(v);
        return changed;
    }

    // The .meta beside an item or a kit: the body's own (its turn to the game's front), an item
    // kept out of the game's assets and opened with the body under it. An existing .meta keeps
    // every other line.
    public static void WriteMeta(string path, string body, bool item)
    {
        var meta = path + ".meta";
        var lines = File.Exists(meta) ? File.ReadAllLines(meta).ToList()
            : File.Exists(body + ".meta") ? FromBody(File.ReadAllLines(body + ".meta")) : [];
        // The body's .meta without what is the body's alone: its place in the workspace, its rig's mark.
        static List<string> FromBody(string[] all)
        {
            var kept = new List<string>();
            var skip = false;
            foreach (var line in all)
            {
                if (line.TrimStart().StartsWith('[')) skip = line.Trim() == "[rig]";
                if (skip || line.TrimStart().StartsWith("position", StringComparison.Ordinal)) continue;
                kept.Add(line);
            }
            while (kept.Count > 0 && kept[^1].Trim().Length == 0) kept.RemoveAt(kept.Count - 1);
            return kept;
        }
        void Set(string group, string key, string value)
        {
            var at = lines.FindIndex(l => l.Trim() == $"[{group}]");
            if (at < 0)
            {
                if (lines.Count > 0 && lines[^1].Trim().Length > 0) lines.Add("");
                lines.Add($"[{group}]");
                at = lines.Count - 1;
            }
            var end = lines.FindIndex(at + 1, l => l.TrimStart().StartsWith('['));
            if (end < 0) end = lines.Count;
            var line = lines.FindIndex(at + 1, end - at - 1, l => l.Split('=')[0].Trim() == key);
            if (line >= 0) lines[line] = $"{key} = {value}";
            else
            {
                while (end > at + 1 && lines[end - 1].Trim().Length == 0) end--;
                lines.Insert(end, $"{key} = {value}");
            }
        }
        if (item)
        {
            Set("editor", "export", "false");
            if (!lines.Any(l => l.Split('=')[0].Trim() == "show_parent")) Set("editor", "show_parent", "worn");
        }
        else Set("editor", "export", "true");
        var text = string.Join("\n", lines).TrimEnd() + "\n";
        if (!File.Exists(meta) || File.ReadAllText(meta) != text) File.WriteAllText(meta, text);
    }
}

// A body with what it wears.
public sealed class Composed
{
    public Rigged Body = new();             // the whole body
    public List<Rigged> Items = [];         // each item's own surface on the body's bones
    public bool[] Hidden = [];              // per body face (Body.File.Faces): under the items
    public float Margin;
    public Rigged Kit = new();              // what is drawn: the body's faces that show, then the items'
    public int[] ItemStart = [];            // each item's first vertex in Kit.File.Vertices

    public int HiddenCount => Hidden.Count(h => h);
}

public sealed class Worn
{
    public string Path = "", BodyPath = "";
    public bool IsKit;
    public List<string> Items = [];         // a kit's items; an item: itself
    public bool Cover = true;
    public float Margin = -1;               // below 0: SurfaceCover's default

    public static readonly Vector3 SkinTint = new(0.56f, 0.68f, 0.46f), ClothTint = new(0.72f, 0.5f, 0.32f);

    // Null for a mesh that is not a variant.
    public static Worn? Read(string path)
    {
        if (!File.Exists(path)) return null;
        var text = File.ReadAllText(path);
        if (GarmentFiles.Node(text, path, "parent") is not { } parent) return null;
        var worn = new Worn { Path = path, BodyPath = GarmentFiles.Resolve(path, parent.GetString(0)) };
        if (!File.Exists(worn.BodyPath)) throw new InvalidDataException($"{path}: its parent {worn.BodyPath} is missing");
        if (GarmentFiles.Node(text, path, "items") is { } items)
        {
            worn.IsKit = true;
            worn.Cover = items.PropBool("cover", true);
            worn.Margin = items.PropFloat("margin", -1);
            foreach (var item in items.ChildrenNamed("item"))
            {
                var file = GarmentFiles.Resolve(path, item.GetString(0));
                if (!File.Exists(file)) throw new InvalidDataException($"{path}: item {item.GetString(0)} is missing ({file})");
                if (Read(file) is not { IsKit: false } it || !SamePath(it.BodyPath, worn.BodyPath))
                    throw new InvalidDataException($"{path}: item {item.GetString(0)} is not a variant of {System.IO.Path.GetFileName(worn.BodyPath)} with a surface of its own");
                worn.Items.Add(file);
            }
        }
        else worn.Items.Add(path);
        return worn;
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(System.IO.Path.GetFullPath(a), System.IO.Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    // The Rigged `rig` and `clip` work on: a kit as it is drawn, an item's own surface.
    public Rigged Rig() => IsKit ? Compose().Kit : Rigged.Load(Path, RigFile.Read(Path), BodyPath);

    public Composed Compose()
    {
        // All on one skeleton: an item with bones of its own has them after the body's, and a body's pose moves both.
        var body = Rigged.Load(BodyPath);
        var bones = RigMath.ReadBones(Path);
        if (bones.Count > body.Bones.Count) body = Rigged.Load(BodyPath, RigFile.Read(BodyPath), BodyPath, bones);
        return Compose(body, Items.Select(i => Rigged.Load(i, RigFile.Read(i), BodyPath, bones)).ToList(), Cover, Margin, Path);
    }

    // The body's faces hidden under the items' surfaces, by the importer's rule.
    public static bool[] HiddenFaces(Rigged body, IReadOnlyList<Rigged> items, float margin)
    {
        var cover = new List<Vector3>();
        var triangles = new List<int>();
        foreach (var item in items)
        {
            var start = cover.Count;
            cover.AddRange(item.File.Vertices);
            foreach (var face in item.File.Faces)
                for (var k = 1; k + 1 < face.Length; k++)
                {
                    triangles.Add(start + face[0]);
                    triangles.Add(start + face[k]);
                    triangles.Add(start + face[k + 1]);
                }
        }
        if (margin < 0) margin = SurfaceCover.DefaultMargin(body.File.Vertices);
        // Seconds on a fine mesh, and one command composes the same kit several times.
        var key = Key(body.File.Vertices, body.File.Faces, cover, triangles, margin);
        lock (Covered)
            if (Covered.TryGetValue(key, out var known)) return [.. known];
        var hidden = SurfaceCover.HiddenFaces(body.File.Vertices, body.File.Faces, cover, triangles, margin);
        lock (Covered)
        {
            if (Covered.Count >= 64) Covered.Clear();
            Covered[key] = [.. hidden];
        }
        return hidden;
    }

    // What was found, by all it was found from.
    private static readonly Dictionary<string, bool[]> Covered = new(StringComparer.Ordinal);

    private static string Key(List<Vector3> vertices, List<int[]> faces, List<Vector3> cover, List<int> triangles, float margin)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Add<T>(ReadOnlySpan<T> data) where T : unmanaged
        {
            hash.AppendData(MemoryMarshal.AsBytes([data.Length]));
            hash.AppendData(MemoryMarshal.AsBytes(data));
        }
        Add<Vector3>(CollectionsMarshal.AsSpan(vertices));
        foreach (var face in faces) Add<int>(face);
        Add<Vector3>(CollectionsMarshal.AsSpan(cover));
        Add<int>(CollectionsMarshal.AsSpan(triangles));
        Add<float>([margin]);
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    public static Composed Compose(Rigged body, List<Rigged> items, bool cover, float margin, string path)
    {
        var composed = new Composed
        {
            Body = body, Items = items, Margin = margin < 0 ? SurfaceCover.DefaultMargin(body.File.Vertices) : margin,
            Hidden = cover ? HiddenFaces(body, items, margin) : new bool[body.File.Faces.Count], ItemStart = new int[items.Count],
        };
        static string R(float v) => v.ToString("R", CultureInfo.InvariantCulture);
        var sb = new StringBuilder("version 1\nvertices {\n");
        var tint = new List<Vector3>();
        var count = 0;
        void Vertices(Rigged rig, Vector3 colour)
        {
            var weights = rig.File.Weights();
            for (var v = 0; v < rig.File.Vertices.Count; v++)
            {
                var p = rig.File.Vertices[v];
                sb.Append("    v ").Append(R(p.X)).Append(' ').Append(R(p.Y)).Append(' ').Append(R(p.Z));
                if (weights[v].Length > 0)
                    sb.Append(" { ").Append(string.Join("; ", weights[v].Select(w => $"w {RigMath.KdlString(w.Bone)} {R(w.W)}"))).Append(" }");
                sb.Append('\n');
                tint.Add(colour);
            }
            count += rig.File.Vertices.Count;
        }
        Vertices(body, SkinTint);
        for (var k = 0; k < items.Count; k++)
        {
            composed.ItemStart[k] = count;
            Vertices(items[k], ClothTint);
        }
        sb.Append("}\nfaces {\n");
        void Faces(Rigged rig, int start, bool[]? hidden)
        {
            for (var f = 0; f < rig.File.Faces.Count; f++)
            {
                if (hidden != null && hidden[f]) continue;
                sb.Append("    f ").Append(string.Join(' ', rig.File.Faces[f].Select(c => c + start))).Append(rig.File.FacePaint(f)).Append('\n');
            }
        }
        Faces(body, 0, composed.Hidden);
        for (var k = 0; k < items.Count; k++) Faces(items[k], composed.ItemStart[k], null);
        sb.Append("}\n");
        var kit = Rigged.Load(path, RigFile.Parse(sb.ToString(), path), body.Path, body.Bones);
        kit.Tint = new Vector3[kit.Mesh.P.Length];
        for (var v = tint.Count - 1; v >= 0; v--) kit.Tint[kit.Mesh.Weld[v]] = tint[v];
        composed.Kit = kit;
        return composed;
    }

    // The text of a kit: nothing but its parent and its items.
    public static string KitText(string kitPath, string bodyPath, IEnumerable<string> items, string palette, bool cover, float margin)
    {
        var sb = new StringBuilder("version 1\n");
        sb.Append($"parent {Quoted(GarmentFiles.Relative(kitPath, bodyPath))}\n");
        if (palette.Length > 0) sb.Append($"palette {RigMath.KdlString(palette)}\n");
        sb.Append("items");
        if (!cover) sb.Append(" cover=#false");
        if (margin >= 0) sb.Append($" margin={RigMath.Num(margin, 4)}");
        sb.Append(" {\n");
        foreach (var item in items) sb.Append($"    item {Quoted(GarmentFiles.Relative(kitPath, item))}\n");
        sb.Append("}\n");
        return sb.ToString();
    }

    public static string Quoted(string text) => "\"" + text.Replace("\\", "/").Replace("\"", "\\\"") + "\"";
}
