//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  How a mesh's swinging bones hang through a clip: the engine's own Swing3D by the mesh's own numbers (its `swing`), stepped as a game does
//  at 60 frames a second. A loop has gone round until it repeats; what plays once begins from its first pose, held a while. How fast the
//  game moves him over the ground makes no difference, for at an even speed nothing swings; a loop that goes somewhere itself goes on from there.
//  What the clip alone hasn't, a call can ask for: that he is at a speed at once as it begins, a dash or a knock (Take.Pushed), and that
//  the game draws what swings (Take.Drawn).
//
//  A take of the running game in which they move has them as the game drew them, and they stay so. The poses the tool bends a body into
//  are no motion: there they rest.
//

using System.Numerics;

namespace NoZ.Art;

public sealed class Swung
{
    public const float FramesPerSecond = 60f;
    private const float Held = 1f;                      // seconds
    private const int Rounds = 12;
    private const float Same = 0.9999f;                 // of two turns, the cosine of half between them: 1.6 degrees

    private readonly int[] _joints;
    private readonly float _step;
    public readonly Quaternion[] Turns;                 // [frame * bones + bone]

    private Swung(int[] joints, float step, Quaternion[] turns) => (_joints, _step, Turns) = (joints, step, turns);

    public void Into(JointPose[] pose, float time)
    {
        var at = Math.Clamp(time / _step, 0f, Turns.Length / _joints.Length - 1);
        var (frame, part) = ((int)at, at - (int)at);
        for (var n = 0; n < _joints.Length; n++)
        {
            var turn = Turns[frame * _joints.Length + n];
            pose[_joints[n]].Rotation = part < 1e-4f ? turn : Quaternion.Slerp(turn, Turns[(frame + 1) * _joints.Length + n], part);
        }
    }

    // Null: nothing swings in it.
    public static Swung? Of(Take take)
    {
        if (SwingRig.Authored(take.Mesh) is not { BoneCount: > 0 } rig) return null;
        using var spent = Spent.On(Spent.Swung);
        int[] joints = [.. rig.Bones.Take(rig.BoneCount).Select(b => b.Joint)];
        var (mesh, clip) = (take.Mesh, take.Clip);
        if (take.File.Travels && joints.Any(j => Enumerable.Range(0, clip.FrameCount).Any(f => MathF.Abs(Quaternion.Dot(clip.Samples[f * clip.JointCount + j].Rotation, mesh.RestPose[j].Rotation)) < Same))) return null;

        var count = Math.Max(1, (int)MathF.Round(clip.Duration * FramesPerSecond));
        var step = clip.Duration > 0f ? clip.Duration / count : 1f / FramesPerSecond;
        var (poses, offsets, world) = (new JointPose[count + 1][], new JointPose[mesh.JointCount], new Matrix4x4[mesh.JointCount]);
        for (var f = 0; f <= count; f++) take.Unswung(f * step, poses[f] = new JointPose[mesh.JointCount], offsets);

        var (turns, state, pose) = (new Quaternion[(count + 1) * joints.Length], new SwingState(), new JointPose[mesh.JointCount]);
        void Step(int f, Vector3 place, float dt)
        {
            poses[f].CopyTo(pose, 0);
            Swing3D.Step(rig, ref state, pose, place, Quaternion.Identity, dt, drawn: take.Drawn);
        }
        bool Keep(int f)
        {
            var same = true;
            for (var n = 0; n < joints.Length; n++)
            {
                ref var turn = ref turns[f * joints.Length + n];
                same &= MathF.Abs(Quaternion.Dot(turn, pose[joints[n]].Rotation)) >= Same;
                turn = pose[joints[n]].Rotation;
            }
            return same;
        }

        var pushed = Vector3.TransformNormal(take.Pushed, mesh.RootTransform);
        Vector3 Gone(int f) => pushed * (f * step);

        for (var f = 0; f < Held * FramesPerSecond; f++) Step(0, Vector3.Zero, 1f / FramesPerSecond);
        Keep(0);
        if (!clip.Loop || clip.Duration <= 0f)
        {
            for (var f = 1; f <= count; f++) { Step(f, Gone(f), step); Keep(f); }
            return new Swung(joints, step, turns);
        }

        // Where it stands at the end of a round, all joints of it alike.
        Vector3 Middle(int f)
        {
            mesh.ComputeWorld(poses[f], world);
            return world.Aggregate(Vector3.Zero, (sum, m) => sum + m.Translation) / world.Length;
        }
        var gone = (Middle(count) - Middle(0)) with { Y = 0f };
        var rounds = 0;
        for (; rounds < Rounds; rounds++)
        {
            var same = true;
            for (var f = 1; f <= count; f++) { Step(f, gone * rounds, step); same &= Keep(f); }
            Array.Copy(turns, count * joints.Length, turns, 0, joints.Length);       // its end is its beginning
            if (same) { rounds++; break; }
        }
        // Pushed in the round after it hangs as ever.
        if (pushed != Vector3.Zero) for (var f = 1; f <= count; f++) { Step(f, gone * rounds + Gone(f), step); Keep(f); }
        return new Swung(joints, step, turns);
    }
}
