//
//  A bitmap to smooth closed outlines of Bezier curves and corners. The method is that of the paper
//  "Potrace: a polygon-based tracing algorithm", Peter Selinger, 2003; section numbers in the comments
//  are the paper's. What the paper leaves open is decided here, for clean icons, with the reason beside
//  it. Coordinates are mask pixels, y down.
//

namespace MeshConvert.Icon;

public readonly record struct Pt(double X, double Y)
{
    public static Pt operator +(Pt a, Pt b) => new(a.X + b.X, a.Y + b.Y);
    public static Pt operator -(Pt a, Pt b) => new(a.X - b.X, a.Y - b.Y);
    public static Pt operator *(Pt a, double s) => new(a.X * s, a.Y * s);
}

// A cubic to End. A corner is two straight lines instead, to the point that both C1 and C2 are, and on to End.
public sealed class TraceSegment { public bool Corner; public Pt C1, C2, End; }

// Every curve runs the same way round, a hole's too.
public sealed class TraceCurve { public Pt Start; public List<TraceSegment> Segments = []; public bool Hole; }

public static class OutlineTracer
{
    // One closed path along pixel edges (section 2.1.1). Point i is (X[i], Y[i]); there is no repeated last point.
    struct EdgePath
    {
        public int[] X, Y;
        public int Count;
        public long Area;
        public bool Hole;
    }

    // The smoothed polygon (section 2.3.3). Side i runs from Vertex[i] to Vertex[i + 1] and Middle[i] halves it.
    struct Smooth
    {
        public int Count;
        public Pt[] Vertex, Middle;
        public double[] Alpha;      // as drawn: 0.55 to 1
        public bool[] Corner;
        public double[] Turn;       // signed change of direction at the vertex, in radians
    }

    // One curve that may replace a run of curves (section 2.4).
    struct Join
    {
        public bool Fits;
        public Pt C1, C2;
        public double Penalty;
    }

    const int CrossingReach = 3;                        // half the square looked at where ink touches ink by a corner
    const double MinAlpha = 0.55;                       // section 2.3.3
    const double MaxJoinTurn = 179 * Math.PI / 180;     // section 2.4

    // mask: row-major, row 0 at the top, true = ink. Outlines around fewer than minArea pixels are left out.
    public static List<TraceCurve> Trace(bool[] mask, int width, int height, int minArea, double alphaMax = 1.0, double tolerance = 0.2)
    {
        var curves = new List<TraceCurve>();
        foreach (var path in FindPaths(mask, width, height, minArea))
        {
            var sums = SumPath(path);
            var polygon = BestPolygon(path, sums, SegmentReach(path));
            var curve = JoinCurves(SmoothPolygon(PlaceVertices(path, sums, polygon), alphaMax), tolerance);
            curve.Hole = path.Hole;
            curves.Add(curve);
        }
        return curves;
    }

    // ---- Section 2.1: paths ----

    // Takes the first ink pixel in reading order, follows its outline, inverts what the outline encloses, and goes on
    // until no ink is left. Everything above and left of that pixel is white, so it is always on an outer outline.
    static List<EdgePath> FindPaths(bool[] mask, int width, int height, int minArea)
    {
        var paths = new List<EdgePath>();
        var ink = (bool[])mask.Clone();
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                if (!ink[y * width + x]) continue;
                var path = FollowEdge(mask, ink, width, height, x, y);
                path.Hole = !mask[y * width + x];
                InvertInside(ink, width, path);
                if (path.Area >= minArea) paths.Add(path);
            }
        return paths;
    }

    static bool Ink(bool[] ink, int width, int height, int x, int y) =>
        (uint)x < (uint)width && (uint)y < (uint)height && ink[y * width + x];

    // Walks from the top left corner of a pixel, down first: that edge has ink on its left hand and white on its right.
    // ink is the mask with the outlines found so far inverted.
    static EdgePath FollowEdge(bool[] mask, bool[] ink, int width, int height, int startX, int startY)
    {
        var xs = new List<int>();
        var ys = new List<int>();
        int x = startX, y = startY, dx = 0, dy = 1;
        long area = 0;
        do
        {
            xs.Add(x);
            ys.Add(y);
            x += dx;
            y += dy;
            area -= x * dy;     // section 2.1.3

            // The two pixels ahead. (dy, -dx) is the left hand when y points down.
            int leftX = x + (dx + dy - 1) / 2, leftY = y + (dy - dx - 1) / 2;
            int rightX = x + (dx - dy - 1) / 2, rightY = y + (dy + dx - 1) / 2;
            var left = Ink(ink, width, height, leftX, leftY);
            var right = Ink(ink, width, height, rightX, rightY);
            if (left && !right) continue;
            // Four pixels like a chess board: a right turn joins the pixel ahead on the right to the one behind on the left.
            var turnRight = left || right && mask[rightY * width + rightX] == JoinsInk(mask, width, height, x, y);
            (dx, dy) = turnRight ? (-dy, dx) : (dy, -dx);
        } while (x != startX || y != startY);
        return new EdgePath { X = xs.ToArray(), Y = ys.ToArray(), Count = xs.Count, Area = Math.Abs(area) };
    }

    // Section 2.1.2, "minority": whether ink, not white, holds together at a point where both touch by their corners.
    // The colour there is less of around the point is the thin line. It is counted on the mask itself, so that an
    // outline and the hole beside it agree, and in one square, wide enough to tell a line of two pixels from its
    // ground. Of as much ink as white the ink holds: a broken stroke is worse in an icon than a closed gap.
    static bool JoinsInk(bool[] mask, int width, int height, int x, int y)
    {
        var count = 0;
        for (var v = y - CrossingReach; v < y + CrossingReach; v++)
            for (var u = x - CrossingReach; u < x + CrossingReach; u++)
                if (Ink(mask, width, height, u, v)) count++;
        return count <= 2 * CrossingReach * CrossingReach;
    }

    // Every upright step of the path flips the pixels from itself to the path's right end: what is inside flips an odd
    // number of times.
    static void InvertInside(bool[] ink, int width, in EdgePath path)
    {
        var rightEnd = 0;
        foreach (var x in path.X) rightEnd = Math.Max(rightEnd, x);
        for (var i = 0; i < path.Count; i++)
        {
            var next = (i + 1) % path.Count;
            if (path.Y[i] == path.Y[next]) continue;
            var row = Math.Min(path.Y[i], path.Y[next]) * width;
            for (var k = row + path.X[i]; k < row + rightEnd; k++) ink[k] = !ink[k];
        }
    }

    // ---- Section 2.2: the best polygon ----

    // For every point i: the furthest j with a possible segment from i to j (section 2.2.2). Indices run on past Count.
    static int[] SegmentReach(in EdgePath path)
    {
        var n = path.Count;
        // straight[i]: the furthest k for which the subpath from i to k is straight (section 2.2.1). A subpath is only
        // straight if the one from i + 1 is, so that one's end is a limit for i. The second round brings the limits
        // of the first points to the last ones.
        var straight = new int[n];
        for (var i = n - 1; i >= 0; i--) straight[i] = StraightEnd(path, i, i == n - 1 ? i + n - 1 : Math.Min(straight[i + 1], i + n - 1));
        for (var i = n - 1; i >= 0; i--) straight[i] = Math.Min(straight[i], i == n - 1 ? straight[0] + n : straight[i + 1]);

        // A possible segment stays straight with one more point at both ends.
        var reach = new int[n];
        for (var i = 0; i < n; i++) reach[i] = (i > 0 ? straight[i - 1] : straight[n - 1] - n) - 1;
        return reach;
    }

    // Walks on from point i while the points stay in a cone from it. The line from point i to a later point k has to
    // pass each point j between them within max-distance 1, so every j narrows the cone to its square of radius 1.
    // The line ends at both points, so the path may not come back from j either: not at all along the line's longer
    // way, and by that 1 across it, which a speck on an edge does. Else a line would run around the end of a thin stroke.
    static int StraightEnd(in EdgePath path, int i, int limit)
    {
        var n = path.Count;
        var origin = (X: path.X[i], Y: path.Y[i]);
        (long X, long Y) low = default, high = default, last = default, least = default, most = default;
        bool cone = false, up = false, down = false, left = false, right = false;
        for (var k = i + 1; k <= limit; k++)
        {
            (long X, long Y) p = (path.X[k % n] - origin.X, path.Y[k % n] - origin.Y);
            left |= p.X < last.X;
            right |= p.X > last.X;
            up |= p.Y < last.Y;
            down |= p.Y > last.Y;
            last = p;
            if (left && right && up && down) return k - 1;
            least = (Math.Min(least.X, p.X), Math.Min(least.Y, p.Y));
            most = (Math.Max(most.X, p.X), Math.Max(most.Y, p.Y));
            int backX = Math.Abs(p.X) > Math.Abs(p.Y) ? 0 : 1, backY = Math.Abs(p.Y) > Math.Abs(p.X) ? 0 : 1;
            if (most.X > Math.Max(0, p.X) + backX || least.X < Math.Min(0, p.X) - backX) return k - 1;
            if (most.Y > Math.Max(0, p.Y) + backY || least.Y < Math.Min(0, p.Y) - backY) return k - 1;
            if (cone && (Cross(low, p) < 0 || Cross(p, high) < 0)) return k - 1;
            if (Math.Abs(p.X) <= 1 && Math.Abs(p.Y) <= 1) continue;     // the square holds point i: every line passes

            // The square as seen from point i lies between the outermost of its corners.
            (long X, long Y) from = p, to = p;
            for (var c = 0; c < 4; c++)
            {
                (long X, long Y) corner = (p.X + ((c & 1) == 0 ? -1 : 1), p.Y + ((c & 2) == 0 ? -1 : 1));
                if (Cross(from, corner) < 0) from = corner;
                if (Cross(to, corner) > 0) to = corner;
            }
            if (!cone || Cross(low, from) > 0) low = from;
            if (!cone || Cross(high, to) < 0) high = to;
            cone = true;
        }
        return limit;
    }

    static long Cross((long X, long Y) a, (long X, long Y) b) => a.X * b.Y - a.Y * b.X;

    // Running sums over the path taken twice, for the averages of sections 2.2.3 and 2.3.1. Entry i sums the points
    // before i, measured from point 0, which keeps the numbers small.
    struct Sums { public long[] X, Y, XX, XY, YY; }

    static Sums SumPath(in EdgePath path)
    {
        var n = path.Count;
        var s = new Sums { X = new long[2 * n + 1], Y = new long[2 * n + 1], XX = new long[2 * n + 1], XY = new long[2 * n + 1], YY = new long[2 * n + 1] };
        for (var i = 0; i < 2 * n; i++)
        {
            long x = path.X[i % n] - path.X[0], y = path.Y[i % n] - path.Y[0];
            s.X[i + 1] = s.X[i] + x;
            s.Y[i + 1] = s.Y[i] + y;
            s.XX[i + 1] = s.XX[i] + x * x;
            s.XY[i + 1] = s.XY[i] + x * y;
            s.YY[i + 1] = s.YY[i] + y * y;
        }
        return s;
    }

    // Section 2.2.3: the segment's length times the root mean square distance of the path's points from it.
    static double SegmentPenalty(in EdgePath path, in Sums s, int i, int j)
    {
        int n = path.Count, a0 = i % n, b0 = j % n;
        long xi = path.X[a0] - path.X[0], yi = path.Y[a0] - path.Y[0], xj = path.X[b0] - path.X[0], yj = path.Y[b0] - path.Y[0];
        double dx = xj - xi, dy = yj - yi, mx = (xi + xj) * 0.5, my = (yi + yj) * 0.5, count = j + 1 - i;
        double ex = s.X[j + 1] - s.X[i], ey = s.Y[j + 1] - s.Y[i];
        var a = (s.XX[j + 1] - s.XX[i] - 2 * mx * ex) / count + mx * mx;
        var b = (s.XY[j + 1] - s.XY[i] - mx * ey - my * ex) / count + mx * my;
        var c = (s.YY[j + 1] - s.YY[i] - 2 * my * ey) / count + my * my;
        return Math.Sqrt(Math.Max(0, c * dx * dx - 2 * b * dx * dy + a * dy * dy));
    }

    // Section 2.2.4: fewest segments, then least penalty, over every closed polygon. Reaches only grow along the path,
    // so a segment that passes point s ends at reach[s] at the latest: every polygon has a vertex between the two. The
    // point with the shortest reach leaves the fewest to try, on most icons the few around a corner.
    static int[] BestPolygon(in EdgePath path, in Sums sums, int[] reach)
    {
        var n = path.Count;
        var tight = 0;
        for (var i = 1; i < n; i++)
            if (reach[i] - i < reach[tight] - tight) tight = i;

        int[] best = [];
        var bestCost = double.MaxValue;
        var count = new int[n + 1];
        var cost = new double[n + 1];
        var from = new int[n + 1];
        for (var start = tight + 1; start <= reach[tight]; start++)
        {
            // Node j is the point start + j, and node n the start again.
            int origin = start % n, first = 0;
            for (var j = 1; j <= n; j++)
            {
                while (Reach(first) < j) first++;
                // The count never falls along the path, so the predecessors to compare are those with the first one's.
                count[j] = count[first] + 1;
                cost[j] = double.MaxValue;
                for (var i = first; i < j && count[i] == count[first]; i++)
                {
                    var c = cost[i] + SegmentPenalty(path, sums, origin + i, origin + j);
                    if (c >= cost[j]) continue;
                    cost[j] = c;
                    from[j] = i;
                }
            }
            if (best.Length > 0 && (count[n] > best.Length || count[n] == best.Length && cost[n] >= bestCost)) continue;
            best = new int[count[n]];
            bestCost = cost[n];
            for (int k = best.Length - 1, j = n; k >= 0; k--)
            {
                j = from[j];
                best[k] = (origin + j) % n;
            }

            int Reach(int i) => origin + i < n ? reach[origin + i] - origin : reach[origin + i - n] + n - origin;
        }
        return best;
    }

    // ---- Section 2.3.1: vertices ----

    // Nx * x + Ny * y = D with a unit normal, measured from a point (ox, oy).
    struct Line { public double Nx, Ny, D; }

    // The line that fits the points i to j best. Where they spread the same in every direction and no line is better
    // than another, the one along the segment from i to j.
    static Line FitLine(in EdgePath path, in Sums s, int i, int j, int ox, int oy)
    {
        double count = j + 1 - i;
        double ex = (s.X[j + 1] - s.X[i]) / count, ey = (s.Y[j + 1] - s.Y[i]) / count;
        var a = (s.XX[j + 1] - s.XX[i]) / count - ex * ex;
        var b = (s.XY[j + 1] - s.XY[i]) / count - ex * ey;
        var c = (s.YY[j + 1] - s.YY[i]) / count - ey * ey;
        // The main axis of the matrix (a b; b c) is at half the angle of (a - c, 2b).
        var angle = Math.Abs(b) + Math.Abs(a - c) > 1e-9
            ? 0.5 * Math.Atan2(2 * b, a - c)
            : Math.Atan2(path.Y[j % path.Count] - path.Y[i % path.Count], path.X[j % path.Count] - path.X[i % path.Count]);
        var (sin, cos) = Math.SinCos(angle);
        return new Line { Nx = -sin, Ny = cos, D = cos * (ey + path.Y[0] - oy) - sin * (ex + path.X[0] - ox) };
    }

    static Pt[] PlaceVertices(in EdgePath path, in Sums sums, int[] polygon)
    {
        var m = polygon.Length;
        var vertices = new Pt[m];
        for (var k = 0; k < m; k++)
        {
            int at = polygon[k], prev = polygon[(k + m - 1) % m], next = polygon[(k + 1) % m];
            int ox = path.X[at], oy = path.Y[at];
            var before = FitLine(path, sums, prev, prev < at ? at : at + path.Count, ox, oy);
            var after = FitLine(path, sums, at, at < next ? next : next + path.Count, ox, oy);
            vertices[k] = new Pt(ox, oy) + NearestToLines(before, after);
        }
        return vertices;
    }

    // The point of the unit square around the origin with the least sum of squared distances to two lines. A very weak
    // pull to the origin is part of the sum: of the many points that are as good between parallel lines it picks the
    // nearest, and it moves the crossing of others by nothing that counts.
    static Pt NearestToLines(in Line p, in Line q)
    {
        const double pull = 1e-9;
        double xx = p.Nx * p.Nx + q.Nx * q.Nx + pull, xy = p.Nx * p.Ny + q.Nx * q.Ny, yy = p.Ny * p.Ny + q.Ny * q.Ny + pull;
        double xd = p.Nx * p.D + q.Nx * q.D, yd = p.Ny * p.D + q.Ny * q.D;
        var det = xx * yy - xy * xy;
        var best = new Pt((xd * yy - yd * xy) / det, (yd * xx - xd * xy) / det);
        if (Math.Abs(best.X) <= 0.5 && Math.Abs(best.Y) <= 0.5) return best;

        // The sum is convex, so its least value in the square is on a side. On a side it is a parabola: clamp its low point.
        var least = double.MaxValue;
        for (var side = 0; side < 4; side++)
        {
            var s = (side & 1) == 0 ? -0.5 : 0.5;
            var at = side < 2
                ? new Pt(Math.Clamp((xd - xy * s) / xx, -0.5, 0.5), s)
                : new Pt(s, Math.Clamp((yd - xy * s) / yy, -0.5, 0.5));
            var sum = xx * at.X * at.X + 2 * xy * at.X * at.Y + yy * at.Y * at.Y - 2 * (xd * at.X + yd * at.Y);
            if (sum >= least) continue;
            least = sum;
            best = at;
        }
        return best;
    }

    // ---- Section 2.3.3: corners and curves ----

    static double Cross(Pt a, Pt b) => a.X * b.Y - a.Y * b.X;
    static double Dot(Pt a, Pt b) => a.X * b.X + a.Y * b.Y;

    static Smooth SmoothPolygon(Pt[] vertex, double alphaMax)
    {
        var m = vertex.Length;
        var s = new Smooth { Count = m, Vertex = vertex, Middle = new Pt[m], Alpha = new double[m], Corner = new bool[m], Turn = new double[m] };
        for (var i = 0; i < m; i++) s.Middle[i] = (vertex[i] + vertex[(i + 1) % m]) * 0.5;
        for (var i = 0; i < m; i++)
        {
            var from = s.Middle[(i + m - 1) % m];
            Pt chord = s.Middle[i] - from, before = vertex[i] - from, after = s.Middle[i] - vertex[i];
            // The vertex's height over the chord, and how far the unit square around it reaches down to the chord, both
            // times the chord's length. The line Li is at the rest of the height. A square that reaches the chord
            // leaves none: as flat as can be.
            var height = Math.Abs(Cross(chord, before));
            var rest = height - 0.5 * (Math.Abs(chord.X) + Math.Abs(chord.Y));
            var alpha = rest > 0 ? rest / height * 4 / 3 : 0;
            // A turn of more than a right angle is a tip. Where a stroke is thin its height says flat, and the curve would
            // cut off half of both sides.
            if (Dot(before, after) < 0) alpha = Math.Max(alpha, 1);
            s.Corner[i] = alpha >= alphaMax;
            s.Alpha[i] = Math.Clamp(alpha, MinAlpha, 1);
            s.Turn[i] = Math.Atan2(Cross(before, after), Dot(before, after));
        }
        return s;
    }

    // ---- Section 2.4: joining curves ----

    // Fewest segments, then least penalty. Node i is the middle of side i, and the step from node i to node j replaces
    // the curves at the vertices i + 1 to j. The closed curve is cut open at a node that no join passes. Where joins
    // pass every node, as around a disc, every cut is tried, so that where the outline began leaves no mark.
    static TraceCurve JoinCurves(in Smooth s, double tolerance)
    {
        var m = s.Count;
        var joins = new List<Join>[m];      // [i][k]: from node i to node i + 2 + k
        var passed = new bool[m];
        for (var i = 0; i < m; i++)
        {
            joins[i] = [];
            int first = (i + 1) % m;
            if (s.Corner[first]) continue;
            var turn = s.Turn[first];
            for (var j = i + 2; j <= i + m; j++)
            {
                // Only curves that turn the same way, and less than 179 degrees together.
                var v = j % m;
                turn += s.Turn[v];
                if (s.Corner[v] || s.Turn[v] * s.Turn[first] <= 0 || Math.Abs(turn) >= MaxJoinTurn) break;
                var join = TryJoin(s, i, j, tolerance);
                joins[i].Add(join);     // one that doesn't fit doesn't end the run: a longer one still may
                if (!join.Fits) continue;
                for (var k = i + 1; k < j; k++) passed[k % m] = true;
            }
        }

        int cut = Array.IndexOf(passed, false), cuts = 1;
        if (cut < 0) (cut, cuts) = (0, m);
        var count = new int[m + 1];
        var cost = new double[m + 1];
        var from = new int[m + 1];
        var best = new List<(int From, int To)>();
        var bestCost = double.MaxValue;
        for (var start = cut; start < cut + cuts; start++)
        {
            Array.Fill(count, int.MaxValue);
            count[0] = 0;
            for (var i = 0; i < m; i++)
            {
                Step(i, i + 1, 0);
                var list = joins[(start + i) % m];
                for (var k = 0; k < list.Count && i + 2 + k <= m; k++)
                    if (list[k].Fits) Step(i, i + 2 + k, list[k].Penalty);
            }
            if (best.Count > 0 && (count[m] > best.Count || count[m] == best.Count && cost[m] >= bestCost)) continue;
            bestCost = cost[m];
            best.Clear();
            for (var j = m; j > 0; j = from[j]) best.Add((start + from[j], start + j));
            best.Reverse();
        }

        var curve = new TraceCurve { Start = s.Middle[best[0].From % m] };
        foreach (var (a, b) in best)
        {
            Pt p = s.Middle[a % m], q = s.Middle[b % m], v = s.Vertex[b % m];
            var alpha = s.Alpha[b % m];
            curve.Segments.Add(
                b - a > 1 ? new TraceSegment { C1 = joins[a % m][b - a - 2].C1, C2 = joins[a % m][b - a - 2].C2, End = q }
                : s.Corner[b % m] ? new TraceSegment { Corner = true, C1 = v, C2 = v, End = q }
                : new TraceSegment { C1 = p + (v - p) * alpha, C2 = q + (v - q) * alpha, End = q });
        }
        return curve;

        void Step(int i, int j, double penalty)
        {
            int n = count[i] + 1;
            var c = cost[i] + penalty;
            if (n > count[j] || n == count[j] && c >= cost[j]) return;
            count[j] = n;
            cost[j] = c;
            from[j] = i;
        }
    }

    // One curve for the vertices i + 1 to j, if it is close enough to theirs.
    static Join TryJoin(in Smooth s, int i, int j, double tolerance)
    {
        var m = s.Count;
        var join = new Join();
        Pt start = s.Middle[i], end = s.Middle[j % m];

        // The point O, where the first and the last tangent meet.
        Pt d0 = s.Vertex[(i + 1) % m] - start, d1 = s.Vertex[j % m] - end;
        var apex = start + d0 * (Cross(end - start, d1) / Cross(d0, d1));

        // The area between the curves and the chord: the polygon of the middles, and each curve's own, which is
        // 0.3 * alpha * (4 - alpha) of the triangle that holds it (section 2.3.2). Twice the areas throughout.
        var area = 0.0;
        for (var k = i + 1; k <= j; k++)
        {
            Pt p = s.Middle[(k - 1) % m], q = s.Middle[k % m];
            var a = s.Alpha[k % m];
            area += Cross(p - start, q - start) + 0.3 * a * (4 - a) * Cross(s.Vertex[k % m] - p, q - p);
        }
        // Solved for alpha. Outside 0 to 1 it is none of the convex curves of section 2.3.2, and no number says neither.
        var alpha = 2 - Math.Sqrt(4 - area / (0.3 * Cross(apex - start, end - start)));
        if (!(alpha > 0 && alpha <= 1)) return join;
        join.C1 = start + (apex - start) * alpha;
        join.C2 = end + (apex - end) * alpha;

        // The new curve against the sides between the vertices.
        for (var k = i + 1; k < j; k++)
        {
            Pt a = s.Vertex[k % m], side = s.Vertex[(k + 1) % m] - a;
            if (!TouchPoint(start, join.C1, join.C2, end, side, out var z)) return join;
            double length2 = Dot(side, side), along = Dot(side, z - a), d = Cross(side, z - a) / Math.Sqrt(length2);
            if (Math.Abs(d) > tolerance || along < 0 || along > length2) return join;
            join.Penalty += d * d;
        }
        // The new curve against the line Li at each vertex, counted positive on the vertex's side. Li is taken where it
        // touches the curve as drawn, 3/4 of alpha up (section 2.3.2), as that is the curve that is replaced.
        for (var k = i + 1; k <= j; k++)
        {
            Pt p = s.Middle[(k - 1) % m], chord = s.Middle[k % m] - p;
            if (!TouchPoint(start, join.C1, join.C2, end, chord, out var z)) return join;
            double length = Math.Sqrt(Dot(chord, chord)), height = Cross(chord, s.Vertex[k % m] - p) / length;
            var d = Math.Sign(height) * Cross(chord, z - p) / length - 0.75 * s.Alpha[k % m] * Math.Abs(height);
            if (d < -tolerance) return join;
            join.Penalty += d * d;
        }
        join.Fits = true;
        return join;
    }

    // The point of a convex curve where it runs parallel to a direction. The curve's slope is
    // a * (1 - t)^2 + 2 * b * t * (1 - t) + c * t^2 across the direction: with a and c on either side of zero it is
    // zero once from t = 0 to 1. Written so that nothing is divided by a difference that may vanish.
    static bool TouchPoint(Pt p0, Pt p1, Pt p2, Pt p3, Pt direction, out Pt z)
    {
        double a = Cross(p1 - p0, direction), b = Cross(p2 - p1, direction), c = Cross(p3 - p2, direction);
        z = default;
        if (a * c > 0 || a == 0 && c == 0) return false;
        if (c < 0 || a > 0) (a, b, c) = (-a, -b, -c);
        var root = Math.Sqrt(b * b - a * c);
        var t = b >= 0 && a < b ? -a / (b + root - a) : (root - b) / (root - b + c);
        var r = 1 - t;
        z = p0 * (r * r * r) + p1 * (3 * r * r * t) + p2 * (3 * r * t * t) + p3 * (t * t * t);
        return true;
    }
}
