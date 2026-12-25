//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  How far a surface would be from where it was, in every pose a mesh takes at once: rest, and each frame of each clip.
//  What it is asked is points of the old surface against triangles of the new one, and points of an outline or a border
//  against its new edge. Poses lie side by side in memory, so that eight are done in one go: thousands of frames cost a row of
//  points a few milliseconds, and none has to be left out by a guess.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

// Skin: at each of Frames, for each of Joints, what takes a vertex of the file to where it is then.
public sealed record MeshMotionClip(string Name, string[] Joints, float[] Frames, Matrix4x4[][] Skin);

public sealed class MeshMotion
{
    public readonly int Count;                          // of poses: the first is rest
    public readonly int Clips;
    private const int Block = 256;                      // poses at a time: what a row needs of them stays in the cache
    private readonly (string Clip, float Frame)[] _at;
    private readonly float[][] _joints;                 // of each joint: twelve numbers, each for all poses

    public MeshMotion(string[] joints, IReadOnlyList<MeshMotionClip> clips)
    {
        Clips = clips.Count;
        _at = [("", 0f), .. clips.SelectMany(c => c.Frames.Select(f => (c.Name, f)))];
        Count = _at.Length;
        _joints = new float[joints.Length][];
        for (var j = 0; j < joints.Length; j++)
        {
            var its = _joints[j] = new float[12 * Count];
            Put(its, 0, Matrix4x4.Identity);
            var p = 1;
            foreach (var clip in clips)
            {
                var at = Array.IndexOf(clip.Joints, joints[j]);
                foreach (var skin in clip.Skin) Put(its, p++, at < 0 ? Matrix4x4.Identity : skin[at]);
            }
        }

        void Put(float[] to, int p, in Matrix4x4 m)
        {
            ReadOnlySpan<float> its = [m.M11, m.M21, m.M31, m.M41, m.M12, m.M22, m.M32, m.M42, m.M13, m.M23, m.M33, m.M43];
            for (var k = 0; k < 12; k++) to[k * Count + p] = its[k];
        }
    }

    public (string Clip, float Frame) At(int pose) => _at[pose];

    // Every frame of the mesh's own clips.
    public static List<MeshMotionClip> Of(MeshFile whole)
    {
        var rig = RigImporter.BuildRig(whole, []);
        var pose = new MeshPose();
        pose.Sync(whole, rig, null, 30f);
        var (local, world, clips) = (new JointPose[rig.JointCount], new Matrix4x4[rig.JointCount], new List<MeshMotionClip>());
        foreach (var clip in pose.Clips)
        {
            if (!(clip.EndFrame > 0f)) continue;
            float[] frames = [.. Enumerable.Range(0, (int)MathF.Floor(clip.EndFrame) + 1).Select(f => (float)f)];
            var skins = new Matrix4x4[frames.Length][];
            for (var f = 0; f < frames.Length; f++)
            {
                pose.SamplerOf(clip).Evaluate(frames[f], pose.EditsOf(clip), local, pose.Loops(clip));
                SkinnedMesh.ComputeSkin(rig.Parents, Matrix4x4.Identity, rig.InverseBind, local, world, skins[f] = new Matrix4x4[rig.JointCount]);
            }
            clips.Add(new(clip.Name, rig.BoneNames, frames, skins));
        }
        return clips;
    }

    // Points: each a place of the old surface, by its number, and the triangles of the new one it may lie on, by three numbers
    // each; or two alike for an edge it is to lie on.
    public readonly record struct Point(int V, int[] Triangles);

    public readonly record struct Off(float Rest, float Posed, int Pose);

    // The furthest any of them is from the nearest of its triangles. enough: further than that needs no more looking.
    public Off Furthest(IReadOnlyList<Point> points, Func<int, (Vector3 At, (int Joint, float Weight)[] Weights)> vertex, float enough = float.MaxValue)
    {
        if (points.Count == 0) return new(0f, 0f, 0);
        var number = new Dictionary<int, int>();
        int Of(int v) => number.TryGetValue(v, out var n) ? n : number[v] = number.Count;
        var (its, triangles) = (new int[points.Count], new int[points.Count][]);
        for (var i = 0; i < its.Length; i++) (its[i], triangles[i]) = (Of(points[i].V), Array.ConvertAll(points[i].Triangles, Of));
        var vertices = new (Vector3 At, (int Joint, float Weight)[] Weights)[number.Count];
        foreach (var (v, n) in number) vertices[n] = vertex(v);

        var width = Vector<float>.Count;
        var room = System.Buffers.ArrayPool<float>.Shared.Rent(vertices.Length * 3 * Block + Block);
        var (rest, posed, pose) = (0f, 0f, 0);
        try
        {
            var near = room.AsSpan(vertices.Length * 3 * Block, Block);
            for (var from = 0; from < Count; from += Block)
            {
                var n = Math.Min(Block, Count - from);
                // In whole steps: what is behind the last pose is counted by nobody.
                var steps = (n + width - 1) / width * width;
                for (var v = 0; v < vertices.Length; v++) Place(room.AsSpan(v * 3 * Block, 3 * Block), vertices[v].At, vertices[v].Weights, from, n);
                for (var i = 0; i < its.Length; i++)
                {
                    near[..steps].Fill(float.MaxValue);
                    var t = triangles[i];
                    for (var k = 0; k < t.Length; k += 3) Nearer(near[..steps], room, its[i], t[k], t[k + 1], t[k + 2]);
                    for (var p = 0; p < n; p++)
                        if (from + p == 0) rest = MathF.Max(rest, near[0]);
                        else if (near[p] > posed) (posed, pose) = (near[p], from + p);
                    if (rest > enough * enough || posed > enough * enough) return new(MathF.Sqrt(rest), MathF.Sqrt(posed), pose);
                }
            }
        }
        finally { System.Buffers.ArrayPool<float>.Shared.Return(room); }
        return new(MathF.Sqrt(rest), MathF.Sqrt(posed), pose);
    }

    // A vertex in n poses: x of all, y of all, z of all.
    private void Place(Span<float> to, Vector3 at, (int Joint, float Weight)[] weights, int from, int n)
    {
        var total = 0f;
        foreach (var w in weights) total += w.Weight;
        if (total <= 0f)
        {
            to[..Block].Fill(at.X); to.Slice(Block, Block).Fill(at.Y); to.Slice(2 * Block, Block).Fill(at.Z);
            return;
        }
        to.Clear();
        var width = Vector<float>.Count;
        foreach (var (joint, weight) in weights)
        {
            var m = _joints[joint];
            var part = weight / total;
            var (x, y, z) = (at.X * part, at.Y * part, at.Z * part);
            for (var axis = 0; axis < 3; axis++)
            {
                var its = to.Slice(axis * Block, n);
                ReadOnlySpan<float> a = m.AsSpan((axis * 4) * Count + from, n), b = m.AsSpan((axis * 4 + 1) * Count + from, n), c = m.AsSpan((axis * 4 + 2) * Count + from, n), d = m.AsSpan((axis * 4 + 3) * Count + from, n);
                var p = 0;
                for (; p + width <= n; p += width)
                    (new Vector<float>(its[p..]) + new Vector<float>(a[p..]) * x + new Vector<float>(b[p..]) * y + new Vector<float>(c[p..]) * z + new Vector<float>(d[p..]) * part).CopyTo(its[p..]);
                for (; p < n; p++) its[p] += a[p] * x + b[p] * y + c[p] * z + d[p] * part;
            }
        }
    }

    private readonly struct Three(Vector<float> x, Vector<float> y, Vector<float> z)
    {
        public readonly Vector<float> X = x, Y = y, Z = z;
        public static Three operator -(Three a, Three b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Three operator *(Three a, Vector<float> s) => new(a.X * s, a.Y * s, a.Z * s);
        public static Vector<float> Dot(Three a, Three b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public static Three Cross(Three a, Three b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
    }

    // Squared, as MeshDistance has it for one pose; with b and c the same, to the edge.
    private static void Nearer(Span<float> near, float[] room, int p, int a, int b, int c)
    {
        var width = Vector<float>.Count;
        var all = room.AsSpan();
        var least = new Vector<float>(1e-20f);
        for (var i = 0; i < near.Length; i += width)
        {
            Three P = At(all, p, i), A = At(all, a, i), B = At(all, b, i);
            var off = Edge(P, A, B);
            if (b != c)
            {
                var C = At(all, c, i);
                off = Vector.Min(off, Vector.Min(Edge(P, B, C), Edge(P, C, A)));
                var n = Three.Cross(B - A, C - A);
                var size = Three.Dot(n, n);
                var up = Three.Dot(P - A, n);
                var inside = Vector.GreaterThanOrEqual(Three.Dot(Three.Cross(B - A, P - A), n), Vector<float>.Zero)
                    & Vector.GreaterThanOrEqual(Three.Dot(Three.Cross(C - B, P - B), n), Vector<float>.Zero)
                    & Vector.GreaterThanOrEqual(Three.Dot(Three.Cross(A - C, P - C), n), Vector<float>.Zero)
                    & Vector.GreaterThan(size, least);
                off = Vector.ConditionalSelect(inside, up * up / Vector.Max(size, least), off);
            }
            Vector.Min(off, new Vector<float>(near[i..])).CopyTo(near[i..]);
        }

        static Three At(Span<float> room, int v, int i) =>
            new(new Vector<float>(room[(v * 3 * Block + i)..]), new Vector<float>(room[((v * 3 + 1) * Block + i)..]), new Vector<float>(room[((v * 3 + 2) * Block + i)..]));

        static Vector<float> Edge(Three p, Three a, Three b)
        {
            var (way, to) = (b - a, p - a);
            var t = Vector.Min(Vector.Max(Three.Dot(to, way) / Vector.Max(Three.Dot(way, way), new Vector<float>(1e-20f)), Vector<float>.Zero), Vector<float>.One);
            var off = to - way * t;
            return Three.Dot(off, off);
        }
    }
}
