//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What is worn under something and comes through it in motion: skin through a sleeve, a shirt through a jacket. Both show their fronts,
//  so no back of a face tells it (MeshBacks), and it is there for a few frames, so no pose picked for something else shows it.
//
//  At rest each triangle that has another piece close over it is remembered with the place over it. In every other frame of every clip,
//  or of a take of the game, it is asked whether it stands out over that place by now. What does is looked at where it is most: it counts when the cloth
//  still lies right behind it (else it slid out at a hem, as an arm does) and one sees it.
//

using System.Numerics;
using System.Runtime.CompilerServices;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class Under
{
    public const string What = "what lies under comes through";
    private const float Close = 0.022f;                 // of the height, 4 cm on a person: what lies so near over it covers it
    private const float Out = 0.0017f;                  // of the height, 3 mm: so far out is out
    private const float Amid = 0.3f;                    // of its outline, that has the cloth beside it: where a leg comes out at a collar a fifth and less has
    private const int Stride = 2, Size = 420, Sides = 24, Tries = 3;

    private readonly record struct Over(int Triangle, int By, float U, float V);

    private sealed class Layers
    {
        public required Skin Skin;
        public required Over[] Covered;
        public required int[] Places;                   // that these go by
        public required int[] Piece;                    // of a place
    }

    private static readonly ConditionalWeakTable<Model, Layers> Known = [];

    // In these of its clips, of an older mesh as the newer one plays them; its test poses only where it has none.
    public static List<Finding> In(Game game, Model model, IReadOnlyList<MeshBacks.Sight> sights, string[]? only = null, Model? newer = null)
    {
        if (!model.Rigged) return [];
        var plays = newer ?? model;
        List<(string, Take)> takes = [.. (only is { Length: > 0 } ? only : [.. plays.Played]).Select(c => plays.Listed(c)).OfType<MeshClipRef>().Select(c => (c.Name, model.Take(plays.Read(c))))];
        if (takes.Count == 0 && only is not { Length: > 0 } && TestPoses.Of(game, model) is { } test) takes.Add((TestPoses.Called, test));
        return Of(model, takes, sights);
    }

    // Of all these takes: a place once, in the frame that shows most of it, with the clips that show it too.
    public static List<Finding> Of(Model model, IReadOnlyList<(string Name, Take Take)> takes, IReadOnlyList<MeshBacks.Sight> sights)
    {
        if (!model.Rigged || model.Skeleton.Vertices.Length == 0 || takes.Count == 0) return [];
        var its = Known.GetValue(model, Read);
        if (its.Covered.Length == 0) return [];
        var (skin, covered) = (its.Skin, its.Covered);

        // ---- which stand out, frame by frame ----
        var each = new List<(int Take, float Frame, int[] Which)>[takes.Count];
        Parallel.For(0, takes.Count, Skin.Quarter, c =>
        {
            var (take, all) = (takes[c].Take, each[c] = []);
            var (local, offsets, world, joints, at) = (new JointPose[take.Mesh.JointCount], new JointPose[take.Mesh.JointCount], new Matrix4x4[take.Mesh.JointCount], new Matrix4x4[take.Mesh.JointCount], new Vector3[skin.Rest.Length]);
            var which = new List<int>();
            for (var f = 0; f < take.Clip.FrameCount; f += takes[c].Name == TestPoses.Called ? TestPoses.Step : Stride)
            {
                var time = f / take.Clip.SampleRate;
                take.Sample(time, local, offsets);
                take.Mesh.ComputeSkin(local, world, joints);
                foreach (var p in its.Places) at[p] = skin.Placed(joints, p);
                which.Clear();
                for (var i = 0; i < covered.Length; i++) if (Stands(skin, covered[i], at)) which.Add(i);
                if (which.Count > 0) all.Add((c, MathF.Round(time * take.Fps, 2), [.. which]));
            }
        });
        var frames = each.SelectMany(e => e).ToArray();
        if (frames.Length == 0) return [];

        // ---- those that touch are one place ----
        var place = Together(skin, covered, [.. frames.SelectMany(f => f.Which).Distinct()]);
        var found = new List<Finding>();
        var rest = Breaks.Flat(model.Pose());
        Vector3[] eyes = sights.Count == 0 ? [.. MeshBacks.Views.Where(v => v.Y > -0.1f)] : [.. sights.Select(s => s.From)];
        var every = Math.Max(1, eyes.Length / Sides);
        (Vector3 From, float Scale)[] from = [.. eyes.Select((e, i) => (e, sights.Count == 0 ? 0f : sights[i].Scale)).Where((_, i) => i % every == 0)];
        var before = new HashSet<int>();
        foreach (var (eye, _) in from) if (rest.Draw(eye, Size) is { } p) for (var i = 0; i < p.Face.Length; i++) if (p.Face[i] >= 0 && !p.Back[i]) before.Add(p.Face[i]);

        var best = new Dictionary<int, Dictionary<int, (float Area, int Frame)>>();       // of each place, of each take
        for (var f = 0; f < frames.Length; f++)
            foreach (var group in frames[f].Which.GroupBy(i => place[i]))
            {
                var area = group.Sum(i => skin.Area(skin.Rest, covered[i].Triangle));
                if (!best.TryGetValue(group.Key, out var of)) best[group.Key] = of = [];
                if (!of.TryGetValue(frames[f].Take, out var most) || area > most.Area) of[frames[f].Take] = (area, f);
            }
        var least = 1e-5f * skin.Size * skin.Size;
        var asked = best.Where(b => b.Value.Values.Max(v => v.Area) > least).ToArray();
        Parallel.ForEach(asked, Skin.Quarter, one =>
        {
            var order = one.Value.OrderByDescending(v => v.Value.Area).ToArray();
            foreach (var (t, (_, f)) in order.Take(Tries))
            {
                var take = takes[t].Take;
                var surfaces = model.Pose(take, frames[f].Frame / take.Fps);
                var at = new Vector3[skin.Rest.Length];
                for (var i = 0; i < at.Length; i++) at[i] = surfaces[0].Vertices[skin.First[i]].Position;
                var those = frames[f].Which.Where(i => place[i] == one.Key && !before.Contains(covered[i].Triangle) && Behind(its, at, covered[i])).Select(i => covered[i].Triangle).ToHashSet();
                int[] over = [.. frames[f].Which.Where(i => those.Contains(covered[i].Triangle)).Select(i => covered[i].By)];
                if (those.Count == 0) continue;
                var covering = over.Select(x => its.Piece[skin.Corners[x * 3]]).ToHashSet();
                var (seen, share, eye, worth, round) = (0f, 0f, Vector3.Zero, 0f, 0f);
                var picture = Breaks.Flat(surfaces);
                foreach (var (e, scale) in from)
                {
                    if (picture.Draw(e, Size) is not { } p) continue;
                    var area = p.Pixel * p.Pixel * p.Face.Where((x, i) => x >= 0 && !p.Back[i] && those.Contains(x)).Count();
                    if ((scale > 0f ? area * scale * scale : area) is var much && much > worth) (seen, share, eye, worth, round) = (area, scale > 0f ? much : 0f, e, much, Round(its, p, those, covering));
                }
                if (sights.Count == 0 ? seen < 1e-4f * skin.Size * skin.Size : MathF.Sqrt(share) * 1080f < Faults.Plainly || round < Amid) continue;
                var middles = those.Select(x => (Was: Middle(skin, skin.Rest, x), Now: Middle(skin, at, x))).ToArray();
                string[] others = [.. order.Where(o => o.Key != t && o.Value.Area > 0.5f * order[0].Value.Area).Select(o => takes[o.Key].Name)];
                var finding = new Finding
                {
                    What = What, Clip = takes[t].Name, Frame = frames[f].Frame, Area = seen, Share = share, From = eye, At = middles.Aggregate(Vector3.Zero, (s, m) => s + m.Was) / middles.Length, Seen = middles.Aggregate(Vector3.Zero, (s, m) => s + m.Now) / middles.Length,
                    Faces = [.. those.Select(x => surfaces[0].Faces![x]).Where(x => x >= 0).Distinct().Order()], By = [.. over.Select(x => surfaces[0].Faces![x]).Where(x => x >= 0).Distinct().Order()], Note = others.Length > 0 ? $"also in {(others.Length > 4 ? $"{others.Length} more clips: " : "")}{Look.Few(others, 4)}" : "",
                };
                if (finding.Faces.Length > 0) lock (found) found.Add(finding);
                return;
            }
        });
        return [.. found.OrderByDescending(f => f.Share).ThenByDescending(f => f.Area)];
    }

    private static Vector3 Middle(Skin skin, Vector3[] at, int t) => (at[skin.Corners[t * 3]] + at[skin.Corners[t * 3 + 1]] + at[skin.Corners[t * 3 + 2]]) / 3f;
    private static Vector3 Normal(Skin skin, Vector3[] at, int t) => Vector3.Cross(at[skin.Corners[t * 3 + 1]] - at[skin.Corners[t * 3]], at[skin.Corners[t * 3 + 2]] - at[skin.Corners[t * 3]]);

    // Out over the place that lay over it, and not slid far from under it.
    private static bool Stands(Skin skin, in Over o, Vector3[] at)
    {
        var (a, b, c) = (at[skin.Corners[o.By * 3]], at[skin.Corners[o.By * 3 + 1]], at[skin.Corners[o.By * 3 + 2]]);
        var normal = Vector3.Cross(b - a, c - a);
        if (normal.LengthSquared() < 1e-16f) return false;
        normal = Vector3.Normalize(normal);
        var way = Middle(skin, at, o.Triangle) - (a + (b - a) * o.U + (c - a) * o.V);
        var high = Vector3.Dot(way, normal);
        return high > Out * skin.Size && high < Close * skin.Size && (way - normal * high).Length() < 0.5f * Close * skin.Size;
    }

    // How much of its outline in the picture borders on what covered it.
    private static float Round(Layers its, MeshBacks.Picture p, HashSet<int> those, HashSet<int> covering)
    {
        var (cloth, all) = (0, 0);
        for (var i = p.Width; i < p.Face.Length - p.Width; i++)
        {
            if (p.Face[i] < 0 || p.Back[i] || !those.Contains(p.Face[i])) continue;
            foreach (var n in new[] { i - 1, i + 1, i - p.Width, i + p.Width })
            {
                if (p.Face[n] >= 0 && those.Contains(p.Face[n])) continue;
                all++;
                if (p.Face[n] >= 0 && p.Face[n] < its.Skin.Count && covering.Contains(its.Piece[its.Skin.Corners[p.Face[n] * 3]])) cloth++;
            }
        }
        return all == 0 ? 0f : (float)cloth / all;
    }

    // Whether the piece that covered it lies close behind it now, its front the same way.
    private static bool Behind(Layers its, Vector3[] at, in Over o)
    {
        var (skin, piece) = (its.Skin, its.Piece[its.Skin.Corners[o.By * 3]]);
        var (from, way) = (Middle(skin, at, o.Triangle), Normal(skin, at, o.Triangle));
        if (way.LengthSquared() < 1e-16f) return false;
        way = -Vector3.Normalize(way);
        for (var t = 0; t < skin.Count; t++)
            if (its.Piece[skin.Corners[t * 3]] == piece && Hit(skin, at, t, from, way) is { } hit && hit.Far < Close * skin.Size && Vector3.Dot(Normal(skin, at, t), way) < 0f) return true;
        return false;
    }

    private static (float Far, float U, float V)? Hit(Skin skin, Vector3[] at, int t, Vector3 from, Vector3 way)
    {
        var a = at[skin.Corners[t * 3]];
        var (u, v) = (at[skin.Corners[t * 3 + 1]] - a, at[skin.Corners[t * 3 + 2]] - a);
        var p = Vector3.Cross(way, v);
        var det = Vector3.Dot(u, p);
        if (MathF.Abs(det) < 1e-12f) return null;
        var s = from - a;
        var x = Vector3.Dot(s, p) / det;
        var q = Vector3.Cross(s, u);
        var y = Vector3.Dot(way, q) / det;
        var far = Vector3.Dot(v, q) / det;
        return x < 0f || y < 0f || x + y > 1f || far <= 0f ? null : (far, x, y);
    }

    // What lies over what at rest: another piece, of another colour (else nobody sees it).
    private static Layers Read(Model model)
    {
        var skin = new Skin(model.Skeleton);
        var piece = Enumerable.Range(0, skin.Rest.Length).ToArray();
        int Root(int p) { while (piece[p] != p) p = piece[p] = piece[piece[p]]; return p; }
        for (var t = 0; t < skin.Count; t++) for (var e = 1; e < 3; e++) piece[Root(skin.Corners[t * 3 + e])] = Root(skin.Corners[t * 3]);
        for (var p = 0; p < piece.Length; p++) piece[p] = Root(p);

        var (sources, faces) = (model.Whole.Mesh.Faces.ToArray(), model.Pose()[0].Faces!);
        static float Tone(MeshFace f) => f.CornerTones is { Length: > 0 } tones ? tones.Average() : f.Tone;
        bool Alike(int a, int b) => faces[a] < 0 || faces[b] < 0 || sources[faces[a]].Gradient == sources[faces[b]].Gradient && MathF.Abs(Tone(sources[faces[a]]) - Tone(sources[faces[b]])) < 0.06f;

        // Triangles by the cells they reach into.
        var reach = Close * skin.Size;
        // No face over more than some cells: a floor is one face.
        var longest = 0f;
        for (var t = 0; t < skin.Corners.Length; t += 3)
            for (var e = 0; e < 3; e++) longest = MathF.Max(longest, Vector3.Distance(skin.Rest[skin.Corners[t + e]], skin.Rest[skin.Corners[t + (e + 1) % 3]]));
        var cell = MathF.Max(reach, longest / 16f);
        (int, int, int) Of(Vector3 p) => ((int)MathF.Floor(p.X / cell), (int)MathF.Floor(p.Y / cell), (int)MathF.Floor(p.Z / cell));
        var cells = new Dictionary<(int, int, int), List<int>>();
        for (var t = 0; t < skin.Count; t++)
        {
            var (a, b, c) = (skin.Rest[skin.Corners[t * 3]], skin.Rest[skin.Corners[t * 3 + 1]], skin.Rest[skin.Corners[t * 3 + 2]]);
            var (low, high) = (Of(Vector3.Min(a, Vector3.Min(b, c))), Of(Vector3.Max(a, Vector3.Max(b, c))));
            for (var x = low.Item1; x <= high.Item1; x++) for (var y = low.Item2; y <= high.Item2; y++) for (var z = low.Item3; z <= high.Item3; z++)
                if (cells.TryGetValue((x, y, z), out var there)) there.Add(t); else cells[(x, y, z)] = [t];
        }
        var covered = new Over?[skin.Count];
        Parallel.For(0, skin.Count, Skin.Quarter, t =>
        {
            var normal = Normal(skin, skin.Rest, t);
            if (!skin.Fair(t) || normal.LengthSquared() < 1e-16f) return;
            var (from, way, own) = (Middle(skin, skin.Rest, t), Vector3.Normalize(normal), piece[skin.Corners[t * 3]]);
            var (low, high) = (Of(Vector3.Min(from, from + way * reach)), Of(Vector3.Max(from, from + way * reach)));
            var nearest = reach;
            for (var x = low.Item1; x <= high.Item1; x++) for (var y = low.Item2; y <= high.Item2; y++) for (var z = low.Item3; z <= high.Item3; z++)
                foreach (var o in cells.GetValueOrDefault((x, y, z)) ?? [])
                    if (piece[skin.Corners[o * 3]] != own && Vector3.Dot(Normal(skin, skin.Rest, o), way) > 0f && !Alike(t, o) && Hit(skin, skin.Rest, o, from, way) is { } hit && hit.Far < nearest) (nearest, covered[t]) = (hit.Far, new Over(t, o, hit.U, hit.V));
        });
        Over[] all = [.. covered.OfType<Over>()];
        return new Layers { Skin = skin, Covered = all, Piece = piece, Places = [.. all.SelectMany(o => new[] { o.Triangle, o.By }).SelectMany(t => new[] { skin.Corners[t * 3], skin.Corners[t * 3 + 1], skin.Corners[t * 3 + 2] }).Distinct()] };
    }

    private static Dictionary<int, int> Together(Skin skin, Over[] covered, int[] which)
    {
        var (first, of) = (new Dictionary<int, int>(), which.ToDictionary(i => i, i => i));
        int Root(int i) { while (of[i] != i) i = of[i] = of[of[i]]; return i; }
        foreach (var i in which)
            for (var e = 0; e < 3; e++)
                if (first.TryGetValue(skin.Corners[covered[i].Triangle * 3 + e], out var other)) of[Root(i)] = Root(other); else first[skin.Corners[covered[i].Triangle * 3 + e]] = i;
        return which.ToDictionary(i => i, Root);
    }
}
