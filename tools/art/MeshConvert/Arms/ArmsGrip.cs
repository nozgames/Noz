//
//  `arms grip`: where a hand really takes hold. From a place of a recipe it tries the hand nearby,
//  closes the fingers for each (ArmsHand.Close) and keeps what holds best: palm and web lying on the
//  gun, no skin deep in it, the fingertips on the side across from the thumb (not on a front face,
//  not in the air), the wrist easy in the pose the player looks at.
//

using System.Numerics;
using MeshConvert.Garment;
using MeshConvert.Rig;

namespace MeshConvert.Arms;

public sealed class ArmsGrip(ArmsScene scene, ArmsScene.Limb limb, ArmsHand hand, TriSurface gun, Matrix4x4 gun0, Vector3 natural, Vector3 shoulder)
{
    public readonly record struct Hold(Vector3 At, Vector3 Palm, Vector3 Along);

    public sealed class Judged
    {
        public float Cost = float.MaxValue;
        public float Palm;                  // the share of palm and web within 4 mm of the gun
        public float Deep;                  // the deepest skin in the gun, mm
        public float[] Across = [];         // per finger, index first: 1 on the side across from the thumb, 0 beside, -1 its own side
        public bool[] Touch = [];           // per finger, thumb first: its end on the gun
        public float Flex, Dev;
    }

    private int[]? _palm, _all;

    // The skin that carries: the inner side of the hand, the thumb's ball and the web.
    private void Skin()
    {
        if (_palm != null) return;
        var inward = Vector3.Transform(limb.HandPalm, ArmScan.Rotation(scene.Bones[limb.Hand].Model));
        var wrist = scene.Bones[limb.Hand].Model.Translation;
        var length = (scene.Bones[limb.Fingers[2][0]].Model.Translation - wrist).Length();
        var along = Vector3.Transform(limb.HandAlong, ArmScan.Rotation(scene.Bones[limb.Hand].Model));
        var all = scene.HandVertices(limb);
        var palm = all.Where(v =>
        {
            var top = scene.Weights[v].MaxBy(w => w.W).Bone;
            var d = scene.Rest[v] - wrist;
            return (top == limb.Hand || top == limb.Fingers[0][0] || limb.Fingers.Skip(1).Any(f => f[0] == top)) && Vector3.Dot(d, inward) > 0.004f && Vector3.Dot(d, along) > length * 0.3f;
        }).ToArray();
        _all = [.. all.Where((_, i) => i % 3 == 0)];
        _palm = palm;
    }

    public Judged Judge(Hold hold)
    {
        Skin();
        var at = hand.Place(hold.At / 100, hold.Palm, hold.Along);
        var world = new Matrix4x4[scene.Bones.Count];
        for (var b = 0; b < world.Length; b++) world[b] = scene.Bones[b].Model;
        world[limb.Hand] = ArmsSolve.At(at.R, at.T);
        var result = new Judged { Touch = new bool[5], Across = new float[4] };
        var normals = new Vector3[5];
        for (var f = 0; f < 5; f++)
        {
            var (curl, touch, _) = hand.Close(at, f, 0, gun, quick: true);
            var joints = hand.Bend(f, curl[0], curl[1], curl[2], 0);
            for (var j = 0; j < 4; j++)
            {
                var bone = limb.Fingers[f][j];
                world[bone] = ArmsSolve.At(joints[j], Pose.Of(scene.Bones[bone].RestLocal).T) * world[scene.Bones[bone].ParentIndex];
            }
            result.Touch[f] = touch[2] || touch[1];
            var end = (world[limb.Fingers[f][2]].Translation + world[limb.Fingers[f][3]].Translation) / 2;
            var near = gun.Closest(end);
            normals[f] = near.Tri < 0 ? Vector3.Zero : gun.Outward(end, near);
        }
        for (var f = 1; f < 5; f++) result.Across[f - 1] = result.Touch[f] ? -Vector3.Dot(normals[f], normals[0]) : -1;

        var near4 = 0f;
        foreach (var v in _palm!)
        {
            var d = gun.Signed(Moved(v), out _, 0.05f) * 1000;
            near4 += d < -2 ? 0.4f : MathF.Exp(-MathF.Max(0, d) * MathF.Max(0, d) / 32);
        }
        result.Palm = near4 / _palm.Length;
        float sunk = 0, deepest = 0;
        foreach (var v in _all!)
        {
            var d = -gun.Signed(Moved(v), out _, 0.05f) * 1000;
            deepest = MathF.Max(deepest, d);
            if (d > 2.5f) sunk += (d - 2.5f) * (d - 2.5f);
        }
        result.Deep = deepest;

        var arm = ArmsSolve.Solve(scene, limb, Vector3.Transform(at.T, gun0), Quaternion.Normalize(ArmScan.Rotation(gun0) * at.R), natural, shoulder);
        ArmsSolve.Put(limb, arm, Vector3.Transform(at.T, gun0), Quaternion.Normalize(ArmScan.Rotation(gun0) * at.R), world);
        var read = ArmScan.Read(scene, limb, world);
        (result.Flex, result.Dev) = (read.Flex, read.Dev);
        float bend = read.Flex / 30, side = read.Dev / 14;
        result.Cost = -4 * result.Palm + sunk / _all.Length * 3 + deepest * 0.05f - result.Across.Sum() * 0.6f - (result.Touch[0] ? 0.4f : 0)
            + 0.5f * (bend * bend + side * side) * (bend * bend + side * side);
        return result;

        Vector3 Moved(int v)
        {
            Vector3 sum = default;
            var total = 0f;
            foreach (var (bone, w) in scene.Weights[v]) { sum += Vector3.Transform(Vector3.Transform(scene.Rest[v], scene.RestInverse(bone)), world[bone]) * w; total += w; }
            return sum / total;
        }
    }

    // `reach`: how far from the place it may move, cm; `turn`: how far it may turn from it, degrees
    // (the look of the hold is the recipe's, this only seats it). Several walks from scattered starts, side by side.
    public (Hold Hold, Judged Judged) Fit(Hold start, float reach, float turn, int walks = 20)
    {
        Skin();
        var found = new (Hold Hold, Judged Judged)[walks];
        Parallel.For(0, walks, new ParallelOptions { MaxDegreeOfParallelism = 10 }, w =>
        {
            var random = new Random(w + 1);
            float R() => (float)random.NextDouble() * 2 - 1;
            var best = w == 0 ? start : Turned(start with { At = start.At + new Vector3(R(), R(), R()) * reach * 0.6f }, new Vector3(R(), R(), R()) * turn * 0.5f);
            var judged = Judge(best);
            for (float step = 1; step > 0.08f; step *= 0.72f)
                for (var k = 0; k < 14; k++)
                {
                    var next = Turned(best with { At = best.At + new Vector3(R(), R(), R()) * step * 1.6f }, new Vector3(R(), R(), R()) * step * turn * 0.6f);
                    if (Vector3.Abs(next.At - start.At) is var off && MathF.Max(off.X, MathF.Max(off.Y, off.Z)) > reach
                        || ArmScan.Angle(next.Palm, start.Palm) > turn || ArmScan.Angle(next.Along, start.Along) > turn) continue;
                    var it = Judge(next);
                    if (it.Cost < judged.Cost) (best, judged) = (next, it);
                }
            found[w] = (best, judged);
        });
        return found.MinBy(f => f.Judged.Cost);
    }

    private static Hold Turned(Hold h, Vector3 degrees)
    {
        var q = RigMath.EulerXyz(degrees);
        return h with { Palm = Vector3.Normalize(Vector3.Transform(h.Palm, q)), Along = Vector3.Normalize(Vector3.Transform(h.Along, q)) };
    }
}
