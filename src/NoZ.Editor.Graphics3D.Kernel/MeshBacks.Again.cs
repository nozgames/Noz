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
        public readonly Scratch Scratch = new();
        public readonly long[] Fronts = new long[faces], Sighted = new long[faces];
        public readonly Dictionary<int, BackSum> Backs = [];
        public int Whole;
    }

    private Seeing See(Vector3[] eyes, int threads, Seeing? before)
    {
        var change = before != null && before.Eyes.AsSpan().SequenceEqual(eyes) && !before.Frames.Contains(null) ? Change.Between(before.Of, this) : null;
        var same = new bool[eyes.Length];
        if (change != null) Parallel.For(0, eyes.Length, v => same[v] = Lies(eyes[v], before!.Frames[v]!.Value));
        // What a view that has another frame now showed has to be drawn once more, to be taken off.
        if (same.Count(s => s) * 2 <= eyes.Length) change = null;
        var saw = new Seeing { Of = this, Eyes = eyes, Frames = new Frame?[eyes.Length], Backs = new BackSum[eyes.Length][], Fronts = new long[_faceCount], Sighted = new long[_faceCount] };
        var most = Math.Max(_faceCount, before?.Of._faceCount ?? 0);
        var (gone, come) = (new Sums(most), new Sums(most));
        // A view's picture is dropped once counted: all of a big mesh's together would be gigabytes.
        Parallel.For(0, eyes.Length, new ParallelOptions { MaxDegreeOfParallelism = threads }, () => (Gone: new Sums(change == null ? 0 : most), Come: new Sums(most)), (v, state, own) =>
        {
            var around = v < Views.Length;
            var backs = own.Come.Backs;
            backs.Clear();
            if (change == null) saw.Frames[v] = Count(eyes[v], null, null, around, own.Come, own.Come.Scratch);
            else
            {
                var old = before!.Frames[v]!.Value;
                own.Gone.Backs.Clear();
                (int, int, int, int)? part = same[v] ? change.PartOf(eyes[v], old) : null;
                if (same[v]) saw.Frames[v] = old;
                if (!same[v] || part is var (fromX, fromY, toX, toY) && fromX <= toX && fromY <= toY)
                {
                    before.Of.Count(eyes[v], old, part, around, own.Gone, own.Come.Scratch);
                    saw.Frames[v] = Count(eyes[v], same[v] ? old : null, part, around, own.Come, own.Come.Scratch);
                }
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
        }, own => { lock (saw) { Add(gone, own.Gone); Add(come, own.Come); } });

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
        var (minX, minY, maxX, maxY) = (float.MaxValue, float.MaxValue, float.MinValue, float.MinValue);
        foreach (var i in _used)
        {
            var (x, y) = (Vector3.Dot(_positions[i], right), Vector3.Dot(_positions[i], up));
            (minX, minY, maxX, maxY) = (MathF.Min(minX, x), MathF.Min(minY, y), MathF.Max(maxX, x), MathF.Max(maxY, y));
        }
        var (low, high) = Extent;
        return (high - low).Length() is > 0f and var longest && FrameOf(Stepped(longest), minX, minY, maxX, maxY) == f;
    }

    // What one view shows, put to these sums. frame: where its picture lies, if that is known; part: only these pixels of it.
    private Frame? Count(Vector3 eye, Frame? frame, (int FromX, int FromY, int ToX, int ToY)? part, bool around, Sums sums, Scratch scratch)
    {
        var drawn = part;
        // Whether a back is sure the pixels beside it say.
        if (frame is { } its && part is { } p0) drawn = (Math.Max(0, p0.FromX - 1), Math.Max(0, p0.FromY - 1), Math.Min(its.Width - 1, p0.ToX + 1), Math.Min(its.Height - 1, p0.ToY + 1));
        if (Look(eye, 0, scratch: scratch, part: drawn is { } d ? (frame!.Value, d) : null) is not { } p) return null;
        if (part == null) sums.Whole++;
        var sure = Sure(p, scratch.Sure);
        var (fromX, fromY, toX, toY) = part ?? p.Part;
        for (var y = fromY; y <= toY; y++)
            for (var x = fromX; x <= toX; x++)
            {
                var i = y * p.Width + x;
                if (p.Face[i] is not (>= 0 and var face)) continue;
                if (!around) sums.Sighted[face]++;
                if (!p.Back[i])
                {
                    if (around) sums.Fronts[face]++;
                    continue;
                }
                if (!sure[i]) continue;
                ref var sum = ref CollectionsMarshal.GetValueRefOrAddDefault(sums.Backs, face, out _);
                sum = new BackSum(face, sum.Pixels + 1, sum.X + x, sum.Y + y, sum.Depth + (long)(p.Depth[i] * Deep));
            }
        return p.Frame;
    }

    // In what two states of a mesh differ.
    private sealed class Change
    {
        public required int[] Now;                          // of each face of the older its number now, -1: nothing of it is as it was
        public required Vector3[] Gone, Come;               // the corners of the triangles only the one has, and only the other, three each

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
            var (kept, come, gone) = (new bool[old._faces.Length], new List<Vector3>(), new List<Vector3>());
            for (var t = 0; t < its.Length; t++)
            {
                if (its[t] >= 0 && !torn[old._faces[its[t]]]) { kept[its[t]] = true; continue; }
                var (a, b, c) = now.Triangle(t);
                come.AddRange([a, b, c]);
            }
            for (var t = 0; t < kept.Length; t++)
            {
                if (kept[t]) continue;
                var (a, b, c) = old.Triangle(t);
                gone.AddRange([a, b, c]);
            }
            for (var f = 0; f < number.Length; f++) if (torn[f]) number[f] = -1;
            if ((come.Count + gone.Count) * 4 > (old._faces.Length + now._faces.Length) * 3) return null;
            return new Change { Now = number, Gone = [.. gone], Come = [.. come] };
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

        // The pixels that may be others, with those beside them.
        public (int FromX, int FromY, int ToX, int ToY) PartOf(Vector3 eye, in Frame f)
        {
            if (Gone.Length + Come.Length == 0) return (0, 0, -1, -1);
            var (right, up) = Axes(eye);
            var (low, high) = (new Vector2(float.MaxValue), new Vector2(float.MinValue));
            foreach (var all in new[] { Gone, Come })
                foreach (var p in all)
                {
                    var at = new Vector2((Vector3.Dot(p, right) - f.Left) / f.Pixel - 0.5f, (Vector3.Dot(p, up) - f.Bottom) / f.Pixel - 0.5f);
                    (low, high) = (Vector2.Min(low, at), Vector2.Max(high, at));
                }
            return (Math.Max(0, (int)MathF.Ceiling(low.X) - 1), Math.Max(0, (int)MathF.Ceiling(low.Y) - 1), Math.Min(f.Width - 1, (int)MathF.Floor(high.X) + 1), Math.Min(f.Height - 1, (int)MathF.Floor(high.Y) + 1));
        }
    }

    private (Vector3, Vector3, Vector3) Triangle(int t) => (_positions[_corners[t * 3]], _positions[_corners[t * 3 + 1]], _positions[_corners[t * 3 + 2]]);
}
