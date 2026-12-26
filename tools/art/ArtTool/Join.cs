//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Two pieces of a mesh made one:
//
//      join <faces of a piece> to <faces>      the piece's open edge onto edges of the other, open or not: which vertex of the
//           [within=m] [moves=first|to|both]   ring goes to which of the other's is found for the whole ring at once (Fit), where
//           [weights=mean|first|to]            the other has none its edge is cut, where the ring has fewer its faces take
//           [seam=sharp|soft] [both=on]        the other's. The faces under it go. What is too far away stays open.
//      weld <what> [within=m] [weights=...]    vertices that are at one place already
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class Steps
{
    private const int Tried = 5;                        // places of the other side looked at for each vertex of a ring

    // Where a ring's vertex may go: a vertex of the other side (B -1), or a place on its edge A B. Off: it stays.
    private readonly record struct Landing(int A, int B, float T, Vector3 At, float Cost)
    {
        public bool Stays => A < 0;
        public bool Is(Landing other) => A == other.A && B == other.B && T == other.T;
    }

    // bridge <faces> to <faces>: a band between their two open edges, both as they are: a head on a neck of other corners.
    private void Bridge(Words words)
    {
        var split = words.What.FindIndex(w => w.Equals("to", StringComparison.OrdinalIgnoreCase));
        var there = split >= 0 ? string.Join(' ', words.What.Skip(split + 1)) : Choice.Terms(words["to"] ?? "");
        if (split >= 0) words.What.RemoveRange(split, words.What.Count - split);
        if (words.What.Count == 0 || there.Length == 0) throw new ArtException($"`{words.Text}`: bridge <faces round one open edge> to <faces round the other>, as `bridge part:head to bone:Neck`");
        if (words["gradient"] is { } colour) CheckGradient(words, colour);
        var (tone, add) = Tone(words);
        var all = Rim.Of(Mesh).Where(r => r.Closed && r.Vertices.Length > 2).Select(r => r with { Vertices = r.Vertices[^1] == r.Vertices[0] ? r.Vertices[..^1] : r.Vertices }).ToArray();
        bool Mostly(Rim r, bool[] of) => r.Faces.Count(f => of[f]) * 2 > r.Faces.Length;
        var from = Ends([.. words.What]);
        var took = (_took, _points);
        var onto = Ends(there.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        (_took, _points) = took;
        float Apart(Rim a, Rim b) => a.Vertices.Average(v => b.Vertices.Min(o => Vector3.Distance(Mesh.Vertices[v], Mesh.Vertices[o]))) + b.Vertices.Average(v => a.Vertices.Min(o => Vector3.Distance(Mesh.Vertices[v], Mesh.Vertices[o])));
        var pairs = from.SelectMany(a => onto.Where(b => b.Vertices.Intersect(a.Vertices).Count() == 0).Select(b => (A: a, B: b))).OrderBy(p => Apart(p.A, p.B)).ToList();
        if (pairs.Count == 0) throw new ArtException($"`{words.Text}`: both name the same open edge");
        var chosen = new List<(Rim A, Rim B)> { pairs[0] };
        if (words.On("both"))
        {
            var middle = MeshMiddle.Of(Mesh.Vertices);
            var mirrored = pairs[0].A.Vertices.Select(v => Mesh.Vertices[v] with { X = 2f * middle - Mesh.Vertices[v].X }).ToArray();
            float Off(Rim r) => mirrored.Average(p => r.Vertices.Min(v => Vector3.Distance(Mesh.Vertices[v], p)));
            // The other side needn't be named, as in other steps.
            var twin = all.Where(r => r.Vertices.Intersect(pairs[0].A.Vertices).Count() == 0).MinBy(Off);
            if (twin == null || Off(twin) > SizeOf(pairs[0].A) * 0.2f) OneSide(words, "no open edge on the other side is like this one");
            else if (all.Where(r => r != twin && !chosen.Exists(c => c.B == r || c.A == r)).MinBy(r => Apart(twin, r)) is { } second) chosen.Add((twin, second));
            else OneSide(words, "on the other side there is nothing to bridge to");
        }
        MeshFace[] faces = [.. Mesh.Faces];
        var edit = Begin();
        var (made, said) = (new List<int>(), new List<string>());
        foreach (var (a, b) in chosen)
        {
            var like = a.Faces.GroupBy(f => faces[f].Gradient).MaxBy(g => g.Count())!;
            var its = MeshPlanes.Mean(Mesh, like.Select(f => faces[f]));
            var value = MeshFile.RoundTone(Math.Clamp(tone is { } t ? add ? its + t : t : its, 0f, 1f));
            var band = MeshForm.Band(edit, a.Vertices, b.Vertices, like.First(), value);
            foreach (var f in band) edit.SetFaceColour(f, words["gradient"] ?? like.Key, value);
            if (words["name"] is { Length: > 0 } name) MeshPlanes.Assign(edit, band, name, words["gradient"], value);
            made.AddRange(band);
            said.Add(FormattableString.Invariant($"a band of {Of(band.Length, "faces")} between an edge of {a.Vertices.Length} corners and one of {b.Vertices.Length}, {Apart(a, b) * 50f:0.#} cm apart"));
        }
        Commit(edit, made, string.Join("; the other side: ", said));

        // `edge:x,y,z`: of the open edges round these faces, or of all where none are named, the one nearest there.
        Rim[] Ends(string[] what)
        {
            var places = what.Where(t => t.StartsWith("edge:", StringComparison.OrdinalIgnoreCase)).ToArray();
            string[] named = [.. what.Except(places)];
            var its = named.Length > 0 ? Meant(words, named) : null;
            var rims = its == null ? all : [.. all.Where(r => Mostly(r, its))];
            if (rims.Length == 0) throw new ArtException($"`{words.Text}`: {(its == null ? "the mesh" : string.Join(' ', named))} has no open edge that goes round; `look` with numbers=true shows the open ones blue, `delete` opens a closed end");
            if (places.Length == 0) return rims;
            if (places.Length > 1 || Three(places[0][5..]) is not { } at) throw new ArtException($"`{words.Text}`: `{string.Join(' ', places)}`: one place, edge:x,y,z, is the open edge nearest to it");
            float Far(Rim r) => Enumerable.Range(0, r.Vertices.Length).Min(k => Vector3.Distance(at, Choice.OnLine(at, Mesh.Vertices[r.Vertices[k]], Mesh.Vertices[r.Vertices[(k + 1) % r.Vertices.Length]])));
            var nearest = rims.MinBy(Far)!;
            if (its == null) (_took, _points) = ([.. nearest.Faces.Distinct()], []);
            var middle = nearest.Vertices.Aggregate(Vector3.Zero, (sum, v) => sum + Mesh.Vertices[v]) / nearest.Vertices.Length;
            middle = new(MathF.Round(middle.X, 3) + 0f, MathF.Round(middle.Y, 3) + 0f, MathF.Round(middle.Z, 3) + 0f);     // no "-0"
            _besides += FormattableString.Invariant($"; {places[0]} is the edge of {nearest.Vertices.Length} corners round {middle.X:0.###},{middle.Y:0.###},{middle.Z:0.###}, {Far(nearest) * 100f:0.#} cm from there");
            return [nearest];
        }
    }

    private void Join(Words words)
    {
        var split = words.What.FindIndex(w => w.Equals("to", StringComparison.OrdinalIgnoreCase));
        var there = split >= 0 ? string.Join(' ', words.What.Skip(split + 1)) : Choice.Terms(words["to"] ?? "");
        if (split >= 0) words.What.RemoveRange(split, words.What.Count - split);
        if (words.What.Count == 0 || there.Length == 0) throw new ArtException($"`{words.Text}`: join <faces of the piece that comes> to <faces of what it is joined to>, as `join bone:LeftEar to bone:Head skin*`");
        var moves = OneOf(words, "moves", "first", "to", "both");
        var weights = OneOf(words, "weights", "mean", "first", "to");
        var sharp = OneOf(words, "seam", "sharp", "soft") == "sharp";
        var chosen = Meant(words, words.What);
        var took = (_took, _points);
        var to = Meant(words, there.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        (_took, _points) = took;

        var pieces = Pieces();
        var its = Numbers(chosen).Select(f => pieces[f]).ToHashSet();
        // A piece is all that hangs together; of one piece only what is named.
        bool Comes(int f, HashSet<int> of) => of.Contains(pieces[f]);
        var whole = Enumerable.Range(0, to.Length).Any(f => to[f] && !Comes(f, its));
        var onto = whole ? [.. to.Select((t, f) => t && !Comes(f, its))] : to.Select((t, f) => t && !chosen[f]).ToArray();
        if (!onto.Contains(true)) throw new ArtException($"`{words.Text}`: `{there}` names nothing beside the piece itself");
        var all = Rim.Of(Mesh);
        var rims = all.Where(r => r.Faces.Count(f => whole ? Comes(f, its) : chosen[f]) * 2 > r.Faces.Length).ToArray();
        if (rims.Length == 0) throw new ArtException($"`{words.Text}`: these faces have no open edge to join; `extrude` or `delete` makes one");

        var edit = Begin();
        var (left, said) = (new HashSet<int>(), new List<string>());
        var first = Nearest(rims, onto);
        One(first, onto);
        if (words.On("both"))
        {
            var middle = MeshMiddle.Of(Mesh.Vertices);
            var mirrored = first.Vertices.Select(v => Mesh.Vertices[v] with { X = 2f * middle - Mesh.Vertices[v].X }).ToArray();
            float Off(Rim rim) => mirrored.Average(p => rim.Vertices.Min(v => Vector3.Distance(Mesh.Vertices[v], p)));
            var twin = all.Where(r => r != first && r.Vertices.Intersect(first.Vertices).Count() == 0).OrderBy(Off).FirstOrDefault();
            if (twin == null || Off(twin) > SizeOf(first) * 0.2f) OneSide(words, "no open edge on the other side is like this one");
            else
            {
                var beside = twin.Faces.Select(f => pieces[f]).ToHashSet();
                One(twin, [.. Alike(onto).Select((t, f) => t && !(whole ? Comes(f, beside) : twin.Faces.Contains(f)))]);
            }
        }
        Commit(edit, left, string.Join("; the other side: ", said));

        Rim Nearest(Rim[] of, bool[] target)
        {
            var points = Used(target).Select((u, v) => (u, v)).Where(x => x.u).Select(x => Mesh.Vertices[x.v]).ToArray();
            return of.MinBy(r => r.Vertices.Select(v => points.Min(p => Vector3.DistanceSquared(p, Mesh.Vertices[v]))).Order().Take(Math.Max(r.Vertices.Length / 2, 2)).Sum())!;
        }

        void One(Rim rim, bool[] target)
        {
            var within = words.Number("within") ?? SizeOf(rim) * 0.22f;
            // Tried first: a ring over the middle of the other side has to close there, else only that one's open edges are
            // meant, or one of its vertices was a little too far.
            (float Within, bool Open)[] ways = words["within"] != null ? [(within, false), (within, true)] : [(within, false), (within * 1.5f, false), (within, true)];
            var found = ways.FirstOrDefault(w => Fit(edit, rim, target, w.Within, w.Open) is var tried && tried.Count(l => !l.Stays) > 1 && Closes(Begin(), rim, target, tried));
            // One that is itself open there, or lies on them for a part only: as far as it goes.
            if (found == default && words.On("open"))
                found = ways.Reverse().Select(w => (Way: w, On: Fit(edit, rim, target, w.Within, w.Open) is var tried && tried.Count(l => !l.Stays) > 1 && Goes(Begin(), rim, target, tried) ? tried.Count(l => !l.Stays) : 0)).Where(w => w.On > 0).OrderByDescending(w => w.On).Select(w => w.Way).FirstOrDefault();
            if (found == default && Fit(edit, rim, target, within, false).Count(l => !l.Stays) > 1)
                throw new ArtException($"`{words.Text}`: its open edge would lie across the other side's faces without closing there; `look` at both with numbers=true, then name less of the other side, or cut an edge there first. `open=on` joins what does lie along their edges and leaves the rest open; `tuck <its points> behind <faces>` lays it under them instead");
            var fit = Fit(edit, rim, target, found == default ? within : found.Within, found.Open);
            var landed = fit.Where(l => !l.Stays).ToArray();
            if (landed.Length < 2)
            {
                var near = rim.Vertices.Min(v => Enumerable.Range(0, target.Length).Where(f => target[f] && edit.IsFaceLive(f)).SelectMany(edit.FaceVertices).Min(o => Vector3.Distance(edit.Position(o), edit.Position(v))));
                throw new ArtException(FormattableString.Invariant($"`{words.Text}`: the open edge ({Where.Of(Mesh, rim.Vertices)}) does not come within {within * 1000f:0} mm of an edge of `{there}`; the nearest vertex is {near * 1000f:0} mm away. Move it there, or say within="));
            }
            said.Add(Sew(edit, rim, target, fit, moves, weights, sharp, left, out _));
        }

        bool Goes(MeshEdit trial, Rim rim, bool[] target, Landing[] fit)
        {
            try { Sew(trial, rim, target, fit, moves, weights, sharp, [], out _); return true; }
            catch (ArtException) { return false; }
        }

        bool Closes(MeshEdit trial, Rim rim, bool[] target, Landing[] fit)
        {
            try { Sew(trial, rim, target, fit, moves, weights, sharp, [], out var enclosed); return enclosed; }
            catch (ArtException) { return false; }
        }
    }

    // Laid under another surface from inside: each vertex to the place nearest to it there, and so far behind. Of faces it is
    // their open edge, of each piece of them the one that lies nearest, and its like on the other side of the body.
    private void Tuck(Words words)
    {
        var split = words.What.FindIndex(w => w.Equals("behind", StringComparison.OrdinalIgnoreCase));
        if (split <= 0 || split == words.What.Count - 1) throw new ArtException($"`{words.Text}`: tuck <points or faces> behind <faces>, as `tuck part:neck behind part:collar`");
        var by = words.Number("by") ?? 0.001f;
        if (by is < 0f or > 0.1f) throw new ArtException($"`{words.Text}`: by={words["by"]} is metres behind the surface, 0.001 for a millimetre");
        var there = words.What.Skip(split + 1).ToArray();
        words.What.RemoveRange(split, words.What.Count - split);
        var onto = Meant(words, there);
        var faces = Faces(words, out var vertices);
        var all = Mesh.Faces.ToArray();
        // As a frame of a clip has it: what comes through there goes back, and each corner is laid at rest where that comes from.
        var moment = words["clip"];
        var (seen, how) = moment != null ? InPose(words, moment) : (Mesh, null);
        var normals = Outward(onto, seen);
        if (how != null)
        {
            var many = Of(vertices.Length, "vertices");
            var over = Used(onto);
            vertices = [.. vertices.Where(v => !over[v] && Out(seen, v, 0.05f) && !(Out(Mesh, v, 0.1f) && !Out(Mesh, v, 0.005f)))];
            if (vertices.Length == 0) throw Idle(words, $"none of these {many} comes through there in {moment}", Numbers(faces));
        }
        else if (!words.What.Exists(IsPoints))
        {
            var rims = Rim.Of(Mesh).Where(r => r.Faces.Count(f => faces[f]) * 2 > r.Faces.Length).ToArray();
            if (rims.Length == 0) throw new ArtException($"`{words.Text}`: these faces have no open edge to tuck; name points, as `tuck points near:... behind ..`");
            vertices = [.. Nearest(rims)];
        }
        var its = vertices.ToHashSet();
        // A row to be laid under something lies near it: one far off was named by mistake, and would drag its faces along.
        var most = words.Number("far") ?? MathF.Max(0.05f, 0.03f * Mesh.Vertices.Aggregate(Box.Empty, (box, v) => box.With(v)).Size.Y);
        var away = new List<(int Vertex, float Off)>();
        // A vertex is laid behind none of the faces it is a corner of.
        var far = 0f;
        Vector3 Behind(int v, Vector3 p)
        {
            var (face, off) = Choice.Nearest(seen, all, p, f => onto[f] && !all[f].Vertices.Any(its.Contains));
            if (face < 0) throw new ArtException($"`{words.Text}`: `{string.Join(' ', there)}` names no face beside these themselves");
            if (its.Contains(v)) far = MathF.Max(far, off);
            if (off > most) away.Add((v, off));
            // Behind as the surface is rounded there, so that a row laid under an edge between two faces comes through neither.
            var (corners, normal) = (all[face].Vertices, Choice.Normal(seen, all[face]));
            var at = Choice.OnFace(seen, all[face], p);
            var way = corners.Aggregate(Vector3.Zero, (sum, c) => sum + normals[c] / MathF.Max(Vector3.Distance(seen.Vertices[c], at), 1e-4f));
            way = way.LengthSquared() > 1e-12f ? Vector3.Normalize(way) : normal;
            return at - way * (by / MathF.Max(Vector3.Dot(way, normal), 0.5f));
        }
        // What goes along with soft= goes as far as the vertex it is nearest to, not onto the surface itself.
        var went = vertices.ToDictionary(v => v, v => (how == null ? Behind(v, Mesh.Vertices[v]) : Vector3.Transform(Behind(v, seen.Vertices[v]), how[v])) - Mesh.Vertices[v]);
        if (away.Count > 0)
            throw new ArtException(FormattableString.Invariant($"`{words.Text}`: {(away.Count == vertices.Length ? "all" : $"{away.Count} of its {vertices.Length}")} vertices lie more than {most * 100f:0.#} cm from {string.Join(' ', there)}, so nothing was moved: ")
                + string.Join(", ", away.OrderByDescending(a => a.Off).Take(8).Select(a => FormattableString.Invariant($"{a.Vertex} at {Mesh.Vertices[a.Vertex].X:0.###},{Mesh.Vertices[a.Vertex].Y:0.###},{Mesh.Vertices[a.Vertex].Z:0.###} {a.Off * 100f:0.#} cm")))
                + (away.Count > 8 ? $" and {away.Count - 8} more" : "") + FormattableString.Invariant($". Name the near ones alone; if these are meant, far={MathF.Ceiling(away.Max(a => a.Off) * 100f) / 100f:0.##}"));
        Place(words, faces, vertices, (v, p) => p + (went.TryGetValue(v, out var way) ? way : went[vertices.MinBy(o => Vector3.DistanceSquared(Mesh.Vertices[o], p))]), FormattableString.Invariant($"laid {by * 1000f:0.#} mm behind {string.Join(' ', there)}, from {far * 1000f:0.#} mm off at most{(how != null ? $", as {words["clip"]} has it" : "")}"));

        // Two feet are two pieces, or one with a leg between them: each has an edge of its own that is meant. One much farther off than
        // the nearest of all isn't, and is told.
        IEnumerable<int> Nearest(Rim[] rims)
        {
            var piece = Pieces(faces);
            var middle = MeshMiddle.Of(Mesh.Vertices);
            var its = rims.Select(r => (Rim: r, Piece: piece[r.Faces.First(f => faces[f])], Off: r.Vertices.Average(v => Choice.Nearest(Mesh, all, Mesh.Vertices[v], f => onto[f] && !faces[f]).Distance),
                Middle: r.Vertices.Aggregate(Vector3.Zero, (s, v) => s + Mesh.Vertices[v]) / r.Vertices.Length)).ToArray();
            var least = its.Min(r => r.Off);
            var best = its.GroupBy(r => r.Piece).Select(g => g.MinBy(r => r.Off)).ToArray();
            var meant = best.Where(r => r.Off <= MathF.Max(least * 3f, 0.05f)).ToList();
            foreach (var one in meant.ToArray())
                meant.AddRange(its.Where(r => !meant.Contains(r) && r.Off <= MathF.Max(one.Off * 1.5f, 0.005f) && Vector3.Distance(r.Middle, one.Middle with { X = 2f * middle - one.Middle.X }) < 0.02f));
            if (meant.Count > 1) _besides += $"; {meant.Count} open edges, one of each piece or side";
            var far = best.Except(meant).ToArray();
            if (far.Length > 0) Doubts.Add($"`{words.Text}`: {Steps.Of(far.Length, "pieces")} of these lie much farther off and stay: {string.Join("; ", far.Take(3).Select(r => FormattableString.Invariant($"near:{r.Middle.X:0.###},{r.Middle.Y:0.###},{r.Middle.Z:0.###},0.05, {r.Off * 100f:0.#} cm")))}: a step of their own, or `move` them there");
            return meant.SelectMany(r => r.Rim.Vertices).Distinct();
        }

        // Before the surface by so much at most, and over it, not beside its hem. What stands well before it at rest already lies outside,
        // below the hem, and doesn't come through.
        bool Out(MeshFile mesh, int v, float most)
        {
            var p = mesh.Vertices[v];
            var (face, off) = Choice.Nearest(mesh, all, p, f => onto[f]);
            if (face < 0 || off > most) return false;
            var ahead = Vector3.Dot(p - Choice.OnFace(mesh, all[face], p), Choice.Normal(mesh, all[face]));
            return ahead > -by * 0.5f && (off < 0.001f || ahead > off * 0.9f);
        }
    }

    // The mesh as a clip has it at a frame, `run:12`, and for each vertex the way back to rest.
    private (MeshFile Seen, Matrix4x4[] Back) InPose(Words words, string moment)
    {
        var colon = moment.LastIndexOf(':');
        if (colon <= 0 || !Text.Number(moment[(colon + 1)..], out var frame) || Posed == null) throw new ArtException($"`{words.Text}`: clip={moment} is a clip and its frame, clip=run:12");
        var skin = Posed(moment[..colon], frame);
        var (points, back) = (new Vector3[Mesh.Vertices.Count], new Matrix4x4[Mesh.Vertices.Count]);
        for (var v = 0; v < points.Length; v++)
        {
            var (sum, all) = (new Matrix4x4(), 0f);
            foreach (var w in Mesh.WeightsOf(v) ?? []) if (skin.TryGetValue(w.Bone, out var m)) (sum, all) = (sum + m * w.Weight, all + w.Weight);
            sum = all > 0f ? sum * (1f / all) : Matrix4x4.Identity;
            points[v] = Vector3.Transform(Mesh.Vertices[v], sum);
            if (!Matrix4x4.Invert(sum, out back[v])) back[v] = Matrix4x4.Identity;
        }
        return (Mesh.WithVertices(points), back);
    }

    private bool[] Meant(Words words, IEnumerable<string> what)
    {
        var its = new Words { Text = words.Text, Verb = words.Verb };
        its.What.AddRange(what);
        return Faces(its);
    }

    private static string OneOf(Words words, string option, params string[] allowed) =>
        words[option] is not { } given ? allowed[0] : allowed.FirstOrDefault(a => a.Equals(given, StringComparison.OrdinalIgnoreCase)) ?? throw new ArtException($"`{words.Text}`: {option} is {string.Join(", ", allowed[..^1])} or {allowed[^1]}");

    private float SizeOf(Rim rim) => rim.Vertices.Aggregate(Box.Empty, (box, v) => box.With(Mesh.Vertices[v])).Size.Length();

    // Which piece each face is of: all that hangs together by a vertex. of: these faces alone.
    private int[] Pieces(bool[]? of = null)
    {
        var root = Enumerable.Range(0, Mesh.Vertices.Count).ToArray();
        int Root(int v) { while (root[v] != v) v = root[v] = root[root[v]]; return v; }
        var faces = Mesh.Faces.ToArray();
        foreach (var face in faces.Where((f, i) => (of == null || of[i]) && MeshFile.IsFaceUsable(f, root.Length))) foreach (var v in face.Vertices) root[Root(v)] = Root(face.Vertices[0]);
        return [.. faces.Select(f => MeshFile.IsFaceUsable(f, root.Length) ? Root(f.Vertices[0]) : -1)];
    }

    // ---- which goes where ----

    // For each of the ring's vertices its place on the other side: near, and so that an edge of the ring lies along the edges
    // between its two ends' places. The best for the whole ring, not one by one: else two cross, or go back on themselves.
    private static Landing[] Fit(MeshEdit edit, Rim rim, bool[] target, float within, bool openOnly)
    {
        var ring = rim.Vertices.Select(edit.Position).ToArray();
        var own = rim.Vertices.ToHashSet();
        var near = new Dictionary<int, List<int>>();
        var faces = Enumerable.Range(0, target.Length).Where(f => target[f] && edit.IsFaceLive(f)).ToArray();
        foreach (var f in faces)
            for (var (v, k) = (edit.FaceVertices(f), 0); k < v.Length; k++)
            {
                var (a, b) = (v[k], v[(k + 1) % v.Length]);
                if (own.Contains(a) || own.Contains(b) || openOnly && edit.EdgeFaceCount(a, b) != 1) continue;
                foreach (var (from, to) in new[] { (a, b), (b, a) })
                {
                    if (!near.TryGetValue(from, out var list)) near[from] = list = [];
                    if (!list.Contains(to)) list.Add(to);
                }
            }
        var stays = new Landing(-1, -1, 0f, default, within * 1.5f);
        var may = ring.Select(p =>
        {
            var vertices = near.Keys.Select(v => new Landing(v, -1, 0f, edit.Position(v), Vector3.Distance(edit.Position(v), p))).Where(l => l.Cost <= within).OrderBy(l => l.Cost).Take(Tried);
            var places = near.SelectMany(n => n.Value.Where(o => o > n.Key).Select(o => (A: n.Key, B: o))).Select(e =>
            {
                var (a, b) = (edit.Position(e.A), edit.Position(e.B));
                var t = MathF.Round(Vector3.Dot(p - a, b - a) / MathF.Max(Vector3.DistanceSquared(a, b), 1e-12f), 3);
                var at = Vector3.Lerp(a, b, t);
                // Beside a vertex a cut would leave a sliver. A cut is worth more than a little way.
                var long_ = Vector3.Distance(a, b);
                return t * long_ > MathF.Max(0.002f, long_ * 0.12f) && (1f - t) * long_ > MathF.Max(0.002f, long_ * 0.12f) ? new Landing(e.A, e.B, t, Rounded(at), Vector3.Distance(at, p) + within * 0.3f) : stays with { Cost = float.MaxValue };
            }).Where(l => l.Cost <= within).OrderBy(l => l.Cost).Take(Tried - 2);
            return (Landing[])[.. vertices, .. places, stays];
        }).ToArray();

        var edges = rim.Closed ? ring.Length : ring.Length - 1;
        var ways = new float[edges][,];
        for (var i = 0; i < edges; i++)
        {
            var (from, to, a, b) = (may[i], may[(i + 1) % ring.Length], ring[i], ring[(i + 1) % ring.Length]);
            ways[i] = new float[from.Length, to.Length];
            for (var x = 0; x < from.Length; x++)
            {
                if (from[x].Stays)
                {
                    // Where it begins to be joined and where it ends: seldom, not at every second vertex.
                    for (var y = 0; y < to.Length; y++) ways[i][x, y] = to[y].Stays ? 0f : within;
                    continue;
                }
                var lengths = Ways(edit, near, from[x], to, a, b, within);
                for (var y = 0; y < to.Length; y++)
                    ways[i][x, y] = to[y].Stays ? 0f : from[x].Is(to[y]) ? Vector3.Distance(a, b) : lengths[y] is { } way ? way.Cost : Across(edit, faces, from[x], to[y]) >= 0 ? within * 0.3f : within * 2f;
            }
        }

        var (best, cost) = (new int[ring.Length], float.MaxValue);
        for (var start = 0; start < (rim.Closed ? may[0].Length : 1); start++)
        {
            var sums = may[0].Select((l, x) => rim.Closed && x != start ? float.MaxValue : l.Cost).ToArray();
            var back = new int[ring.Length][];
            for (var i = 1; i < ring.Length; i++)
            {
                (var next, back[i]) = (new float[may[i].Length], new int[may[i].Length]);
                for (var y = 0; y < next.Length; y++)
                {
                    next[y] = float.MaxValue;
                    for (var x = 0; x < sums.Length; x++)
                        if (sums[x] < float.MaxValue && sums[x] + ways[i - 1][x, y] + may[i][y].Cost is var sum && sum < next[y]) (next[y], back[i][y]) = (sum, x);
                }
                sums = next;
            }
            for (var x = 0; rim.Closed && x < sums.Length; x++) if (sums[x] < float.MaxValue) sums[x] += ways[^1][x, start];
            var last = Array.IndexOf(sums, sums.Min());
            if (sums[last] >= cost) continue;
            cost = sums[last];
            for (var i = ring.Length - 1; i >= 0; last = i > 0 ? back[i][last] : 0, i--) best[i] = last;
        }
        return [.. best.Select((x, i) => may[i][x])];
    }

    // The shortest way along the other side's edges to each place, and what it costs: how much further than straight, and how far
    // from the ring's edge a b its vertices are. Null: none that is worth it.
    private static (float Cost, int[] Over)?[] Ways(MeshEdit edit, Dictionary<int, List<int>> near, Landing from, Landing[] to, Vector3 a, Vector3 b, float within)
    {
        var most = Vector3.Distance(a, b) * 2f + within * 4f;
        var (far, before, open) = (new Dictionary<int, float>(), new Dictionary<int, int>(), new PriorityQueue<int, float>());
        float Step(Vector3 p, int v) => Vector3.Distance(p, edit.Position(v)) + Vector3.Distance(Choice.OnLine(edit.Position(v), a, b), edit.Position(v));
        void Reach(int v, float cost, int by)
        {
            if (cost > most || far.TryGetValue(v, out var known) && known <= cost) return;
            (far[v], before[v]) = (cost, by);
            open.Enqueue(v, cost);
        }
        if (from.B < 0) Reach(from.A, 0f, -1);
        else foreach (var end in new[] { from.A, from.B }) Reach(end, Step(from.At, end), -1);
        while (open.TryDequeue(out var v, out var cost))
        {
            if (cost > far[v]) continue;
            foreach (var next in near[v]) Reach(next, cost + Step(edit.Position(v), next), v);
        }
        return [.. to.Select(place =>
        {
            if (place.Stays || place.Is(from)) return null;
            var straight = Vector3.Distance(from.At, place.At);
            if (from.B >= 0 && place.B >= 0 && from.A == place.A && from.B == place.B) return (0f, Array.Empty<int>());
            // The end's own distance from the ring is in its landing's cost.
            var ends = place.B < 0 ? [(V: place.A, Cost: far.GetValueOrDefault(place.A, float.MaxValue) - Vector3.Distance(Choice.OnLine(place.At, a, b), place.At))]
                : new[] { place.A, place.B }.Select(e => (V: e, Cost: far.TryGetValue(e, out var c) ? c + Vector3.Distance(edit.Position(e), place.At) : float.MaxValue)).ToArray();
            var end = ends.MinBy(e => e.Cost);
            if (end.Cost > most) return ((float, int[])?)null;
            var over = new List<int>();
            for (var v = end.V; v >= 0; v = before[v]) over.Insert(0, v);
            if (from.B < 0) over.RemoveAt(0);
            if (place.B < 0 && over.Count > 0) over.RemoveAt(over.Count - 1);
            return (MathF.Max(end.Cost - straight, 0f), [.. over]);
        })];
    }

    // A face with both places on its rim, that can be cut from one to the other.
    private static int Across(MeshEdit edit, int[] faces, Landing from, Landing to)
    {
        static bool On(int[] corners, Landing l) => corners.Contains(l.A) && (l.B < 0 || corners.Contains(l.B));
        foreach (var f in faces) if (edit.IsFaceLive(f) && edit.FaceVertices(f) is var corners && On(corners, from) && On(corners, to)) return f;
        return -1;
    }

    // ---- made one ----

    // Vertices put on an edge of all its faces, from a to b.
    private static void Insert(MeshEdit edit, int a, int b, IReadOnlyList<int> between)
    {
        var (sides, sharp) = (new List<int>(), edit.IsSharp(a, b));
        edit.EdgeFaces(a, b, sides);
        foreach (var f in sides.ToArray())
        {
            var (old, corners, tones) = (edit.FaceVertices(f), new List<int>(), new List<float>());
            for (var i = 0; i < old.Length; i++)
            {
                var (from, to) = (old[i], old[(i + 1) % old.Length]);
                corners.Add(from);
                tones.Add(edit.CornerTone(f, i));
                if (!(from == a && to == b || from == b && to == a)) continue;
                foreach (var v in from == a ? between : between.Reverse())
                {
                    var t = Vector3.Distance(edit.Position(from), edit.Position(v)) / MathF.Max(Vector3.Distance(edit.Position(from), edit.Position(v)) + Vector3.Distance(edit.Position(v), edit.Position(to)), 1e-9f);
                    corners.Add(v);
                    tones.Add(MeshFile.RoundTone(edit.CornerTone(f, i) + (edit.CornerTone(f, (i + 1) % old.Length) - edit.CornerTone(f, i)) * t));
                }
            }
            edit.SetFace(f, [.. corners], [.. tones]);
        }
        if (!sharp) return;
        int[] line = [a, .. between, b];
        for (var i = 0; i + 1 < line.Length; i++) edit.SetSharp(line[i], line[i + 1], true);
    }

    // left: takes the faces along the seam.
    private string Sew(MeshEdit edit, Rim rim, bool[] target, Landing[] fit, string moves, string weights, bool sharp, HashSet<int> left, out bool enclosed)
    {
        var count = rim.Vertices.Length;
        // The other side's edges are cut where the ring needs a vertex.
        var on = new int[count];
        foreach (var edge in fit.Where(l => l.B >= 0).Distinct().GroupBy(l => (l.A, l.B)))
        {
            var made = edge.OrderBy(l => l.T).Select(l => (l.T, V: edit.AddVertexBetween(l.A, l.B, l.T, l.At))).ToArray();
            Insert(edit, edge.Key.A, edge.Key.B, [.. made.Select(m => m.V)]);
            for (var i = 0; i < count; i++) if (fit[i].A == edge.Key.A && fit[i].B == edge.Key.B) on[i] = made.First(m => m.T == fit[i].T).V;
        }
        for (var i = 0; i < count; i++) if (fit[i].B < 0) on[i] = fit[i].A;
        var cut = fit.Where(l => l.B >= 0).Distinct().Count();

        // Along the seam: the ring's face runs from a to b there.
        var targets = Enumerable.Range(0, edit.FaceCount).Where(f => f < target.Length && target[f]).ToHashSet();
        var near = new Dictionary<int, List<int>>();
        foreach (var f in targets.Where(edit.IsFaceLive))
            for (var (v, k) = (edit.FaceVertices(f), 0); k < v.Length; k++)
                foreach (var (from, to) in new[] { (v[k], v[(k + 1) % v.Length]), (v[(k + 1) % v.Length], v[k]) })
                {
                    if (!near.TryGetValue(from, out var list)) near[from] = list = [];
                    if (!list.Contains(to)) list.Add(to);
                }
        var (seam, open, taken) = (new List<(int A, int B)>(), new List<int>(), 0);
        var blended = new Dictionary<int, (Vector3 At, MeshWeight[]? Weights)>();     // what the ring has where the other's vertex is
        void Blend(int v, Vector3 at, MeshWeight[]? its) => blended.TryAdd(v, (at, its));
        for (var i = 0; i < (rim.Closed ? count : count - 1); i++)
        {
            var next = (i + 1) % count;
            var (a, b) = (on[i], on[next]);
            if (a < 0 || b < 0) { open.Add(i); continue; }
            if (a == b) continue;
            var (pa, pb) = (edit.Position(rim.Vertices[i]), edit.Position(rim.Vertices[next]));
            var way = Ways(edit, near, new Landing(a, -1, 0f, edit.Position(a), 0f), [new Landing(b, -1, 0f, edit.Position(b), 0f)], pa, pb, Vector3.Distance(pa, pb))[0]?.Over;
            if (way == null || way.Length > 0)
            {
                // Straight over a face, when the way round it is further from the ring than that.
                var face = Across(edit, [.. targets.Where(f => edit.IsFaceLive(f)).Order()], new Landing(a, -1, 0f, default, 0f), new Landing(b, -1, 0f, default, 0f));
                var round = way == null ? float.MaxValue : way.Max(v => Vector3.Distance(Choice.OnLine(edit.Position(v), pa, pb), edit.Position(v)));
                if (face >= 0 && round > Vector3.Distance(pa, pb) * 0.35f) { targets.Add(Halve(edit, face, a, b)); way = []; }
            }
            if (way == null) { open.Add(i); continue; }
            foreach (var v in way)
            {
                var t = Vector3.Distance(pa, edit.Position(v)) / MathF.Max(Vector3.Distance(pa, edit.Position(v)) + Vector3.Distance(edit.Position(v), pb), 1e-9f);
                Blend(v, Vector3.Lerp(pa, pb, t), MeshFile.LerpWeights(edit.Weights(rim.Vertices[i]), edit.Weights(rim.Vertices[next]), t));
            }
            if (way.Length > 0) Insert(edit, rim.Vertices[i], rim.Vertices[next], way);
            taken += way.Length;
            int[] line = [a, .. way, b];
            for (var k = 0; k + 1 < line.Length; k++) seam.Add((line[k], line[k + 1]));
        }
        if (seam.Count == 0) throw new ArtException("join: the places found for the ring's vertices are not along one edge of the other side: cut an edge there first");
        if (seam.Select(s => MeshTopology.Key(s.A, s.B)).Distinct().Count() < seam.Count) throw new ArtException("join: the ring would lie folded on the other side's edges: say within= smaller, or name less of the other side");

        var moved = Enumerable.Range(0, count).Where(i => on[i] >= 0).Select(i => (I: i, Far: Vector3.Distance(edit.Position(rim.Vertices[i]), edit.Position(on[i])))).ToArray();
        for (var i = 0; i < count; i++) if (on[i] >= 0) Blend(on[i], edit.Position(rim.Vertices[i]), edit.Weights(rim.Vertices[i]));

        // Under the piece: what lies on the seam's side where the piece's own faces are now, as far as the seam and open edges go.
        var line_ = seam.Select(s => MeshTopology.Key(s.A, s.B)).ToHashSet();
        var (covered, outside, sides) = (new HashSet<int>(), new HashSet<int>(), new List<int>());
        foreach (var (a, b) in seam)
        {
            edit.EdgeFaces(a, b, sides);
            foreach (var f in sides.Where(targets.Contains)) (edit.HasDirectedEdge(f, a, b) ? covered : outside).Add(f);
        }
        var queue = new Queue<int>(covered);
        while (queue.TryDequeue(out var f))
            for (var (v, k) = (edit.FaceVertices(f), 0); k < v.Length; k++)
            {
                if (line_.Contains(MeshTopology.Key(v[k], v[(k + 1) % v.Length]))) continue;
                edit.EdgeFaces(v[k], v[(k + 1) % v.Length], sides);
                foreach (var other in sides) if (covered.Add(other)) queue.Enqueue(other);
            }
        enclosed = !covered.Overlaps(outside);

        var into = new Dictionary<int, int>();
        for (var i = 0; i < count; i++) if (on[i] >= 0) into[rim.Vertices[i]] = on[i];
        var stay = Enumerable.Range(0, count).Where(i => on[i] < 0).Select(i => edit.Position(rim.Vertices[i])).ToArray();
        if (enclosed) foreach (var f in covered) edit.RemoveFace(f);
        MeshOps.WeldVertices(edit, into);
        foreach (var (v, (at, its)) in blended)
        {
            if (moves != "first") edit.SetPosition(v, moves == "to" ? at : (at + edit.Position(v)) / 2f);
            if (weights != "to" && (its != null || edit.Weights(v) != null)) edit.SetWeights(v, weights == "first" ? its : MeshFile.MergeWeights([edit.Weights(v), its]));
        }
        // A commit gives a vertex the average of those that became it.
        foreach (var (v, kept) in into) edit.SetWeights(v, edit.Weights(kept));
        foreach (var (a, b) in seam)
        {
            if (edit.EdgeFaceCount(a, b) > 0) edit.SetSharp(a, b, sharp);
            edit.EdgeFaces(a, b, sides);
            left.UnionWith(sides);
        }

        var most = moved.Max(m => m.Far);
        var text = FormattableString.Invariant($"{Where.Of(Mesh, rim.Vertices)} joined to {Where.Of(Mesh, [.. on.Where(v => v >= 0 && v < Mesh.Vertices.Count)])}: {moved.Length} of its {count} vertices {(moves == "first" ? "went there, at most" : moves == "to" ? "stayed and the other side came, at most" : "and the other side met half way, apart at most")} {most * 1000f:0.#} mm");
        if (cut > 0) text += $", {cut} made on the other side's edges";
        if (taken > 0) text += $", {taken} of the other side taken into its faces";
        if (enclosed && covered.Count > 0) text += $", {Of(covered.Count, "faces")} under it gone";
        text += $"; {Of(seam.Count, "edges")} {(sharp ? "sharp" : "soft")}, weights {(weights == "mean" ? "between the two" : weights == "first" ? "its own" : "the other's")}";
        if (open.Count > 0) text += $"; still open: {Of(open.Count, "edges")}{(stay.Length > 0 ? " at " + string.Join("  ", stay.Take(8).Select(Place)) : "")}";
        // What stays open in a row, with its two ends: one face over it, back along the other side.
        for (var k = 0; k < open.Count; k++)
        {
            if (open.Contains((open[k] + count - 1) % count)) continue;
            var chain = new List<int> { open[k] };
            while (open.Contains(chain[^1]) && chain.Count <= count) chain.Add((chain[^1] + 1) % count);
            var places = chain.Select(i => Place(Rounded(edit.Position(on[i] >= 0 ? on[i] : rim.Vertices[i])))).Distinct().ToArray();
            if (places.Length > 2 && chain.Count <= count) text += $"; to close it: `add {string.Join(' ', places)}`";
        }
        return text;

        static string Place(Vector3 p) => FormattableString.Invariant($"{p.X:0.####},{p.Y:0.####},{p.Z:0.####}");
    }

    // A face cut from one of its corners to another; answers with the new one.
    private static int Halve(MeshEdit edit, int f, int a, int b)
    {
        var (corners, tones) = (edit.FaceVertices(f), edit.CornerTones(f));
        var (i, j) = (Array.IndexOf(corners, a), Array.IndexOf(corners, b));
        if (i > j) (i, j) = (j, i);
        edit.SetFace(f, corners[i..(j + 1)], tones[i..(j + 1)]);
        return edit.AddFace(f, [.. corners[j..], .. corners[..(i + 1)]], [.. tones[j..], .. tones[..(i + 1)]]);
    }

    // ---- at one place already ----

    // With all that lie at the mirrored places: of several at one place a twin by number is one alone, and a weld wants them all.
    private int[] Mirrored(Words words, int[] vertices)
    {
        const float Near = 0.001f;
        var (across, cells) = (2f * MeshMiddle.Of(Mesh.Vertices), new Dictionary<(int, int, int), List<int>>());
        static (int, int, int) Cell(Vector3 p) => ((int)MathF.Floor(p.X / Near), (int)MathF.Floor(p.Y / Near), (int)MathF.Floor(p.Z / Near));
        for (var v = 0; v < Mesh.Vertices.Count; v++) (cells.TryGetValue(Cell(Mesh.Vertices[v]), out var list) ? list : cells[Cell(Mesh.Vertices[v])] = []).Add(v);
        var (all, without) = (vertices.ToHashSet(), new List<int>());
        foreach (var v in vertices)
        {
            var at = Mesh.Vertices[v] with { X = across - Mesh.Vertices[v].X };
            var (x, y, z) = Cell(at);
            var found = false;
            for (var i = 0; i < 27; i++)
                foreach (var o in cells.GetValueOrDefault((x + i % 3 - 1, y + i / 3 % 3 - 1, z + i / 9 - 1)) ?? [])
                    if (Vector3.Distance(Mesh.Vertices[o], at) <= Near) { all.Add(o); found = true; }
            if (!found) without.Add(v);
        }
        Alone(words, without, vertices.Length);
        return [.. all];
    }

    private void Weld(Words words)
    {
        var along = words["along"] is { Length: > 0 } two ? PairsOf(words, two, Mesh.Faces.Select(f => f.Plane).Where(p => p.Length > 0).ToHashSet(StringComparer.Ordinal)).ToArray() : null;
        if (along != null && words.What.Count == 0) words.What.Add("all");
        Faces(words, out var vertices);
        var within = words.Number("within") ?? 0.0005f;
        if (along != null)
        {
            var its = along.SelectMany(p => Along(p.A, p.B, within)).ToHashSet();
            vertices = [.. vertices.Where(its.Contains)];
            if (vertices.Length == 0) throw Idle(words, FormattableString.Invariant($"no two points of that border lie within {within * 1000f:0.##} mm of one another: joined already, or farther (within=)"), null);
            // What lies there, not all that was looked through.
            _took = [.. Numbers([.. Mesh.Faces.Select(f => f.Vertices.Any(vertices.Contains) && along.Any(p => f.Plane == p.A || f.Plane == p.B))])];
            _points = vertices;
        }
        if (words.On("both")) vertices = Mirrored(words, vertices);
        var selection = new MeshSelection(MeshTopology.Build(Mesh));
        selection.SetModes(MeshSelectModes.Vertex);
        selection.Apply(MeshElementKind.Vertex, vertices, MeshSelectOp.Set);
        var before = Mesh.Vertices.Count;
        Func<IReadOnlyList<int>, MeshWeight[]?>? blend = null;
        if (words["weights"] is { Length: > 0 } how)
        {
            // Of a layer named: its own where it has a vertex there.
            var its = how is "mean" or "first" ? [] : Used(Only(words, how));
            blend = how is "first" ? at => Mesh.WeightsOf(at.Min())
                : at => MeshFile.MergeWeights(at.Where(v => its.Length > 0 && its[v]).DefaultIfEmpty(-1).ToArray() is [>= 0, ..] named ? named.Select(Mesh.WeightsOf) : at.Select(Mesh.WeightsOf));
        }
        var result = MeshOps.MergeByDistance(Mesh, selection, within, blend, walls: true);
        // Those left apart are the very ones that tear in motion: said first, with the step.
        var apart = blend == null ? System.Text.RegularExpressions.Regex.Match(result.Message, $@"(\d+) {System.Text.RegularExpressions.Regex.Escape(MeshWeld.Describe(MeshWeldReason.Weights))}") : null;
        var differ = apart is { Success: true } ? $"{Of(int.Parse(apart.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), "places")} not welded, their weights differ, and there it tears in motion: `{words.Text} weights=mean` joins them (weights=first: the lower number's; weights=<a part or gradient>: that one's); " : "";
        if (!result.Changed) throw Idle(words, $"{differ}{result.Message}", null);
        Became(result.Mesh!);
        _last = [];
        Said.Add($"{differ}{before - Mesh.Vertices.Count} vertices welded into others{(result.Message.IndexOf("places left", StringComparison.Ordinal) is > 0 and var at_ ? "; " + result.Message[(result.Message.LastIndexOf(';', at_) + 2)..] : "")}");
    }

    // The points of the border between two planes that has not closed: on the outline of the one and the nearest there to one on the
    // other's, each the other's nearest. The far side of a thin wall is nearer to its own near side.
    private IEnumerable<int> Along(string a, string b, float within)
    {
        var (one, two) = (Outline(a), Outline(b));
        var both = one.Intersect(two).ToHashSet();
        int[] from = [.. one.Except(both)], to = [.. two.Except(both)];
        if (from.Length == 0 || to.Length == 0) return [];
        float Far(int v, int[] others) => others.Min(w => Vector3.Distance(Mesh.Vertices[v], Mesh.Vertices[w]));
        var (its, theirs) = (from.ToDictionary(v => v, v => Far(v, to)), to.ToDictionary(v => v, v => Far(v, from)));
        var found = new HashSet<int>();
        foreach (var v in from)
            foreach (var w in to)
                if (Vector3.Distance(Mesh.Vertices[v], Mesh.Vertices[w]) is var far && far <= within && far <= its[v] + 1e-6f && far <= theirs[w] + 1e-6f) { found.Add(v); found.Add(w); }
        return found;

        HashSet<int> Outline(string plane) =>
            [.. Mesh.Faces.Where(f => f.Plane == plane && MeshFile.IsFaceUsable(f, Mesh.Vertices.Count)).SelectMany(f => f.Vertices.Select((v, k) => MeshTopology.Key(v, f.Vertices[(k + 1) % f.Vertices.Length]))).GroupBy(e => e).Where(g => g.Count() == 1).SelectMany(g => new[] { g.Key.Item1, g.Key.Item2 })];
    }

    // Faces by an option's words, + between them (Choice.Terms).
    private bool[] Only(Words words, string text)
    {
        try { return new Choice(Named(), Choice.Terms(text)).Faces; }
        catch (ArtException e) { throw new ArtException($"`{words.Text}`: {e.Message}"); }
    }
}
