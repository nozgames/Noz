//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Layered and procedural posing on a joint hierarchy (System.Numerics row vectors, joints
//  stored parents first, as SkinnedMesh keeps them). Nothing here allocates.
//
//  Layers: a pose (usually a full-body locomotion clip) is overlaid by another (an upper-body
//  clip or hold pose) with a weight per joint. SetLayerWeight builds those weights from a few
//  named joints: a joint and everything under it takes the weight, and a later call on a
//  descendant overrides its own subtree, so
//
//      SetLayerWeight(Spine, 0.3)  SetLayerWeight(Spine1, 0.6)  SetLayerWeight(Spine2, 1)
//
//  leaves hips and legs at 0 (locomotion), grades the spine and gives the chest, arms, neck and
//  head entirely to the upper layer.
//
//  Model-space edits: procedural aim, look and IK work in the skeleton's model space (where
//  "up", "forward" and a target point mean the same thing on every rig, whatever its rest
//  pose or bone axes), then write the result back into the joint's local rotation:
//
//      model rotation of j     Rw(j) = Concatenate(Rl(j), Rw(parent))
//      Rl(j) for a wanted Rw   Concatenate(Rw, Inverse(Rw(parent)))
//
//  TwoBone is a two-bone IK solve (shoulder-elbow-wrist, hip-knee-ankle) on model-space
//  positions: it returns the model-space turns of the root and middle joints that put the end
//  on the target (clamped to reach) with the middle joint bending toward a pole, keeping each
//  bone's twist (the bend stays in the joint's own hinge plane).
//

using System.Numerics;

namespace NoZ;

public static class PoseLayers3D
{
    // to = lerp(to, from, weight * weights[j]) per joint.
    public static void BlendMasked(Span<JointPose> to, ReadOnlySpan<JointPose> from, ReadOnlySpan<float> weights, float weight = 1f)
    {
        if (weight <= 0f) return;
        var count = Math.Min(Math.Min(to.Length, from.Length), weights.Length);
        for (var j = 0; j < count; j++)
        {
            var w = weights[j] * weight;
            if (w <= 0f) continue;
            to[j] = w >= 1f ? from[j] : JointPose.Lerp(to[j], from[j], w);
        }
    }

    // weights[joint] and every descendant's = weight (parents[j] < j).
    public static void SetLayerWeight(ReadOnlySpan<int> parents, Span<float> weights, int joint, float weight)
    {
        if ((uint)joint >= (uint)parents.Length) return;
        Span<bool> inside = parents.Length <= 256 ? stackalloc bool[parents.Length] : new bool[parents.Length];
        inside.Clear();
        inside[joint] = true;
        weights[joint] = weight;
        for (var j = joint + 1; j < parents.Length; j++)
        {
            var p = parents[j];
            if (p >= 0 && inside[p])
            {
                inside[j] = true;
                weights[j] = weight;
            }
        }
    }

    public static bool IsDescendant(ReadOnlySpan<int> parents, int joint, int ancestor)
    {
        for (var j = joint; j >= 0; j = parents[j])
            if (j == ancestor)
                return true;
        return false;
    }

    // The rotation part of a joint's model matrix (rows normalized, so a uniformly scaled
    // model still gives a unit quaternion).
    public static Quaternion RotationOf(in Matrix4x4 m)
    {
        var x = Vector3.Normalize(new Vector3(m.M11, m.M12, m.M13));
        var y = Vector3.Normalize(new Vector3(m.M21, m.M22, m.M23));
        var z = Vector3.Normalize(new Vector3(m.M31, m.M32, m.M33));
        var r = new Matrix4x4(
            x.X, x.Y, x.Z, 0f,
            y.X, y.Y, y.Z, 0f,
            z.X, z.Y, z.Z, 0f,
            0f, 0f, 0f, 1f);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(r));
    }

    // Turns a joint by a model-space rotation about its own origin (after its current one).
    public static void RotateInModel(ref JointPose local, in Matrix4x4 parentWorld, in Quaternion modelTurn)
    {
        var parent = RotationOf(parentWorld);
        var world = Quaternion.Concatenate(local.Rotation, parent);
        local.Rotation = Quaternion.Normalize(Quaternion.Concatenate(Quaternion.Concatenate(world, modelTurn), Quaternion.Inverse(parent)));
    }

    // Sets a joint's local rotation so that its model-space rotation is modelRotation.
    public static void SetModelRotation(ref JointPose local, in Matrix4x4 parentWorld, in Quaternion modelRotation) =>
        local.Rotation = Quaternion.Normalize(Quaternion.Concatenate(modelRotation, Quaternion.Inverse(RotationOf(parentWorld))));

    // The shortest-arc rotation turning direction from onto direction to (unit or not).
    public static Quaternion FromTo(Vector3 from, Vector3 to)
    {
        from = Vector3.Normalize(from);
        to = Vector3.Normalize(to);
        var d = Vector3.Dot(from, to);
        if (d > 0.999999f)
            return Quaternion.Identity;
        if (d < -0.999999f)
        {
            var axis = Vector3.Cross(Vector3.UnitX, from);
            if (axis.LengthSquared() < 1e-6f)
                axis = Vector3.Cross(Vector3.UnitY, from);
            return Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.PI);
        }
        var c = Vector3.Cross(from, to);
        return Quaternion.Normalize(new Quaternion(c.X, c.Y, c.Z, 1f + d));
    }

    // The rotation taking frame (forward0, up0) onto (forward1, up1): forward exactly, up as
    // close as it can.
    public static Quaternion FrameTo(Vector3 forward0, Vector3 up0, Vector3 forward1, Vector3 up1)
    {
        var a = LookFrame(forward0, up0);
        var b = LookFrame(forward1, up1);
        return Quaternion.Normalize(Quaternion.Concatenate(Quaternion.Inverse(a), b));
    }

    // Rotation whose +Z is forward and +Y is as close to up as it can be (rows x, y, z).
    public static Quaternion LookFrame(Vector3 forward, Vector3 up)
    {
        var z = Vector3.Normalize(forward);
        var x = Vector3.Cross(up, z);
        if (x.LengthSquared() < 1e-10f)
            x = Vector3.Cross(MathF.Abs(z.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX, z);
        x = Vector3.Normalize(x);
        var y = Vector3.Cross(z, x);
        var m = new Matrix4x4(
            x.X, x.Y, x.Z, 0f,
            y.X, y.Y, y.Z, 0f,
            z.X, z.Y, z.Z, 0f,
            0f, 0f, 0f, 1f);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(m));
    }

    // Two-bone IK on model-space positions: root a, middle b, end c, the end's target, and a
    // pole point the middle joint bends toward. rootTurn is applied at a (it moves b and c),
    // then midTurn at b (it moves c): both are model-space turns (RotateInModel). The target
    // is clamped to what the chain reaches (minus a hair, so it never locks straight).
    // Returns where the end lands.
    public static Vector3 TwoBone(in Vector3 a, in Vector3 b, in Vector3 c, in Vector3 target, in Vector3 pole,
        out Quaternion rootTurn, out Quaternion midTurn)
    {
        var upper = Vector3.Distance(a, b);
        var lower = Vector3.Distance(b, c);
        rootTurn = midTurn = Quaternion.Identity;
        if (upper < 1e-6f || lower < 1e-6f)
            return c;

        var toTarget = target - a;
        var distance = toTarget.Length();
        var dir = distance > 1e-6f ? toTarget / distance : Vector3.Normalize(c - a);
        distance = Math.Clamp(distance, MathF.Abs(upper - lower) + 1e-4f, (upper + lower) * 0.9995f);

        // The bend plane: the pole's component across the reach direction.
        var toPole = pole - a;
        var bend = toPole - dir * Vector3.Dot(toPole, dir);
        if (bend.LengthSquared() < 1e-10f)
        {
            bend = (b - a) - dir * Vector3.Dot(b - a, dir);
            if (bend.LengthSquared() < 1e-10f)
                bend = Vector3.Cross(dir, MathF.Abs(dir.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX);
        }
        bend = Vector3.Normalize(bend);

        // Middle joint where the two bones meet (law of cosines along the reach direction).
        var along = (upper * upper - lower * lower + distance * distance) / (2f * distance);
        var across = MathF.Sqrt(MathF.Max(0f, upper * upper - along * along));
        var mid = a + dir * along + bend * across;
        var end = a + dir * distance;

        // Root: the upper bone onto a -> mid, its bend plane onto the new one, so the middle
        // joint's hinge stays a hinge.
        var normal0 = Vector3.Cross(b - a, c - b);
        var normal1 = Vector3.Cross(mid - a, end - mid);
        if (normal0.LengthSquared() > 1e-10f && normal1.LengthSquared() > 1e-10f)
            rootTurn = FrameTo(b - a, normal0, mid - a, normal1);
        else
            rootTurn = FromTo(b - a, mid - a);

        // Middle: the lower bone (where the root turn left it) onto mid -> end.
        var lowerNow = Vector3.Transform(c - b, rootTurn);
        midTurn = FromTo(lowerNow, end - mid);
        return end;
    }

    // Two-bone IK on a joint chain a -> b -> c (b's parent is a, c's is b) in a local pose,
    // given a's parent model matrix: turns a and b so c reaches target, the middle bending
    // toward pole, and, when given, sets c's model rotation to endRotation. weight blends the
    // solved chain with the pose it had (each joint's local rotation, an FK/IK blend), so the
    // whole chain, elbow included, moves continuously as the weight leaves 0: blending only
    // the target would still put the elbow in the pole's plane at any weight above 0, a pop
    // when the IK starts or stops. Writes the chain's model matrices into world.
    public static void SolveTwoBone(Span<JointPose> local, Span<Matrix4x4> world, in Matrix4x4 parentOfA, int a, int b, int c,
        Vector3 target, Vector3 pole, Quaternion endRotation, bool setEndRotation, float weight)
    {
        world[a] = local[a].ToMatrix() * parentOfA;
        world[b] = local[b].ToMatrix() * world[a];
        world[c] = local[c].ToMatrix() * world[b];
        if (weight <= 0f)
            return;
        var pa = world[a].Translation;
        var pb = world[b].Translation;
        var pc = world[c].Translation;
        TwoBone(pa, pb, pc, target, pole, out var rootTurn, out var midTurn);

        var fkA = local[a].Rotation;
        var fkB = local[b].Rotation;
        RotateInModel(ref local[a], parentOfA, rootTurn);
        world[a] = local[a].ToMatrix() * parentOfA;
        // b's model rotation after the root turn, then its own turn.
        var bWorld = Quaternion.Concatenate(Quaternion.Concatenate(RotationOf(world[b]), rootTurn), midTurn);
        local[b].Rotation = Quaternion.Normalize(Quaternion.Concatenate(bWorld, Quaternion.Inverse(RotationOf(world[a]))));
        if (weight < 1f)
        {
            local[a].Rotation = Quaternion.Normalize(Quaternion.Slerp(fkA, local[a].Rotation, weight));
            local[b].Rotation = Quaternion.Normalize(Quaternion.Slerp(fkB, local[b].Rotation, weight));
            world[a] = local[a].ToMatrix() * parentOfA;
        }
        world[b] = local[b].ToMatrix() * world[a];
        if (setEndRotation)
        {
            var current = Quaternion.Concatenate(local[c].Rotation, RotationOf(world[b]));
            var wanted = weight < 1f ? Quaternion.Slerp(current, endRotation, weight) : endRotation;
            SetModelRotation(ref local[c], world[b], wanted);
        }
        world[c] = local[c].ToMatrix() * world[b];
    }
}
