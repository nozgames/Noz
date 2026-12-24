//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What AnimSampler needs of a skeleton (IAnimRig: the importer's Rig, or tools/art/MeshConvert's
//  bones), the Euler convention the clip format uses (AnimMath) and the diagnostics the clip
//  reader writes (MeshDiagnostic): the anim project's whole outside surface.
//

using System.Numerics;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("NoZ.Editor.Graphics3D")]
[assembly: InternalsVisibleTo("NoZ.Editor.Graphics3D.Tests")]

namespace NoZ.Editor.Graphics3D;

public interface IAnimRig
{
    int JointCount { get; }
    JointPose[] RestPose { get; }      // relative to the parent, parents first
    int FindJoint(string name);        // -1: not in the rig
}

public static class AnimMath
{
    // XYZ Euler (degrees, Blender's convention): about X, then Y, then Z.
    public static Quaternion EulerXyz(Vector3 degrees)
    {
        var r = degrees * (MathF.PI / 180f);
        return Quaternion.CreateFromAxisAngle(Vector3.UnitZ, r.Z) *
               Quaternion.CreateFromAxisAngle(Vector3.UnitY, r.Y) *
               Quaternion.CreateFromAxisAngle(Vector3.UnitX, r.X);
    }
}

public readonly record struct MeshDiagnostic(string File, int Line, int Column, string Message)
{
    public override string ToString() => Line > 0 ? $"{File}({Line},{Column}): {Message}" : $"{File}: {Message}";

    // Where it is, for a list shown with the mesh `own`: "line 12", or "tunic.mesh line 12" when
    // it is in another file (a parent's or an item's part); empty without a line.
    public string Where(string own)
    {
        if (Line <= 0) return "";
        return File.Length > 0 && own.Length > 0 &&
               !string.Equals(System.IO.Path.GetFullPath(File), System.IO.Path.GetFullPath(own), StringComparison.OrdinalIgnoreCase)
            ? $"{System.IO.Path.GetFileName(File)} line {Line}"
            : $"line {Line}";
    }
}
