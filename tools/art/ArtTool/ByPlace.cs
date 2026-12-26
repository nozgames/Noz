//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  both=on of `weights` where the other side is cut otherwise: a corner without a twin takes what this side has at the
//  mirrored place, on the surface that looks the same way.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class Steps
{
    private const float Opposed = 0.015f;               // m: the other side's surface lies so near the mirrored place

    // The other side's corners that have no twin: what lies at the mirrored place now, turned. lone: this side's without one.
    private void AcrossByPlace(Words words, int[] taken, int[] lone, int[] twins, int[] place, List<List<int>> at, Dictionary<int, MeshWeight[]?> changed)
    {
        var (its, middle, all) = (taken.ToHashSet(), MeshMiddle.Of(Mesh.Vertices), Mesh.Faces.ToArray());
        Vector3 Mirrored(Vector3 p) => p with { X = 2f * middle - p.X };
        // As this side is after the step, and how much of each corner the step was about.
        var now = Mesh.WithWeights(changed.SelectMany(c => at[c.Key].Select(v => (v, c.Value))).ToDictionary(c => c.v, c => c.Value));
        var about = Mesh.WithWeights(Enumerable.Range(0, Mesh.Vertices.Count).ToDictionary(v => v, v => (MeshWeight[]?)[new MeshWeight(its.Contains(place[v]) ? "in" : "out", 1f)]));
        var normals = new Vector3[at.Count];
        foreach (var face in all.Where(f => MeshFile.IsFaceUsable(f, place.Length))) foreach (var v in face.Vertices) normals[place[v]] += Choice.Area(Mesh, face);
        var box = Box.Empty;
        foreach (var p in taken) box = box.With(Mesh.Vertices[at[p][0]]);
        bool Near(Vector3 p, Box of) => p.X > of.Min.X - Opposed && p.Y > of.Min.Y - Opposed && p.Z > of.Min.Z - Opposed && p.X < of.Max.X + Opposed && p.Y < of.Max.Y + Opposed && p.Z < of.Max.Z + Opposed;
        // Their faces and those round them: a corner past the rim is nearest to one that has nothing of the step.
        int[] faces = [.. Enumerable.Range(0, all.Length).Where(f => MeshFile.IsFaceUsable(all[f], place.Length) && all[f].Vertices.Any(v => Near(Mesh.Vertices[v], box)))];
        var others = faces.Select(f => all[f]).ToArray();
        var ways = others.Select(f => Choice.Area(Mesh, f)).ToArray();
        var done = new List<int>();
        for (var p = 0; p < at.Count; p++)
        {
            if (its.Contains(p) || changed.ContainsKey(p) || at[p].Exists(v => twins[v] >= 0) || Mirrored(Mesh.Vertices[at[p][0]]) is var there && !Near(there, box)) continue;
            var way = normals[p] with { X = -normals[p].X };
            var (f, off) = Choice.Nearest(Mesh, others, there, o => Vector3.Dot(ways[o], way) > 0f);
            if (f < 0 || off > Opposed) continue;
            var much = WeightsAt(others[f], there, about)?.Where(w => w.Bone == "in").Sum(w => w.Weight) ?? 0f;
            if (much < 0.01f) continue;
            changed[p] = MeshFile.LerpWeights(Mesh.WeightsOf(at[p][0]), Turned(WeightsAt(others[f], there, now)), much);
            done.Add(p);
        }
        // Of this side's what lies opposite no surface at all.
        var reached = Enumerable.Range(0, all.Length).Where(f => MeshFile.IsFaceUsable(all[f], place.Length) && all[f].Vertices.Any(v => Near(Mirrored(Mesh.Vertices[v]), box))).Select(f => all[f]).ToArray();
        int[] none = [.. lone.Where(p => reached.Length == 0 || Choice.Nearest(Mesh, reached, Mirrored(Mesh.Vertices[at[p][0]])).Distance > Opposed).Select(p => at[p][0])];
        if (done.Count > 0) _besides += $"; the other side is cut otherwise there: {Steps.Of(done.Count, "vertices")} of it by their place";
        Alone(words, none, taken.Length);
    }
}
