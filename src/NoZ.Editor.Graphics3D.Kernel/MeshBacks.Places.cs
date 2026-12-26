//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A place of MeshBacks looked at closely, from where it shows best:
//
//    Room       whether an eye there looks into the surface (through an opening, about 1) or at a fold that
//               runs through its own skin (0: nothing is open, as in the bend of an elbow)
//    Around     which faces stand beside it in that picture: a back among its like is nothing one sees
//    Near       how much back another mesh shows from there at the same spot: was it to be seen before?
//
//  and the views in a small size (Rough), to choose among many poses.
//

using System.Numerics;
using System.Runtime.InteropServices;

namespace NoZ.Editor.Graphics3D;

public sealed partial class MeshBacks
{
    private const int Beside = 3;                           // pixels
    private const int Samples = 7;

    private int[]? _pieces;

    // Each face's piece: faces joined over an edge, however wound.
    public int[] Pieces => _pieces ??= Join((_, _) => true, sameWay: false);

    // How often a surface goes round a point: 1 inside a closed one, 0 outside, between them at an opening.
    // which: the faces of that surface.
    public float Winding(Vector3 at, Func<int, bool> which)
    {
        var sum = 0.0;
        for (var t = 0; t < _faces.Length; t++)
        {
            if (!which(_faces[t])) continue;
            var (a, b, c) = (_positions[_corners[t * 3]] - at, _positions[_corners[t * 3 + 1]] - at, _positions[_corners[t * 3 + 2]] - at);
            var (la, lb, lc) = (a.Length(), b.Length(), c.Length());
            sum += MathF.Atan2(Vector3.Dot(a, Vector3.Cross(b, c)), la * lb * lc + Vector3.Dot(a, b) * lc + Vector3.Dot(b, c) * la + Vector3.Dot(c, a) * lb);
        }
        return (float)(sum / (2.0 * Math.PI));
    }

    public readonly record struct Close(float Room, IReadOnlyList<(int Face, int Pixels)> Around);

    public Close LookAt(MeshBackPlace place)
    {
        var (its, only) = (place.Faces.ToHashSet(), new bool[_faceCount]);
        foreach (var f in its) only[f] = true;
        if (Look(place.From, 0, only: only, margin: Beside) is not { } p) return new Close(1f, []);
        var mine = Pixels(p, its);
        if (mine.Count == 0) return new Close(1f, []);

        // Half a pixel before its back, of the piece that back is of.
        var rooms = new List<float>();
        for (var n = 0; n < Samples; n++)
        {
            var i = mine[(int)((n + 0.5f) / Samples * mine.Count)];
            var piece = Pieces[p.Face[i]];
            rooms.Add(Winding(p.Place(i % p.Width, i / p.Width, p.Depth[i] + p.Pixel * 0.5f), f => Pieces[f] == piece));
        }
        rooms.Sort();

        var (around, seen) = (new Dictionary<int, int>(), new HashSet<int>(mine));
        foreach (var i in mine)
            for (var y = Math.Max(p.Part.FromY, i / p.Width - Beside); y <= Math.Min(p.Part.ToY, i / p.Width + Beside); y++)
                for (var x = Math.Max(p.Part.FromX, i % p.Width - Beside); x <= Math.Min(p.Part.ToX, i % p.Width + Beside); x++)
                    if (seen.Add(y * p.Width + x) && p.Face[y * p.Width + x] is >= 0 and var face) CollectionsMarshal.GetValueRefOrAddDefault(around, face, out _)++;
        return new Close(rooms[rooms.Count / 2], [.. around.Select(a => (a.Key, a.Value)).OrderByDescending(a => a.Value)]);
    }

    // The backs that this mesh, as it was, shows from the same side within reach of where the other shows that place's
    // (square units).
    public float Near(MeshBacks other, MeshBackPlace place, float reach) => Near(other, place.From, place.Faces, reach);

    public float Near(MeshBacks other, Vector3 from, IReadOnlyCollection<int> faces, float reach)
    {
        if (other.Look(from, 0) is not { } now || Look(from, 0) is not { } was) return 0f;
        // A grid as wide as the reach over the picture: a back counts beside a cell that has some of the place.
        var cells = new Dictionary<(int, int), (float Low, float High)>();
        foreach (var i in Pixels(now, faces.ToHashSet()))
        {
            var (x, y, z) = (now.Left + i % now.Width * now.Pixel, now.Bottom + i / now.Width * now.Pixel, now.Depth[i]);
            var key = ((int)MathF.Floor(x / reach), (int)MathF.Floor(y / reach));
            cells[key] = cells.TryGetValue(key, out var c) ? (MathF.Min(c.Low, z), MathF.Max(c.High, z)) : (z, z);
        }
        var count = 0;
        var sure = Sure(was);
        for (var i = 0; i < was.Face.Length; i++)
        {
            if (!sure[i]) continue;
            var (x, y) = ((was.Left + i % was.Width * was.Pixel) / reach - 0.5f, (was.Bottom + i / was.Width * was.Pixel) / reach - 0.5f);
            var (cx, cy) = ((int)MathF.Floor(x), (int)MathF.Floor(y));
            for (var n = 0; n < 4; n++)
                if (cells.TryGetValue((cx + (n & 1), cy + (n >> 1)), out var c) && was.Depth[i] > c.Low - reach * 2f && was.Depth[i] < c.High + reach * 2f) { count++; break; }
        }
        return count * was.Pixel * was.Pixel;
    }

    // Each face's back as the view shows it that shows most of it (square units), from a few sides at a small size.
    public float[] Rough(IReadOnlyList<Vector3> eyes, int size)
    {
        var most = new float[_faceCount];
        var here = new int[_faceCount];
        var scratch = Scratch.Take();
        foreach (var eye in eyes)
        {
            if (Look(eye, size, scratch: scratch) is not { } p) continue;
            Array.Clear(here);
            for (var i = 0; i < p.Width * p.Height; i++) if (p.Back[i] && p.Face[i] >= 0) here[p.Face[i]]++;
            for (var f = 0; f < here.Length; f++) most[f] = MathF.Max(most[f], here[f] * p.Pixel * p.Pixel);
        }
        scratch.Done();
        return most;
    }

    private static List<int> Pixels(Picture p, HashSet<int> faces)
    {
        var found = new List<int>();
        for (var y = p.Part.FromY; y <= p.Part.ToY; y++)
            for (var i = y * p.Width + p.Part.FromX; i <= y * p.Width + p.Part.ToX; i++) if (p.Back[i] && faces.Contains(p.Face[i])) found.Add(i);
        return found;
    }
}
