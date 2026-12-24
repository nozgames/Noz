//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A skeletal animation clip: every joint's local pose sampled at a fixed rate (the importer
//  resamples whatever the source had), frame-major. Sampling interpolates between the two
//  nearest frames; nothing allocates.
//
//  The clip spans (FrameCount - 1) / SampleRate seconds. Looping wraps time over that span,
//  so a loop authored with its last frame equal to its first plays seamlessly.
//
//  Markers are named times in the clip (seconds from its first frame, sorted by time): a .anim
//  clip's markers. A game reads them at load to time a clip against its own events.
//
//  Loop is the clip's own flag (its .anim's `loop=#true`): whether it is meant to cycle. Sample
//  still takes the caller's loop; Animator3D plays a clip as its flag says.
//
//  Steady: a joint that hangs on a chain which sometimes moves without it (a gun on the bone of a
//  hand that has let go of it) is keyed against its chain to stand still. Each joint blended alone
//  between two frames, the two turns don't cancel there, and it shakes between the frames. Where
//  such a joint moves on its parent from one frame to the next, Sample blends where it is instead
//  and hangs it back on the chain as blended; where it doesn't, it rides its parent as before, to
//  the bit. The frames themselves are untouched.
//

using System.Numerics;

namespace NoZ;

public readonly struct ClipMarker(string name, float time)
{
    public readonly string Name = name;
    public readonly float Time = time;     // seconds from the clip's first frame
}

public sealed class AnimationClip3D
{
    public string Name { get; }
    public float SampleRate { get; }
    public int FrameCount { get; }
    public int JointCount { get; }
    // Speed (m/s) of the root motion the clip was authored with and that was removed to make
    // it play in place; 0 when unknown. Lets a game scale playback to ground speed.
    public float RootSpeed { get; }
    public JointPose[] Samples { get; }
    public ClipMarker[] Markers { get; }
    // The clip's own loop flag (its .anim's `loop=#true`; SkinnedMesh's "CLOP" chunk).
    public bool Loop { get; set; }
    public bool Additive { get; set; } // Identity-relative local offsets, never a full body pose.
    public float Duration => (FrameCount - 1) / SampleRate;

    public AnimationClip3D(string name, float sampleRate, int frameCount, int jointCount, float rootSpeed, JointPose[] samples, ClipMarker[]? markers = null)
    {
        if (!(sampleRate > 0)) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        if (frameCount < 1) throw new ArgumentOutOfRangeException(nameof(frameCount));
        if (samples.Length != frameCount * jointCount)
            throw new ArgumentException("Samples must hold frameCount x jointCount poses.", nameof(samples));
        Name = name;
        SampleRate = sampleRate;
        FrameCount = frameCount;
        JointCount = jointCount;
        RootSpeed = rootSpeed;
        Samples = samples;
        Markers = markers ?? [];
        Array.Sort(Markers, (a, b) => a.Time.CompareTo(b.Time));
    }

    private const float SteadyMove = 1e-4f;     // m between two frames, and the turn's quaternion off by as much (0.01 degrees)
    private int _steady = -1;
    private int[] _steadyChain = [];            // its ancestors, the parent first
    private JointPose[] _steadyAt = [];         // where it is at each frame, on the chain's root
    private bool[] _steadyMoves = [];           // it moves on its parent from this frame to the next

    // Load time: holds this joint steady between the frames (above); returns how many of the clip's steps it
    // changes. Nothing for an additive clip (offsets have no place), nor on a chain that is scaled.
    public int Steady(int joint, ReadOnlySpan<int> parents)
    {
        (_steady, _steadyChain, _steadyAt, _steadyMoves) = (-1, [], [], []);
        if (Additive || (uint)joint >= (uint)JointCount || parents[joint] < 0)
            return 0;
        var steps = 0;
        var moves = new bool[FrameCount];
        for (var f = 0; f + 1 < FrameCount; f++)
        {
            ref readonly var a = ref GetFrame(f)[joint];
            ref readonly var b = ref GetFrame(f + 1)[joint];
            var turn = Quaternion.Inverse(a.Rotation) * b.Rotation;
            moves[f] = Vector3.Distance(a.Translation, b.Translation) > SteadyMove || new Vector3(turn.X, turn.Y, turn.Z).Length() > SteadyMove;
            if (moves[f]) steps++;
        }
        if (steps == 0)
            return 0;
        var chain = new List<int>();
        for (var j = parents[joint]; j >= 0; j = parents[j]) chain.Add(j);
        var at = new JointPose[FrameCount];
        for (var f = 0; f < FrameCount; f++)
        {
            var frame = GetFrame(f);
            foreach (var j in chain)
                if (Vector3.Distance(frame[j].Scale, Vector3.One) > 1e-3f)
                    return 0;
            at[f] = frame[joint];
            foreach (var j in chain) at[f] = On(at[f], frame[j]);
        }
        (_steady, _steadyChain, _steadyAt, _steadyMoves) = (joint, [.. chain], at, moves);
        return steps;
    }

    // A pose on its parent, in the parent's parent's space (the parent unscaled).
    private static JointPose On(in JointPose pose, in JointPose parent) =>
        new(parent.Translation + Vector3.Transform(pose.Translation, parent.Rotation), parent.Rotation * pose.Rotation, pose.Scale);

    // The steady joint between two frames, on its parent as that is blended there.
    private JointPose SteadyPose(int f0, int f1, float t)
    {
        var a = GetFrame(f0);
        var b = GetFrame(f1);
        var parent = JointPose.Identity;
        for (var i = _steadyChain.Length - 1; i >= 0; i--)
            parent = On(JointPose.Lerp(a[_steadyChain[i]], b[_steadyChain[i]], t), parent);
        var at = JointPose.Lerp(_steadyAt[f0], _steadyAt[f1], t);
        var back = Quaternion.Inverse(parent.Rotation);
        return new JointPose(Vector3.Transform(at.Translation - parent.Translation, back), Quaternion.Normalize(back * at.Rotation), at.Scale);
    }

    private bool Steadies(int f0, float t) => _steady >= 0 && t > 0f && _steadyMoves[f0];

    // The time (seconds) of the marker with this name, or -1. Load time: compares strings.
    public float FindMarker(string name)
    {
        foreach (var marker in Markers)
            if (marker.Name == name)
                return marker.Time;
        return -1f;
    }

    public ReadOnlySpan<JointPose> GetFrame(int frame) => Samples.AsSpan(frame * JointCount, JointCount);

    // Time wrapped (loop) or clamped into [0, Duration].
    public float WrapTime(float time, bool loop)
    {
        var duration = Duration;
        if (duration <= 0) return 0;
        if (!loop) return Math.Clamp(time, 0, duration);
        time %= duration;
        return time < 0 ? time + duration : time;
    }

    // The local pose of every joint at time (seconds) into pose (JointCount long).
    public void Sample(float time, bool loop, Span<JointPose> pose)
    {
        if (pose.Length < JointCount)
            throw new ArgumentException("Pose is shorter than the clip's joint count.", nameof(pose));

        var frame = WrapTime(time, loop) * SampleRate;
        var f0 = Math.Clamp((int)frame, 0, FrameCount - 1);
        var f1 = Math.Min(f0 + 1, FrameCount - 1);
        var t = Math.Clamp(frame - f0, 0f, 1f);

        var a = GetFrame(f0);
        var b = GetFrame(f1);
        for (var j = 0; j < JointCount; j++)
            pose[j] = JointPose.Lerp(a[j], b[j], t);
        if (Steadies(f0, t))
            pose[_steady] = SteadyPose(f0, f1, t);
    }

    // The first count joints only (fewer when the clip has fewer: the others in pose left as they
    // are): a clip of a skeleton that extends another one sampled for the other alone (a kit's
    // clip on its body, the kit's prop bones after the body's left out).
    public void Sample(float time, bool loop, Span<JointPose> pose, int count)
    {
        count = Math.Min(Math.Min(count, JointCount), pose.Length);
        var frame = WrapTime(time, loop) * SampleRate;
        var f0 = Math.Clamp((int)frame, 0, FrameCount - 1);
        var f1 = Math.Min(f0 + 1, FrameCount - 1);
        var t = Math.Clamp(frame - f0, 0f, 1f);

        var a = GetFrame(f0);
        var b = GetFrame(f1);
        for (var j = 0; j < count; j++)
            pose[j] = JointPose.Lerp(a[j], b[j], t);
        if (_steady < count && Steadies(f0, t))
            pose[_steady] = SteadyPose(f0, f1, t);
    }

    // The same for the listed joints only (the others in pose left as they are).
    public void Sample(float time, bool loop, ReadOnlySpan<int> joints, Span<JointPose> pose)
    {
        var frame = WrapTime(time, loop) * SampleRate;
        var f0 = Math.Clamp((int)frame, 0, FrameCount - 1);
        var f1 = Math.Min(f0 + 1, FrameCount - 1);
        var t = Math.Clamp(frame - f0, 0f, 1f);

        var a = GetFrame(f0);
        var b = GetFrame(f1);
        foreach (var j in joints)
            if ((uint)j < (uint)JointCount && (uint)j < (uint)pose.Length)
                pose[j] = j == _steady && Steadies(f0, t) ? SteadyPose(f0, f1, t) : JointPose.Lerp(a[j], b[j], t);
    }
}

public static class Pose3D
{
    // to = lerp(to, from, weight) per joint: weight 0 keeps to, 1 takes from.
    public static void Blend(Span<JointPose> to, ReadOnlySpan<JointPose> from, float weight)
    {
        if (weight <= 0) return;
        var count = Math.Min(to.Length, from.Length);
        if (weight >= 1)
        {
            from[..count].CopyTo(to);
            return;
        }
        for (var j = 0; j < count; j++)
            to[j] = JointPose.Lerp(to[j], from[j], weight);
    }
}
