//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A skinned mesh's ragdoll description (SkinnedMesh.Ragdoll; authored in the .mesh, docs/
//  MeshFormat.md "Ragdoll"): physical bodies on some of the skeleton's bones, each a capsule with
//  a mass, and the joint that holds each body to its parent body. Plain data for any solver, a
//  rigid-body one or a point-based (Verlet) one; nothing here simulates.
//
//  Frames and units: lengths are the skin's bind space (the space InverseBindMatrices map from,
//  before RootTransform; multiply by RootTransform's scale for the asset's model space). A body's
//  capsule runs from Offset (in its bone's rest frame) along the bone's Y axis for Length, its
//  radius going from Radius at the start to EndRadius at the end. Mass in kg. Angles in radians,
//  measured from the rest pose: a ball keeps the body's bone Y within SwingAngle of Axis (a
//  direction in the bone's rest frame that turns with the parent body) and its twist about its
//  Y within MinAngle..MaxAngle; a hinge turns about Axis (the bone's rest frame) within
//  MinAngle..MaxAngle. The joint's pivot is the body's bone head.
//
//  Built at load (allocates); read without allocating. Bodies are in skeleton order (parents
//  first): Bodies[i].Parent < i.
//

using System.Numerics;
using System.Runtime.InteropServices;

namespace NoZ;

public enum RagdollJointType : byte
{
    None,       // a root body (no parent body)
    Ball,       // swing cone plus twist limits
    Hinge,      // one axis, min/max
}

[StructLayout(LayoutKind.Sequential)]
public struct RagdollBody
{
    public int Bone;                // skeleton joint index
    public int Parent;              // parent body (the body on the nearest ancestor bone), -1: a root body
    public float Radius;            // at the capsule's start
    public float EndRadius;         // at its end
    public float Length;            // along the bone's Y axis
    public Vector3 Offset;          // the capsule's start in the bone's rest frame
    public float Mass;              // kg
    public Vector3 RestStart;       // bind space, the rest pose (filled at load)
    public Vector3 RestEnd;
}

[StructLayout(LayoutKind.Sequential)]
public struct RagdollJoint
{
    public RagdollJointType Type;
    public Vector3 Axis;            // unit, the bone's rest frame: a ball's cone axis, a hinge's axis
    public float SwingAngle;        // ball: the cone's half angle, radians (Pi: free)
    public float MinAngle;          // radians: a ball's twist about the bone's Y, a hinge's turn about Axis
    public float MaxAngle;
    public Vector3 RestPivot;       // bind space: the body's bone head (filled at load)
    public Vector3 RestAxis;        // bind space, unit (filled at load)
}

public sealed partial class RagdollData
{
    public const int MaxBodies = SkinnedMesh.MaxJoints;
    private const uint Tag = 0x4C444752;           // "RGDL" little-endian

    public RagdollBody[] Bodies { get; }
    public RagdollJoint[] Joints { get; }       // one per body: Joints[i] holds body i to Bodies[i].Parent
    public int[] BoneBody { get; }              // per skeleton joint: the body it follows (its own or its nearest ancestor's), -1: none
    public float TotalMass { get; }
    public int BodyCount => Bodies.Length;

    // bodies and joints as authored (Bone, Radius, EndRadius, Length, Offset, Mass; Type, Axis,
    // angles), in skeleton order; Parent and the rest values are filled in here. Throws
    // InvalidDataException when they don't fit the skeleton.
    public RagdollData(RagdollBody[] bodies, RagdollJoint[] joints, ReadOnlySpan<int> parents, ReadOnlySpan<Matrix4x4> inverseBind)
    {
        if (bodies.Length is < 1 or > MaxBodies)
            throw new InvalidDataException($"A ragdoll needs 1..{MaxBodies} bodies, not {bodies.Length}.");
        if (joints.Length != bodies.Length)
            throw new ArgumentException("A ragdoll needs one joint per body.");
        if (inverseBind.Length != parents.Length)
            throw new ArgumentException("Joint arrays differ in length.");

        var boneBody = new int[parents.Length];
        boneBody.AsSpan().Fill(-1);
        for (var i = 0; i < bodies.Length; i++)
        {
            ref var body = ref bodies[i];
            if ((uint)body.Bone >= (uint)parents.Length)
                throw new InvalidDataException($"Ragdoll body {i} is on joint {body.Bone}; the skeleton has {parents.Length}.");
            if (i > 0 && body.Bone <= bodies[i - 1].Bone)
                throw new InvalidDataException($"Ragdoll body {i} is out of skeleton order (or on the same joint as another).");
            if (!(body.Radius > 0) || !(body.EndRadius > 0) || !(body.Mass > 0) || !(body.Length >= 0) ||
                !float.IsFinite(body.Radius) || !float.IsFinite(body.EndRadius) || !float.IsFinite(body.Mass) || !float.IsFinite(body.Length) ||
                !float.IsFinite(body.Offset.X) || !float.IsFinite(body.Offset.Y) || !float.IsFinite(body.Offset.Z))
                throw new InvalidDataException($"Ragdoll body {i} has a radius, mass or length out of range.");
            ref var joint = ref joints[i];
            if (joint.Type > RagdollJointType.Hinge || !(joint.MinAngle <= joint.MaxAngle) || !(joint.SwingAngle >= 0) ||
                !float.IsFinite(joint.SwingAngle) || !float.IsFinite(joint.MinAngle) || !float.IsFinite(joint.MaxAngle))
                throw new InvalidDataException($"Ragdoll joint {i} has limits out of range.");
            boneBody[body.Bone] = i;
        }

        // Each bone follows its own body or its nearest ancestor's (parents first: one pass).
        for (var j = 0; j < parents.Length; j++)
            if (boneBody[j] < 0 && parents[j] >= 0)
                boneBody[j] = boneBody[parents[j]];

        var total = 0f;
        for (var i = 0; i < bodies.Length; i++)
        {
            ref var body = ref bodies[i];
            ref var joint = ref joints[i];
            var parentBone = parents[body.Bone];
            body.Parent = parentBone >= 0 ? boneBody[parentBone] : -1;
            if (body.Parent < 0)
                joint = default;
            else if (joint.Type == RagdollJointType.None)
                throw new InvalidDataException($"Ragdoll body {i} has a parent body but no joint.");
            else
            {
                var length = joint.Axis.Length();
                if (!(length > 1e-6f) || !float.IsFinite(length))
                    throw new InvalidDataException($"Ragdoll joint {i} has a zero axis.");
                // Unit already (as written): kept bit for bit, so a read gives back what was written.
                if (MathF.Abs(length - 1f) > 1e-5f)
                    joint.Axis /= length;
            }

            Matrix4x4.Invert(inverseBind[body.Bone], out var rest);
            body.RestStart = Vector3.Transform(body.Offset, rest);
            body.RestEnd = Vector3.Transform(body.Offset + new Vector3(0, body.Length, 0), rest);
            joint.RestPivot = rest.Translation;
            joint.RestAxis = joint.Type == RagdollJointType.None ? Vector3.Zero : Vector3.Normalize(Vector3.TransformNormal(joint.Axis, rest));
            total += body.Mass;
        }

        Bodies = bodies;
        Joints = joints;
        BoneBody = boneBody;
        TotalMass = total;
    }

    // The body on this bone (not one it follows), or -1.
    public int FindBody(int bone)
    {
        if ((uint)bone >= (uint)BoneBody.Length) return -1;
        var body = BoneBody[bone];
        return body >= 0 && Bodies[body].Bone == bone ? body : -1;
    }

    // ---- the SKMS chunk ----
    //
    //  "RGDL" (uint FourCC), body count (int), then per body:
    //      bone (int), radius, end radius, length (floats), offset (3 floats), mass (float),
    //      joint type (byte), axis (3 floats), swing, min, max (floats, radians)

    internal static bool IsTag(uint tag) => tag == Tag;

    internal static void Write(BinaryWriter writer, RagdollData ragdoll)
    {
        writer.Write(Tag);
        writer.Write(ragdoll.Bodies.Length);
        for (var i = 0; i < ragdoll.Bodies.Length; i++)
        {
            ref readonly var body = ref ragdoll.Bodies[i];
            ref readonly var joint = ref ragdoll.Joints[i];
            writer.Write(body.Bone);
            writer.Write(body.Radius);
            writer.Write(body.EndRadius);
            writer.Write(body.Length);
            writer.Write(body.Offset.X); writer.Write(body.Offset.Y); writer.Write(body.Offset.Z);
            writer.Write(body.Mass);
            writer.Write((byte)joint.Type);
            writer.Write(joint.Axis.X); writer.Write(joint.Axis.Y); writer.Write(joint.Axis.Z);
            writer.Write(joint.SwingAngle);
            writer.Write(joint.MinAngle);
            writer.Write(joint.MaxAngle);
        }
    }

    // After the tag.
    internal static RagdollData Read(BinaryReader reader, ReadOnlySpan<int> parents, ReadOnlySpan<Matrix4x4> inverseBind)
    {
        var count = reader.ReadInt32();
        if (count is < 1 or > MaxBodies)
            throw new InvalidDataException($"Invalid ragdoll body count: {count}.");
        var bodies = new RagdollBody[count];
        var joints = new RagdollJoint[count];
        for (var i = 0; i < count; i++)
        {
            bodies[i] = new RagdollBody
            {
                Bone = reader.ReadInt32(),
                Radius = reader.ReadSingle(),
                EndRadius = reader.ReadSingle(),
                Length = reader.ReadSingle(),
                Offset = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
                Mass = reader.ReadSingle(),
            };
            joints[i] = new RagdollJoint
            {
                Type = (RagdollJointType)reader.ReadByte(),
                Axis = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
                SwingAngle = reader.ReadSingle(),
                MinAngle = reader.ReadSingle(),
                MaxAngle = reader.ReadSingle(),
            };
        }
        return new RagdollData(bodies, joints, parents, inverseBind);
    }
}
