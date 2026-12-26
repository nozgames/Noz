//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What is wrong with a mesh, found and not judged by eye:
//
//      hole, backwards     one sees the back of a face (MeshBacks), at rest with what it wears, and in
//                          poses of its clips; there only what is not seen at rest already
//                          fold: nothing is open there, the surface runs through itself in the pose. Told only where
//                          another tone comes through; in its own colour nobody sees it, and `rig` judges it
//      under               skin or a cloth that comes out through what is worn over it, over whole clips (Under)
//      flicker             two faces of different colours in one plane, over each other, in sight
//      against             neighbours wound against each other
//      double, empty       the same corners twice; a face without an area
//      bent                a face whose corners are not in one plane, as the importer measures it, the worst first
//      warning             what else the importer says
//
//  A mesh is looked at with all it holds (MeshWhole), a prop's faults as its own: put together from
//  props alone it is as much a thing as one of a single piece. One without any face is an error and
//  never sound: nothing was looked at.
//
//  With the game's cameras known (Cameras) a fault is what one of them shows, and the largest in its picture
//  is told first; what only shows from elsewhere is kept, and is none.
//
//  Things to know that are no fault by themselves have Fault false: a single layer of cloth, what is
//  seen from below only or hardly at all (measured by the mesh's own size), loose vertices, the file's
//  form.
//

using System.Numerics;
using System.Runtime.CompilerServices;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed class Finding
{
    public required string What;
    public bool Fault = true;
    public float Area;                                  // m2, 0 when it has none
    public int[] Faces = [];                            // of the whole (MeshWhole), the first the one it is named by
    public Vector3 At;                                  // in the whole's places: the file's, a prop's where it is held
    public int[] Rim = [];                              // of a hole: the faces past whose edge the eye goes in, the longest edge first
    public Vector3 Seen, From;                          // where the picture is taken: its middle, towards the eye
    public string Clip = "";                            // in a pose, "" at rest
    public float Frame;
    public string Note = "";
    public bool Firm;                                   // the test of a project's mesh files refuses it (MeshFileCheck): nobody's to accept
    public int[] By = [];                               // what it comes through (Under), ...
    public float Long, Wide;                            // ... and how large the slit is it shows in, m
    public float Share;                                 // of the picture of the camera that shows it best, whose height is 1
    public bool Hidden;                                 // no camera of the game shows it

    public float Pixels => MathF.Sqrt(Share) * 1080f;   // so many by so many, on a screen 1080 high
    public Finding Copy() => (Finding)MemberwiseClone();
}

public static class Faults
{
    public const string BentFace = "a bent face";
    private const float LeastArea = 1e-4f;              // of what is seen, m2
    private const float LeastShare = 5e-4f;             // ... and of what one sees of the whole mesh: less is a peep
    private const float OnePlane = 3e-4f;               // m
    private const int RimMost = 6;
    private const float LeastOver = 2e-5f;              // of two faces over each other, m2

    // What a mesh was asked before: it never changes, one that does is another Model. Whoever asks gets his own, to change as he likes.
    private sealed class Asked
    {
        public readonly Dictionary<string, List<Finding>> Found = [];
        public readonly Dictionary<string, (List<(string Clip, float Frame)> Poses, Dictionary<(string, float), float> Shows)> Poses = [];
    }

    private static readonly ConditionalWeakTable<Model, Asked> Known = [];

    public static List<Finding> Find(Model model, IReadOnlyList<(string Clip, float Frame)> poses, IReadOnlyList<MeshBacks.Sight>? sights = null)
    {
        var known = Known.GetOrCreateValue(model).Found;
        var key = string.Join('|', poses.Select(p => FormattableString.Invariant($"{p.Clip} {p.Frame:R}"))) + "||" + string.Join('|', sights ?? []);
        lock (known)
        {
            if (!known.TryGetValue(key, out var found)) known[key] = found = Look(model, poses, sights ?? []);
            return [.. found.Select(f => f.Copy())];
        }
    }

    // What one sees in one pose alone, for whoever tries a step there: rest is not held against it, and nothing else is looked for.
    // Each step for a row asks it of the mesh as it is once more.
    public static List<Finding> In(Model model, string clip, float frame, IReadOnlyList<MeshBacks.Sight> sights) => [.. KeptOf.Get(model, FormattableString.Invariant($"backs in {clip} {frame:R} {KeptOf.Sights(sights)}"), () =>
        Backs(model, clip.Length > 0 ? model.Pose(clip, frame) : model.Pose(), clip, frame, MathF.Max(LeastArea, model.Pose().Sum(Silhouette) * LeastShare), sights, out _)).Select(f => f.Copy())];

    private static List<Finding> Look(Model model, IReadOnlyList<(string Clip, float Frame)> poses, IReadOnlyList<MeshBacks.Sight> sights)
    {
        if (model.Whole.Drawn == 0) throw new ArtException($"`{model.Name}` has no face, and holds nothing that has one: nothing was looked at");
        var found = new List<Finding>();
        var rest = model.Pose();
        var worth = MathF.Max(LeastArea, rest.Sum(Silhouette) * LeastShare);
        var seen = Backs(model, rest, "", 0f, worth, sights, out var shown);
        found.AddRange(seen);
        var known = seen.Where(f => !f.Hidden).SelectMany(f => f.Faces.Select(face => (face, f.Area))).GroupBy(f => f.face).ToDictionary(g => g.Key, g => g.Max(f => f.Area));

        // A pose's fault is one that rest doesn't have, or that is much bigger there; the worst pose tells it.
        var posed = new List<Finding>();
        // The poses beside each other: what is done once all sides of one are drawn is one thread's work.
        foreach (var its in Together.Of(poses.Count, i => Backs(model, model.Pose(poses[i].Clip, poses[i].Frame), poses[i].Clip, poses[i].Frame, worth, sights, out _)))
            foreach (var fault in its)
                if (fault.Fault && !fault.Faces.Any(f => known.TryGetValue(f, out var area) && area * 3f > fault.Area)) posed.Add(fault);
        foreach (var fault in posed.OrderByDescending(f => f.Area))
        {
            var same = found.Find(f => f.Clip.Length > 0 && f.Faces.Intersect(fault.Faces).Any());
            if (same == null) found.Add(fault);
            else if (same.Clip != fault.Clip && !same.Note.Contains($" {fault.Clip}", StringComparison.Ordinal)) same.Note += (same.Note.Length == 0 ? "also in " : ", ") + fault.Clip;
        }

        found.AddRange(Flicker(model, rest, sights));
        foreach (var built in Built(model))
        {
            if (sights.Count > 0 && !built.Firm && built.Faces.Length > 0 && !built.Faces.Any(f => shown[f])) (built.Fault, built.Hidden, built.Note) = (false, true, NeverSeen);
            found.Add(built);
        }
        return [.. found.OrderByDescending(f => f.Fault).ThenByDescending(f => f.Share).ThenByDescending(f => sights.Count == 0 ? f.Area : 0f)];
    }

    // Of a mesh that a body wears: an opening of its own that nobody sees when it is worn, at rest, is none.
    public static void Cover(List<Finding> found, Model model, Worn worn, IReadOnlyList<MeshBacks.Sight> sights)
    {
        var worth = MathF.Max(LeastArea, model.Pose().Sum(Silhouette) * LeastShare);
        var open = Backs(worn.Body, worn.Body.Pose(), "", 0f, worth, sights, out _).Where(f => f.Fault).SelectMany(f => f.Faces).Select(f => f - worn.Piece.First).ToHashSet();
        foreach (var f in found)
            if (f.Fault && f.What == Hole && !f.Faces.Any(open.Contains)) (f.Fault, f.Note) = (false, $"{worn.Body.Name} covers it when it is worn");
    }

    public const string Hole = "a hole";
    public const string NeverSeen = "the game's camera never sees it";

    // What the later has and the earlier had not (MeshFault). size: the mesh's, from corner to corner.
    public static List<Finding> New(IReadOnlyList<(Finding Finding, string Piece, Vector3[] Middles)> old, IReadOnlyList<(Finding Finding, string Piece, Vector3[] Middles)> now, float size)
    {
        var known = MeshFault.Known([.. old.Select(Of)], [.. now.Select(Of)], size);
        return [.. now.Where((_, n) => !known[n]).Select(n => n.Finding)];

        static MeshFault Of((Finding Finding, string Piece, Vector3[] Middles) one)
        {
            var f = one.Finding;
            return new MeshFault(KindOf(f.What), one.Piece, f.At, f.From == default ? null : f.Seen, f.Area, one.Middles, f.Clip.Length > 0, f.Fault, f.Hidden || f.Note == FromBelow);
        }

        static string KindOf(string what) => string.Concat(what.Where(c => !char.IsAsciiDigit(c))).Replace("faces", "face").Replace("edges", "edge").Trim();
    }

    private const int Scanned = 160, RoughSize = 220, OfEach = 5, Most = 48;
    public const float Plainly = 12f;                   // px on a screen 1080 high: less is a hem, a collar or a sole

    // An opening of a few pixels, as any hem, collar and sole has them: to be looked at, for `check` and for `ready`, and not said to be broken.
    public static bool IsGap(Finding f) => f is { Fault: true, What: Hole or Through } && f.Share > 0f && f.Pixels < Plainly;

    private const float LeastNew = 6e-4f;               // m2, about what 12 px of a person's picture are

    // The moments of its clips that show the most backs which neither rest nor one chosen before shows: many
    // looked over from a few sides, small. looked: how many. only: of these clips alone.
    public static List<(string Clip, float Frame)> Poses(Model model, int count, IReadOnlyList<MeshBacks.Sight> sights, out int looked, string[]? only = null)
    {
        var (poses, shows) = Chosen(model, count, sights, only);
        looked = shows.Count;
        return [.. poses];
    }

    // An edited mesh in the poses that were chosen before the edits, and in those besides that show more backs now than they did then: what an edit
    // mends is not gone from the list only because another clip was looked at.
    public static List<(string Clip, float Frame)> Poses(Model model, Model before, int count, IReadOnlyList<MeshBacks.Sight> sights, IReadOnlyList<MeshBacks.Sight> its, out int looked)
    {
        var ((now, shows), (first, showed)) = (Chosen(model, count, sights, null), Chosen(before, count, its, null));
        looked = shows.Count;
        return [.. first.Where(p => model.Played.Contains(p.Clip, StringComparer.OrdinalIgnoreCase)),
            .. now.Where(p => !first.Contains(p) && (!showed.TryGetValue(p, out var was) || shows[p] > was * MuchMore + LeastNew))];
    }

    private const float MuchMore = 1.1f;

    // The moments in which an edited mesh shows most of the backs that it didn't show there before: of its clips, and of the test poses, which a slit at a joint
    // opens in first. The most telling first, each for faces that those before it don't show.
    public static List<(string Clip, float Frame)> Anew(Studio studio, Model model, Model before, int count, IReadOnlyList<MeshBacks.Sight> sights, IReadOnlyList<MeshBacks.Sight> its)
    {
        if (!model.Rigged || !before.Rigged) return [];
        string[] clips = [.. model.Readable(out _).Where(c => before.Listed(c) != null)];
        var test = TestPoses.Of(studio.Game, model) != null && TestPoses.Of(studio.Game, before) != null;
        // Of a clip a moment or a few, of the test poses each one.
        Scanning Looked(Model of, IReadOnlyList<MeshBacks.Sight> from) => KeptOf.Get(of, $"anew {string.Join('|', clips)}||{KeptOf.Sights(from)}", () =>
        {
            Scan(of, 1, from, clips, Scanned, out var played);
            if (!test) return played;
            Scan(of, 1, from, [TestPoses.Called], int.MaxValue, out var posed);
            return new([.. played.Moments, .. posed.Moments], [.. played.Seen, .. posed.Seen]);
        });
        var (now, was) = (Looked(model, sights), Looked(before, its));
        var had = was.Moments.Select((m, i) => (m, i)).ToDictionary(m => m.m, m => was.Seen[m.i]);
        // Where the faces are others, each moment as a whole.
        var more = now.Moments.Select((m, i) => !had.TryGetValue(m, out var then) ? [] : then.Length == now.Seen[i].Length ? [.. now.Seen[i].Zip(then, (a, b) => MathF.Max(a - b, 0f)).SkipLast(1)] : new[] { MathF.Max(now.Seen[i].SkipLast(1).Sum() - then.SkipLast(1).Sum(), 0f) }).ToArray();
        var chosen = new List<(string Clip, float Frame)>();
        while (chosen.Count < count && more.Length > 0)
        {
            var best = Enumerable.Range(0, more.Length).MaxBy(i => more[i].Sum());
            if (more[best].Sum() < LeastArea) break;
            chosen.Add(now.Moments[best]);
            var shown = more[best].ToArray();
            foreach (var one in more) for (var f = 0; f < Math.Min(one.Length, shown.Length); f++) one[f] = MathF.Max(one[f] - shown[f], 0f);
        }
        return chosen;
    }

    private static (List<(string Clip, float Frame)> Poses, Dictionary<(string, float), float> Shows) Chosen(Model model, int count, IReadOnlyList<MeshBacks.Sight> sights, string[]? only)
    {
        string[] clips = only ?? model.Readable(out _);          // whoever asks tells of the others
        var known = Known.GetOrCreateValue(model).Poses;
        var key = $"{count}|{string.Join('|', clips)}||{string.Join('|', sights)}";
        lock (known)
        {
            if (!known.TryGetValue(key, out var its))
            {
                var looked = LookedOver(model, count, sights, clips);
                known[key] = its = (looked.Poses, looked.Shows);
            }
            return its;
        }
    }

    // By all it goes with: the mesh of the file is another Model for every draft that is held against it.
    private static Moments LookedOver(Model model, int count, IReadOnlyList<MeshBacks.Sight> sights, string[] clips)
    {
        if (count <= 0 || clips.Length == 0) return new([], []);
        model.Bake(clips);
        var key = new KeyOf().Add(model.Drawn).Add(count).Add(KeptOf.Sights(sights));
        foreach (var clip in clips) key.Add(clip).Add(TakeKey.Of(model.Take(clip)));
        return Kept.Get("moments", key.Done, () =>
        {
            var poses = Scan(model, count, sights, clips, Scanned, out var scan);
            return new Moments(poses, scan.Moments.Select((m, i) => (m, scan.Seen[i])).ToDictionary(m => m.m, m => m.Item2.SkipLast(1).Sum()));
        }, m => m.Shows.Count * 60 + 200);
    }

    private sealed record Moments(List<(string Clip, float Frame)> Poses, Dictionary<(string, float), float> Shows);

    // Every clip by itself, five moments each or more: so many poses that each place that shows is in one of them, where it shows most.
    public static List<(string Clip, float Frame)> Every(Model model, IReadOnlyList<MeshBacks.Sight> sights, out Scanning scan)
    {
        var clips = model.Readable(out _);
        return Scan(model, Most, sights, clips, Math.Max(Scanned, clips.Length * OfEach), out scan, LeastNew);
    }

    // What was looked over: the backs each face shows in each moment (m2).
    public sealed record Scanning(List<(string Clip, float Frame)> Moments, float[][] Seen)
    {
        // The clips that show these faces' backs at least half as much as the one that shows most of them, that one first.
        public string[] ClipsOf(int[] faces)
        {
            var each = Moments.Select((m, i) => (m.Clip, Area: faces.Sum(f => Seen[i][f]))).GroupBy(m => m.Clip, StringComparer.Ordinal).Select(g => (Clip: g.Key, Area: g.Max(m => m.Area))).OrderByDescending(c => c.Area).ToArray();
            return [.. each.Where(c => c.Area > 0f && c.Area >= each[0].Area * 0.5f).Select(c => c.Clip)];
        }
    }

    private static List<(string Clip, float Frame)> Scan(Model model, int count, IReadOnlyList<MeshBacks.Sight> sights, string[] clips, int scanned, out Scanning scan, float least = LeastArea)
    {
        scan = new([], []);
        if (count <= 0 || clips.Length == 0) return [];
        using var spent = Spent.On(Spent.Moments);
        model.Bake(clips);
        var each = Math.Max(1, scanned / clips.Length);
        var moments = new List<(string Clip, float Frame)>();
        for (var c = 0; c < clips.Length; c++)
        {
            var last = model.Take(clips[c]).Last;
            // Every third frame is enough; where there are more clips than that, each at a moment of its own.
            var n = Math.Clamp((int)(last / 3f) + 1, 1, each);
            for (var i = 0; i < n; i++) moments.Add((clips[c], MathF.Round(last * (n == 1 ? 0.25f + 0.5f * (c * 0.618f % 1f) : i / (n - 1f)))));
        }
        moments = [.. moments.Distinct()];

        // From all round, or from what the cameras can be: spread over them.
        Vector3[] eyes = sights.Count == 0 ? [.. MeshBacks.Views.Where(v => v.Y > -0.1f)] : [.. sights.Select(s => s.From)];
        eyes = [.. eyes.Where((_, i) => i % Math.Max(1, (eyes.Length + 9) / 10) == 0)];
        var rest = MeshOf(model, model.Pose()).Rough(eyes, RoughSize);
        var seen = new float[moments.Count][];
        Parallel.For(0, moments.Count, Half, i => seen[i] = MeshOf(model, model.Pose(moments[i].Clip, moments[i].Frame)).Rough(eyes, RoughSize));
        scan = new(moments, seen);
        var (chosen, known) = (new List<(string, float)>(), rest);
        while (chosen.Count < count)
        {
            var (best, most) = (-1, 0f);
            for (var i = 0; i < seen.Length; i++)
            {
                var more = 0f;
                for (var f = 0; f < known.Length - 1; f++) more += MathF.Max(0f, seen[i][f] - known[f]);
                if (more > most) (best, most) = (i, more);
            }
            if (best < 0 || most < least) break;
            chosen.Add(moments[best]);
            for (var f = 0; f < known.Length; f++) known[f] = MathF.Max(known[f], seen[best][f]);
        }
        return chosen;
    }

    // ---- backs ----

    public const string Through = "an inner layer comes through", Fold = "a fold through itself";
    private const float Inside = 0.25f;                 // how far round a place its surface goes: less is outside of it
    private const float OneTone = 0.06f, Gap = 24f;     // Gap: pixels on a screen 1080 high
    private const string FromBelow = "from below only";
    public const string Hardly = "hardly seen";

    internal static MeshBacks MeshOf(Model model, List<Surface> surfaces)
    {
        var (positions, corners, faces) = (new List<Vector3>(), new List<int>(), new List<int>());
        var count = model.Whole.Mesh.FaceCount;
        foreach (var surface in surfaces)
        {
            var first = positions.Count;
            foreach (ref readonly var v in surface.Vertices.AsSpan()) positions.Add(v.Position);
            foreach (var i in surface.Indices) corners.Add(first + (int)i);
            // A triangle of no face covers, and is not told.
            for (var t = 0; t < surface.Indices.Length / 3; t++) faces.Add(surface.Faces![t] >= 0 ? surface.Faces[t] : count);
        }
        return new MeshBacks([.. positions], [.. corners], [.. faces]);
    }

    // Of what is new to `since`, that which the older mesh showed as well from there in that pose, or more of it: a hole
    // that shrank, or that is seen from another side now.
    public static List<Finding> SeenAnew(Model older, Model model, List<Finding> now, float size)
    {
        var left = new List<Finding>();
        foreach (var pose in now.GroupBy(f => (f.Clip, f.Frame)))
        {
            var asked = pose.Where(f => f.From != default && f.Area > 0f && f.What is not ("wound backwards" or Under.What)).ToArray();
            left.AddRange(pose.Except(asked));
            if (asked.Length == 0 || pose.Key.Clip.Length > 0 && !older.CanPlay(pose.Key.Clip)) { left.AddRange(asked); continue; }
            var (was, its) = (MeshOf(older, older.Pose(pose.Key.Clip, pose.Key.Frame)), MeshOf(model, model.Pose(pose.Key.Clip, pose.Key.Frame)));
            left.AddRange(asked.Where(f => was.Near(its, f.From, f.Faces, MathF.Max(0.01f, size * 0.01f)) * 1.5f < f.Area));
        }
        return [.. now.Where(left.Contains)];
    }

    private sealed class LastSeen { public volatile MeshBacks.Seeing? Saw; }

    private static List<Finding> Backs(Model model, List<Surface> surfaces, string clip, float frame, float worth, IReadOnlyList<MeshBacks.Sight> sights, out bool[] shown)
    {
        using var spent = Spent.On(Spent.Holes);
        var count = model.Whole.Mesh.FaceCount;
        var found = new List<Finding>();
        var backs = MeshOf(model, surfaces);
        // As it was looked at last, whatever state that was: only what differs is drawn again.
        var key = new KeyOf().Add(model.Place).Add(clip).Add(frame).Add(KeptOf.Sights(sights)).Done;
        var last = Kept.Get("backs seen", key, () => new LastSeen(), _ => 2 << 20);
        if (last.Saw == null && OnDisk.Read("holes", key) is [var there]) last.Saw = MeshBacks.Seeing.FromNumbers(there.Value, sights);
        // Never yet: as any mesh was seen in it, for the one before a work began is nearly this one. Another body has no triangle of it, and is drawn whole.
        var any = Kept.Get("backs seen of any", new KeyOf().Add(clip).Add(frame).Add(KeptOf.Sights(sights)).Done, () => new LastSeen(), _ => 100);
        last.Saw ??= any.Saw;
        var places = backs.Find(LeastArea, 0, sights, last.Saw);
        if (!model.Trial) any.Saw = backs.Saw;
        // Copies on which steps are tried are held against the mesh itself, not one against the other.
        if (!model.Trial || last.Saw == null) last.Saw = backs.Saw;
        // With the mesh it was seen of: another program draws only in what that and its own differ. Not anew for the little that an edit changes.
        if (!model.Trial && OnDisk.Folder != null && backs.Saw!.Whole > sights.Count / 8) OnDisk.Write("holes", key, [new(key, backs.Saw.ToNumbers())]);
        var sources = model.Whole.Mesh.Faces.ToArray();
        // A look close at each takes longest of all: several at a time.
        _ = backs.Pieces;
        var middles = new Lazy<Dictionary<int, Vector3>>(() => Surface.Triangles(surfaces).GroupBy(t => t.Face).ToDictionary(g => g.Key, g => g.Aggregate(Vector3.Zero, (s, t) => s + (t.A.Position + t.B.Position + t.C.Position) / 3f) / g.Count()));
        var told = new Finding?[places.Count];
        Parallel.For(0, places.Count, Half, n =>
        {
            var place = places[n];
            // From the game's camera what counts is how large it is there.
            var small = sights.Count > 0 && !place.Hidden ? MathF.Sqrt(place.Share) * 1080f < MeshSight.LeastPixels : place.Area < worth;
            var own = place.Faces.Where(f => f < count).ToArray();
            if (own.Length == 0) return;
            var fault = place.Kind != MeshBackKind.Sheet && !place.Hidden && !place.OnlyFromBelow && !small;
            // Nothing open: it runs through itself there. In its own colour nobody sees that, a lining in another one everybody.
            var close = fault && (place.Kind == MeshBackKind.Hole || clip.Length > 0 && place.Kind == MeshBackKind.Turned) ? backs.LookAt(place) : default(MeshBacks.Close?);
            var folded = close is { } near && near.Room < Inside ? (Alike(sources, own, near.Around, count) ? 1 : 2) : 0;
            // A gap at a hem or a collar, a few pixels wide, whose inside has the colour of what is round it: there is nothing to be seen of it.
            var plain = folded == 0 && close is { } round && place.Kind == MeshBackKind.Hole && place.Share > 0f && MathF.Sqrt(place.Share) * 1080f < Gap && Alike(sources, own, round.Around, count);
            told[n] = new Finding
            {
                What = folded > 0 ? folded > 1 ? Through : Fold : place.Kind switch { MeshBackKind.Turned => "wound backwards", MeshBackKind.Sheet => "a single layer, seen from behind", _ => Hole },
                Fault = fault && folded != 1 && !plain,
                Note = place.Hidden ? NeverSeen : place.OnlyFromBelow ? FromBelow : small ? Hardly : folded == 1 || plain ? "in its own colour" : "",
                Hidden = place.Hidden, Share = place.Share, Area = place.Area, Faces = own, At = SourceOf(model, surfaces, own, place.At), Seen = place.At, From = place.From, Clip = clip, Frame = frame,
                // What stands beside it in the picture and nearer to the eye.
                Rim = folded == 0 && place.Kind == MeshBackKind.Hole && close is { } beside ? [.. beside.Around.Where(a => a.Face < count && !place.Faces.Contains(a.Face) && middles.Value.TryGetValue(a.Face, out var at) && Vector3.Dot(at - place.At, place.From) > 0f).Take(RimMost).Select(a => a.Face)] : [],
            };
        });
        found.AddRange(told.OfType<Finding>());
        shown = backs.Shown;
        Array.Resize(ref shown, count);
        return found;
    }

    // Whether one sees inside at one of these faces in that pose, plainly.
    public static bool SeesIn(Model model, string clip, float frame, HashSet<int> faces, IReadOnlyList<MeshBacks.Sight> sights) =>
        Backs(model, model.Pose(clip, frame), clip, frame, LeastArea, sights, out _).Exists(f => f.Fault && (f.Share <= 0f || f.Pixels >= Plainly) && f.Faces.Any(faces.Contains));

    // Is what stands beside it in the picture of its own colour?
    private static bool Alike(MeshFace[] sources, int[] own, IReadOnlyList<(int Face, int Pixels)> around, int count)
    {
        static float Tone(MeshFace f) => f.CornerTones is { Length: > 0 } tones ? tones.Average() : f.Tone;
        var its = own.Select(f => (sources[f].Gradient, Tone: Tone(sources[f]))).Distinct().ToArray();
        var (alike, all) = (0, 0);
        foreach (var (face, pixels) in around)
        {
            all += pixels;
            if (face >= count) continue;
            var (gradient, tone) = (sources[face].Gradient, Tone(sources[face]));
            if (its.Any(i => i.Gradient == gradient && MathF.Abs(i.Tone - tone) < OneTone)) alike += pixels;
        }
        return alike >= all * 0.7f;
    }

    // About what one sees of it from a side: a quarter of its surface, as of a sphere.
    private static float Silhouette(Surface surface)
    {
        var area = 0f;
        for (var i = 0; i < surface.Indices.Length; i += 3)
            area += Vector3.Cross(surface.Vertices[surface.Indices[i + 1]].Position - surface.Vertices[surface.Indices[i]].Position, surface.Vertices[surface.Indices[i + 2]].Position - surface.Vertices[surface.Indices[i]].Position).Length();
        return area * 0.125f;
    }

    // A place in the picture as a place in the file: the middle of the nearest of its faces.
    private static Vector3 SourceOf(Model model, List<Surface> surfaces, int[] own, Vector3 at)
    {
        var its = own.ToHashSet();
        var (nearest, face) = (float.MaxValue, own[0]);
        foreach (var t in Surface.Triangles(surfaces))
            if (its.Contains(t.Face) && Vector3.DistanceSquared((t.A.Position + t.B.Position + t.C.Position) / 3f, at) is var d && d < nearest) (nearest, face) = (d, t.Face);
        return Choice.Middle(model.Whole.Mesh, model.Whole.Mesh.Faces.ElementAt(face));
    }

    // ---- two faces in one plane ----

    private readonly record struct Flat(int Face, Vector3 A, Vector3 B, Vector3 C, Vector3 Normal, string Gradient, float Tone);

    private static List<Finding> Flicker(Model model, List<Surface> surfaces, IReadOnlyList<MeshBacks.Sight> sights)
    {
        using var spent = Spent.On(Spent.Flicker);
        var sources = model.Whole.Mesh.Faces.ToArray();
        var flats = new List<Flat>();
        foreach (var t in Surface.Triangles(surfaces))
        {
            var (a, b, c) = (t.A.Position, t.B.Position, t.C.Position);
            var normal = Vector3.Cross(b - a, c - a);
            if (normal.Length() < LeastOver) continue;
            var face = sources[t.Face];
            flats.Add(new Flat(t.Face, a, b, c, Vector3.Normalize(normal), face.Gradient, face.CornerTones is { Length: > 0 } tones ? tones.Average() : face.Tone));
        }

        // Sorted along the longest side of the whole: only what overlaps there is compared.
        var box = Box.Empty;
        foreach (var f in flats) box = box.With(f.A).With(f.B).With(f.C);
        var size = box.Size;
        var axis = size.X >= size.Y && size.X >= size.Z ? 0 : size.Y >= size.Z ? 1 : 2;
        var low = flats.Select(f => MathF.Min(f.A[axis], MathF.Min(f.B[axis], f.C[axis]))).ToArray();
        var high = flats.Select(f => MathF.Max(f.A[axis], MathF.Max(f.B[axis], f.C[axis]))).ToArray();
        var order = Enumerable.Range(0, flats.Count).OrderBy(i => low[i]).ToArray();
        var pairs = new System.Collections.Concurrent.ConcurrentBag<(int A, int B, float Over, Vector3 At, Vector3 From, float Share)>();
        Parallel.For(0, order.Length, Half, n =>
        {
            var a = flats[order[n]];
            for (var m = n + 1; m < order.Length && low[order[m]] < high[order[n]]; m++)
            {
                var b = flats[order[m]];
                if (a.Face == b.Face || MathF.Abs(Vector3.Dot(a.Normal, b.Normal)) < 0.9999f || MathF.Abs(Vector3.Dot(b.A - a.A, a.Normal)) > OnePlane || a.Gradient == b.Gradient && MathF.Abs(a.Tone - b.Tone) < 0.05f) continue;
                var (over, at) = Over(a, b);
                if (over < LeastOver) continue;
                var best = (From: Vector3.Zero, Share: 0f);
                foreach (var sight in sights)
                    if (MathF.Abs(Vector3.Dot(sight.From, a.Normal)) * over * sight.Scale * sight.Scale is var share && share > best.Share && Free(flats, at, sight.From, a.Face, b.Face)) best = (sight.From, share);
                if (best.Share > 0f) { pairs.Add((a.Face, b.Face, over, at, best.From, best.Share)); continue; }
                foreach (var side in new[] { a.Normal, -a.Normal })
                    if (InSight(flats, at, side, a.Face, b.Face)) { pairs.Add((a.Face, b.Face, over, at, side, 0f)); break; }
            }
        });

        var found = new List<Finding>();
        foreach (var pair in pairs.GroupBy(p => (Math.Min(p.A, p.B), Math.Max(p.A, p.B))).Select(g => (g.Key, Area: g.Sum(p => p.Over), Share: g.Sum(p => p.Share), First: g.MaxBy(p => (p.Share, p.Over)))).OrderByDescending(p => p.Share).ThenByDescending(p => p.Area).ThenBy(p => p.Key))
        {
            // Those of one part are one fault.
            var hidden = sights.Count > 0 && pair.Share == 0f;
            var same = found.Find(f => f.Hidden == hidden && (f.Faces.Contains(pair.Key.Item1) || f.Faces.Contains(pair.Key.Item2)));
            if (same != null)
            {
                same.Faces = [.. same.Faces.Union([pair.Key.Item1, pair.Key.Item2])];
                same.Area += pair.Area;
                same.Share += pair.Share;
                continue;
            }
            found.Add(new Finding { What = "two colours in one plane that flicker", Area = pair.Area, Faces = [pair.Key.Item1, pair.Key.Item2], At = Choice.Middle(model.Whole.Mesh, sources[pair.Key.Item1]), Seen = pair.First.At, From = pair.First.From, Share = pair.Share, Hidden = hidden });
        }
        foreach (var f in found)
            if (f.Hidden) (f.Fault, f.Note) = (false, NeverSeen);
            else if (sights.Count > 0 && f.Pixels < MeshSight.LeastPixels) (f.Fault, f.Note) = (false, Hardly);
        return found;
    }

    private static ParallelOptions Half => new() { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) };

    // How much of two triangles in one plane is over each other, and its middle: b cut by a's sides.
    private static (float Area, Vector3 At) Over(in Flat a, in Flat b)
    {
        Span<Vector3> shape = stackalloc Vector3[12], cut = stackalloc Vector3[12];
        (shape[0], shape[1], shape[2]) = (b.A, b.B, b.C);
        var count = 3;
        for (var side = 0; side < 3; side++)
        {
            var (from, to) = side switch { 0 => (a.A, a.B), 1 => (a.B, a.C), _ => (a.C, a.A) };
            var inward = Vector3.Cross(a.Normal, to - from);
            var kept = 0;
            for (var i = 0; i < count; i++)
            {
                var (p, q) = (shape[i], shape[(i + 1) % count]);
                var (dp, dq) = (Vector3.Dot(p - from, inward), Vector3.Dot(q - from, inward));
                if (dp >= 0) cut[kept++] = p;
                if (dp >= 0 != dq >= 0) cut[kept++] = p + (q - p) * (dp / (dp - dq));
            }
            cut[..kept].CopyTo(shape);
            count = kept;
            if (count < 3) return (0f, default);
        }
        var (area, middle) = (Vector3.Zero, Vector3.Zero);
        for (var i = 0; i < count; i++)
        {
            middle += shape[i];
            if (i > 1) area += Vector3.Cross(shape[i - 1] - shape[0], shape[i] - shape[0]);
        }
        return (area.Length() * 0.5f, middle / count);
    }

    // From where most of these faces is seen (towards the eye), from below only when no other side shows
    // half as much; zero: from nowhere.
    public static Vector3 BestSide(IReadOnlyList<Surface> surfaces, bool[] which)
    {
        var (positions, corners, faces) = (new List<Vector3>(), new List<int>(), new List<int>());
        foreach (var surface in surfaces)
        {
            var first = positions.Count;
            foreach (ref readonly var v in surface.Vertices.AsSpan()) positions.Add(v.Position);
            foreach (var i in surface.Indices) corners.Add(first + (int)i);
            for (var t = 0; t < surface.Indices.Length / 3; t++) faces.Add(surface.Faces is { } own && own[t] >= 0 && which[own[t]] ? 1 : 0);
        }
        var backs = new MeshBacks([.. positions], [.. corners], [.. faces]);
        var seen = new float[MeshBacks.Views.Length];
        Parallel.For(0, seen.Length, Half, v =>
        {
            if (backs.Draw(MeshBacks.Views[v], 400) is { } picture) seen[v] = picture.Face.Count(f => f == 1) * (MeshBacks.Views[v].Y < -0.1f ? 0.5f : 1f);
        });
        var best = Array.IndexOf(seen, seen.Max());
        return seen[best] > 0 ? MeshBacks.Views[best] : Vector3.Zero;
    }

    // Whether any of these faces can be seen from outside.
    public static bool Seen(Model model, bool[] which)
    {
        var flats = new List<Flat>();
        foreach (var surface in model.Pose())
            for (var t = 0; t < surface.Indices.Length / 3; t++)
            {
                var (a, b, c) = (surface.Vertices[surface.Indices[t * 3]].Position, surface.Vertices[surface.Indices[t * 3 + 1]].Position, surface.Vertices[surface.Indices[t * 3 + 2]].Position);
                var normal = Vector3.Cross(b - a, c - a);
                if (normal.LengthSquared() > 1e-16f) flats.Add(new Flat(surface.Faces?[t] ?? -1, a, b, c, Vector3.Normalize(normal), "", 0f));
            }
        var some = flats.Where(f => f.Face >= 0 && which[f.Face]).ToArray();
        // Of many a few hundred, spread, are enough to say it.
        var step = Math.Max(1, some.Length / 300);
        return some.Length == 0 || Any();

        bool Any()
        {
            var seen = false;
            Parallel.For(0, some.Length / step, Half, i =>
            {
                if (!Volatile.Read(ref seen) && some[i * step] is var f && InSight(flats, (f.A + f.B + f.C) / 3f, f.Normal, f.Face, f.Face)) Volatile.Write(ref seen, true);
            });
            return seen;
        }
    }

    // Is a place seen from this side: straight on or aslant, with nothing before it.
    private static bool InSight(List<Flat> flats, Vector3 at, Vector3 side, int a, int b)
    {
        var across = Vector3.Normalize(Vector3.Cross(side, MathF.Abs(side.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
        var along = Vector3.Cross(side, across);
        foreach (var way in new[] { side, side + across, side - across, side + along, side - along })
            if (Free(flats, at, way, a, b)) return true;
        return false;
    }

    private static bool Free(List<Flat> flats, Vector3 at, Vector3 way, int a, int b)
    {
        foreach (var f in flats)
            if (f.Face != a && f.Face != b && Hits(at, way, f)) return false;
        return true;
    }

    private static bool Hits(Vector3 from, Vector3 way, in Flat f)
    {
        var (e1, e2) = (f.B - f.A, f.C - f.A);
        var p = Vector3.Cross(way, e2);
        var det = Vector3.Dot(e1, p);
        if (MathF.Abs(det) < 1e-12f) return false;
        var s = from - f.A;
        var u = Vector3.Dot(s, p) / det;
        if (u is < 0f or > 1f) return false;
        var q = Vector3.Cross(s, e1);
        var v = Vector3.Dot(way, q) / det;
        return v >= 0f && u + v <= 1f && Vector3.Dot(e2, q) / det > OnePlane;
    }

    // ---- how it is built ----

    private static int Loose(MeshFile mesh)
    {
        var used = new bool[mesh.Vertices.Count];
        foreach (var face in mesh.Faces) foreach (var v in face.Vertices) if (v >= 0 && v < used.Length) used[v] = true;
        return used.Count(u => !u);
    }

    private static List<Finding> Built(Model model)
    {
        var found = new List<Finding>();
        var mesh = model.Whole.Mesh;
        var faces = mesh.Faces.ToArray();
        // Another that stands with it is checked by itself.
        var its = model.Whole.Others.Length > 0 ? model.Whole.Others[0].First : faces.Length;
        var drawn = mesh.Groups.SelectMany(g => g.Faces.Select(_ => g.Role is not (MeshRole.Collision or MeshRole.Shot))).Select((d, f) => d && f < its && !model.Whole.IsHidden(f)).ToArray();
        var usable = faces.Select((f, i) => drawn[i] && MeshFile.IsFaceUsable(f, mesh.Vertices.Count)).ToArray();

        var empty = Enumerable.Range(0, faces.Length).Where(f => drawn[f] && (!usable[f] || Choice.Area(mesh, faces[f]).Length() * 0.5f < 1e-9f)).ToArray();
        if (empty.Length > 0) found.Add(Named(empty, empty.Length == 1 ? "a face without an area" : $"{empty.Length} faces without an area"));

        var seen = new Dictionary<string, int>();
        var twice = new List<int>();
        for (var f = 0; f < faces.Length; f++)
            if (usable[f] && !seen.TryAdd(string.Join(' ', faces[f].Vertices.Select(v => mesh.Vertices[v]).OrderBy(v => v.X).ThenBy(v => v.Y).ThenBy(v => v.Z)), f)) twice.Add(f);
        if (twice.Count > 0) found.Add(Named([.. twice], twice.Count == 1 ? "a face twice at one place" : $"{twice.Count} faces twice at one place"));

        // Wound against its neighbour, seen or not: it is lit wrong, and a later cut or extrusion goes wrong.
        var (corners, of) = (new List<int>(), new List<int>());
        for (var f = 0; f < faces.Length; f++)
            for (var i = 1; usable[f] && i + 1 < faces[f].Vertices.Length; i++)
            {
                corners.AddRange([faces[f].Vertices[0], faces[f].Vertices[i], faces[f].Vertices[i + 1]]);
                of.Add(f);
            }
        var against = new MeshBacks([.. mesh.Vertices], [.. corners], [.. of]).Against();
        if (against.Count > 0) found.Add(Named([.. against.SelectMany(e => new[] { e.A, e.B }).Distinct()], $"neighbours wound against each other, along {against.Count} edge{(against.Count > 1 ? "s" : "")}"));

        // What the test of a project's meshes refuses, by the same measure and no other.
        var refused = model.Refused;
        var bent = new List<(int Face, float Off, float Across)>();
        foreach (var fault in refused)
            if (fault.Bent && fault.Face >= 0 && !model.Whole.IsHidden(fault.Face) && MeshFileCheck.IsBent(mesh.Vertices, faces[fault.Face].Vertices, out var off, out var across)) bent.Add((fault.Face, off, across));
        foreach (var (f, off, across) in bent.OrderByDescending(b => b.Off))
            found.Add(new Finding { What = BentFace, Firm = true, Note = FormattableString.Invariant($"a corner {Difference.Length(off)} off its plane, {Difference.Length(across)} across"), Area = Choice.Area(mesh, faces[f]).Length() * 0.5f, Faces = [f], At = Choice.Middle(mesh, faces[f]) });

        foreach (var said in refused.Where(r => !r.Bent).Select(r => $"{r.At.Where(model.File)} {r.Says}".Trim()).Concat(model.Diagnostics.Where(d => !refused.Exists(r => r.At == d) && !d.Message.StartsWith(MeshImporter.NotPlanar, StringComparison.Ordinal)).Select(d => $"{d.Where(model.File)} {d.Message}".Trim())).Distinct())
            found.Add(new Finding { What = "the importer: " + model.Homely(said), Firm = true });

        // A prop's are its own file's to take away.
        if (Loose(mesh) is > 0 and var loose)
        {
            var own = Loose(model.Source);
            found.Add(new Finding { What = $"{(loose == 1 ? "1 vertex" : $"{loose} vertices")} in no face{(own == 0 ? ", of what it holds" : $": edit {model.Name} do=\"delete loose\"{(own < loose ? $" for its own {own}" : "")}")}", Fault = false });
        }
        return found;

        Finding Named(int[] which, string what) => new() { What = what, Faces = which, At = Choice.Middle(mesh, faces[which[0]]) };
    }
}
