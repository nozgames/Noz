//
//  Rigs in the native formats (docs/MeshFormat.md "Rig" and "The animation format").
//
//  Bones: a joint's frame in model space (metres, Y up, unit scale): head = its translation, rot
//  its rotation as XYZ Euler degrees, length the bone's length. Written rounded (heads 0.01 mm,
//  rot 1e-4 degrees, length 0.1 mm); RigImporter builds each joint's rest from these.
//
//  Weights: per vertex the 4 strongest, renormalised, rounded to 0.001 (those that round to 0
//  dropped).
//
//  Clips: per frame each bone's pose relative to its rest in its own frame (the basis: local =
//  rest * basis, as AnimSampler applies it), as r (XYZ Euler degrees), t (metres) and s
//  (uniform). Keys are reduced per channel (greedy: the longest spans whose interpolation stays
//  within a tolerance), then the whole clip is checked in model space: rebuilt from the written,
//  rounded values as the importer bakes it, no joint head or tail may be more than MaxError from
//  the every-frame pose at any whole frame or at any time the importer samples (30 Hz); otherwise
//  the tolerance is halved and it tries again (8 times), and in the end every frame is written.
//  Channels that never leave the rest are left out, bones without keys too.
//
//  A clip written over an existing .anim keeps its `edits` section (the mesh editor's additive
//  edits) and its `loop` flag unless told otherwise; a clip with no flag given and none to keep
//  gets `loop=#true` when it is a closed cycle (Rig/Cycles.cs), and no flag otherwise.
//

using System.Globalization;
using System.Numerics;
using System.Text;
using NoZ;

namespace MeshConvert.Rig;

public sealed class RigBone
{
    public string Name = "";
    public string? Parent;
    public int ParentIndex = -1;
    public bool Deform = true;
    public Vector3 Head;                   // as written (rounded)
    public Vector3 Rot;                    // XYZ Euler degrees, as written
    public float Length;
    public Matrix4x4 Model;                // the rest frame the importer builds from Head and Rot
    public Matrix4x4 RestLocal;            // Model relative to the parent's
}

public readonly record struct Pose(Vector3 T, Quaternion R, Vector3 S)
{
    public static readonly Pose Identity = new(Vector3.Zero, Quaternion.Identity, Vector3.One);
    public Matrix4x4 Matrix => Matrix4x4.CreateScale(S) * Matrix4x4.CreateFromQuaternion(R) * Matrix4x4.CreateTranslation(T);

    public static Pose Of(Matrix4x4 m)
    {
        if (!Matrix4x4.Decompose(m, out var s, out var r, out var t)) throw new InvalidDataException("a joint transform can't be decomposed into translation, rotation and scale");
        return new Pose(t, Quaternion.Normalize(r), s);
    }
}

// One frame of one bone's basis: offset (m), rotation, uniform scale.
public readonly record struct BasisSample(Vector3 Loc, Quaternion Q, float K);

public sealed class BoneKeys
{
    public List<(int Frame, Vector3 Degrees)> R = [];
    public List<(int Frame, Vector3 V)> T = [];
    public List<(int Frame, float K)> S = [];
    public bool Any => R.Count + T.Count + S.Count > 0;
}

public sealed record ClipResult(string Name, string File, int Frames, double Fps, int End, double RootSpeed, string Mode, double ToleranceMm,
    int Tries, double MaxErrorMm, double MaxErrorFrame, int RKeys, int TKeys, int SKeys, int BonesKeyed, int KeptEditsLines, bool? Loop)
{
    // Where the loop flag came from: given, kept from the file replaced, or measured (ClipCycles).
    public string? LoopWhy { get; init; }
}

public static class RigMath
{
    public const int HeadDecimals = 5;
    public const int RotDecimals = 4;
    public const int LengthDecimals = 4;
    public const int WeightDecimals = 3;
    public const int KeyRotDecimals = 3;
    public const int KeyLocDecimals = 5;
    public const int KeyScaleDecimals = 4;
    public const int MaxInfluences = 4;
    public const double MaxError = 0.0005;     // metres: a joint head or tail off the every-frame pose
    public const double SampleRate = 30.0;     // the importer's: the times the asset samples

    // What the editor writes for the float the text reads as (KdlValue.FormatFloat), value
    // rounded to `decimals` first.
    public static string Num(double value, int decimals)
    {
        var r = Math.Round(value, decimals, MidpointRounding.ToEven);
        if (r == 0) return "0";
        var text = KdlValue.FormatFloat((float)r);
        return text is "-0" or "" ? "0" : text;
    }

    public static float Round(double value, int decimals)
    {
        var r = (float)Math.Round(value, decimals, MidpointRounding.ToEven);
        return r == 0 ? 0f : r;
    }

    // Bare when KDL reads it as an identifier, else quoted (KdlWriter's rule).
    public static string KdlString(string text)
    {
        const string bad = "\\/(){};[]\"#= \t\r\n";
        var plain = text.Length > 0 && text is not ("true" or "false" or "null" or "inf" or "-inf" or "nan") && text.IndexOfAny(bad.ToCharArray()) < 0;
        if (plain)
        {
            var at = text[0] is '+' or '-' ? 1 : 0;
            if (at < text.Length && (char.IsDigit(text[at]) || (text[at] == '.' && at + 1 < text.Length && char.IsDigit(text[at + 1])))) plain = false;
        }
        return plain ? text : "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") + "\"";
    }

    // Blender's XYZ Euler (degrees): about X, then Y, then Z (RigImporter.EulerXyz).
    public static Quaternion EulerXyz(Vector3 degrees)
    {
        var r = degrees * (MathF.PI / 180f);
        return Quaternion.CreateFromAxisAngle(Vector3.UnitZ, r.Z) * Quaternion.CreateFromAxisAngle(Vector3.UnitY, r.Y) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, r.X);
    }

    // The XYZ Euler degrees of a rotation in double precision; with `near`, the equivalent angles
    // nearest it (no 360 degree jumps, the other of the two solutions when nearer). As
    // RigImporter.ToEulerXyz and blend_rig.matrix_to_euler.
    public static Vector3 ToEulerXyz(Quaternion q, Vector3? near = null)
    {
        double w = q.W, x = q.X, y = q.Y, z = q.Z;
        var n = Math.Sqrt(w * w + x * x + y * y + z * z);
        if (n > 0) { w /= n; x /= n; y /= n; z /= n; }
        double m00 = 1 - 2 * (y * y + z * z), m10 = 2 * (x * y + w * z);
        double m20 = 2 * (x * z - w * y), m21 = 2 * (y * z + w * x), m22 = 1 - 2 * (x * x + y * y);
        double m11 = 1 - 2 * (x * x + z * z), m12 = 2 * (y * z - w * x);
        var cy = Math.Sqrt(m00 * m00 + m10 * m10);
        (double X, double Y, double Z) first, second;
        if (cy > 1e-9)
        {
            first = (Math.Atan2(m21, m22), Math.Atan2(-m20, cy), Math.Atan2(m10, m00));
            second = (Math.Atan2(-m21, -m22), Math.Atan2(-m20, -cy), Math.Atan2(-m10, -m00));
        }
        else first = second = (Math.Atan2(-m12, m11), Math.Atan2(-m20, cy), 0.0);
        const double toDegrees = 180.0 / Math.PI;
        static Vector3 Degrees((double X, double Y, double Z) a) => new((float)(a.X * toDegrees), (float)(a.Y * toDegrees), (float)(a.Z * toDegrees));
        if (near is not { } p) return Degrees(first);
        static double Near(double a, double previous) => a + 2 * Math.PI * Math.Round((previous - a) / (2 * Math.PI));
        var pr = (p.X / toDegrees, p.Y / toDegrees, p.Z / toDegrees);
        var a = (Near(first.X, pr.Item1), Near(first.Y, pr.Item2), Near(first.Z, pr.Item3));
        var b = (Near(second.X, pr.Item1), Near(second.Y, pr.Item2), Near(second.Z, pr.Item3));
        var da = Math.Abs(a.Item1 - pr.Item1) + Math.Abs(a.Item2 - pr.Item2) + Math.Abs(a.Item3 - pr.Item3);
        var db = Math.Abs(b.Item1 - pr.Item1) + Math.Abs(b.Item2 - pr.Item2) + Math.Abs(b.Item3 - pr.Item3);
        return Degrees(da <= db ? a : b);
    }

    // The angle between two rotations, robust for small angles: 4 asin(|a - b| / 2), b on a's side.
    public static double QuatAngle(Quaternion a, Quaternion b)
    {
        double aw = a.W, ax = a.X, ay = a.Y, az = a.Z, bw = b.W, bx = b.X, by = b.Y, bz = b.Z;
        if (aw * bw + ax * bx + ay * by + az * bz < 0) { bw = -bw; bx = -bx; by = -by; bz = -bz; }
        var na = Math.Sqrt(aw * aw + ax * ax + ay * ay + az * az);
        var nb = Math.Sqrt(bw * bw + bx * bx + by * by + bz * bz);
        double dw = aw / na - bw / nb, dx = ax / na - bx / nb, dy = ay / na - by / nb, dz = az / na - bz / nb;
        var d = Math.Sqrt(dw * dw + dx * dx + dy * dy + dz * dz);
        return 4 * Math.Asin(Math.Min(1.0, d / 2));
    }

    public static Quaternion Slerp(Quaternion a, Quaternion b, float t)
    {
        if (Quaternion.Dot(a, b) < 0) b = Quaternion.Negate(b);
        return Quaternion.Normalize(Quaternion.Slerp(a, b, t));
    }

    public static Matrix4x4 Frame(Vector3 head, Vector3 rotDegrees) =>
        Matrix4x4.CreateFromQuaternion(EulerXyz(rotDegrees)) * Matrix4x4.CreateTranslation(head);

    // Bones from joint frames in model space (unit scale; any scale is taken out). parents: index
    // or -1, parents first. Lengths as given.
    public static List<RigBone> MakeBones(IReadOnlyList<string> names, IReadOnlyList<int> parents, IReadOnlyList<Matrix4x4> frames, IReadOnlyList<float> lengths)
    {
        var bones = new List<RigBone>();
        for (var j = 0; j < names.Count; j++)
        {
            var pose = Pose.Of(frames[j]);
            var rot = ToEulerXyz(pose.R);
            var bone = new RigBone
            {
                Name = names[j],
                ParentIndex = parents[j],
                Parent = parents[j] >= 0 ? names[parents[j]] : null,
                Head = new Vector3(Round(pose.T.X, HeadDecimals), Round(pose.T.Y, HeadDecimals), Round(pose.T.Z, HeadDecimals)),
                Rot = new Vector3(Round(rot.X, RotDecimals), Round(rot.Y, RotDecimals), Round(rot.Z, RotDecimals)),
                Length = Round(lengths[j], LengthDecimals),
            };
            bones.Add(bone);
        }
        Link(bones);
        return bones;
    }

    // Model and RestLocal from the written values; bones parents first.
    public static void Link(List<RigBone> bones)
    {
        for (var j = 0; j < bones.Count; j++)
        {
            var b = bones[j];
            b.Model = Frame(b.Head, b.Rot);
            if (b.ParentIndex >= 0)
            {
                Matrix4x4.Invert(bones[b.ParentIndex].Model, out var inverse);
                b.RestLocal = b.Model * inverse;
            }
            else b.RestLocal = b.Model;
        }
    }

    // The skeleton of a .mesh file, the one the engine plays: its bones, parents first (in file order when it
    // already is, else by depth), of a variant its parent's and then those it adds (hair, a loose hem), as
    // MeshFile.ResolveWith joins them. Every reader of bones comes here.
    public static List<RigBone> ReadBones(string meshPath) => ReadBones(Path.GetFullPath(meshPath), 0);

    private static List<RigBone> ReadBones(string meshPath, int depth)
    {
        var document = KdlDocument.Parse(File.ReadAllText(meshPath), meshPath);
        var parent = document.Node("parent")?.GetString(0);
        if (parent != null && depth >= 16) throw new InvalidDataException($"{meshPath}: its parents make a cycle");
        var list = parent == null ? [] : ReadBones(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(meshPath)!, parent)), depth + 1);
        var inherited = list.Select(b => b.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var node in document.Node("bones")?.Children ?? [])
        {
            if (node.Name != "bone") continue;
            var bone = new RigBone { Name = node.GetString(0) ?? "", Parent = node.Prop("parent")?.AsString(), Deform = node.PropBool("deform", true) };
            foreach (var c in node.Children ?? [])
                switch (c.Name)
                {
                    case "head": bone.Head = new Vector3(c.GetFloat(0), c.GetFloat(1), c.GetFloat(2)); break;
                    case "rot": bone.Rot = new Vector3(c.GetFloat(0), c.GetFloat(1), c.GetFloat(2)); break;
                    case "length": bone.Length = c.GetFloat(0); break;
                }
            if (inherited.Contains(bone.Name)) throw new InvalidDataException($"{meshPath}: bone {bone.Name}: its parent {parent} has it already");
            if (list.All(b => b.Name != bone.Name)) list.Add(bone);
        }
        if (list.Count == 0) throw new InvalidDataException($"{meshPath} has no bones");
        var index = list.Select((b, i) => (b.Name, i)).ToDictionary(x => x.Name, x => x.i);
        int Depth(RigBone b)
        {
            var d = 0;
            for (var p = b.Parent; p != null && index.TryGetValue(p, out var i); p = list[i].Parent)
                if (++d > list.Count) throw new InvalidDataException($"{meshPath}: bone {b.Name}'s parents make a cycle");
            return d;
        }
        // File order when parents come first (as written), else by depth.
        var parentsFirst = list.Select((b, i) => b.Parent == null || !index.TryGetValue(b.Parent, out var p) || p < i).All(x => x);
        var ordered = parentsFirst ? list : list.Select((b, i) => (b, i)).OrderBy(x => Depth(x.b)).ThenBy(x => x.i).Select(x => x.b).ToList();
        if (parentsFirst) foreach (var b in list) Depth(b);
        var at = ordered.Select((b, i) => (b.Name, i)).ToDictionary(x => x.Name, x => x.i);
        foreach (var b in ordered) b.ParentIndex = b.Parent != null && at.TryGetValue(b.Parent, out var p) ? p : -1;
        Link(ordered);
        return ordered;
    }

    // A bone's basis from its local pose (relative to its parent): local = rest * basis.
    public static BasisSample Basis(RigBone bone, Pose local)
    {
        var rest = Pose.Of(bone.RestLocal);
        var inverse = Quaternion.Inverse(rest.R);
        var loc = Vector3.Transform(local.T - rest.T, inverse);
        var q = Quaternion.Normalize(inverse * local.R);
        return new BasisSample(loc, q, (local.S.X + local.S.Y + local.S.Z) / 3f);
    }

    // Per bone, how far from its head its descendants (and its own tail) reach: a rotation error of
    // a radians moves them up to reach * a.
    public static double[] Reach(List<RigBone> bones)
    {
        var points = new List<Vector3>[bones.Count];
        for (var j = bones.Count - 1; j >= 0; j--)
        {
            var b = bones[j];
            points[j] ??= [];
            points[j].Add(b.Model.Translation);
            points[j].Add(Vector3.Transform(new Vector3(0, b.Length, 0), b.Model));
            if (b.ParentIndex >= 0) (points[b.ParentIndex] ??= []).AddRange(points[j]);
        }
        return bones.Select((b, j) => Math.Max(0.01, points[j].Max(p => (double)(p - b.Model.Translation).Length()))).ToArray();
    }

    // ---- keys ----

    private static List<int> ReduceChannel<T>(IReadOnlyList<T> values, Func<T, T, bool> close, Func<T, T, float, T> interpolate)
    {
        var n = values.Count;
        if (n <= 2) return Enumerable.Range(0, n).ToList();
        var keys = new List<int> { 0 };
        var i = 0;
        while (i < n - 1)
        {
            var j = i + 1;
            while (j + 1 < n)
            {
                var candidate = j + 1;
                var ok = true;
                for (var k = i + 1; k < candidate && ok; k++)
                    ok = close(interpolate(values[i], values[candidate], (k - i) / (float)(candidate - i)), values[k]);
                if (!ok) break;
                j = candidate;
            }
            keys.Add(j);
            i = j;
        }
        return keys;
    }

    public static BoneKeys[] BuildKeys(BasisSample[][] samples, List<RigBone> bones, double tolerance, bool lossless)
    {
        var reach = Reach(bones);
        var result = new BoneKeys[bones.Count];
        for (var j = 0; j < bones.Count; j++)
        {
            var frames = samples[j];
            var n = frames.Length;
            var rotTol = tolerance / reach[j];
            var locs = frames.Select(s => s.Loc).ToList();
            var quats = new List<Quaternion>();
            foreach (var s in frames)
            {
                var q = s.Q;
                if (quats.Count > 0 && Quaternion.Dot(quats[^1], q) < 0) q = Quaternion.Negate(q);
                quats.Add(q);
            }
            var scales = frames.Select(s => s.K).ToList();
            var eulers = new List<Vector3>();
            foreach (var q in quats) eulers.Add(ToEulerXyz(q, eulers.Count > 0 ? eulers[^1] : null));
            List<int> rot, loc, scale;
            var all = Enumerable.Range(0, n).ToList();
            if (lossless)
            {
                rot = quats.All(q => QuatAngle(q, Quaternion.Identity) < 1e-6) ? [] : all;
                loc = locs.All(v => v.Length() < 1e-6) ? [] : all;
                scale = scales.All(k => Math.Abs(k - 1) < 1e-6) ? [] : all;
            }
            else
            {
                if (quats.All(q => QuatAngle(q, Quaternion.Identity) <= rotTol)) rot = [];
                else if (quats.All(q => QuatAngle(q, quats[0]) <= rotTol)) rot = [0];
                else rot = ReduceChannel(quats, (a, b) => QuatAngle(a, b) <= rotTol, Slerp);
                if (locs.All(v => v.Length() <= tolerance)) loc = [];
                else if (locs.All(v => (v - locs[0]).Length() <= tolerance)) loc = [0];
                else loc = ReduceChannel(locs, (a, b) => (a - b).Length() <= tolerance, Vector3.Lerp);
                var scaleTol = tolerance / reach[j];
                if (scales.All(k => Math.Abs(k - 1) <= scaleTol)) scale = [];
                else if (scales.All(k => Math.Abs(k - scales[0]) <= scaleTol)) scale = [0];
                else scale = ReduceChannel(scales, (a, b) => Math.Abs(a - b) <= scaleTol, (a, b, t) => a + (b - a) * t);
            }
            result[j] = new BoneKeys
            {
                R = rot.Select(f => (f, new Vector3(Round(eulers[f].X, KeyRotDecimals), Round(eulers[f].Y, KeyRotDecimals), Round(eulers[f].Z, KeyRotDecimals)))).ToList(),
                T = loc.Select(f => (f, new Vector3(Round(locs[f].X, KeyLocDecimals), Round(locs[f].Y, KeyLocDecimals), Round(locs[f].Z, KeyLocDecimals)))).ToList(),
                S = scale.Select(f => (f, Round(scales[f], KeyScaleDecimals))).ToList(),
            };
        }
        return result;
    }

    // ---- checking a clip the way the importer bakes it ----

    private static (int A, int B, float T) Find(List<int> frames, double frame)
    {
        if (frame <= frames[0] || frames.Count == 1) return (0, 0, 0);
        if (frame >= frames[^1]) return (frames.Count - 1, frames.Count - 1, 0);
        int lo = 0, hi = frames.Count - 1;
        while (hi - lo > 1)
        {
            var mid = (lo + hi) / 2;
            if (frames[mid] <= frame) lo = mid;
            else hi = mid;
        }
        var span = frames[hi] - frames[lo];
        return (lo, hi, span > 0 ? (float)((frame - frames[lo]) / span) : 0);
    }

    // AnimFile.Sample: rotation slerped (shortest), offset and scale linear, held outside.
    public static Matrix4x4 BasisFromKeys(BoneKeys keys, double frame)
    {
        var q = Quaternion.Identity;
        if (keys.R.Count > 0)
        {
            var (a, b, t) = Find(keys.R.Select(k => k.Frame).ToList(), frame);
            var qa = EulerXyz(keys.R[a].Degrees);
            q = t <= 0 ? qa : Slerp(qa, EulerXyz(keys.R[b].Degrees), t);
        }
        var loc = Vector3.Zero;
        if (keys.T.Count > 0)
        {
            var (a, b, t) = Find(keys.T.Select(k => k.Frame).ToList(), frame);
            loc = t <= 0 ? keys.T[a].V : Vector3.Lerp(keys.T[a].V, keys.T[b].V, t);
        }
        var k1 = 1f;
        if (keys.S.Count > 0)
        {
            var (a, b, t) = Find(keys.S.Select(k => k.Frame).ToList(), frame);
            k1 = t <= 0 ? keys.S[a].K : keys.S[a].K + (keys.S[b].K - keys.S[a].K) * t;
        }
        return Matrix4x4.CreateScale(k1) * Matrix4x4.CreateFromQuaternion(q) * Matrix4x4.CreateTranslation(loc);
    }

    public static Matrix4x4 BasisFromSamples(BasisSample[] samples, double frame)
    {
        var n = samples.Length;
        var f0 = Math.Max(0, Math.Min(n - 1, (int)Math.Floor(frame)));
        var f1 = Math.Min(f0 + 1, n - 1);
        var t = (float)Math.Clamp(frame - f0, 0.0, 1.0);
        var (l0, q0, k0) = samples[f0];
        var (l1, q1, k1) = samples[f1];
        return Matrix4x4.CreateScale(k0 + (k1 - k0) * t) * Matrix4x4.CreateFromQuaternion(Slerp(q0, q1, t)) * Matrix4x4.CreateTranslation(Vector3.Lerp(l0, l1, t));
    }

    internal static void JointPoints(List<RigBone> bones, Func<int, Matrix4x4> basisOf, Matrix4x4[] world, List<Vector3> points)
    {
        points.Clear();
        for (var j = 0; j < bones.Count; j++)
        {
            var local = basisOf(j) * bones[j].RestLocal;
            world[j] = bones[j].ParentIndex >= 0 ? local * world[bones[j].ParentIndex] : local;
            points.Add(world[j].Translation);
            points.Add(Vector3.Transform(new Vector3(0, bones[j].Length, 0), world[j]));
        }
    }

    // Every joint's head and tail from world matrices (JointPoints' points).
    internal static void PointsOf(List<RigBone> bones, Matrix4x4[] world, List<Vector3> points)
    {
        points.Clear();
        for (var j = 0; j < bones.Count; j++)
        {
            points.Add(world[j].Translation);
            points.Add(Vector3.Transform(new Vector3(0, bones[j].Length, 0), world[j]));
        }
    }

    public static List<double> CheckFrames(int end, double fps)
    {
        var times = new SortedSet<double>();
        for (var f = 0; f <= end; f++) times.Add(f);
        var duration = end / fps;
        var count = Math.Max(1, (int)Math.Round(duration * SampleRate, MidpointRounding.ToEven) + 1);
        for (var i = 0; i < count; i++) times.Add(Math.Min(i / SampleRate, duration) * fps);
        return [.. times];
    }

    public static (double Error, double At) ClipError(List<RigBone> bones, BasisSample[][] samples, BoneKeys[] keys, int end, double fps)
    {
        double worst = 0, at = 0;
        var w1 = new Matrix4x4[bones.Count];
        var w2 = new Matrix4x4[bones.Count];
        var truth = new List<Vector3>();
        var built = new List<Vector3>();
        foreach (var frame in CheckFrames(end, fps))
        {
            JointPoints(bones, j => BasisFromSamples(samples[j], frame), w1, truth);
            JointPoints(bones, j => BasisFromKeys(keys[j], frame), w2, built);
            for (var i = 0; i < truth.Count; i++)
            {
                var d = (truth[i] - built[i]).Length();
                if (d > worst) { worst = d; at = frame; }
            }
        }
        return (worst, at);
    }

    // ---- the .anim text ----

    public static string AnimText(BoneKeys[] keys, List<RigBone> bones, int end, double fps, double rootSpeed, IReadOnlyList<(string Name, double Frame)> markers, bool? loop, string edits)
    {
        var sb = new StringBuilder("version 1\n");
        sb.Append($"anim fps={Num(fps, 6)} end={Num(end, 3)}");
        if (Num(rootSpeed, 6) != "0") sb.Append($" root_speed={Num(rootSpeed, 6)}");
        if (loop is { } l) sb.Append(l ? " loop=#true" : " loop=#false");
        sb.Append('\n');
        if (markers.Count > 0)
        {
            sb.Append("markers {\n");
            foreach (var (name, frame) in markers) sb.Append($"    marker {KdlString(name)} {Num(frame, 3)}\n");
            sb.Append("}\n");
        }
        for (var j = 0; j < bones.Count; j++)
        {
            var bone = keys[j];
            if (!bone.Any) continue;
            sb.Append($"bone {KdlString(bones[j].Name)} {{\n");
            foreach (var (f, e) in bone.R) sb.Append($"    r {f} {Num(e.X, KeyRotDecimals)} {Num(e.Y, KeyRotDecimals)} {Num(e.Z, KeyRotDecimals)}\n");
            foreach (var (f, v) in bone.T) sb.Append($"    t {f} {Num(v.X, KeyLocDecimals)} {Num(v.Y, KeyLocDecimals)} {Num(v.Z, KeyLocDecimals)}\n");
            foreach (var (f, k) in bone.S) sb.Append($"    s {f} {Num(k, KeyScaleDecimals)}\n");
            sb.Append("}\n");
        }
        return sb.ToString() + edits;
    }

    // Reduces, checks and writes one clip (samples: per bone, per frame). Keeps an existing file's
    // `edits` and (when loop is null) its loop flag.
    public static ClipResult WriteClip(string path, string name, List<RigBone> bones, BasisSample[][] samples, double fps, double rootSpeed, bool? loop, bool lossless = false,
        IReadOnlyList<(string Name, double Frame)>? markers = null)
    {
        var end = samples[0].Length - 1;
        var tolerance = MaxError / 2;
        BoneKeys[]? keys = null;
        double error = 0, at = 0;
        var tries = 0;
        if (!lossless)
        {
            while (tries < 8)
            {
                keys = BuildKeys(samples, bones, tolerance, false);
                (error, at) = ClipError(bones, samples, keys, end, fps);
                tries++;
                if (error <= MaxError) break;
                tolerance /= 2;
            }
            if (error > MaxError) keys = null;
        }
        var mode = "reduced";
        if (keys == null)
        {
            keys = BuildKeys(samples, bones, 0, true);
            (error, at) = ClipError(bones, samples, keys, end, fps);
            mode = "lossless";
        }
        var old = File.Exists(path) ? File.ReadAllText(path).Replace("\r\n", "\n") : "";
        var edits = ExistingEdits(old);
        // The flag: as given, else the replaced file's, else measured (a closed cycle loops).
        string why;
        if (loop != null) why = "given";
        else if (ExistingLoop(old) is { } kept)
        {
            loop = kept;
            why = "kept from the file it replaces";
        }
        else
        {
            var named = new Dictionary<string, BoneKeys>();
            for (var j = 0; j < bones.Count; j++) named[bones[j].Name] = keys[j];
            var cycle = ClipCycles.Measure(bones, new AnimFile(fps, end, rootSpeed, null, named));
            loop = cycle.Cyclic ? true : null;
            why = (cycle.Cyclic ? "measured: loops, " : "measured: left out (plays once), ") + cycle.Why;
        }
        var text = AnimText(keys, bones, end, fps, rootSpeed, markers ?? [], loop, edits);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, text);
        return new ClipResult(name, path, end + 1, fps, end, rootSpeed, mode, tolerance * 1000, tries, Math.Round(error * 1000, 4), at,
            keys.Sum(k => k.R.Count), keys.Sum(k => k.T.Count), keys.Sum(k => k.S.Count), keys.Count(k => k.Any), edits.Count(c => c == '\n'), loop) { LoopWhy = why };
    }

    // ---- reading a clip back (comparisons) ----

    public sealed record AnimFile(double Fps, int End, double RootSpeed, bool? Loop, Dictionary<string, BoneKeys> Bones);

    public static AnimFile ReadAnim(string path)
    {
        var document = KdlDocument.Parse(File.ReadAllText(path), path);
        var header = document.Node("anim") ?? throw new InvalidDataException($"{path}: no `anim` header");
        var bones = new Dictionary<string, BoneKeys>();
        foreach (var node in document.Nodes)
        {
            if (node.Name != "bone") continue;
            var keys = new BoneKeys();
            foreach (var c in node.Children ?? [])
                switch (c.Name)
                {
                    case "r": keys.R.Add(((int)c.GetFloat(0), new Vector3(c.GetFloat(1), c.GetFloat(2), c.GetFloat(3)))); break;
                    case "t": keys.T.Add(((int)c.GetFloat(0), new Vector3(c.GetFloat(1), c.GetFloat(2), c.GetFloat(3)))); break;
                    case "s": keys.S.Add(((int)c.GetFloat(0), c.GetFloat(1))); break;
                }
            bones[node.GetString(0) ?? ""] = keys;
        }
        bool? loop = header.Prop("loop") is { } l ? l.AsBool() : null;
        return new AnimFile(header.PropFloat("fps", 24), (int)header.PropFloat("end", 0), header.PropFloat("root_speed", 0), loop, bones);
    }

    // The largest distance between the two clips' joint heads and tails (model space, metres) over
    // the frames of the shorter, and where; per bone the worst too.
    // Both as the game plays them (their edits too, GameClip).
    public static (double Max, double At, string Bone, double Mean) AnimDistance(List<RigBone> bones, string pathA, string pathB)
    {
        var a = ReadAnim(pathA);
        var b = ReadAnim(pathB);
        var ga = new GameClip(bones, pathA);
        var gb = new GameClip(bones, pathB);
        var wa = new Matrix4x4[bones.Count];
        var wb = new Matrix4x4[bones.Count];
        var pa = new List<Vector3>();
        var pb = new List<Vector3>();
        double worst = 0, at = 0, sum = 0;
        var count = 0;
        var bone = "";
        for (var f = 0; f <= Math.Min(a.End, b.End); f++)
        {
            ga.World(f, wa);
            gb.World(f, wb);
            PointsOf(bones, wa, pa);
            PointsOf(bones, wb, pb);
            for (var i = 0; i < pa.Count; i++)
            {
                var d = (pa[i] - pb[i]).Length();
                sum += d;
                count++;
                if (d > worst) { worst = d; at = f; bone = bones[i / 2].Name; }
            }
        }
        return (worst, at, bone, count > 0 ? sum / count : 0);
    }

    public static (double Max, double At, string Bone, double Mean) AnimDistance(List<RigBone> bones, AnimFile a, AnimFile b)
    {
        var empty = new BoneKeys();
        var ka = bones.Select(x => a.Bones.GetValueOrDefault(x.Name) ?? empty).ToArray();
        var kb = bones.Select(x => b.Bones.GetValueOrDefault(x.Name) ?? empty).ToArray();
        var wa = new Matrix4x4[bones.Count];
        var wb = new Matrix4x4[bones.Count];
        var pa = new List<Vector3>();
        var pb = new List<Vector3>();
        double worst = 0, at = 0, sum = 0;
        var count = 0;
        var bone = "";
        for (var f = 0; f <= Math.Min(a.End, b.End); f++)
        {
            JointPoints(bones, j => BasisFromKeys(ka[j], f), wa, pa);
            JointPoints(bones, j => BasisFromKeys(kb[j], f), wb, pb);
            for (var i = 0; i < pa.Count; i++)
            {
                var d = (pa[i] - pb[i]).Length();
                sum += d;
                count++;
                if (d > worst) { worst = d; at = f; bone = bones[i / 2].Name; }
            }
        }
        return (worst, at, bone, count > 0 ? sum / count : 0);
    }

    // ---- existing files ----

    // (name, start, end) of each top-level KDL node in text: start at its line's start, end past
    // the newline that ends it. Quoted strings, raw strings and comments are skipped over.
    public static List<(string Name, int Start, int End)> TopLevelSpans(string text)
    {
        var spans = new List<(string, int, int)>();
        int i = 0, n = text.Length, depth = 0;
        int? nodeStart = null;
        var nodeName = "";
        while (i < n)
        {
            var c = text[i];
            if (c == '"')
            {
                i++;
                while (i < n && text[i] != '"') i += text[i] == '\\' ? 2 : 1;
                i++;
                continue;
            }
            if (c == '#' && i + 1 < n && text[i + 1] is '"' or '#')
            {
                var hashes = 0;
                while (i < n && text[i] == '#') { hashes++; i++; }
                var close = "\"" + new string('#', hashes);
                var end = text.IndexOf(close, Math.Min(i + 1, n), StringComparison.Ordinal);
                i = end < 0 ? n : end + close.Length;
                continue;
            }
            if (string.CompareOrdinal(text, i, "//", 0, 2) == 0)
            {
                var end = text.IndexOf('\n', i);
                i = end < 0 ? n : end;
                continue;
            }
            if (string.CompareOrdinal(text, i, "/*", 0, 2) == 0)
            {
                var end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? n : end + 2;
                continue;
            }
            if (c == '{') depth++;
            else if (c == '}') depth--;
            else if (c == '\n' && depth == 0 && nodeStart != null)
            {
                spans.Add((nodeName, nodeStart.Value, i + 1));
                nodeStart = null;
            }
            else if (depth == 0 && nodeStart == null && !char.IsWhiteSpace(c) && c != ';')
            {
                var j = i;
                while (j < n && !char.IsWhiteSpace(text[j]) && text[j] is not ('{' or ';')) j++;
                nodeStart = i == 0 ? 0 : text.LastIndexOf('\n', i - 1) + 1;
                nodeName = text[i..j];
            }
            i++;
        }
        if (nodeStart != null) spans.Add((nodeName, nodeStart.Value, n));
        return spans;
    }

    public static string ExistingEdits(string text)
    {
        foreach (var (name, start, end) in TopLevelSpans(text))
            if (name == "edits")
            {
                var section = text[start..end];
                return section.EndsWith('\n') ? section : section + "\n";
            }
        return "";
    }

    // The text with the `anim` header's loop flag set and every other byte as it was (the mesh
    // editor's AnimFile.WithLoop: the value replaced, or ` loop=#..` put at the header line's
    // end, before a trailing comment); CRLF kept.
    public static string WithLoopHeader(string text, bool loop)
    {
        foreach (var (name, start, _) in TopLevelSpans(text.Replace("\r\n", "\n")))
            if (name == "anim")
            {
                // The same offsets in a CRLF text: count the lines before it.
                var line = text.Replace("\r\n", "\n")[..start].Count(c => c == '\n');
                var at = 0;
                for (var l = 0; l < line; l++) at = text.IndexOf('\n', at) + 1;
                var end = text.IndexOf('\n', at);
                if (end < 0) end = text.Length;
                if (end > at && text[end - 1] == '\r') end--;
                var header = text[at..end];
                var value = loop ? "#true" : "#false";
                var match = System.Text.RegularExpressions.Regex.Match(header, @"(?<![\w-])loop\s*=\s*(#true|#false)(?![\w-])");
                string next;
                if (match.Success) next = string.Concat(header.AsSpan(0, match.Groups[1].Index), value, header.AsSpan(match.Groups[1].Index + match.Groups[1].Length));
                else
                {
                    if (header.Contains('{') || header.TrimEnd().EndsWith('\\')) throw new InvalidDataException("the `anim` header must be one line to set its loop");
                    var content = header.IndexOf("//", StringComparison.Ordinal) is var comment and >= 0 ? comment : header.Length;
                    var cut = header.AsSpan(0, content).TrimEnd().Length;
                    next = string.Concat(header.AsSpan(0, cut), " loop=", value, header.AsSpan(cut));
                }
                var result = string.Concat(text.AsSpan(0, at), next, text.AsSpan(end));
                if (ExistingLoop(result.Replace("\r\n", "\n")) != loop) throw new InvalidDataException("the `anim` header's loop couldn't be set");
                return result;
            }
        throw new InvalidDataException("no `anim` header");
    }

    public static bool? ExistingLoop(string text)
    {
        foreach (var (name, start, end) in TopLevelSpans(text))
            if (name == "anim")
            {
                var header = text[start..end];
                if (header.Contains("loop=#true")) return true;
                if (header.Contains("loop=#false")) return false;
                return null;
            }
        return null;
    }

    // Puts `clip name "path"` into the .mesh text's clips section (replacing a clip of that name),
    // adding the section after `bones` when there is none.
    public static string SetClip(string meshText, string name, string path)
    {
        var line = $"    clip {KdlString(name)} {KdlString(path)}\n";
        var spans = TopLevelSpans(meshText);
        var clips = spans.FindIndex(s => s.Name == "clips");
        if (clips >= 0)
        {
            var (_, start, end) = spans[clips];
            var section = meshText[start..end];
            var lines = section.Split('\n').ToList();
            var at = lines.FindIndex(l => l.TrimStart().StartsWith("clip ") && ClipName(l) == name);
            if (at >= 0) lines[at] = line.TrimEnd('\n');
            else
            {
                var close = lines.FindLastIndex(l => l.Trim() == "}");
                if (close < 0) throw new InvalidDataException("the .mesh's clips section has no closing brace on its own line");
                lines.Insert(close, line.TrimEnd('\n'));
            }
            return meshText[..start] + string.Join('\n', lines) + meshText[end..];
        }
        var bones = spans.FindIndex(s => s.Name == "bones");
        if (bones < 0) throw new InvalidDataException("the .mesh has no bones");
        var after = spans[bones].End;
        return meshText[..after] + "clips {\n" + line + "}\n" + meshText[after..];
    }

    private static string ClipName(string line)
    {
        var rest = line.TrimStart()[5..].TrimStart();
        if (rest.StartsWith('"'))
        {
            var sb = new StringBuilder();
            for (var i = 1; i < rest.Length && rest[i] != '"'; i++)
            {
                if (rest[i] == '\\' && i + 1 < rest.Length) i++;
                sb.Append(rest[i]);
            }
            return sb.ToString();
        }
        var space = rest.IndexOfAny([' ', '\t']);
        return space < 0 ? rest : rest[..space];
    }

    public static string SanitizeClipName(string name)
    {
        var at = name.LastIndexOf('|');
        if (at >= 0 && at + 1 < name.Length) name = name[(at + 1)..];
        var sb = new StringBuilder();
        foreach (var c in name.ToLowerInvariant())
            sb.Append(char.IsAsciiLetterOrDigit(c) ? c : '_');
        var s = sb.ToString().Trim('_');
        while (s.Contains("__")) s = s.Replace("__", "_");
        return s.Length > 0 ? s : "clip";
    }

    public static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
}
