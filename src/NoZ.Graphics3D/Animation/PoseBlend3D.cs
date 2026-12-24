//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  N-way pose blending (blend spaces, sync groups): any number of weighted poses or clip
//  samples are accumulated per joint and normalized once, so the result does not depend on
//  the order they were added in (unlike chaining two-way lerps):
//
//      Begin(acc)
//      AddClip(acc, run, t0, 0.6)  AddClip(acc, strafe, t1, 0.3)  Add(acc, idlePose, 0.1)
//      End(acc, 1.0)
//
//  Translation and scale are weighted averages. Rotations are a normalized weighted sum of
//  quaternions (each flipped into the hemisphere of the running sum first, so q and -q add up
//  instead of cancelling): the N-way form of nlerp, exact for two poses and very close to the
//  true weighted mean for the small spreads of a blend space. Nothing allocates.
//

using System.Numerics;

namespace NoZ;

public static class PoseBlend3D
{
    // Clears the accumulator (every joint zero; Add / AddClip then End).
    public static void Begin(Span<JointPose> acc)
    {
        for (var j = 0; j < acc.Length; j++)
            acc[j] = new JointPose(Vector3.Zero, new Quaternion(0f, 0f, 0f, 0f), Vector3.Zero);
    }

    // acc += pose * weight.
    public static void Add(Span<JointPose> acc, ReadOnlySpan<JointPose> pose, float weight)
    {
        if (weight <= 0f) return;
        var count = Math.Min(acc.Length, pose.Length);
        for (var j = 0; j < count; j++)
            Accumulate(ref acc[j], pose[j], weight);
    }

    // acc += clip sampled at time * weight (the two nearest frames added with their shares, so
    // no scratch pose is needed).
    public static void AddClip(Span<JointPose> acc, AnimationClip3D clip, float time, bool loop, float weight)
    {
        if (weight <= 0f) return;
        var frame = clip.WrapTime(time, loop) * clip.SampleRate;
        var f0 = Math.Clamp((int)frame, 0, clip.FrameCount - 1);
        var f1 = Math.Min(f0 + 1, clip.FrameCount - 1);
        var t = Math.Clamp(frame - f0, 0f, 1f);
        var a = clip.GetFrame(f0);
        var b = clip.GetFrame(f1);
        var count = Math.Min(acc.Length, clip.JointCount);
        var wa = weight * (1f - t);
        var wb = weight * t;
        for (var j = 0; j < count; j++)
        {
            if (wa > 0f) Accumulate(ref acc[j], a[j], wa);
            if (wb > 0f) Accumulate(ref acc[j], b[j], wb);
        }
    }

    // Normalizes the accumulator: totalWeight is the sum of the weights added (the same for
    // every joint). A joint nothing was added to keeps fallback's pose when given, else identity.
    public static void End(Span<JointPose> acc, float totalWeight, ReadOnlySpan<JointPose> fallback = default)
    {
        var inverse = totalWeight > 1e-8f ? 1f / totalWeight : 0f;
        for (var j = 0; j < acc.Length; j++)
        {
            ref var p = ref acc[j];
            var q = p.Rotation;
            var length = q.Length();
            if (inverse == 0f || length < 1e-8f)
            {
                p = j < fallback.Length ? fallback[j] : JointPose.Identity;
                continue;
            }
            p.Rotation = q * (1f / length);
            p.Translation *= inverse;
            p.Scale *= inverse;
        }
    }

    // One call for a whole blend: poses[i] * weights[i] (weights need not sum to 1).
    public static void Blend(Span<JointPose> result, ReadOnlySpan<JointPose> a, float wa, ReadOnlySpan<JointPose> b, float wb)
    {
        Begin(result);
        Add(result, a, wa);
        Add(result, b, wb);
        End(result, MathF.Max(0f, wa) + MathF.Max(0f, wb));
    }

    private static void Accumulate(ref JointPose acc, in JointPose p, float w)
    {
        var q = p.Rotation;
        if (Quaternion.Dot(acc.Rotation, q) < 0f)
            q = -q;
        acc.Rotation += q * w;
        acc.Translation += p.Translation * w;
        acc.Scale += p.Scale * w;
    }
}
