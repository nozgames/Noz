//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What every view shows of a mesh, as sums of a face, and the same of its next state without drawing all of it again: a mesh is
//  worked at in one place, and from each side a few pixels change. Where the two states' triangles differ is drawn in both of them,
//  the one is taken off the sums and the other put to them. The sums are whole numbers: so they are, to the last bit, what they
//  are when all is drawn.
//

using System.Numerics;
using System.Runtime.InteropServices;

namespace NoZ.Editor.Graphics3D;

public sealed partial class MeshBacks
{
    // Where a view's picture lies.
    internal readonly record struct Frame(float Left, float Bottom, float Pixel, float Near, int Width, int Height);

    // Pictures of the common size lie on a grid that goes in steps: a mesh that grew by a little is drawn on the same pixels, so what
    // is as it was is seen as it was, and needs no drawing again.
    private const int StepsToDouble = 8, FrameStep = 16;    // of a mesh's length and so of a pixel's side; of a picture's sides, in pixels
    private static float Stepped(float longest) => MathF.Pow(2f, MathF.Round(MathF.Log2(longest) * StepsToDouble) / StepsToDouble);

    // longest: Stepped. The rest: the mesh's box in the picture, in units.
    private static Frame FrameOf(float longest, float minX, float minY, float maxX, float maxY)
    {
        var pixel = longest / Math.Clamp((int)(longest / PixelMost), SizeLeast, SizeMost);
        var step = pixel * FrameStep;
        var (left, bottom) = ((int)MathF.Floor((minX - pixel * 2f) / step), (int)MathF.Floor((minY - pixel * 2f) / step));
        var (right, top) = ((int)MathF.Ceiling((maxX + pixel * 3f) / step), (int)MathF.Ceiling((maxY + pixel * 3f) / step));
        return new Frame(left * step, bottom * step, pixel, longest * 2e-4f, (right - left) * FrameStep, (top - bottom) * FrameStep);
    }

    // A face's back in a view: its pixels, and the sums of their places. Depth: in parts of 2^-32 of a unit.
    internal readonly record struct BackSum(int Face, int Pixels, long X, long Y, long Depth);
    private const double Deep = 1L << 32;

    public sealed partial class Seeing
    {
        internal MeshBacks Of = null!;
        internal Vector3[] Eyes = null!;
        internal Frame?[] Frames = null!;                  // null: nothing is to be seen
        internal BackSum[][] Backs = null!;                // of each view, by the face's number
        internal long[] Fronts = null!;                    // of a face, over Views
        internal long[] Sighted = null!;                   // of a face, front or back, over the other eyes
        internal double Area => Frames.FirstOrDefault(f => f != null) is { } f ? (double)f.Pixel * f.Pixel : 0.0;      // a pixel's: every view has the same
        // How many of its views were drawn whole: for who counts.
        public int Whole { get; internal set; }

        internal Vector3 Place(int view, in BackSum b)
        {
            var (f, eye) = (Frames[view]!.Value, Eyes[view]);
            var (right, up) = Axes(eye);
            var (x, y, depth) = ((float)((double)b.X / b.Pixels), (float)((double)b.Y / b.Pixels), (float)(b.Depth / Deep / b.Pixels));
            return right * (f.Left + (x + 0.5f) * f.Pixel) + up * (f.Bottom + (y + 0.5f) * f.Pixel) + eye * depth;
        }
    }

    private static (Vector3 Right, Vector3 Up) Axes(Vector3 eye)
    {
        var right = Vector3.Normalize(Vector3.Cross(MathF.Abs(eye.Y) > 0.99f ? Vector3.UnitZ : Vector3.UnitY, eye));
        return (right, Vector3.Cross(eye, right));
    }

    // A thread's own.
    private sealed class Sums(int faces)
    {
        public readonly Scratch Scratch = Scratch.Take();
        public readonly long[] Fronts = new long[faces], Sighted = new long[faces];
        public readonly Dictionary<int, BackSum> Backs = [];
        public int Whole;

        // A pixel. sure: a back one that is more than an edge's rounding.
        public void Put(int face, bool back, bool sure, int x, int y, float depth, bool around)
        {
            if (!around) Sighted[face]++;
            if (!back)
            {
                if (around) Fronts[face]++;
                return;
            }
            if (!sure) return;
            ref var sum = ref CollectionsMarshal.GetValueRefOrAddDefault(Backs, face, out _);
            sum = new BackSum(face, sum.Pixels + 1, sum.X + x, sum.Y + y, sum.Depth + (long)(depth * Deep));
        }
    }

    private Seeing See(Vector3[] eyes, int threads, Seeing? before)
    {
        var change = before != null && before.Eyes.AsSpan().SequenceEqual(eyes) && !before.Frames.Contains(null) ? Change.Between(before.Of, this) : null;
        var same = new bool[eyes.Length];
        if (change != null) Parallel.For(0, eyes.Length, v => same[v] = Lies(eyes[v], before!.Frames[v]!.Value));
        // What a view that has another frame now showed has to be drawn once more, to be taken off.
        if (same.Count(s => s) * 2 <= eyes.Length) change = null;
        // Kept for long, and of the mesh nothing but its triangles is asked again.
        var saw = new Seeing { Of = new MeshBacks(_positions, _corners, _faces, _faceCount, _used), Eyes = eyes, Frames = new Frame?[eyes.Length], Backs = new BackSum[eyes.Length][], Fronts = new long[_faceCount], Sighted = new long[_faceCount] };
        var most = Math.Max(_faceCount, before?.Of._faceCount ?? 0);
        var (gone, come) = (new Sums(most), new Sums(most));
        // A view's picture is dropped once counted: all of a big mesh's together would be gigabytes.
        Parallel.For(0, eyes.Length, new ParallelOptions { MaxDegreeOfParallelism = threads }, () => (Gone: new Sums(change == null ? 0 : most), Come: new Sums(most)), (v, state, own) =>
        {
            var around = v < Views.Length;
            var backs = own.Come.Backs;
            backs.Clear();
            if (change == null) saw.Frames[v] = Count(eyes[v], null, around, own.Come, own.Come.Scratch);
            else
            {
                var old = before!.Frames[v]!.Value;
                own.Gone.Backs.Clear();
                if (same[v]) saw.Frames[v] = old;
                else
                {
                    before.Of.Count(eyes[v], old, around, own.Gone, own.Come.Scratch);
                    saw.Frames[v] = Count(eyes[v], null, around, own.Come, own.Come.Scratch);
                }
                if (same[v]) foreach (var part in change.PartsOf(eyes[v], old)) change.Count(eyes[v], old, part, around, own.Gone, own.Come);
                foreach (var b in before.Backs[v])
                {
                    var off = own.Gone.Backs.GetValueOrDefault(b.Face);
                    if (b.Pixels == off.Pixels) continue;
                    ref var sum = ref CollectionsMarshal.GetValueRefOrAddDefault(backs, change.Now[b.Face], out _);
                    sum = new BackSum(change.Now[b.Face], sum.Pixels + b.Pixels - off.Pixels, sum.X + b.X - off.X, sum.Y + b.Y - off.Y, sum.Depth + b.Depth - off.Depth);
                }
            }
            saw.Backs[v] = [.. backs.Values.OrderBy(b => b.Face)];
            return own;
        }, own => { lock (saw) { Add(gone, own.Gone); Add(come, own.Come); } own.Gone.Scratch.Done(); own.Come.Scratch.Done(); });
        gone.Scratch.Done();
        come.Scratch.Done();

        if (change != null)
            for (var f = 0; f < change.Now.Length; f++)
                if (change.Now[f] is >= 0 and var now)
                    (saw.Fronts[now], saw.Sighted[now]) = (saw.Fronts[now] + before!.Fronts[f] - gone.Fronts[f], saw.Sighted[now] + before.Sighted[f] - gone.Sighted[f]);
        for (var f = 0; f < _faceCount; f++) (saw.Fronts[f], saw.Sighted[f]) = (saw.Fronts[f] + come.Fronts[f], saw.Sighted[f] + come.Sighted[f]);
        saw.Whole = come.Whole;
        return saw;

        static void Add(Sums to, Sums of)
        {
            for (var f = 0; f < of.Fronts.Length; f++) (to.Fronts[f], to.Sighted[f]) = (to.Fronts[f] + of.Fronts[f], to.Sighted[f] + of.Sighted[f]);
            to.Whole += of.Whole;
        }
    }

    // Whether its picture from there lies where this one does.
    private bool Lies(Vector3 eye, in Frame f)
    {
        var (right, up) = Axes(eye);
        var ((minX, maxX), (minY, maxY)) = (Along(Packs(), right), Along(Packs(), up));
        var (low, high) = Extent;
        return (high - low).Length() is > 0f and var longest && FrameOf(Stepped(longest), minX, minY, maxX, maxY) == f;
    }

    // What one view shows, put to these sums. frame: where its picture lies, if that is known.
    private Frame? Count(Vector3 eye, Frame? frame, bool around, Sums sums, Scratch scratch)
    {
        if (Look(eye, 0, scratch: scratch, part: frame is { } its ? (its, (0, 0, its.Width - 1, its.Height - 1)) : null) is not { } p) return null;
        sums.Whole++;
        var sure = Sure(p, scratch.Sure);
        for (var i = 0; i < p.Width * p.Height; i++) if (p.Face[i] is >= 0 and var face) sums.Put(face, p.Back[i], sure[i], i % p.Width, i / p.Width, p.Depth[i], around);
        return p.Frame;
    }

    // In what two states of a mesh differ.
    private sealed class Change
    {
        public required int[] Now;                          // of each face of the older its number now, -1: nothing of it is as it was
        public required Vector3[] Gone, Come;               // the corners of the triangles only the one has, and only the other, three each
        // What both have, and those: each triangle's face is its number here, first the shared ones, then those that are gone, then those that came. Faces: whose each is,
        // of a shared one the older's face; Since: ... the newer's. Before: how many shared ones stand before each of Gone and of Come.
        private MeshBacks _shared = null!, _gone = null!, _come = null!;
        private int[] _faces = [], _since = [], _goneAfter = [], _comeAfter = [];
        private int _count;

        // null: too much of it is another one.
        public static Change? Between(MeshBacks old, MeshBacks now)
        {
            if (old._faces.Length == 0 || now._faces.Length == 0) return null;
            // The triangles alike in both, in the order of both: which of two in one place is seen goes by that.
            var at = new Dictionary<(Vector3, Vector3, Vector3), int>(old._faces.Length);
            var next = new int[old._faces.Length];
            for (var t = next.Length - 1; t >= 0; t--)
            {
                ref var first = ref CollectionsMarshal.GetValueRefOrAddDefault(at, old.Triangle(t), out var has);
                (next[t], first) = (has ? first : -1, t);
            }
            var its = new int[now._faces.Length];
            for (var t = 0; t < its.Length; t++)
            {
                its[t] = -1;
                ref var first = ref CollectionsMarshal.GetValueRefOrNullRef(at, now.Triangle(t));
                if (System.Runtime.CompilerServices.Unsafe.IsNullRef(ref first) || first < 0) continue;
                (its[t], first) = (first, next[first]);
            }
            Rising(its);
            // A face that was made two, or one of whose triangles went to another, is another one.
            var number = new int[old._faceCount];
            Array.Fill(number, -1);
            var torn = new bool[old._faceCount];
            for (var t = 0; t < its.Length; t++)
            {
                if (its[t] < 0) continue;
                ref var to = ref number[old._faces[its[t]]];
                if (to >= 0 && to != now._faces[t]) torn[old._faces[its[t]]] = true;
                to = now._faces[t];
            }
            var kept = new bool[old._faces.Length];
            var (come, gone, shared) = (new List<Vector3>(), new List<Vector3>(), new List<Vector3>());
            var (comeAfter, goneAfter, whose, since, came) = (new List<int>(), new List<int>(), new List<int>(), new List<int>(), new List<int>());
            for (var t = 0; t < its.Length; t++)
            {
                var (a, b, c) = now.Triangle(t);
                if (its[t] >= 0 && !torn[old._faces[its[t]]])
                {
                    kept[its[t]] = true;
                    shared.AddRange([a, b, c]);
                    whose.Add(old._faces[its[t]]);
                    since.Add(now._faces[t]);
                    continue;
                }
                come.AddRange([a, b, c]);
                comeAfter.Add(whose.Count);
                came.Add(now._faces[t]);
            }
            var (count, before) = (whose.Count, 0);
            for (var t = 0; t < kept.Length; t++)
            {
                if (kept[t]) { before++; continue; }
                var (a, b, c) = old.Triangle(t);
                gone.AddRange([a, b, c]);
                goneAfter.Add(before);
                whose.Add(old._faces[t]);
                since.Add(-1);
            }
            for (var f = 0; f < number.Length; f++) if (torn[f]) number[f] = -1;
            if ((come.Count + gone.Count) * 4 > (old._faces.Length + now._faces.Length) * 3) return null;
            static MeshBacks Of(List<Vector3> at, int first) => new([.. at], [.. Enumerable.Range(0, at.Count)], [.. Enumerable.Range(first, at.Count / 3)]);
            return new Change
            {
                Now = number, Gone = [.. gone], Come = [.. come], _shared = Of(shared, 0), _gone = Of(gone, count), _come = Of(come, count + goneAfter.Count),
                _faces = [.. whose, .. came], _since = [.. since, .. came], _goneAfter = [.. goneAfter], _comeAfter = [.. comeAfter], _count = count,
            };
        }

        // What of a part of a view's picture is another: of the pixels that show another triangle, and of those beside them, what the one showed and what the other does.
        // What both have is drawn once.
        public void Count(Vector3 eye, in Frame f, (int FromX, int FromY, int ToX, int ToY) part, bool around, Sums gone, Sums come)
        {
            var (right, up) = Axes(eye);
            // Whether a back is sure the pixels beside it say.
            var (fromX, fromY, toX, toY) = (Math.Max(0, part.FromX - 1), Math.Max(0, part.FromY - 1), Math.Min(f.Width - 1, part.ToX + 1), Math.Min(f.Height - 1, part.ToY + 1));
            var (width, wide, was, its) = (f.Width, toX - fromX + 1, gone.Scratch, come.Scratch);
            was.Hold(f.Width * f.Height);
            its.Hold(f.Width * f.Height);
            for (var y = fromY; y <= toY; y++)
            {
                var row = y * width + fromX;
                Array.Fill(was.Front, float.MinValue, row, wide);
                Array.Fill(was.Behind, float.MinValue, row, wide);
                Array.Fill(was.FrontFace, -1, row, wide);
                Array.Fill(was.BackFace, -1, row, wide);
            }
            if (_count > 0) _shared.Raster(right, up, eye, f, (fromX, fromY, toX, toY), true, was, null, 0);
            for (var y = fromY; y <= toY; y++)
            {
                var row = y * width + fromX;
                Array.Copy(was.Front, row, its.Front, row, wide);
                Array.Copy(was.Behind, row, its.Behind, row, wide);
                Array.Copy(was.FrontFace, row, its.FrontFace, row, wide);
                Array.Copy(was.BackFace, row, its.BackFace, row, wide);
            }
            if (Gone.Length > 0) _gone.Raster(right, up, eye, f, (fromX, fromY, toX, toY), true, was, _goneAfter, _count);
            if (Come.Length > 0) _come.Raster(right, up, eye, f, (fromX, fromY, toX, toY), true, its, _comeAfter, _count);

            // Eight pixels at a time: whether one of them shows another.
            const int Wide = 8;
            var (across, near) = ((wide + Wide - 1) / Wide, f.Near);
            var marks = was.Marks(across * (toY - fromY + 1));
            for (var y = fromY; y <= toY; y++)
            {
                var row = y * width + fromX;
                for (var b = 0; b < across; b++)
                {
                    var (at, count) = (row + b * Wide, Math.Min(Wide, wide - b * Wide));
                    if (was.FrontFace.AsSpan(at, count).SequenceEqual(its.FrontFace.AsSpan(at, count)) && was.BackFace.AsSpan(at, count).SequenceEqual(its.BackFace.AsSpan(at, count))) continue;
                    for (var u = Math.Max(0, y - fromY - 1); u <= Math.Min(toY - fromY, y - fromY + 1); u++) for (var o = Math.Max(0, b - 1); o <= Math.Min(across - 1, b + 1); o++) marks[u * across + o] = true;
                }
            }
            for (var y = part.FromY; y <= part.ToY; y++)
                for (var b = 0; b < across; b++)
                {
                    if (!marks[(y - fromY) * across + b]) continue;
                    for (var x = Math.Max(part.FromX, fromX + b * Wide); x <= Math.Min(part.ToX, fromX + b * Wide + Wide - 1); x++)
                    {
                        Put(was, _faces, gone, x, y);
                        Put(its, _since, come, x, y);
                    }
                }

            void Put(Scratch of, int[] faces, Sums sums, int x, int y)
            {
                var i = y * width + x;
                if (!Back(of, i))
                {
                    if (of.FrontFace[i] is >= 0 and var t) sums.Put(faces[t], false, false, x, y, 0f, around);
                    return;
                }
                var (left, on, below, above) = (x > fromX && Back(of, i - 1), x < toX && Back(of, i + 1), y > fromY && Back(of, i - width), y < toY && Back(of, i + width));
                var sure = left && below && Back(of, i - width - 1) || on && below && Back(of, i - width + 1) || left && above && Back(of, i + width - 1) || on && above && Back(of, i + width + 1);
                sums.Put(faces[of.BackFace[i]], true, sure, x, y, of.Behind[i], around);
            }
            bool Back(Scratch of, int i) => of.BackFace[i] >= 0 && of.Behind[i] > of.Front[i] + near;
        }

        // Of these numbers the longest row that only rises, -1 for the others.
        private static void Rising(int[] of)
        {
            var (ends, before) = (new List<int>(), new int[of.Length]);
            for (var i = 0; i < of.Length; i++)
            {
                if (of[i] < 0) continue;
                var (low, high) = (0, ends.Count);
                while (low < high)
                {
                    var middle = (low + high) / 2;
                    if (of[ends[middle]] < of[i]) low = middle + 1; else high = middle;
                }
                before[i] = low > 0 ? ends[low - 1] : -1;
                if (low == ends.Count) ends.Add(i); else ends[low] = i;
            }
            var row = new bool[of.Length];
            for (var i = ends.Count > 0 ? ends[^1] : -1; i >= 0; i = before[i]) row[i] = true;
            for (var i = 0; i < of.Length; i++) if (!row[i]) of[i] = -1;
        }

        private const int Tile = 32;                        // px
        private const float Wider = 1.3f;                   // two parts are drawn as one that has at most so many of their pixels: each costs a look for what reaches into it

        // The pixels that may be others, with those beside them, in parts that have none in common: what an edit does to both arms, or along one that hangs
        // aslant, is a small part of the box round it all.
        public List<(int FromX, int FromY, int ToX, int ToY)> PartsOf(Vector3 eye, in Frame f)
        {
            var parts = new List<(int FromX, int FromY, int ToX, int ToY)>();
            var (right, up) = Axes(eye);
            var (wide, high) = ((f.Width + Tile - 1) / Tile, (f.Height + Tile - 1) / Tile);
            var marks = new bool[wide * high];
            foreach (var all in new[] { Gone, Come })
                for (var t = 0; t < all.Length; t += 3)
                {
                    var (low, high2) = (new Vector2(float.MaxValue), new Vector2(float.MinValue));
                    for (var e = 0; e < 3; e++)
                    {
                        var at = new Vector2((Vector3.Dot(all[t + e], right) - f.Left) / f.Pixel - 0.5f, (Vector3.Dot(all[t + e], up) - f.Bottom) / f.Pixel - 0.5f);
                        (low, high2) = (Vector2.Min(low, at), Vector2.Max(high2, at));
                    }
                    var (x0, y0) = (Math.Max(0, (int)MathF.Ceiling(low.X) - 1) / Tile, Math.Max(0, (int)MathF.Ceiling(low.Y) - 1) / Tile);
                    var (x1, y1) = (Math.Min(f.Width - 1, (int)MathF.Floor(high2.X) + 1), Math.Min(f.Height - 1, (int)MathF.Floor(high2.Y) + 1));
                    if (x1 < 0 || y1 < 0) continue;
                    for (var y = y0; y <= y1 / Tile; y++) for (var x = x0; x <= x1 / Tile; x++) marks[y * wide + x] = true;
                }
            // Row by row its runs, each put to one above it where that takes in little else.
            for (var y = 0; y < high; y++)
                for (var x = 0; x < wide; x++)
                {
                    if (!marks[y * wide + x]) continue;
                    var from = x;
                    while (x + 1 < wide && marks[y * wide + x + 1]) x++;
                    var its = (FromX: from, FromY: y, ToX: x, ToY: y);
                    var on = -1;
                    for (var i = 0; i < parts.Count && on < 0; i++)
                    {
                        var p = parts[i];
                        if (p.ToY != y - 1 || p.ToX < its.FromX || p.FromX > its.ToX) continue;
                        var both = (FromX: Math.Min(p.FromX, its.FromX), p.FromY, ToX: Math.Max(p.ToX, its.ToX), its.ToY);
                        if (Many(both) <= Wider * (Many(p) + Many(its)) && !parts.Where((_, n) => n != i).Any(o => Meet(o, both)) && Free(both, its, y)) (on, parts[i]) = (i, both);
                    }
                    if (on < 0) parts.Add(its);
                }
            for (var i = 0; i < parts.Count; i++)
                parts[i] = (parts[i].FromX * Tile, parts[i].FromY * Tile, Math.Min(f.Width - 1, parts[i].ToX * Tile + Tile - 1), Math.Min(f.Height - 1, parts[i].ToY * Tile + Tile - 1));
            return parts;

            static int Many((int FromX, int FromY, int ToX, int ToY) p) => (p.ToX - p.FromX + 1) * (p.ToY - p.FromY + 1);
            static bool Meet((int FromX, int FromY, int ToX, int ToY) a, (int FromX, int FromY, int ToX, int ToY) b) => a.FromX <= b.ToX && b.FromX <= a.ToX && a.FromY <= b.ToY && b.FromY <= a.ToY;
            // The run after this one in its row is not come to yet.
            bool Free((int FromX, int FromY, int ToX, int ToY) both, (int FromX, int FromY, int ToX, int ToY) run, int y)
            {
                for (var x = run.ToX + 1; x <= both.ToX; x++) if (marks[y * wide + x]) return false;
                return true;
            }
        }
    }

    private (Vector3, Vector3, Vector3) Triangle(int t) => (_positions[_corners[t * 3]], _positions[_corners[t * 3 + 1]], _positions[_corners[t * 3 + 2]]);
}
