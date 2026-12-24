//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A native mesh's `ragdoll` (MeshFile.Ragdoll.cs) -> the runtime RagdollData the SkinnedMesh
//  asset carries as its optional RGDL chunk: bodies on the rig's joints (skeleton order, parents
//  first), the defaults filled in (length: the bone's; end radius: the start's; no joint: a free
//  ball; a ball's cone axis: the bone's Y; swing 180, twist -180..180), angles in radians.
//
//  Errors (nothing imports; every one listed, file(line,col)): a body on a bone the mesh doesn't
//  have, a bone with two bodies, a radius or mass not above 0, a negative length, min above max,
//  a swing outside 0..180 or an angle outside -180..180, a zero axis. Warnings: a joint on a body
//  without a parent body (ignored), a body that moves no deform bone.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public static partial class RigImporter
{
    private const float DegreesToRadians = MathF.PI / 180f;

    // Null when the mesh has no ragdoll (or an empty one). Throws InvalidDataException with every
    // error when it can't be one.
    public static RagdollData? BuildRagdoll(MeshFile mesh, Rig rig, List<MeshDiagnostic> diagnostics)
    {
        if (mesh.Ragdoll is not { Bodies.Count: > 0 } ragdoll) return null;

        var errors = new List<MeshDiagnostic>();
        void Error(MeshRagdollBody body, string message, bool joint = false) =>
            errors.Add(new MeshDiagnostic(body.File ?? mesh.File, joint ? body.JointLine : body.Line, joint ? body.JointColumn : body.Column, message));

        var byJoint = new SortedDictionary<int, MeshRagdollBody>();
        foreach (var body in ragdoll.Bodies)
        {
            var joint = rig.FindJoint(body.Bone);
            if (joint < 0)
            {
                Error(body, $"body `{body.Bone}`: the mesh has no bone `{body.Bone}`");
                continue;
            }
            if (!byJoint.TryAdd(joint, body))
            {
                Error(body, $"bone `{body.Bone}` has two bodies");
                continue;
            }
            if (!(body.Radius > 0) || body.EndRadius is { } end && !(end > 0))
                Error(body, $"body `{body.Bone}`: a radius must be above 0");
            if (!(body.Mass > 0))
                Error(body, $"body `{body.Bone}`: the mass must be above 0 (kg)");
            if (body.Length is { } length && length < 0)
                Error(body, $"body `{body.Bone}`: the length can't be negative");
            if (body.Joint == MeshJointType.None) continue;
            var min = body.Min ?? -180f;
            var max = body.Max ?? 180f;
            if (min > max)
                Error(body, $"body `{body.Bone}`: {body.Joint.ToString().ToLowerInvariant()} min {min} is above max {max}", joint: true);
            if (min < -180f || max > 180f)
                Error(body, $"body `{body.Bone}`: min and max are degrees in -180..180", joint: true);
            if (body.Swing is { } swing && swing is < 0 or > 180f)
                Error(body, $"body `{body.Bone}`: swing is degrees in 0..180", joint: true);
            if (body.Axis is { } axis && !(axis.Length() > 1e-6f))
                Error(body, $"body `{body.Bone}`: the {body.Joint.ToString().ToLowerInvariant()} axis is zero", joint: true);
        }
        if (errors.Count > 0)
            throw new InvalidDataException(string.Join("\n", errors));

        var count = byJoint.Count;
        var bodies = new RagdollBody[count];
        var joints = new RagdollJoint[count];
        var hasBody = new bool[rig.JointCount];
        foreach (var j in byJoint.Keys) hasBody[j] = true;
        var i = 0;
        foreach (var (j, body) in byJoint)
        {
            bodies[i] = new RagdollBody
            {
                Bone = j,
                Radius = body.Radius,
                EndRadius = body.EndRadius ?? body.Radius,
                Length = body.Length ?? rig.Lengths[j],
                Offset = body.Offset,
                Mass = body.Mass,
            };
            var root = true;
            for (var p = rig.Parents[j]; p >= 0 && root; p = rig.Parents[p])
                root = !hasBody[p];
            if (root)
            {
                if (body.Joint != MeshJointType.None)
                    diagnostics.Add(new MeshDiagnostic(body.File ?? mesh.File, body.JointLine, body.JointColumn,
                        $"body `{body.Bone}` has no parent body (no body on a bone above it); its {body.Joint.ToString().ToLowerInvariant()} is ignored"));
            }
            else
            {
                var hinge = body.Joint == MeshJointType.Hinge;
                joints[i] = new RagdollJoint
                {
                    Type = hinge ? RagdollJointType.Hinge : RagdollJointType.Ball,
                    Axis = Vector3.Normalize(body.Axis ?? Vector3.UnitY),
                    SwingAngle = hinge ? 0f : (body.Swing ?? 180f) * DegreesToRadians,
                    MinAngle = (body.Min ?? -180f) * DegreesToRadians,
                    MaxAngle = (body.Max ?? 180f) * DegreesToRadians,
                };
            }
            i++;
        }

        var result = new RagdollData(bodies, joints, rig.Parents, rig.InverseBind);

        // A body that moves no deform bone moves nothing you can see.
        for (var b = 0; b < count; b++)
        {
            var moves = false;
            for (var j = 0; j < rig.JointCount && !moves; j++)
                moves = result.BoneBody[j] == b && rig.Deform[j];
            if (!moves)
            {
                var body = byJoint[bodies[b].Bone];
                diagnostics.Add(new MeshDiagnostic(body.File ?? mesh.File, body.Line, body.Column,
                    $"body `{body.Bone}` moves no deform bone (neither its bone nor any bone that follows it deforms the mesh)"));
            }
        }
        return result;
    }
}
