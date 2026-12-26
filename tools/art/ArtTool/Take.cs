//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  `take <faces there> from=<mesh>`: a part of another mesh, a shoe, a belt, with its planes, colours, borders and weights. Each
//  corner goes with the bones it hangs on, as a skin does: the part sits on the joint that carries most of it, bends where the
//  joints here are turned otherwise, and keeps its form and size; with `scale=fit` each bone's stretch is as long as that bone here. `over=` takes the old one away first. What is open then on
//  both sides is told, with the step that closes it.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class Steps
{
    private const float OtherLength = 0.05f, OtherWay = 10f, Under = 0.005f;    // told: a bone so much longer, of its length, or turned so far, degrees; a sole so far below

    private void Take(Words words)
    {
        var name = words["from"] ?? throw new ArtException($"`{words.Text}`: take <faces of that mesh> from=<mesh>, as `take bone:LeftFoot,LeftToeBase from=zebra over=bone:LeftFoot,LeftToeBase`");
        var source = other == null ? throw new ArtException($"`{words.Text}`: no other mesh is to be had here") : other(name);
        if (source.FaceCount == 0) throw new ArtException($"`{words.Text}`: {name} has no surface of its own");
        var both = words.On("both");
        var there = new Steps(source.Copy(), null, source.Bones);
        var (chosen, teeth) = (Array.Empty<bool>(), 0);
        try { chosen = Named(there, words, words.What, both, ref teeth); }
        catch (ArtException e) { throw new ArtException($"{e.Message} (in {name})"); }
        _besides = there._besides.Length > 0 ? $"{there._besides} (in {name})" : "";
        var all = source.Faces.ToArray();
        int[] its = [.. Numbers(chosen).Where(f => MeshFile.IsFaceUsable(all[f], source.Vertices.Count))];
        int[] corners = [.. its.SelectMany(f => all[f].Vertices).Distinct().Order()];

        // The bones by which it goes; what isn't here can't carry it.
        var hangs = corners.SelectMany(v => source.WeightsOf(v) ?? []).Where(w => w.Weight >= Trace).GroupBy(w => w.Bone).OrderByDescending(g => g.Sum(w => w.Weight)).Select(g => g.Key).ToArray();
        MeshBone? Here(string bone) => Bones.Find(b => b.Name == bone) ?? Bones.Find(b => MeshWhole.LastOf(b.Name) == MeshWhole.LastOf(bone));
        if (hangs.Where(b => Here(b) == null).Select(MeshWhole.LastOf).ToArray() is { Length: > 0 } lacks)
            throw new ArtException($"`{words.Text}`: no bone {string.Join(", ", lacks)} here, on which it hangs in {name}: {(Bones.Count == 0 ? "this one has no bones" : "`bone <name> on= at= to=` makes one; or in " + name + "'s copy hang it on another first, `weights .. to=<bone>`")}");

        // One size for all, or each bone's by its length.
        var fit = words["scale"]?.Equals("fit", StringComparison.OrdinalIgnoreCase) == true;
        var size = fit ? 1f : words.Number("scale") ?? 1f;
        if (size is <= 0f or > 100f) throw new ArtException($"`{words.Text}`: scale= is a number, 1.1 for a tenth larger, or `fit`: as much as each bone is longer here");
        var ways = new Dictionary<string, (Matrix4x4 At, string Bone)>(StringComparer.Ordinal);
        var (longer, turned) = (new List<(string Bone, float By)>(), (Far: 0f, Bone: ""));
        var seats = fit ? [] : Seats(source, hangs, corners, Here, size);
        foreach (var bone in hangs)
        {
            var (from, to) = (source.Bones.Find(b => b.Name == bone), Here(bone)!);
            if (from == null) continue;
            var ratio = Ratio(source.Bones, from, to);
            var (was, now) = (MeshFile.BoneRestRotation(from), MeshFile.BoneRestRotation(to));
            var turn = Quaternion.Normalize(now * Quaternion.Conjugate(was));
            var by = fit ? ratio : size;
            ways[bone] = (Matrix4x4.CreateTranslation(-from.Head) * Matrix4x4.CreateScale(by) * Matrix4x4.CreateFromQuaternion(turn) * Matrix4x4.CreateTranslation(seats.TryGetValue(bone, out var seat) ? seat : to.Head), to.Name);
            if (!fit && MathF.Abs(ratio / size - 1f) > OtherLength) longer.Add((MeshWhole.LastOf(bone), MathF.Round(ratio, 2)));
            var angle = 2f * MathF.Acos(Math.Clamp(MathF.Abs(turn.W), 0f, 1f)) * (180f / MathF.PI);
            if (angle > turned.Far) turned = (angle, MeshWhole.LastOf(bone));
        }

        // Colours are the palette's, a file of its own: none can be made here.
        if (words["gradient"] is { } instead) CheckGradient(words, instead);
        var strange = palette == null ? [] : its.Select(f => all[f].Gradient).Distinct().Where(g => g.Length > 0 && !palette.Contains(g)).ToArray();
        if (strange.Length > 0 && words["gradient"] == null) throw new ArtException($"`{words.Text}`: palette {Mesh.Palette} has no gradient {string.Join(", ", strange)}, which {name}'s {source.Palette} has: gradient=<one that is here> for these, or put them into the palette first");

        HashSet<Vector3>[] open = [.. Rim.Of(Mesh).Where(r => r.Closed).Select(r => r.Vertices.Select(v => Mesh.Vertices[v]).ToHashSet())];
        var gone = 0;
        var lowest = Mesh.FaceCount > 0 ? Mesh.Faces.SelectMany(f => f.Vertices).Min(v => Mesh.Vertices[v].Y) : float.MinValue;
        if (words["over"] is { } old)
        {
            var taken = Named(this, words, old.Split('+', StringSplitOptions.RemoveEmptyEntries), both, ref teeth);
            var edit = Begin();
            foreach (var f in Numbers(taken)) { edit.RemoveFace(f); gone++; }
            Commit(edit, [], "");
            Said.RemoveAt(Said.Count - 1);
        }
        (_took, _points) = ([], []);

        // A plane's name is one tone: one that is here in another gets a name of its own.
        var (planes, renamed) = (new Dictionary<string, string>(StringComparer.Ordinal), new List<string>());
        var ours = Mesh.Faces.Where(f => f.Plane.Length > 0).GroupBy(f => f.Plane, StringComparer.Ordinal).ToDictionary(g => g.Key, g => (g.First().Gradient, Tone: MeshPlanes.Mean(Mesh, g)), StringComparer.Ordinal);
        string Gradient(MeshFace face) => strange.Contains(face.Gradient) || strange.Length == 0 && words["gradient"] != null ? words["gradient"]! : face.Gradient;
        foreach (var plane in its.Where(f => all[f].Plane.Length > 0).GroupBy(f => all[f].Plane, StringComparer.Ordinal))
        {
            planes[plane.Key] = plane.Key;
            if (!ours.TryGetValue(plane.Key, out var own) || own.Gradient == Gradient(all[plane.First()]) && MathF.Abs(own.Tone - MeshPlanes.Mean(source, plane.Select(f => all[f]))) < 0.002f) continue;
            var n = 2;
            while (ours.ContainsKey($"{plane.Key}_{n}") || planes.ContainsValue($"{plane.Key}_{n}") || its.Any(f => all[f].Plane == $"{plane.Key}_{n}")) n++;
            planes[plane.Key] = $"{plane.Key}_{n}";
            renamed.Add($"{plane.Key} is {plane.Key}_{n}");
        }

        var mesh = Mesh.Copy();
        (mesh.Vertices, mesh.VertexLines, mesh.VertexNames, mesh.Weights, mesh.SharpEdges) = ([.. Mesh.Vertices], [.. Mesh.VertexLines], [.. Mesh.VertexNames], [.. Mesh.Weights], [.. Mesh.SharpEdges]);
        mesh.Groups = [.. Mesh.Groups.Select(g => { var copy = g.CloneShallow(); copy.Faces = [.. g.Faces]; return copy; })];
        var middle = corners.Aggregate(Box.Empty, (box, v) => box.With(source.Vertices[v])).Middle;
        var number = new Dictionary<int, int>();
        while (mesh.VertexLines.Count < mesh.Vertices.Count) mesh.VertexLines.Add(0);
        foreach (var v in corners)
        {
            var (weights, p, sum) = (source.WeightsOf(v), Vector3.Zero, 0f);
            foreach (var w in weights ?? []) if (ways.TryGetValue(w.Bone, out var way)) (p, sum) = (p + Vector3.Transform(source.Vertices[v], way.At) * w.Weight, sum + w.Weight);
            p = sum > 0f ? p / sum : middle + (source.Vertices[v] - middle) * size;
            number[v] = mesh.Vertices.Count;
            mesh.Vertices.Add(Rounded(p));
            mesh.VertexLines.Add(0);
            if (weights != null && Bones.Count > 0)
            {
                while (mesh.Weights.Count < mesh.Vertices.Count - 1) mesh.Weights.Add(null);
                mesh.Weights.Add(MeshFile.NormaliseWeights([.. weights.Where(w => ways.ContainsKey(w.Bone)).Select(w => w with { Bone = ways[w.Bone].Bone })]));
            }
            if (source.NameOf(v) is { Length: > 0 } corner && MeshCorners.Find(mesh, corner) < 0)
            {
                while (mesh.VertexNames.Count < mesh.Vertices.Count - 1) mesh.VertexNames.Add("");
                mesh.VertexNames.Add(corner);
            }
        }
        var taking = its.ToHashSet();
        var made = new HashSet<MeshFace>();
        var f0 = 0;
        foreach (var group in source.Groups)
        {
            MeshFaceGroup? into = null;
            foreach (var face in group.Faces)
            {
                if (!taking.Contains(f0++)) continue;
                into ??= Into(mesh.Groups, group, words["part"] ?? group.Part);
                var one = new MeshFace { Vertices = [.. face.Vertices.Select(v => number[v])], Gradient = Gradient(face), Tone = face.Tone, CornerTones = face.CornerTones, Smooth = face.Smooth, Plane = face.Plane.Length > 0 ? planes[face.Plane] : "" };
                into.Faces.Add(one);
                made.Add(one);
            }
        }
        var edges = Choice.Edges([.. its.Select(f => all[f])]);
        foreach (var edge in source.SharpEdges)
            if (edges.ContainsKey(MeshTopology.Key(edge.A, edge.B))) mesh.SharpEdges.Add(new MeshEdge(Math.Min(number[edge.A], number[edge.B]), Math.Max(number[edge.A], number[edge.B]), 0, 0));
        // What had no other face there either is a border of its own, not one that this cut.
        var hems = Choice.Edges(all).Where(e => e.Value.Count == 1 && number.ContainsKey(e.Key.Item1) && number.ContainsKey(e.Key.Item2)).Select(e => MeshTopology.Key(number[e.Key.Item1], number[e.Key.Item2])).ToHashSet();
        Became(mesh);
        _had = null;
        _last = [.. Mesh.Faces.Select((f, i) => (f, i)).Where(x => made.Contains(x.f)).Select(x => x.i)];

        var said = $"{Of(its.Length, "faces")} of {name} taken{(gone > 0 ? $" in the stead of {gone}" : "")}{(ways.Count > 0 ? $", set on {Look.Few([.. ways.Values.Select(w => MeshWhole.LastOf(w.Bone))], 6)}" : ", where they were: they hang on no bone")}";
        if (teeth > 0) said += $"; the border runs along whole rows, {Of(teeth, "faces")} that stood out of it like teeth left where they were";
        if (planes.Count > 0) said += $", with {(planes.Count == 1 ? "the plane" : "the planes")} {Look.Few([.. planes.Values], 12)}";
        if (renamed.Count > 0) said += $"; {string.Join(", ", renamed)} here, for that name has another colour here already";
        if (longer.Count > 0) said += $"; as large as there, while here {string.Join(", ", longer.GroupBy(b => b.By).Select(g => FormattableString.Invariant($"{Look.Few([.. g.Select(b => b.Bone)], 4)} {(g.Count() > 1 ? "are" : "is")} {g.Key:0.##} times as long")))} (scale=fit, or a number)";
        if (lowest - number.Values.Min(v => Mesh.Vertices[v].Y) is > Under and var under) said += FormattableString.Invariant($"; it goes {under * 100f:0.#} cm lower than anything here did: {(fit ? "" : "scale=fit, or ")}`move last by=0,{under:0.###},0`");
        if (turned.Far > OtherWay) said += FormattableString.Invariant($"; turned with its bones, {turned.Bone} {turned.Far:0} degrees");
        if (strange.Length == 0 && words["gradient"] is { } all_) said += $"; all of it in {all_}, each face as light as it was";
        if (strange.Length > 0) said += $"; {string.Join(", ", strange)} is {words["gradient"]}: this palette lacks {(strange.Length > 1 ? "them" : "it")}";
        if (source.IslandNormals != Mesh.IslandNormals || source.SmoothAngle != Mesh.SmoothAngle || source.OwnShading != Mesh.OwnShading) said += $"; it is lit as this mesh is, no longer as {name} (island_normals, smooth_angle or shading differ)";
        if (source.Props.Where(p => p.Bone != null && hangs.Contains(p.Bone)).Select(p => p.Name).ToArray() is { Length: > 0 } held) said += $"; what {name} holds there is no face of it and stays: {string.Join(", ", held)}";
        Said.Add(said + Opened(made, open, hems));
    }

    // The faces a word names, with the other side's. By a bone there it is what hangs on the other one, as it is: halves
    // that aren't made of the same faces would leave holes, were each face's twin looked for.
    private static bool[] Named(Steps on, Words words, IEnumerable<string> what, bool both, ref int teeth)
    {
        Words Its(IEnumerable<string> terms, bool twins)
        {
            var its = new Words { Text = words.Text, Verb = words.Verb };
            its.What.AddRange(terms);
            if (twins) its.Options["both"] = "on";
            return its;
        }
        string[] terms = [.. what], across = [.. terms.Select(Across)];
        var sided = both && !terms.SequenceEqual(across) && !terms.Any(t => Choice.IsPlace(Choice.Spelt(t)) || t.StartsWith("faces:", StringComparison.OrdinalIgnoreCase));
        var found = on.Faces(Its(terms, both && !sided), covered: true);
        if (sided) foreach (var f in Numbers(on.Faces(Its(across, false)))) found[f] = true;
        if (terms.Any(t => t.StartsWith("bone:", StringComparison.OrdinalIgnoreCase) || Choice.IsPlace(Choice.Spelt(t)))) teeth += Teeth(on.Mesh.Faces.ToArray(), found);
        return found;
    }

    // `bone:LeftFoot` of the other side; no other word.
    private static string Across(string term) => !term.StartsWith("bone:", StringComparison.OrdinalIgnoreCase) ? term
        : term[..5] + string.Join(',', term[5..].Split(',').Select(b => b.Contains("Left", StringComparison.OrdinalIgnoreCase) ? b.Replace("Left", "Right", StringComparison.OrdinalIgnoreCase)
            : b.Contains("Right", StringComparison.OrdinalIgnoreCase) ? b.Replace("Right", "Left", StringComparison.OrdinalIgnoreCase)
            : b.EndsWith("_L", StringComparison.OrdinalIgnoreCase) ? b[..^1] + "R" : b.EndsWith("_R", StringComparison.OrdinalIgnoreCase) ? b[..^1] + "L" : b));

    // Where a border by a bone or a place runs through a row of triangles, every other one stands out from it like a tooth:
    // let go, so the border runs along whole rows. A triangle alone at a bend of it is none. How many.
    private static int Teeth(MeshFace[] faces, bool[] picked)
    {
        var (sides, next) = (new int[faces.Length], new Dictionary<int, List<int>>());
        foreach (var two in Choice.Edges(faces).Values.Where(l => l.Count == 2 && l[0] != l[1]))
            foreach (var (f, o) in new[] { (two[0], two[1]), (two[1], two[0]) })
            {
                sides[f]++;
                if (picked[f] && picked[o]) (next.TryGetValue(f, out var list) ? list : next[f] = []).Add(o);
            }
        int Alike(int f) => next.TryGetValue(f, out var list) ? list.Count : 0;
        // One or two alone on a corner that go on where nothing is picked.
        bool Alone(int f) => Alike(f) == 0 ? sides[f] > 0 : Alike(f) == 1 && next[f][0] is var o && Alike(o) == 1 && sides[f] + sides[o] > 2;
        int[] maybe = [.. Numbers(picked).Where(f => Alone(f) || Alike(f) == 1 && sides[f] == 3 && faces[f].Vertices.Length == 3)];
        var at = maybe.SelectMany(f => faces[f].Vertices).GroupBy(v => v).ToDictionary(g => g.Key, g => g.Count());
        int[] found = [.. maybe.Where(f => faces[f].Vertices.Any(v => at[v] > 1))];
        if (found.Length == picked.Count(p => p)) return 0;
        foreach (var f in found) picked[f] = false;
        return found.Length;
    }

    // Where each bone of a part that keeps its size stands: the one that carries most of a limb's on its joint here, the others
    // as far from it as there, so that its form stays though the bones here are longer.
    private static Dictionary<string, Vector3> Seats(MeshFile source, string[] hangs, int[] corners, Func<string, MeshBone?> here, float size)
    {
        var share = corners.SelectMany(v => source.WeightsOf(v) ?? []).GroupBy(w => w.Bone).ToDictionary(g => g.Key, g => g.Sum(w => w.Weight));
        var bones = source.Bones.Where(b => hangs.Contains(b.Name)).ToDictionary(b => b.Name);
        bool Above(string bone, string of)
        {
            for (var b = source.Bones.Find(x => x.Name == of); b?.Parent != null; b = source.Bones.Find(x => x.Name == b.Parent)) if (b.Parent == bone) return true;
            return false;
        }
        Vector3 Way(string bone, Vector3 off) => Vector3.Transform(off * size, Quaternion.Normalize(MeshFile.BoneRestRotation(here(bone)!) * Quaternion.Conjugate(MeshFile.BoneRestRotation(bones[bone]))));
        var seats = new Dictionary<string, Vector3>(StringComparer.Ordinal);
        while (hangs.Where(b => bones.ContainsKey(b) && !seats.ContainsKey(b)).ToArray() is { Length: > 0 } left)
        {
            // Next to one that stands already, below it or above; else the first of a limb of its own.
            var next = left.SelectMany(b => seats.Keys.Select(s => (Bone: b, To: s, Below: Above(s, b), Over: Above(b, s)))).Where(x => x.Below || x.Over).OrderBy(x => Vector3.DistanceSquared(bones[x.Bone].Head, bones[x.To].Head)).FirstOrDefault();
            if (next.Bone != null) seats[next.Bone] = seats[next.To] + Way(next.Below ? next.To : next.Bone, bones[next.Bone].Head - bones[next.To].Head);
            else
            {
                var first = left[0];
                first = left.Where(b => Above(b, first) && share[b] >= share[first] * 0.25f).OrderBy(b => left.Count(o => Above(o, b))).FirstOrDefault() ?? first;
                seats[first] = here(first)!.Head;
            }
        }
        return seats;
    }

    // How much longer a bone is here: to the same next one where both have it, else by its own length.
    private float Ratio(List<MeshBone> theirs, MeshBone from, MeshBone to)
    {
        foreach (var next in theirs.Where(b => b.Parent == from.Name))
            if (Bones.Find(b => b.Parent == to.Name && MeshWhole.LastOf(b.Name) == MeshWhole.LastOf(next.Name)) is { } same && Vector3.Distance(from.Head, next.Head) is > 0.01f and var far && Vector3.Distance(to.Head, same.Head) is > 0.01f and var near) return near / far;
        return from.Length > 1e-4f && to.Length > 1e-4f ? to.Length / from.Length : 1f;
    }

    // A group of that name that is shaded and used alike, else one of its own, like the one the faces come from.
    private static MeshFaceGroup Into(List<MeshFaceGroup> groups, MeshFaceGroup from, string? name)
    {
        var into = groups.Find(g => g.Part == name && g.Smooth == from.Smooth && g.Role == from.Role && g.Kind == from.Kind && g.NoShot == from.NoShot && g.NoShadow == from.NoShadow && g.Emission == from.Emission);
        if (into != null) return into;
        into = from.CloneShallow();
        (into.Part, into.Faces) = (name, []);
        groups.Add(into);
        return into;
    }

    // What is open since, on the new part and round where the old one was, and what closes each pair.
    private string Opened(HashSet<MeshFace> made, HashSet<Vector3>[] before, HashSet<(int, int)> hems)
    {
        var faces = Mesh.Faces.ToArray();
        var rims = Rim.Of(Mesh).Where(r => r.Closed && r.Vertices.Distinct().Count() > 2 && !before.Any(b => r.Vertices.All(v => b.Contains(Mesh.Vertices[v])))).ToArray();
        var its = rims.Where(r => made.Contains(faces[r.Faces[0]])).OrderByDescending(SizeOf).ToList();
        var ours = rims.Except(its).OrderByDescending(SizeOf).ToList();
        its.RemoveAll(r => Enumerable.Range(0, r.Vertices.Length).All(k => r.Vertices[k] == r.Vertices[(k + 1) % r.Vertices.Length] || hems.Contains(MeshTopology.Key(r.Vertices[k], r.Vertices[(k + 1) % r.Vertices.Length]))));
        if (its.Count == 0) return ours.Count == 0 ? "; it has no open edge" : $"; it has no open edge, but here it is open at {All(ours)}";
        float Apart(Rim a, Rim b) => a.Vertices.Average(v => b.Vertices.Min(o => Vector3.Distance(Mesh.Vertices[v], Mesh.Vertices[o])));
        var said = $"; open now: on it {All(its)}; here {(ours.Count > 0 ? All(ours) : "nothing (over=<faces> takes the old one away)")}";
        var closed = new HashSet<Rim>();
        foreach (var rim in its)
        {
            if (closed.Contains(rim) || ours.Count == 0 || ours.MinBy(o => Apart(rim, o)) is not { } to || Apart(rim, to) > SizeOf(rim)) continue;
            // Its twin closes with both=on.
            var twin = its.Find(r => r != rim && MathF.Abs(Middle(r).X + Middle(rim).X - 2f * MeshMiddle.Of(Mesh.Vertices)) < 0.02f && Vector3.Distance(Middle(r) with { X = 0f }, Middle(rim) with { X = 0f }) < 0.02f);
            if (twin != null) closed.Add(twin);
            var far = Apart(rim, to);
            said += FormattableString.Invariant($"; {far * 100f:0.#} cm apart, closed by `{(far < SizeOf(rim) * 0.1f ? "join" : "bridge")} last {Near(rim)} to not:last {Near(to)}{(twin != null ? " both=on" : "")}`, then `weights {Near(rim)} smooth=3{(twin != null ? " both=on" : "")}` for how it bends");
        }
        return said;

        Vector3 Middle(Rim rim) => rim.Vertices.Aggregate(Box.Empty, (box, v) => box.With(Mesh.Vertices[v])).Middle;
        string Near(Rim rim) => Middle(rim) is var m ? FormattableString.Invariant($"near:{m.X:0.###},{m.Y:0.###},{m.Z:0.###},{MathF.Max(SizeOf(rim) * 0.5f, rim.Faces.Max(f => Vector3.Distance(Choice.Middle(Mesh, faces[f]), m))) + 0.005f:0.###}") : "";
        string All(List<Rim> open) => string.Join(", ", open.Take(4).Select(Told)) + (open.Count > 4 ? $" and {open.Count - 4} smaller" : "");
        string Told(Rim rim) => $"{rim.Vertices.Distinct().Count()} corners at {Near(rim)}";
    }
}
