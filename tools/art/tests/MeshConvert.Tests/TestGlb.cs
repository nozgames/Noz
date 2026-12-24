//
//  GLB files made in the tests: boxes painted from a two-colour texture (left half wood, right
//  half iron), optionally skinned to a joint hierarchy with animations, written as a generator or
//  an exporter would (vertices split per side, a node tree, inverse bind matrices).
//

using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace MeshConvert.Tests;

public sealed class TestGlb
{
    public sealed class Joint
    {
        public string Name = "";
        public int Parent = -1;                 // index into Joints
        public Vector3 Translation;
        public Quaternion Rotation = Quaternion.Identity;
        public Vector3 Scale = Vector3.One;
    }

    public sealed class Channel
    {
        public int Joint;
        public string Path = "rotation";        // translation | rotation | scale
        public float[] Times = [];
        public float[] Values = [];             // 3 or 4 per key
    }

    public readonly List<Vector3> Positions = [];
    public readonly List<Vector2> Uvs = [];
    public readonly List<uint> Indices = [];
    public readonly List<Joint> Joints = [];
    public readonly List<(int A, int B, int C, int D)> VertexJoints = [];
    public readonly List<Vector4> VertexWeights = [];
    public readonly List<(string Name, List<Channel> Channels)> Animations = [];
    // An armature node above the joints (a scale or a turn, as an FBX-made glTF has).
    public Matrix4x4? Armature;

    // Sides: +Y top, +Z front, +X right painted wood; -Y, -Z, -X iron (or all wood / all iron).
    private static readonly (Vector3 Normal, Vector3 U, Vector3 V, bool Wood)[] Sides =
    [
        (Vector3.UnitY, Vector3.UnitX, -Vector3.UnitZ, true),
        (Vector3.UnitZ, Vector3.UnitX, Vector3.UnitY, true),
        (Vector3.UnitX, -Vector3.UnitZ, Vector3.UnitY, true),
        (-Vector3.UnitY, Vector3.UnitX, Vector3.UnitZ, false),
        (-Vector3.UnitZ, -Vector3.UnitX, Vector3.UnitY, false),
        (-Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY, false),
    ];

    // A box (4 vertices a side, 12 triangles wound outward); paint: null = half wood half iron,
    // true = wood, false = iron. joint: every vertex fully on it (when skinned).
    public TestGlb AddBox(Vector3 centre, Vector3 half, bool? paint = null, int joint = -1, int joint2 = -1, float split = 0)
    {
        foreach (var (n, u, v, sideWood) in Sides)
        {
            var b = (uint)Positions.Count;
            var wood = paint ?? sideWood;
            foreach (var (su, sv) in new[] { (-1f, -1f), (1f, -1f), (1f, 1f), (-1f, 1f) })
            {
                var p = centre + (n + u * su + v * sv) * half;
                Positions.Add(p);
                Uvs.Add(new Vector2(wood ? 0.1f + 0.15f * (su + 1) : 0.6f + 0.15f * (su + 1), 0.2f + 0.3f * (sv + 1)));
                if (joint >= 0)
                {
                    // joint2: vertices above `split` (Y) blend 50/50 with it.
                    if (joint2 >= 0 && p.Y > split)
                    {
                        VertexJoints.Add((joint, joint2, 0, 0));
                        VertexWeights.Add(new Vector4(0.5f, 0.5f, 0, 0));
                    }
                    else
                    {
                        VertexJoints.Add((joint, 0, 0, 0));
                        VertexWeights.Add(new Vector4(1, 0, 0, 0));
                    }
                }
            }
            Indices.AddRange([b, b + 1, b + 2, b, b + 2, b + 3]);
        }
        return this;
    }

    public Matrix4x4 JointWorld(int j)
    {
        var joint = Joints[j];
        var local = Matrix4x4.CreateScale(joint.Scale) * Matrix4x4.CreateFromQuaternion(joint.Rotation) * Matrix4x4.CreateTranslation(joint.Translation);
        return local * (joint.Parent >= 0 ? JointWorld(joint.Parent) : Armature ?? Matrix4x4.Identity);
    }

    public byte[] Build()
    {
        using var image = new Image<Rgba32>(8, 8);
        for (var y = 0; y < 8; y++)
            for (var x = 0; x < 8; x++)
                image[x, y] = x < 4 ? new Rgba32(0x5e, 0x37, 0x17) : new Rgba32(0x44, 0x41, 0x3e);
        using var png = new MemoryStream();
        image.SaveAsPng(png);

        var bin = new MemoryStream();
        var w = new BinaryWriter(bin);
        var views = new JsonArray();
        var accessors = new JsonArray();
        int View(Action write)
        {
            while (bin.Length % 4 != 0) w.Write((byte)0);
            var start = (int)bin.Length;
            write();
            views.Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = start, ["byteLength"] = (int)bin.Length - start });
            return views.Count - 1;
        }
        int Accessor(int view, int componentType, int count, string type, JsonArray? min = null, JsonArray? max = null)
        {
            var a = new JsonObject { ["bufferView"] = view, ["componentType"] = componentType, ["count"] = count, ["type"] = type };
            if (min != null) { a["min"] = min; a["max"] = max; }
            accessors.Add(a);
            return accessors.Count - 1;
        }

        var withMesh = Positions.Count > 0;      // none: a skeleton-only clip file
        var lo = withMesh ? Positions.Aggregate(Vector3.Min) : Vector3.Zero;
        var hi = withMesh ? Positions.Aggregate(Vector3.Max) : Vector3.Zero;
        var position = Accessor(View(() => { foreach (var p in Positions) { w.Write(p.X); w.Write(p.Y); w.Write(p.Z); } }), 5126, Positions.Count, "VEC3",
            new JsonArray(lo.X, lo.Y, lo.Z), new JsonArray(hi.X, hi.Y, hi.Z));
        var uv = Accessor(View(() => { foreach (var t in Uvs) { w.Write(t.X); w.Write(t.Y); } }), 5126, Uvs.Count, "VEC2");
        var index = Accessor(View(() => { foreach (var i in Indices) w.Write(i); }), 5125, Indices.Count, "SCALAR");
        var imageView = View(() => w.Write(png.ToArray()));

        var attributes = new JsonObject { ["POSITION"] = position, ["TEXCOORD_0"] = uv };
        var skinned = Joints.Count > 0;
        if (skinned)
        {
            attributes["JOINTS_0"] = Accessor(View(() =>
            {
                foreach (var (a, b, c, d) in VertexJoints) { w.Write((ushort)a); w.Write((ushort)b); w.Write((ushort)c); w.Write((ushort)d); }
            }), 5123, VertexJoints.Count, "VEC4");
            attributes["WEIGHTS_0"] = Accessor(View(() =>
            {
                foreach (var v in VertexWeights) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); w.Write(v.W); }
            }), 5126, VertexWeights.Count, "VEC4");
        }

        // Nodes: 0 the mesh, then (skinned) the armature node, then the joints.
        var nodes = new JsonArray();
        var meshNode = withMesh ? new JsonObject { ["name"] = "body", ["mesh"] = 0 } : new JsonObject { ["name"] = "body" };
        nodes.Add(meshNode);
        var sceneNodes = new JsonArray(0);
        var skins = new JsonArray();
        var jointBase = 2;
        if (skinned)
        {
            if (withMesh) meshNode["skin"] = 0;
            var armature = new JsonObject { ["name"] = "Armature", ["children"] = new JsonArray(Joints.Select((j, i) => (j, i)).Where(x => x.j.Parent < 0).Select(x => (JsonNode?)(jointBase + x.i)).ToArray()) };
            if (Armature is { } m) armature["matrix"] = new JsonArray(m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44);
            nodes.Add(armature);
            sceneNodes.Add(1);
            for (var j = 0; j < Joints.Count; j++)
            {
                var joint = Joints[j];
                var node = new JsonObject
                {
                    ["name"] = joint.Name,
                    ["translation"] = new JsonArray(joint.Translation.X, joint.Translation.Y, joint.Translation.Z),
                    ["rotation"] = new JsonArray(joint.Rotation.X, joint.Rotation.Y, joint.Rotation.Z, joint.Rotation.W),
                };
                if (joint.Scale != Vector3.One) node["scale"] = new JsonArray(joint.Scale.X, joint.Scale.Y, joint.Scale.Z);
                var children = Joints.Select((c, i) => (c, i)).Where(x => x.c.Parent == j).Select(x => (JsonNode?)(jointBase + x.i)).ToArray();
                if (children.Length > 0) node["children"] = new JsonArray(children);
                nodes.Add(node);
            }
            var ibm = Accessor(View(() =>
            {
                for (var j = 0; j < Joints.Count; j++)
                {
                    Matrix4x4.Invert(JointWorld(j), out var inv);
                    foreach (var f in new[] { inv.M11, inv.M12, inv.M13, inv.M14, inv.M21, inv.M22, inv.M23, inv.M24, inv.M31, inv.M32, inv.M33, inv.M34, inv.M41, inv.M42, inv.M43, inv.M44 })
                        w.Write(f);
                }
            }), 5126, Joints.Count, "MAT4");
            skins.Add(new JsonObject
            {
                ["inverseBindMatrices"] = ibm,
                ["joints"] = new JsonArray(Enumerable.Range(0, Joints.Count).Select(j => (JsonNode?)(jointBase + j)).ToArray()),
            });
        }

        var animations = new JsonArray();
        foreach (var (name, channels) in Animations)
        {
            var samplers = new JsonArray();
            var list = new JsonArray();
            foreach (var c in channels)
            {
                var input = Accessor(View(() => { foreach (var t in c.Times) w.Write(t); }), 5126, c.Times.Length, "SCALAR",
                    new JsonArray(c.Times.Min()), new JsonArray(c.Times.Max()));
                var width = c.Path == "rotation" ? 4 : 3;
                var output = Accessor(View(() => { foreach (var v in c.Values) w.Write(v); }), 5126, c.Values.Length / width, width == 4 ? "VEC4" : "VEC3");
                samplers.Add(new JsonObject { ["input"] = input, ["output"] = output, ["interpolation"] = "LINEAR" });
                list.Add(new JsonObject { ["sampler"] = samplers.Count - 1, ["target"] = new JsonObject { ["node"] = jointBase + c.Joint, ["path"] = c.Path } });
            }
            animations.Add(new JsonObject { ["name"] = name, ["samplers"] = samplers, ["channels"] = list });
        }
        while (bin.Length % 4 != 0) w.Write((byte)0);

        var json = new JsonObject
        {
            ["asset"] = new JsonObject { ["version"] = "2.0" },
            ["scene"] = 0,
            ["scenes"] = new JsonArray(new JsonObject { ["nodes"] = sceneNodes }),
            ["nodes"] = nodes,
            ["meshes"] = new JsonArray(new JsonObject
            {
                ["primitives"] = new JsonArray(new JsonObject { ["attributes"] = attributes, ["indices"] = index, ["material"] = 0, ["mode"] = 4 }),
            }),
            ["materials"] = new JsonArray(new JsonObject
            {
                ["name"] = "material_0",
                ["pbrMetallicRoughness"] = new JsonObject { ["baseColorTexture"] = new JsonObject { ["index"] = 0 } },
            }),
            ["textures"] = new JsonArray(new JsonObject { ["source"] = 0 }),
            ["images"] = new JsonArray(new JsonObject { ["bufferView"] = imageView, ["mimeType"] = "image/png" }),
            ["buffers"] = new JsonArray(new JsonObject { ["byteLength"] = bin.Length }),
            ["bufferViews"] = views,
            ["accessors"] = accessors,
        };
        if (!withMesh)
            foreach (var key in new[] { "meshes", "materials", "textures", "images" }) json.Remove(key);
        if (skinned) json["skins"] = skins;
        if (animations.Count > 0) json["animations"] = animations;
        var jsonBytes = Encoding.UTF8.GetBytes(json.ToJsonString()).ToList();
        while (jsonBytes.Count % 4 != 0) jsonBytes.Add((byte)' ');

        var glb = new MemoryStream();
        var g = new BinaryWriter(glb);
        g.Write(0x46546C67u);
        g.Write(2u);
        g.Write((uint)(12 + 8 + jsonBytes.Count + 8 + bin.Length));
        g.Write((uint)jsonBytes.Count);
        g.Write(0x4E4F534Au);
        g.Write(jsonBytes.ToArray());
        g.Write((uint)bin.Length);
        g.Write(0x004E4942u);
        g.Write(bin.ToArray());
        return glb.ToArray();
    }

    public string Save(string name)
    {
        var path = TestPaths.Scratch(name);
        File.WriteAllBytes(path, Build());
        return path;
    }
}
