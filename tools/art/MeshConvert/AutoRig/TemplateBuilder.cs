//
//  A skeleton template from a rest skeleton and its reference mesh (how human.rig was made from
//  Mesh2Motion's skeleton.glb and model.glb): the joints' rest frames, their game names and aims
//  by the given tables, and the measures the fit places joints by, read off the reference mesh
//  with the same scan the fit runs on a character.
//

using System.Numerics;

namespace MeshConvert.AutoRig;

public static class TemplateBuilder
{
    public static RigTemplate Build(string name, string prefix, string source, IReadOnlyList<string> names, IReadOnlyList<int> parents, IReadOnlyList<Matrix4x4> world,
        IReadOnlyList<Vector3> positions, IEnumerable<int[]> faces, Func<string, string> gameName, Func<string, IReadOnlyList<string>, string> aim)
    {
        var t = new RigTemplate { Name = name, Prefix = prefix, Source = source };
        for (var j = 0; j < names.Count; j++)
        {
            Matrix4x4.Decompose(world[j], out _, out var rotation, out var translation);
            var children = Enumerable.Range(0, names.Count).Where(c => parents[c] == j).Select(c => names[c]).ToList();
            t.Joints.Add(new TemplateJoint
            {
                Name = names[j], Parent = parents[j], Head = translation, Rot = Quaternion.Normalize(rotation),
                Game = gameName(names[j]), Aim = aim(names[j], children), Leaf = names[j].Contains("_leaf", StringComparison.Ordinal),
            });
        }
        var mesh = RigMesh.Build(positions, faces);
        var scan = new BodyScan(mesh);
        var m = t.Measures;
        var foot = t.Head("foot_l");
        var shoulder = t.Head("upperarm_l");
        var elbow = t.Head("lowerarm_l");
        m["height"] = scan.H;
        m["crotch"] = scan.Crotch;
        m["ankle_narrow"] = scan.AnkleNarrow(BodyScan.Left) - scan.Y0;
        var legLength = scan.Crotch - foot.Y;
        var top = scan.LegContour(BodyScan.Left, scan.Crotch - 0.04f * legLength) ?? throw new InvalidDataException("the reference mesh's leg has no section below the crotch");
        m["leg_x"] = MathF.Abs(top.Centre.X - scan.Cx);
        m["leg_z"] = top.Centre.Z;
        m["leg_depth"] = top.Extent.Z;
        var (heel, toe, _) = scan.Foot(BodyScan.Left, scan.Y0 + 0.75f * (foot.Y - scan.Y0));
        m["heel"] = heel;
        m["toe"] = toe;
        var start = (shoulder + elbow) * 0.5f;
        var inward = Vector3.Normalize(shoulder - elbow);
        var (station, radius) = scan.ArmMerge(start, inward, 0.5f * scan.H);
        m["shoulder_k"] = ((shoulder - start).Length() - station) / radius;
        m["neck_narrow"] = scan.Narrowest(shoulder.Y, scan.Top - 0.05f * scan.H);
        m["top"] = scan.Top;
        foreach (var joint in new[] { "pelvis", "spine_01", "spine_02", "spine_03", "neck_01", "head", "head_leaf", "clavicle_l" })
        {
            var p = t.Head(joint);
            var depth = scan.Depth(p.Y) ?? throw new InvalidDataException($"the reference mesh has no torso section at {joint}");
            m["depth_" + joint] = (p.Z - depth.Back) / (depth.Front - depth.Back);
        }
        var tip = shoulder;
        foreach (var p in mesh.P)
            if (p.X > shoulder.X && (p - shoulder).LengthSquared() > (tip - shoulder).LengthSquared()) tip = p;
        t.Points["fingertip"] = tip;
        return t;
    }
}
