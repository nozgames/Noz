//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Which faces of a mesh are meant, in words: what a picture is close to, what is marked, what an edit
//  changes. Terms with spaces between them, a face has to fit all of them:
//
//      jacket                      a part, a prop, a bone (its last word is enough: Head) or a gradient, looked for in this order
//      part:jacket  prop:face  bone:Head  gradient:skin*       one of them by kind; * at the end: whatever starts so
//      near:0,1.7,0.1,0.05         a face with its middle within 5 cm of a place (without the radius: the nearest)
//      box:-0.1,1.5,0,0.1,1.8,0.3  its middle in a box
//      x>0.1  y<=0.5  z>0          its middle on one side of a plane
//      facing:up                   its normal within 45 degrees of up, down, front, back, left, right
//      faces:12,30-41              by number, as `check` and `compare` name them
//      all
//
//  Places are the .mesh file's: metres, the front +Z, its left +X, up +Y.
//

using System.Numerics;
using System.Text.RegularExpressions;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed class Choice
{
    public readonly bool[] Faces;
    public int Count => Faces.Count(f => f);

    public static readonly Dictionary<string, Vector3> Directions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["up"] = Vector3.UnitY, ["down"] = -Vector3.UnitY, ["front"] = Vector3.UnitZ, ["back"] = -Vector3.UnitZ, ["left"] = Vector3.UnitX, ["right"] = -Vector3.UnitX,
    };

    // Of a mesh with all it holds: a prop's faces come after its own.
    public Choice(MeshWhole whole, string text) : this(whole.Mesh, text, whole) { }

    public Choice(MeshFile mesh, string text) : this(mesh, text, null) { }

    private Choice(MeshFile mesh, string text, MeshWhole? whole)
    {
        var faces = mesh.Faces.ToArray();
        var parts = mesh.Groups.SelectMany(g => g.Faces.Select(_ => g.Part ?? "")).ToArray();
        var middles = faces.Select(f => Middle(mesh, f)).ToArray();
        var held = whole?.Props ?? [];
        var own = whole?.Own ?? faces.Length;
        Faces = new bool[faces.Length];
        Array.Fill(Faces, true);
        var terms = text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (terms.Length == 0) throw new ArtException("no faces are named");
        foreach (var term in terms)
        {
            var colon = term.IndexOf(':');
            var kind = colon < 0 ? "" : term[..colon].ToLowerInvariant();
            var value = term[(colon + 1)..];
            Func<int, bool>? fits = null;
            if (term.Equals("all", StringComparison.OrdinalIgnoreCase)) fits = _ => true;
            else if (kind == "vertices") throw new ArtException($"`{term}`: vertices are for an edit's move, rotate, scale and weld; here faces are named");
            else if (IsPlace(term)) fits = PlaceOf(term, middles);
            else if (kind == "facing")
            {
                if (!Directions.TryGetValue(value, out var direction)) throw new ArtException($"`{term}`: a face faces {string.Join(", ", Directions.Keys)}");
                fits = f => Vector3.Dot(Normal(mesh, faces[f]), direction) > 0.7071f;
            }
            else if (kind == "faces") fits = Listed(term, value);
            else if (kind is "" or "part" or "prop" or "bone" or "gradient")
            {
                // Its own part before a prop, a prop before another prop's part.
                if (kind is "" or "part" && parts.Take(own).Any(p => Like(p, value))) fits = f => Like(parts[f], value);
                if (fits == null && kind is "" or "prop" && held.Where(p => Like(p.Name, value) || p.Name.StartsWith(value + "/", StringComparison.OrdinalIgnoreCase)).ToArray() is { Length: > 0 } found) fits = f => found.Any(p => f >= p.First && f < p.First + p.Count);
                if (fits == null && kind is "" or "part" && parts.Any(p => Like(p, value))) fits = f => Like(parts[f], value);
                if (fits == null && kind is "" or "bone") fits = Bone(mesh, faces, value);
                if (fits == null && kind is "" or "gradient" && faces.Any(f => Like(f.Gradient, value))) fits = f => Like(faces[f].Gradient, value);
                if (fits == null) throw new ArtException($"nothing called `{term}`: {Names(mesh, parts, [.. held.Select(p => p.Name)], faces)}");
            }
            else throw new ArtException($"`{term}`: a term is a name, part:, prop:, bone:, gradient:, near:x,y,z[,r], box:x,y,z,x,y,z, facing:, faces:, x>n or all");
            for (var f = 0; f < Faces.Length; f++) Faces[f] &= fits(f);
        }
        if (Count == 0) throw new ArtException($"no face fits `{text}`");
    }

    private static Match AsPlane(string term) => Regex.Match(term, "^([xyz])(<=|>=|<|>)(-?[0-9.]+)$");

    // Whether a term says where, and which of these places it means: faces' middles, or vertices.
    public static bool IsPlace(string term) => AsPlane(term).Success || new[] { "near:", "box:", "vertices:" }.Any(k => term.StartsWith(k, StringComparison.OrdinalIgnoreCase));

    public static Func<int, bool> PlaceOf(string term, IReadOnlyList<Vector3> places)
    {
        if (AsPlane(term) is { Success: true } plane) return Plane(plane, places);
        var value = term[(term.IndexOf(':') + 1)..];
        if (term.StartsWith("near:", StringComparison.OrdinalIgnoreCase)) return Near(Numbers(term, value, 3, 4), places);
        if (term.StartsWith("vertices:", StringComparison.OrdinalIgnoreCase)) return Listed(term, value);
        var n = Numbers(term, value, 6, 6);
        var (a, b) = (new Vector3(n[0], n[1], n[2]), new Vector3(n[3], n[4], n[5]));
        var (min, max) = (Vector3.Min(a, b), Vector3.Max(a, b));
        return i => Vector3.Clamp(places[i], min, max) == places[i];
    }

    public static Vector3 Middle(MeshFile mesh, MeshFace face)
    {
        var sum = Vector3.Zero;
        foreach (var v in face.Vertices) sum += mesh.Vertices[v];
        return sum / Math.Max(face.Vertices.Length, 1);
    }

    // The polygon's normal, its length twice its area (Newell).
    public static Vector3 Area(MeshFile mesh, MeshFace face)
    {
        var sum = Vector3.Zero;
        for (var i = 0; i < face.Vertices.Length; i++) sum += Vector3.Cross(mesh.Vertices[face.Vertices[i]], mesh.Vertices[face.Vertices[(i + 1) % face.Vertices.Length]]);
        return sum;
    }

    public static Vector3 Normal(MeshFile mesh, MeshFace face)
    {
        var area = Area(mesh, face);
        return area.LengthSquared() > 1e-20f ? Vector3.Normalize(area) : Vector3.Zero;
    }

    private static bool Like(string name, string value) =>
        value.EndsWith('*') ? name.StartsWith(value[..^1], StringComparison.OrdinalIgnoreCase) : name.Equals(value, StringComparison.OrdinalIgnoreCase);

    private static float[] Numbers(string term, string value, int least, int most)
    {
        var parts = value.Split(',');
        var numbers = new float[parts.Length];
        for (var i = 0; i < parts.Length; i++)
            if (!Text.Number(parts[i], out numbers[i])) throw new ArtException($"`{term}`: `{parts[i]}` is not a number");
        if (numbers.Length < least || numbers.Length > most) throw new ArtException($"`{term}`: {least}{(most > least ? $" or {most}" : "")} numbers with commas between them");
        return numbers;
    }

    private static Func<int, bool> Plane(Match match, IReadOnlyList<Vector3> middles)
    {
        var axis = match.Groups[1].Value[0] - 'x';
        Text.Number(match.Groups[3].Value, out var at);
        return match.Groups[2].Value switch
        {
            "<" => f => middles[f][axis] < at,
            "<=" => f => middles[f][axis] <= at,
            ">" => f => middles[f][axis] > at,
            _ => f => middles[f][axis] >= at,
        };
    }

    private static Func<int, bool> Near(float[] n, IReadOnlyList<Vector3> middles)
    {
        var at = new Vector3(n[0], n[1], n[2]);
        if (n.Length == 4) return f => Vector3.Distance(middles[f], at) <= n[3];
        var nearest = Enumerable.Range(0, middles.Count).MinBy(f => Vector3.DistanceSquared(middles[f], at));
        return f => f == nearest;
    }

    private static Func<int, bool> Listed(string term, string value)
    {
        var listed = new HashSet<int>();
        foreach (var part in value.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var ends = part.Split('-');
            if (ends.Length > 2 || !int.TryParse(ends[0], out var from) || !int.TryParse(ends[^1], out var to) || to < from) throw new ArtException($"`{term}`: numbers and ranges, as faces:12,30-41");
            for (var f = from; f <= to && listed.Count < 1_000_000; f++) listed.Add(f);
        }
        return listed.Contains;
    }

    // The faces that go mostly with a bone or what hangs from it. Null: no such bone.
    private static Func<int, bool>? Bone(MeshFile mesh, MeshFace[] faces, string name)
    {
        var bones = mesh.Bones.Where(b => Like(b.Name, name) || Like(b.Name[(b.Name.LastIndexOf(':') + 1)..], name)).Select(b => b.Name).ToHashSet(StringComparer.Ordinal);
        if (bones.Count == 0) return null;
        for (var grew = true; grew;)
        {
            grew = false;
            foreach (var bone in mesh.Bones)
                if (bone.Parent != null && bones.Contains(bone.Parent)) grew |= bones.Add(bone.Name);
        }
        return f =>
        {
            float with = 0, all = 0;
            foreach (var v in faces[f].Vertices)
                foreach (var w in mesh.WeightsOf(v) ?? [])
                {
                    all += w.Weight;
                    if (bones.Contains(w.Bone)) with += w.Weight;
                }
            return with > all * 0.5f;
        };
    }

    private static string Names(MeshFile mesh, string[] parts, string[] props, MeshFace[] faces)
    {
        static string List(string what, IEnumerable<string> names)
        {
            var all = names.Where(n => n.Length > 0).Distinct().ToArray();
            return all.Length == 0 ? "" : $"{what} {string.Join(", ", all.Take(24))}{(all.Length > 24 ? $" and {all.Length - 24} more" : "")}; ";
        }
        return (List("parts", parts) + List("props", props) + List("bones", mesh.Bones.Select(b => b.Name[(b.Name.LastIndexOf(':') + 1)..])) + List("gradients", faces.Select(f => f.Gradient))).TrimEnd(' ', ';');
    }
}
