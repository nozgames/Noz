//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  look planes=true: each named plane of the surface (`plane=` on a face, MeshPlanes) in a colour of its own and
//  its name on it, where most of it is seen from there. Faces of no plane keep their own colours.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;
using SixLabors.ImageSharp.PixelFormats;

namespace NoZ.Art;

public sealed class Planes
{
    public static readonly Param Param = new("planes", ParamKind.Flag, "each named plane of the surface in a colour of its own, with its name (edit: plane <faces> to=name)");

    public readonly (string Name, Vector4 Tint)[] All;
    public readonly int[] Of;                           // each face's, -1: none

    public Planes(MeshFile whole)
    {
        var planes = MeshPlanes.List(whole);
        Of = new int[whole.FaceCount];
        Array.Fill(Of, -1);
        for (var p = 0; p < planes.Count; p++)
            foreach (var f in planes[p].Faces) Of[f] = p;
        All = [.. planes.Select((p, i) => (p.Name, MeshPlanes.ColorOf(i) is var c ? new Vector4(c.R, c.G, c.B, 0.8f) : default))];
    }

    // The surface's triangles by plane; -1 first, the others.
    public IEnumerable<(int Plane, uint[] Indices)> Split(Surface surface)
    {
        var by = new SortedDictionary<int, List<uint>>();
        for (var t = 0; t < surface.Indices.Length / 3; t++)
        {
            var face = surface.Faces![t];
            var plane = (uint)face < (uint)Of.Length ? Of[face] : -1;
            if (!by.TryGetValue(plane, out var list)) by[plane] = list = [];
            list.AddRange(surface.Indices.AsSpan(t * 3, 3));
        }
        return by.Select(b => (b.Key, b.Value.ToArray()));
    }

    // The names on the picture: each on the face nearest the middle of what is seen of its plane.
    public static void Name(Shot shot)
    {
        if (shot.Surfaces.FirstOrDefault(s => s.Planes != null)?.Planes is not { } planes || shot.Game != null) return;
        var camera = shot.From;
        camera.Axes(out var right, out var up);
        var toEye = camera.ToEye;
        var eye = camera.Target + toEye * camera.Distance;
        var scale = shot.Height * 0.5f / MathF.Tan(Viewpoint.FieldOfView * 0.5f) * shot.Zoom;
        Vector3 On(Vector3 p)
        {
            var at = p - camera.Target;
            var depth = MathF.Max(camera.Distance - Vector3.Dot(at, toEye), 0.01f);
            return new Vector3(shot.Width * 0.5f + Vector3.Dot(at, right) * scale / depth, shot.Height * 0.5f - Vector3.Dot(at, up) * scale / depth, depth);
        }

        // What hides what, on a coarse picture of the depths.
        const int Coarse = 4;
        var (wide, high) = (shot.Width / Coarse + 1, shot.Height / Coarse + 1);
        var depths = new float[wide * high];
        var seen = new int[wide * high];
        Array.Fill(depths, float.MaxValue);
        Array.Fill(seen, -1);
        foreach (var surface in shot.Surfaces)
            for (var t = 0; t < surface.Indices.Length / 3; t++)
            {
                var face = surface.Faces != null ? surface.Faces[t] : -1;
                var plane = surface.Planes != null && (uint)face < (uint)planes.Of.Length ? planes.Of[face] : -1;
                Fill(On(surface.Vertices[surface.Indices[t * 3]].Position) / new Vector3(Coarse, Coarse, 1f), On(surface.Vertices[surface.Indices[t * 3 + 1]].Position) / new Vector3(Coarse, Coarse, 1f), On(surface.Vertices[surface.Indices[t * 3 + 2]].Position) / new Vector3(Coarse, Coarse, 1f), plane);
            }

        var sums = new (Vector2 Sum, int Count)[planes.All.Length];
        for (var i = 0; i < seen.Length; i++)
            if (seen[i] >= 0) sums[seen[i]] = (sums[seen[i]].Sum + new Vector2(i % wide, i / wide), sums[seen[i]].Count + 1);
        var taken = new List<RectInt>();
        foreach (var p in Enumerable.Range(0, sums.Length).Where(p => sums[p].Count >= 6).OrderByDescending(p => sums[p].Count))
        {
            var middle = sums[p].Sum / sums[p].Count;
            var at = Enumerable.Range(0, seen.Length).Where(i => seen[i] == p).MinBy(i => Vector2.DistanceSquared(new Vector2(i % wide, i / wide), middle));
            var name = planes.All[p].Name;
            var (w, h) = (Letters.Width(name, 1) + 3, Letters.High + 2);
            var box = Sheet.Inside(new RectInt(at % wide * Coarse - w / 2, at / wide * Coarse - h / 2, w, h), shot.Width, shot.Height);
            for (var tries = 0; tries < 6 && taken.Exists(o => box.X < o.X + o.Width && o.X < box.X + box.Width && box.Y < o.Y + o.Height && o.Y < box.Y + box.Height); tries++)
                box = Sheet.Inside(box with { Y = box.Y + (tries % 2 == 0 ? tries + 1 : -tries - 1) * h }, shot.Width, shot.Height);
            taken.Add(box);
            Letters.Fill(shot.Image!, box.X, box.Y, box.Width, box.Height, new Rgba32(20, 20, 24));
            Letters.Draw(shot.Image!, box.X + 2, box.Y + 2, name, 1, new Rgba32(255, 255, 255));
        }

        void Fill(Vector3 a, Vector3 b, Vector3 c, int plane)
        {
            var area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
            if (MathF.Abs(area) < 1e-6f) return;
            var (x0, x1) = (Math.Max((int)MathF.Min(a.X, MathF.Min(b.X, c.X)), 0), Math.Min((int)MathF.Max(a.X, MathF.Max(b.X, c.X)), wide - 1));
            var (y0, y1) = (Math.Max((int)MathF.Min(a.Y, MathF.Min(b.Y, c.Y)), 0), Math.Min((int)MathF.Max(a.Y, MathF.Max(b.Y, c.Y)), high - 1));
            for (var y = y0; y <= y1; y++)
                for (var x = x0; x <= x1; x++)
                {
                    var (px, py) = (x + 0.5f, y + 0.5f);
                    var u = ((b.X - px) * (c.Y - py) - (b.Y - py) * (c.X - px)) / area;
                    var v = ((c.X - px) * (a.Y - py) - (c.Y - py) * (a.X - px)) / area;
                    if (u < 0f || v < 0f || u + v > 1f) continue;
                    var depth = u * a.Z + v * b.Z + (1f - u - v) * c.Z;
                    if (depth >= depths[y * wide + x]) continue;
                    (depths[y * wide + x], seen[y * wide + x]) = (depth, plane);
                }
        }
    }

    public static string Describe(MeshFile mesh)
    {
        var planes = MeshPlanes.List(mesh);
        if (planes.Count == 0) return "it has no planes yet: edit it with `plane <faces> to=name`\n" + Patches(mesh);
        var without = mesh.FaceCount - planes.Sum(p => p.Faces.Length);
        return "planes " + Look.Few([.. planes.Select(p => FormattableString.Invariant($"{p.Name} ({p.Faces.Length} faces, {p.Gradient} {p.Tone:0.##}{(p.OneColour ? "" : " on the whole")})"))], 60) + (without > 0 ? $"; {without} faces in none\n{Patches(mesh)}" : "");
    }

    // What is in no plane, by its patches of one colour, the largest first: each a step's `patch:x,y,z`. Of two that are each
    // other's mirror image the left one.
    private static string Patches(MeshFile mesh)
    {
        const int Most = 40;
        const float Least = 0.002f;             // of the surface
        var faces = mesh.Faces.ToArray();
        var middles = faces.Select(f => Choice.Middle(mesh, f)).ToArray();
        var areas = faces.Select(f => Choice.Area(mesh, f) / 2f).ToArray();
        var edges = Choice.Edges(faces);
        var (whole, centre) = (areas.Sum(a => a.Length()), MeshMiddle.Of(mesh.Vertices));
        var done = new bool[faces.Length];
        var found = new List<(float Area, Vector3 At, Vector3 Way, int Face)>();
        for (var first = 0; first < faces.Length; first++)
        {
            if (done[first] || faces[first].Plane.Length > 0) continue;
            var patch = Choice.Patch(faces, edges, first).Where(f => faces[f].Plane.Length == 0).ToArray();
            foreach (var f in patch) done[f] = true;
            var area = patch.Sum(f => areas[f].Length());
            if (area < whole * Least) continue;
            var at = patch.Aggregate(Vector3.Zero, (s, f) => s + middles[f] * areas[f].Length()) / area;
            found.Add((area, at, patch.Aggregate(Vector3.Zero, (s, f) => s + areas[f]) / area, patch.MinBy(f => Vector3.DistanceSquared(middles[f], at))));
        }
        bool Twin(Vector3 at) => at.X < centre - 0.005f && found.Exists(o => Vector3.Distance(o.At, at with { X = 2f * centre - at.X }) < 0.02f);
        var rows = found.Where(p => !Twin(p.At)).OrderByDescending(p => p.Area).ToArray();
        if (rows.Length == 0) return "";
        var several = rows.Length < found.Count;
        return $"in none, by patches of one colour{(several ? " (of two alike the left one: both=on)" : "")}:" + string.Concat(rows.Take(Most).Select(p => FormattableString.Invariant(
            $"\n  patch:{middles[p.Face].X:0.###},{middles[p.Face].Y:0.###},{middles[p.Face].Z:0.###}  {faces[p.Face].Gradient} {faces[p.Face].CornerTone(0):0.##}, {p.Area * 1e4f:0} cm2, {Facing(p.Way)}")))
            + (rows.Length > Most ? $"\n  and {rows.Length - Most} smaller" : "");
    }

    // way: the mean of its faces' normals, short when they go round something.
    private static string Facing(Vector3 way) => way.Length() < 0.6f ? "goes round" : "faces " + Choice.Facing(way);
}
