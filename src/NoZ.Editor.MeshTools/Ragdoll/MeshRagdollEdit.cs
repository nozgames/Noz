//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The edits the mesh editor's Ragdoll mode makes to a `.mesh`'s ragdoll (MeshFile.Ragdoll.cs;
//  docs/MeshFormat.md "Ragdoll"), apart from the editor so they are tested. Every edit makes
//  a new MeshRagdoll (bodies never change in place: undo snapshots share them).
//
//    symmetry    RagdollSymmetry: a bone's partner is the engine's (BoneSides). A bone with a side
//                and no partner is listed (Unpaired).
//    mirror      Mirror: a body on the partner bone, mirrored across the model's X = 0 plane
//                through the two bones' rest frames: offsets and a ball's cone axis are
//                directions (M v, M = diag(-1, 1, 1)); a hinge axis is an axis of rotation (a
//                pseudo-vector: -M a), so the same min / max turn the mirror image the same way;
//                a ball's twist about the bone's own Y turns the other way ([min, max] ->
//                [-max, -min]). Sizes and mass are the same.
//    fields      Edit: one change (RagdollField: what it set) applied to a body, and with
//                symmetry on, mirrored onto the partner's body: only what changed (a radius edit
//                leaves the partner's mass as it was); a joint type change copies the whole
//                mirrored joint; a ball's twist min edits the partner's max.
//    fit         Fit: a body on a bone from its skinned vertices (Shift+A; auto-generate per
//                body), RagdollAuto: bodies on the major bones (below).
//    mass        WithTotalMass: every mass scaled so they sum to a total (the inspector's Total).
//    copy        CopyByName: another mesh's ragdoll onto this one's bones by name (exact, else
//                the part after a namespace colon); the bodies whose bone isn't found listed.
//
//  Values are rounded as the file keeps them: lengths 0.1 mm, masses 1 g, angles 0.1 degree,
//  axes 0.001.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

[Flags]
public enum RagdollField
{
    None = 0,
    Radius = 1 << 0,
    EndRadius = 1 << 1,
    Length = 1 << 2,
    Offset = 1 << 3,
    Mass = 1 << 4,
    Joint = 1 << 5,         // the type, and with it the axis, swing and limits
    Axis = 1 << 6,
    Swing = 1 << 7,
    Min = 1 << 8,
    Max = 1 << 9,
    All = Radius | EndRadius | Length | Offset | Mass | Joint,
}

public static class RagdollSymmetry
{
    // The bone on the other side (null: none, or it is of the middle).
    public static string? Partner(string bone, MeshFile mesh) => MeshBone.SidesOf(mesh.Bones).Other(bone) is { } other && other != bone ? other : null;

    // Bones with a side whose partner the mesh doesn't have.
    public static List<string> Unpaired(MeshFile mesh)
    {
        var sides = MeshBone.SidesOf(mesh.Bones);
        return [.. mesh.Bones.Where(b => BoneSides.Side(b.Name) != 0 && (sides.Other(b.Name) ?? b.Name) == b.Name).Select(b => b.Name)];
    }

    // The name without its namespace and side, lower case, no separators: `mixamorig:LeftUpLeg`
    // and `thigh.L` as `upleg` and `thigh` (what RagdollAuto recognises a bone by).
    public static string BaseName(string name) => string.Concat(BoneSides.Sideless(name).Where(c => !"._- ".Contains(c))).ToLowerInvariant();
}

public static class RagdollEdit
{
    // ---- rounding (as the file keeps them) ----

    public static float RoundLength(float value) => Round(value, 10000.0);
    public static float RoundMass(float value) => Round(value, 1000.0);
    public static float RoundAngle(float value) => Round(value, 10.0);
    public static float RoundAxis(float value) => Round(value, 1000.0);
    public static Vector3 RoundLength(Vector3 v) => new(RoundLength(v.X), RoundLength(v.Y), RoundLength(v.Z));
    public static Vector3 RoundAxis(Vector3 v) => new(RoundAxis(v.X), RoundAxis(v.Y), RoundAxis(v.Z));

    private static float Round(float value, double scale)
    {
        if (!float.IsFinite(value)) return value;
        var rounded = (float)(Math.Round(value * scale, MidpointRounding.AwayFromZero) / scale);
        return rounded == 0 ? 0f : rounded;
    }

    // ---- frames ----

    // A joint's rest axes in model space (unit; the rest matrices are rotations and a translation).
    public static (Vector3 X, Vector3 Y, Vector3 Z) Axes(in Matrix4x4 m) =>
        (Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitX, m)),
         Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitY, m)),
         Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitZ, m)));

    public static Vector3 ToModel(Vector3 local, in Matrix4x4 m) => Vector3.TransformNormal(local, m);

    public static Vector3 ToLocal(Vector3 model, in Matrix4x4 m)
    {
        var (x, y, z) = Axes(m);
        return new Vector3(Vector3.Dot(model, x), Vector3.Dot(model, y), Vector3.Dot(model, z));
    }

    private static Vector3 MirrorX(Vector3 v) => new(-v.X, v.Y, v.Z);

    // ---- mirror ----

    // The body as it is on `toBone` mirrored across X = 0 (both bones the rig's).
    public static MeshRagdollBody Mirror(MeshRagdollBody body, Rig rig, string toBone)
    {
        var from = rig.FindJoint(body.Bone);
        var to = rig.FindJoint(toBone);
        if (from < 0 || to < 0) throw new ArgumentException($"no bone {(from < 0 ? body.Bone : toBone)}");
        var mf = rig.RestModel[from];
        var mt = rig.RestModel[to];
        var m = body.Clone();
        m.Bone = toBone;
        m.Offset = body.Offset == Vector3.Zero ? Vector3.Zero : RoundLength(ToLocal(MirrorX(ToModel(body.Offset, mf)), mt));
        switch (body.Joint)
        {
            case MeshJointType.Ball:
            {
                var axis = ToLocal(MirrorX(ToModel(body.Axis ?? Vector3.UnitY, mf)), mt);
                m.Axis = body.Axis == null && Vector3.Distance(axis, Vector3.UnitY) < 1e-3f ? null : RoundAxis(axis);
                m.Min = body.Max is { } max ? -max : null;
                m.Max = body.Min is { } min ? -min : null;
                break;
            }
            case MeshJointType.Hinge:
                if (body.Axis is { } hinge) m.Axis = RoundAxis(ToLocal(-MirrorX(ToModel(hinge, mf)), mt));
                break;
        }
        return m;
    }

    // ---- one edit, with symmetry ----

    // The ragdoll with `edited` (the body after the edit; `fields`: what the edit set) in place,
    // and with symmetry its mirror onto the partner bone: only those fields of the partner's own
    // body, or the whole mirrored body where the partner has none. partner: the bone mirrored to.
    public static MeshRagdoll Edit(MeshRagdoll ragdoll, MeshRagdollBody edited, RagdollField fields,
        MeshFile mesh, Rig? rig, bool symmetry, out string? partner)
    {
        partner = null;
        var next = ragdoll.WithBody(edited);
        if (!symmetry || rig == null || RagdollSymmetry.Partner(edited.Bone, mesh) is not { } other) return next;
        partner = other;
        var mirrored = Mirror(edited, rig, other);
        var existing = next.FindBody(other);
        return next.WithBody(existing == null ? mirrored : ApplyFields(existing, mirrored, fields, edited.Joint));
    }

    // The partner's body with the mirrored edit's fields (a ball's min and max swap sides).
    public static MeshRagdollBody ApplyFields(MeshRagdollBody target, MeshRagdollBody mirrored, RagdollField fields, MeshJointType editedJoint)
    {
        var b = target.Clone();
        if (fields.HasFlag(RagdollField.Radius)) b.Radius = mirrored.Radius;
        if (fields.HasFlag(RagdollField.EndRadius)) b.EndRadius = mirrored.EndRadius;
        if (fields.HasFlag(RagdollField.Length)) b.Length = mirrored.Length;
        if (fields.HasFlag(RagdollField.Offset)) b.Offset = mirrored.Offset;
        if (fields.HasFlag(RagdollField.Mass)) b.Mass = mirrored.Mass;
        if (fields.HasFlag(RagdollField.Joint) || b.Joint != mirrored.Joint &&
            (fields & (RagdollField.Axis | RagdollField.Swing | RagdollField.Min | RagdollField.Max)) != 0)
        {
            b.Joint = mirrored.Joint;
            b.Axis = mirrored.Axis;
            b.Swing = mirrored.Swing;
            b.Min = mirrored.Min;
            b.Max = mirrored.Max;
            return b;
        }
        if (fields.HasFlag(RagdollField.Axis)) b.Axis = mirrored.Axis;
        if (fields.HasFlag(RagdollField.Swing)) b.Swing = mirrored.Swing;
        var ball = editedJoint == MeshJointType.Ball;
        if (fields.HasFlag(RagdollField.Min))
        {
            if (ball) b.Max = mirrored.Max;
            else b.Min = mirrored.Min;
        }
        if (fields.HasFlag(RagdollField.Max))
        {
            if (ball) b.Min = mirrored.Min;
            else b.Max = mirrored.Max;
        }
        return b;
    }

    // Without the body on `bone` (and with symmetry its partner's).
    public static MeshRagdoll Delete(MeshRagdoll ragdoll, string bone, MeshFile mesh, bool symmetry, out string? partner)
    {
        partner = symmetry ? RagdollSymmetry.Partner(bone, mesh) : null;
        var next = ragdoll.WithoutBody(bone);
        if (partner != null && next.FindBody(partner) != null) next = next.WithoutBody(partner);
        else partner = null;
        return next;
    }

    // ---- mass ----

    // Every mass scaled so the total is `total` (kg; rounded to 1 g each).
    public static MeshRagdoll WithTotalMass(MeshRagdoll ragdoll, float total)
    {
        var now = ragdoll.TotalMass;
        if (!(now > 0) || !(total > 0)) return ragdoll;
        var scale = total / now;
        var next = new MeshRagdoll { Line = ragdoll.Line, Column = ragdoll.Column };
        foreach (var body in ragdoll.Bodies)
        {
            var b = body.Clone();
            b.Mass = MathF.Max(0.001f, RoundMass(body.Mass * scale));
            next.Bodies.Add(b);
        }
        return next;
    }

    // ---- copy ----

    // `source`'s bodies on this mesh's bones by name (exact, else the part after a namespace
    // colon, case aside), in source's order; missing: the bodies whose bone isn't found.
    public static MeshRagdoll CopyByName(MeshRagdoll source, MeshFile mesh, out List<string> missing)
    {
        missing = [];
        var next = new MeshRagdoll();
        foreach (var body in source.Bodies)
        {
            var bone = MatchBone(body.Bone, mesh);
            if (bone == null || next.FindBody(bone) != null)
            {
                missing.Add(body.Bone);
                continue;
            }
            var b = body.Clone();
            b.Bone = bone;
            b.Line = b.Column = b.JointLine = b.JointColumn = 0;
            next.Bodies.Add(b);
        }
        return next;
    }

    public static string? MatchBone(string name, MeshFile mesh)
    {
        if (mesh.FindBone(name) >= 0) return name;
        var bare = name[(name.LastIndexOf(':') + 1)..];
        foreach (var bone in mesh.Bones)
            if (bone.Name[(bone.Name.LastIndexOf(':') + 1)..].Equals(bare, StringComparison.OrdinalIgnoreCase))
                return bone.Name;
        return null;
    }

    // ---- capsule volume ----

    // A tapered capsule's volume: the frustum between the two radii plus the two half balls.
    public static float Volume(float radius, float endRadius, float length) =>
        MathF.PI * length * (radius * radius + radius * endRadius + endRadius * endRadius) / 3f +
        2f / 3f * MathF.PI * (radius * radius * radius + endRadius * endRadius * endRadius);

    public static float Volume(MeshRagdollBody body, Rig rig)
    {
        var joint = rig.FindJoint(body.Bone);
        var length = body.Length ?? (joint >= 0 ? rig.Lengths[joint] : 0f);
        return Volume(body.Radius, body.EndRadius ?? body.Radius, length);
    }
}
