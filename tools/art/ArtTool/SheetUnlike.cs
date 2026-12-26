//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What of a mesh is unlike the sheet, in words and centimetres, the largest first. Three things are measured, view
//  by view: the outline; the borders of colours inside it (a hem, a stripe); and small patches of one colour as a
//  whole (a brow, an eye, a mouth). A piece that is there and elsewhere is told as moved, not as too thick on
//  one side and too thin on the other; a limb that hangs otherwise as a pose.
//

using System.Globalization;
using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed class Unlike
{
    public string Place = "", What = "";                // "left thigh, outer side, 0.61 m up"; "2.3 cm too thin"
    public float Size, Weight;                          // metres; what it is sorted by
    public Vector3 At;                                  // in the figure's space
    public Vector3 By;                                  // what would put it right
    public float Reach;                                 // how far round At it goes
    public int Face = -1;
    public string View = "";
    public readonly List<string> Seen = [];             // where it shows: "front 2.3"
    public Vector2 Spot;                                // in its view, metres
    public bool Both;                                   // its twin as well
    public string Note = "";
    public string Kind = "";                            // what has to be the same for two views to mean one thing
}

public sealed class SheetUnlike
{
    public bool Compared;                               // a view of the sheet was near enough for it
    public readonly List<Unlike> All = [];
    public readonly List<string> Words = [];            // how alike it is on the whole, poses
    public string[] Lost = [];                          // patches of the mesh the sheet has nothing like
    public readonly List<(string View, Vector2 P, Vector2 N, float D)> Measured = [];     // each place of a line, the way it faces, and how far that way the sheet has it
    private readonly Standing _standing;
    private readonly float _least;                      // metres: less is not told
    private readonly Func<int, bool>? _part;
    private readonly string[] _bones;                   // of each face of the whole, as one says it

    private const float Every = SheetFit.Every;
    private const float Most = 0.08f;                   // further off is no longer the same edge

    // A point of the mesh's outline.
    private struct Point
    {
        public Vector2 P, N;                            // as it is
        public Vector2 By;                              // what is explained already: its limb's pose, a piece moved
        public Vector3 At;
        public int Face;
        public string Bone;
        public bool Said;                               // in a finding
        public bool End;                                // the sheet's line ends or bends away before it comes here
        public Vector2 To;                              // the way D is measured: the sheet's line faces there
        public bool Other;                              // the sheet's line there is of another thing: hair before the skull
        public float D;                                 // the sheet is so far outside, below 0 inside; NaN: nothing there
    }

    public SheetUnlike(SheetPicture sheet, SheetFit fit, Standing standing, IReadOnlyList<Flat.Palette> palettes, float least, Func<int, bool>? part, RectM[]? rects, (float Low, float High)? band = null, bool strict = false)
    {
        (_standing, _least, _part, _band, _strict, _sheet) = (standing, least, part, band, strict, sheet);
        _bust = fit.Bust;
        _bones = BonesOf(standing.Model.Whole.Mesh);
        var off = new List<float>();
        var besides = new List<string>();
        for (var v = 0; v < fit.Views.Count; v++)
        {
            var view = fit.Views[v];
            if (fit.Lost) continue;
            if (view.Off > 0.05f || Lies(view)) { Words.Add(Apart(view)); continue; }
            Compared = true;
            var from = Besides(view);
            if (from > float.MinValue) besides.Add(FormattableString.Invariant($"{view.Name} {from:0.00}"));
            Outline(view, off, MathF.Max(from, band?.Low ?? float.MinValue), band?.High ?? float.MaxValue);
            Inside(sheet, view, palettes, rects?[v]);
            All.RemoveAll(u => u.View == view.Name && (u.Spot.Y < from || band is { } b && (u.Spot.Y < b.Low || u.Spot.Y > b.High)));
            Measured.RemoveAll(m => m.View == view.Name && m.P.Y < from);
        }
        Merge();
        if (besides.Count > 0) Words.Add($"the sheet goes on below the mesh, shoulders perhaps; not compared under these heights: {string.Join(", ", besides)} m");
        if (off.Count > 0)
        {
            off.Sort();
            Words.Insert(0, FormattableString.Invariant($"outline: half of it within {off[off.Count / 2] * 1000:0.0} mm of the sheet's, nine tenths within {off[off.Count * 9 / 10] * 1000:0.0} mm"));
        }
    }

    // The whole drawn that much higher or lower: a straight side covers its like all the same, and most of the outline may be sides.
    private static bool Lies(SheetView view)
    {
        var theirs = view.TheirsInMetres();
        if (view.Ours.Count == 0 || theirs.Length == 0) return false;
        var (our, its) = (Around(view.Ours), Around(theirs));
        var (low, top, high) = (its.Min.Y - our.Min.Y, its.Max.Y - our.Max.Y, our.Max.Y - our.Min.Y);
        return MathF.Abs(low) > MathF.Max(0.05f, high * 0.1f) && MathF.Abs(top - low) < high * 0.02f;
    }

    private static (Vector2 Min, Vector2 Max) Around(IEnumerable<Loop> loops) => loops.SelectMany(l => l.P).Aggregate((Min: new Vector2(float.MaxValue), Max: new Vector2(float.MinValue)), (b, p) => (Vector2.Min(b.Min, p), Vector2.Max(b.Max, p)));

    // Too far from each other to be compared line by line: which of size, place and build it is, and how wide each is at some heights.
    private static string Apart(SheetView view)
    {
        var theirs = view.TheirsInMetres();
        if (view.Ours.Count == 0 || theirs.Length == 0) return $"{view.Name}: no outline to compare";
        var (our, its) = (Around(view.Ours), Around(theirs));
        var (high, drawn) = (our.Max.Y - our.Min.Y, its.Max.Y - its.Min.Y);
        var text = $"{view.Name}: nothing is told line by line, for half of the outline is {(view.Off * 100f).ToString("0", CultureInfo.InvariantCulture)} cm or more from the sheet's: ";
        if (MathF.Abs(drawn / high - 1f) > 0.06f)
            return text + FormattableString.Invariant($"the figure drawn is {drawn:0.00} m high as it is laid, the mesh {high:0.00}. Is it the same figure: `pixels = {view.Px * drawn / high:0.#}` in art.cfg makes them one size. Is it a part of it: that part's own mesh, or `whole=<the sheet of the whole figure>`");
        var up = its.Min.Y - our.Min.Y;
        if (MathF.Abs(up) > 0.05f)
            return text + FormattableString.Invariant($"as high as it, but the sheet's lies {MathF.Abs(up) * 100f:0} cm {(up > 0f ? "higher" : "lower")}: `floor = {view.Floor - up * view.Px:0}` in art.cfg lays its feet on the mesh's");
        var aside = ((its.Min.X + its.Max.X) - (our.Min.X + our.Max.X)) * 0.5f;
        text += "as high as it, but of another build or in another pose. How wide, all across, m up: ";
        text += string.Join("; ", new[] { 0.95f, 0.85f, 0.75f, 0.6f, 0.45f, 0.3f, 0.1f }.Select(t => our.Min.Y + high * t)
            .Select(y => (y, Ours: Across(view.Ours, y), Its: Across(theirs, y))).Where(w => w.Ours > 0f && w.Its > 0f)
            .Select(w => FormattableString.Invariant($"{w.y:0.00} mesh {w.Ours * 100f:0} cm, sheet {w.Its * 100f:0}")));
        if (MathF.Abs(aside) > 0.05f) text += FormattableString.Invariant($". Their middles are {MathF.Abs(aside) * 100f:0} cm apart: is it the sheet's place that is wrong, `{view.Name} = {view.Middle + aside * view.Px:0}`");
        return text;
    }

    private static float Across(IEnumerable<Loop> loops, float y)
    {
        var its = loops.SelectMany(l => l.P).Where(p => MathF.Abs(p.Y - y) < Every * 1.5f).Select(p => p.X).DefaultIfEmpty().ToArray();
        return its.Max() - its.Min();
    }

    private readonly bool _bust;
    private readonly bool _strict;                      // a border to what isn't of the part is not told either
    private readonly SheetPicture _sheet;
    private readonly (float Low, float High)? _band;

    // A sheet of a head shows shoulders and a shirt the head is not made with: from what height on, downward, it is wider than
    // the mesh and goes on below its end.
    private float Besides(SheetView view)
    {
        var low = _standing.Box.Min.Y;
        if (!_bust || view.ToMetres(new Vector2(0, view.Figure.Y + view.Figure.Height)).Y > low - 0.004f) return float.MinValue;
        var near = new SheetFit.Near([.. view.Ours, .. view.Slits], 0.01f);
        var from = low;
        foreach (var loop in view.TheirsInMetres())
        {
            var points = loop.P.Select((p, i) => new Point { P = p, N = loop.N[i], D = near.Of(p, loop.N[i], Most, -1f) is { } its ? Vector2.Distance(p, its.P) : Most }).ToArray();
            foreach (var (first, count) in Stretches(points, 0.008f, 0.004f, alike: true))
            {
                var its = Enumerable.Range(0, count).Select(k => points[(first + k) % points.Length].P.Y).ToArray();
                if (its.Min() < low + 0.01f) from = MathF.Max(from, its.Where(y => y < low + _standing.Box.Size.Y * 0.3f).DefaultIfEmpty(low).Max());
            }
        }
        return from + 0.004f;
    }

    public static string[] BonesOf(MeshFile mesh)
    {
        var parts = mesh.Groups.SelectMany(g => g.Faces.Select(_ => g.Part ?? "")).ToArray();
        return [.. mesh.Faces.Select((f, i) => f.Vertices.SelectMany(v => mesh.WeightsOf(v) ?? []).GroupBy(w => w.Bone).Select(g => (g.Key, Sum: g.Sum(w => w.Weight))).OrderByDescending(g => g.Sum).ThenBy(g => g.Key, StringComparer.Ordinal).FirstOrDefault().Key is { } bone ? Where.Said(bone) : parts[i])];
    }

    // ---- the outline ----

    private void Outline(SheetView view, List<float> off, float low, float high)
    {
        var theirs = view.TheirsInMetres();
        var near = new SheetFit.Near(theirs, 0.01f);
        var loops = view.Ours.Select(l => Points(view, l)).ToArray();
        Measure(near, loops);
        Others(view, near, loops);
        // Two lines that face the same way: past the sheet's corner everything is nearest to that corner, which says nothing of the line.
        foreach (var p in loops.SelectMany(l => l)) if (!float.IsNaN(p.D) && !p.End && Vector2.Dot(p.To, p.N) > 0.9f) Measured.Add((view.Name, p.P, p.To, p.D));
        Poses(view, near, loops);
        foreach (var loop in loops)
        {
            foreach (ref readonly var p in loop.AsSpan()) if (Told(p.Face) && !p.Other && p.P.Y >= low && p.P.Y <= high && loop.Length * Every >= SheetFit.LeastLoop) off.Add(float.IsNaN(p.D) ? Most : MathF.Abs(p.D));
            if (loop.Length * Every < SheetFit.LeastLoop) continue;
            Pieces(view, near, loop);
            Runs(view, loop);
        }
        Missing(view, theirs, loops);
    }

    private bool Told(int face) => face >= 0 && (_part == null || _part(face));

    private Point[] Points(SheetView view, Loop loop)
    {
        var points = new Point[loop.P.Length];
        for (var i = 0; i < points.Length; i++)
        {
            var at = view.Flat.Near(view.Flat.ToPixel(loop.P[i]));
            var face = at < 0 ? -1 : view.Flat.Face[at];
            points[i] = new Point { P = loop.P[i], N = loop.N[i], Face = face, Bone = face < 0 ? "" : _bones[face], At = at < 0 ? default : view.Flat.PlaceOf(at) };
        }
        return points;
    }

    private static void Measure(SheetFit.Near near, Point[][] loops) { foreach (var loop in loops) Measure(near, loop, 0, loop.Length); }

    private static void Measure(SheetFit.Near near, Point[] loop, int from, int count) =>
        Parallel.For(0, count, k => { ref var p = ref loop[(from + k) % loop.Length]; p.D = Distance(near, p.P + p.By, p.N, out p.End, out p.To); });

    // Alike is measured with alike: where the sheet's line is of another colour, and that colour is one the mesh has close by, the
    // line is that one's. A curl's root is no higher crown.
    private void Others(SheetView view, SheetFit.Near near, Point[][] loops)
    {
        const float Unlike_ = 25f, Round = 0.06f;
        var inward = MathF.Max(0.003f, 2f / view.Px);
        var its = loops.Select(l => l.Select(p => view.Flat.Near(view.Flat.ToPixel(p.P - p.N * inward)) is >= 0 and var at ? view.Flat.Lab[at] : new Vector3(float.NaN)).ToArray()).ToArray();
        var all = loops.SelectMany((l, i) => l.Select((p, k) => (p.P, Lab: its[i][k])).Where((_, k) => k % 3 == 0)).Where(p => !float.IsNaN(p.Lab.X)).ToArray();
        for (var l = 0; l < loops.Length; l++)
        {
            var (loop, labs) = (loops[l], its[l]);
            Parallel.For(0, loop.Length, Skin.Quarter, k =>
            {
                ref var p = ref loop[k];
                if (float.IsNaN(p.D) || MathF.Abs(p.D) < _least || float.IsNaN(labs[k].X) || near.Of(p.P, p.N, Most) is not { } there) return;
                var lab = _sheet.LabAt(view.ToPixel(there.P - there.N * inward));
                var own = Vector3.Distance(lab, labs[k]);
                if (own < Unlike_) return;
                foreach (var (at, other) in all)
                    if (Vector2.DistanceSquared(at, there.P) < Round * Round && Vector3.Distance(lab, other) < own * 0.4f) { (p.Other, p.D) = (true, float.NaN); return; }
            });
        }
    }

    private static float Distance(SheetFit.Near near, Vector2 at, Vector2 normal) => Distance(near, at, normal, out _, out _);

    private static float Distance(SheetFit.Near near, Vector2 at, Vector2 normal, out bool end, out Vector2 to)
    {
        (end, to) = (false, normal);
        if (near.Of(at, normal, Most) is not { } its) return float.NaN;
        var away = its.P - at;
        var d = Vector2.Dot(away, its.N);
        // Beside its end, not before it: how far that is, and not how far its line would be.
        // Its line there is only a little shorter, for what it ends at lies elsewhere: that is told of what it ends at.
        if (away.Length() < 0.03f && MathF.Abs(Vector2.Dot(away, normal)) < away.Length() * 0.4f) return Vector2.Dot(away, normal);
        to = its.N;
        end = away.Length() > MathF.Min(MathF.Abs(d), MathF.Abs(Vector2.Dot(away, normal))) + 0.01f;
        return end ? MathF.CopySign(away.Length(), Vector2.Dot(away, normal)) : d;
    }

    // ---- moved ----

    // The one shift that lays these points on the sheet; null: none does, or their normals say nothing of one way.
    private static (Vector2 By, float Before, float After)? Shift(SheetFit.Near near, IReadOnlyList<Point> points, bool turn, Vector2 about, out float angle)
    {
        angle = 0f;
        var by = Vector2.Zero;
        float Cost(Vector2 t, float a) { var (sin, cos) = MathF.SinCos(a); var all = points.Select(p => Distance(near, Turned(p.P + p.By) + t, new Vector2(p.N.X * cos - p.N.Y * sin, p.N.X * sin + p.N.Y * cos)) is var d && float.IsNaN(d) ? Most : MathF.Min(MathF.Abs(d), Most)).Order().ToArray(); return all.Take(Math.Max(all.Length * 9 / 10, 1)).Average(); Vector2 Turned(Vector2 q) { var r = q - about; return about + new Vector2(r.X * cos - r.Y * sin, r.X * sin + r.Y * cos); } }
        var before = Cost(by, 0f);
        for (var pass = 0; pass < 14; pass++)
        {
            float xx = 1e-6f, yy = 1e-6f, xy = 0, xr = 0, yr = 0, aa = 1e-9f, ar = 0;
            var (sin, cos) = MathF.SinCos(angle);
            var trust = MathF.Max(0.03f * MathF.Pow(0.75f, pass), 0.003f);
            foreach (var p in points)
            {
                var arm = p.P + p.By - about;
                arm = new Vector2(arm.X * cos - arm.Y * sin, arm.X * sin + arm.Y * cos);
                var n = new Vector2(p.N.X * cos - p.N.Y * sin, p.N.X * sin + p.N.Y * cos);
                if (near.Of(about + arm + by, n, Most) is not { } its) continue;
                var r = Vector2.Dot(its.P - about - arm - by, its.N);
                var w = 1f / (1f + r * r / (trust * trust));
                var m = its.N;
                xx += w * m.X * m.X; yy += w * m.Y * m.Y; xy += w * m.X * m.Y; xr += w * m.X * r; yr += w * m.Y * r;
                var along = m.Y * arm.X - m.X * arm.Y;
                aa += w * along * along; ar += w * along * r;
            }
            if (turn) { angle += ar / aa; if (MathF.Abs(ar / aa) < 1e-5f) break; continue; }
            var (det, sum) = (xx * yy - xy * xy, xx + yy);
            // All of them face one way: how far the piece went along itself nobody can see.
            if (det < 0.06f * sum * sum) return null;
            var step = new Vector2(yy * xr - xy * yr, xx * yr - xy * xr) / det;
            by += step;
            if (step.Length() < 1e-5f) break;
        }
        return (by, before, Cost(by, angle));
    }

    // Limbs that hang otherwise in the sheet: turned about their joint their outline lies on it. Whole ones before their ends.
    private void Poses(SheetView view, SheetFit.Near near, Point[][] loops)
    {
        var mesh = _standing.Model.Whole.Mesh;
        if (!_standing.Model.Rigged) return;
        foreach (var (root, name) in new[] { ("upper arm", "arm"), ("forearm", "forearm"), ("hand", "hand"), ("thigh", "leg"), ("shin", "lower leg"), ("head", "head") })
            foreach (var side in root == "head" ? new[] { "" } : ["left ", "right "])
            {
                var bone = mesh.Bones.FindIndex(b => Where.Said(b.Name) == side + root);
                if (bone < 0) continue;
                var under = new HashSet<string>(StringComparer.Ordinal);
                for (var b = 0; b < mesh.Bones.Count; b++) for (var up = b; up >= 0; up = mesh.Bones[up].Parent is { } parent ? mesh.FindBone(parent) : -1) if (up == bone) { under.Add(Where.Said(mesh.Bones[b].Name)); break; }
                var its = loops.SelectMany((l, i) => l.Select((p, k) => (Loop: i, Index: k, Point: p))).Where(p => under.Contains(p.Point.Bone)).ToArray();
                if (its.Length < 30) continue;
                var joint = JointOf(mesh, bone);
                var about = new Vector2(Vector3.Dot(joint, view.Flat.Right), joint.Y);
                if (Shift(near, [.. its.Select(p => p.Point)], turn: true, about, out var angle) is not { } found) continue;
                var degrees = angle * (180f / MathF.PI);
                if (MathF.Abs(degrees) is < 1.5f or > 35f || found.After > found.Before * 0.5f || found.Before < 0.004f) continue;
                var (sin, cos) = MathF.SinCos(angle);
                foreach (var (l, k, p) in its)
                {
                    var r = p.P + p.By - about;
                    loops[l][k].By = about + new Vector2(r.X * cos - r.Y * sin, r.X * sin + r.Y * cos) - p.P;
                    loops[l][k].D = Distance(near, loops[l][k].P + loops[l][k].By, p.N);
                }
                // Turned from right to up in the picture; which way that is for the limb, its end says.
                var end = its.MaxBy(p => (p.Point.P - about).LengthSquared()).Point;
                var went = loops.SelectMany(l => l).First(p => p.P == end.P).By;
                Words.Add(FormattableString.Invariant($"pose: in the {view.Name} view the sheet's {side}{name} is turned by {MathF.Abs(degrees):0.0} degrees, its end {went.Length() * 100:0.0} cm {Way(view.Name, went)}: not the form, taken out below"));
            }
    }

    // The file's place, turned to the front.
    private static Vector3 JointOf(MeshFile mesh, int bone) => Vector3.Transform(mesh.Bones[bone].Head, Matrix4x4.CreateRotationY(-Model.Front * (MathF.PI / 180f)));

    // Stretches of the outline that are off as one: an ear, a horn, a bun.
    private void Pieces(SheetView view, SheetFit.Near near, Point[] loop)
    {
        var n = loop.Length;
        if (n < 12) return;
        // A stretch goes on over what is well for as long as a piece's own side, where it only slid along itself.
        foreach (var (from, count) in Stretches(loop, MathF.Max(_least * 0.5f, 0.0015f), 0.06f, alike: false))
        {
            if (count > n * 0.6f) continue;
            // It stands out: its ends lie nearer to each other than the way round it. The side of a leg does not.
            if (Vector2.Distance(loop[from].P, loop[(from + count - 1) % n].P) > count * Every * 0.75f) continue;
            // The shift is the off points': tried on them all, and on the halves where a stretch is two pieces.
            foreach (var (f, c) in new[] { (from, count), (from, count / 2), (from + count / 2, count - count / 2) })
            {
                var points = Enumerable.Range(0, c).Select(k => loop[(f + k) % n]).ToArray();
                if (points.Length < 8 || points.Count(p => Told(p.Face)) * 2 < points.Length) continue;
                if (Shift(near, points, turn: false, default, out _) is not { } its || its.By.Length() < _least || its.Before < _least * 0.4f || its.After > its.Before * 0.3f) continue;
                // A piece that moved has a side ahead and one behind, or sides that slid along; one that faces the shift alone is thicker or thinner.
                var way = Vector2.Normalize(its.By);
                if (points.Length * Every < 0.02f || points.Count(p => MathF.Abs(Vector2.Dot(p.N, way)) < 0.5f) < points.Length * 0.25f && new[] { way, -way }.Any(w => points.Count(p => Vector2.Dot(p.N, w) > 0.4f) < points.Length * 0.12f)) continue;
                var middle = points.Aggregate(Vector2.Zero, (s, p) => s + p.P) / points.Length;
                var centre = points.MinBy(p => Vector2.DistanceSquared(p.P, middle));
                var box = Box.Empty;
                foreach (var p in points) box = box.With(new Vector3(p.P, 0f));
                All.Add(new Unlike
                {
                    Kind = "moved", Place = PlaceOf(points, null, view), What = FormattableString.Invariant($"the whole piece ({MathF.Max(box.Size.X, box.Size.Y) * 100:0} cm of outline) sits {Said(view.Name, -its.By)}"), Size = its.By.Length(), Weight = its.By.Length() * 1.2f,
                    At = centre.At, By = In3D(view, its.By), Reach = MathF.Max(box.Size.Length() * 0.5f, 0.01f), Face = centre.Face, View = view.Name, Spot = middle,
                });
                for (var k = 0; k < c; k++) { ref var p = ref loop[(f + k) % n]; p.By += its.By; p.Said = true; }
                Measure(near, loop, f, c);
                if (c == count) break;
            }
        }
    }

    // The stretches where it is off by more than that, gaps up to `gap` metres of outline in them; alike: to one side only.
    private static List<(int From, int Count)> Stretches(Point[] loop, float least, float gap, bool alike)
    {
        var n = loop.Length;
        var length = Vector2.Distance(loop[0].P, loop[1 % n].P);
        for (var i = 1; i < Math.Min(n, 12); i++) length = MathF.Max(length, Vector2.Distance(loop[i].P, loop[(i + 1) % n].P));
        var most = Math.Max((int)(gap / MathF.Max(length, 1e-4f)), 1);
        int Off(int i) { var d = loop[i % n].D; return float.IsNaN(d) ? 0 : d > least ? 1 : d < -least ? -1 : 0; }
        var start = Enumerable.Range(0, n).FirstOrDefault(i => Off(i) == 0 && Enumerable.Range(0, Math.Min(most + 1, n)).All(k => Off(i + n - k) == 0), 0);
        var found = new List<(int, int)>();
        for (var i = start; i < start + n; i++)
        {
            if (Off(i) == 0) continue;
            var (from, last, side, bone) = (i, i, Off(i), loop[i % n].Bone);
            for (var k = i + 1; k < start + n && k - last <= most; k++)
                if (Off(k) != 0)
                {
                    if (alike && (Off(k) != side || loop[k % n].Bone != bone)) break;
                    last = k;
                }
            found.Add((from % n, last - from + 1));
            i = last;
        }
        return found;
    }

    private void Runs(SheetView view, Point[] loop)
    {
        foreach (var (from, count) in Stretches(loop, _least, 0.012f, alike: true))
        {
            var points = Enumerable.Range(0, count).Select(k => loop[(from + k) % loop.Length]).Where(p => !float.IsNaN(p.D) && Told(p.Face)).ToArray();
            if (points.Length < 3) continue;
            var sizes = points.Select(p => MathF.Abs(p.D)).Order().ToArray();
            var size = sizes[(int)(sizes.Length * 0.85f)];
            var peak = points.MinBy(p => MathF.Abs(MathF.Abs(p.D) - size) + Vector2.Distance(p.P, points[points.Length / 2].P) * 0.05f);
            var long_ = Enumerable.Range(1, points.Length - 1).Sum(k => MathF.Min(Vector2.Distance(points[k].P, points[k - 1].P), 0.02f));
            if (long_ < 0.008f) continue;
            var out_ = peak.D > 0f;
            var ends = points.Count(p => p.End) > points.Length / 2;
            for (var k = 0; k < count; k++) if (!float.IsNaN(loop[(from + k) % loop.Length].D)) loop[(from + k) % loop.Length].Said = true;
            var way = points.Where(p => MathF.Abs(p.D) >= size * 0.6f).Aggregate(Vector2.Zero, (s, p) => s + p.N);
            way = way.LengthSquared() > 1e-6f ? Vector2.Normalize(way) : peak.N;
            All.Add(new Unlike
            {
                Kind = (out_ ? "+" : "-") + Side(view, way), Place = PlaceOf(points, way, view), What = ends ? $"the gap or the tip there ends {Cm(size)} elsewhere on the sheet" : $"{Cm(size)} {Much(way, out_)}", Size = size, Weight = size * MathF.Min(1f, long_ / 0.03f) * (ends ? 0.3f : 1f),
                At = peak.At, By = ends ? default : In3D(view, way * (out_ ? size : -size)), Reach = Math.Clamp(long_ * 0.5f, 0.015f, 0.15f), Face = peak.Face, View = view.Name, Spot = peak.P,
            });
        }
    }

    private static string Much(Vector2 way, bool thin) => MathF.Abs(way.X) >= 0.6f ? thin ? "too thin" : "too thick" : way.Y > 0f == thin ? "too low" : "too high";

    // What the sheet has and the mesh nothing for: an ear, a tuft.
    private void Missing(SheetView view, Loop[] theirs, Point[][] ours)
    {
        var near = new SheetFit.Near([.. ours.Select(l => new Loop([.. l.Select(p => p.P + p.By)], [.. l.Select(p => p.N)])), .. view.Slits], 0.01f);
        // Where the mesh's outline was found to be off, the sheet's has been told of.
        var told = new SheetFit.Near(ours.Select(l => l.Where(p => p.Said && !p.End).ToArray()).Select(l => new Loop([.. l.Select(p => p.P + p.By + p.N * p.D)], [.. l.Select(p => p.N)])), 0.01f);
        foreach (var loop in theirs)
        {
            if (loop.P.Length < SheetFit.LeastLoop * view.Px) continue;
            var points = loop.P.Select((p, i) => new Point { P = p, N = loop.N[i], D = near.Of(p, loop.N[i], Most, -1f) is { } its ? Vector2.Distance(p, its.P) : Most }).ToArray();
            foreach (var (from, count) in Stretches(points, MathF.Max(_least * 2f, 0.01f), 0.004f, alike: true))
            {
                if (count > points.Length * 0.9f) continue;
                var far = Enumerable.Range(0, count).Select(k => points[(from + k) % points.Length]).MaxBy(p => p.D);
                if (told.Of(far.P, far.N, 0.012f, -1f) != null) continue;
                // Told already by the mesh's own outline there?
                if (All.Any(u => u.View == view.Name && Vector2.Distance(u.Spot, far.P) < u.Reach + far.D + 0.03f && u.Size > far.D * 0.6f)) continue;
                var at = view.Flat.Near(view.Flat.ToPixel(far.P), (int)(Most * 1.5f * view.Flat.Px));
                if (at < 0 || !Told(view.Flat.Face[at])) continue;
                var face = view.Flat.Face[at];
                var there = view.Flat.PlaceOf(at);
                var inside = view.Flat.Face[Math.Clamp((int)view.Flat.ToPixel(far.P).Y, 0, view.Flat.High - 1) * view.Flat.Wide + Math.Clamp((int)view.Flat.ToPixel(far.P).X, 0, view.Flat.Wide - 1)] >= 0;
                All.Add(new Unlike
                {
                    Kind = "missing", Place = PlaceOf([new Point { P = far.P, N = far.N, At = there, Face = face, Bone = _bones[face] }], far.N, view), What = inside ? $"the sheet is open there: its gap reaches {Cm(far.D)} further in" : $"the sheet has something there that the mesh lacks, {Cm(far.D)}{(far.D > Most * 0.98f ? " or more" : "")} out from it",
                    Size = far.D, Weight = far.D * MathF.Min(1f, count * Vector2.Distance(points[0].P, points[1 % points.Length].P) / 0.03f), At = there, Reach = far.D, Face = face, View = view.Name, Spot = far.P,
                });
            }
        }
    }

    // ---- inside ----

    private sealed record Border(Vector2 P, Vector2 N, Vector3 Step, int Pixel, int Outer);      // Step: from its own colour to the other's, as the sheet's pixels would show it

    private void Inside(SheetPicture sheet, SheetView view, IReadOnlyList<Flat.Palette> palettes, RectM? rect)
    {
        var box = view.Flat;
        // Drawn fine enough that a lid is more than a pixel.
        var its = rect ?? new RectM(box.ToMetres(default).X, box.ToMetres(new Vector2(box.Wide, 0)).X, box.ToMetres(new Vector2(0, box.High)).Y, box.ToMetres(default).Y);
        var flat = new Flat(_standing, view.Name, rect == null ? 1200f : 2000f, palettes, its);
        var patches = PatchesOf(flat, Beside / view.Px, 0.5f / view.Px);
        foreach (var (borders, area, size) in patches)
        {
            if (_strict) borders.RemoveAll(b => !Told(flat.Face[b.Pixel]) || b.Outer >= 0 && !Told(b.Outer));
            if (!borders.Any(b => Told(flat.Face[b.Pixel])) || borders.Count < 6) continue;
            // Its limb's pose or a moved piece takes what is on it along.
            if (size < 0.12f && area < 0.006f) Small(sheet, view, flat, borders, size);
            else Edges(sheet, view, flat, borders);
        }
    }

    private const float Beside = 1.2f;                  // pixels of the sheet from a border to where its two colours are read
    private const float Seen = 14f;                     // colours less apart than this are one patch: folds and light

    private List<(List<Border> Borders, float Area, float Size)> PatchesOf(Flat flat, float beside, float half)
    {
        var (w, h) = (flat.Wide, flat.High);
        var patch = new int[w * h];
        var count = new List<int> { 0 };
        var first = new List<int> { 0 };
        var box = new List<RectInt> { default };
        var stack = new Stack<int>();
        var gradient = _standing.Faces.Select(f => f.Gradient).ToArray();
        bool Same(int a, int b) => gradient[flat.Face[a]] == gradient[flat.Face[b]] ? Vector3.Distance(flat.Lab[a], flat.Lab[b]) < Seen * 1.5f : Vector3.Distance(flat.Lab[a], flat.Lab[b]) < 4f;
        for (var i = 0; i < patch.Length; i++)
        {
            if (flat.Face[i] < 0 || patch[i] != 0) continue;
            var id = count.Count;
            var (n, x0, x1, y0, y1) = (0, w, 0, h, 0);
            patch[i] = id;
            stack.Push(i);
            while (stack.Count > 0)
            {
                var p = stack.Pop();
                var (x, y) = (p % w, p / w);
                n++;
                (x0, x1, y0, y1) = (Math.Min(x0, x), Math.Max(x1, x), Math.Min(y0, y), Math.Max(y1, y));
                if (x > 0) Go(p - 1);
                if (x < w - 1) Go(p + 1);
                if (y > 0) Go(p - w);
                if (y < h - 1) Go(p + w);
                void Go(int q) { if (patch[q] == 0 && flat.Face[q] >= 0 && Same(p, q)) { patch[q] = id; stack.Push(q); } }
            }
            count.Add(n); first.Add(i); box.Add(new RectInt(x0, y0, x1 - x0 + 1, y1 - y0 + 1));
        }
        var all = new List<(List<Border>, float, float)>();
        var least = flat.Px * flat.Px * 0.000008f;      // 8 square millimetres
        for (var id = 1; id < count.Count; id++)
        {
            if (count[id] < least) continue;
            var b = box[id];
            var (wide, high) = (b.Width + 2, b.Height + 2);
            var mask = new bool[wide * high];
            for (var y = 0; y < b.Height; y++) for (var x = 0; x < b.Width; x++) mask[(y + 1) * wide + x + 1] = patch[(y + b.Y) * w + x + b.X] == id;
            var (borders, all_) = (new List<Border>(), 0);
            foreach (var loop in Loop.Of(mask, wide, high, Math.Max((int)(flat.Px * 0.001f), 1), Math.Max((int)(flat.Px * 0.0015f), 1), (int)(flat.Px * 0.008f)))
                for (var i = 0; i < loop.P.Length; i++)
                {
                    var at = loop.P[i] + new Vector2(b.X - 1, b.Y - 1);
                    int In(float away) { var q = at + loop.N[i] * away; var (x, y) = ((int)MathF.Floor(q.X), (int)MathF.Floor(q.Y)); return x < 0 || y < 0 || x >= w || y >= h ? -1 : y * w + x; }
                    var step = MathF.Max(flat.Px * 0.0015f, 1.5f);
                    var (inner, outer) = (In(-step), In(step));
                    if (inner < 0 || outer < 0 || patch[inner] != id || flat.Face[outer] < 0 || patch[outer] == id) continue;
                    // The smaller of two tells of their border, once.
                    if (count[patch[outer]] < count[id] && count[patch[outer]] >= least) continue;
                    var change = flat.Lab[outer] - flat.Lab[inner];
                    if (change.Length() < Seen) continue;
                    // What is finer than the sheet's pixels is not on it.
                    var shown = Mean(at + loop.N[i] * beside * flat.Px) - Mean(at - loop.N[i] * beside * flat.Px);
                    all_++;
                    if (shown.Length() >= Seen * 0.8f && Vector3.Dot(shown, change) > 0f) borders.Add(new Border(flat.ToMetres(at), new Vector2(loop.N[i].X, -loop.N[i].Y), shown, inner, flat.Face[outer]));
                }
            if (borders.Count >= 6 && borders.Count > all_ * 0.5f) all.Add((borders, count[id] / (flat.Px * flat.Px), MathF.Max(b.Width, b.Height) / flat.Px));
        }
        return all;

        // One pixel of the sheet there.
        Vector3 Mean(Vector2 at)
        {
            var (sum, n, reach) = (Vector3.Zero, 0, half * flat.Px);
            for (var y = Math.Max((int)(at.Y - reach), 0); y <= Math.Min((int)(at.Y + reach), h - 1); y++)
                for (var x = Math.Max((int)(at.X - reach), 0); x <= Math.Min((int)(at.X + reach), w - 1); x++)
                    if (flat.Face[y * w + x] >= 0) { sum += flat.Lab[y * w + x]; n++; }
            return n == 0 ? Vector3.Zero : sum / n;
        }
    }

    // How much of the change of colour that belongs here the sheet has here: 1 all of it, 0 none, below 0 the other way.
    private static float Alike(SheetPicture sheet, SheetView view, Border b, Vector2 by)
    {
        var normal = new Vector2(b.N.X, -b.N.Y);
        var at = view.ToPixel(b.P + by);
        // The sheet's figure may be darker or lighter as a whole: brightness counts less than hue.
        var weight = new Vector3(0.7f, 1f, 1f);
        var step = b.Step * weight;
        var change = (sheet.LabAt(at + normal * Beside) - sheet.LabAt(at - normal * Beside)) * weight;
        return Math.Clamp(Vector3.Dot(change, step) / step.LengthSquared(), -0.5f, 1f);
    }

    private static float Alike(SheetPicture sheet, SheetView view, List<Border> borders, Vector2 by) => borders.Average(b => Alike(sheet, view, b, by));

    // A patch as a whole: where on the sheet does it fit best, and is it as large there?
    private void Small(SheetPicture sheet, SheetView view, Flat flat, List<Border> all, float size)
    {
        // Seen from its edge it says nothing.
        var borders = all.Where((_, i) => i % Math.Max(all.Count / 90, 1) == 0).ToList();
        var pixel = 1f / view.Px;
        var here = Alike(sheet, view, borders, default);
        const float Range = 0.04f;
        var steps = (int)(Range * view.Px);
        var bys = Enumerable.Range(-steps, 2 * steps + 1).SelectMany(j => Enumerable.Range(-steps, 2 * steps + 1).Select(i => new Vector2(i, j) * pixel)).Where(by => by.Length() <= Range).ToArray();
        var tries = new (Vector2 By, float Is)[bys.Length];
        Parallel.For(0, bys.Length, Skin.Quarter, i => tries[i] = (bys[i], Alike(sheet, view, borders, bys[i])));
        // The nearer of two alike: a stripe is not its neighbour.
        var best = tries.MaxBy(t => t.Is - t.By.Length() * 3f);
        for (var step = 0.5f; step > 0.05f; step *= 0.5f)
            foreach (var d in new[] { Vector2.UnitX, -Vector2.UnitX, Vector2.UnitY, -Vector2.UnitY })
                if (Alike(sheet, view, borders, best.By + d * step * pixel) is var a && a > best.Is) best = (best.By + d * step * pixel, a);
        var middle = borders.Aggregate(Vector2.Zero, (s, b) => s + b.P) / borders.Count;
        var centre = borders.MinBy(b => Vector2.DistanceSquared(b.P, middle))!;
        var face = flat.Face[centre.Pixel];
        var place = $"{Name(face)}, {Where_(flat, centre, view)}";
        // It lies here well enough; or it lies nowhere, or as well at two places: which of them nobody can say.
        var stays = here > 0.8f || best.Is - here < 0.15f;
        if (stays && here < 0.35f || !stays && (best.Is < 0.5f || best.By.Length() > Range - 2f * pixel || tries.Any(t => Vector2.Distance(t.By, best.By) > 0.007f && t.Is > best.Is - 0.1f)))
        {
            if (size > 0.012f) _lost.Add($"{place} ({view.Name})");
            return;
        }
        if (stays) best = (default, here);
        // One of its sides has no border there: on the sheet it runs into its neighbour, an iris into the lash. Where it ends
        // that way, and so how far it moved, nobody can see.
        if (best.By.Length() >= _least * 0.6f)
        {
            var way = Vector2.Normalize(best.By);
            float? Side(float sign) => borders.Where(b => Vector2.Dot(b.N, way) * sign > 0.6f).ToList() is { Count: >= 3 } its ? Alike(sheet, view, its, best.By) : null;
            if (Side(1f) is { } ahead && Side(-1f) is { } behind && (MathF.Min(ahead, behind) < 0.35f || MathF.Min(ahead, behind) < MathF.Max(ahead, behind) * 0.45f))
            {
                _merged.Add($"{place} ({view.Name})");
                return;
            }
        }
        var found = new Unlike { Place = place, At = flat.PlaceOf(centre.Pixel), Reach = size * 0.5f, Face = face, View = view.Name, Spot = middle, Kind = "patch" };
        var what = new List<string>();
        if (best.By.Length() >= _least * 0.6f)
        {
            what.Add($"sits {Said(view.Name, -best.By)}");
            (found.Size, found.By) = (best.By.Length(), In3D(view, best.By));
        }
        // Its size: how far opposite sides are from the sheet's.
        var off = Off(sheet, view, borders, best.By, MathF.Min(size * 0.35f, 0.012f));
        foreach (var (b, d) in off) Measured.Add((view.Name, b.P, b.N, d + Vector2.Dot(best.By, b.N)));
        foreach (var (axis, more, less) in new[] { (0, "wide", "narrow"), (1, "high", "flat") })
        {
            float? Mean(bool plus) => off.Where(o => (o.Border.N[axis] > 0f) == plus && MathF.Abs(o.Border.N[axis]) > 0.6f).Select(o => o.D).Order().ToArray() is { Length: >= 3 } d ? d[d.Length / 2] : null;
            if (Mean(true) is not { } one || Mean(false) is not { } other || MathF.Abs(one + other) < _least) continue;
            what.Add(FormattableString.Invariant($"is {Cm(MathF.Abs(one + other))} too {(one + other > 0f ? less : more)}"));
            found.Size = MathF.Max(found.Size, MathF.Abs(one + other));
        }
        if (what.Count == 0) return;
        found.What = string.Join(", ", what);
        // On a face a millimetre is what one on a leg is not.
        found.Weight = found.Size * (IsHead(face) ? 3f : 1.5f);
        All.Add(found);
    }

    private readonly List<string> _lost = [], _merged = [];

    private bool IsHead(int face) => _bones[face] == "head" || _standing.Model.Whole.PropOf(face) is { } prop && prop.Name == "face";

    // How far from here, along its normal, the sheet has each border.
    private static List<(Border Border, float D)> Off(SheetPicture sheet, SheetView view, List<Border> borders, Vector2 by, float range)
    {
        var found = new float?[borders.Count];
        var step = 0.25f / view.Px;
        var most = Math.Clamp((int)(range / step), 4, 200);
        Parallel.For(0, borders.Count, Skin.Quarter, n =>
        {
            var b = borders[n];
            Span<float> alike = stackalloc float[2 * most + 1];
            for (var i = -most; i <= most; i++) alike[i + most] = Alike(sheet, view, b, by + b.N * (i * step));
            var (best, score) = (-1, 0f);
            for (var i = 1; i < alike.Length - 1; i++)
                if (alike[i] >= 0.4f && alike[i] >= alike[i - 1] && alike[i] >= alike[i + 1] && alike[i] * (1f - 0.5f * Math.Abs(i - most) / most) is var s && s > score) (best, score) = (i, s);
            if (best < 0) return;
            // The middle of a flat top.
            var (from, to) = (best, best);
            while (from > 0 && alike[from - 1] >= alike[best] - 0.02f) from--;
            while (to < alike.Length - 1 && alike[to + 1] >= alike[best] - 0.02f) to++;
            found[n] = ((from + to) * 0.5f - most) * step;
        });
        return [.. borders.Zip(found).Where(f => f.Second != null).Select(f => (f.First, f.Second!.Value))];
    }

    // A long border: a hem, a collar, where a sleeve ends. Told in stretches, like the outline.
    private void Edges(SheetPicture sheet, SheetView view, Flat flat, List<Border> borders)
    {
        var off = Off(sheet, view, borders, default, 0.03f);
        foreach (var (b, d) in off) Measured.Add((view.Name, b.P, b.N, d));
        for (var i = 0; i < off.Count;)
        {
            if (MathF.Abs(off[i].D) < _least) { i++; continue; }
            var (from, last) = (i, i);
            for (var k = i + 1; k < off.Count && k - last <= 3; k++)
                if (Vector2.Distance(off[k].Border.P, off[last].Border.P) > 0.02f || _bones[flat.Face[off[k].Border.Pixel]] != _bones[flat.Face[off[from].Border.Pixel]]) break;
                else if (MathF.Abs(off[k].D) >= _least && MathF.Sign(off[k].D) == MathF.Sign(off[from].D)) last = k;
            i = last + 1;
            var its = off[from..(last + 1)].Where(o => MathF.Sign(o.D) == MathF.Sign(off[from].D)).ToArray();
            var long_ = Enumerable.Range(1, Math.Max(its.Length - 1, 0)).Sum(k => k < its.Length ? Vector2.Distance(its[k].Border.P, its[k - 1].Border.P) : 0f);
            if (its.Length < 6 || long_ < 0.012f) continue;
            var middle = its[its.Length / 2];
            var face = flat.Face[middle.Border.Pixel];
            if (!Told(face)) continue;
            var sizes = its.Select(o => MathF.Abs(o.D)).Order().ToArray();
            var size = sizes[sizes.Length / 2];
            var way = its.Aggregate(Vector2.Zero, (s, o) => s + o.Border.N);
            if (way.Length() < its.Length * 0.5f) continue;
            way = Vector2.Normalize(way);
            var by = way * (middle.D > 0f ? size : -size);
            var outer = flat.Near(flat.ToPixel(middle.Border.P + middle.Border.N * 0.003f));
            var other = outer >= 0 && _standing.Faces[flat.Face[outer]].Gradient is var g && g != _standing.Faces[face].Gradient ? $" to {g}" : "";
            All.Add(new Unlike
            {
                Kind = "edge", Place = $"{(_bones[face].Length > 0 ? _bones[face] + ", " : "")}border of {Name(face)}{other}, {Where_(flat, middle.Border, view)}", What = Said(view.Name, -by), Size = size, Weight = size * MathF.Min(1f, long_ / 0.04f),
                At = flat.PlaceOf(middle.Border.Pixel), By = In3D(view, by), Reach = Math.Clamp(long_ * 0.5f, 0.01f, 0.1f), Face = face, View = view.Name, Spot = middle.Border.P,
            });
        }
    }

    // ---- words ----

    public static string Cm(float metres) => metres < 0.0095f ? FormattableString.Invariant($"{metres * 1000:0} mm") : FormattableString.Invariant($"{metres * 100:0.0} cm");

    // How far off and which way, of a shift in a view.
    public static string Said(string view, Vector2 off)
    {
        var words = new List<string>();
        foreach (var (size, way) in new[] { (off.Y, new Vector2(0f, off.Y)), (off.X, new Vector2(off.X, 0f)) }.OrderByDescending(s => MathF.Abs(s.Item1)))
            if (MathF.Abs(size) >= MathF.Max(off.Length() * 0.3f, 0.001f)) words.Add($"{Cm(MathF.Abs(size))} too {(way.X == 0f ? size > 0f ? "high" : "low" : "far " + Way(view, way))}");
        return string.Join(" and ", words);
    }

    private static string Way(string view, Vector2 way) =>
        MathF.Abs(way.Y) > MathF.Abs(way.X) ? way.Y > 0f ? "up" : "down" : (view, way.X > 0f) switch
        {
            ("front", true) or ("back", false) => "to his left", ("front", false) or ("back", true) => "to his right",
            ("left", true) or ("right", false) => "back", _ => "ahead",
        };

    // The side of a body part one sees at the outline.
    private static string Side(SheetView view, Vector2 way) => MathF.Abs(way.X) < 0.6f ? way.Y > 0f ? "top" : "underside" : Way(view.Name, new Vector2(way.X, 0f)) switch { "to his left" => "left", "to his right" => "right", var other => other };

    private string PlaceOf(Point[] points, Vector2? way, SheetView view)
    {
        var bone = points.Where(p => p.Face >= 0).GroupBy(p => p.Bone).MaxBy(g => g.Count())?.Key ?? "";
        var face = points.Where(p => p.Face >= 0 && p.Bone == bone).GroupBy(p => p.Face).MaxBy(g => g.Count())?.Key ?? -1;
        var side = way is not { } w ? "" : Side(view, w) switch
        {
            "left" => bone.StartsWith("left ", StringComparison.Ordinal) ? "outer side" : bone.StartsWith("right ", StringComparison.Ordinal) ? "inner side" : "left side",
            "right" => bone.StartsWith("right ", StringComparison.Ordinal) ? "outer side" : bone.StartsWith("left ", StringComparison.Ordinal) ? "inner side" : "right side",
            "ahead" => "front", "back" => "back", var other => other,
        };
        var up = points.Average(p => p.P.Y);
        return string.Join(", ", new[] { bone, face < 0 ? "" : Name(face), side, FormattableString.Invariant($"{up:0.00} m up") }.Where(t => t.Length > 0));
    }

    // What it is called: its plane, else its colour.
    private string Name(int face) => _standing.Faces[face] is { Plane.Length: > 0 } f ? f.Plane : _standing.Faces[face].Gradient;

    private string Where_(Flat flat, Border b, SheetView view)
    {
        var at = flat.PlaceOf(b.Pixel);
        var side = MathF.Abs(at.X) < 0.008f ? "in the middle" : at.X > 0f ? "on his left" : "on his right";
        return FormattableString.Invariant($"{(view.Name is "left" or "right" ? view.Name + " view" : side)}, {at.Y:0.00} m up");
    }

    private static Vector3 In3D(SheetView view, Vector2 by) => view.Flat.Right * by.X + Vector3.UnitY * by.Y;

    // A face that sits elsewhere as a whole is one thing, not its brows, eyes and mouth each.
    private void Together()
    {
        foreach (var group in All.Where(u => u.Kind == "patch" && u.By.Length() >= _least).GroupBy(u => (u.View, _bones[u.Face])).ToArray())
        {
            var left = group.OrderByDescending(u => u.Size).ToList();
            while (left.Count > 2)
            {
                var first = left[left.Count / 2];
                var its = left.Where(u => Vector3.Dot(Vector3.Normalize(u.By), Vector3.Normalize(first.By)) > 0.8f && u.By.Length() / first.By.Length() is > 0.5f and < 2f).ToArray();
                left.RemoveAll(u => u == first || its.Contains(u));
                if (its.Length < 3) continue;
                var by = its.Aggregate(Vector3.Zero, (s, u) => s + u.By) / its.Length;
                var at = its.Aggregate(Vector3.Zero, (s, u) => s + u.At) / its.Length;
                var spot = its.Aggregate(Vector2.Zero, (s, u) => s + u.Spot) / its.Length;
                var flat = new Vector2(Vector3.Dot(by, global::MeshConvert.Concept.ConceptFigure.Camera(group.Key.View).Right), by.Y);
                All.RemoveAll(its.Contains);
                All.Add(new Unlike
                {
                    Kind = "patches", Place = FormattableString.Invariant($"{group.Key.Item2}, {its.Length} patches of colour together ({string.Join(", ", its.Select(u => Name(u.Face)).Distinct())}), {at.Y:0.00} m up"),
                    What = $"sit {Said(group.Key.View, -flat)}", Size = by.Length(), Weight = its.Max(u => u.Weight) * 1.2f, At = at, By = by,
                    Reach = its.Max(u => Vector3.Distance(u.At, at) + u.Reach), Face = first.Face, View = group.Key.View, Spot = spot,
                });
            }
        }
    }

    // One thing seen in two views, or on both sides of the body, is one line.
    private void Merge()
    {
        var kept = new List<Unlike>();
        Together();
        foreach (var u in All.OrderByDescending(u => u.Weight))
        {
            u.Seen.Add(FormattableString.Invariant($"{u.View} {u.Size * 100:0.0}"));
            var same = kept.Find(k => k.View != u.View && !k.Seen.Exists(s => s.StartsWith(u.View, StringComparison.Ordinal)) && k.Kind == u.Kind && Name(k.Face) == Name(u.Face) && _bones[k.Face] == _bones[u.Face] && Vector3.Distance(k.At, u.At) < MathF.Max(k.Reach, 0.03f) + 0.05f && Vector3.Dot(k.By, u.By) >= 0f);
            if (same != null) { same.Seen.AddRange(u.Seen); continue; }
            var twin = kept.Find(k => k.View == u.View && !k.Both && MathF.Abs(k.Size - u.Size) < k.Size * 0.4f && Mirrored(k.Kind, u.Kind) && Vector3.Distance(k.At * new Vector3(-1f, 1f, 1f), u.At) < 0.04f && MathF.Abs(u.At.X) > 0.01f && Vector3.Distance(k.By * new Vector3(-1f, 1f, 1f), u.By) < k.Size * 0.7f);
            if (twin != null) { twin.Both = true; continue; }
            kept.Add(u);
        }
        All.Clear();
        All.AddRange(kept);
        if (_merged.Count > 0) Words.Add($"they run into their neighbours on the sheet, so nothing is told of their place: {string.Join("; ", _merged.Distinct().Take(6))}");
        Lost = [.. _lost.Distinct()];
        if (_lost.Count > 0) Words.Add($"not found on the sheet, so not told of: {string.Join("; ", _lost.Distinct().Take(6))}{(_lost.Count > 6 ? $" and {_lost.Count - 6} more" : "")}");

        static bool Mirrored(string a, string b) => a.Replace("left", "x").Replace("right", "left").Replace("x", "right") == b;
    }

    // ---- what to do ----

    // The step that would put it right, for the mesh it is on.
    public string? Step(Unlike u)
    {
        if (u.By.Length() < 1e-4f) return null;
        var (at, by) = (_standing.InFile(u.At), _standing.WayInFile(u.By));
        var whole = _standing.Model.Whole;
        var mesh = _standing.Model.Name;
        if (whole.PropOf(u.Face) is { } prop && Array.IndexOf(whole.Props, prop) is >= 0 and var n && Matrix4x4.Invert(whole.PlaceOf(n), out var into))
            (at, by, mesh) = (Vector3.Transform(at, into), Vector3.TransformNormal(by, into), Path.GetFileNameWithoutExtension(prop.File));
        string N(float v) => (MathF.Round(v, 4) + 0f).ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
        var reach = MathF.Max(u.Reach, 0.008f);
        return $"edit {mesh} do=\"move points near:{N(at.X)},{N(at.Y)},{N(at.Z)},{N(reach)} by={N(by.X)},{N(by.Y)},{N(by.Z)}{(u.Kind is "patch" or "patches" or "moved" ? "" : $" soft={N(reach)}")}{(u.Both ? " both=on" : "")}\"";
    }
}
