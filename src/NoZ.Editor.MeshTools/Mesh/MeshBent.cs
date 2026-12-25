//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A face whose corners don't lie in one plane is drawn over one line across or over another, by the corner it begins
//  at: a sheet's reverse and the other side of a body begin elsewhere, so a lining comes through its coat. One bent so
//  much that it can be seen is split where it lies furthest out: that is told by its places alone, so it is the same on
//  both sides, and what lies behind it is split over the same corners.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public static class MeshBent
{
    public const float Most = 0.001f;                   // metres between the two surfaces a face can be drawn as
    private const float Near = 0.8f;                    // so much of it is enough where the other side's is split
    private const int Corners = 40;                     // of a face with more it is not asked

    // The triangles that lie furthest out, by their places in the loop, and how far the furthest in would lie behind them.
    // Null: three corners, or no way to split it.
    public static int[][]? Cut(IReadOnlyList<Vector3> places, out float by)
    {
        by = 0f;
        var n = places.Count;
        if (n is < 4 or > Corners) return null;
        var normal = Vector3.Zero;
        for (var k = 0; k < n; k++) normal += Vector3.Cross(places[k] - places[0], places[(k + 1) % n] - places[0]);
        var twice = normal.Length();
        if (twice < 1e-12f) return null;
        normal /= twice;
        var middle = places.Aggregate(Vector3.Zero, (sum, p) => sum + p) / n;
        // What each part of the loop holds at the most and at the least, over the line from its first corner to its last.
        var (most, least, tip) = (new float[n, n], new float[n, n], new int[n, n]);
        for (var span = 2; span < n; span++)
            for (var i = 0; i + span < n; i++)
            {
                var j = i + span;
                (most[i, j], least[i, j]) = (float.NegativeInfinity, float.PositiveInfinity);
                for (var k = i + 1; k < j; k++)
                {
                    var (a, b, c) = (places[i] - middle, places[k] - middle, places[j] - middle);
                    if (Vector3.Dot(Vector3.Cross(b - a, c - a), normal) <= twice * 1e-4f) continue;       // turned over, or nothing
                    var holds = Vector3.Dot(a, Vector3.Cross(b, c));
                    if (holds + most[i, k] + most[k, j] is var up && up > most[i, j]) (most[i, j], tip[i, j]) = (up, k);
                    least[i, j] = MathF.Min(least[i, j], holds + least[i, k] + least[k, j]);
                }
            }
        if (!float.IsFinite(most[0, n - 1])) return null;
        // What lies between the two over the face's area: for a quad, how far its two lines across pass one another.
        by = (most[0, n - 1] - least[0, n - 1]) / twice;
        var made = new List<int[]>();
        Take(0, n - 1);
        return [.. made];

        void Take(int i, int j)
        {
            if (j - i < 2) return;
            var k = tip[i, j];
            made.Add([i, k, j]);
            Take(i, k);
            Take(k, j);
        }
    }

    // Of these faces those that are bent too much, each with its split; one a little less bent as well where its like on the
    // other side of `middle` is. Furthest: by how much the worst is.
    public static Dictionary<int, int[][]> Find(MeshEdit m, IEnumerable<int> faces, float middle, out float furthest)
    {
        var (found, nearly) = (new Dictionary<int, int[][]>(), new List<(int Face, int[][] Cut)>());
        furthest = 0f;
        foreach (var f in faces)
        {
            if (Cut([.. m.FaceVertices(f).Select(m.Position)], out var by) is not { } cut || by <= Most * Near) continue;
            if (by <= Most) { nearly.Add((f, cut)); continue; }
            found[f] = cut;
            furthest = MathF.Max(furthest, by);
        }
        foreach (var (f, cut) in nearly)
        {
            var at = m.FaceCenter(f);
            at.X = 2f * middle - at.X;
            if (found.Keys.Any(o => Vector3.DistanceSquared(m.FaceCenter(o), at) < 1e-6f)) found[f] = cut;
        }
        return found;
    }

    // Split over these; the first keeps the face's number, the others are of its part, plane and colour. All of it is returned.
    public static int[] Split(MeshEdit m, int f, int[][] cut)
    {
        var (corners, tones, its) = (m.FaceVertices(f), m.CornerTones(f), new int[cut.Length]);
        its[0] = f;
        for (var i = cut.Length - 1; i >= 0; i--)
        {
            int[] v = [.. cut[i].Select(k => corners[k])];
            float[] t = [.. cut[i].Select(k => tones[k])];
            if (i > 0) its[i] = m.AddFace(f, v, t);
            else m.SetFace(f, v, t);
        }
        return its;
    }

    // Those of these that are bent too much split, each by itself. The others stay in the list they come back in.
    public static List<int> SplitAll(MeshEdit m, IEnumerable<int> faces, float middle, out int split, out float furthest)
    {
        int[] all = [.. faces];
        var cuts = Find(m, all, middle, out furthest);
        split = cuts.Count;
        return [.. all.SelectMany(f => cuts.TryGetValue(f, out var cut) ? Split(m, f, cut) : [f])];
    }

    public static string Say(int split, float furthest) => split == 0 ? "" : FormattableString.Invariant($"; {split} bent face{(split == 1 ? "" : "s")} split along the outward diagonal (the other lay up to {furthest * 1000f:0.#} mm further in)");
}
