//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What is not one even tone (Leaks), a row a place, the largest on the screen first, each with the step that mends
//  it: tried on the mesh before it is told, so that one can copy it. Only of what is lit by its islands
//  (`island_normals`); round shading is meant to run.
//

using System.Numerics;
using System.Text;
using IslandMap = MeshConvert.IslandMap;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public enum LeakKind { Joined, NoWay, Bent, Stops, Runs, Folds }

public sealed class Leak
{
    public required LeakKind Kind;
    public required string Key;                         // a name for the place that stays: its kind, its planes or where it is, the clip
    public required string Says;
    public int Island;
    public int[] Faces = [];                            // of the whole: what is lit wrong
    public Vector3 At, From;                            // in the file's places, as `near:` takes them; towards the eye that shows most of it
    public float Area, Degrees;                         // m2 of it; how far off
    public float Pixels;                                // so many by so many on a screen 1080 high, or of the mesh's own size where no camera is known
    public float Rank;                                  // how much it is seen: its size by how far it is off; in motion by how often too
    public string Clip = "";
    public float Frame;
    public string Step = "";                            // what mends it, "" where none was found
    public string Mesh = "";                            // the file to do it on
    public bool Worse;                                  // it was so before, and less
    public bool Soft;                                   // before, the light went over its borders: no plane of it could be judged
    public bool Zero;                                   // its faces' ways cancel out: MeshIslands.Normal has none for it
    public float Often;                                 // Folds: in how many of the moments looked at, of 1
    public Dictionary<int, Vector3>? Posed;             // Folds: which way each face of the plane looks at that moment, its area long
    public bool Lone;                                   // its step parts one side alone, and the other has the same place
    public bool Waits;                                  // it has a step, which doesn't go with those told before it
    public bool Seam;                                   // none was found but a border down the middle of the body

    public Leak Copy() => (Leak)MemberwiseClone();
}

public sealed partial class LeakRows
{
    public const float BentMost = 45f, RunsMost = 15f;  // degrees a face may look off its light; the light may run inside a plane
    // A plane that turns as one (editor.cfg [mesh] island_weights) and folds over a joint: so much of it looks so far off its light, in so many moments.
    // Seen on real bodies: up to half of it off, at an elbow or a wrist, nobody sees a wrong tone.
    public const float FoldsMost = BentMost, FoldsShare = 0.5f, FoldsOften = 0.1f;
    private const float Least = 12f, StopsLeast = 15f;  // px: smaller nobody sees; degrees the form turns under a line that stops
    private const int Walls = 12;                       // so many faces, and marks between them all are the step
    private const int Eyes = 40, Moments = 120, RunsTold = 3;

    private readonly Model _model;
    private readonly Leaks _leaks;
    private readonly MeshBacks.Sight[] _sights;
    private readonly bool[] _lit;                       // islands lit as one: only those are held to it
    private readonly string[] _names;                   // each island's
    private readonly string? _near;

    // near: only islands that have one of these faces.
    public LeakRows(Model model, IReadOnlyList<MeshBacks.Sight> sights, Near? near = null)
    {
        _near = near?.Key;
        (_model, _leaks) = (model, new Leaks(model.Whole.Mesh));
        _lit = [.. Enumerable.Range(0, _leaks.Count).Select(i => _leaks.Strength[i] >= 0.5f && (near == null || _leaks.Islands[i].Any(near.Has)) && _leaks.Islands[i].Any(f => !model.Whole.IsHidden(f)))];
        if (sights.Count == 0)
        {
            var box = Box.Empty;
            foreach (var p in Stage.PointsOf(model.Pose())) box = box.With(p);
            sights = [.. MeshBacks.Views.Where(v => v.Y > -0.3f).Select(v => new MeshBacks.Sight(v, 1f / MathF.Max(box.Size.Length(), 1e-3f)))];
        }
        var step = Math.Max(1, (sights.Count + Eyes - 1) / Eyes);
        _sights = [.. sights.Where((_, i) => i % step == 0)];
        _names = new string[_leaks.Count];
    }

    public List<Leak> Told { get; private set; } = [];

    // Looked over, as a call's words have it. Of several meshes at rest only.
    public static LeakRows Of(Model model, IReadOnlyList<MeshBacks.Sight> sights, Args args, bool several)
    {
        var rows = new LeakRows(model, sights);
        rows.Told = rows.Find(Clips(model, args, several));
        return rows;
    }

    private static string[]? Clips(Model model, Args args, bool several) =>
        Art.Since.Clips(model, args) is { Length: > 0 } clips ? [.. clips.Where(c => model.Clips.Contains(c, StringComparer.OrdinalIgnoreCase))] : several || args.Text("poses") == "0" ? [] : null;

    public int Before { get; private set; }             // so many are left out, that were so before and are no worse
    private bool _held;                                 // against an older one

    // Only what the older one hasn't or has less of, and which islands became one or fell apart. state: the same mesh, less of it.
    public static (LeakRows Rows, IslandChange? Changed) Since(Model older, Model model, LeakRows rows, IReadOnlyList<MeshBacks.Sight> sights, Args args, bool several, bool state)
    {
        rows._held = true;
        var (now, was) = (rows.Told.Count, new LeakRows(older, sights));
        (rows.Told, var changed) = Against(was, rows, rows.Told, Clips(older, args, several), Clips(model, args, several), state);
        foreach (var leak in rows.Told) leak.Soft = was.IsSoft(leak.At);
        rows.Before = now - rows.Told.Count;
        return (rows, changed);
    }

    // Of these what the older one hasn't or has less of, and what became of its islands. A plane that was parted is held against
    // the one it was. were, clips: those looked through of each, null for all it plays.
    public static (List<Leak> New, IslandChange? Changed) Against(LeakRows old, LeakRows now, List<Leak> found, string[]? were, string[]? clips, bool state = false)
    {
        var change = state ? null : new IslandChange(old._model.Whole.Mesh, now._model.Whole.Mesh);
        if (found.Count == 0 && change is null or { Parted.Count: 0 }) return ([], change);
        var fresh = New(found, old.Find(were));
        change?.Judge(old, now, were, clips);
        fresh.RemoveAll(l => l.Kind == LeakKind.Runs && change?.NoFurther.Contains(l.Island) == true);
        return (fresh, change);
    }

    // One that goes further than another: what is told as worse.
    public static bool Further(float degrees, float area, float than, float over) => degrees >= than + 10f || area >= over * 1.5f;

    private static List<Leak> New(List<Leak> now, List<Leak> old)
    {
        var found = new List<Leak>();
        foreach (var l in now)
        {
            var were = old.Where(o => o.Kind == l.Kind && (o.Key == l.Key || Vector3.Distance(o.At, l.At) < MathF.Sqrt(l.Area) * 0.5f)).ToArray();
            if (were.Any(o => !Further(l.Degrees, l.Area, o.Degrees, o.Area))) continue;
            l.Worse = were.Length > 0;
            found.Add(l);
        }
        return found;
    }

    // What the first line of a call says of them, "" for nothing.
    public string Verdict()
    {
        string Count(int n, string one, string many) => n == 0 ? "" : $"{Steps.Of(n, "planes")} {(n == 1 ? one : many)}";
        static string Runs(int news, int more) => news + more == 0 ? "" : "in its clips the light runs " + string.Join(" and ", new[] { news > 0 ? $"over {Steps.Of(news, "planes")} where it didn't" : "", more > 0 ? $"further over {Steps.Of(more, "planes")} than before" : "" }.Where(s => s.Length > 0));
        var (rest, runs, folds) = (Told.Where(l => l.Kind is not (LeakKind.Runs or LeakKind.Folds) && !l.Soft).ToArray(), Told.Where(l => l.Kind == LeakKind.Runs && !l.Soft).ToArray(), Told.Where(l => l.Kind == LeakKind.Folds && !l.Soft).ToArray());
        return string.Join(", ", (_held ? new[]
        {
            Count(rest.Count(l => !l.Worse), "goes round a corner that didn't", "go round a corner that didn't"), Count(rest.Count(l => l.Worse), "goes further round one than before", "go further round one than before"),
            Runs(runs.Count(l => !l.Worse), runs.Count(l => l.Worse)),
            Count(folds.Count(l => !l.Worse), "folds over a joint that didn't", "fold over a joint that didn't"), Count(folds.Count(l => l.Worse), "folds further than before", "fold further than before"),
        } : [Count(rest.Length, "is not one even tone", "are not one even tone") + (rest.Length > 0 && _model.Rigged ? " at rest" : ""), rest.Length > 0 && runs.Length > 0 ? $"{runs.Length} in its clips" : Count(runs.Length, "is not one even tone in its clips", "are not one even tone in its clips"), Count(folds.Length, "folds over a joint and is one wrong tone", "fold over a joint and are one wrong tone")]).Where(s => s.Length > 0));
    }

    public string Describe(int most, bool all)
    {
        if (Told.Count == 0) return "";
        // At a joint light always runs a little: the worst of it, never so many that they hide what is wrong at rest.
        var (runs, folds) = (Told.Where(l => l.Kind == LeakKind.Runs).ToArray(), Told.Count(l => l.Kind == LeakKind.Folds));
        var rest = Told.Count - runs.Length - folds;
        // They all have one cause, the bend of a joint: a line for it with the count and the worst, and each by itself where all=true asks.
        var first = runs.Length > RunsTold && !all ? 1 : runs.Length;
        var shown = all ? Told : [.. Told.Except(runs.Skip(first)).Take(most)];
        var others = all || first == runs.Length ? [] : runs[1..];
        string[] parts = [rest > 0 ? $"{Steps.Of(rest, "planes")}{(_model.Rigged ? " at rest" : "")}" : "", runs.Length > 0 ? $"{Steps.Of(runs.Length, "planes")} in its clips" : "", folds > 0 ? $"{Steps.Of(folds, "planes")} that fold over a joint" : ""];
        var text = new StringBuilder($"not one even tone: {string.Join(", ", parts.Where(p => p.Length > 0))} (look {_model.Name} leaks=true shows them)\n");
        if (Told.Count(l => l.Soft) is > 0 and var soft) text.Append($"{(soft == Told.Count ? "all" : $"{soft}")} of them no worse than before: the light went over every border there, now it has planes to keep to\n");
        Ahead(shown);
        // Cloth has to fold somewhere at an elbow: those that no border mends are one line, and those whose step waits for another's.
        foreach (var leak in shown) Describe(leak);
        bool Folds(Leak l, bool waits) => !all && l is { Kind: LeakKind.Folds, Step.Length: 0 } && l.Waits == waits;
        foreach (var leak in shown.Where(l => !Folds(l, false) && !Folds(l, true))) text.Append("~ ").Append(Describe(leak)).Append('\n');
        foreach (var waits in new[] { false, true })
            if (shown.Where(l => Folds(l, waits)).ToArray() is { Length: > 0 } its)
                text.Append($"~ {Steps.Of(its.Length, "planes")} {(its.Length > 1 ? "fold" : "folds")} at a joint, and turn{(its.Length > 1 ? "" : "s")} as one: {string.Join("; ", its.Select(l => FormattableString.Invariant($"{Name(l.Island)} up to {l.Degrees:0} degrees off its light, {l.Pixels:0} px, in {l.Clip} frame {l.Frame:0}, near:{l.At.X:0.###},{l.At.Y:0.###},{l.At.Z:0.###},{MathF.Max(MathF.Sqrt(l.Area) * 1.2f, 0.05f):0.##}")))}. {(waits ? "The step for it doesn't go with those told before it: do these, then `check` again" : "No border between two of its bones is enough, as with any cloth at an elbow: smaller planes at the fold, or it stays")}{(its.Length > 1 ? " (each: all=true)" : "")}\n");
        if (_together.Values.Any(t => t.Count > 1)) text.Append("these steps are tried together: all of a mesh in one `edit`, as they stand\n");
        if (others.Length > 0 && shown.Contains(runs[0])) text.Append($"   so by their weights too, less seen: {string.Join(", ", others.GroupBy(l => Joint(l.Island)).OrderByDescending(g => g.Count()).Take(4).Select(g => $"{g.Count()} round {g.Key}"))}{(others.Select(l => Joint(l.Island)).Distinct().Count() > 4 ? " and others" : "")} (each: all=true)\n");
        if (Told.Count - others.Length > shown.Count) text.Append($"and {Told.Count - others.Length - shown.Count} more, less seen (all=true)\n");
        return text.ToString();
    }

    // Beside a picture of them: which, and no more. `check` has the angles and the steps.
    public string Named(bool all)
    {
        const int Most = 8;
        if (Told.Count == 0) return "every plane is one even tone";
        string Some(IEnumerable<Leak> leaks)
        {
            string[] names = [.. leaks.Select(PlaneOf).Distinct()];
            return string.Join(", ", names.Take(all ? names.Length : Most)) + (all || names.Length <= Most ? "" : $" and {names.Length - Most} more (all=true)");
        }
        var (rest, runs) = (Told.Where(l => l.Kind is not (LeakKind.Runs or LeakKind.Folds)).ToArray(), Told.Where(l => l.Kind is LeakKind.Runs or LeakKind.Folds).ToArray());
        return $"{Verdict()}{(rest.Length > 0 ? $"\n{(_model.Rigged ? "at rest: " : "")}{Some(rest)}" : "")}{(runs.Length > 0 ? $"\nin its clips, the worst first: {Some(runs)}" : "")}\n`check` has the step for each";
    }

    // Whether the skin there is lit over the borders of its planes, as a body without islands is.
    private bool IsSoft(Vector3 at)
    {
        var face = Enumerable.Range(0, _leaks.Faces.Length).Where(f => _leaks.Of[f] >= 0).DefaultIfEmpty(-1).MinBy(f => f < 0 ? 0f : Vector3.DistanceSquared(Choice.Middle(_leaks.Mesh, _leaks.Faces[f]), at));
        return face >= 0 && _leaks.Strength[_leaks.Of[face]] < 0.5f;
    }

    public bool Any => _lit.Any(l => l);

    // clips: which are looked through for light that runs; null: all it plays.
    public List<Leak> Find(IReadOnlyList<string>? clips = null)
    {
        var found = new List<Leak>();
        if (!Any) return found;
        Take[] takes = _model.Rigged ? [.. (clips ?? _model.Readable(out _)).Select(_model.Take)] : [];
        // Whoever asks marks what it is told: each has its own.
        return [.. KeptOf.Get(_model, $"light {string.Join(',', takes.Select(t => $"{t.Reference.Name}={TakeKey.Of(t)}"))} {KeptOf.Sights(_sights)} {_near}", () =>
        {
            using var spent = Spent.On(Spent.Light);
            AtRest(found);
            InMotion(found, takes);
            return found.OrderByDescending(l => l.Rank).ToList();
        }).Select(l => l.Copy())];
    }

    // Of one motion, whatever it is of (a draft, an older version, a take): only the light that runs in it.
    public List<Leak> InMotion(Motion motion)
    {
        var found = new List<Leak>();
        if (!Any) return found;
        AtRest(found);
        InMotion(found, [motion.Take]);
        return [.. found.Where(l => l.Kind is LeakKind.Runs or LeakKind.Folds).OrderByDescending(l => l.Rank)];
    }

    public static string PlaneOf(Leak leak) => leak.Key[(leak.Key.IndexOf(':') + 1)..];

    // ---- at rest ----

    private void AtRest(List<Leak> found)
    {
        var surfaces = _model.Pose();
        var lit = _leaks.In(surfaces);
        var seen = See(surfaces, Enumerable.Range(0, _leaks.Count).Where(i => _lit[i]).SelectMany(i => _leaks.Islands[i]));
        var by = lit.GroupBy(t => t.Island).ToDictionary(g => g.Key, g => g.ToArray());
        foreach (var (island, its) in by)
        {
            if (!_lit[island]) continue;
            var faces = _leaks.Islands[island];
            var off = its.GroupBy(t => t.Face).Where(f => f.Sum(t => t.Bent * t.Area) > BentMost * f.Sum(t => t.Area)).Select(f => f.Key).ToArray();
            var main = its.MaxBy(t => t.Area).LitA;
            var runs = its.Any(t => Leaks.Angle(t.LitA, main) > RunsMost || Leaks.Angle(t.LitB, main) > RunsMost || Leaks.Angle(t.LitC, main) > RunsMost);
            var planes = faces.GroupBy(f => _leaks.Faces[f].Plane).OrderByDescending(g => g.Count()).ToArray();
            var none = faces.Length > 1 && NoWay(faces);
            if (runs) Add(LeakKind.NoWay, faces, 180f, faces);
            else if (planes.Length > 1) Add(LeakKind.Joined, [.. planes.Skip(1).SelectMany(p => p)], its.Max(t => t.Bent), [.. planes.Skip(1).SelectMany(p => p)]);
            else if (off.Length > 0) Add(LeakKind.Bent, off, its.Max(t => t.Bent), off);

            // A line that stops is seen by what it does not part: where the form turns under it.
            else if (_leaks.Stops.Where(e => _leaks.Of[_leaks.Edges[e][0]] == island).Select(e => _leaks.Edges[e]).Where(s => Turn(s) > StopsLeast).ToArray() is { Length: > 0 } lines)
                Add(LeakKind.Stops, [.. lines.SelectMany(s => s).Distinct()], lines.Max(Turn), [.. lines.SelectMany(s => s).Distinct()]);

            void Add(LeakKind kind, int[] wrong, float degrees, int[] shown)
            {
                var (pixels, from) = seen(shown);
                if (pixels < (none && kind == LeakKind.NoWay ? 1f : Least)) return;
                var its_ = wrong.ToHashSet();
                var mine = its.Where(t => its_.Contains(t.Face)).ToArray();
                var area = mine.Sum(t => t.Area);
                if (area <= 0f) return;
                found.Add(new Leak
                {
                    // A face that just passes the limit is hardly told by eye, one at a right angle at once.
                    Rank = pixels * MathF.Min(kind == LeakKind.Bent ? mine.Sum(t => t.Bent * t.Area) / area / 90f : 1f, 1f),
                    Zero = none && kind == LeakKind.NoWay, Kind = kind, Island = island, Faces = wrong, Area = area, Degrees = degrees, Pixels = pixels, From = from,
                    At = Middle(wrong), Key = $"{kind}:{Name(island)}", Says = "",
                });
            }
        }
    }

    // As the shading itself asks it: the three walls of a drawn-out triangle, a cap's rim.
    private bool NoWay(int[] faces)
    {
        var (sum, size) = (Vector3.Zero, 0f);
        foreach (var f in faces) if (Choice.Area(_leaks.Mesh, _leaks.Faces[f]) is var way) (sum, size) = (sum + way, size + way.Length());
        return MeshIslands.Normal((sum, size)) == Vector3.Zero;
    }

    private Vector3 Middle(int[] faces)
    {
        var (at, size) = (Vector3.Zero, 0f);
        foreach (var f in faces)
        {
            var area = Choice.Area(_leaks.Mesh, _leaks.Faces[f]).Length();
            (at, size) = (at + Choice.Middle(_leaks.Mesh, _leaks.Faces[f]) * area, size + area);
        }
        return at / MathF.Max(size, 1e-12f);
    }

    private float Turn(List<int> sides) => IslandMap.Angle(Choice.Area(_leaks.Mesh, _leaks.Faces[sides[0]]), Choice.Area(_leaks.Mesh, _leaks.Faces[sides[1]]));

    // How large faces are together in the picture that shows most of them, and from where. of: which of them are asked for.
    private Func<int[], (float Pixels, Vector3 From)> See(List<Surface> surfaces, IEnumerable<int> of)
    {
        using var spent = Spent.On(Spent.LightSeen);
        var asked = new bool[_leaks.Of.Length + 1];
        foreach (var f in of) asked[f] = true;
        var fronts = Faults.MeshOf(_model, surfaces).Fronts([.. _sights.Select(s => s.From)], asked, Skin.Quarter.MaxDegreeOfParallelism);
        var shares = new float[_sights.Length][];
        for (var v = 0; v < shares.Length; v++)
        {
            shares[v] = new float[asked.Length];
            var one = fronts[v].Pixel * _sights[v].Scale;
            for (var f = 0; f < fronts[v].Fronts.Length; f++) for (var n = fronts[v].Fronts[f]; n > 0; n--) shares[v][f] += one * one;
        }
        return faces =>
        {
            var (best, most) = (Vector3.UnitZ, 0f);
            for (var v = 0; v < shares.Length; v++)
                if (faces.Sum(f => shares[v][f]) is var sum && sum > most) (best, most) = (_sights[v].From, sum);
            return (MathF.Sqrt(most) * 1080f, best);
        };
    }

    // The planes an island was told to be: each face's of it, none where no step was or it draws a line of its own; null: it was not told.
    public (int Face, int Part)[]? Asked(int island)
    {
        if (Rest.Find(l => l.Island == island) is not { } told) return null;
        var mend = new LeakMend(_model, told.Faces[0]);
        if (!mend.Ours) return [];
        var (own, its) = (mend.Own(told.Faces)[0], mend.Leaks.Of[mend.Own(told.Faces)[0]]);
        mend.Step(told.Kind, its);
        return mend.Made is { } made ? [.. mend.Leaks.Islands[its].Select((f, i) => (f + told.Faces[0] - own, made[i]))] : [];
    }

    private List<Leak>? _rest;
    public List<Leak> Rest => _rest ??= Find([]);

    // ---- in motion ----

    private void InMotion(List<Leak> found, IReadOnlyList<Take> clips)
    {
        if (!_model.Rigged || clips.Count == 0) return;
        var moments = MomentsOf(clips);
        bool[] asked = [.. _lit];
        foreach (var leak in found) asked[leak.Island] = false;
        var (off, folds) = Runs(moments, asked);
        // What looks off its light at rest already is no fold.
        var still = IslandWeights.On ? Folds(_leaks.In(_model.Pose())) : [];
        for (var i = 0; i < _leaks.Count; i++)
        {
            if (!asked[i]) continue;
            var worst = Enumerable.Range(0, moments.Count).MaxBy(m => off[m][i]);
            if (off[worst][i] <= 0f) { Folded(i); continue; }
            var often = off.Count(o => o[i] > off[worst][i] * 0.3f) / (float)off.Length;
            found.Add(new Leak { Kind = LeakKind.Runs, Rank = MathF.Sqrt(often), Island = i, Key = $"runs:{Name(i)}", Says = "", Clip = moments[worst].Clip.Reference.Name, Frame = moments[worst].Frame, Area = off[worst][i], Faces = _leaks.Islands[i] });
        }
        void Folded(int i)
        {
            if (still.Length == 0) return;
            var often = folds.Count(o => o[i] - still[i] > FoldsShare) / (float)folds.Length;
            if (often < FoldsOften) return;
            var worst = Enumerable.Range(0, moments.Count).MaxBy(m => folds[m][i]);
            found.Add(new Leak { Kind = LeakKind.Folds, Rank = MathF.Sqrt(often), Often = often, Island = i, Key = $"folds:{Name(i)}", Says = "", Clip = moments[worst].Clip.Reference.Name, Frame = moments[worst].Frame, Faces = _leaks.Islands[i] });
        }

        // Each at its own worst moment: how large it is there, and what of it.
        Parallel.ForEach(found.Where(l => l.Kind is LeakKind.Runs or LeakKind.Folds).GroupBy(l => (l.Clip, l.Frame)).ToArray(), Skin.Quarter, pose =>
        {
            var take = clips.First(c => c.Reference.Name == pose.Key.Clip);
            var surfaces = _model.Pose(take, pose.Key.Frame / take.Fps);
            var its_ = new bool[_leaks.Count];
            foreach (var leak in pose) its_[leak.Island] = true;
            var lit = _leaks.In(surfaces, its_);
            Runs(lit, _leaks.Count, out var where);
            var (by, bent) = (where.ToLookup(w => w.Of.Island), lit.Where(t => t.Bent > FoldsMost).Select(t => (Of: t, Degrees: t.Bent)).ToLookup(w => w.Of.Island));
            foreach (var leak in pose)
            {
                leak.Faces = [.. (leak.Kind == LeakKind.Folds ? bent : by)[leak.Island].Select(w => w.Of.Face).Distinct()];
                if (leak.Kind == LeakKind.Folds) leak.Posed = lit.Where(t => t.Island == leak.Island).GroupBy(t => t.Face).ToDictionary(g => g.Key, g => g.Aggregate(Vector3.Zero, (s, t) => s + t.Looks * t.Area));
            }
            var seen = See(surfaces, pose.SelectMany(l => l.Faces));
            foreach (var leak in pose)
            {
                var its = (leak.Kind == LeakKind.Folds ? bent : by)[leak.Island].ToArray();
                (leak.Pixels, leak.From) = seen(leak.Faces);
                leak.Degrees = its.Max(w => w.Degrees);
                leak.Area = its.Sum(w => w.Of.Area);
                leak.Rank *= leak.Pixels * MathF.Min(leak.Degrees / 45f, 1f);
                leak.At = Middle(leak.Faces);
            }
        });
        found.RemoveAll(l => l.Pixels < Least && !l.Zero);
    }

    private static List<(Take Clip, float Frame)> MomentsOf(IReadOnlyList<Take> clips)
    {
        var each = Math.Max(1, Moments / clips.Count);
        var moments = new List<(Take Clip, float Frame)>();
        for (var c = 0; c < clips.Count; c++)
        {
            var last = clips[c].Last;
            var n = Math.Clamp((int)(last / 3f) + 1, 1, each);
            for (var i = 0; i < n; i++) moments.Add((clips[c], MathF.Round(last * (n == 1 ? 0.25f + 0.5f * (c * 0.618f % 1f) : i / (n - 1f)))));
        }
        return [.. moments.Distinct()];
    }

    // The furthest the light runs inside each place, against the light most of that place has, and over how much of it (m2); Degrees 0: it doesn't.
    public readonly record struct Run(float Degrees, float Area, string Clip, float Frame);

    public Run[] Furthest(HashSet<int>[] places, string[]? clips)
    {
        var most = new Run[places.Length];
        Take[] takes = _model.Rigged ? [.. (clips ?? [.. _model.Played]).Select(_model.Take)] : [];
        if (takes.Length == 0) return most;
        var of = new bool[_leaks.Count];
        foreach (var f in places.SelectMany(p => p)) if (_leaks.Of[f] >= 0) of[_leaks.Of[f]] = true;
        var moments = MomentsOf(takes);
        var each = new Run[moments.Count][];
        Parallel.For(0, moments.Count, Skin.Quarter, m =>
        {
            var lit = _leaks.In(_model.Pose(moments[m].Clip, moments[m].Frame / moments[m].Clip.Fps), of);
            Runs([.. places.SelectMany((its, p) => lit.Where(t => its.Contains(t.Face)).Select(t => t with { Island = p }))], places.Length, out var where);
            var its = each[m] = new Run[places.Length];
            for (var p = 0; p < its.Length; p++) its[p] = new(0f, 0f, moments[m].Clip.Reference.Name, moments[m].Frame);
            foreach (var (t, degrees) in where) its[t.Island] = its[t.Island] with { Degrees = MathF.Max(its[t.Island].Degrees, degrees), Area = its[t.Island].Area + t.Area };
        });
        for (var p = 0; p < places.Length; p++) most[p] = each.MaxBy(e => e[p].Degrees)![p] with { Area = each.Max(e => e[p].Area) };
        return most;
    }

    // Of each island, how much of it is lit otherwise than most of it: m2, less of what is off by less than a right angle.
    private static float[] Runs(List<Leaks.Lit> lit, int count, out List<(Leaks.Lit Of, float Degrees)> where)
    {
        var main = Leaks.Most(lit, count);
        var off = new float[count];
        where = [];
        foreach (var t in lit)
        {
            var degrees = MathF.Max(Leaks.Angle(t.LitA, main[t.Island]), MathF.Max(Leaks.Angle(t.LitB, main[t.Island]), Leaks.Angle(t.LitC, main[t.Island])));
            if (degrees <= RunsMost) continue;
            off[t.Island] += t.Area * MathF.Min(degrees / 90f, 1f);
            where.Add((t, degrees));
        }
        return off;
    }

    // Of each island, how much of its area looks elsewhere than it is lit, of 1.
    private float[] Folds(List<Leaks.Lit> lit)
    {
        var (off, all) = (new float[_leaks.Count], new float[_leaks.Count]);
        foreach (var t in lit)
        {
            all[t.Island] += t.Area;
            if (t.Bent > FoldsMost) off[t.Island] += t.Area;
        }
        for (var i = 0; i < off.Length; i++) off[i] /= MathF.Max(all[i], 1e-12f);
        return off;
    }

    // ---- words ----

    public const string LoneSays = "The step parts this side alone, and the other has the same place cut otherwise: do its own there as well, or neither, else the two are unlike";

    private string Name(int island) => _names[island] ??= NameOf(_leaks.Islands[island]);

    private string NameOf(int[] faces)
    {
        var planes = faces.Select(f => _leaks.Faces[f].Plane).Where(p => p.Length > 0).GroupBy(p => p).OrderByDescending(g => g.Count()).Select(g => g.Key).ToArray();
        return planes.Length > 0 ? string.Join("+", planes.Take(3)) : Where.OfFaces(_leaks.Mesh, faces);
    }

    // What it is, where, and the step that mends it, once it is asked for.
    public string Describe(Leak leak) => _said.TryGetValue(leak, out var said) ? said : _said[leak] = Say(leak);

    private string Say(Leak leak)
    {
        var (mend, island, two, found, alone) = Of(leak);
        var text = new StringBuilder();
        switch (leak.Kind)
        {
            case LeakKind.Runs: text.Append(FormattableString.Invariant($"the light runs inside {Name(leak.Island)}, up to {leak.Degrees:0} degrees")); break;
            case LeakKind.Folds: text.Append(FormattableString.Invariant($"{Name(leak.Island)} folds, and turns as one: {MathF.Min(leak.Area / leak.Posed!.Values.Sum(v => v.Length()), 1f) * 100f:0} % of it looks up to {leak.Degrees:0} degrees off its light, in {leak.Often * 100f:0} % of the moments")); break;
            case LeakKind.NoWay: text.Append($"{Name(leak.Island)} faces no way as a whole (a ring, a doubled sheet), so it is lit round and not even"); break;
            case LeakKind.Stops: text.Append(FormattableString.Invariant($"a sharp edge stops inside {Name(leak.Island)}: both its sides are one island, the form turns {leak.Degrees:0} degrees there")); break;
            default: text.Append(two.Length > 0 ? two : $"{Name(leak.Island)} is one island"); text.Append(FormattableString.Invariant($", its faces look up to {leak.Degrees:0} degrees off their light")); break;
        }
        text.Append(FormattableString.Invariant($", {leak.Area * 1e4f:0} cm2, {leak.Pixels:0} px{(leak.Clip.Length > 0 ? $", in {leak.Clip} frame {leak.Frame:0}" : "")}; near:{leak.At.X:0.###},{leak.At.Y:0.###},{leak.At.Z:0.###},{MathF.Max(MathF.Sqrt(leak.Area) * 1.2f, 0.05f):0.##}; {Check.Listed(leak.Faces)}"));
        if (leak.Kind == LeakKind.Runs) return text.Append($"\n   by its weights, no edge helps: {Pulled(leak.Island)}").ToString();
        var name = Path.GetFileNameWithoutExtension(mend.File);
        var others = _together.TryGetValue(mend.File, out var its) ? its : _together[mend.File] = new Together(mend);
        var folds = leak.Kind == LeakKind.Folds;
        if (folds || Renamed(mend, found, others.Names) is not { } step)
        {
            // Its names are part of what is sought.
            (mend, alone) = (mend.For(leak.Faces[0]), null);
            mend.Without(others.Names);
            step = folds ? mend.Fold(island, leak.Posed!, leak.Area) : Seek(leak, mend, island);
        }
        (leak.Step, leak.Mesh) = (step, name);
        var held = leak.Step.Length > 0 && !others.Takes(leak.Step, folds ? mend.Own(leak.Posed!) : null, leak.Area, alone);
        if (held) leak.Step = "";
        leak.Waits = held && others.Count > 0;
        leak.Lone = mend.Ours && mend.Lone(island, leak.Step);
        leak.Seam = mend.Seam;
        if (mend.Seam) return text.Append("\n   it would need a border down the middle, where both sides are alike: is it wanted there? Else a `cut` beside it, or it stays").ToString();
        if (folds && !leak.Waits) return text.Append(leak.Step.Length > 0 ? $"\n   a border at the fold: edit {name} do=\"{leak.Step}\"" : mend.Ours ? "\n   no border between two of its bones is enough: smaller planes at the fold, or it stays" : $"\n   its faces are {name}'s: check {name} says the step").ToString();
        if (held) return text.Append(others.Count > 0 ? "\n   its step doesn't go with those told before it: do these, then `check` again" : "\n   the step that parts it leaves the whole worse: it wants a `cut`").ToString();
        text.Append(leak.Step.Length > 0 ? $"\n   to part it: edit {name} do=\"{leak.Step}\"{(leak.Lone ? $"\n   {LoneSays}" : "")}" : mend.Why.Length > 0 ? $"\n   {mend.Why}" : mend.Ours ? "\n   no line along its edges parts it into even planes: it wants a `cut`" : $"\n   its faces are {name}'s: check {name} says the step");
        return text.ToString();
    }

    private static string Marks(LeakMend mend, int island) =>
        "sharp edges=" + string.Join(',', mend.Leaks.Edges.Where(e => e.Value.Count == 2 && e.Value.TrueForAll(f => mend.Leaks.Of[f] == island)).Select(e => $"{Math.Min(e.Key.A, e.Key.B)}-{Math.Max(e.Key.A, e.Key.B)}").Order(StringComparer.Ordinal));

    // The joints an island's corners go with unlike each other, the two that differ most.
    private string Pulled(int island)
    {
        var its = _leaks.Islands[island].SelectMany(f => _leaks.Faces[f].Vertices).Distinct().Select(v => _leaks.Mesh.WeightsOf(v) ?? []).ToArray();
        var bones = its.SelectMany(w => w.Select(x => x.Bone)).Distinct().Select(b => (Bone: b, Shares: its.Select(w => w.Where(x => x.Bone == b).Sum(x => x.Weight)).ToArray()));
        return "its corners go " + string.Join(" and ", bones.OrderByDescending(b => b.Shares.Max() - b.Shares.Min()).Take(2).Select(b => FormattableString.Invariant($"{b.Shares.Min() * 100f:0}-{b.Shares.Max() * 100f:0} % with {MeshWhole.LastOf(b.Bone)}")));
    }

    // The bone whose bend draws it: the one its corners share least alike.
    private string Joint(int island)
    {
        var its = _leaks.Islands[island].SelectMany(f => _leaks.Faces[f].Vertices).Distinct().Select(v => _leaks.Mesh.WeightsOf(v) ?? []).ToArray();
        var bone = its.SelectMany(w => w.Select(x => x.Bone)).Distinct().MaxBy(b => its.Select(w => w.Where(x => x.Bone == b).Sum(x => x.Weight)).ToArray() is var s ? s.Max() - s.Min() : 0f);
        return bone == null ? "no bone" : MeshWhole.LastOf(bone);
    }

    // What leaks into what, through how many edges and where.
    private string Between(LeakMend mend, int island)
    {
        if (island < 0) return "";
        var (its, part) = (mend.Leaks.Islands[island], mend.Parts(island));
        var edges = mend.Between(island, part);
        if (edges.Length == 0) return "";
        var names = Enumerable.Range(0, part.Max() + 1).Select(p =>
        {
            int[] mine = [.. its.Where((_, i) => part[i] == p)];
            return part.Max() < 8 && mine.Select(f => mend.Leaks.Faces[f].Plane).Distinct().ToArray() is [{ Length: > 0 } plane] ? plane : Where.OfFaces(mend.Mesh, mine);
        }).ToArray();
        var at = edges.Aggregate(Vector3.Zero, (s, e) => s + (mend.Mesh.Vertices[e.A] + mend.Mesh.Vertices[e.B]) * 0.5f) / edges.Length;
        var through = FormattableString.Invariant($"through {Steps.Of(edges.Length, "edges")} at {at.X:0.##},{at.Y:0.##},{at.Z:0.##}");
        return names.Distinct().Count() > 1 ? $"{IslandChange.And(names)} are one island {through}" : $"{names[0]} is one island where its form is {names.Length} planes, {through}";
    }
}
