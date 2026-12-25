//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A point left where it was between two that a step moved: it lay on the line from one to the other, and now makes a
//  dent there. Whatever step moved them, it names such a point and how far off it is.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class Steps
{
    private const float OnLine = 0.0002f, OffLine = 0.0005f;    // m: on the edge before, and off it after

    private string Behind(MeshFile before)
    {
        if (ReferenceEquals(before, Mesh) || ReferenceEquals(before.Vertices, Mesh.Vertices) || before.Vertices.Count != Mesh.Vertices.Count || before.FaceCount != Mesh.FaceCount) return "";
        var moved = Enumerable.Range(0, Mesh.Vertices.Count).Where(v => Vector3.DistanceSquared(before.Vertices[v], Mesh.Vertices[v]) > 1e-9f).ToHashSet();
        if (moved.Count < 2) return "";
        var beside = new Dictionary<int, HashSet<int>>();
        var edges = Choice.Edges([.. Mesh.Faces.Where(f => MeshFile.IsFaceUsable(f, Mesh.Vertices.Count))]).Keys.ToArray();
        foreach (var (a, b) in edges)
            foreach (var (v, o) in new[] { (a, b), (b, a) })
                if (!moved.Contains(v) && moved.Contains(o)) (beside.TryGetValue(v, out var its) ? its : beside[v] = []).Add(o);
        var found = new Dictionary<int, float>();
        void Between(int v, int a, int b)
        {
            var (p, q) = (before.Vertices[a], before.Vertices[b]);
            if (Vector3.Dot(p - before.Vertices[v], q - before.Vertices[v]) >= 0f || Vector3.Distance(Choice.OnLine(before.Vertices[v], p, q), before.Vertices[v]) > OnLine) return;
            var off = Vector3.Distance(Choice.OnLine(Mesh.Vertices[v], Mesh.Vertices[a], Mesh.Vertices[b]), Mesh.Vertices[v]);
            if (off > OffLine) found[v] = MathF.Max(found.GetValueOrDefault(v), off);
        }
        foreach (var (v, its) in beside)
            foreach (var a in its) foreach (var b in its) if (a < b) Between(v, a, b);
        // One of another face that only lies on the edge, a corner of neither side's.
        var whole = edges.Where(e => moved.Contains(e.Item1) && moved.Contains(e.Item2)).ToArray();
        if (whole.Length <= 500)
            foreach (var (a, b) in whole)
            {
                var box = Box.Empty.With(before.Vertices[a]).With(before.Vertices[b]);
                for (var v = 0; v < before.Vertices.Count; v++)
                    if (before.Vertices[v] is var p && !moved.Contains(v) && p.X > box.Min.X - OnLine && p.X < box.Max.X + OnLine && p.Y > box.Min.Y - OnLine && p.Y < box.Max.Y + OnLine && p.Z > box.Min.Z - OnLine && p.Z < box.Max.Z + OnLine) Between(v, a, b);
            }
        if (found.Count == 0) return "";
        return $"; {Of(found.Count, "points")} left behind on an edge between moved ones: {Look.Few([.. found.OrderByDescending(f => f.Value).Select(f => FormattableString.Invariant($"vertices:{f.Key} {f.Value * 1000f:0.#} mm off it"))], 6)}, near:{FormattableString.Invariant($"{Mesh.Vertices[found.MaxBy(f => f.Value).Key].X:0.###},{Mesh.Vertices[found.MaxBy(f => f.Value).Key].Y:0.###},{Mesh.Vertices[found.MaxBy(f => f.Value).Key].Z:0.###}")}: name them too";
    }
}
