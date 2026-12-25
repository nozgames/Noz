//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Where a mesh's left and right half meet: the x its mirror plane lies at. A character made by a program often
//  stands some millimetres off x = 0, and a tool that mirrors at 0 finds no twin on it.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public static class MeshMiddle
{
    private const float Step = 1e-4f;           // m: an x is told to this
    private const float Reach = 0.03f;          // of the width, how far off 0 it is looked for
    private const int Least = 3;                // vertices on it

    // 0, unless many vertices lie at another x near it and more vertices have a twin across that one.
    public static float Of(IReadOnlyList<Vector3> vertices)
    {
        if (vertices.Count == 0) return 0f;
        var (low, high) = (float.MaxValue, float.MinValue);
        foreach (var v in vertices) (low, high) = (MathF.Min(low, v.X), MathF.Max(high, v.X));
        var on = new Dictionary<int, int>();
        foreach (var v in vertices)
            if (MathF.Abs(v.X) <= (high - low) * Reach) on[(int)MathF.Round(v.X / Step)] = on.GetValueOrDefault((int)MathF.Round(v.X / Step)) + 1;
        var (best, most) = (0, on.GetValueOrDefault(0));
        foreach (var (x, count) in on)
            if (count >= Least && (count > most || count == most && Math.Abs(x) < Math.Abs(best))) (best, most) = (x, count);
        if (best == 0) return 0f;
        // A millimetre's cells: near enough to tell a mirror plane from any other row of vertices.
        var cells = new HashSet<(int, int, int)>();
        foreach (var v in vertices) cells.Add(Cell(v.X, v));
        var (here, there) = (0, 0);
        foreach (var v in vertices)
        {
            if (cells.Contains(Cell(-v.X, v))) here++;
            if (cells.Contains(Cell(2f * best * Step - v.X, v))) there++;
        }
        return there > here ? best * Step : 0f;
    }

    private static (int, int, int) Cell(float x, Vector3 v) => ((int)MathF.Round(x * 1000f), (int)MathF.Round(v.Y * 1000f), (int)MathF.Round(v.Z * 1000f));
}
