//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The built-in ragdoll for a Mixamo-named humanoid rig without one of its own (bones found by
//  name, any "prefix:" ignored): thirteen capsules along their bones' Y: pelvis (Hips, to Spine2),
//  chest (on Spine1, from Spine2 to the neck), head (Neck, to the head top), per side the upper
//  arm, forearm (with the hand), thigh, shin and foot (to the toes). Sizes for a 1.8 m body,
//  scaled by the mesh's height; masses in kg (33 kg in all, not scaled); angles in degrees. Load
//  time (allocates).
//

using System.Numerics;

namespace NoZ;

public sealed partial class RagdollData
{
    // The mesh's own ragdoll (SkinnedMesh.Ragdoll, the .mesh `ragdoll` block), else the built-in
    // Mixamo default; null when the mesh has none and its rig lacks a bone the default needs.
    public static RagdollData? ForMesh(SkinnedMesh mesh) => mesh.Ragdoll ?? FromMixamo(mesh);

    public const float MixamoPelvisMass = 7f, MixamoChestMass = 8f, MixamoHeadMass = 3f, MixamoUpperArmMass = 1.5f, MixamoForeArmMass = 1.2f,
        MixamoThighMass = 2.6f, MixamoShinMass = 1.6f, MixamoFootMass = 0.6f;
    public const float MixamoPelvisRadius = 0.12f, MixamoChestRadius = 0.12f, MixamoHeadRadius = 0.1f, MixamoUpperArmRadius = 0.075f,
        MixamoForeArmRadius = 0.06f, MixamoThighRadius = 0.08f, MixamoShinRadius = 0.065f, MixamoFootRadius = 0.05f, MixamoEndShare = 0.8f;
    public const float MixamoWaistCone = 35f, MixamoWaistTwist = 30f, MixamoHeadCone = 50f, MixamoShoulderCone = 120f, MixamoElbowCone = 135f,
        MixamoHipCone = 72f, MixamoHipConeForward = 0.75f, MixamoKneeMin = 0f, MixamoKneeMax = 130f, MixamoAnkleCone = 40f;

    // A joint by its Mixamo name: exact, or "<prefix>:<name>".
    public static int FindMixamoJoint(SkinnedMesh mesh, string name)
    {
        for (var j = 0; j < mesh.JointCount; j++)
        {
            var n = mesh.JointNames[j];
            if (n == name || (n.Length > name.Length && n.EndsWith(name, StringComparison.Ordinal) && n[^(name.Length + 1)] == ':'))
                return j;
        }
        return -1;
    }

    public static RagdollData? FromMixamo(SkinnedMesh mesh)
    {
        var count = mesh.JointCount;
        var height = mesh.BoundsMax.Y - mesh.BoundsMin.Y;
        if (height < 1e-3f)
            return null;
        var rest = new Vector3[count];
        for (var j = 0; j < count; j++)
            rest[j] = Matrix4x4.Invert(mesh.InverseBindMatrices[j], out var world) ? world.Translation : Vector3.Zero;
        int Find(string name) => FindMixamoJoint(mesh, name);
        var hips = Find("Hips");
        var spine = Find("Spine1");
        if (spine < 0) spine = Find("Spine");
        var chestAt = Find("Spine2");           // the chest's capsule starts here (on the Spine1 bone: Spine1 bends with the chest)
        var neck = Find("Neck");
        var head = Find("Head");
        string[] needed = ["LeftArm", "LeftForeArm", "LeftHand", "RightArm", "RightForeArm", "RightHand",
            "LeftUpLeg", "LeftLeg", "LeftFoot", "RightUpLeg", "RightLeg", "RightFoot"];
        string? missing = hips < 0 ? "Hips" : spine < 0 ? "Spine1" : neck < 0 ? "Neck" : head < 0 ? "Head" : null;
        foreach (var name in needed)
            if (missing == null && Find(name) < 0) missing = name;
        if (missing != null)
        {
            Log.Info($"Ragdoll '{mesh.Name}': no {missing}; no ragdoll");
            return null;
        }
        var top = Find("HeadTop_End");
        var headTop = top >= 0 ? rest[top] : rest[head] + new Vector3(0f, MathF.Max(mesh.BoundsMax.Y - rest[head].Y, 0.05f) * 0.85f, 0f);
        Vector3 Toe(string side)
        {
            var toe = Find(side + "ToeBase");
            var foot = Find(side + "Foot");
            return toe >= 0 ? rest[toe] : new Vector3(rest[foot].X, mesh.BoundsMin.Y, rest[foot].Z) - new Vector3(0f, 0f, height * 0.07f);
        }
        Vector3 ToBone(int bone, Vector3 bindDir)
        {
            var v = Vector3.TransformNormal(bindDir, mesh.InverseBindMatrices[bone]);
            return v.LengthSquared() > 1e-12f ? Vector3.Normalize(v) : Vector3.UnitY;
        }

        // The rest pose's right, up and forward (from the toes), in bind space.
        var right = Vector3.Normalize(rest[Find("RightUpLeg")] - rest[Find("LeftUpLeg")]);
        var up = Vector3.Normalize(rest[spine] - rest[hips]);
        var toes = (Toe("Left") - rest[Find("LeftFoot")]) + (Toe("Right") - rest[Find("RightFoot")]);
        toes.Y = 0f;
        var forward = Vector3.Normalize(Vector3.Cross(right, up));
        if (Vector3.Dot(forward, toes) < 0f) forward = -forward;
        var hipAxis = Vector3.Normalize(-up + forward * MixamoHipConeForward);
        // The knee bends the shin back (heel toward the seat): positive about the axis whose turn
        // takes the straight-down shin toward -forward.
        var kneeAxis = Vector3.Dot(Vector3.Cross(right, -up), forward) < 0f ? right : -right;

        const float Deg = MathF.PI / 180f;
        var size = height / 1.8f;           // mesh units per m on a 1.8 m body
        var list = new List<(RagdollBody Body, RagdollJoint Joint)>();
        void Add(int bone, Vector3 tail, float radius, float mass, RagdollJoint joint, Vector3 start = default)
        {
            var from = start == default ? rest[bone] : start;
            list.Add((new RagdollBody
            {
                Bone = bone, Radius = radius * size, EndRadius = radius * size * MixamoEndShare, Length = Vector3.Distance(tail, from),
                Offset = start == default ? Vector3.Zero : Vector3.Transform(start, mesh.InverseBindMatrices[bone]), Mass = mass,
            }, joint));
        }
        RagdollJoint Ball(float cone, float twist, int bone = -1, Vector3 bindAxis = default) => new()
        {
            Type = RagdollJointType.Ball,
            Axis = bone >= 0 ? ToBone(bone, bindAxis) : Vector3.UnitY,
            SwingAngle = cone * Deg, MinAngle = -twist * Deg, MaxAngle = twist * Deg,
        };
        RagdollJoint Hinge(int bone, Vector3 bindAxis, float min, float max) => new()
        {
            Type = RagdollJointType.Hinge, Axis = ToBone(bone, bindAxis), MinAngle = min * Deg, MaxAngle = max * Deg,
        };

        var chestStart = chestAt >= 0 ? rest[chestAt] : rest[spine];
        Add(hips, chestStart, MixamoPelvisRadius, MixamoPelvisMass, default);
        Add(spine, rest[neck], MixamoChestRadius, MixamoChestMass, Ball(MixamoWaistCone, MixamoWaistTwist), chestAt >= 0 ? chestStart : default);
        Add(neck, headTop, MixamoHeadRadius, MixamoHeadMass, Ball(MixamoHeadCone, 60f));
        foreach (var side in (ReadOnlySpan<string>)["Left", "Right"])
        {
            Add(Find(side + "Arm"), rest[Find(side + "ForeArm")], MixamoUpperArmRadius, MixamoUpperArmMass, Ball(MixamoShoulderCone, 80f));
            Add(Find(side + "ForeArm"), rest[Find(side + "Hand")], MixamoForeArmRadius, MixamoForeArmMass, Ball(MixamoElbowCone, 80f));
            var thigh = Find(side + "UpLeg");
            Add(thigh, rest[Find(side + "Leg")], MixamoThighRadius, MixamoThighMass, Ball(MixamoHipCone, 40f, thigh, hipAxis));
            var shin = Find(side + "Leg");
            Add(shin, rest[Find(side + "Foot")], MixamoShinRadius, MixamoShinMass, Hinge(shin, kneeAxis, MixamoKneeMin, MixamoKneeMax));
            Add(Find(side + "Foot"), Toe(side), MixamoFootRadius, MixamoFootMass, Ball(MixamoAnkleCone, 20f));
        }
        list.Sort((a, b) => a.Body.Bone.CompareTo(b.Body.Bone));
        var bodies = new RagdollBody[list.Count];
        var joints = new RagdollJoint[list.Count];
        for (var i = 0; i < list.Count; i++)
        {
            bodies[i] = list[i].Body;
            joints[i] = list[i].Joint;
        }
        try
        {
            return new RagdollData(bodies, joints, mesh.Parents, mesh.InverseBindMatrices);
        }
        catch (Exception e) when (e is InvalidDataException or ArgumentException)
        {
            Log.Info($"Ragdoll '{mesh.Name}': the default doesn't fit ({e.Message}); no ragdoll");
            return null;
        }
    }
}
