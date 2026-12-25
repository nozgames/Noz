//
//  Clips onto bones: a SourceClip (a GLB animation, an FBX take) becomes each bone's local pose
//  per frame, then the bases RigMath.WriteClip reduces and writes.
//
//  Exact (a rigged GLB's own animations onto the bones made from it): each joint's frame per
//  frame is its world, placed (the character's yaw, scale and offset) and with its bind scale
//  taken out; the local pose is that relative to its parent's frame.
//
//  A clip of another skeleton goes through AutoRig/ClipRule.cs.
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
