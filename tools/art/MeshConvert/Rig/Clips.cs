//
//  Clips onto bones: a SourceClip (a GLB animation, an FBX take) becomes each bone's local pose
//  per frame, then the bases RigMath.WriteClip reduces and writes.
//
//  Exact (a rigged GLB's own animations onto the bones made from it): each joint's frame per
//  frame is its world, placed (the character's yaw, scale and offset) and with its bind scale
//  taken out; the local pose is that relative to its parent's frame.
//
//  Retarget (a clip file onto an existing .mesh's bones): joints matched by name, exact, else
//  without a "namespace:" prefix and case (mixamorig:Hips, mixamorig1:Hips, Hips). The source is
//  turned about Y first to face as the target does (the best fit of the matched joints' rest
//  positions), so a clip exported facing another way still walks forward. Then per joint, with
//  C = R_source_rest^-1 * R_target_rest (world rest rotations: what is left is each joint's own
//  axes, another exporter's bone orientation, or a rest that differs a little):
//
//    local (default): the source joint's pose relative to
//      its rest in its parent (basis B, offset t) becomes C^-1 B C and C^-1 t * unit on the
//      target's rest, unit = the target's thigh + shin lengths over the source's;
//    world (--retarget world):
//      R_target(t) = R_source(t) * C, local = parent_target_world(t)^-1 * R_target(t); only the
//      root moves, by the source's motion from its rest times unit.
//
//  Bones the clip lacks hold their rest. --in-place removes the root's horizontal drift from the
//  first frame to the last, centres the rest of its sway over its rest and records the drift's
//  speed as root_speed (m/s); --close spreads each bone's
//  end-to-start difference over the clip so it loops without a pop.
//
//  Frames: duration * fps + 1 (rounded), the last at the clip's end; 24 fps by default.
//

using System.Numerics;

namespace MeshConvert.Rig;

public sealed class SourceClip
{
    public string Name = "";
    public string[] Names = [];
    public int[] Parents = [];                          // each node's parent node, -1 at the top
    public Matrix4x4[] Rest = [];                       // each node's world at rest (bind), our space
    public double Duration;                             // seconds
    public Action<double, Matrix4x4[]> WorldsAt = (_, _) => { };

    public static SourceClip FromGlb(GlbSkin skin, GlbClip clip) => new()
    {
        Name = clip.Name,
        Names = skin.Names,
        Parents = skin.Parents,
        Rest = skin.Bind,
        Duration = Math.Max(0, clip.End - clip.Start),
        WorldsAt = (time, into) => skin.WorldsAt(clip, clip.Start + time, into),
    };

    // The first clip of a .glb (skinned) or .fbx file.
    public static SourceClip Load(string path)
    {
        if (path.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase)) return Fbx.FbxClips.Read(path);
        var skin = Glb.LoadSkeleton(path);
        if (skin.Clips.Count == 0) throw new InvalidDataException($"{path}: no animation");
        return FromGlb(skin, skin.Clips[0]);
    }
}

public static class Clips
{
    public const double DefaultFps = 24;

    public static int FrameCount(double duration, double fps) => Math.Max(1, (int)Math.Round(duration * fps, MidpointRounding.AwayFromZero) + 1);

    public static double TimeOf(int frame, double fps, double duration) => Math.Min(frame / fps, duration);

    public static string NormalizeJointName(string name)
    {
        var at = name.LastIndexOf(':');
        return (at >= 0 ? name[(at + 1)..] : name).ToLowerInvariant();
    }

    // Exact: bones[j] is clip joint j. place: the placement applied to the model; unscale[j]:
    // 1 / the joint's bind scale after placement.
    public static Pose[][] Exact(List<RigBone> bones, SourceClip clip, Matrix4x4 place, float[] unscale, double fps)
    {
        var count = FrameCount(clip.Duration, fps);
        var frames = new Pose[count][];
        var worlds = new Matrix4x4[clip.Names.Length];
        var frame = new Matrix4x4[bones.Count];
        for (var f = 0; f < count; f++)
        {
            clip.WorldsAt(TimeOf(f, fps, clip.Duration), worlds);
            frames[f] = new Pose[bones.Count];
            for (var j = 0; j < bones.Count; j++)
            {
                frame[j] = Matrix4x4.CreateScale(unscale[j]) * worlds[j] * place;
                var local = frame[j];
                if (bones[j].ParentIndex >= 0)
                {
                    Matrix4x4.Invert(frame[bones[j].ParentIndex], out var inverse);
                    local = frame[j] * inverse;
                }
                frames[f][j] = Pose.Of(local);
            }
        }
        return frames;
    }

    private static Quaternion RotationOf(Matrix4x4 m) =>
        Matrix4x4.Decompose(m, out _, out var r, out _) ? Quaternion.Normalize(r) : Quaternion.Identity;

    public static readonly string[] LegJoints = ["leftleg", "leftfoot", "rightleg", "rightfoot"];

    // How the clip's pose locations scale onto the target: its
    // thigh and shin lengths over the source's (what the hips stand on), else the whole
    // skeleton's (each matched joint's offset from its parent).
    public static float Unit(List<RigBone> bones, SourceClip clip, int[] source)
    {
        double Offset(int j, bool target)
        {
            var p = bones[j].ParentIndex;
            if (p < 0 || source[j] < 0 || source[p] < 0) return -1;
            return target
                ? (bones[j].Model.Translation - bones[p].Model.Translation).Length()
                : (clip.Rest[source[j]].Translation - clip.Rest[source[p]].Translation).Length();
        }
        double t = 0, s = 0;
        var legs = LegJoints.Select(n => bones.FindIndex(b => NormalizeJointName(b.Name) == n)).ToArray();
        if (legs.All(j => j >= 0 && Offset(j, true) >= 0))
            foreach (var j in legs) { t += Offset(j, true); s += Offset(j, false); }
        else
            for (var j = 0; j < bones.Count; j++)
                if (Offset(j, true) >= 0) { t += Offset(j, true); s += Offset(j, false); }
        return s > 1e-9 ? (float)(t / s) : 1f;
    }

    // mode "local" (the default: each joint's pose relative to its rest,
    // in its parent, re-expressed on the target's bone axes) or "world" (each
    // joint's world turn from its rest). `turned` (degrees) and `scale`: the turn and the location scale found, for the report.
    public static Pose[][] Retarget(List<RigBone> bones, SourceClip clip, double fps, string mode, out int matched, out List<string> missing, out float turned, out float scale)
    {
        if (mode is not ("local" or "world")) throw new ArgumentException($"--retarget {mode}: local or world");
        var byName = new Dictionary<string, int>(StringComparer.Ordinal);
        var byNormalized = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < clip.Names.Length; i++)
        {
            byName.TryAdd(clip.Names[i], i);
            byNormalized.TryAdd(NormalizeJointName(clip.Names[i]), i);
        }
        var count = bones.Count;
        var source = new int[count];
        matched = 0;
        missing = [];
        for (var j = 0; j < count; j++)
        {
            source[j] = byName.TryGetValue(bones[j].Name, out var s) ? s : byNormalized.TryGetValue(NormalizeJointName(bones[j].Name), out s) ? s : -1;
            if (source[j] >= 0) matched++;
            else missing.Add(bones[j].Name);
        }
        if (matched == 0) throw new InvalidDataException($"clip '{clip.Name}' shares no joint name with the skeleton ({bones[0].Name}, ...)");

        // The two skeletons may face different ways (a character turned at conversion, a clip
        // file as exported): the turn about Y that best lays the source's rest joints (about its
        // root) over the target's is applied to the source first, so the clip's motion turns with
        // it. What is left of each joint's rest difference is its own axes (another exporter's
        // bone orientation), taken out per joint below.
        var turn = Matrix4x4.CreateRotationY(Facing(bones, clip, source, out turned));
        var n = clip.Names.Length;
        var srcRest = clip.Rest.Select(m => m * turn).ToArray();
        var srcRestLocal = new Pose[n];
        for (var i = 0; i < n; i++)
            srcRestLocal[i] = Pose.Of(clip.Parents[i] >= 0 && Matrix4x4.Invert(srcRest[clip.Parents[i]], out var pi) ? srcRest[i] * pi : srcRest[i]);
        // Per joint, the source's rest axes onto the target's: C = R_source_rest^-1 R_target_rest.
        var c = new Quaternion[count];
        for (var j = 0; j < count; j++)
            if (source[j] >= 0) c[j] = Quaternion.Normalize(Quaternion.Inverse(RotationOf(srcRest[source[j]])) * RotationOf(bones[j].Model));
        var unit = Unit(bones, clip, source);
        scale = unit;

        var restLocal = bones.Select(b => Pose.Of(b.RestLocal)).ToArray();
        var frames = FrameCount(clip.Duration, fps);
        var result = new Pose[frames][];
        var worlds = new Matrix4x4[n];
        var world = new Matrix4x4[count];
        for (var f = 0; f < frames; f++)
        {
            clip.WorldsAt(TimeOf(f, fps, clip.Duration), worlds);
            for (var i = 0; i < n; i++) worlds[i] *= turn;
            result[f] = new Pose[count];
            for (var j = 0; j < count; j++)
            {
                var parentWorld = bones[j].ParentIndex < 0 ? Matrix4x4.Identity : world[bones[j].ParentIndex];
                var pose = restLocal[j];
                var i = source[j];
                if (i >= 0 && mode == "local")
                {
                    var p = clip.Parents[i];
                    var local = Pose.Of(p >= 0 && Matrix4x4.Invert(worlds[p], out var pi) ? worlds[i] * pi : worlds[i]);
                    var rest = srcRestLocal[i];
                    var inverse = Quaternion.Inverse(rest.R);
                    var basis = Quaternion.Normalize(inverse * local.R);
                    var offset = Vector3.Transform(local.T - rest.T, inverse);
                    var ci = Quaternion.Inverse(c[j]);
                    basis = Quaternion.Normalize(ci * basis * c[j]);
                    offset = Vector3.Transform(offset, ci) * unit;
                    pose = pose with { R = Quaternion.Normalize(pose.R * basis), T = pose.T + Vector3.Transform(offset, pose.R) };
                }
                else if (i >= 0)
                {
                    var now = worlds[i];
                    var rotation = RotationOf(now) * c[j];
                    pose = pose with { R = Quaternion.Normalize(Quaternion.Inverse(RotationOf(parentWorld)) * rotation) };
                    if (bones[j].ParentIndex < 0)
                        pose = pose with { T = bones[j].Model.Translation + (now.Translation - srcRest[i].Translation) * unit };
                }
                result[f][j] = pose;
                world[j] = pose.Matrix * parentWorld;
            }
        }
        return result;
    }

    // The source's turn about Y (radians) onto the target, from the matched joints' rest
    // positions about their roots; `degrees` for the report.
    public static float Facing(List<RigBone> bones, SourceClip clip, int[] source, out float degrees)
    {
        var root = bones.FindIndex(b => b.ParentIndex < 0);
        degrees = 0;
        if (root < 0 || source[root] < 0) return 0;
        var targetRoot = bones[root].Model.Translation;
        var sourceRoot = clip.Rest[source[root]].Translation;
        double cross = 0, dot = 0;
        for (var j = 0; j < bones.Count; j++)
        {
            if (source[j] < 0) continue;
            var t = bones[j].Model.Translation - targetRoot;
            var s = clip.Rest[source[j]].Translation - sourceRoot;
            cross += s.Z * t.X - s.X * t.Z;
            dot += s.X * t.X + s.Z * t.Z;
        }
        if (Math.Abs(cross) + Math.Abs(dot) < 1e-9) return 0;
        // CreateRotationY(a) takes (x, z) to (x cos a + z sin a, -x sin a + z cos a).
        var angle = (float)Math.Atan2(cross, dot);
        degrees = MathF.Round(angle * 180 / MathF.PI, 1);
        return MathF.Abs(degrees) < 0.5f ? 0 : angle;
    }

    // Puts the root in place: its horizontal drift from the
    // first frame to the last is removed and its remaining sway centred over its rest; height as
    // it is. Returns the removed motion's speed (m/s).
    public static double InPlace(List<RigBone> bones, Pose[][] frames, double fps)
    {
        var root = bones.FindIndex(b => b.ParentIndex < 0);
        var n = frames.Length;
        if (root < 0 || n < 2) return 0;
        var rest = bones[root].RestLocal.Translation;
        var first = frames[0][root].T;
        var last = frames[n - 1][root].T;
        var drift = new Vector3(last.X - first.X, 0, last.Z - first.Z);
        var residual = new Vector3[n];
        var mean = Vector3.Zero;
        for (var f = 0; f < n; f++)
        {
            var h = frames[f][root].T;
            residual[f] = new Vector3(h.X - first.X, 0, h.Z - first.Z) - drift * (f / (float)(n - 1));
            mean += residual[f] / n;
        }
        for (var f = 0; f < n; f++)
        {
            var h = frames[f][root].T;
            frames[f][root] = frames[f][root] with { T = new Vector3(rest.X + residual[f].X - mean.X, h.Y, rest.Z + residual[f].Z - mean.Z) };
        }
        return drift.Length() / ((n - 1) / fps);
    }

    // Spreads each bone's end-to-start difference over the clip: the last frame equals the first.
    public static void Close(Pose[][] frames)
    {
        var n = frames.Length;
        if (n < 2) return;
        for (var j = 0; j < frames[0].Length; j++)
        {
            var q0 = frames[0][j].R;
            var qn = frames[n - 1][j].R;
            if (Quaternion.Dot(q0, qn) < 0) qn = Quaternion.Negate(qn);
            var d = Quaternion.Normalize(q0 * Quaternion.Inverse(qn));
            var dt = frames[0][j].T - frames[n - 1][j].T;
            for (var f = 0; f < n; f++)
            {
                var u = f / (float)(n - 1);
                var p = frames[f][j];
                frames[f][j] = p with { R = Quaternion.Normalize(Quaternion.Slerp(Quaternion.Identity, d, u) * p.R), T = p.T + dt * u };
            }
        }
    }

    // Per bone, per frame: the bases.
    public static BasisSample[][] Bases(List<RigBone> bones, Pose[][] frames)
    {
        var result = new BasisSample[bones.Count][];
        for (var j = 0; j < bones.Count; j++)
        {
            result[j] = new BasisSample[frames.Length];
            for (var f = 0; f < frames.Length; f++) result[j][f] = RigMath.Basis(bones[j], frames[f][j]);
        }
        return result;
    }
}
