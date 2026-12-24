//
//  A glTF skin and its animations (what a rigged character needs; Glb.cs reads the geometry):
//
//    - the joints: the first skin a scene node uses (a file with several skins: the others'
//      meshes are read unskinned, a note says so), depth first, each joint's parent the nearest
//      ancestor node that is a joint too; names as the nodes have them (a missing or repeated name
//      gets the joint's index);
//    - the bind: each joint's world at bind is inverse(inverseBindMatrix) * A, where A puts the
//      skinned vertices where their joints bind them (A = IBM * world at rest of the root joint:
//      the armature's own transform, a unit scale or an axis turn, as Blender's glTF import
//      "guess original bind pose" takes it). A skinned mesh's own node transform is ignored, as
//      glTF says; a mesh node without a skin under a joint follows that joint fully;
//    - per vertex JOINTS_0/WEIGHTS_0 (and _1), as written (Rig.cs keeps the 4 strongest);
//    - every animation as a clip: its translation, rotation and scale channels (STEP, LINEAR,
//      CUBICSPLINE), sampled on demand into every joint's world (the whole node chain above it,
//      the armature too), from its first key to its last.
//

using System.Numerics;
using System.Text.Json;

namespace MeshConvert;

public sealed class GlbClip
{
    public string Name = "";
    public double Start, End;
    internal readonly List<(int Node, string Path, float[] Times, float[] Values, string Interpolation)> Channels = [];
}

public sealed class GlbSkin
{
    public string[] Names = [];
    public int[] Parents = [];                 // joint index, -1 for a root
    public int[] Nodes = [];                   // the joint's node
    public Matrix4x4[] Bind = [];              // the joint's world at bind (glTF space)
    public Matrix4x4 MeshBind = Matrix4x4.Identity;
    public HashSet<int> SkinnedMeshes = [];
    public Dictionary<int, int> RigidMeshes = [];   // mesh -> the joint above its node
    public List<GlbClip> Clips = [];
    internal int[] FileJoint = [];             // the skin's joints[] index -> joint index
    internal int[] NodeParent = [];
    internal (Vector3 T, Quaternion R, Vector3 S, Matrix4x4? M)[] NodeRest = [];

    private Matrix4x4 Local(int node, Vector3 t, Quaternion r, Vector3 s) =>
        NodeRest[node].M ?? Matrix4x4.CreateScale(s) * Matrix4x4.CreateFromQuaternion(r) * Matrix4x4.CreateTranslation(t);

    // Every joint's world at `time` (seconds) of the clip (null: at rest).
    public void WorldsAt(GlbClip? clip, double time, Span<Matrix4x4> joints)
    {
        var n = NodeRest.Length;
        var t = new Vector3[n];
        var r = new Quaternion[n];
        var s = new Vector3[n];
        for (var i = 0; i < n; i++) (t[i], r[i], s[i], _) = NodeRest[i];
        var animated = new bool[n];
        Span<float> v = stackalloc float[4];
        if (clip != null)
            foreach (var (node, path, times, values, interpolation) in clip.Channels)
            {
                animated[node] = true;
                var width = path == "rotation" ? 4 : 3;
                Sample(times, values, width, interpolation, (float)time, v);
                switch (path)
                {
                    case "translation": t[node] = new Vector3(v[0], v[1], v[2]); break;
                    case "scale": s[node] = new Vector3(v[0], v[1], v[2]); break;
                    default: r[node] = Quaternion.Normalize(new Quaternion(v[0], v[1], v[2], v[3])); break;
                }
            }
        var world = new Matrix4x4?[n];
        Matrix4x4 World(int node)
        {
            if (world[node] is { } w) return w;
            var local = animated[node] || NodeRest[node].M == null ? Matrix4x4.CreateScale(s[node]) * Matrix4x4.CreateFromQuaternion(r[node]) * Matrix4x4.CreateTranslation(t[node]) : NodeRest[node].M!.Value;
            var result = NodeParent[node] >= 0 ? local * World(NodeParent[node]) : local;
            world[node] = result;
            return result;
        }
        for (var j = 0; j < Nodes.Length; j++) joints[j] = World(Nodes[j]);
    }

    private static void Sample(float[] times, float[] values, int width, string interpolation, float time, Span<float> into)
    {
        var cubic = interpolation == "CUBICSPLINE";
        var stride = cubic ? width * 3 : width;
        var at = cubic ? width : 0;            // the value within a key's triplet
        var count = times.Length;
        if (time <= times[0] || count == 1)
        {
            for (var c = 0; c < width; c++) into[c] = values[at + c];
            return;
        }
        if (time >= times[^1])
        {
            for (var c = 0; c < width; c++) into[c] = values[(count - 1) * stride + at + c];
            return;
        }
        var k = Array.BinarySearch(times, time);
        if (k >= 0)
        {
            for (var c = 0; c < width; c++) into[c] = values[k * stride + at + c];
            return;
        }
        k = ~k - 1;
        var dt = times[k + 1] - times[k];
        var u = dt > 0 ? (time - times[k]) / dt : 0;
        if (interpolation == "STEP")
        {
            for (var c = 0; c < width; c++) into[c] = values[k * stride + c];
            return;
        }
        if (cubic)
        {
            float u2 = u * u, u3 = u2 * u;
            float h00 = 2 * u3 - 3 * u2 + 1, h10 = u3 - 2 * u2 + u, h01 = -2 * u3 + 3 * u2, h11 = u3 - u2;
            for (var c = 0; c < width; c++)
                into[c] = h00 * values[k * stride + width + c] + h10 * dt * values[k * stride + 2 * width + c]
                          + h01 * values[(k + 1) * stride + width + c] + h11 * dt * values[(k + 1) * stride + c];
            return;
        }
        if (width == 4)
        {
            var a = new Quaternion(values[k * 4], values[k * 4 + 1], values[k * 4 + 2], values[k * 4 + 3]);
            var b = new Quaternion(values[k * 4 + 4], values[k * 4 + 5], values[k * 4 + 6], values[k * 4 + 7]);
            var q = Quaternion.Slerp(a, b, u);
            (into[0], into[1], into[2], into[3]) = (q.X, q.Y, q.Z, q.W);
            return;
        }
        for (var c = 0; c < width; c++) into[c] = values[k * stride + c] + (values[(k + 1) * stride + c] - values[k * stride + c]) * u;
    }
}

public static partial class Glb
{
    // A clip file's skeleton (a skeleton-only GLB, as Mesh2Motion's clip downloads
    // are): its skin's joints when it has a skin, else every node without a mesh, at rest.
    public static GlbSkin LoadSkeleton(string path)
    {
        var (document, glbBuffer) = ReadDocument(path);
        using var _ = document;
        var root = document.RootElement;
        ValidateAsset(root);
        var buffers = LoadBuffers(root, Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".", glbBuffer);
        return ReadSkin(root, buffers, [], skeleton: true) ?? throw new InvalidDataException($"{path}: no nodes");
    }

    private static GlbSkin? ReadSkin(JsonElement root, BufferSet buffers, List<string> notes, bool skeleton = false)
    {
        var hasSkins = root.TryGetProperty("skins", out var skins) && skins.ValueKind == JsonValueKind.Array && skins.GetArrayLength() > 0;
        if (!hasSkins && !skeleton) return null;
        if (!root.TryGetProperty("nodes", out var nodes) || nodes.ValueKind != JsonValueKind.Array) return null;
        var count = nodes.GetArrayLength();
        var parent = new int[count];
        Array.Fill(parent, -1);
        for (var i = 0; i < count; i++)
            if (nodes[i].TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
                foreach (var c in children.EnumerateArray())
                    if ((uint)c.GetInt32() < (uint)count) parent[c.GetInt32()] = i;

        // The skin the first skinned mesh node uses.
        var skinIndex = -1;
        for (var i = 0; i < count && skinIndex < 0; i++)
            if (nodes[i].TryGetProperty("mesh", out _) && nodes[i].TryGetProperty("skin", out var sk)) skinIndex = sk.GetInt32();
        if (skinIndex < 0 && skeleton && hasSkins) skinIndex = 0;
        if (skinIndex < 0 && !skeleton) return null;
        JsonElement skin = default;
        int[] fileJoints;
        if (skinIndex >= 0)
        {
            skin = GetArrayElement(root, "skins", skinIndex);
            fileJoints = skin.GetProperty("joints").EnumerateArray().Select(j => j.GetInt32()).ToArray();
        }
        else fileJoints = Enumerable.Range(0, count).Where(i => !nodes[i].TryGetProperty("mesh", out _)).ToArray();
        if (fileJoints.Length == 0) return null;
        var isJoint = fileJoints.ToHashSet();

        var rest = new (Vector3 T, Quaternion R, Vector3 S, Matrix4x4? M)[count];
        for (var i = 0; i < count; i++)
        {
            var node = nodes[i];
            if (node.TryGetProperty("matrix", out var m) && m.ValueKind == JsonValueKind.Array)
            {
                var matrix = GetLocalTransform(node);
                Matrix4x4.Decompose(matrix, out var ds, out var dr, out var dt);
                rest[i] = (dt, dr, ds, matrix);
            }
            else
            {
                var r = Quaternion.Identity;
                if (node.TryGetProperty("rotation", out var q) && q.ValueKind == JsonValueKind.Array && q.GetArrayLength() == 4)
                    r = new Quaternion(q[0].GetSingle(), q[1].GetSingle(), q[2].GetSingle(), q[3].GetSingle());
                rest[i] = (ReadVector3(node, "translation", Vector3.Zero), r, ReadVector3(node, "scale", Vector3.One), null);
            }
        }

        // Joints parents first: by depth among joints, then the skin's order.
        int JointParentNode(int node)
        {
            for (var p = parent[node]; p >= 0; p = parent[p])
                if (isJoint.Contains(p)) return p;
            return -1;
        }
        // Depth first (a parent, then each child's subtree, in the skin's order), as Blender lists
        // an armature's bones.
        var orderList = new List<int>();
        void Visit(int i)
        {
            orderList.Add(i);
            for (var c = 0; c < fileJoints.Length; c++)
                if (JointParentNode(fileJoints[c]) == fileJoints[i]) Visit(c);
        }
        for (var i = 0; i < fileJoints.Length; i++)
            if (JointParentNode(fileJoints[i]) < 0) Visit(i);
        var order = orderList.ToArray();
        var result = new GlbSkin { NodeParent = parent, NodeRest = rest, FileJoint = new int[fileJoints.Length] };
        result.Nodes = order.Select(i => fileJoints[i]).ToArray();
        for (var j = 0; j < order.Length; j++) result.FileJoint[order[j]] = j;
        var jointOfNode = new Dictionary<int, int>();
        for (var j = 0; j < result.Nodes.Length; j++) jointOfNode[result.Nodes[j]] = j;
        result.Parents = result.Nodes.Select(n => JointParentNode(n) is var p && p >= 0 ? jointOfNode[p] : -1).ToArray();
        var names = new HashSet<string>(StringComparer.Ordinal);
        result.Names = new string[result.Nodes.Length];
        for (var j = 0; j < result.Nodes.Length; j++)
        {
            var name = GetString(nodes[result.Nodes[j]], "name", "");
            if (name.Length == 0 || !names.Add(name))
            {
                name = $"joint_{j}";
                names.Add(name);
            }
            result.Names[j] = name;
        }

        // Inverse binds (identity when the skin has none, as glTF says).
        var ibm = new Matrix4x4[fileJoints.Length];
        Array.Fill(ibm, Matrix4x4.Identity);
        if (skinIndex >= 0 && skin.TryGetProperty("inverseBindMatrices", out var ibmIndex))
        {
            var accessor = CreateAccessor(root, buffers, ibmIndex.GetInt32());
            if (accessor.Components != 16 || accessor.Count < fileJoints.Length) throw new InvalidDataException("glTF inverseBindMatrices must be one MAT4 a joint.");
            for (var i = 0; i < fileJoints.Length; i++)
            {
                var f = new float[16];
                for (var k = 0; k < 16; k++) f[k] = accessor.Read(i, k);
                ibm[i] = new Matrix4x4(f[0], f[1], f[2], f[3], f[4], f[5], f[6], f[7], f[8], f[9], f[10], f[11], f[12], f[13], f[14], f[15]);
            }
        }
        var restWorld = new Matrix4x4[result.Nodes.Length];
        result.WorldsAt(null, 0, restWorld);
        if (skinIndex < 0)
            // A bare skeleton: the joints bind where they rest.
            for (var j = 0; j < result.Nodes.Length; j++)
                Matrix4x4.Invert(restWorld[j], out ibm[order[j]]);
        var rootFile = order[0];
        result.MeshBind = ibm[rootFile] * restWorld[0];
        result.Bind = new Matrix4x4[result.Nodes.Length];
        var offRest = 0;
        for (var j = 0; j < result.Nodes.Length; j++)
        {
            Matrix4x4.Invert(ibm[order[j]], out var bind);
            result.Bind[j] = bind * result.MeshBind;
            if (MaxDifference(result.Bind[j], restWorld[j]) > 1e-3f) offRest++;
        }
        if (offRest > 0) notes.Add($"{offRest} of {result.Nodes.Length} joints rest away from their bind; the bind pose is taken from the inverse bind matrices");

        // Meshes: skinned by this skin, or rigid under a joint.
        var otherSkins = 0;
        for (var i = 0; i < count; i++)
        {
            if (!nodes[i].TryGetProperty("mesh", out var meshElement)) continue;
            var mesh = meshElement.GetInt32();
            if (nodes[i].TryGetProperty("skin", out var s))
            {
                if (s.GetInt32() == skinIndex) result.SkinnedMeshes.Add(mesh);
                else otherSkins++;
                continue;
            }
            var above = isJoint.Contains(i) ? i : JointParentNode(i);
            if (above >= 0) result.RigidMeshes.TryAdd(mesh, jointOfNode[above]);
        }
        if (otherSkins > 0) notes.Add($"{otherSkins} mesh node(s) use another skin than skin {skinIndex}; read without weights");

        // Animations.
        if (root.TryGetProperty("animations", out var animations) && animations.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var animation in animations.EnumerateArray())
            {
                var clip = new GlbClip { Name = GetString(animation, "name", $"clip_{index}"), Start = double.MaxValue, End = double.MinValue };
                index++;
                var samplers = animation.GetProperty("samplers");
                foreach (var channel in animation.GetProperty("channels").EnumerateArray())
                {
                    var target = channel.GetProperty("target");
                    var path = GetString(target, "path", "");
                    if (path is not ("translation" or "rotation" or "scale") || !target.TryGetProperty("node", out var nodeElement)) continue;
                    var sampler = samplers[GetRequiredInt32(channel, "sampler")];
                    var input = CreateAccessor(root, buffers, GetRequiredInt32(sampler, "input"));
                    var output = CreateAccessor(root, buffers, GetRequiredInt32(sampler, "output"));
                    var times = new float[input.Count];
                    for (var k = 0; k < times.Length; k++) times[k] = input.Read(k, 0);
                    var width = path == "rotation" ? 4 : 3;
                    var values = new float[output.Count * width];
                    for (var k = 0; k < output.Count; k++)
                        for (var c = 0; c < width; c++) values[k * width + c] = output.Read(k, c);
                    if (times.Length == 0) continue;
                    clip.Channels.Add((nodeElement.GetInt32(), path, times, values, GetString(sampler, "interpolation", "LINEAR")));
                    clip.Start = Math.Min(clip.Start, times[0]);
                    clip.End = Math.Max(clip.End, times[^1]);
                }
                if (clip.Channels.Count > 0) result.Clips.Add(clip);
            }
        }
        return result;
    }

    private static float MaxDifference(Matrix4x4 a, Matrix4x4 b)
    {
        var d = a - b;
        return new[] { d.M11, d.M12, d.M13, d.M21, d.M22, d.M23, d.M31, d.M32, d.M33, d.M41, d.M42, d.M43 }.Max(MathF.Abs);
    }

    // The primitive's vertices' weights (just read by ReadPrimitive, from `before` on).
    private static void AddWeights(JsonElement root, BufferSet buffers, JsonElement primitive, GlbModel model, int before, bool skinned, int rigid)
    {
        var added = model.Positions.Count - before;
        if (added <= 0) return;
        var attributes = primitive.GetProperty("attributes");
        var sets = new List<(Accessor Joints, Accessor Weights)>();
        if (skinned)
            for (var set = 0; attributes.TryGetProperty($"JOINTS_{set}", out var je) && attributes.TryGetProperty($"WEIGHTS_{set}", out var we); set++)
                sets.Add((CreateAccessor(root, buffers, je.GetInt32()), CreateAccessor(root, buffers, we.GetInt32())));
        var fileJoint = model.Skin!.FileJoint;
        for (var v = 0; v < added; v++)
        {
            if (!skinned || sets.Count == 0)
            {
                model.Weights.Add(rigid >= 0 ? [(rigid, 1f)] : null);
                continue;
            }
            var list = new List<(int Joint, float Weight)>();
            foreach (var (joints, weights) in sets)
                for (var c = 0; c < joints.Components; c++)
                {
                    var w = weights.Read(v, c);
                    if (!(w > 0)) continue;
                    var file = (int)joints.Read(v, c);
                    if ((uint)file >= (uint)fileJoint.Length) throw new InvalidDataException($"glTF JOINTS value {file} is out of the skin's {fileJoint.Length} joints.");
                    var j = fileJoint[file];
                    var at = list.FindIndex(x => x.Joint == j);
                    if (at >= 0) list[at] = (j, list[at].Weight + w);
                    else list.Add((j, w));
                }
            model.Weights.Add(list.Count > 0 ? [.. list] : null);
        }
    }
}
