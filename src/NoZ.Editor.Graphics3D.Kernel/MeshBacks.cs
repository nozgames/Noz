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

    private MeshBacks(Vector3[] positions, int[] corners, int[] faces, int count, int[] used) => (_positions, _corners, _faces, _faceCount, _used) = (positions, corners, faces, count, used);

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
        public (int FromX, int FromY, int ToX, int ToY) Part;       // what of it is drawn
        public float Near, Least, Most;                     // a back so much nearer than a front is seen; with any limit between these two the picture is the same
        internal Frame Frame;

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
        private bool[] _marks = [];

        // So many, none set.
        internal bool[] Marks(int count)
        {
            if (_marks.Length < count) _marks = new bool[count];
            else Array.Clear(_marks, 0, count);
            return _marks;
        }

        internal void Hold(int count)
        {
            if (Front.Length >= count) return;
            (Front, Behind, FrontFace, BackFace, Back, Sure) = (new float[count], new float[count], new int[count], new int[count], new bool[count], new bool[count]);
        }

        // One that nobody draws into, for a while: given back with Done it is the next one's. What was drawn into it is gone then.
        private const int Most = 16, Large = 1 << 20;
        private static readonly System.Collections.Concurrent.ConcurrentBag<Scratch> Free = [];
        public static Scratch Take() => Free.TryTake(out var one) ? one : new Scratch();
        public void Done() { if (Front.Length <= Large && Free.Count < Most) Free.Add(this); }
    }

    // at, reach: only what lies that near a place, for a close picture; else the whole mesh. scratch: the picture is drawn
    // into it, its arrays may be longer than it has pixels, and it is gone with the next one.
    // only: nothing but the part of the picture where these faces may be is drawn, with so many pixels round it, and Part says which.
    // part: this part of the picture that frame is of, and nothing else.
    // reached: nothing is drawn; it gets every triangle that would write into the part, in their order.
    private Picture? Look(Vector3 eye, int size, Vector3 at = default, float reach = 0f, Scratch? scratch = null, bool[]? only = null, int margin = 0, (Frame Of, (int FromX, int FromY, int ToX, int ToY) Its)? part = null, List<int>? reached = null)
    {
        var right = Vector3.Normalize(Vector3.Cross(MathF.Abs(eye.Y) > 0.99f ? Vector3.UnitZ : Vector3.UnitY, eye));
        var up = Vector3.Cross(eye, right);
        var (minX, minY, maxX, maxY) = (float.MaxValue, float.MaxValue, float.MinValue, float.MinValue);
        // For a part, or a close picture, only the triangles that reach into it.
        Bunches();
        var packs = Packs();
        var some = reach > 0f || only != null || part != null;
        if (reach <= 0f && part == null) ((minX, maxX), (minY, maxY)) = (Along(packs, right), Along(packs, up));
        var longest = (_high - _low).Length();
        if (!(longest > 0f)) return null;
        // The common size, that states of a mesh are held against each other in.
        var common = size == 0 && reach <= 0f && part == null;
        if (size == 0)
        {
            longest = Stepped(longest);
            size = Math.Clamp((int)(longest / PixelMost), SizeLeast, SizeMost);
        }
        var (near, spare) = (part?.Of.Near ?? longest * NearShare, longest * 1e-6f);
        if (reach > 0f)
        {
            var (x, y) = (Vector3.Dot(at, right), Vector3.Dot(at, up));
            (minX, minY, maxX, maxY, longest) = (x - reach, y - reach, x + reach, y + reach, reach * 2f);
        }
        var pixel = part?.Of.Pixel ?? longest / size;
        var picture = part is { Of: var its0 } ? new Picture { Pixel = pixel, Right = right, Up = up, Eye = eye, Left = its0.Left, Bottom = its0.Bottom, Width = its0.Width, Height = its0.Height } : new Picture
        {
            Pixel = pixel, Right = right, Up = up, Eye = eye, Left = minX - pixel * 2f, Bottom = minY - pixel * 2f,
            Width = (int)((maxX - minX) / pixel) + 5, Height = (int)((maxY - minY) / pixel) + 5,
        };
        picture.Frame = part?.Of ?? (common ? FrameOf(longest, minX, minY, maxX, maxY) : new Frame(picture.Left, picture.Bottom, pixel, near, picture.Width, picture.Height));
        (picture.Left, picture.Bottom, picture.Width, picture.Height) = (picture.Frame.Left, picture.Frame.Bottom, picture.Frame.Width, picture.Frame.Height);
        var count = picture.Width * picture.Height;
        scratch ??= new Scratch();
        if (reached == null) scratch.Hold(count);
        var (front, back, frontFace, backFace) = (scratch.Front, scratch.Behind, scratch.FrontFace, scratch.BackFace);
        var (fromX, fromY, toX, toY) = part?.Its ?? (only == null ? (0, 0, picture.Width - 1, picture.Height - 1) : PartOf(only, margin, picture));
        picture.Part = (fromX, fromY, toX, toY);
        for (var y = fromY; reached == null && y <= toY && toX >= fromX; y++)
        {
            var (row, wide) = (y * picture.Width + fromX, toX - fromX + 1);
            Array.Fill(front, float.MinValue, row, wide);
            Array.Fill(back, float.MinValue, row, wide);
            Array.Fill(frontFace, -1, row, wide);
            Array.Fill(backFace, -1, row, wide);
        }

        Raster(right, up, eye, picture.Frame, picture.Part, some, scratch, null, 0, reached);
        if (reached != null) return picture;
        // Two layers on one another (a cloth's inside and outside) are its front.
        (picture.Face, picture.Back, picture.Depth) = (frontFace, scratch.Back, front);
        var (under, above, unders) = (float.MinValue, float.MaxValue, Vector256.Create(float.MinValue));
        for (var y = fromY; y <= toY && toX >= fromX; y++)
        {
            Array.Clear(scratch.Back, y * picture.Width + fromX, toX - fromX + 1);
            for (var i = y * picture.Width + fromX; i <= y * picture.Width + toX; i++)
            {
                // Eight at a time where no back is seen, which is nearly everywhere.
                if (Vector256.IsHardwareAccelerated && i + 7 <= y * picture.Width + toX)
                {
                    var (there, of, before) = (Vector256.GreaterThanOrEqual(Vector256.Create<int>(backFace.AsSpan(i, 8)), Vector256<int>.Zero).AsSingle(), Vector256.Create<float>(back.AsSpan(i, 8)), Vector256.Create<float>(front.AsSpan(i, 8)));
                    if ((there & Vector256.GreaterThan(of, before + Vector256.Create(near))) == Vector256<float>.Zero)
                    {
                        unders = Vector256.Max(unders, Vector256.ConditionalSelect(there, of - before, unders));
                        i += 7;
                        continue;
                    }
                }
                if (backFace[i] < 0) continue;
                var over = back[i] - front[i];
                if (back[i] <= front[i] + near)
                {
                    under = MathF.Max(under, over);
                    continue;
                }
                above = MathF.Min(above, over);
                (picture.Face[i], picture.Back[i], picture.Depth[i]) = (backFace[i], true, back[i]);
            }
        }
        for (var k = 0; k < 8; k++) under = MathF.Max(under, unders[k]);
        (picture.Near, picture.Least, picture.Most) = (near, under + spare, above - spare);
        return picture;
    }

    // Its triangles into the part of a picture that is drawn, over what stands there; of two in one place the first is seen.
    // after, shared: where they are not all, but what comes to others drawn before: those have the numbers up to shared, and so many of them stand before each of these.
    // some: not all of them reach into it. reached: Look's.
    private void Raster(Vector3 right, Vector3 up, Vector3 eye, in Frame frame, (int FromX, int FromY, int ToX, int ToY) part, bool some, Scratch scratch, int[]? after, int shared, List<int>? reached = null)
    {
        var (bunches, packs, pixel) = (Bunches(), Packs(), frame.Pixel);
        var (fromX, fromY, toX, toY) = part;
        var (front, back, frontFace, backFace) = (scratch.Front, scratch.Behind, scratch.FrontFace, scratch.BackFace);
        var (steps, least) = (Vector256.Create(0f, 1f, 2f, 3f, 4f, 5f, 6f, 7f), Vector256.Create(-1e-5f));
        // Its middle and half its size as the mesh is measured, with pixels to spare for the rounding.
        var (across, along) = (frame.Left + (fromX + toX + 1) * 0.5f * pixel, frame.Bottom + (fromY + toY + 1) * 0.5f * pixel);
        var (halfX, halfY) = ((toX - fromX + 7) * 0.5f * pixel, (toY - fromY + 7) * 0.5f * pixel);

        // Eight triangles at a time as far as the box of pixels each may take; most of a whole mesh have none.
        var (rights, ups, eyes) = (new Wide(right), new Wide(up), new Wide(eye));
        var (lefts, bottoms, pixels, half) = (Vector256.Create(frame.Left), Vector256.Create(frame.Bottom), Vector256.Create(pixel), Vector256.Create(0.5f));
        var (fromXs, fromYs, toXs, toYs) = (Vector256.Create(fromX), Vector256.Create(fromY), Vector256.Create(toX), Vector256.Create(toY));
        Span<float> put = stackalloc float[10 * 8];
        Span<int> box = stackalloc int[4 * 8];
        var width = frame.Width;
        for (var pack = 0; pack < packs.Length / Pack; pack++)
        {
            if (some && pack % (Bunch / 8) == 0)
            {
                var (middle, round) = bunches[pack / (Bunch / 8)];
                if (MathF.Abs(Vector3.Dot(middle, right) - across) > halfX + round || MathF.Abs(Vector3.Dot(middle, up) - along) > halfY + round) { pack += Bunch / 8 - 1; continue; }
            }
            var corners = packs.AsSpan(pack * Pack, Pack);
            var (pa, pb, pc) = (new Wide(corners), new Wide(corners[24..]), new Wide(corners[48..]));
            var (axw, bxw, cxw) = ((pa.Dot(rights) - lefts) / pixels - half, (pb.Dot(rights) - lefts) / pixels - half, (pc.Dot(rights) - lefts) / pixels - half);
            var (ayw, byw, cyw) = ((pa.Dot(ups) - bottoms) / pixels - half, (pb.Dot(ups) - bottoms) / pixels - half, (pc.Dot(ups) - bottoms) / pixels - half);
            var areas = (bxw - axw) * (cyw - ayw) - (byw - ayw) * (cxw - axw);
            var x0s = Vector256.Max(fromXs, Vector256.ConvertToInt32(Vector256.Ceiling(Vector256.Min(axw, Vector256.Min(bxw, cxw)))));
            var x1s = Vector256.Min(toXs, Vector256.ConvertToInt32(Vector256.Floor(Vector256.Max(axw, Vector256.Max(bxw, cxw)))));
            var y0s = Vector256.Max(fromYs, Vector256.ConvertToInt32(Vector256.Ceiling(Vector256.Min(ayw, Vector256.Min(byw, cyw)))));
            var y1s = Vector256.Min(toYs, Vector256.ConvertToInt32(Vector256.Floor(Vector256.Max(ayw, Vector256.Max(byw, cyw)))));
            var drawn = Vector256.GreaterThanOrEqual(Vector256.Abs(areas), Vector256.Create(1e-6f)).AsInt32() & Vector256.LessThanOrEqual(x0s, x1s) & Vector256.LessThanOrEqual(y0s, y1s);
            var which = drawn.ExtractMostSignificantBits();
            if (which == 0) continue;
            if (reached != null)
            {
                for (; which != 0; which &= which - 1) reached.Add(pack * 8 + BitOperations.TrailingZeroCount(which));
                continue;
            }
            axw.CopyTo(put); ayw.CopyTo(put[8..]); pa.Dot(eyes).CopyTo(put[16..]);
            bxw.CopyTo(put[24..]); byw.CopyTo(put[32..]); pb.Dot(eyes).CopyTo(put[40..]);
            cxw.CopyTo(put[48..]); cyw.CopyTo(put[56..]); pc.Dot(eyes).CopyTo(put[64..]);
            areas.CopyTo(put[72..]);
            x0s.CopyTo(box); x1s.CopyTo(box[8..]); y0s.CopyTo(box[16..]); y1s.CopyTo(box[24..]);
            for (; which != 0; which &= which - 1)
            {
                var n = BitOperations.TrailingZeroCount(which);
                var (ax, ay, za, bx, by, zb, cx, cy, zc) = (put[n], put[8 + n], put[16 + n], put[24 + n], put[32 + n], put[40 + n], put[48 + n], put[56 + n], put[64 + n]);
                var (x0, x1, y0, y1, area) = (box[n], box[8 + n], box[16 + n], box[24 + n], put[72 + n]);
                var (depth, face) = area > 0f ? (front, frontFace) : (back, backFace);
                var (scale, its, place) = (1f / area, _faces[pack * 8 + n], after?[pack * 8 + n] ?? 0);
                var (axs, bxs, cxs, last) = (Vector256.Create(ax), Vector256.Create(bx), Vector256.Create(cx), Vector256.Create((float)x1));
                var x = x0;
                // Columns of eight: the same sums as one by one, so the same picture. Past the row's end they are left as they are; most triangles are not eight wide.
                for (; Vector256.IsHardwareAccelerated && x <= x1 && y1 * width + x + 8 <= depth.Length; x += 8)
                {
                    var xs = Vector256.Create((float)x) + steps;
                    var (dxa, dxb, dxc, within) = (axs - xs, bxs - xs, cxs - xs, Vector256.LessThanOrEqual(xs, last));
                    ref var depths = ref MemoryMarshal.GetArrayDataReference(depth);
                    ref var faces = ref MemoryMarshal.GetArrayDataReference(face);
                    var i = (nuint)(y0 * width + x);
                    for (var y = y0; y <= y1; y++, i += (nuint)width)
                    {
                        var (dya, dyb, dyc) = (ay - y, by - y, cy - y);
                        var was = (dxb * dyc - dxc * dyb) * scale;
                        var wbs = (dxc * dya - dxa * dyc) * scale;
                        var wcs = Vector256<float>.One - was - wbs;
                        var had = Vector256.LoadUnsafe(ref depths, i);
                        var zs = was * za + wbs * zb + wcs * zc;
                        var nearer = within & Vector256.GreaterThanOrEqual(was, least) & Vector256.GreaterThanOrEqual(wbs, least) & Vector256.GreaterThanOrEqual(wcs, least);
                        var over = Vector256.GreaterThan(zs, had);
                        if (after != null)
                        {
                            var whose = Vector256.LoadUnsafe(ref faces, i);
                            over |= Vector256.Equals(zs, had) & (Vector256.GreaterThanOrEqual(whose, Vector256.Create(place)) & Vector256.LessThan(whose, Vector256.Create(shared))).AsSingle();
                        }
                        nearer &= over;
                        if (nearer == Vector256<float>.Zero) continue;
                        Vector256.ConditionalSelect(nearer, zs, had).StoreUnsafe(ref depths, i);
                        Vector256.ConditionalSelect(nearer.AsInt32(), Vector256.Create(its), Vector256.LoadUnsafe(ref faces, i)).StoreUnsafe(ref faces, i);
                    }
                }
                for (; x <= x1; x++)
                    for (var y = y0; y <= y1; y++)
                    {
                        var (dya, dyb, dyc) = (ay - y, by - y, cy - y);
                        var wa = ((bx - x) * dyc - dyb * (cx - x)) * scale;
                        var wb = ((cx - x) * dya - dyc * (ax - x)) * scale;
                        var wc = 1f - wa - wb;
                        if (wa < -1e-5f || wb < -1e-5f || wc < -1e-5f) continue;
                        var z = za * wa + zb * wb + zc * wc;
                        var i = y * width + x;
                        if (z < depth[i] || z == depth[i] && (after == null || face[i] < place || face[i] >= shared)) continue;
                        depth[i] = z;
                        face[i] = its;
                    }
            }
        }
    }

    // Three coordinates of eight corners.
    private readonly struct Wide
    {
        private readonly Vector256<float> _x, _y, _z;
        public Wide(Vector3 same) => (_x, _y, _z) = (Vector256.Create(same.X), Vector256.Create(same.Y), Vector256.Create(same.Z));
        public Wide(ReadOnlySpan<float> its) => (_x, _y, _z) = (Vector256.Create(its), Vector256.Create(its[8..]), Vector256.Create(its[16..]));
        public Vector256<float> Dot(in Wide other) => _x * other._x + _y * other._y + _z * other._z;       // summed as Vector3.Dot does
    }

    // The triangles by eights: the first corner's x of all eight, its y, its z, then the second's and the third's. The last eight are filled up with a point.
    private const int Pack = 9 * 8;
    private float[]? _packs;

    private float[] Packs()
    {
        if (Volatile.Read(ref _packs) is { } has) return has;
        var packs = new float[(_faces.Length + 7) / 8 * Pack];
        for (var t = 0; t < packs.Length / 9; t++)
            for (var e = 0; e < 3; e++)
            {
                var p = _positions[t < _faces.Length ? _corners[t * 3 + e] : _corners[0]];
                var at = t / 8 * Pack + e * 24 + t % 8;
                (packs[at], packs[at + 8], packs[at + 16]) = (p.X, p.Y, p.Z);
            }
        Volatile.Write(ref _packs, packs);
        return packs;
    }

    // How far all of it goes along a direction.
    private static (float Least, float Most) Along(float[] packs, Vector3 way)
    {
        var (ways, low, high) = (new Wide(way), Vector256.Create(float.MaxValue), Vector256.Create(float.MinValue));
        for (var i = 0; i < packs.Length; i += 24)
        {
            var far = new Wide(packs.AsSpan(i, 24)).Dot(ways);
            (low, high) = (Vector256.Min(low, far), Vector256.Max(high, far));
        }
        var (least, most) = (float.MaxValue, float.MinValue);
        for (var k = 0; k < 8; k++) (least, most) = (MathF.Min(least, low[k]), MathF.Max(most, high[k]));
        return (least, most);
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

    // How much nearer than a front a back has to be in a close picture, for it to be what is seen.
    private const float NearShare = 2e-4f;
    public float Closely { get { Bunches(); return (_high - _low).Length() * NearShare; } }

    // The box of all that is drawn.
    public (Vector3 Low, Vector3 High) Extent { get { Bunches(); return (_low, _high); } }

    public (Vector3 A, Vector3 B, Vector3 C) CornersOf(int triangle) => (_positions[_corners[triangle * 3]], _positions[_corners[triangle * 3 + 1]], _positions[_corners[triangle * 3 + 2]]);

    // Every triangle a close picture (Draw) from one of these sides may show, and some beside them, in their order.
    public void Reached(IReadOnlyList<Vector3> eyes, int size, Vector3 at, float reach, List<int> into)
    {
        var axes = eyes.Select(e => Vector3.Normalize(Vector3.Cross(MathF.Abs(e.Y) > 0.99f ? Vector3.UnitZ : Vector3.UnitY, e)) is var right ? (Right: right, Up: Vector3.Cross(e, right)) : default).ToArray();
        var (bunches, wide) = (Bunches(), reach + reach * 2f / size * 8f);
        for (var b = 0; b < bunches.Length; b++)
        {
            var (off, round) = (bunches[b].Middle - at, bunches[b].Reach + wide);
            foreach (var (right, up) in axes)
            {
                if (MathF.Abs(Vector3.Dot(off, right)) > round || MathF.Abs(Vector3.Dot(off, up)) > round) continue;
                for (var t = b * Bunch; t < Math.Min(b * Bunch + Bunch, _faces.Length); t++) into.Add(t);
                break;
            }
        }
    }

    // The pixels some of these faces may take.
    private (int FromX, int FromY, int ToX, int ToY) PartOf(bool[] only, int margin, Picture picture)
    {
        Vector3 Flat(int corner)
        {
            var p = _positions[_corners[corner]];
            return new Vector3((Vector3.Dot(p, picture.Right) - picture.Left) / picture.Pixel - 0.5f, (Vector3.Dot(p, picture.Up) - picture.Bottom) / picture.Pixel - 0.5f, 0f);
        }
        var (low, high) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        for (var t = 0; t < _faces.Length; t++)
            if (_faces[t] < only.Length && only[_faces[t]])
                for (var e = 0; e < 3; e++) (low, high) = (Vector3.Min(low, Flat(t * 3 + e)), Vector3.Max(high, Flat(t * 3 + e)));
        if (low.X > high.X) return (0, 0, -1, -1);
        return (Math.Max(0, (int)MathF.Ceiling(low.X) - margin), Math.Max(0, (int)MathF.Ceiling(low.Y) - margin), Math.Min(picture.Width - 1, (int)MathF.Floor(high.X) + margin), Math.Min(picture.Height - 1, (int)MathF.Floor(high.Y) + margin));
    }

    // From each of these sides, how many pixels show each of these faces' fronts in a picture of the whole, and how wide a pixel is there:
    // the same numbers as Draw's, with nothing drawn where none of the faces is. most: how many at a time.
    public (int[] Fronts, float Pixel)[] Fronts(IReadOnlyList<Vector3> eyes, bool[] of, int most, int size = 0)
    {
        var all = new (int[] Fronts, float Pixel)[eyes.Count];
        Parallel.For(0, all.Length, new ParallelOptions { MaxDegreeOfParallelism = most }, Scratch.Take, (v, state, scratch) =>
        {
            var fronts = new int[_faceCount];
            all[v] = (fronts, 0f);
            if (Look(eyes[v], size, scratch: scratch, only: of) is not { } p) return scratch;
            for (var y = p.Part.FromY; y <= p.Part.ToY; y++)
                for (var i = y * p.Width + p.Part.FromX; i <= y * p.Width + p.Part.ToX; i++)
                    if (p.Face[i] >= 0 && !p.Back[i] && p.Face[i] < of.Length && of[p.Face[i]]) fronts[p.Face[i]]++;
            all[v] = (fronts, p.Pixel);
            return scratch;
        }, scratch => scratch.Done());
        return all;
    }

    // After Find: what it saw, for a later state of the mesh.
    public Seeing? Saw { get; private set; }

    // One view for a picture, at any size: the whole mesh, or what lies within reach of a place.
    public Picture? Draw(Vector3 eye, int size) => Look(eye, size);
    // into: for many one after the other. The picture is gone with the next one, and its arrays may be longer than it has pixels.
    public Picture? Draw(Vector3 eye, int size, Vector3 at, float reach, Scratch? into = null) => Look(eye, size, at, reach, into);

    // The whole mesh's picture, of which only the part where these faces may be is drawn (Part); the other pixels hold anything. Gone with the next one.
    public Picture? Draw(Vector3 eye, int size, bool[] only, Scratch into) => Look(eye, size, scratch: into, only: only);

    // A close picture, of which only the part where these faces may be is drawn, with so many pixels round it.
    public Picture? Draw(Vector3 eye, int size, Vector3 at, float reach, bool[] only, int margin, Scratch into) => Look(eye, size, at, reach, into, only, margin);

    // The triangles that this picture is drawn from, and the part that is drawn: whatever else of the mesh is another, the picture is the same.
    public (int FromX, int FromY, int ToX, int ToY) Reached(Vector3 eye, int size, Vector3 at, float reach, bool[] only, int margin, Scratch scratch, List<int> into) => Look(eye, size, at, reach, scratch, only, margin, reached: into)?.Part ?? default;

    // What a view shows of one face's back: pixels, and their middle.
    private readonly record struct Seen(int Face, int Pixels, Vector3 Middle);

    // least: a place smaller than this in every view (square units), or than PixelsLeast, is left out. threads: how many
    // views at a time, 0 for half the processors. sights: where it is looked at from; none: from any side.
    // before: what an earlier state of the mesh was seen as (Saw): the answer is the same, and only where the two differ is drawn.
    public List<MeshBackPlace> Find(float least, int threads = 0, IReadOnlyList<Sight>? sights = null, Seeing? before = null)
    {
        // What a face is (hole, turned, sheet) is told by the views all round, wherever the eye may be.
        sights ??= [];
        var eyes = EyesOf(sights);
        Saw = See(eyes, threads > 0 ? threads : Math.Max(1, Environment.ProcessorCount / 2), before);
        var (views, fronts, area) = (new Seen[eyes.Length][], Saw.Fronts, Saw.Area);
        var (backs, shows) = (new long[_faceCount], new bool[_faceCount]);
        for (var v = 0; v < eyes.Length; v++)
        {
            views[v] = [.. Saw.Backs[v].Select(b => new Seen(b.Face, b.Pixels, Saw.Place(v, b)))];
            foreach (var seen in views[v])
            {
                shows[seen.Face] = true;
                if (v < Views.Length) backs[seen.Face] += seen.Pixels;
            }
        }
        Shown = [.. Saw.Sighted.Select(n => n > 0)];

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

    // The backs that stand in a block of 2 by 2, in the part that is drawn.
    private static bool[] Sure(Picture p, bool[]? into = null)
    {
        var count = p.Width * p.Height;
        var sure = into ?? new bool[count];
        var (fromX, fromY, toX, toY) = p.Part;
        for (var y = fromY; y <= toY && toX >= fromX; y++) Array.Clear(sure, y * p.Width + fromX, toX - fromX + 1);
        for (var y = fromY; y < toY; y++)
            for (var x = fromX; x < toX; x++)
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
