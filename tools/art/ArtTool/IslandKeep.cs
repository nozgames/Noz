//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A step that puts faces together (weld, join, bridge ..) has no word about light: planes that looked different ways
//  stay islands of their own, their new common edge is marked. Those that look the same way become one, and it is said
//  which edge parts them.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class Steps
{
    private const float OneWay = 10f;                   // degrees: planes that differ by less look like one
    private static readonly HashSet<string> Puts = ["weld", "join", "bridge", "fill", "quads", "thin", "mirror", "add", "planes", "delete", "straight", "extrude", "cut", "thicken"];
    private readonly List<(string Said, (Vector3 A, Vector3 B)[] Edges)> _ones = [];

    private void KeepIslands(MeshFile before, Words words)
    {
        if (!Puts.Contains(words.Verb) || ReferenceEquals(before, Mesh) || !(before.IslandNormals > 0f)) return;
        // Asked for: a seam that is no edge.
        var soft = words["seam"] == "soft";
        var change = new IslandChange(before, Mesh);
        var apart = change.Joined.Where(j => !soft && j.Angle > OneWay).ToArray();
        foreach (var one in change.Joined.Except(apart))
            _ones.Add(($"{change.Names(one)} are one island now, lit as one, {change.Through(one)}", [.. one.Edges.Select(e => (Mesh.Vertices[e.A], Mesh.Vertices[e.B]))]));
        if (apart.Length == 0) return;
        // Marks change no number.
        var edit = Begin();
        foreach (var one in apart)
        {
            foreach (var (a, b) in one.Edges) edit.SetSharp(a, b, true);
            Said[^1] += $"; {change.Names(one)} would have become one island {change.Through(one)}: made sharp there, they stay apart";
        }
        Mesh = edit.Commit().Mesh;
    }

    // At the end, when every vertex has its number.
    private void TellIslands()
    {
        foreach (var (said, edges) in _ones)
        {
            var at = new Dictionary<Vector3, int>();
            for (var v = 0; v < Mesh.Vertices.Count; v++) at.TryAdd(Mesh.Vertices[v], v);
            var (there, edit) = (Edges(), Begin());
            var its = edges.Where(e => at.ContainsKey(e.A) && at.ContainsKey(e.B)).Select(e => MeshTopology.Key(at[e.A], at[e.B])).Where(e => there.ContainsKey(e) && !edit.IsSharp(e.Item1, e.Item2)).ToArray();
            if (its.Length > 0) Doubts.Add($"{said}. To part them: sharp edges={EdgeLines.Write(its)}");
        }
        _ones.Clear();
    }
}
