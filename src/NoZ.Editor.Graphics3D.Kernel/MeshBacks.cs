//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The backs one sees: a mesh looked at from all round, and every place where the nearest surface
//  shows its back. The engine draws both sides of a face, so a hole or a face wound backwards is
//  never missing in a picture, only lit wrong; here it is found. What a mesh leaves open where
//  nobody sees it (a limb's end inside the body) is not a fault and not reported: open edges are
//  not counted, only looked through.
//
//    Look       every view (Views) drawn without perspective into a small depth buffer that keeps
//               the nearest front and the nearest back apart. A back counts where it is nearer
//               than every front, in blocks of 2 by 2 pixels, so that an edge's rounding is none.
//    Find       the faces whose back is seen, joined into places: over shared edges, and only
//               faces of one kind:
//                 Turned   its back is seen and its front hardly ever: wound backwards
//                 Sheet    both sides are seen about alike and it holds no room: one layer of cloth,
//                          a leaf, a fin
//                 Hole     its front is seen as it should be, its back through an opening
//               and for each place how much is seen in the view that shows most of it, a view from
//               below only where no other shows it.
//
//               With sights (where the game's camera can be) a place is measured as it is seen from them,
//               the largest in the picture first; one that only shows from elsewhere is kept apart (Hidden).
//
//    Against    the edges of two faces that both run the same way along it: one of the two is wound
//               backwards, seen or not.
//
//  Positions are the pose's: a caller that skins them first looks at that pose.
//  What a place is, looked at closely: MeshBacks.Places.cs.
//

using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace NoZ.Editor.Graphics3D;

public enum MeshBackKind { Hole, Turned, Sheet }

public sealed class MeshBackPlace
{
    public MeshBackKind Kind;
    public Vector3 At;                  // the middle of what is seen of it, in the view that shows most
    public float Area;                  // seen there, in square units of the mesh
    public float Share;                 // with sights: its area in the picture, whose height is 1
    public bool Hidden;                 // with sights: none of them shows it
    public Vector3 From;                // that view: towards the eye
    public bool OnlyFromBelow;          // no view from the horizon up shows it
    public int Views;                   // how many show it
    public List<int> Faces = [];
}

public sealed partial class MeshBacks
{
    // Rings of twelve views at these heights (degrees), and one from above and one from below.
    private static readonly float[] Heights = [-60f, -25f, 0f, 25f, 60f];
    private const int Around = 12;
    // Pixels over the mesh's box from corner to corner, more on a big one (a pixel PixelMost wide,
    // until SizeMost of them don't reach). A gap under two pixels isn't seen.
    private const int SizeLeast = 640, SizeMost = 2000;
    private const float PixelMost = 0.01f;
    private const int PixelsLeast = 10;                     // a place of fewer is the raster's, not the mesh's (1 cm2 on a 2 m mesh)
    private const float TurnedShare = 0.1f;                 // front seen at most this share of its back
    private const float SheetShare = 0.35f;                 // the lesser side at least this share of the greater
    private const float SheetRoom = 0.01f;                  // its volume over its area to the 3/2 (a cube 0.068, a flat sheet 0)

    public static readonly Vector3[] Views = MakeViews();

    // A direction towards an eye, and how much of the picture's height a unit of the mesh takes from there.
    public readonly record struct Sight(Vector3 From, float Scale);

    private readonly Vector3[] _positions;
    private readonly int[] _corners;
    private readonly int[] _faces;
    private readonly int _faceCount;
    private readonly int[] _used;                           // the positions that some corner is at
    private Dictionary<(int, int), List<(int Face, bool Up)>>? _edges;

    // After Find with sights: the faces that one of them shows, front or back.
    public bool[] Shown { get; private set; } = [];

    // Triangles as corners in positions, three a triangle, and the face each came from.
    public MeshBacks(Vector3[] positions, int[] corners, int[] faces)
    {
        if (corners.Length != faces.Length * 3) throw new ArgumentException("three corners a triangle", nameof(corners));
        (_positions, _corners, _faces) = (positions, corners, faces);
        foreach (var f in faces) _faceCount = Math.Max(_faceCount, f + 1);
        var at = new bool[positions.Length];
        foreach (var corner in corners) at[corner] = true;
        _used = [.. Enumerable.Range(0, at.Length).Where(i => at[i])];
    }

    private static Vector3[] MakeViews()
    {
        var views = new List<Vector3> { Vector3.UnitY, -Vector3.UnitY };
        foreach (var height in Heights)
            for (var i = 0; i < Around; i++)
            {
                // Off the axes: a view along a wall sees neither side of it.
                var (turn, up) = ((i * 360f / Around + 7f) * MathF.PI / 180f, height * MathF.PI / 180f);
                views.Add(new Vector3(MathF.Sin(turn) * MathF.Cos(up), MathF.Sin(up), MathF.Cos(turn) * MathF.Cos(up)));
            }
        return [.. views];
    }

    // What one view sees: a pixel's nearest face, -1 none; Back, that its back is what is seen.
    public sealed class Picture
    {
        public int Width, Height;
        public float Pixel;                                 // its side, in units of the mesh
        public Vector3 Right, Up, Eye;                      // Eye: towards the eye
        public float Left, Bottom;
        public int[] Face = [];
        public bool[] Back = [];
        public float[] Depth = [];                          // along Eye, greater is nearer
        internal (int FromX, int FromY, int ToX, int ToY) Part;     // what of it is drawn

        // How many pixels show each face's front, by the face's number.
        public int[] Fronts(int faces)
        {
            var fronts = new int[faces];
            for (var i = 0; i < Width * Height; i++) if (Face[i] >= 0 && !Back[i]) fronts[Face[i]]++;
            return fronts;
        }

        public Vector3 Place(float x, float y, float depth) => Right * (Left + (x + 0.5f) * Pixel) + Up * (Bottom + (y + 0.5f) * Pixel) + Eye * depth;
    }

    // What one view after another is drawn into, a thread's own: they are large, and new ones cost more than the drawing.
    public sealed class Scratch
    {
        internal float[] Front = [], Behind = [];
        internal int[] FrontFace = [], BackFace = [];
        internal bool[] Back = [], Sure = [];
        internal Vector3[] Flat = [];

        internal void Hold(int count)
        {
            if (Front.Length >= count) return;
            (Front, Behind, FrontFace, BackFace, Back, Sure) = (new float[count], new float[count], new int[count], new int[count], new bool[count], new bool[count]);
        }
    }

    // at, reach: only what lies that near a place, for a close picture; else the whole mesh. scratch: the picture is drawn
    // into it, its arrays may be longer than it has pixels, and it is gone with the next one.
    // only: nothing but the part of the picture where these faces may be is drawn, and Part says which.
    private Picture? Look(Vector3 eye, int size, Vector3 at = default, float reach = 0f, Scratch? scratch = null, bool[]? only = null)
    {
        var right = Vector3.Normalize(Vector3.Cross(MathF.Abs(eye.Y) > 0.99f ? Vector3.UnitZ : Vector3.UnitY, eye));
        var up = Vector3.Cross(eye, right);
        var (minX, minY, maxX, maxY) = (float.MaxValue, float.MaxValue, float.MinValue, float.MinValue);
        var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        // Each place on the picture's own axes, once for all the triangles that meet there.
        // For a close picture only those of the triangles that reach into it.
        var bunches = reach > 0f && only == null ? Bunches() : null;
        var flat = bunches != null ? [] : scratch?.Flat is { } held && held.Length >= _positions.Length ? held : new Vector3[_positions.Length];
        if (scratch != null && bunches == null) scratch.Flat = flat;
        if (bunches != null) (min, max) = (_low, _high);
        else foreach (var i in _used)
        {
            var p = _positions[i];
            (min, max) = (Vector3.Min(min, p), Vector3.Max(max, p));
            var (x, y) = (Vector3.Dot(p, right), Vector3.Dot(p, up));
            flat[i] = new Vector3(x, y, Vector3.Dot(p, eye));
            (minX, minY, maxX, maxY) = (MathF.Min(minX, x), MathF.Min(minY, y), MathF.Max(maxX, x), MathF.Max(maxY, y));
        }
        var longest = (max - min).Length();
        if (!(longest > 0f)) return null;
        if (size == 0) size = Math.Clamp((int)(longest / PixelMost), SizeLeast, SizeMost);
        var near = longest * 2e-4f;
        if (reach > 0f)
        {
            var (x, y) = (Vector3.Dot(at, right), Vector3.Dot(at, up));
            (minX, minY, maxX, maxY, longest) = (x - reach, y - reach, x + reach, y + reach, reach * 2f);
        }
        var pixel = longest / size;
        var picture = new Picture
        {
            Pixel = pixel, Right = right, Up = up, Eye = eye, Left = minX - pixel * 2f, Bottom = minY - pixel * 2f,
            Width = (int)((maxX - minX) / pixel) + 5, Height = (int)((maxY - minY) / pixel) + 5,
        };
        var count = picture.Width * picture.Height;
        scratch ??= new Scratch();
        scratch.Hold(count);
        var (front, back, frontFace, backFace) = (scratch.Front, scratch.Behind, scratch.FrontFace, scratch.BackFace);
        if (bunches == null) foreach (var i in _used) (flat[i].X, flat[i].Y) = ((flat[i].X - picture.Left) / pixel - 0.5f, (flat[i].Y - picture.Bottom) / pixel - 0.5f);
        Vector3 Flat(int corner)
        {
            var p = _positions[_corners[corner]];
            return new Vector3((Vector3.Dot(p, right) - picture.Left) / pixel - 0.5f, (Vector3.Dot(p, up) - picture.Bottom) / pixel - 0.5f, Vector3.Dot(p, eye));
        }
        var (across, along) = (Vector3.Dot(at, right), Vector3.Dot(at, up));
        var steps = Vector256.Create(0f, 1f, 2f, 3f, 4f, 5f, 6f, 7f);
        var (fromX, fromY, toX, toY) = only == null ? (0, 0, picture.Width - 1, picture.Height - 1) : PartOf(only, flat, picture);
        picture.Part = (fromX, fromY, toX, toY);
        for (var y = fromY; y <= toY && toX >= fromX; y++)
        {
            var (row, wide) = (y * picture.Width + fromX, toX - fromX + 1);
            Array.Fill(front, float.MinValue, row, wide);
            Array.Fill(back, float.MinValue, row, wide);
            Array.Fill(frontFace, -1, row, wide);
            Array.Fill(backFace, -1, row, wide);
        }

        for (var t = 0; t < _faces.Length; t++)
        {
            if (bunches != null && t % Bunch == 0)
            {
                var (middle, wide) = bunches[t / Bunch];
                wide += reach + pixel * 6f;
                if (MathF.Abs(Vector3.Dot(middle, right) - across) > wide || MathF.Abs(Vector3.Dot(middle, up) - along) > wide) { t += Bunch - 1; continue; }
            }
            var (a, b, c) = bunches != null ? (Flat(t * 3), Flat(t * 3 + 1), Flat(t * 3 + 2)) : (flat[_corners[t * 3]], flat[_corners[t * 3 + 1]], flat[_corners[t * 3 + 2]]);
            var (ax, ay, za, bx, by, zb, cx, cy, zc) = (a.X, a.Y, a.Z, b.X, b.Y, b.Z, c.X, c.Y, c.Z);
            var area = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
            if (MathF.Abs(area) < 1e-6f) continue;
            var (depth, face) = area > 0f ? (front, frontFace) : (back, backFace);
            var x0 = Math.Max(fromX, (int)MathF.Ceiling(MathF.Min(ax, MathF.Min(bx, cx))));
            var x1 = Math.Min(toX, (int)MathF.Floor(MathF.Max(ax, MathF.Max(bx, cx))));
            var y0 = Math.Max(fromY, (int)MathF.Ceiling(MathF.Min(ay, MathF.Min(by, cy))));
            var y1 = Math.Min(toY, (int)MathF.Floor(MathF.Max(ay, MathF.Max(by, cy))));
            var scale = 1f / area;
            var its = _faces[t];
            for (var y = y0; y <= y1; y++)
            {
                var (dya, dyb, dyc, x) = (ay - y, by - y, cy - y, x0);
                // Eight at a time as long as there are so many: the same sums, so the same picture.
                for (; Vector256.IsHardwareAccelerated && x + 7 <= x1; x += 8)
                {
                    var xs = Vector256.Create((float)x) + steps;
                    var was = ((Vector256.Create(bx) - xs) * dyc - (Vector256.Create(cx) - xs) * dyb) * scale;
                    var wbs = ((Vector256.Create(cx) - xs) * dya - (Vector256.Create(ax) - xs) * dyc) * scale;
                    var wcs = Vector256<float>.One - was - wbs;
                    var least = Vector256.Create(-1e-5f);
                    var inside = Vector256.GreaterThanOrEqual(was, least) & Vector256.GreaterThanOrEqual(wbs, least) & Vector256.GreaterThanOrEqual(wcs, least);
                    if (inside == Vector256<float>.Zero) continue;
                    var i = y * picture.Width + x;
                    var zs = was * za + wbs * zb + wcs * zc;
                    var had = Vector256.Create<float>(depth.AsSpan(i, 8));
                    var nearer = inside & Vector256.GreaterThan(zs, had);
                    Vector256.ConditionalSelect(nearer, zs, had).CopyTo(depth.AsSpan(i, 8));
                    Vector256.ConditionalSelect(nearer.AsInt32(), Vector256.Create(its), Vector256.Create<int>(face.AsSpan(i, 8))).CopyTo(face.AsSpan(i, 8));
                }
                for (; x <= x1; x++)
                {
                    var wa = ((bx - x) * dyc - dyb * (cx - x)) * scale;
                    var wb = ((cx - x) * dya - dyc * (ax - x)) * scale;
                    var wc = 1f - wa - wb;
                    if (wa < -1e-5f || wb < -1e-5f || wc < -1e-5f) continue;
                    var z = za * wa + zb * wb + zc * wc;
                    var i = y * picture.Width + x;
                    if (z <= depth[i]) continue;
                    depth[i] = z;
                    face[i] = its;
                }
            }
        }

        // Two layers on one another (a cloth's inside and outside) are its front.
        (picture.Face, picture.Back, picture.Depth) = (frontFace, scratch.Back, front);
        for (var y = fromY; y <= toY && toX >= fromX; y++)
        {
            Array.Clear(scratch.Back, y * picture.Width + fromX, toX - fromX + 1);
            for (var i = y * picture.Width + fromX; i <= y * picture.Width + toX; i++)
            {
                if (backFace[i] < 0 || back[i] <= front[i] + near) continue;
                (picture.Face[i], picture.Back[i], picture.Depth[i]) = (backFace[i], true, back[i]);
            }
        }
        return picture;
    }

    // Of so many triangles one after the other the ball they are in, a little wide; and the box of all.
    private const int Bunch = 16;
    private (Vector3 Middle, float Reach)[]? _bunches;
    private Vector3 _low, _high;

    private (Vector3 Middle, float Reach)[] Bunches()
    {
        if (Volatile.Read(ref _bunches) is { } has) return has;
        var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        foreach (var i in _used) (min, max) = (Vector3.Min(min, _positions[i]), Vector3.Max(max, _positions[i]));
        (_low, _high) = (min, max);
        var bunches = new (Vector3, float)[(_faces.Length + Bunch - 1) / Bunch];
        for (var b = 0; b < bunches.Length; b++)
        {
            var its = _corners.AsSpan(b * Bunch * 3, Math.Min(Bunch, _faces.Length - b * Bunch) * 3);
            var (low, high) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
            foreach (var i in its) (low, high) = (Vector3.Min(low, _positions[i]), Vector3.Max(high, _positions[i]));
            bunches[b] = ((low + high) / 2f, (high - low).Length() * 0.501f + (max - min).Length() * 1e-5f);
        }
        Volatile.Write(ref _bunches, bunches);
        return bunches;
    }

    // The pixels some of these faces may take.
    private (int FromX, int FromY, int ToX, int ToY) PartOf(bool[] only, Vector3[] flat, Picture picture)
    {
        var (low, high) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        for (var t = 0; t < _faces.Length; t++)
            if (_faces[t] < only.Length && only[_faces[t]])
                for (var e = 0; e < 3; e++) (low, high) = (Vector3.Min(low, flat[_corners[t * 3 + e]]), Vector3.Max(high, flat[_corners[t * 3 + e]]));
        if (low.X > high.X) return (0, 0, -1, -1);
        return (Math.Max(0, (int)MathF.Ceiling(low.X)), Math.Max(0, (int)MathF.Ceiling(low.Y)), Math.Min(picture.Width - 1, (int)MathF.Floor(high.X)), Math.Min(picture.Height - 1, (int)MathF.Floor(high.Y)));
    }

    // From each of these sides, how many pixels show each of these faces' fronts in a picture of the whole, and how wide a pixel is there:
    // the same numbers as Draw's, with nothing drawn where none of the faces is. most: how many at a time.
    public (int[] Fronts, float Pixel)[] Fronts(IReadOnlyList<Vector3> eyes, bool[] of, int most, int size = 0)
    {
        var all = new (int[] Fronts, float Pixel)[eyes.Count];
        Parallel.For(0, all.Length, new ParallelOptions { MaxDegreeOfParallelism = most }, () => new Scratch(), (v, state, scratch) =>
        {
            var fronts = new int[_faceCount];
            all[v] = (fronts, 0f);
            if (Look(eyes[v], size, scratch: scratch, only: of) is not { } p) return scratch;
            for (var y = p.Part.FromY; y <= p.Part.ToY; y++)
                for (var i = y * p.Width + p.Part.FromX; i <= y * p.Width + p.Part.ToX; i++)
                    if (p.Face[i] >= 0 && !p.Back[i] && p.Face[i] < of.Length && of[p.Face[i]]) fronts[p.Face[i]]++;
            all[v] = (fronts, p.Pixel);
            return scratch;
        }, _ => { });
        return all;
    }

    // One view for a picture, at any size: the whole mesh, or what lies within reach of a place.
    public Picture? Draw(Vector3 eye, int size) => Look(eye, size);
    // into: for many one after the other. The picture is gone with the next one, and its arrays may be longer than it has pixels.
    public Picture? Draw(Vector3 eye, int size, Vector3 at, float reach, Scratch? into = null) => Look(eye, size, at, reach, into);

    // What a view shows of one face's back: pixels, and their middle.
    private readonly record struct Seen(int Face, int Pixels, Vector3 Middle);

    // least: a place smaller than this in every view (square units), or than PixelsLeast, is left out. threads: how many
    // views at a time, 0 for half the processors. sights: where it is looked at from; none: from any side.
    public List<MeshBackPlace> Find(float least, int threads = 0, IReadOnlyList<Sight>? sights = null)
    {
        // What a face is (hole, turned, sheet) is told by the views all round, wherever the eye may be.
        sights ??= [];
        var eyes = Views.Concat(sights.Select(s => s.From)).ToArray();
        var views = new Seen[eyes.Length][];
        var (fronts, backs, shows) = (new long[_faceCount], new long[_faceCount], new bool[_faceCount]);
        var area = 0.0;                                     // a pixel's: every view has the same
        Shown = new bool[_faceCount];
        // A view's picture is dropped once counted: all of a big mesh's together would be gigabytes.
        Parallel.For(0, eyes.Length, new ParallelOptions { MaxDegreeOfParallelism = threads > 0 ? threads : Math.Max(1, Environment.ProcessorCount / 2) }, () => new Scratch(), (v, state, scratch) =>
        {
            views[v] = [];
            if (Look(eyes[v], 0, scratch: scratch) is not { } p) return scratch;
            var sure = Sure(p, scratch.Sure);
            var front = new int[_faceCount];
            var back = new Dictionary<int, (int Pixels, long X, long Y, double Depth)>();
            for (var y = 0; y < p.Height; y++)
                for (var x = 0; x < p.Width; x++)
                {
                    var i = y * p.Width + x;
                    if (p.Face[i] < 0) continue;
                    if (!p.Back[i]) { front[p.Face[i]]++; continue; }
                    if (!sure[i]) continue;
                    ref var sum = ref CollectionsMarshal.GetValueRefOrAddDefault(back, p.Face[i], out _);
                    sum = (sum.Pixels + 1, sum.X + x, sum.Y + y, sum.Depth + p.Depth[i]);
                }
            views[v] = [.. back.Select(b => new Seen(b.Key, b.Value.Pixels, p.Place((float)((double)b.Value.X / b.Value.Pixels),
                (float)((double)b.Value.Y / b.Value.Pixels), (float)(b.Value.Depth / b.Value.Pixels))))];
            lock (views)
            {
                area = (double)p.Pixel * p.Pixel;
                foreach (var seen in views[v]) shows[seen.Face] = true;
                if (v >= Views.Length)
                {
                    foreach (var f in p.Face.AsSpan(0, p.Width * p.Height)) if (f >= 0) Shown[f] = true;
                    return scratch;
                }
                for (var f = 0; f < _faceCount; f++) fronts[f] += front[f];
                foreach (var seen in views[v]) backs[seen.Face] += seen.Pixels;
            }
            return scratch;
        }, _ => { });

        // A piece's kind, by all its faces together: a small face is seen too seldom to say. The
        // pieces: faces joined over edges that they run along in opposite ways (one winding).
        var kinds = new MeshBackKind[_faceCount];
        var shells = Join((_, _) => true, sameWay: true);
        var (shellFront, shellBack) = (new long[_faceCount], new long[_faceCount]);
        for (var f = 0; f < _faceCount; f++)
        {
            shellFront[shells[f]] += fronts[f];
            shellBack[shells[f]] += backs[f];
        }
        var room = Room(shells);
        for (var f = 0; f < _faceCount; f++)
        {
            var (front, back) = (shellFront[shells[f]], shellBack[shells[f]]);
            kinds[f] = front <= back * TurnedShare ? MeshBackKind.Turned
                : Math.Min(front, back) >= Math.Max(front, back) * SheetShare && room[shells[f]] < SheetRoom ? MeshBackKind.Sheet : MeshBackKind.Hole;
        }

        var places = Join((a, b) => shows[a] && shows[b] && kinds[a] == kinds[b], sameWay: false);
        var found = new Dictionary<int, MeshBackPlace>();
        for (var f = 0; f < _faceCount; f++)
        {
            if (!shows[f]) continue;
            if (!found.TryGetValue(places[f], out var place)) found[places[f]] = place = new MeshBackPlace { Kind = kinds[f], OnlyFromBelow = true, Hidden = sights.Count > 0 };
            place.Faces.Add(f);
        }
        var shown = new Dictionary<int, (int Pixels, Vector3 Sum)>();
        for (var v = 0; v < views.Length; v++)
        {
            shown.Clear();
            foreach (var seen in views[v])
            {
                var (pixels, sum) = shown.GetValueOrDefault(places[seen.Face]);
                shown[places[seen.Face]] = (pixels + seen.Pixels, sum + seen.Middle * seen.Pixels);
            }
            foreach (var (key, (pixels, sum)) in shown)
            {
                var (place, size) = (found[key], (float)(pixels * area));
                if (pixels < PixelsLeast || size < least) continue;
                if (v >= Views.Length)
                {
                    var share = size * sights[v - Views.Length].Scale * sights[v - Views.Length].Scale;
                    if (place.Hidden) (place.Hidden, place.OnlyFromBelow, place.Views) = (false, false, 0);
                    place.Views++;
                    if (share <= place.Share) continue;
                    (place.Share, place.Area, place.At, place.From) = (share, size, sum / pixels, eyes[v]);
                    continue;
                }
                place.Views++;
                var below = Views[v].Y < -0.01f;
                if (below && !place.OnlyFromBelow) continue;
                if (!below && place.OnlyFromBelow) (place.OnlyFromBelow, place.Area) = (false, 0f);
                if (size <= place.Area) continue;
                (place.Area, place.At, place.From) = (size, sum / pixels, Views[v]);
            }
        }
        return [.. found.Values.Where(p => p.Views > 0).OrderBy(p => p.Hidden).ThenBy(p => p.OnlyFromBelow).ThenByDescending(p => p.Share).ThenByDescending(p => p.Area)];
    }

    // How much room each piece holds, open or not: its volume about its middle, over its area's 3/2.
    private float[] Room(int[] pieces)
    {
        var (area, middle, volume) = (new float[_faceCount], new Vector3[_faceCount], new float[_faceCount]);
        for (var pass = 0; pass < 2; pass++)
            for (var t = 0; t < _faces.Length; t++)
            {
                var piece = pieces[_faces[t]];
                var (a, b, c) = (_positions[_corners[t * 3]], _positions[_corners[t * 3 + 1]], _positions[_corners[t * 3 + 2]]);
                if (pass == 0)
                {
                    var size = Vector3.Cross(b - a, c - a).Length() / 2f;
                    area[piece] += size;
                    middle[piece] += (a + b + c) / 3f * size;
                    continue;
                }
                var m = middle[piece] / MathF.Max(area[piece], 1e-20f);
                volume[piece] += Vector3.Dot(a - m, Vector3.Cross(b - m, c - m)) / 6f;
            }
        for (var i = 0; i < volume.Length; i++) volume[i] = area[i] > 0f ? MathF.Abs(volume[i]) / MathF.Pow(area[i], 1.5f) : 0f;
        return volume;
    }

    // The backs that stand in a block of 2 by 2.
    private static bool[] Sure(Picture p, bool[]? into = null)
    {
        var count = p.Width * p.Height;
        var sure = into ?? new bool[count];
        Array.Clear(sure, 0, count);
        for (var y = 0; y + 1 < p.Height; y++)
            for (var x = 0; x + 1 < p.Width; x++)
            {
                var i = y * p.Width + x;
                if (p.Back[i] && p.Back[i + 1] && p.Back[i + p.Width] && p.Back[i + p.Width + 1])
                    sure[i] = sure[i + 1] = sure[i + p.Width] = sure[i + p.Width + 1] = true;
            }
        return sure;
    }

    // Faces joined over the edges they share (corners at one place are one corner), where `join`
    // says so; sameWay: only over an edge that the two run along in opposite ways, as neighbours
    // of one winding do. A face's number is its piece's.
    private int[] Join(Func<int, int, bool> join, bool sameWay)
    {
        var parent = new int[_faceCount];
        for (var i = 0; i < parent.Length; i++) parent[i] = i;
        foreach (var list in Edges().Values)
            // An edge of three and more faces is where pieces meet, not one winding.
            for (var i = 1; (!sameWay || list.Count == 2) && i < list.Count; i++)
                for (var j = 0; j < i; j++)
                    if ((!sameWay || list[i].Up != list[j].Up) && join(list[i].Face, list[j].Face)) parent[Root(list[i].Face)] = Root(list[j].Face);
        for (var i = 0; i < parent.Length; i++) parent[i] = Root(i);
        return parent;

        int Root(int f)
        {
            while (parent[f] != f) f = parent[f] = parent[parent[f]];
            return f;
        }
    }

    public List<(Vector3 At, int A, int B)> Against()
    {
        var found = new List<(Vector3, int, int)>();
        foreach (var ((a, b), list) in Edges())
            if (list.Count == 2 && list[0].Up == list[1].Up && list[0].Face != list[1].Face)
                found.Add(((_positions[a] + _positions[b]) / 2f, list[0].Face, list[1].Face));
        return found;
    }

    // The faces of each edge, and which way each runs along it. Corners at one place are one.
    private Dictionary<(int, int), List<(int Face, bool Up)>> Edges()
    {
        if (_edges != null) return _edges;
        var place = new Dictionary<Vector3, int>();
        var at = new int[_positions.Length];
        for (var i = 0; i < at.Length; i++)
            at[i] = place.TryGetValue(_positions[i], out var same) ? same : place[_positions[i]] = i;
        var edges = new Dictionary<(int, int), List<(int Face, bool Up)>>();
        for (var t = 0; t < _faces.Length; t++)
            for (var k = 0; k < 3; k++)
            {
                var (a, b) = (at[_corners[t * 3 + k]], at[_corners[t * 3 + (k + 1) % 3]]);
                if (a == b) continue;
                var key = a < b ? (a, b) : (b, a);
                if (!edges.TryGetValue(key, out var list)) edges[key] = list = [];
                list.Add((_faces[t], a < b));
            }
        return _edges = edges;
    }
}
