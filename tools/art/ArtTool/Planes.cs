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

    public int PartOf(int face) => (uint)face < (uint)Of.Length ? Of[face] : -1;

    // The names on the picture: each on the face nearest the middle of what is seen of its plane.
    public static void Name(Shot shot)
    {
        if (shot.Surfaces.FirstOrDefault(s => s.Planes != null)?.Planes is not { } planes || shot.Game != null) return;
        const int Coarse = 4;
        var depths = new Depths(shot, Coarse, (surface, face) => surface.Planes != null && (uint)face < (uint)planes.Of.Length ? planes.Of[face] : -1);
        var (seen, wide) = (depths.Tag, depths.Wide);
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
    }

    // all: every patch and plane, however small and many.
    // near: only what has one of these faces.
    public static string Describe(MeshFile mesh, bool all = false, bool[]? near = null)
    {
        var planes = MeshPlanes.List(mesh);
        var count = planes.Count;
        if (near != null) planes = [.. planes.Where(p => p.Faces.Any(f => f < near.Length && near[f]))];
        if (near != null && count > 0 && planes.Count == 0) return $"none of its {count} planes lies there";
        if (planes.Count == 0) return "it has no planes yet: edit it with `plane <faces> to=name`\n" + Patches(mesh, all);
        var without = near == null ? mesh.FaceCount - planes.Sum(p => p.Faces.Length) : mesh.Faces.Index().Count(f => f.Item.Plane.Length == 0 && f.Index < near.Length && near[f.Index]);
        return (near == null ? "planes " : $"{planes.Count} of its {count} planes lie there: ") + Look.Few([.. planes.Select(p => FormattableString.Invariant($"{p.Name} ({p.Faces.Length} faces, {p.Gradient} {p.Tone:0.##}{(p.OneColour ? "" : " on the whole")})"))], all ? int.MaxValue : 60) + (without > 0 ? $"; {without} faces{(near == null ? $" in none\n{Patches(mesh, all)}" : " there in none")}" : "");
    }

    // What is in no plane, by its patches of one colour, the largest first: each a step's `patch:x,y,z`. Of two that are each
    // other's mirror image the left one.
    private static string Patches(MeshFile mesh, bool all)
    {
        var most = all ? int.MaxValue : 40;
        var least = all ? 0f : 0.002f;          // of the surface
        var faces = mesh.Faces.ToArray();
        var middles = faces.Select(f => Choice.Middle(mesh, f)).ToArray();
        var areas = faces.Select(f => Choice.Area(mesh, f) / 2f).ToArray();
        var edges = Choice.Edges(faces);
        var (whole, centre) = (areas.Sum(a => a.Length()), MeshMiddle.Of(mesh.Vertices));
        var done = new bool[faces.Length];
        var found = new List<(float Area, Vector3 At, Vector3 Way, int Face)>();
        var small = 0;
        for (var first = 0; first < faces.Length; first++)
        {
            if (done[first] || faces[first].Plane.Length > 0) continue;
            var patch = Choice.Patch(faces, edges, first).Where(f => faces[f].Plane.Length == 0).ToArray();
            foreach (var f in patch) done[f] = true;
            var area = patch.Sum(f => areas[f].Length());
            if (area <= 0f) continue;
            if (area < whole * least) { small++; continue; }
            var at = patch.Aggregate(Vector3.Zero, (s, f) => s + middles[f] * areas[f].Length()) / area;
            found.Add((area, at, patch.Aggregate(Vector3.Zero, (s, f) => s + areas[f]) / area, patch.MinBy(f => Vector3.DistanceSquared(middles[f], at))));
        }
        bool Twin(Vector3 at) => at.X < centre - 0.005f && found.Exists(o => Vector3.Distance(o.At, at with { X = 2f * centre - at.X }) < 0.02f);
        var rows = found.Where(p => !Twin(p.At)).OrderByDescending(p => p.Area).ToArray();
        if (rows.Length == 0) return "";
        var several = rows.Length < found.Count;
        return $"in none, by patches of one colour{(several ? " (of two alike the left one: both=on)" : "")}:" + string.Concat(rows.Take(most).Select(p => FormattableString.Invariant(
            $"\n  patch:{middles[p.Face].X:0.###},{middles[p.Face].Y:0.###},{middles[p.Face].Z:0.###}  {faces[p.Face].Gradient} {faces[p.Face].CornerTone(0):0.##}, {p.Area * 1e4f:0} cm2, {Facing(p.Way)}")))
            + (rows.Length > most || small > 0 ? $"\n  and {Math.Max(0, rows.Length - most) + small} smaller (all=true)" : "");
    }

    // way: the mean of its faces' normals, short when they go round something.
    private static string Facing(Vector3 way) => way.Length() < 0.6f ? "goes round" : "faces " + Choice.Facing(way);
}
