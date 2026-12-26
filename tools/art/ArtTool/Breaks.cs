//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Where a rig breaks: a mesh in the frames its own clips play, what is wrong there (Skin) and how much of it
//  one sees.
//
//  Every clip is measured roughly at every third frame; then a few dozen poses, the worst of each joint, the
//  furthest its limbs go and those least alike, are measured whole and looked at from round about, or from
//  where the game's cameras are. What the body hides is no fault. Faces that lie together are one place, a
//  place is told in the pose that shows most of it.
//
//  Its skeleton's test poses (TestPoses) are measured beside the clips and kept apart: a place that breaks in both is the clip's.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public readonly record struct Played(string Clip, float Frame);

public sealed class Break
{
    public required string What;                        // Breaks.Stretched ...
    public required int Joint;
    public string Place = "";                           // the joint's name
    public Played In;
    public float Much;                                  // times, degrees, share: as Skin says it
    public float Area;                                  // seen, m2
    public float Share;                                 // of the picture of the game's camera whose height is 1; 0 without one
    public string Why = "";                             // where it says more than the number: how far the joint is turned
    public int[] Faces = [];                            // of the whole
    public Vector3 At, Rest, From;                      // its middle in the pose and at rest, and where it is seen best from
    public List<string> Clips = [];                     // that show it at least half as large
    public float Lines, Folds;                          // new ones across it, as one sees them (Streaks)
    public bool Test;                                   // in a test pose, which nobody plays
    public bool Seen => Lines >= Streaks.Most || Folds >= Streaks.MostFolds;

    public float Pixels => MathF.Sqrt(Share) * 1080f;
}

public sealed partial class Breaks
{
    public const string Pinched = "pinched", Twisted = "twisted", Stretched = "stretched", Squashed = "squashed", Odd = "out of proportion";
    public static readonly string[] Kinds = [Pinched, Twisted, Stretched, Squashed, Odd];

    public const float SquashMost = 2f * Skin.StretchMost;
    private const int Stride = 3, Unlikes = 16, Size = 420;
    private const float Least = 2e-5f;                  // of its height squared, seen: less is a speck

    public readonly Model Model;
    public readonly Skin Skin;
    public readonly List<string> Failed = [];           // clips that could not be played, and why
    public readonly List<Break> Found = [];             // the largest first
    public readonly List<(string Name, Played At)> Furthest = [];       // an arm raised, a leg lifted: the furthest its clips go
    public int Clips, Frames, Looked;
    public Blame Blame => _blame ??= new Blame(Model.Name, Model.Source);
    private Blame? _blame;
    public Played First => new((_takes.Keys.FirstOrDefault(c => !IsTest(c)) ?? _takes.Keys.First()), 0f);
    public bool Tested => _test != null;                // its skeleton's test poses were looked at as well

    private readonly Rings _rings;
    private readonly Dictionary<string, Take> _takes = new(StringComparer.OrdinalIgnoreCase);

    private readonly Take? _test;
    private bool IsTest(string clip) => _test != null && clip == TestPoses.Called;

    // only: these of its clips; none: all it plays. poses: these as well. take: where a clip comes from, if not from it. test: its
    // skeleton's test poses, to be looked at besides. alone: in `poses` and no others. near: only places that have one of these faces.
    public Breaks(Model model, string[] only, IReadOnlyList<MeshBacks.Sight> sights, IEnumerable<Played>? poses = null, Func<string, Take>? take = null, Take? test = null, bool alone = false, Near? near = null)
    {
        Model = model;
        model.Bake(only.Length > 0 ? only : model.Played);
        (Skin, _rings) = (Skin.Of(model.Skeleton), Rings.Of(model));
        foreach (var clip in only.Length > 0 ? only : [.. model.Played])
            try { _takes[clip] = take?.Invoke(clip) ?? model.Take(clip); }
            catch (ArtException e) { Failed.Add(e.Message); }
        Clips = _takes.Count;
        Frames = _takes.Values.Sum(t => t.Clip.FrameCount);
        KeyValuePair<string, Take>[] own = [.. _takes];
        if (test != null && _takes.TryAdd(TestPoses.Called, test)) _test = test;
        var key = KeyOf(sights, poses, alone, near);
        if (key != default && Read(key)) return;
        List<Played> asked = alone ? [] : Worst(own, 3);
        if (_test != null) asked.AddRange(Worst([new(TestPoses.Called, _test)], 1));
        if (poses != null) asked = [.. asked.Union(poses.Where(p => _takes.ContainsKey(p.Clip)))];
        Looked = asked.Count;
        See(asked, sights, near);
        if (key != default) Write(key);
    }

    public Take TakeOf(Played pose) => _takes[pose.Clip];

    // A number a triangle, 1 at the limit: for the heat.
    public float[] Heat(Played pose, string kind)
    {
        var posed = Skin.At(TakeOf(pose), pose.Frame, out _, out var skin);
        return Heat(Skin, _rings, posed, skin, kind);
    }

    public static float[] Heat(Skin skin, Rings rings, Skin.Posed posed, Matrix4x4[] joints, string kind)
    {
        if (kind == Pinched) return rings.Heat(joints);
        var (values, limit) = kind switch { Twisted => (posed.Twisted, Skin.TwistMost), Stretched => (posed.Stretched, Skin.StretchMost), Squashed => (posed.Squashed, SquashMost), _ => (posed.Odd, 1f) };
        return [.. values.Select(v => v / limit)];
    }

    // ---- which poses ----

    // The worst few of each joint. Of test poses the poses alone, not the way from one to the next.
    private List<Played> Worst(KeyValuePair<string, Take>[] takes, int few)
    {
        using var spent = Spent.On(Spent.Frames);
        var count = Skin.Names.Length;
        var each = new (float Sum, float Frame)[takes.Length][];
        var joints = new Vector3[takes.Length][][];
        var thinnest = new Dictionary<int, (Rings.Thin Thin, float Frame)>[takes.Length];
        Parallel.For(0, takes.Length, Skin.Quarter, c =>
        {
            var take = takes[c].Value;
            var (scratch, at, sums) = (new Skin.Posed(Skin.Count), new Vector3[Skin.Rest.Length], new float[count]);
            var (pose, offsets, world, skin) = (new JointPose[count], new JointPose[count], new Matrix4x4[count], new Matrix4x4[count]);
            var best = each[c] = new (float, float)[count];
            var frames = Enumerable.Range(0, (take.Clip.FrameCount + Stride - 1) / Stride).Select(f => f * Stride).ToArray();
            joints[c] = new Vector3[frames.Length][];
            for (var f = 0; f < frames.Length; f++)
            {
                var time = frames[f] / take.Clip.SampleRate;
                take.Sample(time, pose, offsets);
                take.Mesh.ComputeSkin(pose, world, skin);
                joints[c][f] = [.. world.Select(m => m.Translation)];
                Skin.Place(skin, at);
                Skin.Sums(at, scratch, sums);
                for (var j = 0; j < sums.Length; j++) if (sums[j] > best[j].Sum) best[j] = (sums[j], time * take.Fps);
            }
            // Every frame of it: a joint is wrung for a moment.
            var thin = thinnest[c] = [];
            for (var f = 0; f < take.Clip.FrameCount; f += takes[c].Key == TestPoses.Called ? TestPoses.Step : 1)
            {
                take.Sample(f / take.Clip.SampleRate, pose, offsets);
                take.Mesh.ComputeSkin(pose, world, skin);
                foreach (var its in _rings.In(skin))
                    if (its.Left < Rings.LeftLeast && (!thin.TryGetValue(its.Joint, out var was) || its.Gone > was.Thin.Gone)) thin[its.Joint] = (its, f / take.Clip.SampleRate * take.Fps);
            }
        });
        Played Of(int c, int f) => new(takes[c].Key, MathF.Round(f * Stride / takes[c].Value.Clip.SampleRate * takes[c].Value.Fps, 2));

        var asked = new List<Played>();
        for (var j = 0; j < count; j++)
            foreach (var c in Enumerable.Range(0, takes.Length).Where(c => each[c][j].Sum > 0f).OrderByDescending(c => each[c][j].Sum).Take(few)) asked.Add(new Played(takes[c].Key, MathF.Round(each[c][j].Frame, 2)));
        foreach (var its in thinnest.SelectMany((t, c) => t.Values.Select(v => (v.Thin, At: new Played(takes[c].Key, MathF.Round(v.Frame, 2))))).GroupBy(t => t.Thin.Joint))
            asked.AddRange(its.OrderByDescending(t => t.Thin.Gone).Take(few).Select(t => t.At));
        if (takes.Any(t => IsTest(t.Key))) return asked.Count > 0 ? [.. asked.Distinct()] : [new Played(TestPoses.Called, TestPoses.Step)];
        Limbs(joints, Of);
        asked.AddRange(Furthest.Select(p => p.At));
        asked.AddRange(Unlike(joints, Of));
        return [.. asked.Distinct()];
    }

    // An arm at its highest, a leg at its highest and furthest back: against the body's own directions, so that
    // one who lies has no arm raised.
    private void Limbs(Vector3[][][] joints, Func<int, int, Played> of)
    {
        int J(string name) => Array.IndexOf(Skin.Canonical, name);
        int hips = J("hips"), neck = J("neck") >= 0 ? J("neck") : J("head"), left = J("leftupleg"), right = J("rightupleg");
        if (hips < 0 || neck < 0 || left < 0 || right < 0) return;
        void Most(string name, Func<Vector3[], float> far)
        {
            var (most, at) = (float.MinValue, default(Played));
            for (var c = 0; c < joints.Length; c++)
                for (var f = 0; f < joints[c].Length; f++)
                    if (far(joints[c][f]) is var value && value > most) (most, at) = (value, of(c, f));
            if (most > float.MinValue) Furthest.Add((name, at));
        }
        static float Along(Vector3 limb, Vector3 way) => limb.LengthSquared() < 1e-12f || way.LengthSquared() < 1e-12f ? float.MinValue : Vector3.Dot(Vector3.Normalize(limb), Vector3.Normalize(way));
        Vector3 Up(Vector3[] at) => Vector3.Normalize(at[neck] - at[hips]);
        Vector3 Ahead(Vector3[] at) => Vector3.Normalize(Vector3.Cross(at[left] - at[right], Up(at)));
        foreach (var side in new[] { "left", "right" })
        {
            int arm = J(side + "arm"), elbow = J(side + "forearm"), leg = J(side + "upleg"), knee = J(side + "leg");
            if (arm >= 0 && elbow >= 0)
            {
                Most($"{side} arm up", at => Along(at[elbow] - at[arm], Up(at)));
                Most($"{side} arm ahead", at => Along(at[elbow] - at[arm], Ahead(at)));
            }
            if (leg < 0 || knee < 0) continue;
            Most($"{side} leg up", at => Along(at[knee] - at[leg], Ahead(at) + 0.5f * Up(at)));
            Most($"{side} leg back", at => Along(at[knee] - at[leg], -Ahead(at)));
        }
    }

    // Poses that differ most from one another.
    private static List<Played> Unlike(Vector3[][][] joints, Func<int, int, Played> of)
    {
        var all = new List<(Played At, Vector3[] Joints)>();
        for (var c = 0; c < joints.Length; c++)
            for (var f = 0; f < joints[c].Length; f++) all.Add((of(c, f), [.. joints[c][f].Select(p => p - joints[c][f][0])]));
        if (all.Count == 0) return [];
        var (picks, least) = (new List<Played>(), new float[all.Count]);
        Array.Fill(least, float.MaxValue);
        for (var next = 0; picks.Count < Unlikes && least[next] > 1e-6f; next = Array.IndexOf(least, least.Max()))
        {
            picks.Add(all[next].At);
            for (var i = 0; i < least.Length; i++)
            {
                var sum = 0f;
                for (var j = 0; j < all[i].Joints.Length; j++) sum += Vector3.DistanceSquared(all[i].Joints[j], all[next].Joints[j]);
                least[i] = MathF.Min(least[i], sum);
            }
        }
        return picks;
    }

    // ---- what one sees of it ----

    // From where most of these triangles is seen.
    public static Vector3 Side(List<Surface> surfaces, HashSet<int> triangles)
    {
        var flat = Flat(surfaces);
        return Eyes.Select(e => (Eye: e, Seen: flat.Draw(e, Size) is { } p ? p.Pixel * p.Pixel * p.Face.Where((t, i) => t >= 0 && !p.Back[i] && triangles.Contains(t)).Count() : 0f)).MaxBy(s => s.Seen).Eye;
    }

    private static readonly Vector3[] Eyes = [.. MeshBacks.Views.Where(v => v.Y > -0.1f).Where((_, i) => i % 2 == 0)];

    private void See(List<Played> poses, IReadOnlyList<MeshBacks.Sight> sights, Near? near)
    {
        using var spent = Spent.On(Spent.Seen);
        var (count, streaks) = (Skin.Count, new Streaks(Skin, Model));
        // Many cameras are much alike: enough of them, spread.
        var from = sights.Count == 0 ? [.. Eyes.Select(e => new MeshBacks.Sight(e, 0f))] : sights.Where((_, i) => i % Math.Max(1, sights.Count / 24) == 0).ToArray();
        int[]? beside = near == null ? null : [.. Model.Pose()[0].Faces!.Take(count).Index().Where(f => near.Has(f.Item)).Select(f => f.Index)];
        var there = beside?.ToHashSet();
        // In the poses' order, whichever is done first: of two that are alike the same one is always told.
        var each = new List<Break>[poses.Count];
        Parallel.For(0, poses.Count, Skin.Quarter, n =>
        {
            var (pose, breaks) = (poses[n], each[n] = []);
            var take = _takes[pose.Clip];
            var posed = Skin.At(take, pose.Frame, out var at, out var skin, beside);
            var thins = _rings.Told(_rings.In(skin));
            if (there != null)
            {
                // Most poses strain nothing there: the skin elsewhere is not asked for then.
                bool Strained(int t) => posed.Twisted[t] > Skin.TwistMost || posed.Stretched[t] > Skin.StretchMost || posed.Squashed[t] > SquashMost || posed.Odd[t] > 1f;
                if (!Array.Exists(beside!, Strained) && !thins.Exists(i => Skin.Around(i.Ring.Places).Any(there.Contains))) return;
                posed = Skin.At(take, pose.Frame, out at, out skin);
            }
            var surfaces = Model.Pose(take, pose.Frame / take.Fps);
            var flat = Flat(surfaces);
            var places = new List<(string What, Func<int, float> Much, List<int> Place, Rings.Thin Thin)>();
            void Add(string what, Func<int, float> much, IEnumerable<int> which, Rings.Thin thin = default)
            {
                foreach (var place in Together(which)) if (near == null || place.Exists(t => near.Has(surfaces[0].Faces![t]))) places.Add((what, much, place, thin));
            }
            var ids = Enumerable.Range(0, count);
            foreach (var thin in thins) Add(Pinched, _ => thin.Left, Skin.Around(thin.Ring.Places), thin);
            Add(Twisted, t => posed.Twisted[t], ids.Where(t => posed.Twisted[t] > Skin.TwistMost));
            Add(Stretched, t => posed.Stretched[t], ids.Where(t => posed.Stretched[t] > Skin.StretchMost));
            Add(Squashed, t => posed.Squashed[t], ids.Where(t => posed.Squashed[t] > SquashMost));
            Add(Odd, t => posed.Odd[t], ids.Where(t => posed.Odd[t] > 1f));
            if (places.Count > 0) Judge();

            void Judge()
            {
                // Only these triangles are asked for, and those a line between them and their neighbours is seen by: the rest is not drawn.
                var asked = new bool[surfaces.Sum(s => s.Indices.Length / 3)];
                foreach (var (_, _, place, _) in places) streaks.Mark(place, asked);
                var seenFrom = flat.Fronts([.. from.Select(s => s.From)], asked, Math.Max(1, Skin.Quarter.MaxDegreeOfParallelism / poses.Count), Size);
                var (lines, folds, shown) = (streaks.New(surfaces[0], at), streaks.Folds(at), new HashSet<int>?[from.Length]);
                foreach (var (what, much, place, thin) in places)
                {
                    var (area, share, best, most) = (0f, 0f, 0, 0f);
                    for (var e = 0; e < from.Length; e++)
                    {
                        var (fronts, pixel) = seenFrom[e];
                        if (pixel <= 0f) continue;          // nothing is to be seen from there
                        var seen = pixel * pixel * place.Sum(t => fronts[t]);
                        var worth = sights.Count == 0 ? seen : seen * from[e].Scale * from[e].Scale;
                        if (worth <= most) continue;
                        (area, share, best, most) = (seen, sights.Count == 0 ? 0f : worth, e, worth);
                    }
                    // Of a thread one sees little: what spoils the picture is what is gone.
                    if (thin.Ring != null && area > 0f) (area, share) = (thin.Gone, sights.Count == 0 ? 0f : thin.Gone * from[best].Scale * from[best].Scale);
                    if (area < Least * Skin.Height * Skin.Height) continue;
                    var worst = place.MaxBy(much);
                    var j = thin.Ring != null ? thin.Joint : place.GroupBy(t => Skin.Joint[t]).MaxBy(g => g.Count())!.Key;
                    Vector3 Middle(Vector3[] of) => place.Aggregate(Vector3.Zero, (sum, t) => sum + of[Skin.Corners[t * 3]] + of[Skin.Corners[t * 3 + 1]] + of[Skin.Corners[t * 3 + 2]]) / (3f * place.Count);
                    var found = new Break
                    {
                        What = what, Joint = j, Place = Skin.Names[j], In = pose, Test = IsTest(pose.Clip), Much = much(worst), Area = area, Share = share, From = from[best].From, At = Middle(at), Rest = Middle(Skin.Rest), Clips = [pose.Clip], Why = thin.Ring != null ? _rings.Turned(thin.Joint, skin) : "",
                        Faces = [.. place.Select(t => surfaces[0].Faces![t]).Where(f => f >= 0).Distinct()],
                    };
                    if (found.Faces.Length == 0) continue;
                    if (what != Pinched)
                    {
                        var visible = shown[best] ??= [.. seenFrom[best].Fronts.Index().Where(f => f.Item > 0).Select(f => f.Index)];
                        (found.Lines, found.Folds) = (streaks.Across(lines, place, visible, area), streaks.Across(folds, place, visible, area));
                    }
                    breaks.Add(found);
                }
            }
        });

        // The same place in other poses, and what is more than half of a larger one's faces, is one: told where one sees it, if anywhere.
        foreach (var kind in each.SelectMany(e => e).OrderByDescending(b => b.Seen).ThenByDescending(b => b.Area).GroupBy(b => (b.What, b.Test)))
        {
            var kept = new List<(Break Break, HashSet<int> Faces)>();
            foreach (var b in kind)
            {
                var same = kept.Find(k => b.Faces.Count(k.Faces.Contains) * 3 > b.Faces.Length || k.Break.Joint == b.Joint && Vector3.Distance(k.Break.Rest, b.Rest) < 0.05f * Skin.Height);
                if (same.Break == null) { kept.Add((b, [.. b.Faces])); continue; }
                if (b.Area * 2f > same.Break.Area && !same.Break.Clips.Contains(b.In.Clip)) same.Break.Clips.Add(b.In.Clip);
                same.Faces.UnionWith(b.Faces);
            }
            Found.AddRange(kept.Select(k => k.Break));
        }
        Found.Sort((a, b) => sights.Count == 0 ? b.Area.CompareTo(a.Area) : b.Share.CompareTo(a.Share));
    }

    // How far a test pose turns the joint that bends most round that place, and how far its clips turn it that way: degrees.
    public (string Joint, float Asked, float Gone) Reach(Break its)
    {
        var (names, parents, rest) = (Skin.Names, Model.Skeleton.Parents, Model.Skeleton.RestPose);
        Quaternion Of(JointPose[] pose, int j) => Quaternion.Conjugate(rest[j].Rotation) * pose[j].Rotation;
        var (pose, offsets) = (new JointPose[names.Length], new JointPose[names.Length]);
        TakeOf(its.In).Sample(its.In.Frame / TakeOf(its.In).Fps, pose, offsets);
        static float Angle(Quaternion q) => 2f * MathF.Acos(MathF.Min(MathF.Abs(q.W), 1f)) * (180f / MathF.PI);
        var joint = Enumerable.Range(0, names.Length).Where(j => j == its.Joint || parents[j] == its.Joint || parents[its.Joint] == j).MaxBy(j => Angle(Of(pose, j)));
        var asked = Of(pose, joint);
        if (asked.W < 0f) asked = -asked;
        if (new Vector3(asked.X, asked.Y, asked.Z) is var way && way.LengthSquared() < 1e-8f) return (names[joint], 0f, 0f);
        way = Vector3.Normalize(way);
        var gone = 0f;
        foreach (var (clip, take) in _takes)
        {
            if (IsTest(clip)) continue;
            for (var f = 0; f < take.Clip.FrameCount; f += Stride)
            {
                take.Sample(f / take.Clip.SampleRate, pose, offsets);
                gone = MathF.Max(gone, TestPoses.About(Of(pose, joint), way));
            }
        }
        return (names[joint], Angle(asked), gone);
    }

    // Triangles that touch are one place.
    private List<List<int>> Together(IEnumerable<int> which)
    {
        var (of, all) = (new Dictionary<int, List<int>>(), which.ToHashSet());
        foreach (var t in all)
            for (var e = 0; e < 3; e++)
                if (of.TryGetValue(Skin.Corners[t * 3 + e], out var list)) list.Add(t); else of[Skin.Corners[t * 3 + e]] = [t];
        var places = new List<List<int>>();
        while (all.Count > 0)
        {
            var place = new List<int> { all.First() };
            all.Remove(place[0]);
            for (var i = 0; i < place.Count; i++)
                for (var e = 0; e < 3; e++)
                    foreach (var t in of[Skin.Corners[place[i] * 3 + e]]) if (all.Remove(t)) place.Add(t);
            places.Add(place);
        }
        return places;
    }

    // Its own triangles first, by their number, then what it holds: that covers.
    internal static MeshBacks Flat(List<Surface> surfaces)
    {
        var (positions, corners) = (new List<Vector3>(), new List<int>());
        foreach (var surface in surfaces)
        {
            var first = positions.Count;
            foreach (ref readonly var v in surface.Vertices.AsSpan()) positions.Add(v.Position);
            foreach (var i in surface.Indices) corners.Add(first + (int)i);
        }
        return new MeshBacks([.. positions], [.. corners], [.. Enumerable.Range(0, corners.Count / 3)]);
    }
}
