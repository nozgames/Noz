//
//  The shoulder read off the shape: where the arm leaves the torso (the armpit), the top of the
//  shoulder over it, the upper arm's line and thickness, and where a joint sits among them.
//

using System.Numerics;

namespace MeshConvert.AutoRig;

public sealed class ShoulderShape
{
    public bool Found;
    public Vector3 Pit;                     // the armpit: the arm's inner side where it joins the torso
    public Vector3 Ring;                    // the centre of the arm's last own section before the torso
    public Vector3 Seed;                    // a point just inside the armpit; the body is solid from it up to Top
    public float Top;                       // the height of the shoulder's top over the armpit
    public float Station;                   // along the arm's line from Start to where the arm joins the torso
    public float Radius;                    // the upper arm's, below the shoulder
    public Vector3 Start, Down;             // a point on the upper arm's line and its direction (to the hand)
    public float Droop;                     // degrees the upper arm hangs under the horizontal
}

public sealed class ShoulderRow
{
    public string Side = "";
    public Vector3 Joint;
    public ShoulderShape Shape = new();
    public string Line = "";                // where the arm's line came from: mesh | bones
    public float Up, Out, Front, Back;      // from the joint to the surface: straight up, sideways, forward, backward (NaN: none)
    public float Rise;                      // the joint's height between the armpit (0) and the shoulder's top (1)
    public float Outside;                   // the joint outside the armpit, in arm radii
    public float OffLine;                   // the joint off the upper arm's line, in arm radii: over it (up and out) positive
    public float Over;                      // from the joint to the surface across the arm's line, up and out
    public Vector3? Suggest;                // where the fit's rule puts the joint in this cap
}

public static class ShoulderProbe
{
    // From a point inside the mesh to where a ray first leaves it (NaN: no surface that way).
    public static float Exit(RigMesh mesh, Vector3 from, Vector3 direction)
    {
        var (t, tri) = mesh.CastHit(from, direction, 4 * mesh.H);
        return tri < 0 ? float.NaN : t;
    }

    public static List<ShoulderRow> Run(Rigged rig)
    {
        var rows = new List<ShoulderRow>();
        var mesh = rig.Mesh;
        BodyScan? scan = null;
        try { scan = new BodyScan(mesh); }
        catch (InvalidDataException) { }
        foreach (var side in new[] { BodyScan.Left, BodyScan.Right })
        {
            var name = side == BodyScan.Left ? "Left" : "Right";
            int arm = rig.Find(name + "Arm"), fore = rig.Find(name + "ForeArm"), hip = rig.Find(name + "UpLeg");
            if (arm < 0 || fore < 0) continue;
            var row = new ShoulderRow { Side = name, Joint = rig.Head[arm] };
            var sign = BodyScan.Sign(side);
            row.Up = Exit(mesh, row.Joint, Vector3.UnitY);
            row.Out = Exit(mesh, row.Joint, Vector3.UnitX * sign);
            row.Front = Exit(mesh, row.Joint, Vector3.UnitZ);
            row.Back = Exit(mesh, row.Joint, -Vector3.UnitZ);
            if (scan != null)
            {
                // The arm's line as the fit reads it (an A-pose); else along the rig's own bone.
                var line = RigFit.ArmLine(RigFit.ArmRun(scan, side, hip >= 0 ? rig.Head[hip].Y : scan.Crotch));
                row.Line = "mesh";
                if (line == null)
                {
                    line = ((rig.Head[arm] + rig.Head[fore]) * 0.5f, Vector3.Normalize(rig.Head[fore] - rig.Head[arm]));
                    row.Line = "bones";
                }
                var shape = row.Shape = scan.Shoulder(line.Value.Start, -line.Value.Down);
                if (shape.Found)
                {
                    row.Rise = (row.Joint.Y - shape.Pit.Y) / (shape.Top - shape.Pit.Y);
                    row.Outside = (row.Joint.X - shape.Pit.X) * sign / shape.Radius;
                    var off = row.Joint - shape.Start;
                    off -= shape.Down * Vector3.Dot(off, shape.Down);
                    var over = new Vector3(sign, 1, 0);
                    over -= shape.Down * Vector3.Dot(over, shape.Down);
                    over = Vector3.Normalize(over);
                    row.OffLine = Vector3.Dot(off, over) / shape.Radius;
                    row.Over = Exit(mesh, row.Joint, over);
                    row.Suggest = RigFit.ShoulderJoint(scan, shape, sign);
                }
            }
            rows.Add(row);
        }
        return rows;
    }
}
