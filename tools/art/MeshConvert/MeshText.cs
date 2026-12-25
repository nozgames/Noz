//
//  A static .mesh as text (docs/MeshFormat.md): written in the canonical form the editor's
//  MeshFile.Write produces, through the engine's own KdlWriter, so the editor reads it and
//  writes it back byte for byte (MeshConvert.Tests checks it). Positions to 0.1 mm as
//  MeshFile.RoundPosition, faces in one group with no `smooth` flag (smooth is the default; flat
//  faces say `smooth=#false`) unless told otherwise, gradient per face,
//  the default tone (0.5) left out. Also a small reader for `stats` (any static .mesh).
//

using System.Numerics;
using NoZ;

namespace MeshConvert;

public sealed class MeshFace
{
    public int[] Vertices = [];
    public string Gradient = "";
    public float Tone = MeshText.DefaultTone;
    public float[]? CornerTones;
    public bool? Smooth;                    // null: the group's
    public string Plane = "";               // its named plane (docs/MeshFormat.md "Planes")
    public int Line;                        // in the file it was read from (0: made here)
}

public sealed class MeshGroup
{
    public string? Part;
    // As written (MeshFile's MeshFaceGroup.Smooth): null smooth by the mesh's angle (the default),
    // false flat, true smooth to the marked edges (no angle unless the mesh sets one); written
    // back as read.
    public bool? Smooth;
    public bool Drawn = true;               // false: role=collision or shot in the file it was read from
    public List<MeshFace> Faces = [];
}

public sealed class MeshText
{
    public const float DefaultTone = 0.5f;
    public string Palette = "palette";
    public float? SmoothAngle;              // `smooth_angle <deg>` as written (null: the importer's default, 30)
    public bool OwnShading;                 // `shading own` (docs/MeshFormat.md)
    public float? IslandNormals;            // `island_normals <strength>` (the same page)
    public List<Vector3> Vertices = [];
    public List<string> Names = [];         // the vertices' names, "" for none (docs/MeshFormat.md "Corners"); empty: none has one
    public List<MeshGroup> Groups = [];
    public List<(int A, int B)> SharpEdges = [];
    // A rig (MeshFile.Rig.cs's canonical form): bones parents first, clips, per vertex weights.
    public List<Rig.RigBone> Bones = [];
    public List<(string Name, string Path)> Clips = [];
    public List<(string Bone, float Weight)[]?> Weights = [];

    public static float RoundPosition(float value)
    {
        var rounded = (float)(Math.Round((double)value * 10000.0, MidpointRounding.AwayFromZero) / 10000.0);
        return rounded == 0 ? 0f : rounded;
    }

    private static KdlValue Number(float value) => KdlValue.FromNumber(value == 0 ? 0f : value);

    public string Write()
    {
        var document = new KdlDocument { Version = Names.Exists(n => n.Length > 0) ? 3 : Groups.Exists(g => g.Faces.Exists(f => f.Plane.Length > 0)) ? 2 : 1, NewLine = "\n" };
        if (Palette.Length > 0) document.Add(new KdlNode("palette", KdlValue.FromString(Palette)));
        if (SmoothAngle is { } angle) document.Add(new KdlNode("smooth_angle", Number(angle)));
        if (OwnShading) document.Add(new KdlNode("shading", KdlValue.FromString("own")));
        if (IslandNormals is { } strength) document.Add(new KdlNode("island_normals", Number(strength)));
        if (Bones.Count > 0)
        {
            var bones = document.Add(new KdlNode("bones") { Children = [] });
            foreach (var bone in Bones)
            {
                var b = new KdlNode("bone", KdlValue.FromString(bone.Name)) { InlineChildren = true };
                if (bone.Parent != null) b.SetProp("parent", bone.Parent);
                if (!bone.Deform) b.SetProp("deform", KdlValue.FromBool(false));
                b.AddChild(new KdlNode("head", Number(bone.Head.X), Number(bone.Head.Y), Number(bone.Head.Z)));
                if (bone.Rot != Vector3.Zero) b.AddChild(new KdlNode("rot", Number(bone.Rot.X), Number(bone.Rot.Y), Number(bone.Rot.Z)));
                if (bone.Length != 0) b.AddChild(new KdlNode("length", Number(bone.Length)));
                bones.AddChild(b);
            }
        }
        if (Clips.Count > 0)
        {
            var clips = document.Add(new KdlNode("clips") { Children = [] });
            foreach (var (name, path) in Clips)
                clips.AddChild(new KdlNode("clip", KdlValue.FromString(name), KdlValue.FromString(path)));
        }
        var vertices = document.Add(new KdlNode("vertices") { Children = [] });
        for (var i = 0; i < Vertices.Count; i++)
        {
            var v = Vertices[i];
            var node = new KdlNode("v", Number(v.X), Number(v.Y), Number(v.Z));
            if (i < Names.Count && Names[i].Length > 0) node.SetProp("name", Names[i]);
            if (i < Weights.Count && Weights[i] is { Length: > 0 } weights)
            {
                foreach (var (bone, weight) in weights) node.AddChild(new KdlNode("w", KdlValue.FromString(bone), Number(weight)));
                node.InlineChildren = true;
            }
            vertices.AddChild(node);
        }
        foreach (var group in Groups)
        {
            var faces = document.Add(new KdlNode("faces") { Children = [] });
            if (group.Part != null) faces.SetProp("part", group.Part);
            if (group.Smooth is { } groupSmooth) faces.SetProp("smooth", KdlValue.FromBool(groupSmooth));
            foreach (var face in group.Faces)
            {
                var f = new KdlNode("f");
                foreach (var index in face.Vertices) f.AddArg(index);
                if (face.Gradient.Length > 0) f.SetProp("gradient", face.Gradient);
                if (face.Tone != DefaultTone) f.SetProp("tone", Number(face.Tone));
                if (face.Smooth is { } smooth && smooth != group.Smooth) f.SetProp("smooth", KdlValue.FromBool(smooth));
                if (face.Plane.Length > 0) f.SetProp("plane", face.Plane);
                if (face.CornerTones != null)
                {
                    var tones = new KdlNode("tone");
                    foreach (var tone in face.CornerTones) tones.AddArg(Number(tone));
                    f.AddChild(tones);
                    f.InlineChildren = true;
                }
                faces.AddChild(f);
            }
        }
        if (SharpEdges.Count > 0)
        {
            var edges = document.Add(new KdlNode("edges") { Children = [] });
            foreach (var (a, b) in SharpEdges)
                edges.AddChild(new KdlNode("sharp").AddArg(a).AddArg(b));
        }
        return KdlWriter.Write(document);
    }

    // Is a `faces` node drawn? The importer's rule (MeshFaceGroup.Drawn): all but role=collision and shot.
    public static bool IsDrawn(KdlNode faces) => faces.PropString("role", "render") is not ("collision" or "shot");

    // The preview uses the same parts as MeshFaceGroup.Drawn. Stats and geometry tools
    // keep every group and the original vertex indices.
    public static MeshText Read(string path, bool drawnOnly = false)
    {
        var document = KdlDocument.Parse(File.ReadAllText(path), path);
        var mesh = new MeshText { Palette = document.Node("palette")?.GetString(0) ?? "" };
        if (document.Node("smooth_angle") is { ArgCount: 1 } angle) mesh.SmoothAngle = angle.GetFloat(0);
        mesh.OwnShading = document.Node("shading") is { ArgCount: 1 } shading && shading.GetString(0) == "own";
        if (document.Node("island_normals") is { ArgCount: 1 } islands) mesh.IslandNormals = islands.GetFloat(0);
        if (document.Node("vertices")?.Children is { } vs)
            foreach (var v in vs)
                if (v.Name == "v")
                {
                    mesh.Vertices.Add(new Vector3(v.GetFloat(0), v.GetFloat(1), v.GetFloat(2)));
                    mesh.Names.Add(v.PropString("name", ""));
                }
        var skipped = false;
        foreach (var node in document.NodesNamed("faces"))
        {
            var drawn = IsDrawn(node);
            if (drawnOnly && !drawn)
            {
                skipped = true;
                continue;
            }
            var group = new MeshGroup { Part = node.Prop("part")?.AsString(), Smooth = node.HasProp("smooth") ? node.PropBool("smooth", true) : null, Drawn = drawn };
            foreach (var f in node.Children ?? [])
            {
                if (f.Name != "f") continue;
                var tones = f.Children?.LastOrDefault(t => t.Name == "tone" && t.ArgCount == f.ArgCount);
                group.Faces.Add(new MeshFace
                {
                    Vertices = Enumerable.Range(0, f.ArgCount).Select(f.GetInt).ToArray(),
                    Gradient = f.PropString("gradient", ""),
                    Tone = f.PropFloat("tone", DefaultTone),
                    CornerTones = tones == null ? null : Enumerable.Range(0, f.ArgCount).Select(tones.GetFloat).ToArray(),
                    Smooth = f.HasProp("smooth") ? f.PropBool("smooth", false) : null,
                    Plane = f.PropString("plane", ""),
                    Line = f.Line,
                });
            }
            mesh.Groups.Add(group);
        }
        if (document.Node("edges")?.Children is { } es)
            foreach (var e in es)
                if (e.Name == "sharp") mesh.SharpEdges.Add((e.GetInt(0), e.GetInt(1)));
        if (skipped) mesh.CompactVertices();
        return mesh;
    }

    // Vertices used only by a hidden proxy would still enlarge the preview's bounds.
    private void CompactVertices()
    {
        var remap = new int[Vertices.Count];
        Array.Fill(remap, -1);
        var faces = Groups.SelectMany(g => g.Faces);
        foreach (var face in faces)
            foreach (var i in face.Vertices) remap[i] = 0;
        var kept = 0;
        for (var i = 0; i < remap.Length; i++)
        {
            if (remap[i] < 0) continue;
            remap[i] = kept;
            Names[kept] = Names[i];
            Vertices[kept++] = Vertices[i];
        }
        Vertices.RemoveRange(kept, Vertices.Count - kept);
        Names.RemoveRange(kept, Names.Count - kept);
        foreach (var face in faces)
            for (var i = 0; i < face.Vertices.Length; i++) face.Vertices[i] = remap[face.Vertices[i]];
        SharpEdges = [.. SharpEdges.Where(e => remap[e.A] >= 0 && remap[e.B] >= 0).Select(e => (remap[e.A], remap[e.B]))];
    }

    // Size, bounds and the gradient histogram (triangles and area share per gradient): what the
    // parity check compares between two conversions of one model. `faces` are the faces as
    // written (polygons), `triangles` what they draw as; `polygons` the faces by their corners.
    public System.Text.Json.Nodes.JsonObject Stats()
    {
        var lo = new Vector3(float.MaxValue);
        var hi = new Vector3(float.MinValue);
        foreach (var v in Vertices) { lo = Vector3.Min(lo, v); hi = Vector3.Max(hi, v); }
        var tris = new Dictionary<string, int>();
        var area = new Dictionary<string, double>();
        int faces = 0, triangles = 0, threes = 0, quads = 0, ngons = 0;
        double total = 0;
        foreach (var g in Groups)
            foreach (var f in g.Faces)
            {
                faces++;
                triangles += f.Vertices.Length - 2;
                if (f.Vertices.Length == 3) threes++;
                else if (f.Vertices.Length == 4) quads++;
                else ngons++;
                double a = 0;
                for (var k = 1; k + 1 < f.Vertices.Length; k++)
                    a += Vector3.Cross(Vertices[f.Vertices[k]] - Vertices[f.Vertices[0]], Vertices[f.Vertices[k + 1]] - Vertices[f.Vertices[0]]).Length() * 0.5;
                tris[f.Gradient] = tris.GetValueOrDefault(f.Gradient) + f.Vertices.Length - 2;
                area[f.Gradient] = area.GetValueOrDefault(f.Gradient) + a;
                total += a;
            }
        var histogram = new System.Text.Json.Nodes.JsonObject();
        foreach (var g in area.OrderByDescending(kv => kv.Value).Select(kv => kv.Key))
            histogram[g] = new System.Text.Json.Nodes.JsonObject { ["triangles"] = tris[g], ["share"] = Math.Round(area[g] / Math.Max(total, 1e-12), 4) };
        return new System.Text.Json.Nodes.JsonObject
        {
            ["vertices"] = Vertices.Count, ["faces"] = faces, ["triangles"] = triangles,
            ["polygons"] = new System.Text.Json.Nodes.JsonObject { ["triangles"] = threes, ["quads"] = quads, ["ngons"] = ngons },
            ["sharpEdges"] = SharpEdges.Count,
            ["boundsMin"] = new System.Text.Json.Nodes.JsonArray(Math.Round(lo.X, 4), Math.Round(lo.Y, 4), Math.Round(lo.Z, 4)),
            ["boundsMax"] = new System.Text.Json.Nodes.JsonArray(Math.Round(hi.X, 4), Math.Round(hi.Y, 4), Math.Round(hi.Z, 4)),
            ["area"] = Math.Round(total, 5), ["gradients"] = histogram,
        };
    }
}
