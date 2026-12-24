//
//  The bones of a rigged character, from a template and a recipe's joints: each template joint
//  the recipe has becomes a bone under the mesh's name for it (the template's prefix + its game
//  name), parented to the nearest joint above it that the recipe has. A bone's rest frame is the
//  template's, swung by the smallest rotation that takes the template bone's direction (toward
//  its `aim` child) onto the fitted one, so a clip made for the template's frames turns each
//  bone about the same axes. A joint without an aim (a leaf) turns as its parent did. Extra
//  chains are bones <Name>1..n under their parent bone, each frame its parent's swung onto its
//  own segment.
//

using System.Numerics;

using MeshConvert.Rig;

namespace MeshConvert.AutoRig;

public sealed class SkeletonBone
{
    public string Name = "";                // as written in the mesh
    public string Short = "";               // without the prefix: the recipe's name
    public string Template = "";            // the template joint ("" for an extra bone)
    public string Chain = "";               // the extra chain ("" for a template bone)
    public int ChainIndex;
    public int Parent = -1;
    public Vector3 Head, Tail;
    public Quaternion Rot = Quaternion.Identity;
    public bool Deform = true;
    public float Length => (Tail - Head).Length();
}

public static class RigSkeleton
{
    // The smallest rotation taking the unit vector `from` onto `to`.
    public static Quaternion Swing(Vector3 from, Vector3 to)
    {
        var dot = Math.Clamp(Vector3.Dot(from, to), -1f, 1f);
        if (dot > 0.999999f) return Quaternion.Identity;
        if (dot < -0.999999f)
        {
            var side = MathF.Abs(from.X) < 0.9f ? Vector3.UnitX : Vector3.UnitZ;
            return Quaternion.CreateFromAxisAngle(Vector3.Normalize(Vector3.Cross(from, side)), MathF.PI);
        }
        return Quaternion.CreateFromAxisAngle(Vector3.Normalize(Vector3.Cross(from, to)), MathF.Acos(dot));
    }

    public static List<SkeletonBone> Build(RigTemplate t, Recipe recipe)
    {
        var bones = new List<SkeletonBone>();
        var boneOf = new int[t.Joints.Count];
        var swing = new Quaternion[t.Joints.Count];
        Array.Fill(boneOf, -1);
        Vector3? At(int joint) => t.Joints[joint].Game.Length > 0 && recipe.Find(t.Joints[joint].Game) is { } j ? j.P : null;
        for (var j = 0; j < t.Joints.Count; j++)
        {
            var joint = t.Joints[j];
            swing[j] = joint.Parent >= 0 ? swing[joint.Parent] : Quaternion.Identity;
            if (At(j) is not { } head) continue;
            var parent = joint.Parent;
            while (parent >= 0 && boneOf[parent] < 0) parent = t.Joints[parent].Parent;
            // The child the bone points at: the template's choice, else the first child the recipe has.
            var aim = joint.Aim.Length > 0 ? t.Find(joint.Aim) : -1;
            if (aim < 0 || At(aim) == null)
            {
                aim = -1;
                for (var c = j + 1; c < t.Joints.Count && aim < 0; c++)
                    if (t.Joints[c].Parent == j && At(c) != null && joint.Aim.Length > 0) aim = c;
            }
            var bone = new SkeletonBone { Name = t.Prefix + joint.Game, Short = joint.Game, Template = joint.Name, Parent = parent >= 0 ? boneOf[parent] : -1, Head = head, Deform = !joint.Leaf };
            if (aim >= 0 && (At(aim)!.Value - head).Length() > 1e-6f)
            {
                var tail = At(aim)!.Value;
                swing[j] = Swing(Vector3.Normalize(t.Joints[aim].Head - joint.Head), Vector3.Normalize(tail - head));
                bone.Tail = tail;
            }
            else
            {
                var along = Vector3.Transform(Vector3.UnitY, swing[j] * joint.Rot);
                var length = bone.Parent >= 0 ? MathF.Max(0.01f, 0.35f * bones[bone.Parent].Length) : 0.05f;
                bone.Tail = head + along * length;
            }
            bone.Rot = Quaternion.Normalize(swing[j] * joint.Rot);
            boneOf[j] = bones.Count;
            bones.Add(bone);
        }
        if (bones.Count == 0) throw new InvalidDataException("the recipe has none of the template's joints");
        foreach (var chain in recipe.Extras)
        {
            var parent = bones.FindIndex(b => b.Short == chain.Parent);
            if (parent < 0) throw new InvalidDataException($"extra chain {chain.Name}: no bone {chain.Parent} to hang it on");
            var rot = bones[parent].Rot;
            for (var k = 0; k + 1 < chain.Points.Count; k++)
            {
                var direction = chain.Points[k + 1] - chain.Points[k];
                if (direction.Length() < 1e-6f) throw new InvalidDataException($"extra chain {chain.Name}: two points at the same place");
                rot = Quaternion.Normalize(Swing(Vector3.Transform(Vector3.UnitY, rot), Vector3.Normalize(direction)) * rot);
                bones.Add(new SkeletonBone
                {
                    Name = t.Prefix + chain.Name + (k + 1), Short = chain.Name + (k + 1), Chain = chain.Name, ChainIndex = k,
                    Parent = k == 0 ? parent : bones.Count - 1, Head = chain.Points[k], Tail = chain.Points[k + 1], Rot = rot,
                });
            }
        }
        return bones;
    }

    // As the mesh will hold them (values rounded as written), linked.
    public static List<RigBone> ToRigBones(List<SkeletonBone> bones)
    {
        var frames = bones.Select(b => Matrix4x4.CreateFromQuaternion(b.Rot) * Matrix4x4.CreateTranslation(b.Head)).ToList();
        var result = RigMath.MakeBones(bones.Select(b => b.Name).ToList(), bones.Select(b => b.Parent).ToList(), frames, bones.Select(b => b.Length).ToList());
        for (var k = 0; k < bones.Count; k++) result[k].Deform = bones[k].Deform;
        return result;
    }

    public static string BonesText(List<RigBone> bones)
    {
        var sb = new System.Text.StringBuilder("bones {\n");
        foreach (var b in bones)
        {
            sb.Append("    bone ").Append(RigMath.KdlString(b.Name));
            if (b.Parent != null) sb.Append(" parent=").Append(RigMath.KdlString(b.Parent));
            if (!b.Deform) sb.Append(" deform=#false");
            sb.Append($" {{ head {RigMath.Num(b.Head.X, RigMath.HeadDecimals)} {RigMath.Num(b.Head.Y, RigMath.HeadDecimals)} {RigMath.Num(b.Head.Z, RigMath.HeadDecimals)}");
            if (b.Rot != Vector3.Zero) sb.Append($"; rot {RigMath.Num(b.Rot.X, RigMath.RotDecimals)} {RigMath.Num(b.Rot.Y, RigMath.RotDecimals)} {RigMath.Num(b.Rot.Z, RigMath.RotDecimals)}");
            if (b.Length != 0) sb.Append($"; length {RigMath.Num(b.Length, RigMath.LengthDecimals)}");
            sb.Append(" }\n");
        }
        return sb.Append("}\n").ToString();
    }
}
