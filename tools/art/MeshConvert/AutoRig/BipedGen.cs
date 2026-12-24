//
//  A generated biped: a standing, A-posed figure of round limbs with the joints it was built
//  from. The bench's and the tests' known case: a rig fitted to it is measured against where its
//  joints really are.
//
//  The figure is an implicit surface (the smooth union of tapered capsules, torso and feet
//  flattened), taken off a grid as quads (surface nets: a vertex in every cell the surface
//  crosses, a quad across every grid edge it crosses). One closed surface, all quads,
//  mirror-symmetric about x = 0, standing on y = 0, facing +Z, its left at +X. Hands are mittens.
//

using System.Numerics;

namespace MeshConvert.AutoRig;

public sealed class BipedOptions
{
    public float Height = 1.7f;
    public float Cell = 0.015f;         // the grid's cell at a height of 1.7 (scaled with it)
    public float ArmsDown = 45;         // the arms' angle under the horizontal, degrees
}

public sealed class Biped
{
    public List<Vector3> Vertices = [];
    public List<int[]> Faces = [];
    public Dictionary<string, Vector3> Joints = new(StringComparer.Ordinal);    // the joints the limbs were built on, by bone name (no prefix)

    public string MeshText() => RigBench.StaticText(Vertices, Faces);
}

public static class BipedGen
{
    // A tapered capsule from A to B; Depth squeezes it front to back about its own axis.
    private readonly record struct Limb(Vector3 A, Vector3 B, float Ra, float Rb, float Depth = 1);

    public static Biped Make(BipedOptions? options = null)
    {
        var o = options ?? new BipedOptions();
        var scale = o.Height / 1.7f;
        var down = o.ArmsDown * MathF.PI / 180;
        var arm = new Vector3(MathF.Cos(down), -MathF.Sin(down), 0);
        var fore = Vector3.Normalize(arm + new Vector3(0, 0, 0.2f));        // a little bent, so there is an elbow to find

        // The left side's joints, at a height of 1.7 m.
        Vector3 hip = new(0.095f, 0.93f, 0), knee = new(0.095f, 0.5f, 0.035f), ankle = new(0.095f, 0.085f, -0.01f);
        Vector3 ball = new(0.095f, 0.035f, 0.125f), toe = new(0.095f, 0.03f, 0.205f);
        Vector3 shoulder = new(0.19f, 1.41f, 0), elbow = shoulder + arm * 0.28f, wrist = elbow + fore * 0.26f, tip = wrist + fore * 0.18f;
        Vector3 pelvis = new(0, 0.97f, 0), chest = new(0, 1.3f, 0), neck = new(0, 1.4f, 0), head = new(0, 1.6f, 0.01f), crown = new(0, 1.63f, 0.01f);

        var limbs = new List<Limb>
        {
            new(pelvis, chest, 0.135f, 0.15f, 0.72f),
            new(new Vector3(0, 1.39f, 0), new Vector3(0.165f, 1.41f, 0), 0.064f, 0.058f),            // across the shoulders
            new(neck, new Vector3(0, 1.56f, 0.005f), 0.05f, 0.05f),
            new(head, crown, 0.085f, 0.07f),
            new(hip, knee, 0.085f, 0.055f),
            new(knee, ankle, 0.055f, 0.036f),
            new(ankle + new Vector3(0, -0.04f, -0.03f), ball, 0.042f, 0.035f, 1),
            new(ball, toe, 0.035f, 0.03f),
            new(shoulder, elbow, 0.052f, 0.042f),
            new(elbow, wrist, 0.042f, 0.027f),
            new(wrist + fore * 0.05f, tip - fore * 0.035f, 0.04f, 0.035f),
        };
        static Vector3 Mirror(Vector3 p) => new(-p.X, p.Y, p.Z);
        foreach (var limb in limbs.ToArray())
            if (limb.A.X != 0 || limb.B.X != 0) limbs.Add(limb with { A = Mirror(limb.A), B = Mirror(limb.B) });

        float Distance(Vector3 p)
        {
            const float blend = 0.02f;
            var d = float.MaxValue;
            foreach (var limb in limbs)
            {
                var q = limb.Depth == 1 ? p : new Vector3(p.X, p.Y, limb.A.Z + (p.Z - limb.A.Z) / limb.Depth);
                var along = limb.B - limb.A;
                var t = Math.Clamp(Vector3.Dot(q - limb.A, along) / along.LengthSquared(), 0, 1);
                var one = (q - (limb.A + along * t)).Length() - (limb.Ra + (limb.Rb - limb.Ra) * t);
                var h = MathF.Max(blend - MathF.Abs(d - one), 0) / blend;
                d = MathF.Min(d, one) - h * h * blend * 0.25f;
            }
            return d;
        }

        // The grid: x = 0 on a plane of nodes, so the two halves are cut alike.
        Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
        foreach (var limb in limbs)
        {
            var r = new Vector3(MathF.Max(limb.Ra, limb.Rb) + 0.04f);
            lo = Vector3.Min(lo, Vector3.Min(limb.A, limb.B) - r);
            hi = Vector3.Max(hi, Vector3.Max(limb.A, limb.B) + r);
        }
        var cell = o.Cell;
        var half = (int)MathF.Ceiling(MathF.Max(-lo.X, hi.X) / cell);
        int nx = 2 * half, ny = (int)MathF.Ceiling((hi.Y - lo.Y) / cell), nz = (int)MathF.Ceiling((hi.Z - lo.Z) / cell);
        var origin = new Vector3(-half * cell, lo.Y, lo.Z);
        Vector3 Node(int i, int j, int k) => new((i - half) * cell, origin.Y + j * cell, origin.Z + k * cell);
        var field = new float[(nx + 1) * (ny + 1) * (nz + 1)];
        int At(int i, int j, int k) => (k * (ny + 1) + j) * (nx + 1) + i;
        for (var k = 0; k <= nz; k++)
            for (var j = 0; j <= ny; j++)
                for (var i = 0; i <= half; i++)
                    field[At(i, j, k)] = field[At(nx - i, j, k)] = Distance(Node(i, j, k));

        var biped = new Biped();
        var vertexOf = new int[nx * ny * nz];
        int Cell(int i, int j, int k) => (k * ny + j) * nx + i;
        Array.Fill(vertexOf, -1);
        for (var k = 0; k < nz; k++)
            for (var j = 0; j < ny; j++)
                for (var i = 0; i < nx; i++)
                {
                    var sum = Vector3.Zero;
                    var crossings = 0;
                    void Edge(int ai, int aj, int ak, int bi, int bj, int bk)
                    {
                        float a = field[At(ai, aj, ak)], b = field[At(bi, bj, bk)];
                        if (a < 0 == b < 0) return;
                        sum += Vector3.Lerp(Node(ai, aj, ak), Node(bi, bj, bk), a / (a - b));
                        crossings++;
                    }
                    for (var u = 0; u < 2; u++)
                        for (var v = 0; v < 2; v++)
                        {
                            Edge(i, j + u, k + v, i + 1, j + u, k + v);
                            Edge(i + u, j, k + v, i + u, j + 1, k + v);
                            Edge(i + u, j + v, k, i + u, j + v, k + 1);
                        }
                    if (crossings == 0) continue;
                    vertexOf[Cell(i, j, k)] = biped.Vertices.Count;
                    biped.Vertices.Add(sum / crossings);
                }
        void Quad(bool insideFirst, int a, int b, int c, int d)
        {
            if (a < 0 || b < 0 || c < 0 || d < 0) return;
            biped.Faces.Add(insideFirst ? [a, b, c, d] : [d, c, b, a]);
        }
        for (var k = 1; k < nz; k++)
            for (var j = 1; j < ny; j++)
                for (var i = 1; i < nx; i++)
                {
                    var here = field[At(i, j, k)] < 0;
                    if (here != field[At(i + 1, j, k)] < 0) Quad(here, vertexOf[Cell(i, j - 1, k - 1)], vertexOf[Cell(i, j, k - 1)], vertexOf[Cell(i, j, k)], vertexOf[Cell(i, j - 1, k)]);
                    if (here != field[At(i, j + 1, k)] < 0) Quad(here, vertexOf[Cell(i - 1, j, k - 1)], vertexOf[Cell(i - 1, j, k)], vertexOf[Cell(i, j, k)], vertexOf[Cell(i, j, k - 1)]);
                    if (here != field[At(i, j, k + 1)] < 0) Quad(here, vertexOf[Cell(i - 1, j - 1, k)], vertexOf[Cell(i, j - 1, k)], vertexOf[Cell(i, j, k)], vertexOf[Cell(i - 1, j, k)]);
                }

        // Onto the ground, to its height.
        var ground = biped.Vertices.Min(v => v.Y);
        var lift = new Vector3(0, -ground, 0);
        for (var v = 0; v < biped.Vertices.Count; v++) biped.Vertices[v] = (biped.Vertices[v] + lift) * scale;
        void Joint(string name, Vector3 p) => biped.Joints[name] = (p + lift) * scale;
        foreach (var (name, p) in new[] { ("UpLeg", hip), ("Leg", knee), ("Foot", ankle), ("ToeBase", ball), ("Arm", shoulder), ("ForeArm", elbow), ("Hand", wrist) })
        {
            Joint("Left" + name, p);
            Joint("Right" + name, Mirror(p));
        }
        return biped;
    }
}
