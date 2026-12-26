//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Points of two open edges that lie on each other, or a hair apart, and are not one: at rest nobody sees it, and in motion a
//  gap opens where they hang on their bones differently. Two that never part are meant to be two, a plate on a coat or the two
//  sides of a sheet, and are not told, nor is what parts where nobody sees inside, two legs' rims under a shirt: so every clip is
//  gone through, and the test poses.
//

using System.Numerics;
using System.Runtime.CompilerServices;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

// One place: its vertices, the faces at them, and the moment in which they are farthest apart.
public sealed record Loose(int[] Vertices, HashSet<int> Faces, Vector3 At, float Reach, float Gap, string Clip, float Frame)
{
    private const float OnEach = 0.001f, Opens = 0.0025f, Together = 0.12f;       // m; of the mesh's height; m
    private const int Stride = 3, Tried = 4;            // frames; clips in which one looks whether it is seen

    public string Says => FormattableString.Invariant($"{Vertices.Length} points lie on others and are not welded: they part by {Gap * 100f:0.#} cm in {Clip} frame {Frame:0}; near:{At.X:0.###},{At.Y:0.###},{At.Z:0.###},{Reach:0.###}");
    public string Step(string mesh) => FormattableString.Invariant($"edit {mesh} do=\"weld vertices:{string.Join(',', Vertices)} within=0.001 weights=mean\"");

    // The largest gap first.
    public static Loose[] Of(Studio studio, Model model, IReadOnlyList<MeshBacks.Sight> sights) => Of(model, sights, model.Rigged ? Takes(studio, model) : []);

    private static Loose[] Of(Model model, IReadOnlyList<MeshBacks.Sight> sights, List<(string Name, Take Take)> takes) =>
        KeptOf.Get(model, $"loose {string.Join(',', takes.Select(t => $"{t.Name}={TakeKey.Of(t.Take)}"))} {KeptOf.Sights(sights)}", () => Find(model, sights, takes));

    private static List<(string Name, Take Take)> Takes(Studio studio, Model model)
    {
        List<(string Name, Take Take)> takes = [.. model.Readable(out _).Select(c => (c, model.Take(c)))];     // `rig` tells of the others
        if (TestPoses.Of(studio.Game, model) is { } test) takes.Add((TestPoses.Called, test));
        return takes;
    }

    private static Loose[] Find(Model model, IReadOnlyList<MeshBacks.Sight> sights, List<(string Name, Take Take)> takes)
    {
        var mesh = model.Source;
        if (!model.Rigged || mesh.Vertices.Count == 0) return [];
        var pairs = Pairs(mesh);
        if (pairs.Count == 0) return [];
        using var spent = Spent.On(Spent.Loose);

        var joints = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var j = 0; j < model.Skeleton.JointNames.Length; j++) joints.TryAdd(model.Skeleton.JointNames[j], j);
        var hangs = pairs.SelectMany(p => new[] { p.A, p.B }).Distinct().ToDictionary(v => v, v => (mesh.WeightsOf(v) ?? []).Where(w => joints.ContainsKey(w.Bone)).Select(w => (Joint: joints[w.Bone], w.Weight)).ToArray());

        if (takes.Count == 0) return [];                // nothing moves it

        var gaps = new (float Gap, float Frame)[takes.Count][];
        Parallel.For(0, takes.Count, Skin.Quarter, t =>
        {
            var take = takes[t].Take;
            var count = take.Mesh.JointCount;
            var (pose, offsets, world, skin, best) = (new JointPose[count], new JointPose[count], new Matrix4x4[count], new Matrix4x4[count], gaps[t] = new (float, float)[pairs.Count]);
            for (var f = 0; f < take.Clip.FrameCount; f += Stride)
            {
                take.Sample(f / take.Clip.SampleRate, pose, offsets);
                take.Mesh.ComputeSkin(pose, world, skin);
                for (var i = 0; i < best.Length; i++)
                    if (Vector3.Distance(Hung(pairs[i].A, skin), Hung(pairs[i].B, skin)) is var gap && gap > best[i].Gap) best[i] = (gap, f / take.Clip.SampleRate * take.Fps);
            }
        });

        var least = Opens * MathF.Max(mesh.Vertices.Max(p => p.Y) - mesh.Vertices.Min(p => p.Y), 1e-3f);
        var most = pairs.Select((_, i) => gaps.Max(g => g[i].Gap)).ToArray();
        // One place: what lies together, or hangs together by edges.
        var next = new Dictionary<int, HashSet<int>>();
        foreach (var face in mesh.Faces)
            if (MeshFile.IsFaceUsable(face, mesh.Vertices.Count))
                for (var i = 0; i < face.Vertices.Length; i++)
                {
                    var (a, b) = (face.Vertices[i], face.Vertices[(i + 1) % face.Vertices.Length]);
                    if (!next.TryGetValue(a, out var there)) next[a] = there = [];
                    there.Add(b);
                }
        bool Joined(int a, int b) => next.TryGetValue(a, out var there) && there.Contains(b) || next.TryGetValue(b, out there) && there.Contains(a);
        var places = new List<(int First, HashSet<int> Its)>();
        var left = Enumerable.Range(0, pairs.Count).Where(i => most[i] >= least).OrderByDescending(i => most[i]).ToList();
        while (left.Count > 0)
        {
            var place = new List<int> { left[0] };
            left.RemoveAt(0);
            for (var i = 0; i < place.Count; i++)
            {
                var (a, b) = pairs[place[i]];
                var more = left.Where(o => Vector3.Distance(mesh.Vertices[pairs[o].A], mesh.Vertices[a]) < Together || Joined(a, pairs[o].A) || Joined(b, pairs[o].B) || Joined(a, pairs[o].B) || Joined(b, pairs[o].A)).ToArray();
                place.AddRange(more);
                left.RemoveAll(more.Contains);
            }
            places.Add((place[0], [.. place.SelectMany(i => new[] { pairs[i].A, pairs[i].B })]));
        }
        var found = new List<Loose>();
        foreach (var (first, its) in places)
        {
            var faces = mesh.Faces.Select((face, n) => (Face: face, N: n)).Where(f => f.Face.Vertices.Any(its.Contains)).Select(f => f.N).ToHashSet();
            foreach (var t in Enumerable.Range(0, takes.Count).Where(t => gaps[t][first].Gap >= least).OrderByDescending(t => gaps[t][first].Gap).Take(Tried))
            {
                var (gap, frame) = gaps[t][first];
                if (!Faults.SeesIn(model, takes[t].Name, frame, faces, sights)) continue;
                var at = its.Aggregate(Vector3.Zero, (sum, v) => sum + mesh.Vertices[v]) / its.Count;
                found.Add(new Loose([.. its.Order()], faces, at, its.Max(v => Vector3.Distance(mesh.Vertices[v], at)) + 0.005f, gap, takes[t].Name, frame));
                break;
            }
        }
        return [.. found];

        Vector3 Hung(int v, Matrix4x4[] skin)
        {
            var (p, total) = (Vector3.Zero, 0f);
            foreach (var (joint, w) in hangs[v]) (p, total) = (p + Vector3.Transform(mesh.Vertices[v], skin[joint]) * w, total + w);
            return total > 0f ? p / total : mesh.Vertices[v];
        }
    }

    // Of two open edges, on each other, and hung otherwise.
    private static List<(int A, int B)> Pairs(MeshFile mesh)
    {
        var edges = new Dictionary<(int, int), int>();
        foreach (var group in mesh.Groups)
        {
            if (group.Role is MeshRole.Collision or MeshRole.Shot) continue;
            foreach (var face in group.Faces)
                if (MeshFile.IsFaceUsable(face, mesh.Vertices.Count))
                    for (var i = 0; i < face.Vertices.Length; i++)
                    {
                        var (a, b) = (face.Vertices[i], face.Vertices[(i + 1) % face.Vertices.Length]);
                        var key = (Math.Min(a, b), Math.Max(a, b));
                        edges[key] = edges.GetValueOrDefault(key) + 1;
                    }
        }
        var cells = new Dictionary<(int, int, int), List<int>>();
        var found = new List<(int A, int B)>();
        foreach (var v in edges.Where(e => e.Value == 1).SelectMany(e => new[] { e.Key.Item1, e.Key.Item2 }).Distinct().Order())
        {
            var p = mesh.Vertices[v];
            var (x, y, z) = ((int)MathF.Floor(p.X / OnEach), (int)MathF.Floor(p.Y / OnEach), (int)MathF.Floor(p.Z / OnEach));
            for (var n = 0; n < 27; n++)
                if (cells.TryGetValue((x + n % 3 - 1, y + n / 3 % 3 - 1, z + n / 9 - 1), out var there))
                    foreach (var o in there)
                        if (Vector3.Distance(mesh.Vertices[o], p) <= OnEach && !edges.ContainsKey((o, v)) && !Same(mesh.WeightsOf(o), mesh.WeightsOf(v))) found.Add((o, v));
            if (!cells.TryGetValue((x, y, z), out var its)) cells[(x, y, z)] = its = [];
            its.Add(v);
        }
        return found;
    }

    private static bool Same(MeshWeight[]? a, MeshWeight[]? b)
    {
        if (a == null || b == null) return a == b;
        return a.Length == b.Length && a.All(w => b.Any(o => o.Bone == w.Bone && MathF.Abs(o.Weight - w.Weight) < 0.002f));
    }
}
