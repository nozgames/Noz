//
//  What a character holds and carries, as the game draws it: the props a mesh lists (its parent's,
//  then its own: `props { prop <name> "<path>" bone=<b>|socket=<s> [{ position; rotation; scale }] }`,
//  docs/MeshFormat.md "Props"), each placed at the frame the engine gives it
//  (SkinnedMesh.PropMatrix: [scale] x offset x socket x the joint's frame; MeshFile.ResolveProps)
//  and joined to the judged surface as a rigid part weighted wholly to that joint, so posing it,
//  casting rays at it and drawing it are the surface's own. A skinned prop is drawn at its bind
//  pose (its own clips are not played). A prop in the hand made of 3 or more separate pieces, none
//  of them longer than RopeLink of the whole (a chain's links), is one a game hangs as a rope:
//  only its piece at the grip (nearest the prop's origin) is placed.
//  An axe or a staff in pieces has a haft: it is placed whole.
//

using System.Globalization;
using System.Numerics;
using System.Text;
using MeshConvert.Garment;
using MeshConvert.Rig;

namespace MeshConvert.AutoRig;

public sealed class HeldProp
{
    public string Name = "", Path = "", Bone = "";
    public int Joint;
    public Matrix4x4 Local;                 // the prop's model frame on the joint's rest frame
    public int Start, Count;                // its file vertices in the scene
    public bool Hand;                       // on a hand (or a bone below one): held in the fist
    public bool Rope;                       // in the hand and in 3 or more short pieces: the game hangs it as a rope
    public bool Thrown;                     // it leaves the hand from a clip's `release` to its `grab` (`throws` in art.cfg)
    public List<int[]> Faces = [];          // its faces judged and drawn (a rope's: the piece in the fist)
}

public static class Held
{
    public static readonly Vector3 PropTint = new(0.45f, 0.5f, 0.62f);

    // A rope's longest link against its length: a chain 0.19, an axe in three pieces (haft, head,
    // bindings) 0.47, a staff with a head 0.78.
    public const float RopeLink = 0.3f;

    // The prop the game takes out of a kit's hand while it is thrown (`throws` in art.cfg): from a
    // clip's `release` marker to its `grab` (before a `grab` in a clip with no release).
    public static string? ThrownBy(string kit) => Project.Current.Of(kit + ".mesh")?.Throws is { Length: > 0 } prop ? prop : null;

    // The props drawn at a frame of a clip: all but the thrown one while it is out of the hand.
    public static List<HeldProp> Drawn(string path, Rigged rig, string? clip = null, List<(string Name, double Frame)>? markers = null, int frame = 0, int last = -1)
    {
        var props = Of(path, rig);
        var kit = System.IO.Path.GetFileNameWithoutExtension(path);
        if (clip == null || ThrownBy(kit) is not { } thrown) return props;
        if (Away(kit, clip, markers ?? [], frame, last)) props.RemoveAll(p => p.Name == thrown);
        return props;
    }

    // Is a kit's thrown prop out of the hand at this frame of the clip? A release on the clip's
    // last frame is the moment it leaves: still drawn there. `empty_in` in art.cfg: the clips played
    // with it gone all through.
    public static bool Away(string kit, string clip, List<(string Name, double Frame)> markers, int frame, int last) =>
        Project.Current.Of(kit + ".mesh")?.EmptyIn.Contains(clip) == true ||
        !(frame == last && markers.Any(m => m.Name == "release" && m.Frame >= last)) && Away(markers, frame);

    public static bool Away(List<(string Name, double Frame)> markers, int frame)
    {
        double release = -1, grab = -1;
        foreach (var (name, at) in markers)
        {
            if (name == "release") release = at;
            if (name == "grab") grab = at;
        }
        if (release >= 0) return frame >= release && (grab < 0 || frame < grab);
        return grab >= 0 && frame < grab;
    }

    // The props `path` lists, with its parent's first; the sockets from both files.
    public static List<HeldProp> Of(string path, Rigged rig)
    {
        var files = new List<string>();
        for (var at = path; at != null && files.Count < 4;)
        {
            files.Insert(0, at);
            at = Worn.Read(at)?.BodyPath;
        }
        var sockets = new Dictionary<string, (string Bone, Matrix4x4 Local)>(StringComparer.Ordinal);
        var props = new List<HeldProp>();
        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            if (GarmentFiles.Node(text, file, "sockets") is { } socketNode)
                foreach (var s in socketNode.ChildrenNamed("socket"))
                    sockets[s.GetString(0)] = (s.PropString("bone", ""), Frame(s));
            if (GarmentFiles.Node(text, file, "props") is not { } propNode) continue;
            foreach (var p in propNode.ChildrenNamed("prop"))
            {
                var prop = new HeldProp { Name = p.GetString(0), Path = GarmentFiles.Resolve(file, p.GetString(1)) };
                var offset = Frame(p);
                Matrix4x4 bind;
                if (p.PropString("bone", "") is { Length: > 0 } bone) { prop.Bone = bone; bind = Matrix4x4.Identity; }
                else if (sockets.TryGetValue(p.PropString("socket", ""), out var socket)) { prop.Bone = socket.Bone; bind = socket.Local; }
                else continue;
                var scale = p.Child("scale") is { } s && s.Args.Count > 0 ? s.GetFloat(0) : 1;
                prop.Local = (scale != 1 ? Matrix4x4.CreateScale(scale) : Matrix4x4.Identity) * offset * bind;
                prop.Joint = rig.Find(prop.Bone);
                if (prop.Joint < 0 || !File.Exists(prop.Path)) continue;
                prop.Hand = InHand(rig, prop.Joint);
                props.Add(prop);
            }
        }
        return props;
    }

    // A frame's rotation then position (degrees, Blender's XYZ: MeshImporter.SocketRotation).
    private static Matrix4x4 Frame(NoZ.KdlNode node)
    {
        var position = node.Child("position") is { } p && p.Args.Count >= 3 ? new Vector3(p.GetFloat(0), p.GetFloat(1), p.GetFloat(2)) : Vector3.Zero;
        var rotation = node.Child("rotation") is { } r && r.Args.Count >= 3 ? new Vector3(r.GetFloat(0), r.GetFloat(1), r.GetFloat(2)) : Vector3.Zero;
        var d = rotation * (MathF.PI / 180f);
        var q = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, d.Z) * Quaternion.CreateFromAxisAngle(Vector3.UnitY, d.Y) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, d.X);
        return Matrix4x4.CreateFromQuaternion(q) * Matrix4x4.CreateTranslation(position);
    }

    private static bool InHand(Rigged rig, int joint)
    {
        for (var j = joint; j >= 0; j = rig.Bones[j].ParentIndex)
            if (rig.Short[j].EndsWith("Hand", StringComparison.Ordinal)) return true;
        return false;
    }

    // The surface with the props joined: each prop's vertices at their rest place on the
    // holder (the prop frame on the joint's rest frame), weighted wholly to the joint. longest: a prop's face
    // with a longer edge (m) is cut into smaller ones; 0: none is.
    public static Rigged With(Rigged rig, List<HeldProp> props, float longest = 0)
    {
        if (props.Count == 0) return rig;
        static string R(float v) => v.ToString("R", CultureInfo.InvariantCulture);
        var sb = new StringBuilder("version 1\nvertices {\n");
        var weights = rig.File.Weights();
        var count = rig.File.Vertices.Count;
        void Vertex(Vector3 p, IEnumerable<(string Bone, float W)> w)
        {
            sb.Append("    v ").Append(R(p.X)).Append(' ').Append(R(p.Y)).Append(' ').Append(R(p.Z));
            var list = w.ToList();
            if (list.Count > 0) sb.Append(" { ").Append(string.Join("; ", list.Select(x => $"w {RigMath.KdlString(x.Bone)} {R(x.W)}"))).Append(" }");
            sb.Append('\n');
        }
        for (var v = 0; v < count; v++) Vertex(rig.File.Vertices[v], weights[v]);
        var painted = new List<string>[props.Count];        // of each face of a prop: its paint
        foreach (var prop in props)
        {
            var file = RigFile.Read(prop.Path);
            prop.Faces = file.Faces;
            var from = Enumerable.Range(0, file.Faces.Count).ToList();
            if (prop.Hand && Pieces(file) is { Count: >= 3 } pieces && pieces.Max(piece => Extent(file, piece)) < RopeLink * Extent(file, Enumerable.Range(0, file.Faces.Count)))
            {
                prop.Rope = true;
                var grip = pieces.MinBy(piece => piece.SelectMany(f => file.Faces[f]).Min(v => file.Vertices[v].LengthSquared()))!;
                prop.Faces = [.. grip.Select(f => file.Faces[f])];
                from = grip;
            }
            prop.Start = count;
            var toModel = prop.Local * rig.Bones[prop.Joint].Model;
            var points = file.Vertices.Select(p => Vector3.Transform(p, toModel)).ToList();
            if (longest > 0) (prop.Faces, from) = Cut(points, prop.Faces, from, longest);
            painted[props.IndexOf(prop)] = [.. from.Select(f => file.FacePaint(f))];
            prop.Count = points.Count;
            foreach (var p in points) Vertex(p, [(rig.Bones[prop.Joint].Name, 1f)]);
            count += points.Count;
        }
        sb.Append("}\nfaces {\n");
        void Face(int[] face, int start, string paint) => sb.Append("    f ").Append(string.Join(' ', face.Select(c => c + start))).Append(paint).Append('\n');
        for (var f = 0; f < rig.File.Faces.Count; f++) Face(rig.File.Faces[f], 0, rig.File.FacePaint(f));
        for (var k = 0; k < props.Count; k++)
            for (var f = 0; f < props[k].Faces.Count; f++) Face(props[k].Faces[f], props[k].Start, painted[k][f]);
        sb.Append("}\n");
        var skeleton = rig.Parent.Length > 0 ? rig.Parent : rig.Path;
        var scene = Rigged.Load(rig.Path, RigFile.Parse(sb.ToString(), rig.Path), skeleton, rig.Bones);
        scene.Tint = new Vector3[scene.Mesh.P.Length];
        for (var v = count - 1; v >= 0; v--)
        {
            var prop = props.FindLast(p => v >= p.Start);
            scene.Tint[scene.Mesh.Weld[v]] = prop != null ? PropTint : rig.Tint != null && v < rig.File.Vertices.Count ? rig.Tint[rig.Mesh.Weld[v]] : Worn.SkinTint;
        }
        return scene;
    }

    // Faces with an edge longer than that, halved at their longest edge until none is; points gets the new corners. An edge is
    // halved at the same place from both its sides, so what was closed stays closed. from: which face each comes from.
    private static (List<int[]> Faces, List<int> From) Cut(List<Vector3> points, List<int[]> faces, List<int> from, float longest)
    {
        var (made, its) = (new List<int[]>(), new List<int>());
        var middle = new Dictionary<(int, int), int>();
        var open = new Stack<(int A, int B, int C)>();
        float Long(int a, int b) => Vector3.DistanceSquared(points[a], points[b]);
        for (var f = 0; f < faces.Count; f++)
        {
            var face = faces[f];
            if (Enumerable.Range(0, face.Length).All(k => Long(face[k], face[(k + 1) % face.Length]) <= longest * longest)) { made.Add(face); its.Add(from[f]); continue; }
            for (var k = 1; k + 1 < face.Length; k++) open.Push((face[0], face[k], face[k + 1]));
            while (open.TryPop(out var t))
            {
                var (ab, bc, ca) = (Long(t.A, t.B), Long(t.B, t.C), Long(t.C, t.A));
                if (MathF.Max(ab, MathF.Max(bc, ca)) <= longest * longest) { made.Add([t.A, t.B, t.C]); its.Add(from[f]); continue; }
                if (bc >= ab && bc >= ca) t = (t.B, t.C, t.A);
                else if (ca >= ab) t = (t.C, t.A, t.B);
                var edge = t.A < t.B ? (t.A, t.B) : (t.B, t.A);
                if (!middle.TryGetValue(edge, out var m))
                {
                    middle[edge] = m = points.Count;
                    points.Add((points[t.A] + points[t.B]) * 0.5f);
                }
                open.Push((t.A, m, t.C));
                open.Push((m, t.B, t.C));
            }
        }
        return (made, its);
    }

    // The longest side of the box round some faces.
    private static float Extent(RigFile file, IEnumerable<int> faces)
    {
        Vector3 min = new(float.MaxValue), max = new(float.MinValue);
        foreach (var f in faces)
            foreach (var v in file.Faces[f])
            {
                min = Vector3.Min(min, file.Vertices[v]);
                max = Vector3.Max(max, file.Vertices[v]);
            }
        var size = max - min;
        return MathF.Max(size.X, MathF.Max(size.Y, size.Z));
    }

    // A mesh's separate pieces (faces joined over corners at the same place), as face lists.
    private static List<List<int>> Pieces(RigFile file)
    {
        var at = new Dictionary<(int, int, int), int>();
        var root = new int[file.Vertices.Count];
        int Find(int v) { while (root[v] != v) v = root[v] = root[root[v]]; return v; }
        for (var v = 0; v < root.Length; v++)
        {
            var p = file.Vertices[v];
            var key = ((int)MathF.Round(p.X * 1e5f), (int)MathF.Round(p.Y * 1e5f), (int)MathF.Round(p.Z * 1e5f));
            root[v] = at.TryGetValue(key, out var first) ? first : at[key] = v;
        }
        foreach (var face in file.Faces)
            for (var k = 1; k < face.Length; k++)
            {
                int a = Find(face[0]), b = Find(face[k]);
                if (a != b) root[b] = a;
            }
        return [.. Enumerable.Range(0, file.Faces.Count).GroupBy(f => Find(file.Faces[f][0])).Select(g => g.ToList())];
    }
}
