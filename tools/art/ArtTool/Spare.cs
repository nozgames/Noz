//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Which of a mesh's faces nobody would miss, island by island: by what `thin all keep=joints` takes out, tried and thrown
//  away, so that whoever asks (`ready`) and the step never tell different things.
//

using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed record Spare(MeshFile Mesh, MeshThinResult Made, Spare.Island[] Islands)
{
    // The most first. Left: how many of its faces would do.
    public sealed record Island(string Name, int[] Faces, int Left)
    {
        public int Gone => Faces.Length - Left;
        public float Share => (float)Gone / Faces.Length;
    }

    public int Gone => Made.Faces - Made.FacesAfter;

    public static MeshThinOptions Options(MeshFile mesh, List<MeshBone> bones, Moves? moves) => new() { Border = true, Kept = Fades.Of(mesh, bones), Clips = moves?.Clips };

    public static Spare Of(MeshFile mesh, List<MeshBone> bones, Moves moves)
    {
        var selection = new MeshSelection(MeshTopology.Build(mesh));
        var made = MeshThin.Make(mesh, selection, [.. mesh.Faces.Select(_ => true)], Options(mesh, bones, moves));
        var faces = mesh.Faces.ToArray();
        Difference.Islands(mesh, out var of);
        var left = made.Standing.Where(f => of[f] >= 0).CountBy(f => of[f]).ToDictionary();
        return new(mesh, made, [.. Enumerable.Range(0, faces.Length).Where(f => of[f] >= 0).GroupBy(f => of[f])
            .Select(g => new Island(faces[g.First()].Plane is { Length: > 0 } plane ? plane : faces[g.First()].Gradient ?? "", [.. g], left.GetValueOrDefault(g.Key))).OrderByDescending(i => i.Gone).ThenBy(i => i.Faces[0])]);
    }
}
