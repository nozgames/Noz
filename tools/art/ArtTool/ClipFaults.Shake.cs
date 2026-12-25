//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A joint that goes to and fro in every frame: each step is too small for a jump (Pops), and together they are a
//  tremble nobody makes. Against what carries it, at the frames of the file.
//

using System.Numerics;

namespace NoZ.Art;

public static partial class ClipFaults
{
    private const float ShakeTurn = 8f, ShakeReach = 0.012f, ShakeBack = 0.35f;    // degrees a frame; what hangs on it goes this far, of the height; so much of a step is left after the next
    private const int ShakeFrames = 5;

    private static void Shakes(Motion motion, List<ClipFault> found)
    {
        var parents = motion.Take.Mesh.Parents;
        var every = Math.Max((int)MathF.Round(motion.Take.Clip.SampleRate / motion.Take.Fps), 1);
        var count = (motion.Count - 1) / every + 1;
        if (count < ShakeFrames + 2) return;
        (int From, int To, float Far, int Joint, float Weight) worst = default;
        var joints = 0;
        for (var j = 0; j < parents.Length; j++)
        {
            var reach = 0f;
            for (var c = j + 1; c < parents.Length; c++)
                for (var p = parents[c]; p >= j; p = parents[p]) if (p == j) reach = MathF.Max(reach, Vector3.Distance(motion.Rest[c], motion.Rest[j]));
            var least = MathF.Max(ShakeTurn, ShakeReach * motion.Height / MathF.Max(reach, 1e-4f) * (180f / MathF.PI));
            var turns = new Quaternion[count];
            for (var f = 0; f < count; f++) turns[f] = parents[j] < 0 ? motion.Turned(f * every, j) : Quaternion.Conjugate(motion.Turned(f * every, parents[j])) * motion.Turned(f * every, j);
            bool Back(int f) => f > 0 && f + 1 < count && Between(turns[f - 1], turns[f]) is var step && step >= least && Between(turns[f - 1], turns[f + 1]) < ShakeBack * step;
            var its = Runs(count, Back).Where(r => r.To - r.From + 1 >= ShakeFrames).ToArray();
            if (its.Length == 0) continue;
            joints++;
            foreach (var (from, to) in its)
                if (Enumerable.Range(from, to - from + 1).Average(f => Between(turns[f - 1], turns[f])) is var far && far / least > worst.Weight) worst = (from, to, far, j, far / least);
        }
        if (joints > 0) found.Add(new ClipFault("shake", $"{Joint(motion, worst.Joint)} shakes, {worst.Far:0} degrees to and fro in every frame{(joints > 1 ? $", and {joints - 1} more joint{(joints > 2 ? "s" : "")}" : "")}", (worst.From - 1) * every * motion.Step, (worst.To + 1) * every * motion.Step, Joint(motion, worst.Joint), worst.Weight));
    }
}
