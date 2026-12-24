//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The planes of a low-poly surface: named groups of faces (`f ... plane=thigh`, docs/MeshFormat.md "Planes").
//  One thinks of a form as planes and not as edges, so naming the faces does all the rest (Assign):
//
//    border      every edge between it and a face of another plane, or of none, is marked sharp
//    inside      what was marked sharp in it no longer is; where the smooth angle still parted it, or a face was
//                flat, its faces are made smooth=#true (smooth to the marked edges)
//    colour      a tone and a gradient for all of it when they are given; without them, faces that join a plane of
//                one colour take that colour
//
//  The marks and the tones are ordinary ones: import, normals and islands know nothing of planes. A name may
//  stand for two pieces (a left and a right one). A face keeps its plane through every operator (MeshEdit), and the
//  pieces a cut makes of it are its plane's; Close marks the borders again after such an edit.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public static class MeshPlanes
{
    // Tone: every corner's when `OneColour`, else the average by area.
    public sealed record Plane(string Name, int[] Faces, string Gradient, float Tone, bool OneColour);

    // What a change did. Parted: edges inside that part it all the same (the mesh's own smooth_angle, three faces at one edge).
    public readonly record struct Change(int Faces, int Marked, int Cleared, int Coloured, int Smoothed, int Parted)
    {
        public bool Any => Faces + Marked + Cleared + Coloured + Smoothed > 0;

        public override string ToString()
        {
            var said = $"{Faces} faces changed plane, {Marked} edges of its border made sharp, {Cleared} inside cleared";
            if (Coloured > 0) said += $", {Coloured} faces coloured";
            if (Smoothed > 0) said += $", {Smoothed} made smooth";
            if (Parted > 0) said += $"; {Parted} edges inside still part it (the mesh's smooth_angle, or three faces at one edge)";
            return said;
        }
    }

    // In the order of their first faces; the index of a face is its place in MeshFile.Faces.
    public static List<Plane> List(MeshFile mesh)
    {
        var faces = mesh.Faces.ToArray();
        var by = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        var names = new List<string>();
        for (var f = 0; f < faces.Length; f++)
        {
            if (faces[f].Plane.Length == 0) continue;
            if (!by.TryGetValue(faces[f].Plane, out var list))
            {
                by[faces[f].Plane] = list = [];
                names.Add(faces[f].Plane);
            }
            list.Add(f);
        }
        return [.. names.Select(name =>
        {
            var its = by[name];
            var first = faces[its[0]];
            var one = its.TrueForAll(f => faces[f].Gradient == first.Gradient && Enumerable.Range(0, faces[f].Vertices.Length).All(k => faces[f].CornerTone(k) == first.CornerTone(0)));
            return new Plane(name, [.. its], first.Gradient, one ? first.CornerTone(0) : Mean(mesh, its.Select(f => faces[f])), one);
        })];
    }

    // A colour to show the plane at this place of the list in: neighbours of the list far apart in hue.
    public static Color ColorOf(int index)
    {
        var hue = index * 0.618034f % 1f * 6f;
        var low = index / 5 % 2 == 0 ? 0.15f : 0.42f;
        float Part(float shift) => low + (1f - low) * Math.Clamp(MathF.Abs((hue + shift) % 6f - 3f) - 1f, 0f, 1f);
        return new Color(Part(0f), Part(4f), Part(2f), 1f);
    }

    // The tone these faces have on the whole, by area.
    public static float Mean(MeshFile mesh, IEnumerable<MeshFace> faces)
    {
        var positions = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(mesh.Vertices);
        float sum = 0f, area = 0f;
        foreach (var face in faces)
        {
            if (!MeshFile.IsFaceUsable(face, positions.Length)) continue;
            var its = MathF.Max(MeshNormals.Newell(positions, face.Vertices).Length(), 1e-9f);
            var tone = 0f;
            for (var k = 0; k < face.Vertices.Length; k++) tone += face.CornerTone(k);
            sum += tone / face.Vertices.Length * its;
            area += its;
        }
        return area > 0f ? MeshFile.RoundTone(sum / area) : MeshFile.DefaultTone;
    }

    // These faces are the plane `name` from now on ("": of none), and its borders, its inside and its colour follow.
    // The faces it had before stay in it.
    public static Change Assign(MeshEdit m, IEnumerable<int> faces, string name, string? gradient = null, float? tone = null)
    {
        var before = Of(m, name);
        var chosen = faces.Where(m.IsFaceLive).ToHashSet();
        var joining = chosen.Where(f => m.FacePlane(f) != name).ToArray();
        foreach (var f in joining) m.SetFacePlane(f, name);
        var coloured = 0;
        if (name.Length > 0 && tone == null && gradient == null && before.Count > 0 && before.TrueForAll(f => m.FaceGradient(f) == m.FaceGradient(before[0]) && !m.HasCornerTones(f) && m.FaceTone(f) == m.FaceTone(before[0])))
            foreach (var f in joining) Colour(m, f, m.FaceGradient(before[0]), m.FaceTone(before[0]), ref coloured);
        else if (tone != null || gradient != null)
            foreach (var f in name.Length > 0 ? Of(m, name) : [.. chosen])
            {
                if (tone is { } t) Colour(m, f, gradient ?? m.FaceGradient(f), MeshFile.RoundTone(t), ref coloured);
                else if (!m.HasCornerTones(f)) Colour(m, f, gradient!, m.FaceTone(f), ref coloured);
                else if (m.FaceGradient(f) != gradient)
                {
                    m.SetFaceGradient(f, gradient!);
                    coloured++;
                }
            }
        var closed = Close(m, f => m.FacePlane(f) == name && name.Length > 0 || chosen.Contains(f));
        return closed with { Faces = joining.Length, Coloured = coloured };
    }

    // The borders of the planes these faces are in made sharp, and what is sharp inside cleared. Faces of no plane
    // keep their own marks between them.
    public static Change Close(MeshEdit m, Func<int, bool> which)
    {
        int marked = 0, cleared = 0, parted = 0;
        var edges = new Dictionary<(int A, int B), List<int>>();
        for (var f = 0; f < m.FaceCount; f++)
        {
            if (!m.IsFaceLive(f)) continue;
            var v = m.FaceVertices(f);
            for (var k = 0; k < v.Length; k++)
            {
                var key = MeshTopology.Key(v[k], v[(k + 1) % v.Length]);
                if (!edges.TryGetValue(key, out var list)) edges[key] = list = new List<int>(2);
                list.Add(f);
            }
        }
        var inside = new List<List<int>>();
        foreach (var ((a, b), sides) in edges)
        {
            if (sides.Count < 2 || !sides.Exists(f => which(f))) continue;
            var plane = m.FacePlane(sides[0]);
            var border = sides.Exists(f => m.FacePlane(f) != plane);
            if (!border && plane.Length == 0) continue;
            if (!border) inside.Add(sides);
            if (m.IsSharp(a, b) == border) continue;
            m.SetSharp(a, b, border);
            if (border) marked++;
            else cleared++;
        }

        // Smooth all over, or a face without the flag is parted from one with it.
        var rough = inside.Where(sides => !m.Joins(sides)).Select(sides => m.FacePlane(sides[0])).ToHashSet();
        var smoothed = 0;
        for (var f = 0; rough.Count > 0 && f < m.FaceCount; f++)
        {
            if (!m.IsFaceLive(f) || !rough.Contains(m.FacePlane(f)) || m.IsFaceSmoothToMarks(f)) continue;
            m.SetFaceSmooth(f, true);
            smoothed++;
        }
        foreach (var sides in inside)
            if (!m.Joins(sides)) parted++;
        return new Change(0, marked, cleared, 0, smoothed, parted);
    }

    // As an operator of the editor: the new mesh with the selection kept, or a refusal.
    public static MeshOpResult Assign(MeshFile mesh, MeshSelection selection, IReadOnlyCollection<int> faces, string name, string? gradient = null, float? tone = null)
    {
        if (faces.Count == 0) return MeshOpResult.Refused("plane: no faces selected");
        var m = new MeshEdit(mesh, selection);
        var change = Assign(m, faces, name, gradient, tone);
        if (!change.Any) return MeshOpResult.Refused($"plane: these faces are {(name.Length > 0 ? $"`{name}`" : "of none")} already");
        MeshOps.KeepSelection(m, selection);
        var done = m.Commit();
        return new MeshOpResult(true, name.Length > 0 ? $"plane {name}: {change}" : $"{change.Faces} faces taken out of their planes", done.Mesh, done.Topology, done.Selection);
    }

    // Another name; one that is there already makes the two one plane.
    public static MeshOpResult Rename(MeshFile mesh, MeshSelection selection, string from, string to)
    {
        var faces = mesh.Faces.Select((face, f) => (face, f)).Where(x => x.face.Plane == from).Select(x => x.f).ToArray();
        if (faces.Length == 0 || from.Length == 0) return MeshOpResult.Refused($"plane: there is no `{from}`");
        if (to.Length == 0 || to == from) return MeshOpResult.Refused("plane: the name is as it was");
        return Assign(mesh, selection, faces, to);
    }

    private static List<int> Of(MeshEdit m, string name)
    {
        var its = new List<int>();
        for (var f = 0; name.Length > 0 && f < m.FaceCount; f++)
            if (m.IsFaceLive(f) && m.FacePlane(f) == name) its.Add(f);
        return its;
    }

    private static void Colour(MeshEdit m, int f, string gradient, float tone, ref int coloured)
    {
        if (!m.HasCornerTones(f) && m.FaceGradient(f) == gradient && m.FaceTone(f) == tone) return;
        m.SetFaceColour(f, gradient, tone);
        coloured++;
    }
}
