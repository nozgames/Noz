//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Which triangles a joined face is drawn as goes by the corner it begins at (MeshImporter.Triangulate). A
//  bent quad that begins at the wrong one is cut over its other diagonal: its surface turns, and a lining
//  under it comes through. So a face made of others (MeshOps.Dissolve) begins at the corner from which it
//  lies nearest to where they lay, and how far off it is all the same is told.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

internal static class MeshDrawn
{
    private const float Same = 1e-5f, Shows = 1e-4f;    // m: no difference, and one worth a word
    private const int Most = 64;                        // corners up to which every one is tried

    // from: each joined face and the faces of `old` it was made of; the vertices are old's, unmoved.
    // Faces that lie elsewhere now, and the furthest.
    public static (int Faces, float Furthest) Settle(MeshEdit edit, MeshFile old, Dictionary<int, HashSet<int>> from)
    {
        var (count, furthest) = (0, 0f);
        var faces = old.Faces.ToArray();
        foreach (var (face, of) in from)
        {
            if (!edit.IsFaceLive(face)) continue;
            var was = new List<(Vector3, Vector3, Vector3)>();
            foreach (var f in of) Triangles(old.Vertices, faces[f].Vertices, was);
            var (corners, tones) = (edit.FaceVertices(face), edit.CornerTones(face));
            var (best, off) = (0, Off(old.Vertices, corners, was));
            if (off > Same && corners.Length is > 3 and <= Most)
                for (var first = 1; first < corners.Length; first++)
                    if (Off(old.Vertices, Turned(corners, first), was) is var its && its < off - Same) (best, off) = (first, its);
            if (best > 0) edit.SetFace(face, Turned(corners, best), Turned(tones, best));
            if (off <= Shows) continue;
            count++;
            furthest = MathF.Max(furthest, off);
        }
        return (count, furthest);
    }

    private static T[] Turned<T>(T[] of, int first) => [.. of[first..], .. of[..first]];

    private static void Triangles(List<Vector3> at, int[] corners, List<(Vector3, Vector3, Vector3)> into)
    {
        var normal = MeshNormals.Newell(at, corners);
        if (normal.LengthSquared() < 1e-20f) return;
        foreach (var (a, b, c) in MeshImporter.Triangulate(at, corners, Vector3.Normalize(normal))) into.Add((at[corners[a]], at[corners[b]], at[corners[c]]));
    }

    // The furthest that either surface is from the other, by the triangles' corners and the middles of their sides.
    private static float Off(List<Vector3> at, int[] corners, List<(Vector3 A, Vector3 B, Vector3 C)> was)
    {
        var now = new List<(Vector3 A, Vector3 B, Vector3 C)>();
        Triangles(at, corners, now);
        if (now.Count == 0 || was.Count == 0) return 0f;
        return MathF.Sqrt(MathF.Max(Far(now, was), Far(was, now)));

        static float Far(List<(Vector3 A, Vector3 B, Vector3 C)> of, List<(Vector3 A, Vector3 B, Vector3 C)> to)
        {
            var most = 0f;
            foreach (var (a, b, c) in of)
                foreach (var p in (ReadOnlySpan<Vector3>)[a, b, c, (a + b) / 2f, (b + c) / 2f, (c + a) / 2f])
                {
                    var least = float.MaxValue;
                    foreach (var t in to) least = MathF.Min(least, MeshDistance.Squared(p, t.A, t.B, t.C));
                    most = MathF.Max(most, least);
                }
            return most;
        }
    }
}
