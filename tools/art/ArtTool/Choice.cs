//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Which faces of a mesh are meant, in words: what a picture is close to, what is marked, what an edit
//  changes. Terms with spaces between them, a face has to fit all of them:
//
//      jacket                      a part, a prop, a bone with all that hangs from it (its last word is enough: Head), a gradient or a plane, looked for in this order
//      part:jacket  prop:face  bone:Head  gradient:skin*  plane:thigh       one of them by kind; * at the end: whatever starts so;
//                                  several with commas, bone:LeftArm,LeftHand: any of them
//      plane:brow+bone:Neck        any of several terms, whatever each names: `+` is or, a space is and
//      near:0,1.7,0.1,0.05         a face with its middle within 5 cm of a place, and the one the place lies on (without the radius: that one)
//      box:-0.1,1.5,0,0.1,1.8,0.3  its middle in a box
//      x>0.1  y<=0.5  z>0          its middle on one side of a plane
//      side:0,1,0:0.1,1.2,0@front  its middle to the left of who walks along this line, seen from the front (Drawn.cs)
//      inside:p:p:p@40/10          its middle in what the line goes round, seen from there
//      tone:0.4                    of this tone (what is drawn in one tone is mostly one plane)
//      patch:0,1.2,0.2             the face nearest there and all joined to it in one gradient, the tone going on over the edge; more places with + between
//      island:0,1.2,0.2            the island of light the face nearest there is in (no sharp edge between them); more places with + between
//      facing:up                   its normal within 45 degrees of up, down, front, back, left, right
//      facing:left,front           ... of what lies between them; facing:0.5,1,0 of a way in numbers, facing:40/10 of a view's side
//      corner:brow_in,lid*         the faces round a named corner; in an edit the corners themselves
//      ring:LeftUpLeg@0.3         the faces at the closed row of edges round a limb there (LimbRow); in an edit the row itself
//      layer:outer                 of a limb or the trunk what has nothing over it; inner all that has, lining what looks in, 2 the next that looks out (Layers)
//      row:7544..7576              the strip of quads from one face to the other, a row or a column of a grid (FaceRow); row:x,y,z:x,y,z by a place on each;
//                                  row:7544, column:7544 the one through a face, round its bone or along it, to its plane's border
//      faces:12,30-41              by number, as `check` and `compare` name them
//      not:bone:LeftArm            none of what the term after it means
//      all
//
//  Places are the .mesh file's: metres, up +Y, the front +Z and its left +X (else as art.cfg [look] front
//  says, which facing: follows).
//

using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed class Choice
{
    public readonly bool[] Faces;
    public int Count => Faces.Count(f => f);

    public static readonly string[] Directions = ["up", "down", "front", "back", "left", "right"];

    public static Vector3 Direction(string term, string name)
    {
        var way = name.ToLowerInvariant() switch
        {
            "up" => Vector3.UnitY, "down" => -Vector3.UnitY, "front" => Vector3.UnitZ, "back" => -Vector3.UnitZ, "left" => Vector3.UnitX, "right" => -Vector3.UnitX,
            _ => throw new ArtException($"`{term}`: a face faces {string.Join(", ", Directions)}; what lies between, left,front; or a way in numbers, x,y,z or yaw/pitch"),
        };
        return Vector3.Transform(way, Matrix4x4.CreateRotationY(Model.Front * (MathF.PI / 180f)));
    }

    // Of `facing:`: a direction, what lies between two or three, a way in the file's axes, or a side as `view` has it, 40/10.
    private static Vector3 Way(string term, string value)
    {
        var parts = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (value.Split('/') is [var a, var b] && Text.Number(a, out var yaw) && Text.Number(b, out var pitch)) return new Viewpoint(default, yaw + Model.Front, pitch, 1f).ToEye;
        var way = Steps.Three(value) ?? parts.Aggregate(Vector3.Zero, (sum, name) => sum + Direction(term, name));
        return way.Length() > 1e-3f ? Vector3.Normalize(way) : throw new ArtException($"`{term}`: nothing lies between these; a face faces {string.Join(", ", Directions)}, two of them as left,front, or a way in numbers, 0.5,1,0 or 40/10");
    }

    // The terms a `+` stands between, each with its kind: a:x+y is a:x+a:y. Before a number it is a place's own.
    private static string[] Either(string term)
    {
        var parts = Regex.Split(term, @"\+(?=[A-Za-z_])");
        for (var i = 1; i < parts.Length; i++)
            if (!parts[i].Contains(':') && !IsPlace(parts[i]) && parts[i - 1].IndexOf(':') is > 0 and var colon) parts[i] = parts[i - 1][..(colon + 1)] + parts[i];
        return parts;
    }

    // An option's words have no spaces: a + between names of one kind is any of them, plane:a+plane:b; between others it stands for the
    // space, bone:LeftArm+not:bone:LeftHand+y>1.
    public static string Terms(string text)
    {
        var parts = Regex.Split(text, @"\+(?=[A-Za-z_])");
        var made = new StringBuilder(parts[0]);
        for (var i = 1; i < parts.Length; i++)
        {
            var kind = Kind(parts[i]);
            made.Append(kind != null && kind == Kind(parts[i - 1]) ? '+' : ' ').Append(parts[i]);
        }
        return made.ToString();

        static string? Kind(string term) => IsPlace(term) ? null : term[..(term.IndexOf(':') + 1)].ToLowerInvariant() is var kind and not ("not:" or "facing:" or "tone:") ? kind : null;
    }

    // Corners and rings are an edit's to find: of one kind, `corner:a+corner:b` is `corner:a,b`.
    public static string OfOneKind(string term) =>
        Either(term) is { Length: > 1 } parts && parts[0][..(parts[0].IndexOf(':') + 1)] is { Length: > 0 } kind && parts.All(p => p.StartsWith(kind, StringComparison.OrdinalIgnoreCase)) ? kind + string.Join(',', parts.Select(p => p[kind.Length..])) : term;

    // Of a mesh with all it holds: a prop's faces come after its own.
    public Choice(MeshWhole whole, string text) : this(whole.Mesh, text, whole) { }

    public Choice(MeshFile mesh, string text) : this(mesh, text, null) { }

    private Choice(MeshFile mesh, string text, MeshWhole? whole)
    {
        var faces = mesh.Faces.ToArray();
        var parts = mesh.Groups.SelectMany(g => g.Faces.Select(_ => g.Part ?? "")).ToArray();
        var middles = faces.Select(f => Middle(mesh, f)).ToArray();
        MeshWhole.Piece[] held = whole == null ? [] : [.. whole.Props, .. whole.Others];
        var own = whole?.Own ?? faces.Length;
        Faces = new bool[faces.Length];
        Array.Fill(Faces, true);
        var terms = text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (terms.Length == 0) throw new ArtException("no faces are named");
        bool[]? before = null;                          // what there was before the term that left nothing
        var last = "";
        foreach (var term in terms.Select(Spelt))
        {
            var colon = term.IndexOf(':');
            var kind = colon < 0 ? "" : term[..colon].ToLowerInvariant();
            // The kind said again before the next name, `corner:a,corner:b`, is as good.
            var value = kind == "not" ? term[(colon + 1)..] : term[(colon + 1)..].Replace($",{kind}:", ",", StringComparison.OrdinalIgnoreCase);
            Func<int, bool> fits;
            if (kind != "not" && Either(term) is { Length: > 1 } either) fits = either.Select(Some).ToArray() is var some ? f => some.Any(its => its[f]) : null!;
            else if (kind == "not") fits = Some(value) is var but ? f => !but[f] : null!;
            else if (term.Equals("all", StringComparison.OrdinalIgnoreCase)) fits = _ => true;
            else if (kind == "vertices") throw new ArtException($"`{term}`: vertices are for an edit's move, rotate, scale and weld; here faces are named");
            else if (kind is "side" or "inside") fits = PlaceOf(term, [.. faces.Select(f => Within(mesh, f))]);
            else if (IsPlace(term)) fits = PlaceOf(term, middles, at => Nearest(mesh, faces, at));
            else if (kind == "tone")
            {
                var tone = Numbers(term, value, 1, 1)[0];
                fits = f => faces[f].CornerTones == null && MathF.Abs(faces[f].Tone - tone) < 0.0051f;
            }
            else if (kind == "patch")
            {
                var (edges, patch) = (Edges(faces), new HashSet<int>());
                foreach (var n in value.Split('+').Select(p => Numbers(term, p, 3, 3)))
                    patch.UnionWith(Patch(faces, edges, Nearest(mesh, faces, new Vector3(n[0], n[1], n[2])).Face));
                fits = patch.Contains;
            }
            else if (kind == "island")
            {
                Difference.Islands(mesh, out var of);
                var its = value.Split('+').Select(p => Numbers(term, p, 3, 3)).Select(n => of[Nearest(mesh, faces, new Vector3(n[0], n[1], n[2])).Face]).ToHashSet();
                fits = f => of[f] >= 0 && its.Contains(of[f]);
            }
            else if (kind == "facing")
            {
                var direction = Way(term, value);
                fits = f => Vector3.Dot(Normal(mesh, faces[f]), direction) > 0.7071f;
            }
            else if (kind == "layer") fits = Layers.Of(mesh).Means(term, value);
            else if (kind == "corner")
            {
                var its = value.Split(',', StringSplitOptions.RemoveEmptyEntries).SelectMany(name =>
                {
                    int[] of = name.EndsWith('*') ? [.. Enumerable.Range(0, mesh.VertexNames.Count).Where(v => mesh.VertexNames[v].Length > 0 && mesh.VertexNames[v].StartsWith(name[..^1], StringComparison.Ordinal))]
                        : MeshCorners.Find(mesh, name) is >= 0 and var one ? [one] : [];
                    return of.Length > 0 ? of : throw new ArtException($"`{term}`: {Steps.NoCorner(mesh, name)}");
                }).ToHashSet();
                fits = f => faces[f].Vertices.Any(its.Contains);
            }
            else if (kind == "ring")
            {
                var its = LimbRow.Of(mesh, term).SelectMany(r => r.Vertices).ToHashSet();
                fits = f => faces[f].Vertices.Any(its.Contains);
            }
            else if (kind is "row" or "column") fits = FaceRow.Of(mesh, faces, term, value).Contains;
            else if (kind == "faces") fits = Listed(term, value);
            else if (kind is "" or "part" or "prop" or "bone" or "gradient" or "plane")
            {
                // Several with commas: any of them.
                var any = value.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(one => Named(term, kind, one)).ToArray();
                fits = any.Length > 0 ? f => any.Any(of => of(f)) : throw new ArtException($"`{term}`: a name comes after the colon");
            }
            else throw new ArtException($"`{term}`: a term is a name, part:, prop:, bone:, gradient:, plane:, near:x,y,z[,r] (or its numbers alone), patch:x,y,z, island:x,y,z, box:x,y,z,x,y,z, side:x,y,z:x,y,z@front, inside:, tone:, facing:, layer:outer, corner:, ring:, row:7..12, faces:, x>n, not:<term> or all");
            var had = before == null ? (bool[])Faces.Clone() : null;
            for (var f = 0; f < Faces.Length; f++) Faces[f] &= fits(f);
            if (had != null && !Faces.Contains(true)) (before, last) = (had, term);
        }
        for (var f = 0; whole?.Hidden != null && f < Faces.Length; f++) Faces[f] &= !whole.Hidden[f];
        if (Count == 0)
        {
            var why = $"no face fits `{text}`{(before != null ? $": {Nearby(mesh, before, [last])}" : "")}";
            throw terms.Any(Narrows) ? new NoneException(why) : new ArtException(why);
        }

        bool[] Some(string one)
        {
            try { return new Choice(mesh, one, whole).Faces; }
            catch (NoneException) { return new bool[faces.Length]; }
        }

        Func<int, bool> Named(string term, string kind, string value)
        {
            Func<int, bool>? fits = null;
            // Its own part before a prop, a prop before another prop's part.
            if (kind is "" or "part" && parts.Take(own).Any(p => MeshWhole.Fits(p, value))) fits = f => MeshWhole.Fits(parts[f], value);
            if (fits == null && kind is "" or "prop" && held.Where(p => MeshWhole.Fits(p.Name, value) || p.Name.StartsWith(value + "/", StringComparison.OrdinalIgnoreCase)).ToArray() is { Length: > 0 } found) fits = f => found.Any(p => f >= p.First && f < p.First + p.Count);
            if (fits == null && kind is "" or "part" && parts.Any(p => MeshWhole.Fits(p, value))) fits = f => MeshWhole.Fits(parts[f], value);
            if (fits == null && kind is "" or "bone") fits = MeshWhole.OfBone(mesh, value) is { } its ? f => its[f] : null;
            if (fits == null && kind is "" or "gradient" && faces.Any(f => MeshWhole.Fits(f.Gradient, value))) fits = f => MeshWhole.Fits(faces[f].Gradient, value);
            if (fits == null && kind is "" or "plane" && faces.Any(f => MeshWhole.Fits(f.Plane, value))) fits = f => MeshWhole.Fits(faces[f].Plane, value);
            // `plane:sleeve` of a tube, whose sides are sleeve_front and so on.
            if (fits == null && kind is "" or "plane" && faces.Any(f => f.Plane.StartsWith(value + "_", StringComparison.OrdinalIgnoreCase))) fits = f => faces[f].Plane.StartsWith(value + "_", StringComparison.OrdinalIgnoreCase);
            // A mesh without bones that is the head: looked at as on the body that wears it.
            if (fits == null && whole != null && mesh.Bones.Count == 0 && kind is "" or "bone" && value.Equals("Head", StringComparison.OrdinalIgnoreCase)) fits = _ => true;
            if (fits == null) throw new ArtException($"nothing called `{(term.Contains(',') ? value : term)}`: {Near(value, [.. parts, .. held.Select(p => p.Name), .. mesh.Bones.Select(b => MeshWhole.LastOf(b.Name)), .. faces.Select(f => f.Gradient), .. faces.Select(f => f.Plane)])}{Names(mesh, parts, [.. held.Select(p => p.Name)], faces)}");
            return fits;
        }
    }

    public static string Facing(Vector3 way) => Directions.MaxBy(d => Vector3.Dot(Direction(d, d), way))!;

    public static Dictionary<(int, int), List<int>> Edges(MeshFace[] faces)
    {
        var edges = new Dictionary<(int, int), List<int>>();
        for (var f = 0; f < faces.Length; f++)
            for (var (v, k) = (faces[f].Vertices, 0); k < v.Length; k++)
            {
                var (a, b) = (v[k], v[(k + 1) % v.Length]);
                if (!edges.TryGetValue(a < b ? (a, b) : (b, a), out var list)) edges[a < b ? (a, b) : (b, a)] = list = [];
                list.Add(f);
            }
        return edges;
    }

    // The faces of one colour round this one, whatever is marked sharp between them.
    public static List<int> Patch(MeshFace[] faces, Dictionary<(int, int), List<int>> edges, int first)
    {
        static float ToneAt(MeshFace face, int vertex) => face.CornerTone(Array.IndexOf(face.Vertices, vertex));
        static bool Same(MeshFace a, MeshFace b, int from, int to) =>
            a.Gradient == b.Gradient && MathF.Abs(ToneAt(a, from) - ToneAt(b, from)) < 2e-3f && MathF.Abs(ToneAt(a, to) - ToneAt(b, to)) < 2e-3f;
        var patch = new List<int> { first };
        var taken = new HashSet<int> { first };
        for (var i = 0; i < patch.Count; i++)
            for (var (v, k) = (faces[patch[i]].Vertices, 0); k < v.Length; k++)
            {
                var (a, b) = (v[k], v[(k + 1) % v.Length]);
                foreach (var other in edges[a < b ? (a, b) : (b, a)])
                    if (!taken.Contains(other) && Same(faces[patch[i]], faces[other], a, b)) { taken.Add(other); patch.Add(other); }
            }
        return patch;
    }

    // Whether a term says where or how faces lie, so that there may be none, and not which: a name or a number that fits nothing is wrong.
    private static bool Narrows(string term) =>
        Either(Spelt(term)).Any(t => AsPlane(t).Success || new[] { "box:", "side:", "inside:", "facing:", "tone:", "layer:", "not:" }.Any(k => t.StartsWith(k, StringComparison.OrdinalIgnoreCase)) || t.StartsWith("near:", StringComparison.OrdinalIgnoreCase) && t.Split(',').Length == 4);

    private static Match AsPlane(string term) => Regex.Match(term, "^([xyz])(<=|>=|<|>)(-?[0-9.]+)$");

    // A place by its numbers alone, 0,1.7,0.1,0.05, is a near: whose word was forgotten.
    public static string Spelt(string term) => term.Split(',') is { Length: 3 or 4 } parts && parts.All(p => Text.Number(p, out _)) ? "near:" + term : term;

    // Why none of these fits a term: what they are, and what of them is nearest to it.
    public static string Nearby(MeshFile mesh, bool[] faces, string[] terms)
    {
        var (all, term) = (mesh.Faces.ToArray(), string.Join(' ', terms));
        int[] its = [.. Enumerable.Range(0, all.Length).Where(f => faces[f] && all[f].Vertices.Length > 2)];
        if (its.Length == 0) return "there is no face";
        string What(IEnumerable<int> of)
        {
            var these = of.ToArray();
            string List(string kind, IEnumerable<string?> names, int most) => names.Where(n => !string.IsNullOrEmpty(n)).GroupBy(n => n).OrderByDescending(g => g.Count()).Select(g => g.Key!).ToArray() is { Length: > 0 } some ? $"{kind} {Look.Few(some, most)}; " : "";
            return (List("planes", these.Select(f => all[f].Plane), 8) + List("gradients", these.Select(f => all[f].Gradient), 5) + List("bones", these.SelectMany(f => mesh.WeightsOf(all[f].Vertices[0]) ?? []).Select(w => (string?)MeshWhole.LastOf(w.Bone)), 6)).TrimEnd(' ', ';');
        }
        var spot = terms.Select(Spelt).FirstOrDefault(t => t.StartsWith("near:", StringComparison.OrdinalIgnoreCase));
        if (spot != null && spot[5..].Split(',') is { Length: 3 or 4 } n && Text.Number(n[0], out var x) && Text.Number(n[1], out var y) && Text.Number(n[2], out var z))
        {
            var near = Nearest(mesh, all, new Vector3(x, y, z), f => faces[f]);
            var at = Middle(mesh, all[near.Face]);
            return FormattableString.Invariant($"the nearest to `{spot}` is face {near.Face}, {near.Distance * 100f:0.#} cm away, its middle at {at.X:0.###},{at.Y:0.###},{at.Z:0.###} ({What([near.Face])})");
        }
        if (terms.FirstOrDefault(t => t.StartsWith("tone:", StringComparison.OrdinalIgnoreCase)) is { } toned && Text.Number(toned[5..], out var tone))
            return $"the tones nearest to `{toned}` here are {string.Join(", ", its.Select(f => MathF.Round(all[f].Tone, 2)).Distinct().OrderBy(t => MathF.Abs(t - tone)).Take(4).Select(t => t.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)))}";
        var box = its.SelectMany(f => all[f].Vertices).Aggregate(Box.Empty, (b, v) => b.With(mesh.Vertices[v]));
        return FormattableString.Invariant($"`{term}` leaves none of {its.Length} faces: they lie from {box.Min.X:0.##},{box.Min.Y:0.##},{box.Min.Z:0.##} to {box.Max.X:0.##},{box.Max.Y:0.##},{box.Max.Z:0.##}, {What(its)}");
    }

    // Whether a term says where, and which of these places it means: faces' middles, or vertices.
    public static bool IsPlace(string term) => AsPlane(term).Success || new[] { "near:", "box:", "vertices:", "side:", "inside:" }.Any(k => term.StartsWith(k, StringComparison.OrdinalIgnoreCase));

    // on: of faces, the one a place lies on.
    public static Func<int, bool> PlaceOf(string term, IReadOnlyList<Vector3> places, Func<Vector3, (int Face, float Distance)>? on = null)
    {
        if (AsPlane(term) is { Success: true } plane) return Plane(plane, places);
        var value = term[(term.IndexOf(':') + 1)..];
        if (term.StartsWith("near:", StringComparison.OrdinalIgnoreCase)) return Near(Numbers(term, value, 3, 4), places, on);
        if (term.StartsWith("vertices:", StringComparison.OrdinalIgnoreCase)) return Listed(term, value);
        if (term.StartsWith("side:", StringComparison.OrdinalIgnoreCase)) return Drawn.Parse(term, value) is var line ? i => line.Left(places[i]) : null!;
        if (term.StartsWith("inside:", StringComparison.OrdinalIgnoreCase)) return Drawn.Parse(term, value) is { Places.Length: > 2 } round ? i => round.Inside(places[i]) : throw new ArtException($"`{term}`: three places or more go round something");
        var n = Numbers(term, value, 6, 6);
        var (a, b) = (new Vector3(n[0], n[1], n[2]), new Vector3(n[3], n[4], n[5]));
        var (min, max) = (Vector3.Min(a, b), Vector3.Max(a, b));
        return i => Vector3.Clamp(places[i], min, max) == places[i];
    }

    // The face whose surface is nearest to a place; of several alike (it lies on their edge) the one with the nearer middle.
    public static (int Face, float Distance) Nearest(MeshFile mesh, MeshFace[] faces, Vector3 at, Func<int, bool>? of = null)
    {
        const float Alike = 1e-5f;
        var (best, nearest, middle) = (-1, float.MaxValue, float.MaxValue);
        for (var f = 0; f < faces.Length; f++)
        {
            if (of != null && !of(f) || !MeshFile.IsFaceUsable(faces[f], mesh.Vertices.Count)) continue;
            var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
            foreach (var v in faces[f].Vertices) (min, max) = (Vector3.Min(min, mesh.Vertices[v]), Vector3.Max(max, mesh.Vertices[v]));
            if (Vector3.Distance(Vector3.Clamp(at, min, max), at) > nearest + Alike) continue;
            var far = Off(mesh, faces[f], at);
            var its = Vector3.DistanceSquared(Middle(mesh, faces[f]), at);
            if (far < nearest - Alike || far <= nearest + Alike && its < middle) (best, nearest, middle) = (f, MathF.Min(far, nearest), its);
        }
        return (best, nearest);
    }

    // How far a place is from a face's surface.
    private static float Off(MeshFile mesh, MeshFace face, Vector3 at)
    {
        var normal = Normal(mesh, face);
        if (normal == Vector3.Zero) return face.Vertices.Min(v => Vector3.Distance(mesh.Vertices[v], at));
        var nearest = float.MaxValue;
        foreach (var (a, b, c) in MeshImporter.Triangulate(mesh.Vertices, face.Vertices, normal))
            nearest = MathF.Min(nearest, Vector3.Distance(OnTriangle(at, mesh.Vertices[face.Vertices[a]], mesh.Vertices[face.Vertices[b]], mesh.Vertices[face.Vertices[c]]), at));
        return nearest;
    }

    // The place on a face nearest to this one.
    public static Vector3 OnFace(MeshFile mesh, MeshFace face, Vector3 at)
    {
        var normal = Normal(mesh, face);
        if (normal == Vector3.Zero) return mesh.Vertices[face.Vertices.MinBy(v => Vector3.Distance(mesh.Vertices[v], at))];
        return MeshImporter.Triangulate(mesh.Vertices, face.Vertices, normal).Select(t => OnTriangle(at, mesh.Vertices[face.Vertices[t.Item1]], mesh.Vertices[face.Vertices[t.Item2]], mesh.Vertices[face.Vertices[t.Item3]])).MinBy(p => Vector3.DistanceSquared(p, at));
    }

    public static Vector3 OnTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        var normal = Vector3.Cross(b - a, c - a);
        if (normal.LengthSquared() > 1e-24f)
        {
            var on = p - normal * (Vector3.Dot(p - a, normal) / normal.LengthSquared());
            if (Vector3.Dot(Vector3.Cross(b - a, on - a), normal) >= 0f && Vector3.Dot(Vector3.Cross(c - b, on - b), normal) >= 0f && Vector3.Dot(Vector3.Cross(a - c, on - c), normal) >= 0f) return on;
        }
        Vector3[] sides = [OnLine(p, a, b), OnLine(p, b, c), OnLine(p, c, a)];
        return sides.MinBy(s => Vector3.DistanceSquared(s, p));
    }

    public static Vector3 OnLine(Vector3 p, Vector3 a, Vector3 b) =>
        Vector3.DistanceSquared(a, b) is var size && size < 1e-20f ? a : Vector3.Lerp(a, b, Math.Clamp(Vector3.Dot(p - a, b - a) / size, 0f, 1f));

    public static Vector3 Middle(MeshFile mesh, MeshFace face)
    {
        var sum = Vector3.Zero;
        foreach (var v in face.Vertices) sum += mesh.Vertices[v];
        return sum / Math.Max(face.Vertices.Length, 1);
    }

    // A place that is in the face whatever its form: the middle of an angle's corners may lie outside it.
    private static Vector3 Within(MeshFile mesh, MeshFace face)
    {
        if (face.Vertices.Length < 4 || !MeshFile.IsFaceUsable(face, mesh.Vertices.Count) || Normal(mesh, face) is var normal && normal == Vector3.Zero) return Middle(mesh, face);
        Vector3 At(int k) => mesh.Vertices[face.Vertices[k]];
        var (a, b, c) = MeshImporter.Triangulate(mesh.Vertices, face.Vertices, normal).MaxBy(t => Vector3.Cross(At(t.Item2) - At(t.Item1), At(t.Item3) - At(t.Item1)).LengthSquared());
        return (At(a) + At(b) + At(c)) / 3f;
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

    private static Func<int, bool> Near(float[] n, IReadOnlyList<Vector3> middles, Func<Vector3, (int Face, float Distance)>? on)
    {
        var at = new Vector3(n[0], n[1], n[2]);
        // A large face covers many places that are far from its middle.
        if (on?.Invoke(at) is { Face: >= 0 } its) return f => f == its.Face ? n.Length < 4 || its.Distance <= n[3] : n.Length == 4 && Vector3.Distance(middles[f], at) <= n[3];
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

    // Those that have the word in them, before the long list.
    private static string Near(string value, string[] names)
    {
        value = value.TrimEnd('*');
        var near = names.Where(n => value.Length > 2 && n.Contains(value, StringComparison.OrdinalIgnoreCase)).Distinct().ToArray();
        return near.Length == 0 ? "" : $"there is {Look.Few(near, 8)}. Of all: ";
    }

    private static string Names(MeshFile mesh, string[] parts, string[] props, MeshFace[] faces)
    {
        static string List(string what, IEnumerable<string> names)
        {
            var all = names.Where(n => n.Length > 0).Distinct().ToArray();
            return all.Length == 0 ? "" : $"{what} {string.Join(", ", all.Take(24))}{(all.Length > 24 ? $" and {all.Length - 24} more" : "")}; ";
        }
        return (List("parts", parts) + List("props", props) + List("bones", mesh.Bones.Select(b => MeshWhole.LastOf(b.Name))) + List("gradients", faces.Select(f => f.Gradient)) + List("planes", faces.Select(f => f.Plane))).TrimEnd(' ', ';');
    }
}
