//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A small clip player for one skeleton (a SkinnedMesh's own joints and clips): an unmanaged
//  struct that allocates nothing, kept by its user per instance (a held prop, a prop on the
//  ground, anything with a few clips of its own).
//
//      var a = Animator3D.Start(mesh.FindClipIndex("bob"));       // its default clip, or -1: rest
//      a.Play(mesh.Clips, mesh.FindClipIndex("cast"));            // a one-shot: back to bob by itself
//      a.Update(mesh.Clips, dt);
//      a.Sample(mesh.Clips, mesh.RestPose, local);                // then ComputeWorld / skin
//
//  It has a default clip (-1: the rest pose) it returns to, a current clip with its time, and a
//  previous one it crossfades out of over the blend (BlendSeconds, Animator3D.Blend by default).
//  Each clip plays as its own flag says (AnimationClip3D.Loop):
//
//    - the default runs on its own clock from Start, underneath whatever else plays: a looping
//      default keeps cycling, one that doesn't loop plays once and holds its last frame;
//    - Play starts a clip from its first frame (the default too: its clock goes back to 0),
//      crossfading from what was showing;
//    - a looping clip keeps looping until another Play or a Stop;
//    - a one-shot plays to its end and blends back to the default by itself (held on its last
//      frame through the blend);
//    - Stop blends straight back to the default (a cancelled cast, a hit, a death).
//
//  A Play during a blend fades out of whichever of the two weighed more (no pose is kept), so a
//  quick second change can step a little; at 0.18 s it doesn't show.
//

using System.Numerics;

namespace NoZ;

public struct Animator3D
{
    public const float Blend = 0.18f;   // s: the crossfade Play and Stop use unless told otherwise
    public const int Rest = -1;

    public int Default;             // the clip it returns to (an index into the clips), -1: the rest pose
    public float DefaultTime;       // s, the default's own clock (wrapped when it loops, held at its end when not)
    public int Clip;                // what plays now (Default: the default, on DefaultTime)
    public float Time;              // s into Clip (not the default)
    public int From;                // what it fades out of, -1: the rest pose
    public float FromTime;          // s into From (not the default)
    public float Weight;            // Clip's weight over From, 0..1 (1: no blend)
    public float BlendSeconds;      // the blend's length
    public int Plays;               // clips started (Play), for whoever watches
    public int Returns;             // one-shots that ended and went back to the default

    // Playing its default (or the rest pose) from its first frame.
    public static Animator3D Start(int defaultClip) => new()
    {
        Default = defaultClip,
        Clip = defaultClip,
        From = Rest,
        Weight = 1f,
        BlendSeconds = Blend,
    };

    public readonly bool Blending => Weight < 1f;
    public readonly bool PlayingDefault => Clip == Default;

    // Seconds into what plays now.
    public readonly float CurrentTime => Clip == Default ? DefaultTime : Time;

    // Starts clip (an index into clips; -1: the rest pose) from its first frame, crossfading over
    // blend seconds (0: at once).
    public void Play(ReadOnlySpan<AnimationClip3D> clips, int clip, float blend = Blend)
    {
        if ((uint)clip >= (uint)clips.Length) clip = Rest;
        BeginFade(blend);
        Clip = clip;
        if (clip == Default)
            DefaultTime = 0f;
        else
            Time = 0f;
        Plays++;
    }

    // Back to the default over blend seconds (nothing when it plays the default already).
    public void Stop(float blend = Blend)
    {
        if (Clip == Default) return;
        BeginFade(blend);
        Clip = Default;
    }

    private void BeginFade(float blend)
    {
        // Out of whichever weighs more now.
        if (Weight >= 0.5f || From == Clip)
        {
            From = Clip;
            FromTime = Time;
        }
        BlendSeconds = blend;
        Weight = blend > 0f ? 0f : 1f;
        if (Weight >= 1f) From = Rest;
    }

    // Advances dt seconds: the clocks, the blend, a one-shot that reached its end back to the default.
    public void Update(ReadOnlySpan<AnimationClip3D> clips, float dt)
    {
        if (dt < 0f) dt = 0f;
        DefaultTime = Advance(clips, Default, DefaultTime, dt);
        if (Clip != Default)
            Time += dt;
        if (From != Default && From != Rest)
            FromTime += dt;
        if (Weight < 1f)
        {
            Weight = BlendSeconds > 0f ? MathF.Min(1f, Weight + dt / BlendSeconds) : 1f;
            if (Weight >= 1f) From = Rest;
        }
        if (Clip != Default && (uint)Clip < (uint)clips.Length && !clips[Clip].Loop && Time >= clips[Clip].Duration)
        {
            Stop(BlendSeconds > 0f ? BlendSeconds : Blend);
            Returns++;
        }
    }

    // The default's clock: wrapped when it loops (so it never grows), held at the end when not.
    private static float Advance(ReadOnlySpan<AnimationClip3D> clips, int clip, float time, float dt)
    {
        time += dt;
        if ((uint)clip >= (uint)clips.Length) return time;
        var c = clips[clip];
        var duration = c.Duration;
        if (duration <= 0f) return 0f;
        if (c.Loop) return time % duration;
        return MathF.Min(time, duration);
    }

    // The local pose of every joint (pose: the skeleton's joint count) from the clips, rest: the
    // skeleton's rest pose (for the rest pose, and joints a clip has none of). Allocation-free.
    public readonly void Sample(ReadOnlySpan<AnimationClip3D> clips, ReadOnlySpan<JointPose> rest, Span<JointPose> pose)
    {
        if (Weight >= 1f)
        {
            SampleOne(clips, rest, Clip, Clip == Default ? DefaultTime : Time, pose);
            return;
        }
        PoseBlend3D.Begin(pose);
        Add(clips, rest, Clip, Clip == Default ? DefaultTime : Time, Weight, pose);
        Add(clips, rest, From, From == Default ? DefaultTime : FromTime, 1f - Weight, pose);
        PoseBlend3D.End(pose, 1f, rest);
    }

    private static void SampleOne(ReadOnlySpan<AnimationClip3D> clips, ReadOnlySpan<JointPose> rest, int clip, float time, Span<JointPose> pose)
    {
        var n = Math.Min(pose.Length, rest.Length);
        rest[..n].CopyTo(pose);
        if ((uint)clip >= (uint)clips.Length) return;
        var c = clips[clip];
        c.Sample(time, c.Loop, pose, pose.Length);
    }

    private static void Add(ReadOnlySpan<AnimationClip3D> clips, ReadOnlySpan<JointPose> rest, int clip, float time, float weight, Span<JointPose> pose)
    {
        if (weight <= 0f) return;
        if ((uint)clip >= (uint)clips.Length)
        {
            PoseBlend3D.Add(pose, rest, weight);
            return;
        }
        var c = clips[clip];
        PoseBlend3D.AddClip(pose, c, time, c.Loop, weight);
        // Joints past the clip's (a clip of a smaller skeleton): their rest.
        if (c.JointCount < pose.Length && c.JointCount < rest.Length)
            PoseBlend3D.Add(pose[c.JointCount..], rest[c.JointCount..], weight);
    }

    // The weight clip has in the pose now (0 when it isn't showing).
    public readonly float WeightOf(int clip) =>
        (Clip == clip ? Weight : 0f) + (Weight < 1f && From == clip ? 1f - Weight : 0f);
}
