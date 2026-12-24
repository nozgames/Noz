//
//  What the fit reads off a standing biped's shape, from cuts of the mesh:
//
//    - horizontal slices from the ground to the top;
//    - the legs: from the ground up, the contour on each side of the middle, followed while the
//      two stay apart; the symmetry plane midway between them;
//    - the crotch: the lowest height where the middle plane is inside the body;
//    - the torso's contour at a height (the widest one over the middle plane) and its depth there;
//    - the narrowest torso contour between two heights (the neck);
//    - where an arm, followed along its own line toward the body, stops being an arm (the cut
//      across it merges with the torso's): the armpit station the shoulder joint is placed from.
//
//  The same reads on a template's reference mesh give the template's numbers (RigTemplate
//  measures), so a joint is placed on the character where it sits on the template relative to
//  the same landmarks.
//

using System.Numerics;

namespace MeshConvert.AutoRig;

public sealed class BodyScan
{
    public const int Slices = 240;
    public const int Left = 0, Right = 1;

    public readonly RigMesh Mesh;
    public readonly float Y0, H;
    public readonly float[] Ys = new float[Slices];
    public readonly List<Contour>[] S = new List<Contour>[Slices];
    public float Cx;
    public readonly Dictionary<int, Contour>[] Legs = [new(), new()];      // slice index -> the leg's contour
    public float LegTop;
    public float Crotch;
    public float Top;                                                      // the head's top over the middle plane

    public static float Sign(int side) => side == Left ? 1f : -1f;

    public BodyScan(RigMesh mesh)
    {
        Mesh = mesh;
        Y0 = mesh.Min.Y;
        H = mesh.H;
        for (var i = 0; i < Slices; i++)
        {
            Ys[i] = Y0 + H * (i + 0.5f) / Slices;
            S[i] = mesh.SliceY(Ys[i]);
        }
        Cx = (mesh.Min.X + mesh.Max.X) * 0.5f;
        FindLegs();
        // The symmetry plane: midway between the legs' lower parts (props and one-sided detail
        // pull the bounds' middle).
        var lower = LegTop - Y0;
        double sum = 0;
        var count = 0;
        foreach (var side in new[] { Left, Right })
        {
            var xs = Legs[side].Where(kv => Ys[kv.Key] - Y0 < 0.3f * lower).Select(kv => kv.Value.Centre.X).ToList();
            if (xs.Count == 0) continue;
            sum += xs.Average();
            count++;
        }
        if (count == 2)
        {
            var cx = (float)(sum / 2);
            if (MathF.Abs(cx - Cx) > 1e-4f)
            {
                Cx = cx;
                FindLegs();
            }
        }
        Crotch = FindCrotch();
        foreach (var side in new[] { Left, Right })
            foreach (var key in Legs[side].Keys.Where(k => Ys[k] >= Crotch - 0.02f * H).ToList())
                Legs[side].Remove(key);
        Top = Y0;
        foreach (var p in mesh.P)
            if (MathF.Abs(p.X - Cx) < 0.04f * H) Top = MathF.Max(Top, p.Y);
    }

    private void FindLegs()
    {
        Legs[Left].Clear();
        Legs[Right].Clear();
        Vector3?[] previous = [null, null];
        for (var i = 0; i < Slices; i++)
        {
            if (Ys[i] - Y0 > 0.6f * H) break;
            var sides = new[] { S[i].Where(c => c.Min.X > Cx).ToList(), S[i].Where(c => c.Max.X < Cx).ToList() };
            if (sides[Left].Count == 0 || sides[Right].Count == 0)
            {
                if (i > 3 && Legs[Left].Count > 0) break;
                continue;
            }
            foreach (var side in new[] { Left, Right })
            {
                Contour c;
                if (previous[side] is not { } prev) c = sides[side].MaxBy(x => x.Perimeter)!;
                else
                {
                    c = sides[side].MinBy(x => Flat(x.Centre - prev).Length())!;
                    if (Flat(c.Centre - prev).Length() > 0.12f * H) continue;
                }
                Legs[side][i] = c;
                previous[side] = c.Centre;
            }
        }
        if (Legs[Left].Count == 0 || Legs[Right].Count == 0)
            throw new InvalidDataException("no two legs found standing apart on the ground: the mesh must be a biped standing on y = 0, facing +Z (or -Z)");
        LegTop = MathF.Min(Ys[Legs[Left].Keys.Max()], Ys[Legs[Right].Keys.Max()]);
    }

    private static Vector3 Flat(Vector3 v) => new(v.X, 0, v.Z);

    // The lowest height where the middle plane is solidly inside the body, at a few depths around
    // the legs (a skirt or a tunic over the legs is not the body).
    private float FindCrotch()
    {
        var low = Legs[Left].Concat(Legs[Right]).Where(kv => Ys[kv.Key] - Y0 < 0.3f * (LegTop - Y0)).Select(kv => kv.Value).ToList();
        if (low.Count == 0) return LegTop;
        var zc = low.Average(c => c.Centre.Z);
        var zspan = low.Average(c => c.Extent.Z);
        var found = new List<float>();
        var step = H / 400f;
        foreach (var dz in new[] { -0.25f, 0f, 0.25f })
        {
            var run = 0;
            for (var y = Y0 + 0.12f * H; y < Y0 + 0.8f * H; y += step)
            {
                run = Mesh.Inside(new Vector3(Cx, y, zc + dz * zspan)) ? run + 1 : 0;
                if (run < 6) continue;
                found.Add(y - 5 * step);
                break;
            }
        }
        if (found.Count == 0) return LegTop;
        found.Sort();
        return found[found.Count / 2];
    }

    public int Index(float y) => Math.Clamp((int)MathF.Floor((y - Y0) / H * Slices), 0, Slices - 1);

    // A leg's centre at a height: along its contours' centres, above them the line of its top quarter.
    public Vector3 LegCentre(int side, float y)
    {
        var points = Legs[side].OrderBy(kv => kv.Key).Select(kv => (Y: Ys[kv.Key], C: kv.Value.Centre)).ToList();
        if (y <= points[0].Y) return new Vector3(points[0].C.X, y, points[0].C.Z);
        for (var k = 0; k + 1 < points.Count; k++)
            if (y <= points[k + 1].Y)
            {
                var t = (y - points[k].Y) / MathF.Max(1e-9f, points[k + 1].Y - points[k].Y);
                var c = Vector3.Lerp(points[k].C, points[k + 1].C, t);
                return new Vector3(c.X, y, c.Z);
            }
        var n = Math.Max(3, points.Count / 4);
        var top = points.Skip(points.Count - n).ToList();
        var (ax, bx) = Line(top.Select(p => (double)p.Y).ToList(), top.Select(p => (double)p.C.X).ToList());
        var (az, bz) = Line(top.Select(p => (double)p.Y).ToList(), top.Select(p => (double)p.C.Z).ToList());
        return new Vector3((float)(ax * y + bx), y, (float)(az * y + bz));
    }

    public Contour? LegContour(int side, float y)
    {
        var i = Index(y);
        for (var d = 0; d < 6; d++)
        {
            if (Legs[side].TryGetValue(i - d, out var c)) return c;
            if (Legs[side].TryGetValue(i + d, out c)) return c;
        }
        return null;
    }

    private static (double A, double B) Line(List<double> x, List<double> y)
    {
        double mx = x.Average(), my = y.Average(), sxx = 0, sxy = 0;
        for (var i = 0; i < x.Count; i++) { sxx += (x[i] - mx) * (x[i] - mx); sxy += (x[i] - mx) * (y[i] - my); }
        var a = sxx > 1e-12 ? sxy / sxx : 0;
        return (a, my - a * mx);
    }

    // The widest contour over the middle plane at a slice.
    public Contour? Torso(int slice)
    {
        Contour? best = null;
        foreach (var c in S[slice])
            if (c.Min.X <= Cx && Cx <= c.Max.X && (best == null || c.Extent.X > best.Extent.X)) best = c;
        return best;
    }

    // The torso's back and front (z) near the middle plane at a height.
    public (float Back, float Front)? Depth(float y)
    {
        var torso = Torso(Index(y));
        if (torso == null) return null;
        float lo = float.MaxValue, hi = float.MinValue;
        var any = 0;
        foreach (var p in torso.Points)
        {
            if (MathF.Abs(p.X - Cx) > 0.06f * H) continue;
            lo = MathF.Min(lo, p.Z);
            hi = MathF.Max(hi, p.Z);
            any++;
        }
        if (any < 2) { lo = torso.Min.Z; hi = torso.Max.Z; }
        return (lo, hi);
    }

    // The height between two where the torso's contour is narrowest.
    public float Narrowest(float from, float to)
    {
        var best = (Width: float.MaxValue, Y: (from + to) * 0.5f);
        for (var i = Index(from); i <= Index(to); i++)
        {
            if (Ys[i] < from || Ys[i] > to) continue;
            var torso = Torso(i);
            if (torso != null && torso.Extent.X < best.Width) best = (torso.Extent.X, Ys[i]);
        }
        return best.Y;
    }

    // Following an arm's line toward the body (direction `inward`, unit) from `start`: the cut
    // across the line at each step, until its contour is no longer the arm's (twice as long
    // around, over the middle plane, or away from the line). Returns how far from start that is
    // and the arm's radius (from the cuts before it).
    public (float Station, float Radius) ArmMerge(Vector3 start, Vector3 inward, float reach) => ArmMerge(start, inward, reach, out _);

    // `last`: the arm's own contour at the last cut before it merged (null: none was the arm's).
    public (float Station, float Radius) ArmMerge(Vector3 start, Vector3 inward, float reach, out Contour? last)
    {
        var step = 0.004f * H;
        var perimeters = new List<float>();
        var reference = 0f;
        last = null;
        for (var t = 0f; t < reach; t += step)
        {
            var at = start + inward * t;
            var contours = Mesh.Slice(inward, Vector3.Dot(at, inward));
            Contour? nearest = null;
            var nearestD = float.MaxValue;
            foreach (var c in contours)
            {
                var d = (c.Centroid - at).Length();
                if (d < nearestD) { nearestD = d; nearest = c; }
            }
            if (perimeters.Count >= 4) reference = Median(perimeters);
            var radius = reference / (2 * MathF.PI);
            var merged = nearest == null
                         || (perimeters.Count >= 4 && (nearest.Perimeter > 1.6f * reference || nearestD > 1.2f * radius))
                         || (nearest.Min.X < Cx && Cx < nearest.Max.X);
            if (merged)
            {
                if (perimeters.Count < 4) reference = perimeters.Count > 0 ? Median(perimeters) : 0.3f * H;
                return (t, reference / (2 * MathF.PI));
            }
            last = nearest;
            perimeters.Add(nearest!.Perimeter);
            if (perimeters.Count > 12) perimeters.RemoveAt(0);
        }
        return (reach, (perimeters.Count > 0 ? Median(perimeters) : 0.3f * H) / (2 * MathF.PI));
    }

    // The shoulder's landmarks from the upper arm's line (a point on it and its direction toward
    // the body), read the same way on an A-pose and a T-pose: the armpit is the point of the
    // arm's last own contour that faces the torso (lowest and nearest the middle plane, within
    // the cut), the top is where a line straight up from just inside it leaves the surface.
    public ShoulderShape Shoulder(Vector3 start, Vector3 inward)
    {
        var shape = new ShoulderShape { Start = start, Down = -inward };
        var (station, radius) = ArmMerge(start, inward, 0.5f * H, out var ring);
        shape.Station = station;
        shape.Radius = radius;
        shape.Droop = MathF.Atan2(inward.Y, MathF.Sqrt(inward.X * inward.X + inward.Z * inward.Z)) * 180 / MathF.PI;
        if (ring == null) return shape;
        var side = start.X >= Cx ? 1f : -1f;
        var facing = new Vector3(-side, -1, 0);
        facing -= inward * Vector3.Dot(facing, inward);
        if (facing.Length() < 1e-4f) return shape;
        facing = Vector3.Normalize(facing);
        var pit = ring.Segments[0].A;
        foreach (var (a, _) in ring.Segments)
            if (Vector3.Dot(a, facing) > Vector3.Dot(pit, facing)) pit = a;
        shape.Pit = pit;
        shape.Ring = ring.Centroid;
        var from = shape.Seed = pit + (ring.Centroid - pit) * 0.2f;
        var (t, tri) = Mesh.CastHit(from, Vector3.UnitY, H);
        if (tri < 0 || from.Y + t - pit.Y < 0.5f * radius) return shape;
        shape.Top = from.Y + t;
        shape.Found = true;
        return shape;
    }

    public static float Median(IEnumerable<float> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        return sorted.Count == 0 ? 0 : sorted[sorted.Count / 2];
    }

    // The height of a leg's narrowest section in its lower half, above the foot: just over the
    // ankle. 0 when the leg has no section there.
    public float AnkleNarrow(int side)
    {
        var best = (Perimeter: float.MaxValue, Y: 0f);
        var limit = Y0 + 0.5f * (Crotch - Y0);
        foreach (var (slice, c) in Legs[side])
        {
            var y = Ys[slice];
            if (y > limit || y - Y0 < 0.03f * H) continue;
            if (c.Perimeter < best.Perimeter) best = (c.Perimeter, y);
        }
        return best.Y;
    }

    // A foot's heel and toe along z, from the vertices on its side below `below`.
    public (float Heel, float Toe, List<Vector3> Points) Foot(int side, float below)
    {
        var points = new List<Vector3>();
        foreach (var p in Mesh.P)
            if (p.Y < below && (p.X - Cx) * Sign(side) > 0) points.Add(p);
        if (points.Count == 0) return (0, 0, points);
        return (points.Min(p => p.Z), points.Max(p => p.Z), points);
    }
}
