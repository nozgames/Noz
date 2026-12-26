//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Steps that make faces: one by its corners, those that close a hole, the thickness of a sheet.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class Steps
{
    private static Vector3 Normal(MeshEdit edit, IReadOnlyList<int> corners)
    {
        var sum = Vector3.Zero;
        for (var i = 0; i < corners.Count; i++) sum += Vector3.Cross(edit.Position(corners[i]), edit.Position(corners[(i + 1) % corners.Count]));
        return sum.LengthSquared() > 1e-20f ? Vector3.Normalize(sum) : Vector3.Zero;
    }

    private static string At(Vector3 p) => FormattableString.Invariant($"{p.X:0.####},{p.Y:0.####},{p.Z:0.####}");

    // ---- one face ----

    private void Add(Words words)
    {
        if (words.What.Count < 3) throw new ArtException($"`{words.Text}`: a face needs three corners, each x,y,z, v12 or its name, in order round it");
        var gradient = words["gradient"];
        if (gradient != null) CheckGradient(words, gradient);
        var turn = OneOf(words, "turn", "out", "keep");
        var edit = Begin();
        // An own vertex of the file, or a new one weighted as the nearest is.
        int Corner(Vector3 p, float reach, Func<int, MeshWeight[]?> weights)
        {
            var near = Enumerable.Range(0, edit.VertexCount).Select(v => (V: v, D: Vector3.Distance(edit.Position(v), p))).DefaultIfEmpty((V: -1, D: float.MaxValue)).MinBy(x => x.D);
            if (near.D <= reach) return near.V;
            var made = edit.AddVertex(p);
            edit.SetWeights(made, weights(near.V));
            return made;
        }
        var corners = new List<int>();
        foreach (var word in words.What)
        {
            if (word[0] is 'v' or 'V' && int.TryParse(word[1..], out var number))
            {
                corners.Add(edit.IsVertexLive(number) ? number : throw new ArtException($"`{words.Text}`: there is no vertex {number}, only 0 to {Mesh.Vertices.Count - 1}"));
                continue;
            }
            if (MeshCorners.IsName(word))
            {
                corners.Add(MeshCorners.Find(edit, word) is >= 0 and var its ? its : throw new ArtException($"`{words.Text}`: {NoCorner(Mesh, word)}"));
                continue;
            }
            corners.Add(Corner(Rounded(Three(word) ?? throw new ArtException($"`{words.Text}`: `{word}` is no corner: x,y,z or v12")), 0.00011f, near => near >= 0 ? edit.Weights(near) : null));
        }
        if (corners.Distinct().Count() < corners.Count) throw new ArtException($"`{words.Text}`: two corners are at one place");
        if (Normal(edit, corners) == Vector3.Zero) throw new ArtException($"`{words.Text}`: its corners are on one line");

        // Which way round: as the faces at its open edges run, each along its edge against them.
        var said = "";
        var (against, along, sides) = (0, 0, new List<int>());
        for (var i = 0; i < corners.Count; i++)
        {
            var (a, b) = (corners[i], corners[(i + 1) % corners.Count]);
            edit.EdgeFaces(a, b, sides);
            if (sides.Count != 1) continue;
            if (edit.HasDirectedEdge(sides[0], a, b)) along++; else against++;
        }
        var turned = turn == "out" && along > against;
        if (turned) said += ", turned round to face as its neighbours do";
        else if (turn == "out" && along + against == 0) said += ", facing as told: no open edge borders it";
        else if (along > 0) said += $", against {(against > 0 ? "some of " : "")}its neighbours{(turn == "keep" ? " as told" : ": they do not agree")}";

        // A bent one is cut by the engine: say where, or do it as told.
        var pieces = new List<int[]> { Enumerable.Range(0, corners.Count).ToArray() };
        var normal = Normal(edit, corners);
        var bent = corners.Max(v => Vector3.Dot(edit.Position(v), normal)) - corners.Min(v => Vector3.Dot(edit.Position(v), normal));
        if (words["diagonal"] is { } diagonal)
        {
            if (corners.Count != 4) throw new ArtException($"`{words.Text}`: a diagonal is for four corners");
            pieces = diagonal switch { "1-3" or "3-1" => [[0, 1, 2], [0, 2, 3]], "2-4" or "4-2" => [[0, 1, 3], [1, 2, 3]], _ => throw new ArtException($"`{words.Text}`: diagonal is 1-3 or 2-4, by the order of the corners") };
        }
        else if (corners.Count > 3 && bent > 0.0003f)
        {
            int[] order = turned ? [.. Enumerable.Range(0, corners.Count).Reverse()] : [.. Enumerable.Range(0, corners.Count)];
            var cuts = MeshImporter.Triangulate([.. order.Select(k => edit.Position(corners[k]))], [.. Enumerable.Range(0, order.Length)], turned ? -normal : normal)
                .SelectMany(t => new[] { (t.Item1, t.Item2), (t.Item2, t.Item3), (t.Item3, t.Item1) }).Select(e => (A: order[e.Item1], B: order[e.Item2]))
                .Where(e => Math.Abs(e.A - e.B) != 1 && Math.Abs(e.A - e.B) != corners.Count - 1).Select(e => $"{Math.Min(e.A, e.B) + 1}-{Math.Max(e.A, e.B) + 1}").Distinct();
            said += FormattableString.Invariant($", bent by {bent * 1000f:0.#} mm and cut {string.Join(", ", cuts)}{(corners.Count == 4 ? " (or say diagonal=)" : "")}");
        }

        // Like a face it touches, else like the last of that part, else like the nearest.
        var part = words["part"];
        var parts = Mesh.Groups.SelectMany(g => g.Faces.Select(_ => g.Part ?? "")).ToArray();
        var known = part != null && Array.IndexOf(parts, part) >= 0;
        var middle = corners.Aggregate(Vector3.Zero, (sum, v) => sum + edit.Position(v)) / corners.Count;
        var like = corners.SelectMany(v => edit.VertexFaces(v)).Where(f => f < parts.Length && (!known || parts[f] == part)).GroupBy(f => f).OrderByDescending(g => g.Count()).Select(g => g.Key).DefaultIfEmpty(-1).First();
        if (like < 0) like = known ? Array.LastIndexOf(parts, part) : Choice.Nearest(Mesh, [.. Mesh.Faces], middle).Face;
        var (tone, _) = Tone(words);
        var value = MeshFile.RoundTone(tone ?? (like >= 0 ? edit.CornerTones(like).Average() : MeshFile.DefaultTone));
        var made = new List<int>();
        void Make(IReadOnlyList<int> all, bool round)
        {
            foreach (var piece in pieces)
            {
                var its = piece.Select(k => all[k]);
                made.Add(edit.AddFace(like, [.. round ? its.Reverse() : its], [.. piece.Select(_ => value)]));
            }
        }
        Make(corners, turned);
        if (words.On("both"))
        {
            var across = 2f * MeshMiddle.Of(Mesh.Vertices);
            var twins = corners.Select(v => Corner(Rounded(edit.Position(v) with { X = across - edit.Position(v).X }), 0.0006f, _ => Turned(edit.Weights(v)))).ToList();
            if (twins.ToHashSet().SetEquals(corners)) said += ", its own twin: it lies across the middle";
            else if (twins.Distinct().Count() < twins.Count) throw new ArtException($"`{words.Text}`: mirrored, two of its corners fall on one vertex");
            else Make(twins, !turned);
        }
        Commit(edit, made, $"{Of(made.Count, "faces")} added{said}");
        if (gradient != null) Change(Only(_last), f => f.WithColour(gradient, [.. f.Vertices.Select((_, k) => f.CornerTone(k))]));
        if (part != null && !known)
        {
            // It goes to the end, into a group of its own.
            Part(new Words { Text = words.Text, What = { "last" }, Options = { ["to"] = part } });
            Said.RemoveAt(Said.Count - 1);
            _took = [];
            _last = [.. Enumerable.Range(Mesh.FaceCount - made.Count, made.Count)];
        }
    }

    // ---- a hole ----

    private const float OnePlane = 0.002f;              // so little of a face past another's surface is only a line

    private void Fill(Words words)
    {
        var faces = Faces(words);
        var gradient = words["gradient"];
        if (gradient != null) CheckGradient(words, gradient);
        var (told, add) = Tone(words);
        var all = Mesh.Faces.ToArray();
        var edit = Begin();
        var (made, holes) = (new List<int>(), 0);
        var (left, on, outline) = (0, new HashSet<int>(), false);
        MeshRayTree? tree = null;
        var rims = Rim.Of(Mesh);
        // Open edges that lie on each other are a seam nobody welded: no hole, and what closed one would lie double or be nothing.
        var place = Blame.Weld(Mesh, []);
        static IEnumerable<(int A, int B)> Edges(Rim rim) => Enumerable.Range(0, rim.Faces.Length).Select(i => (rim.Vertices[i], rim.Vertices[(i + 1) % rim.Vertices.Length]));
        var lie = rims.SelectMany(Edges).GroupBy(e => MeshTopology.Key(place[e.A], place[e.B])).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        var loose = new HashSet<int>();
        var planes = new List<(string Name, int Face)>();
        foreach (var rim in rims)
        {
            if (!rim.Closed || !rim.Faces.Any(f => faces[f])) continue;
            // Its open edges a -> b are b -> a of what closes it.
            int[] loop = [.. rim.Vertices.Reverse()];
            if (loop.Length < 3) continue;
            if (Edges(rim).Where(e => lie.Contains(MeshTopology.Key(place[e.A], place[e.B]))).SelectMany(e => new[] { e.A, e.B }).ToArray() is { Length: > 0 } seam) { loose.UnionWith(seam); continue; }
            var points = loop.Select(edit.Position).ToArray();
            var normal = Normal(edit, loop);
            var middle = points.Aggregate(Vector3.Zero, (a, b) => a + b) / points.Length;
            var size = MathF.Sqrt(Enumerable.Range(0, points.Length).Aggregate(Vector3.Zero, (n, i) => n + Vector3.Cross(points[i], points[(i + 1) % points.Length])).Length());
            var off = normal != Vector3.Zero ? points.Max(p => MathF.Abs(Vector3.Dot(p - middle, normal))) : 1f;
            var flat = loop.Length == 3 || off < size * 0.05f;

            // The outline of a sheet is no hole: what closed it would be the sheet's own back.
            if (flat && rim.Faces.All(f => Vector3.Dot(Choice.Normal(Mesh, all[f]), normal) < -0.99f)) { outline = true; continue; }

            // Where its edge lies on another piece's surface or hardly past it, that edge draws a line there.
            // Is the rest of it out of sight, then it is better left open.
            var its = rim.Vertices.ToHashSet();
            var lies = Lies(all, its, rim);
            if (lies.Count > 0 && !words.On("buried") && !Seen(tree ??= Tree(all), points, middle, normal))
            {
                left++;
                on.UnionWith(lies);
                continue;
            }
            holes++;

            // In one plane with a neighbour it is a piece of that; else of the colour most of its edge has.
            var length = Edges(rim).Select(e => Vector3.Distance(Mesh.Vertices[e.A], Mesh.Vertices[e.B])).ToArray();
            string Most(Func<int, string> what) => Enumerable.Range(0, length.Length).GroupBy(i => what(rim.Faces[i])).MaxBy(g => g.Sum(i => length[i]))!.Key;
            var colour = Most(f => all[f].Gradient);
            bool Goes(int f) => normal != Vector3.Zero && Vector3.Dot(Choice.Normal(Mesh, all[f]), normal) > 0.999f;
            var of = rim.Faces.OrderByDescending(Goes).ThenByDescending(f => all[f].Gradient == colour).ThenByDescending(f => faces[f]).First();
            var goesOn = Goes(of);
            var tone = MeshFile.RoundTone(goesOn ? edit.CornerTones(of).Average() : MeshPlanes.Mean(Mesh, rim.Faces.Distinct().Where(f => all[f].Gradient == colour).Select(f => all[f])));
            float ToneOf(int v) => goesOn && Array.IndexOf(all[of].Vertices, v) is >= 0 and var k ? all[of].CornerTone(k) : tone;
            // And of the plane most of its edge has, where it hardly bends away from it.
            var plane = Most(f => all[f].Plane);
            var round = rim.Faces.Distinct().Where(f => all[f].Plane == plane).Aggregate(Vector3.Zero, (n, f) => n + Choice.Area(Mesh, all[f]));
            void Make(params int[] corners)
            {
                var f = edit.AddFace(of, corners, [.. corners.Select(ToneOf)]);
                if (!goesOn) edit.SetFacePlane(f, "");
                if (!goesOn && plane.Length > 0 && Vector3.Dot(Vector3.Normalize(round), Normal(edit, corners)) > 0.8f) planes.Add((plane, f));
                made.Add(f);
            }
            if (flat) { Make(loop); continue; }
            var centre = edit.AddVertex(middle);
            edit.SetWeights(centre, edit.Weights(loop.MinBy(v => Vector3.DistanceSquared(edit.Position(v), middle))));
            for (var i = 0; i < loop.Length; i++) Make(loop[i], loop[(i + 1) % loop.Length], centre);
        }
        var where = left == 0 ? "" : $"{Of(left, "holes")} left open: nobody sees {(left == 1 ? "it" : "them")}, and an edge lies in the plane of faces:{string.Join(',', on.Order().Take(8))}, where it would show as a line (buried=on closes {(left == 1 ? "it" : "them")} all the same)";
        var weld = loose.Count == 0 ? "" : $"no hole {Where.Of(Mesh, loose)}: {Of(loose.Count, "vertices")} at its edge lie on others and are not welded. First `weld points {Near(loose)}`, then `fill` what is still open";
        // Out of sight at rest says nothing of a mesh that moves, and whoever asks for nothing else means just this one.
        if (made.Count == 0 && left > 0 && loose.Count == 0 && Bones.Count > 0)
        {
            words.Options["buried"] = "on";
            Fill(words);
            Doubts.Add($"nobody sees {(left == 1 ? "that hole" : "those holes")} at rest, and an edge lies in the plane of faces:{string.Join(',', on.Order().Take(8))}: closed all the same, for a clip may show {(left == 1 ? "it" : "them")}; look there for a line");
            return;
        }
        if (made.Count == 0 && !rims.Exists(r => r.Faces.Any(f => faces[f]))) throw Idle(words, "these faces border no hole", Numbers(faces));
        if (made.Count == 0) throw new ArtException($"`{words.Text}`: {(loose.Count > 0 ? weld : left > 0 ? where : outline ? "that is the outline of a sheet, no hole; `thicken` gives it a back and walls" : "these faces border no hole that has a closed rim")}");
        if (loose.Count > 0) Doubts.Add(weld);
        if (words["to"] is { Length: > 0 } to) MeshPlanes.Assign(edit, made, to);
        else foreach (var its in planes.GroupBy(p => p.Name)) MeshPlanes.Assign(edit, its.Select(p => p.Face), its.Key);
        if (gradient != null || told != null)
            foreach (var f in made)
            {
                var tones = edit.CornerTones(f).Average();
                edit.SetFaceColour(f, gradient ?? edit.FaceGradient(f), MeshFile.RoundTone(Math.Clamp(told is { } t ? add ? tones + t : t : tones, 0f, 1f)));
            }
        Commit(edit, made, $"{Of(made.Count, "faces")} made to close {(holes == 1 ? "a hole" : $"{holes} holes")}{(left > 0 ? "; " + where : "")}");
    }

    // The faces of other pieces on whose surface an edge of a rim lies along its whole length.
    private List<int> Lies(MeshFace[] all, HashSet<int> its, Rim rim)
    {
        var places = its.Select(v => Mesh.Vertices[v]).ToHashSet();
        var others = Enumerable.Range(0, all.Length).Where(f => !all[f].Vertices.Any(v => (uint)v >= (uint)Mesh.Vertices.Count || places.Contains(Mesh.Vertices[v]))).ToHashSet();
        var found = new List<int>();
        for (var i = 0; i < rim.Vertices.Length; i++)
        {
            var (a, b) = (Mesh.Vertices[rim.Vertices[i]], Mesh.Vertices[rim.Vertices[(i + 1) % rim.Vertices.Length]]);
            var under = new List<int>();
            foreach (var t in (float[])[0.1f, 0.5f, 0.9f])
            {
                var (face, far) = Choice.Nearest(Mesh, all, Vector3.Lerp(a, b, t), others.Contains);
                if (far > OnePlane) { under.Clear(); break; }
                // Along it, not through it.
                if (MathF.Abs(Vector3.Dot(Vector3.Normalize(b - a), Choice.Normal(Mesh, all[face]))) > 0.1f) { under.Clear(); break; }
                under.Add(face);
            }
            found.AddRange(under);
        }
        return found;
    }

    private MeshRayTree Tree(MeshFace[] all, bool[]? only = null)
    {
        var (corners, of) = (new List<int>(), new List<int>());
        for (var f = 0; f < all.Length; f++)
        {
            if (only is { } its && !its[f] || !MeshFile.IsFaceUsable(all[f], Mesh.Vertices.Count) || Choice.Normal(Mesh, all[f]) is var normal && normal == Vector3.Zero) continue;
            foreach (var (a, b, c) in MeshImporter.Triangulate(Mesh.Vertices, all[f].Vertices, normal))
            {
                corners.AddRange([all[f].Vertices[a], all[f].Vertices[b], all[f].Vertices[c]]);
                of.Add(f);
            }
        }
        return new MeshRayTree(Mesh.Vertices, corners, of);
    }

    // Whether anyone sees what would close a rim, from its front and past everything else.
    private static bool Seen(MeshRayTree tree, Vector3[] points, Vector3 middle, Vector3 normal)
    {
        for (var i = 0; i < points.Length; i++)
            foreach (var (out_, along) in ((float, float)[])[(0f, 0f), (0.5f, 0.5f), (0.8f, 0.05f), (0.8f, 0.5f), (0.8f, 0.95f)])
            {
                var at = Vector3.Lerp(middle, Vector3.Lerp(points[i], points[(i + 1) % points.Length], along), out_);
                foreach (var way in MeshBacks.Views)
                    if ((normal == Vector3.Zero || Vector3.Dot(way, normal) > 0.05f) && !tree.Raycast(at + way * 1e-4f, way, 100f, out _, out _)) return true;
            }
        return false;
    }

    // ---- a thickness ----

    // A sheet gets a reverse so far behind it, everywhere as far, and walls where it ends.
    private void Thicken(Words words)
    {
        var faces = Faces(words);
        var by = words.Number("by") ?? throw new ArtException($"`{words.Text}`: thicken needs by=0.01, metres behind the faces (by=-0.01: in front of them)");
        if (MathF.Abs(by) < 0.0002f) throw new ArtException($"`{words.Text}`: by={words["by"]} is thinner than the file can hold (metres)");
        var gradient = words["gradient"];
        if (gradient != null) CheckGradient(words, gradient);
        var (tone, add) = Tone(words);
        var deep = words.Number("rim");
        if (deep is <= 0f) throw new ArtException($"`{words.Text}`: rim= is how deep the back goes from the open edge, in metres");
        if (deep != null && by < 0f) throw new ArtException($"`{words.Text}`: rim= is a back's, so by= is more than 0");
        var place = Blame.Weld(Mesh, []);
        var all = Mesh.Faces.ToArray();
        var edit = Begin();
        var chosen = Numbers(faces).Where(edit.IsFaceLive).ToList();

        // A reverse that is there already lies at the same place: the new one takes its colour and it goes.
        string Key(int f) => string.Join(' ', all[f].Vertices.Select(v => place[v]).Order());
        var same = Enumerable.Range(0, all.Length).Where(edit.IsFaceLive).GroupBy(Key).ToDictionary(g => g.Key, g => g.ToArray());
        var (reverse, gone) = (new Dictionary<int, int>(), new HashSet<int>());
        foreach (var f in chosen)
        {
            if (gone.Contains(f)) continue;
            foreach (var other in same[Key(f)])
                if (other != f && !reverse.ContainsKey(other) && Vector3.Dot(Choice.Normal(Mesh, all[f]), Choice.Normal(Mesh, all[other])) < 0f) { reverse[f] = other; gone.Add(other); }
        }
        chosen.RemoveAll(gone.Contains);
        // Walls and a back of these names from before: the new ones take their place, on the sides these faces are of.
        var middle = MeshMiddle.Of(Mesh.Vertices);
        int Side(int f) => Choice.Middle(Mesh, all[f]).X - middle is var x && MathF.Abs(x) < 1e-4f ? 0 : MathF.Sign(x);
        var before = 0;
        foreach (var option in new[] { "wall", "back" })
        {
            if (words[option] is not { } name) continue;
            if (name.Length == 0 || chosen.Exists(f => all[f].Plane == name)) throw new ArtException($"`{words.Text}`: {option}={name}: {(name.Length == 0 ? "a name comes after it" : "that is the plane of the faces themselves")}");
            var where = chosen.Select(Side).ToHashSet();
            for (var f = 0; f < all.Length; f++) if (all[f].Plane == name && edit.IsFaceLive(f) && where.Contains(Side(f)) && gone.Add(f)) before++;
        }

        // How far a place goes: so far that each face at it moves by the thickness, at a sharp bend no more than twice.
        var normals = new Dictionary<int, Vector3>();
        var at = new Dictionary<int, List<Vector3>>();
        foreach (var f in chosen)
        {
            var normal = Choice.Normal(Mesh, all[f]);
            var v = all[f].Vertices;
            for (var k = 0; k < v.Length; k++)
            {
                var (to, from) = (Mesh.Vertices[v[(k + 1) % v.Length]] - Mesh.Vertices[v[k]], Mesh.Vertices[v[(k + v.Length - 1) % v.Length]] - Mesh.Vertices[v[k]]);
                var angle = to.LengthSquared() > 1e-14f && from.LengthSquared() > 1e-14f ? MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(to), Vector3.Normalize(from)), -1f, 1f)) : 0f;
                normals[place[v[k]]] = normals.GetValueOrDefault(place[v[k]]) + normal * angle;
                if (!at.TryGetValue(place[v[k]], out var list)) at[place[v[k]]] = list = [];
                list.Add(normal);
            }
        }
        foreach (var (p, sum) in normals.ToArray())
        {
            var way = sum.LengthSquared() > 1e-12f ? Vector3.Normalize(sum) : Vector3.Zero;
            normals[p] = way / Math.Clamp(at[p].Average(n => Vector3.Dot(n, way)), 0.5f, 1f);
        }

        var edges = new Dictionary<(int, int), List<int>>();
        for (var f = 0; f < all.Length; f++)
            if (edit.IsFaceLive(f) && !gone.Contains(f))
                for (var k = 0; k < all[f].Vertices.Length; k++)
                {
                    var key = MeshTopology.Key(place[all[f].Vertices[k]], place[all[f].Vertices[(k + 1) % all[f].Vertices.Length]]);
                    if (!edges.TryGetValue(key, out var list)) edges[key] = list = [];
                    list.Add(f);
                }

        // The new layer has vertices of its own: the reverse, or the front where it grows forward.
        var twin = new Dictionary<int, int>();
        int Twin(int v)
        {
            if (twin.TryGetValue(v, out var there)) return there;
            there = edit.AddVertex(Rounded(edit.Position(v) - normals[place[v]] * by));
            edit.SetWeights(there, edit.Weights(v));
            return twin[v] = there;
        }
        var (made, walls, rim, on) = (new List<int>(), new List<int>(), new List<(int A, int B, int Face, float ToneA, float ToneB)>(), 0);
        var set = chosen.ToHashSet();
        var kept = 0;
        foreach (var f in chosen)
        {
            var (v, tones) = (all[f].Vertices, edit.CornerTones(f));
            for (var k = 0; k < v.Length; k++)
            {
                var next = (k + 1) % v.Length;
                var its = edges[MeshTopology.Key(place[v[k]], place[v[next]])];
                if (its.Count == 1) rim.Add((v[k], v[next], f, tones[k], tones[next]));
                else if (its.Exists(o => !set.Contains(o))) on++;
            }
        }
        if (deep != null && rim.Count == 0) throw new ArtException($"`{words.Text}`: nothing of these ends, so there is no rim");
        // How far a vertex is from the open edge, and where the back ends between two of them.
        var depths = new Dictionary<int, float>();
        float From(int v)
        {
            if (!depths.TryGetValue(v, out var far)) depths[v] = far = rim.Min(r => Vector3.Distance(Choice.OnLine(Mesh.Vertices[v], Mesh.Vertices[r.A], Mesh.Vertices[r.B]), Mesh.Vertices[v]));
            return far;
        }
        var ends = new Dictionary<(int, int), int>();
        int End(int a, int b, float t)
        {
            var key = MeshTopology.Key(a, b);
            if (ends.TryGetValue(key, out var there)) return there;
            var (pa, pb) = (Mesh.Vertices[a] - normals[place[a]] * by, Mesh.Vertices[b] - normals[place[b]] * by);
            there = edit.AddVertex(Rounded(Vector3.Lerp(pa, pb, t)));
            edit.SetWeights(there, MeshFile.LerpWeights(edit.Weights(a), edit.Weights(b), t));
            return ends[key] = there;
        }
        // A bent face is split over the same corners in both layers: else each is drawn over another line across, and one comes
        // through the other.
        var cuts = MeshBent.Find(edit, chosen, MeshMiddle.Of(Mesh.Vertices), out var furthest);
        var split = 0;
        foreach (var f in chosen)
        {
            var (corners, front) = (all[f].Vertices, edit.CornerTones(f));
            if (deep is { } most && Array.TrueForAll(corners, c => From(c) >= most)) { gone.Remove(reverse.GetValueOrDefault(f, -1)); continue; }
            var lit = reverse.GetValueOrDefault(f, f);
            float Shade(int c) => MeshFile.RoundTone((lit == f ? front[Array.IndexOf(corners, c)] : all[lit].CornerTone(Math.Max(0, Array.FindIndex(all[lit].Vertices, o => place[o] == place[c])))) is var own && tone is { } said ? add ? own + said : said : own);
            var had = made.Count;
            var cut = cuts.GetValueOrDefault(f);
            foreach (var piece in cut ?? [[.. Enumerable.Range(0, corners.Length)]])
            {
                int[] v = [.. piece.Select(k => corners[k])];
                var (its, shades) = (new List<int>(), new List<float>());
                for (var k = 0; k < v.Length; k++)
                {
                    var (a, b) = (v[k], v[(k + 1) % v.Length]);
                    if (deep is not { } depth) { its.Add(by > 0f ? Twin(a) : a); shades.Add(Shade(a)); continue; }
                    if (From(a) <= depth) { its.Add(Twin(a)); shades.Add(Shade(a)); }
                    if (From(a) <= depth == From(b) <= depth) continue;
                    var t = (depth - From(a)) / (From(b) - From(a));
                    its.Add(End(a, b, t));
                    shades.Add(MeshFile.RoundTone(Shade(a) + (Shade(b) - Shade(a)) * t));
                }
                if (its.Count < 3) continue;
                its.Reverse();
                shades.Reverse();
                var back = edit.AddFace(lit, [.. its], [.. shades], after: false);
                if (lit == f) edit.SetFacePlane(back, "");
                if (gradient != null) edit.SetFaceGradient(back, gradient);
                made.Add(back);
            }
            if (made.Count == had) continue;
            kept++;
            if (by < 0f) edit.SetFace(f, [.. corners.Select(Twin)], front);
            if (cut == null) continue;
            MeshBent.Split(edit, f, cut);
            split++;
        }
        foreach (var (a, b, f, toneA, toneB) in rim)
        {
            int[] corners = by > 0f ? [b, a, Twin(a), Twin(b)] : [Twin(b), Twin(a), a, b];
            var wall = edit.AddFace(f, corners, [toneB, toneA, toneA, toneB], after: false);
            edit.SetFacePlane(wall, "");
            walls.Add(wall);
        }
        var backs = made.ToArray();
        int[] sides = [.. walls, .. MeshBent.SplitAll(edit, walls, middle, out var others, out var far)];
        made.AddRange(sides);
        foreach (var edge in Mesh.SharpEdges)
            if (twin.TryGetValue(edge.A, out var a) && twin.TryGetValue(edge.B, out var b) && a != b) edit.SetSharp(a, b, true);
        foreach (var (a, b, _, _, _) in rim) { edit.SetSharp(a, b, true); edit.SetSharp(Twin(a), Twin(b), true); }
        foreach (var f in gone) edit.RemoveFace(f);
        var named = "";
        foreach (var (option, its) in new[] { ("wall", sides), ("back", backs) })
            if (words[option] is { } name && its.Length > 0) named += $"; plane {name}: {MeshPlanes.Assign(edit, its.Distinct().Where(edit.IsFaceLive), name)}";
        Commit(edit, made, FormattableString.Invariant($"{Of(chosen.Count, "faces")} {MathF.Abs(by) * 1000f:0.#} mm thick, {rim.Count} walls at the open edges{(deep is { } rimmed ? $", a back behind {kept} of them, {rimmed * 1000f:0.#} mm deep" : "")}")
            + (gone.Count > before ? $", {Of(gone.Count - before, "faces")} gone that lay there as a reverse" : "") + (before > 0 ? $", in the place of {Of(before, "faces")} of before" : "") + (rim.Count == 0 ? ": nothing of it ends, so its inside is closed off and nobody sees it" : "")
            + (on > 0 ? $"; at {on} edges the sheet goes on into faces that were not named: the new layer ends open there" : "") + named + MeshBent.Say(split + others, MathF.Max(furthest, far)));
    }
}
