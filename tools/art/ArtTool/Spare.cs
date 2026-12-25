//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Which of a mesh's faces nobody would miss, island by island: by what `thin all keep=joints` takes out, tried and thrown
//  away, so that whoever asks (`ready`, `look density=idle`) and the step never tell different things.
//

using System.Numerics;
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

    public static readonly Param Param = new("density", ParamKind.Text, "idle: each island coloured by the share of its faces that `thin all keep=joints` would take out, grey none, yellow a quarter, red half, magenta three quarters; and a list, the most first");

    private const int Told = 12;
    private static readonly (float At, Vector3 Ink)[] Inks = [(0f, new(0.45f, 0.47f, 0.5f)), (0.25f, new(1f, 0.8f, 0f)), (0.5f, new(0.95f, 0.1f, 0.05f)), (0.75f, new(1f, 0f, 0.8f))];

    public Vector4[] Colours()
    {
        var colours = new Vector4[Mesh.FaceCount];
        Array.Fill(colours, Rig.Between(Inks, 0f));
        foreach (var island in Islands) foreach (var f in island.Faces) colours[f] = Rig.Between(Inks, island.Share);
        return colours;
    }

    public string Describe(bool all)
    {
        if (Gone == 0) return $"density: {Made.Say()}";
        var most = Islands.Where(i => i.Gone > 0).ToArray();
        return FormattableString.Invariant($"density: {Gone} of {Made.Faces} faces move nothing anybody sees, {Made.Most()}, {Made.Clips} clips and {Made.Frames} frames looked at; grey none of an island's, yellow a quarter, red half, magenta three quarters\n")
            + string.Join('\n', most.Take(all ? most.Length : Told).Select(i => FormattableString.Invariant($"  {i.Name}, {Check.Listed(i.Faces, 2)}: {i.Gone} of {i.Faces.Length}, {i.Share * 100f:0} %")))
            + (!all && most.Length > Told ? $"\n  and {most.Length - Told} more islands (all=true)" : "");
    }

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
