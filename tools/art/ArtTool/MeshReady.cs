//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What `ready` asks of a mesh.
//

using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class MeshReady
{
    private static IEnumerable<string> Body(ReadyWork work) => Ready.FilesOf(work);

    public static readonly ReadyPart[] Parts =
    [
        new("needs", Ready.Mesh, "what the game needs of it (art.cfg [needs])", w => [.. Body(w), "art.cfg#needs", .. w.Subject.Model.Files.Where(f => f.EndsWith(AnimFile.Extension, StringComparison.OrdinalIgnoreCase))], Needed),
        new("quads", Ready.Mesh, "triangles that could be quads", w => [w.Subject.Model.File], Quads),
    ];

    private static IEnumerable<ReadyRow> Needed(ReadyWork work) =>
        Needs.Lacks(work.Studio, work.Subject.Model).Select(l => new ReadyRow { Id = "needs." + l.Split(' ')[0], Says = $"the game needs of it what it has not: {l}", Past = 10f });

    // By the step `quads` itself, tried and thrown away: what it would leave is meant to be a triangle.
    private static IEnumerable<ReadyRow> Quads(ReadyWork work)
    {
        var (name, mesh) = (work.Subject.Name, MeshFile.Parse(Text(work), work.Subject.Model.File));
        var three = mesh.Faces.Count(f => f.Vertices.Length == 3);
        if (three == 0) yield break;
        var made = MeshQuads.Make(mesh);
        if (made.Joined == 0) { yield return new ReadyRow { Id = "quads", State = ReadyState.Passed, Says = $"{three} triangles are meant so" }; yield break; }
        // Which are gone, by where they lie: the faces have other numbers now.
        var left = made.Mesh.Faces.Where(f => f.Vertices.Length == 3).GroupBy(f => Corners(made.Mesh, f)).ToDictionary(g => g.Key, g => g.Count());
        var faces = mesh.Faces.ToArray();
        var gone = new HashSet<int>();
        for (var f = 0; f < faces.Length; f++)
            if (faces[f].Vertices.Length == 3 && !(left.TryGetValue(Corners(mesh, faces[f]), out var n) && n > 0 && (left[Corners(mesh, faces[f])] = n - 1) >= 0)) gone.Add(f);
        Difference.Islands(mesh, out var of);
        var islands = gone.Where(f => of[f] >= 0).GroupBy(f => of[f]).OrderByDescending(g => g.Count()).ToArray();
        var told = string.Join("; ", islands.Take(4).Select(g => $"{g.Count()} in {Where(mesh, faces, g)}, {Check.Listed(g, 3)}"));
        yield return new ReadyRow
        {
            Id = "quads", Size = made.Joined * 2, Unit = " triangles", Past = 1f + made.Joined * 2f / three, Try = $"edit {name} do=\"quads all\"", Picture = $"look {name} edges=true",
            Says = $"{made.Joined * 2} of {three} triangles could be quads and look the same{(told.Length > 0 ? $": {told}{(islands.Length > 4 ? $"; and in {islands.Length - 4} more islands" : "")}" : "")}",
        };

        static string Corners(MeshFile mesh, MeshFace f) => string.Join('|', f.Vertices.Select(v => mesh.Vertices[v]).Select(p => FormattableString.Invariant($"{p.X:0.####},{p.Y:0.####},{p.Z:0.####}")).Order(StringComparer.Ordinal));
    }

    // The mesh's own file or its draft, without its parent's.
    private static string Text(ReadyWork work) => work.Studio.Drafts.Of(work.Subject.Model.File).Unsaved ?? File.ReadAllText(work.Subject.Model.File);

    // Which part of the body a group of faces is, by the bone most of it hangs on, else its colour.
    private static string Where(MeshFile mesh, MeshFace[] faces, IEnumerable<int> its)
    {
        var bones = new Dictionary<string, float>(StringComparer.Ordinal);
        foreach (var v in its.SelectMany(f => faces[f].Vertices)) foreach (var w in mesh.WeightsOf(v) ?? []) bones[w.Bone] = bones.GetValueOrDefault(w.Bone) + w.Weight;
        return bones.Count > 0 ? bones.MaxBy(b => b.Value).Key : faces[its.First()].Gradient;
    }
}
