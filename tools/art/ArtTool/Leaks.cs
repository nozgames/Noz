//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Whether every plane of a mesh is one even tone, as the game lights it. An island (faces with no sharp edge between
//  them) is lit as one: measured are the normals the game draws with, those of the import's own vertices, turned by
//  their weights as its shader turns them (Model.Pose). So what is told is so in the game also where the import falls
//  back to round shading (an island that faces no way) and where weights turn one plane's corners apart.
//
//      bent    a face looks elsewhere than it is lit: its island goes round a form, two planes are one
//      runs    the light changes inside an island: its corners are turned by other bones, or it faces no way
//      stops   a sharp edge with the same island on both its sides: it parts nothing
//
//  LeakSight.cs draws it, LeakRows.cs says it in words.
//

using System.Numerics;
using System.Runtime.InteropServices;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed class Leaks
{
    public readonly MeshFile Mesh;                      // the whole: with what it holds
    public readonly MeshFace[] Faces;
    public readonly int[] Of;                           // each face's island, -1: not drawn
    public readonly int Count;
    public readonly int[][] Islands;                    // each one's faces
    public readonly float[] Strength;                   // of island_normals, each island's
    public readonly Dictionary<(int A, int B), List<int>> Edges;
    public readonly (int A, int B)[] Stops;             // sharp edges with one island on both sides

    public Leaks(MeshFile whole)
    {
        (Mesh, Faces) = (whole, [.. whole.Faces]);
        (Of, Count, var strength) = Find(whole);
        Islands = [.. Enumerable.Range(0, Count).Select(_ => Array.Empty<int>())];
        foreach (var its in Enumerable.Range(0, Faces.Length).Where(f => Of[f] >= 0).GroupBy(f => Of[f])) Islands[its.Key] = [.. its];
        Strength = [.. Islands.Select(i => i.Length > 0 ? strength[i[0]] : 0f)];
        Edges = Choice.Edges(Faces);
        var sharp = MeshNormals.SharpSet(whole.SharpEdges);
        Stops = [.. sharp.Where(e => Edges.TryGetValue(e, out var sides) && sides.Count == 2 && Of[sides[0]] >= 0 && Of[sides[0]] == Of[sides[1]])];
    }

    // As the import finds them, each piece by its own file's setting.
    public static (int[] Of, int Count, float[] Strength) Find(MeshFile mesh)
    {
        var faces = mesh.Faces.Select(f => f.Vertices).ToArray();
        var (smooth, limit) = (new bool[faces.Length], new float[faces.Length]);
        mesh.FaceShading(smooth, limit);
        MeshNormals.FaceNormals(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(mesh.Vertices), faces, out var usable, out var normals);
        var (strength, f) = (new float[faces.Length], 0);
        foreach (var group in mesh.Groups)
            foreach (var _ in group.Faces)
            {
                usable[f] &= group.Drawn;
                strength[f++] = group.IslandNormals ?? mesh.IslandNormals ?? 0f;
            }
        var set = MeshNormals.Islands(faces, smooth, usable, mesh.SharpEdges, normals, limit, strength)!;
        return (set.Face, set.Count, strength);
    }

    // ---- in a pose ----

    // Triangle by triangle: how its corners are lit, which way it looks.
    public readonly record struct Lit(int Face, int Island, Vector3 A, Vector3 B, Vector3 C, Vector3 LitA, Vector3 LitB, Vector3 LitC, Vector3 Looks, float Area)
    {
        public Vector3 Way => LitA + LitB + LitC is var sum && sum.LengthSquared() > 1e-9f ? Vector3.Normalize(sum) : LitA;
        public float Bent => Angle(Looks, Way);         // degrees between where it looks and how it is lit
    }

    // of: nothing but these islands; null: every one.
    public List<Lit> In(IEnumerable<Surface> surfaces, bool[]? of = null)
    {
        var lit = new List<Lit>();
        foreach (var t in Surface.Triangles(surfaces))
        {
            if ((uint)t.Face >= (uint)Of.Length || Of[t.Face] < 0 || of != null && !of[Of[t.Face]]) continue;
            var across = Vector3.Cross(t.B.Position - t.A.Position, t.C.Position - t.A.Position);
            var area = across.Length();
            if (area < 1e-12f) continue;
            lit.Add(new Lit(t.Face, Of[t.Face], t.A.Position, t.B.Position, t.C.Position, t.A.Normal, t.B.Normal, t.C.Normal, across / area, area * 0.5f));
        }
        return lit;
    }

    // The light most of each island has: what is lit otherwise has run off from it.
    public static Vector3[] Most(List<Lit> lit, int count)
    {
        const int Tried = 48;
        var main = new Vector3[count];
        var each = new List<(Vector3 Way, float Area)>?[count];
        foreach (var t in lit)
        {
            var its = each[t.Island] ??= [];
            its.Add((t.LitA, t.Area));
            its.Add((t.LitB, t.Area));
            its.Add((t.LitC, t.Area));
        }
        for (var island = 0; island < count; island++)
        {
            if (each[island] is not { } its) continue;
            var all = CollectionsMarshal.AsSpan(its);
            var (best, most) = (all[0].Way, -1f);
            var step = Math.Max(1, all.Length / Tried);
            for (var i = 0; i < all.Length; i += step)
            {
                var (sum, share) = (Vector3.Zero, 0f);
                foreach (var (way, area) in all)
                    if (Vector3.Dot(way, all[i].Way) > Same) (sum, share) = (sum + way * area, share + area);
                if (share > most * 1.001f) (best, most) = (Vector3.Normalize(sum), share);
            }
            main[island] = best;
        }
        return main;
    }

    private const float Same = 0.9945f;                 // the cosine of 6 degrees

    public static float Angle(Vector3 a, Vector3 b) => MathF.Acos(Math.Clamp(Vector3.Dot(a, b), -1f, 1f)) * (180f / MathF.PI);
}
