//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  look edges=true: the faces as a person edits them: each one's own edges where they are seen (a quad's
//  diagonal is none), the triangles tinted, so that what isn't a quad and where a row ends shows at once.
//  In words how many quads and triangles there are, and how long the longest rows of quads are.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace NoZ.Art;

public static class Wires
{
    public static readonly Param Param = new("edges", ParamKind.Flag, "the edges of its faces, the triangles tinted; in words quads, triangles and the longest rows");

    private static readonly Vector3 Ink = new(16f, 16f, 22f), Triangle = new(255f, 120f, 20f);
    private const float Dark = 0.75f, Tint = 0.45f;

    public static void Write(Shot shot)
    {
        if (shot.Game != null || !shot.Surfaces.Any(s => s.Edges)) return;
        var image = shot.Image!;
        // Which of all faces is seen at a pixel: a triangle's number, -1 for what has more corners.
        var triangles = new HashSet<(Surface, int)>();
        var edges = new HashSet<(Vector3, Vector3)>();
        foreach (var surface in shot.Surfaces)
        {
            if (!surface.Edges || surface.Faces == null) continue;
            var sides = new Dictionary<(int Face, Vector3, Vector3), int>();
            var parts = new Dictionary<int, int>();
            for (var t = 0; t < surface.Faces.Length; t++)
            {
                if (surface.Faces[t] is not (>= 0 and var face)) continue;
                parts[face] = parts.GetValueOrDefault(face) + 1;
                for (var k = 0; k < 3; k++)
                {
                    var side = Side(face, surface.Vertices[surface.Indices[t * 3 + k]].Position, surface.Vertices[surface.Indices[t * 3 + (k + 1) % 3]].Position);
                    sides[side] = sides.GetValueOrDefault(side) + 1;
                }
            }
            foreach (var (side, count) in sides) if (count == 1) edges.Add((side.Item2, side.Item3));      // twice: a diagonal
            foreach (var (face, count) in parts) if (count == 1) triangles.Add((surface, face));
        }

        var depths = new Depths(shot, 1, (surface, face) => triangles.Contains((surface, face)) ? 1 : -1);
        for (var y = 0; y < image.Height; y++)
            for (var x = 0; x < image.Width; x++)
                if (depths.Tag[y * depths.Wide + x] == 1) Blend(image, x, y, Triangle, Tint);

        // Fainter where they are closer than can be told apart.
        var wide = shot.Height >= 560 ? 1.5f : 1f;
        foreach (var (from, to) in edges) Stroke(image, depths, from, to, wide, Ink, Dark);

        static (int, Vector3, Vector3) Side(int face, Vector3 a, Vector3 b) => (a.X, a.Y, a.Z).CompareTo((b.X, b.Y, b.Z)) <= 0 ? (face, a, b) : (face, b, a);
    }

    // A line of the mesh on its picture, where it is seen; fainter where it is hardly longer than a pixel.
    internal static void Stroke(Image<Rgba32> image, Depths depths, Vector3 from, Vector3 to, float wide, Vector3 colour, float strong)
    {
        var (a, b) = (depths.On(from), depths.On(to));
        var (dx, dy) = (b.X - a.X, b.Y - a.Y);
        var length = MathF.Sqrt(dx * dx + dy * dy);
        var steps = (int)Math.Clamp(MathF.Ceiling(MathF.Max(MathF.Abs(dx), MathF.Abs(dy))), 1f, 4096f);
        var ink = strong * Math.Clamp(length / 5f, 0.25f, 1f);
        var along = MathF.Abs(dx) >= MathF.Abs(dy);
        for (var i = 0; i < steps; i++)
        {
            var t = (i + 0.5f) / steps;
            var p = new Vector3(a.X + dx * t, a.Y + dy * t, 1f / ((1f - t) / a.Z + t / b.Z));
            if (!depths.Sees(p)) continue;
            // A line of its width across the way it goes, by how much of each pixel it covers.
            var (main, across) = along ? ((int)MathF.Floor(p.X), p.Y) : ((int)MathF.Floor(p.Y), p.X);
            for (var n = (int)MathF.Floor(across - wide * 0.5f); n <= (int)MathF.Floor(across + wide * 0.5f); n++)
            {
                var covered = MathF.Min(n + 1f, across + wide * 0.5f) - MathF.Max(n, across - wide * 0.5f);
                if (covered > 0f) Blend(image, along ? main : n, along ? n : main, colour, ink * covered);
            }
        }
    }

    private static void Blend(Image<Rgba32> image, int x, int y, Vector3 color, float share)
    {
        if ((uint)x >= (uint)image.Width || (uint)y >= (uint)image.Height) return;
        var was = image[x, y];
        var now = Vector3.Lerp(new Vector3(was.R, was.G, was.B), color, share);
        image[x, y] = new Rgba32((byte)(now.X + 0.5f), (byte)(now.Y + 0.5f), (byte)(now.Z + 0.5f), was.A);
    }

    // Close on some faces before and after, at rest and in the pose of a clip where they changed most.
    public static List<List<Cell>> Rows(Model before, Model after, (bool[] Before, string Clip, float Frame) at, Args args)
    {
        var shown = new List<(string Name, List<Surface> Old, List<Surface> New)> { ("", before.Pose(), after.Pose()) };
        if (at.Clip.Length > 0) shown.Add((FormattableString.Invariant($"{at.Clip} {at.Frame:0}"), before.Pose(at.Clip, at.Frame), after.Pose(at.Clip, at.Frame)));
        // What it holds is numbered behind its own faces.
        var faces = new bool[Surface.Triangles(shown[0].Old).Concat(Surface.Triangles(shown[^1].Old)).Select(t => t.Face + 1).Append(at.Before.Length).Max()];
        at.Before.CopyTo(faces, 0);
        const float Degrees = 180f / MathF.PI, Round = 1.15f;
        var height = Sheet.CellHeight([.. shown.Select(_ => (IReadOnlyList<float>)[1f, 1f])], Stage.HeightOf(args, 760));
        return [.. shown.Select(s =>
        {
            var side = Faults.BestSide(s.Old, faces);
            if (side == Vector3.Zero) side = Vector3.UnitZ;
            var points = Surface.Triangles(s.Old).Where(t => t.Face >= 0 && faces[t.Face]).SelectMany(t => (Vector3[])[t.A.Position, t.B.Position, t.C.Position]).ToArray();
            var aspect = 1f;
            var camera = Viewpoint.Fit(points, new View("", MathF.Atan2(side.X, side.Z) * Degrees, Math.Clamp(MathF.Asin(Math.Clamp(side.Y, -1f, 1f)) * Degrees, -89.5f, 89.5f)), 0f, ref aspect);
            camera = camera with { Distance = camera.Distance * Round };
            return (List<Cell>)[Of($"before {s.Name}", s.Old), Of($"after {s.Name}", s.New)];

            Cell Of(string name, List<Surface> surfaces) => new(name.TrimEnd(), new Shot { Surfaces = surfaces, From = camera, Width = height, Height = height });
        })];
    }

    public static string Describe(MeshFile mesh)
    {
        var (three, four) = (mesh.Faces.Count(f => f.Vertices.Length == 3), mesh.Faces.Count(f => f.Vertices.Length == 4));
        var more = mesh.FaceCount - three - four;
        var rows = MeshQuads.RowsOf(mesh).Take(3).Select(r => r.Length).Where(n => n > 1).ToArray();
        return $"{four} quads, {three} triangles{(more > 0 ? $", {more} faces of more corners" : "")}{(rows.Length > 0 ? $"; longest rows of quads {string.Join(", ", rows)}" : "")}";
    }

    // How many of its triangles would be quads, 0 where that is not worth a word.
    // mesh: a Model's, which never changes: it is asked at every check, and is worked out once.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<MeshFile, object> Known = [];
    public static int Idle(MeshFile mesh) => (int)Known.GetValue(mesh, m => Joined(m));

    private static int Joined(MeshFile mesh)
    {
        var three = mesh.Faces.Count(f => f.Vertices.Length == 3);
        if (three < 12 || three * 5 < mesh.FaceCount) return 0;
        var made = MeshQuads.Make(mesh, null, new MeshQuadOptions { Rows = false }).Joined * 2;
        return made >= 12 && made * 5 >= three ? made : 0;
    }
}
