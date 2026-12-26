//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What changed from one version of a mesh to another, in words and as faces: which vertices moved
//  and how far, which faces are new, gone, turned or recoloured, how it is shaded, and what is not
//  surface (bones, clips, props). Vertices are matched as the merge does it (MeshMatch), and those that this
//  leaves over by their place: a file written in another order is the same mesh. A mesh made anew has its
//  vertices in any order and each a little elsewhere: then its faces are paired by where their corners are
//  (Remade), if that leaves less that is not as it was. Of what a mesh holds each prop is compared with the
//  one of its name, and where it is held.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed class Difference
{
    private const float Still = 0.00006f;               // the file keeps 0.1 mm
    private const float Alike = 0.001f;                 // so far off a corner of a mesh made anew is the same one
    private const int Told = 8;

    public readonly List<string> Lines = [];
    public readonly List<string> Left = [];             // the faces only one of the two has, each with its bone, colour and place, unless they are many
    public readonly bool[] Changed;                     // the later version's faces that are not as they were
    public bool Shape { get; private set; }             // whether any of that is the shape's (and not colour or shading alone)
    public int Weighted { get; private set; }           // vertices whose weights are others
    public bool Any => Lines.Count > 0;

    public Difference(Model before, Model after) : this(before.Source, after.Source)
    {
        var (old, now) = (before.Source.PropBindings, after.Source.PropBindings);
        var changed = new List<bool>(Changed);
        var said = new List<(string Prop, string Line)>();
        for (var i = 0; i < now.Count; i++)
        {
            var then = old.FindIndex(p => p.Name == now[i].Name);
            if (then < 0)
            {
                changed.AddRange(Enumerable.Repeat(true, now[i].Mesh.FaceCount));
                Shape = true;
                continue;
            }
            var its = new Difference(old[then].Mesh, now[i].Mesh);
            said.AddRange(its.Lines.Select(l => (now[i].Name, l)));
            Left.AddRange(its.Left.Select(l => $"{now[i].Name}: {l}"));
            var moved = before.Whole.PlaceOf(then) != after.Whole.PlaceOf(i);
            if (moved) said.Add((now[i].Name, $"held elsewhere: {PlaceOf(before.Whole.PlaceOf(then))} -> {PlaceOf(after.Whole.PlaceOf(i))}"));
            changed.AddRange(its.Changed.Select(c => c || moved));
            Shape |= its.Shape || moved;
        }
        Shape |= old.Any(p => !now.Exists(n => n.Name == p.Name));
        Changed = [.. changed];
        if (Others(before.Source, after.Source) is { Length: > 0 } others) Lines.Add($"also other in the file, and not told here how: {string.Join(", ", others)}");
        // Held twice, told once.
        foreach (var line in said.GroupBy(s => s.Line)) Lines.Add($"prop{(line.Count() > 1 ? "s" : "")} {string.Join(", ", line.Select(s => s.Prop))}: {line.Key}");

        static string PlaceOf(Matrix4x4 at)
        {
            Matrix4x4.Decompose(at, out var scale, out var turn, out var place);
            var angle = 2f * MathF.Acos(MathF.Min(MathF.Abs(turn.W), 1f)) * (180f / MathF.PI);
            return Place(place) + (angle > 0.05f ? FormattableString.Invariant($" turned {angle:0.#} degrees") : "") + (MathF.Abs(scale.X - 1f) > 1e-4f ? FormattableString.Invariant($" at {scale.X:0.###} its size") : "");
        }
    }

    // The parts of the file that nothing here looks into beyond the names in them.
    private string[] Others(MeshFile before, MeshFile after)
    {
        string[] told = ["version", "palette", "smooth_angle", "shading", "island_normals", "vertices", "faces", "edges", "parent"];
        var (old, now) = (Parts(before), Parts(after));
        return [.. now.Keys.Union(old.Keys).Where(n => !told.Contains(n) && old.GetValueOrDefault(n) != now.GetValueOrDefault(n)
            && !Lines.Exists(l => l.StartsWith($"new {n.TrimEnd('s')}", StringComparison.Ordinal) || l.StartsWith($"no {n.TrimEnd('s')}", StringComparison.Ordinal)))];

        static Dictionary<string, string> Parts(MeshFile mesh)
        {
            var text = mesh.Write().Replace("\r\n", "\n");
            return MeshConvert.Rig.RigMath.TopLevelSpans(text).GroupBy(s => s.Name).ToDictionary(g => g.Key, g => string.Concat(g.Select(s => text[s.Start..s.End])));
        }
    }

    public Difference(MeshFile before, MeshFile after)
    {
        using var spent = Spent.On(Spent.Difference);
        var (oldFaces, newFaces) = (Drawn(before), Drawn(after));
        Changed = new bool[newFaces.Length];

        // ---- vertices ----
        var places = new Dictionary<Vector3, List<int>>();
        for (var i = 0; i < before.Vertices.Count; i++) (places.TryGetValue(before.Vertices[i], out var there) ? there : places[before.Vertices[i]] = []).Add(i);
        var match = Matched(before.Vertices, after.Vertices, places, out var reordered);
        // Faces are held against each other by where their corners are: of several vertices at one place the first stands for all.
        int[] first = [.. before.Vertices.Select(v => places[v][0])], corner = [.. match.Select(m => m < 0 ? -1 : first[m])];
        var pairs = InOrder(oldFaces, newFaces, first, corner);
        var remade = Remade(before, after, oldFaces, newFaces, pairs, match, out var off);
        if (remade != null)
        {
            (pairs, reordered) = (remade, false);
            match = OfFaces(before, after, oldFaces, newFaces, pairs);
            corner = [.. match.Select(m => m < 0 ? -1 : first[m])];
            Lines.Add($"made anew: {pairs.Count(p => p.Old >= 0)} of {newFaces.Length} faces are the same within {Length(Alike)}, the furthest corner {Length(off)} off");
        }
        var moved = new bool[match.Length];
        var (movedCount, furthest, furthestAt) = (0, 0f, -1);
        for (var v = 0; v < match.Length && remade == null; v++)
        {
            if (match[v] < 0) continue;
            var far = Vector3.Distance(after.Vertices[v], before.Vertices[match[v]]);
            if (far <= Still) continue;
            moved[v] = true;
            movedCount++;
            if (far > furthest) (furthest, furthestAt) = (far, v);
        }
        if (movedCount > 0)
        {
            var box = Box.Empty;
            for (var v = 0; v < moved.Length; v++) if (moved[v]) box = box.With(after.Vertices[v]);
            Lines.Add($"{movedCount} of {match.Length} vertices moved, the furthest {Length(furthest)} at {Place(after.Vertices[furthestAt])}, between {Place(box.Min)} and {Place(box.Max)}");
        }

        // ---- faces ----
        var gone = new bool[oldFaces.Length];
        Array.Fill(gone, true);
        var parts = new Dictionary<string, (int New, int Gone, int Moved)>(StringComparer.Ordinal);
        int turned = 0, coloured = 0, smoothed = 0, marked = 0, renamed = 0, newCount = 0, goneCount = 0;
        var colours = new Dictionary<(string, string), int>();
        var (oldLight, newLight) = (new Light(before, oldFaces), new Light(after, newFaces));
        var lit = 0;
        for (var f = 0; f < newFaces.Length; f++)
        {
            var (face, group, part) = newFaces[f];
            var (old, round, at) = pairs[f];
            if (old < 0)
            {
                newCount++;
                Changed[f] = Shape = true;
                Count(parts, part, (1, 0, 0));
                continue;
            }
            gone[old] = false;
            if (round) { turned++; Changed[f] = Shape = true; }
            if (face.Vertices.Any(v => moved[v])) { Changed[f] = Shape = true; Count(parts, part, (0, 0, 1)); }
            var (was, wasGroup, _) = oldFaces[old];
            if (!SameColour(was, face, at))
            {
                coloured++;
                Changed[f] = true;
                var pair = (was.Gradient, face.Gradient);
                colours[pair] = colours.GetValueOrDefault(pair) + 1;
            }
            if (!Changed[f] && !newLight.Same(f, oldLight, old, at)) { lit++; Changed[f] = true; }
            if (was.Plane != face.Plane) renamed++;
            if (before.DrawnSmooth(wasGroup, was) != after.DrawnSmooth(group, face)) smoothed++;
            else if (MeshFile.FaceSmooth(wasGroup, was) != MeshFile.FaceSmooth(group, face)) marked++;
        }
        for (var f = 0; f < gone.Length; f++)
            if (gone[f]) { goneCount++; Shape = true; Count(parts, oldFaces[f].Part, (0, 1, 0)); }
        if (newCount > 0 || goneCount > 0) Lines.Add($"faces {oldFaces.Length} -> {newFaces.Length}: {newCount} new, {goneCount} gone");
        if (remade != null || newCount + goneCount <= 2 * Told)
        {
            Tell("only before", before, oldFaces.Where((_, f) => gone[f]).Select(f => f.Face));
            Tell("only now", after, newFaces.Where((_, f) => pairs[f].Old < 0).Select(f => f.Face));
        }
        else Value("vertices", before.Vertices.Count, after.Vertices.Count);
        if (turned > 0) Lines.Add($"{turned} faces turned round");
        var (oldParts, newParts) = (oldFaces.Select(f => f.Part).ToHashSet(), newFaces.Select(f => f.Part).ToHashSet());
        Names("part", oldParts, newParts);
        if (oldParts.Count > 1 || newParts.Count > 1)
        {
            var touched = parts.Where(p => oldParts.Contains(p.Key) && newParts.Contains(p.Key)).OrderByDescending(p => p.Value.New + p.Value.Gone + p.Value.Moved).ToArray();
            if (touched.Length > 0)
                Lines.Add("in " + Look.Few([.. touched.Select(p => $"{(p.Key.Length > 0 ? p.Key : "the unnamed part")} ({string.Join(", ", new[] { (p.Value.Moved, "moved"), (p.Value.New, "new"), (p.Value.Gone, "gone") }.Where(n => n.Item1 > 0).Select(n => $"{n.Item1} {n.Item2}"))})")], 8));
        }
        if (coloured > 0)
            Lines.Add($"{coloured} faces recoloured: " + Look.Few([.. colours.OrderByDescending(c => c.Value).Select(c => c.Key.Item1 == c.Key.Item2 ? $"{c.Value} {c.Key.Item1} in tone" : $"{c.Value} {c.Key.Item1} -> {c.Key.Item2}")], 6));

        if (renamed > 0) Lines.Add($"{renamed} faces are of another plane");
        Names("plane", oldFaces.Select(f => f.Face.Plane).Where(p => p.Length > 0), newFaces.Select(f => f.Face.Plane).Where(p => p.Length > 0));

        // ---- shading ----
        if (lit > 0) Lines.Add($"{lit} faces that kept their shape and colour take the light otherwise");
        if (smoothed > 0) Lines.Add($"{smoothed} faces changed between smooth and flat");
        // The marks are the file's; whether one sees them is the game's.
        var unseen = MeshNormals.ForceFlat && !before.OwnShading && !after.OwnShading ? ": not seen, the game draws every face flat" : "";
        if (marked > 0) Lines.Add($"{marked} faces marked otherwise, smooth or flat{unseen}");
        var (oldSharp, newSharp) = (Sharp(before, first), Sharp(after, corner));
        var (madeSharp, madeSoft) = (newSharp.Count(e => !oldSharp.Contains(e)), oldSharp.Count(e => !newSharp.Contains(e)));
        if (madeSharp + madeSoft > 0) Lines.Add($"sharp edges {oldSharp.Count} -> {newSharp.Count}: {madeSharp} new, {madeSoft} gone{unseen}");
        Value("shading", before.OwnShading ? "own" : "the project's", after.OwnShading ? "own" : "the project's");
        Value("smooth_angle", before.EffectiveSmoothAngle, after.EffectiveSmoothAngle, unseen);
        Value("island_normals", before.IslandNormals ?? 0, after.IslandNormals ?? 0);
        if (Any) Value("islands of shading", Islands(before), Islands(after));

        // ---- the rest ----
        var (oldBox, newBox) = (Bounds(before), Bounds(after));
        if (Vector3.Distance(oldBox.Size, newBox.Size) > Still) Lines.Add($"size {Size(oldBox)} -> {Size(newBox)}");
        Value("palette", before.Palette, after.Palette);
        // One file, however it is named: a draft's parent is found elsewhere (Game.Settle).
        if (before.ParentPath is not { } one || after.ParentPath is not { } other || !MeshFile.SamePath(one, other)) Value("parent", before.Parent ?? "none", after.Parent ?? "none");
        Names("bone", before.Bones.Select(b => b.Name), after.Bones.Select(b => b.Name));
        if (after.Bones.Where(b => before.Bones.Find(o => o.Name == b.Name) is { } o && (Vector3.Distance(o.Head, b.Head) > Still || MathF.Abs(o.Length - b.Length) > Still || o.Rotation != b.Rotation || o.Parent != b.Parent)).Select(b => MeshWhole.LastOf(b.Name)).ToArray() is { Length: > 0 } laid) Lines.Add($"bones lie otherwise: {Look.Few(laid, 12)}");
        Swings(before.Swing, after.Swing);
        Names("clip", before.Clips.Select(c => c.Name), after.Clips.Select(c => c.Name));
        Names("prop", before.Props.Select(p => p.Name), after.Props.Select(p => p.Name));
        Names("socket", before.Sockets.Select(s => s.Name), after.Sockets.Select(s => s.Name));
        Weighted = Enumerable.Range(0, match.Length).Count(v => match[v] >= 0 && !SameWeights(before.WeightsOf(match[v]), after.WeightsOf(v))
            && !(places.TryGetValue(after.Vertices[v], out var there) && there.Any(o => SameWeights(before.WeightsOf(o), after.WeightsOf(v)))));
        if (Weighted > 0) Lines.Add($"{Weighted} vertices weighted anew");
        if (reordered) Lines.Add("the file has its vertices in another order, which nobody sees");
    }

    // For each later vertex the earlier one it is, -1 when it is new. In order as far as that goes; what then is
    // left, or would have moved, is whichever lay at the very same place, and of the rest the nearest.
    private static int[] Matched(List<Vector3> before, List<Vector3> after, Dictionary<Vector3, List<int>> places, out bool reordered)
    {
        int[] match;
        try { match = MeshMatch.Match(before, after); }
        catch (InvalidDataException) { Array.Fill(match = new int[after.Count], -1); }
        var (taken, settled) = (new bool[before.Count], new bool[after.Count]);
        for (var v = 0; v < match.Length; v++)
            if (match[v] >= 0 && before[match[v]] == after[v]) taken[match[v]] = settled[v] = true;
        reordered = false;
        for (var v = 0; v < match.Length; v++)
        {
            if (settled[v] || !places.TryGetValue(after[v], out var there) || there.FindIndex(o => !taken[o]) is not (>= 0 and var at)) continue;
            (match[v], taken[there[at]], settled[v], reordered) = (there[at], true, true, true);
        }
        if (!reordered) return match;
        for (var v = 0; v < match.Length; v++)
            if (!settled[v] && match[v] >= 0 && !taken[match[v]]) taken[match[v]] = settled[v] = true;
        int[] open = [.. Enumerable.Range(0, after.Count).Where(v => !settled[v])], left = [.. Enumerable.Range(0, before.Count).Where(o => !taken[o])];
        foreach (var v in open) match[v] = -1;
        if (open.Length == 0 || left.Length == 0 || (long)open.Length * left.Length > 4_000_000) return match;
        var box = Box.Empty;
        foreach (var p in before) box = box.With(p);
        var reach = box.Size.Length() * 0.1f;
        foreach (var (far, v, o) in open.SelectMany(v => left.Select(o => (Far: Vector3.Distance(before[o], after[v]), v, o))).Where(p => p.Far <= reach).OrderBy(p => p.Far))
            if (match[v] < 0 && !taken[o]) (match[v], taken[o]) = (o, true);
        return match;
    }

    // ---- pairing faces ----

    // The earlier face a later one is (-1: none), whether it is turned round, and which of its corners each corner is.
    private readonly record struct Pair(int Old, bool Turned, int[] At);

    // Those with the same vertices.
    private static Pair[] InOrder((MeshFace Face, MeshFaceGroup Group, string Part)[] before, (MeshFace Face, MeshFaceGroup Group, string Part)[] after, int[] first, int[] corner)
    {
        var known = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (var f = 0; f < before.Length; f++) Add(known, Key(before[f].Face.Vertices, first), f);
        var left = new bool[before.Length];
        Array.Fill(left, true);
        var pairs = new Pair[after.Length];
        for (var f = 0; f < after.Length; f++)
        {
            var its = after[f].Face.Vertices;
            var (old, turned) = (Take(known, Key(its, corner), left), false);
            if (old < 0) turned = (old = Take(known, Key([.. its.Reverse()], corner), left)) >= 0;
            if (old >= 0) left[old] = false;
            pairs[f] = new Pair(old, turned, old < 0 ? [] : [.. its.Select(v => Array.FindIndex(before[old].Face.Vertices, o => first[o] == corner[v]))]);
        }
        return pairs;
    }

    // Those whose corners all lie within Alike of each other, whatever their order; of several the one of the same
    // bone and colour, then the nearest. Null when the vertices explain it with no more faces changed. Off: the furthest corner.
    private static Pair[]? Remade(MeshFile before, MeshFile after, (MeshFace Face, MeshFaceGroup Group, string Part)[] oldFaces, (MeshFace Face, MeshFaceGroup Group, string Part)[] newFaces, Pair[] inOrder, int[] match, out float off)
    {
        off = 0f;
        var same = 0;
        for (var f = 0; f < inOrder.Length; f++)
            if (inOrder[f].Old >= 0 && !inOrder[f].Turned && newFaces[f].Face.Vertices.All(v => match[v] >= 0 && Vector3.Distance(before.Vertices[match[v]], after.Vertices[v]) <= Alike)) same++;
        // What it counts now: those moved or turned once, those new and gone each.
        var paired = inOrder.Count(p => p.Old >= 0);
        var changed = paired - same + (newFaces.Length - paired) + (oldFaces.Length - paired);
        if (changed == 0) return null;

        static (int, int, int) Cell(Vector3 p) => ((int)MathF.Floor(p.X / Alike), (int)MathF.Floor(p.Y / Alike), (int)MathF.Floor(p.Z / Alike));
        var cells = new Dictionary<(int, int, int), List<int>>();
        for (var o = 0; o < oldFaces.Length; o++)
        {
            var cell = Cell(Choice.Middle(before, oldFaces[o].Face));
            (cells.TryGetValue(cell, out var its) ? its : cells[cell] = []).Add(o);
        }
        var near = new List<(int New, int Old, bool Turned, int Start, bool Other, float Off)>();
        for (var f = 0; f < newFaces.Length; f++)
        {
            var (x, y, z) = Cell(Choice.Middle(after, newFaces[f].Face));
            for (var n = 0; n < 27; n++)
                if (cells.TryGetValue((x + n % 3 - 1, y + n / 3 % 3 - 1, z + n / 9 - 1), out var its))
                    foreach (var o in its)
                        if (Fits(newFaces[f].Face, oldFaces[o].Face) is { Far: <= Alike } fit) near.Add((f, o, fit.Turned, fit.Start, fit.Other, fit.Far));
        }
        var pairs = new Pair[newFaces.Length];
        Array.Fill(pairs, new Pair(-1, false, []));
        var (taken, count, round) = (new bool[oldFaces.Length], 0, 0);
        foreach (var n in near.OrderBy(n => n.Turned).ThenBy(n => n.Other).ThenBy(n => n.Off))
        {
            if (pairs[n.New].Old >= 0 || taken[n.Old]) continue;
            var corners = newFaces[n.New].Face.Vertices.Length;
            pairs[n.New] = new Pair(n.Old, n.Turned, [.. Enumerable.Range(0, corners).Select(k => Corner(n.Start, k, corners, n.Turned))]);
            (taken[n.Old], count, off) = (true, count + 1, MathF.Max(off, n.Off));
            if (n.Turned) round++;
        }
        return round + newFaces.Length - count + oldFaces.Length - count < changed ? pairs : null;

        // At the best start of the other's corners, and the other way round when that is nearer than this way can be.
        (float Far, int Start, bool Turned, bool Other) Fits(MeshFace now, MeshFace then)
        {
            var (count, best) = (now.Vertices.Length, (Far: float.MaxValue, Start: 0, Turned: false));
            if (then.Vertices.Length != count) return (best.Far, 0, false, false);
            foreach (var turned in new[] { false, true })
            {
                if (turned && best.Far <= Alike) break;
                for (var start = 0; start < count; start++)
                {
                    var far = 0f;
                    for (var k = 0; k < count && far < best.Far; k++) far = MathF.Max(far, Vector3.Distance(after.Vertices[now.Vertices[k]], before.Vertices[then.Vertices[Corner(start, k, count, turned)]]));
                    if (far < best.Far) best = (far, start, turned);
                }
            }
            var other = best.Far <= Alike && (BoneOf(after, now) != BoneOf(before, then) || !SameColour(then, now, [.. Enumerable.Range(0, count).Select(k => Corner(best.Start, k, count, best.Turned))]));
            return (best.Far, best.Start, best.Turned, other);
        }
        static int Corner(int start, int k, int count, bool turned) => (turned ? start - k + count : start + k) % count;
    }

    // The earlier vertex a later one is, by the faces that are each other: the nearest they say.
    private static int[] OfFaces(MeshFile before, MeshFile after, (MeshFace Face, MeshFaceGroup Group, string Part)[] oldFaces, (MeshFace Face, MeshFaceGroup Group, string Part)[] newFaces, Pair[] pairs)
    {
        var match = new int[after.Vertices.Count];
        Array.Fill(match, -1);
        for (var f = 0; f < pairs.Length; f++)
            for (var k = 0; k < pairs[f].At.Length; k++)
            {
                var (v, o) = (newFaces[f].Face.Vertices[k], oldFaces[pairs[f].Old].Face.Vertices[pairs[f].At[k]]);
                if (match[v] < 0 || Vector3.DistanceSquared(before.Vertices[o], after.Vertices[v]) < Vector3.DistanceSquared(before.Vertices[match[v]], after.Vertices[v])) match[v] = o;
            }
        return match;
    }

    private static string BoneOf(MeshFile mesh, MeshFace face) => mesh.WeightsOf(face.Vertices[0]) is { Length: > 0 } weights ? weights.MaxBy(w => w.Weight).Bone : "";

    // The largest first.
    private void Tell(string which, MeshFile mesh, IEnumerable<MeshFace> faces)
    {
        (MeshFace Face, float Area)[] its = [.. faces.Select(f => (f, Choice.Area(mesh, f).Length() * 0.5f)).OrderByDescending(f => f.Item2)];
        foreach (var (face, area) in its.Take(Told))
        {
            var tones = Enumerable.Range(0, face.Vertices.Length).Select(face.CornerTone).Distinct().Order().Select(t => t.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
            var bone = BoneOf(mesh, face);
            Left.Add(FormattableString.Invariant($"{which}: {(bone.Length > 0 ? bone + ", " : "")}{face.Gradient} {string.Join('/', tones)}, {face.Vertices.Length} corners round {Place(Choice.Middle(mesh, face))}, {area * 1e4f:0.##} cm2"));
        }
        if (its.Length > Told) Left.Add($"{which}: {its.Length - Told} more, all smaller");
    }

    // ---- reading a mesh ----

    private static (MeshFace Face, MeshFaceGroup Group, string Part)[] Drawn(MeshFile mesh) => [.. mesh.Groups.SelectMany(g => g.Faces.Select(f => (f, g, g.Part ?? "")))];

    // A face by its vertices, whichever it starts with, in the earlier version's numbers (match).
    private static string Key(int[] vertices, int[] match)
    {
        int[] ids = [.. vertices.Select(v => match[v] >= 0 ? match[v] : -1 - v)];
        var first = 0;
        for (var i = 1; i < ids.Length; i++) if (ids[i] < ids[first]) first = i;
        return string.Join(' ', Enumerable.Range(0, ids.Length).Select(i => ids[(first + i) % ids.Length]));
    }

    private static void Add(Dictionary<string, List<int>> known, string key, int face)
    {
        if (!known.TryGetValue(key, out var list)) known[key] = list = [];
        list.Add(face);
    }

    private static int Take(Dictionary<string, List<int>> known, string key, bool[] left) =>
        known.TryGetValue(key, out var list) && list.FindIndex(f => left[f]) is >= 0 and var at ? list[at] : -1;

    // At: which corner of a each corner of b is.
    private static bool SameColour(MeshFace a, MeshFace b, int[] at)
    {
        if (a.Gradient != b.Gradient) return false;
        if (a.CornerTones == null && b.CornerTones == null) return MathF.Abs(a.Tone - b.Tone) < 0.0006f;
        for (var k = 0; k < at.Length; k++)
            if (at[k] < 0 || MathF.Abs(a.CornerTone(at[k]) - b.CornerTone(k)) >= 0.0006f) return false;
        return true;
    }

    private static bool SameWeights(MeshWeight[]? a, MeshWeight[]? b)
    {
        if ((a?.Length ?? 0) != (b?.Length ?? 0)) return false;
        foreach (var w in a ?? [])
            if (!b!.Any(o => o.Bone == w.Bone && MathF.Abs(o.Weight - w.Weight) < 0.0006f)) return false;
        return true;
    }

    // The normals the import gives every corner.
    private sealed class Light
    {
        private const float Close = 0.9962f;            // 5 degrees
        private readonly Vector3[] _normals;
        private readonly int[] _first;

        public Light(MeshFile mesh, (MeshFace Face, MeshFaceGroup Group, string Part)[] faces)
        {
            _normals = MeshImporter.ExportCornerNormals(mesh);
            _first = new int[faces.Length];
            for (var f = 1; f < faces.Length; f++) _first[f] = _first[f - 1] + faces[f - 1].Face.Vertices.Length;
        }

        public bool Same(int face, Light other, int otherFace, int[] at)
        {
            for (var k = 0; k < at.Length; k++)
                if (at[k] >= 0 && Vector3.Dot(_normals[_first[face] + k], other._normals[other._first[otherFace] + at[k]]) < Close) return false;
            return true;
        }
    }

    private static HashSet<(int, int)> Sharp(MeshFile mesh, int[] match) =>
        [.. mesh.SharpEdges.Select(e => MeshTopology.Key(match[e.A] >= 0 ? match[e.A] : -1 - e.A, match[e.B] >= 0 ? match[e.B] : -1 - e.B))];

    // How many faces of light it has: faces joined through edges that aren't sharp (MeshIslands).
    public static int Islands(MeshFile mesh) => Islands(mesh, out _);

    // of: each face's, -1: none.
    public static int Islands(MeshFile mesh, out int[] of)
    {
        var faces = mesh.Faces.Select(f => f.Vertices).ToArray();
        var smooth = new bool[faces.Length];
        var limit = new float[faces.Length];
        mesh.FaceShading(smooth, limit);
        MeshNormals.FaceNormals(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(mesh.Vertices), faces, out var usable, out var normals);
        of = MeshIslands.Find(faces, smooth, usable, MeshNormals.SharpSet(mesh.SharpEdges), (a, b) => MeshNormals.WithinAngle(a, b, normals, limit), out var count);
        return count;
    }

    private static Box Bounds(MeshFile mesh)
    {
        var box = Box.Empty;
        foreach (var face in mesh.Faces) foreach (var v in face.Vertices) box = box.With(mesh.Vertices[v]);
        return box;
    }

    // ---- words ----

    private void Value<T>(string name, T before, T after, string more = "")
    {
        if (!Equals(before, after)) Lines.Add(FormattableString.Invariant($"{name} {before} -> {after}{more}"));
    }

    private void Names(string what, IEnumerable<string> before, IEnumerable<string> after)
    {
        var (old, now) = (before.ToHashSet(StringComparer.Ordinal), after.ToHashSet(StringComparer.Ordinal));
        var (made, lost) = (now.Where(n => !old.Contains(n)).ToArray(), old.Where(n => !now.Contains(n)).ToArray());
        if (made.Length > 0) Lines.Add($"new {what}{(made.Length > 1 ? "s" : "")} {Look.Few(made)}");
        if (lost.Length > 0) Lines.Add($"no {what}{(lost.Length > 1 ? "s" : "")} {Look.Few(lost)} any more");
    }

    // Row by row, each as the file says it.
    private void Swings(MeshSwing? before, MeshSwing? after)
    {
        if (ReferenceEquals(before, after)) return;
        Dictionary<string, string> Of(MeshSwing? swing) => MeshFile.SwingText(swing).Split('\n', StringSplitOptions.TrimEntries).Where(l => l.StartsWith("body ", StringComparison.Ordinal) || l.StartsWith("bone ", StringComparison.Ordinal)).ToDictionary(l => string.Join(' ', l.Split(' ').Take(2)));
        var (old, now) = (Of(before), Of(after));
        Names("swing row", old.Keys, now.Keys);
        foreach (var (row, says) in now)
            if (old.TryGetValue(row, out var was) && was != says) Lines.Add($"swing {was} -> {says}");
    }

    private static void Count(Dictionary<string, (int New, int Gone, int Moved)> parts, string part, (int New, int Gone, int Moved) more)
    {
        var (a, b, c) = parts.GetValueOrDefault(part);
        parts[part] = (a + more.New, b + more.Gone, c + more.Moved);
    }

    public static string Place(Vector3 p) => FormattableString.Invariant($"{p.X:0.###},{p.Y:0.###},{p.Z:0.###}");
    public static string Length(float metres) => metres >= 1f ? FormattableString.Invariant($"{metres:0.00} m") : metres >= 0.01f ? FormattableString.Invariant($"{metres * 100:0.#} cm") : FormattableString.Invariant($"{metres * 1000:0.#} mm");
    private static string Size(Box box) => FormattableString.Invariant($"{box.Size.X:0.000} x {box.Size.Y:0.000} x {box.Size.Z:0.000} m");
}
