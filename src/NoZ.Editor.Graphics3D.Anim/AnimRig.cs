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

    // The XYZ Euler degrees of a rotation (EulerXyz's inverse), in double; with `near`, the
    // equivalent angles nearest it (no 360 degree jumps, the other solution when nearer).
    public static Vector3 ToEulerXyz(Quaternion q, Vector3? near = null)
    {
        double w = q.W, x = q.X, y = q.Y, z = q.Z;
        var n = Math.Sqrt(w * w + x * x + y * y + z * z);
        if (n > 0) { w /= n; x /= n; y /= n; z /= n; }
        double m00 = 1 - 2 * (y * y + z * z), m10 = 2 * (x * y + w * z);
        double m20 = 2 * (x * z - w * y), m21 = 2 * (y * z + w * x), m22 = 1 - 2 * (x * x + y * y);
        double m11 = 1 - 2 * (x * x + z * z), m12 = 2 * (y * z - w * x);
        var cy = Math.Sqrt(m00 * m00 + m10 * m10);
        (double X, double Y, double Z) first, second;
        if (cy > 1e-9)
        {
            first = (Math.Atan2(m21, m22), Math.Atan2(-m20, cy), Math.Atan2(m10, m00));
            second = (Math.Atan2(-m21, -m22), Math.Atan2(-m20, -cy), Math.Atan2(-m10, -m00));
        }
        else
            first = second = (Math.Atan2(-m12, m11), Math.Atan2(-m20, cy), 0.0);
        const double toDegrees = 180.0 / Math.PI;
        Vector3 Degrees((double X, double Y, double Z) a) => new((float)(a.X * toDegrees), (float)(a.Y * toDegrees), (float)(a.Z * toDegrees));
        if (near is not { } p) return Degrees(first);
        static double Near(double a, double previous) => a + 2 * Math.PI * Math.Round((previous - a) / (2 * Math.PI));
        var pr = (p.X / toDegrees, p.Y / toDegrees, p.Z / toDegrees);
        var a = (Near(first.X, pr.Item1), Near(first.Y, pr.Item2), Near(first.Z, pr.Item3));
        var b = (Near(second.X, pr.Item1), Near(second.Y, pr.Item2), Near(second.Z, pr.Item3));
        var da = Math.Abs(a.Item1 - pr.Item1) + Math.Abs(a.Item2 - pr.Item2) + Math.Abs(a.Item3 - pr.Item3);
        var db = Math.Abs(b.Item1 - pr.Item1) + Math.Abs(b.Item2 - pr.Item2) + Math.Abs(b.Item3 - pr.Item3);
        return Degrees(da <= db ? a : b);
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
