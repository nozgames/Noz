//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The native text mesh (`.mesh`, KDL v2; docs/MeshFormat.md): what the mesh editor edits,
//  close to Blender's mesh model rather than the GPU's. Shared vertex positions, polygon faces
//  (n-gons kept) each with a palette gradient by name and a tone along it (one for the face or
//  one per corner), smooth faces (the default) and flat ones, sharp edges (marked, and every edge
//  sharper than the mesh's smooth angle at import: Blender's Smooth by Angle), named sockets, and
//  optionally a rig: bones,
//  per-vertex weights and the clips (.anim files) it plays (MeshFile.Rig.cs) and its ragdoll
//  (MeshFile.Ragdoll.cs). MeshImporter turns it into the runtime Mesh asset's vertices;
//  RigImporter a rigged one into a SkinnedMesh.
//
//  Parse throws a KdlException (file(line,col)) only when the text is not KDL or a node is
//  missing what it must have; anything an importer can carry on past (a bad vertex index, an
//  unknown node, a tone count that doesn't match the corners) is a Diagnostic and the item is
//  skipped. Write is the canonical form: tools/art/MeshConvert writes the same, so a file read and written again unchanged is the same bytes. Comments are not kept
//  yet (KdlDocument keeps no trivia), so a save drops them.
//

using System.Numerics;
using System.Text;

namespace NoZ.Editor.Graphics3D;

public sealed class MeshFace
{
    public int[] Vertices = [];
    public string Gradient = "";
    public float Tone = MeshFile.DefaultTone;
    public float[]? CornerTones;            // one per corner, or null: every corner has Tone
    public bool? Smooth;                    // null: the face group's (MeshFile.FaceSmooth)
    public string Plane = "";               // the named plane of the surface it belongs to; "": none (MeshPlanes)
    public int Line;
    public int Column;
    // The file the face is written in when it isn't the mesh's own: a kit's faces are its
    // parent's and its items' (MeshFile.Kit.cs). Line and Column are that file's.
    public string? File;

    public float CornerTone(int corner) => CornerTones != null && corner < CornerTones.Length ? CornerTones[corner] : Tone;

    // The same face (its vertex array shared: never changed in place) on a gradient with these
    // corner tones, as the file keeps them: each rounded to 0.001 (MeshFile.RoundTone) and
    // clamped to 0..1; one `tone` for the face when they are all equal, else one per corner.
    public MeshFace WithColour(string gradient, ReadOnlySpan<float> cornerTones)
    {
        var face = new MeshFace { Vertices = Vertices, Gradient = gradient, Smooth = Smooth, Plane = Plane, Line = Line, Column = Column, File = File };
        if (cornerTones.Length != Vertices.Length)
            throw new ArgumentException($"{cornerTones.Length} tones for {Vertices.Length} corners", nameof(cornerTones));
        var rounded = new float[cornerTones.Length];
        var equal = true;
        for (var k = 0; k < rounded.Length; k++)
        {
            rounded[k] = MeshFile.RoundTone(cornerTones[k]);
            equal &= rounded[k] == rounded[0];
        }
        if (equal) face.Tone = rounded.Length > 0 ? rounded[0] : MeshFile.DefaultTone;
        else face.CornerTones = rounded;
        return face;
    }
}

public sealed class MeshFaceGroup
{
    public string? Part;                    // a named part becomes its own primitive
    // The group's `smooth` as written: null (nothing written) is smooth, sharp by the mesh's
    // smooth angle (the default); false is flat; true is smooth up to the marked sharp edges,
    // with no angle unless the mesh sets `smooth_angle` itself (what every file meant before
    // 2026-12-20, when flat was the default: MeshFile.FaceShading).
    public bool? Smooth;
    // A kit's composed group (MeshFile.Kit.cs): the smooth angles of the file it comes from (a
    // body's, an item's), in degrees: SmoothAngle for its faces with no flag, MarkedSmoothAngle
    // for those written smooth=#true; null: the mesh's own (MeshFile.EffectiveSmoothAngle,
    // MarkedSmoothAngle). Never written.
    public float? SmoothAngle;
    public float? MarkedSmoothAngle;
    // A kit's composed group from a file that shades by its own marks (MeshFile.OwnShading). Never written.
    public bool OwnShading;
    // A kit's composed group from a file with `island_normals`: that file's strength. Never written.
    public float? IslandNormals;
    public List<MeshFace> Faces = [];
    public int Line;
    // What the part is for (MeshFile.Parts.cs): drawn, colliding, a shot stand-in; its flags.
    public MeshRole Role;
    public LevelCollisionKind Kind;         // collision and both
    public bool NoShot;                     // drawn, stops no shot
    public bool NoShadow;                   // drawn, casts no sun shadow
    public float Emission;                  // drawn: the vertices' emission strength (0: none)

    public bool Drawn => Role is MeshRole.Render or MeshRole.Both;
    public bool Collides => Role is MeshRole.Collision or MeshRole.Both;

    // The same group (its face list shared: never changed in place).
    public MeshFaceGroup CloneShallow() => (MeshFaceGroup)MemberwiseClone();
}

public sealed class MeshSocket
{
    public string Name = "";
    // The bone it is on (a rigged mesh; null: model space at rest). Position and Rotation are then
    // relative to the bone's rest frame, so the socket follows the bone however it is posed.
    public string? Bone;
    public Vector3 Position;
    public Vector3 Rotation;                // degrees about X, then Y, then Z (Blender's XYZ Euler)
    // The file it is written in when not the mesh's own (a variant's sockets are its parent's).
    public string? File;
    public int Line;
    public int Column;
    // A held prop's socket (MeshFile.Props.cs): the prop's name (never written), and its exact
    // rotation when the bind frame turned it (Rotation is then unused).
    public string? Prop;
    public Quaternion? LocalRotation;

    // Its frame relative to its bone's (or the model's): the rotation, then the position.
    public Matrix4x4 Local => Matrix4x4.CreateFromQuaternion(LocalRotation ?? MeshImporter.SocketRotation(Rotation)) * Matrix4x4.CreateTranslation(Position);

    public MeshSocket Clone() => (MeshSocket)MemberwiseClone();
}

public readonly record struct MeshEdge(int A, int B, int Line, int Column)
{
    // The file it is written in when that is not the mesh's own (a kit's composed edges: its
    // parent's and its items'); null: the mesh's file.
    public string? File { get; init; }
}

public sealed partial class MeshFile
{
    // 2: faces may belong to named planes. 3: vertices may have names. 4: what swings has its numbers (`swing`). Written only by a
    // mesh that has one (WrittenVersion), so every other file stays as it was, and an older editor refuses a file it would lose some of.
    public const int FormatVersion = 4;
    public const string Extension = ".mesh";
    public const float DefaultTone = 0.5f;
    // Blender's Smooth by Angle default: an edge between two smooth faces whose normals are more
    // than this apart is sharp at import, as if marked (docs/MeshFormat.md "Normals").
    public const float DefaultSmoothAngle = 30f;

    public string File = "";
    // `smooth_angle <deg>` as written (null: not written: a variant's parent's, else
    // DefaultSmoothAngle); 180 smooths across every edge that isn't marked.
    public float? SmoothAngle;
    // `shading own`: the surface written in this file shades by its own smooth flags, angle and
    // sharp edges even where the project turns every mesh flat (MeshNormals.ForceFlat). A
    // variant doesn't take it from its parent.
    public bool OwnShading;
    // `island_normals <strength>`, 0 to 1 (null: not written, off): every corner's normal turned that far
    // towards the one normal of its island (MeshNormals.ApplyIslands). A variant doesn't take it from its
    // parent; a kit's own holds for everything it is composed of.
    public float? IslandNormals;
    public string NewLine = "\n";
    public string Palette = "";
    public List<Vector3> Vertices = [];
    public List<int> VertexLines = [];
    // The vertices' names, by index, "" for none; shorter than Vertices when the last have none. A corner of the
    // form that somebody named (MeshCorners): the import and a game know nothing of them.
    public List<string> VertexNames = [];
    public List<MeshFaceGroup> Groups = [];
    public List<MeshEdge> SharpEdges = [];
    public List<MeshSocket> Sockets = [];
    public List<MeshDiagnostic> Diagnostics = [];

    public int FaceCount
    {
        get
        {
            var count = 0;
            foreach (var group in Groups) count += group.Faces.Count;
            return count;
        }
    }

    public IEnumerable<MeshFace> Faces
    {
        get
        {
            foreach (var group in Groups)
                foreach (var face in group.Faces)
                    yield return face;
        }
    }

    // The angle sharp edges are found by at import (degrees) on faces with no smooth flag: the
    // file's own, else a variant's parent's, else DefaultSmoothAngle.
    public float EffectiveSmoothAngle => SmoothAngle ?? ParentMesh?.SmoothAngle ?? DefaultSmoothAngle;

    // The angle on faces written smooth=#true: the file's own `smooth_angle` (else a variant's
    // parent's) when one is written, else none (180: only marked and non-manifold edges are
    // sharp, as such faces always were).
    public float MarkedSmoothAngle => SmoothAngle ?? ParentMesh?.SmoothAngle ?? 180f;

    // A group's faces' angles: a kit's composed group keeps its file's (MeshFaceGroup).
    public float GroupSmoothAngle(MeshFaceGroup group) => group.SmoothAngle ?? EffectiveSmoothAngle;
    public float GroupMarkedSmoothAngle(MeshFaceGroup group) => group.MarkedSmoothAngle ?? MarkedSmoothAngle;

    // Is the face smooth: its own flag, else its group's, else smooth (the default).
    public static bool FaceSmooth(MeshFaceGroup group, MeshFace face) => face.Smooth ?? group.Smooth ?? true;

    // ... and as it is drawn: flat in a project that turns every mesh flat, but for one with `shading own`.
    public bool DrawnSmooth(MeshFaceGroup group, MeshFace face) => !DrawnFlat(group) && FaceSmooth(group, face);
    public bool DrawnFlat(MeshFaceGroup group) => MeshNormals.ForceFlat && !OwnShading && !group.OwnShading;

    // Every face's smooth flag and its smooth angle's limit (MeshNormals.MinDot), in Faces order:
    // what the import's normals take (MeshImporter, the editor's surface). A face with no
    // flag (its own or its group's) takes GroupSmoothAngle, one written smooth=#true
    // GroupMarkedSmoothAngle.
    // With the project's MeshNormals.ForceFlat every face is flat (its angle kept: unread), but
    // those of a mesh with `shading own`.
    public void FaceShading(Span<bool> smooth, Span<float> minDot)
    {
        var f = 0;
        foreach (var group in Groups)
        {
            var flat = DrawnFlat(group);
            var limit = MeshNormals.MinDot(GroupSmoothAngle(group));
            var marked = MeshNormals.MinDot(GroupMarkedSmoothAngle(group));
            foreach (var face in group.Faces)
            {
                var flag = face.Smooth ?? group.Smooth;
                smooth[f] = !flat && (flag ?? true);
                minDot[f] = flag == true ? marked : limit;
                f++;
            }
        }
    }

    // Every face's island strength, in Faces order; null when none has one (the setting is off).
    public float[]? FaceIslands()
    {
        if (!(IslandNormals > 0f) && !(IslandNormals == null && Groups.Exists(g => g.IslandNormals > 0f))) return null;
        var strength = new float[FaceCount];
        var f = 0;
        foreach (var group in Groups)
        {
            strength.AsSpan(f, group.Faces.Count).Fill(IslandNormals ?? group.IslandNormals ?? 0f);
            f += group.Faces.Count;
        }
        return strength;
    }

    // The same mesh with other vertex positions (as many): a new MeshFile sharing everything
    // else (faces, edges, sockets are never changed in place, so sharing them is safe).
    public MeshFile WithVertices(IReadOnlyList<Vector3> positions)
    {
        if (positions.Count != Vertices.Count)
            throw new ArgumentException($"{positions.Count} positions for {Vertices.Count} vertices", nameof(positions));
        var mesh = Copy();
        mesh.Vertices = [.. positions];
        return mesh;
    }

    public string NameOf(int vertex) => (uint)vertex < (uint)VertexNames.Count ? VertexNames[vertex] : "";

    // The same mesh with some vertices' names replaced ("": none).
    public MeshFile WithNames(IReadOnlyDictionary<int, string> changed)
    {
        var names = Enumerable.Range(0, Vertices.Count).Select(NameOf).ToList();
        foreach (var (vertex, name) in changed) names[vertex] = name;
        var mesh = Copy();
        mesh.VertexNames = Trimmed(names);
        return mesh;
    }

    // Without the unnamed at the end, as VertexNames keeps them.
    public static List<string> Trimmed(List<string> names)
    {
        var last = names.FindLastIndex(n => n.Length > 0);
        names.RemoveRange(last + 1, names.Count - last - 1);
        return names;
    }

    // A new MeshFile sharing every list and value of this one (they are never changed in place):
    // what the With... methods change one part of. A variant's parent and overrides come along.
    public MeshFile Copy() => (MeshFile)MemberwiseClone();

    // The same mesh with other faces (as many, in Faces order, each group keeping its count):
    // a new MeshFile sharing the vertices, edges and sockets (never changed in place).
    public MeshFile WithFaces(IReadOnlyList<MeshFace> faces)
    {
        if (faces.Count != FaceCount)
            throw new ArgumentException($"{faces.Count} faces for {FaceCount}", nameof(faces));
        var groups = new List<MeshFaceGroup>(Groups.Count);
        var at = 0;
        foreach (var group in Groups)
        {
            var copy = group.CloneShallow();
            copy.Faces = new List<MeshFace>(group.Faces.Count);
            for (var i = 0; i < group.Faces.Count; i++) copy.Faces.Add(faces[at++]);
            groups.Add(copy);
        }
        var mesh = Copy();
        mesh.Groups = groups;
        return mesh;
    }

    // An edited tone as the file keeps it: to 0.001, in 0..1 ("0.35", not "0.34999998").
    public static float RoundTone(float value) => RoundTone((double)value);

    // For what is worked out in doubles: a cast before it can take it over the border between two steps (0.0025).
    public static float RoundTone(double value)
    {
        if (!double.IsFinite(value)) return DefaultTone;
        return (float)(Math.Round(Math.Clamp(value, 0.0, 1.0) * 1000.0, MidpointRounding.AwayFromZero) / 1000.0);
    }

    // An edited coordinate as the file keeps it: to 0.1 mm (Write's shortest text then reads
    // "0.1236", not "0.12359999").
    public static float RoundPosition(float value) => RoundPosition((double)value);

    // As RoundTone's (0.00015).
    public static float RoundPosition(double value)
    {
        var rounded = (float)(Math.Round(value * 10000.0, MidpointRounding.AwayFromZero) / 10000.0);
        return rounded == 0 ? 0f : rounded;
    }

    public static MeshFile Load(string path) => Parse(System.IO.File.ReadAllText(path), path);

    public static MeshFile Parse(string text, string file)
    {
        var document = KdlDocument.Parse(text, file);
        document.ReadVersion(FormatVersion);
        var mesh = new MeshFile { File = file, NewLine = document.NewLine };
        KdlNode? rigNode = null;
        KdlNode? bonesNode = null;
        KdlNode? itemsNode = null;
        KdlNode? surfaceNode = null;
        foreach (var node in document.Nodes)
        {
            switch (node.Name)
            {
                case "parent":
                    mesh.ReadParent(node);
                    break;
                case "palette":
                    mesh.Palette = node.GetString(0);
                    break;
                case "smooth_angle":
                    mesh.ReadSmoothAngle(node);
                    break;
                case "shading":
                    if (node.ArgCount != 1 || node.GetString(0) != "own") throw node.Error("the shading is `shading own` (its own smooth and sharp marks, whatever the project's flat_normals), or not written");
                    mesh.OwnShading = true;
                    break;
                case "island_normals":
                    if (node.ArgCount != 1 || node.GetFloat(0) is not (>= 0f and <= 1f)) throw node.Error("the island normals' strength is a number from 0 (off) to 1 (one normal an island)");
                    mesh.IslandNormals = node.GetFloat(0);
                    break;
                case "items":
                    itemsNode ??= node;
                    mesh.ReadItems(node);
                    break;
                case "vertices":
                    surfaceNode ??= node;
                    mesh.ReadVertices(node);
                    break;
                case "faces":
                    surfaceNode ??= node;
                    mesh.ReadFaces(node);
                    break;
                case "edges":
                    surfaceNode ??= node;
                    mesh.ReadEdges(node);
                    break;
                case "sockets":
                    rigNode ??= node;
                    mesh.ReadSockets(node);
                    break;
                case "bones":
                    // A variant's are its own, on its parent's (MeshFile.Variant.cs).
                    bonesNode ??= node;
                    mesh.HasBonesNode = true;
                    mesh.ReadBones(node);
                    break;
                case "clips":
                    // A variant's are its own clips, layered on its parent's or standalone
                    // (MeshFile.Variant.cs); a body's are its clips.
                    mesh.ReadClips(node);
                    break;
                case "props":
                    // A variant may hold props of its own (on its parent's bones and sockets).
                    mesh.ReadProps(node);
                    break;
                case "cameras":
                    rigNode ??= node;
                    mesh.ReadCameras(node);
                    break;
                case "ragdoll":
                    mesh.ReadRagdoll(node);
                    break;
                case "swing":
                    // A variant's are its own rows, before its parent's (MeshFile.Swing.cs).
                    mesh.ReadSwing(node);
                    break;
                case "lights":
                    mesh.ReadLights(node);
                    break;
                case "effects":
                    // A variant may carry effects of its own (on its parent's bones and sockets).
                    mesh.ReadEffects(node);
                    break;
                default:
                    mesh.Warn(node, $"unknown node `{node.Name}` is ignored (expected parent, palette, smooth_angle, shading, bones, clips, props, cameras, effects, ragdoll, swing, items, vertices, faces, edges, sockets or lights)");
                    break;
            }
        }
        if (itemsNode != null) mesh.EndKit(itemsNode, surfaceNode);
        if (mesh.Parent != null) mesh.EndVariant(rigNode, bonesNode);
        else if (mesh.Clips.Find(c => c.Hidden) is { } hidden)
            throw new KdlException(file, hidden.Line, hidden.Column, "only variants can hide inherited clips");
        else if (mesh.Clips.Find(c => c.Over != null) is { } layered)
            throw new KdlException(file, layered.Line, layered.Column,
                $"clip `{layered.Name}` has over={layered.Over}, but this mesh has no parent: only a variant's clip sits on its parent's clip (a body's clips are clips of their own)");
        mesh.Validate();
        return mesh;
    }

    private void Warn(KdlNode node, string message) => Diagnostics.Add(new MeshDiagnostic(File, node.Line, node.Column, message));
    private void Warn(int line, int column, string message) => Diagnostics.Add(new MeshDiagnostic(File, line, column, message));

    private void ReadSmoothAngle(KdlNode node)
    {
        if (node.ArgCount != 1) throw node.Error("the smooth angle is `smooth_angle <degrees>`, one number (0 to 180)");
        var angle = node.GetFloat(0);
        if (!float.IsFinite(angle) || angle < 0 || angle > 180) throw node.Error($"the smooth angle is 0 to 180 degrees, not {angle}");
        SmoothAngle = angle;
    }

    private void ReadVertices(KdlNode node)
    {
        foreach (var v in node.Children ?? [])
        {
            if (v.Name != "v")
            {
                Warn(v, $"`{v.Name}` in vertices is ignored (a vertex is `v x y z`)");
                continue;
            }
            if (v.ArgCount != 3) throw v.Error($"a vertex is `v x y z`, this one has {v.ArgCount} value{(v.ArgCount == 1 ? "" : "s")}");
            var position = new Vector3(v.GetFloat(0), v.GetFloat(1), v.GetFloat(2));
            if (!float.IsFinite(position.X) || !float.IsFinite(position.Y) || !float.IsFinite(position.Z))
                throw v.Error("a vertex position must be finite");
            Vertices.Add(position);
            VertexLines.Add(v.Line);
            foreach (var prop in v.Props)
            {
                if (prop.Name != "name")
                {
                    Warn(v, $"vertex property `{prop.Name}` is ignored (expected name)");
                    continue;
                }
                while (VertexNames.Count < Vertices.Count - 1) VertexNames.Add("");
                VertexNames.Add(v.PropString("name", ""));
            }
            if (v.Children != null) ReadWeights(v, Vertices.Count - 1);
        }
    }

    private void ReadFaces(KdlNode node)
    {
        var group = new MeshFaceGroup
        {
            Part = node.Prop("part")?.AsString(),
            Smooth = node.Prop("smooth")?.AsBool(),
            Line = node.Line,
        };
        foreach (var prop in node.Props)
            if (prop.Name is not ("part" or "smooth" or "role" or "kind" or "noshot" or "noshadow" or "emission"))
                Warn(node, $"faces property `{prop.Name}` is ignored (expected part, smooth, role, kind, noshot, noshadow or emission)");
        ReadGroupRole(node, group);
        foreach (var f in node.Children ?? [])
        {
            if (f.Name != "f")
            {
                Warn(f, $"`{f.Name}` in faces is ignored (a face is `f a b c ... gradient=name`)");
                continue;
            }
            if (f.ArgCount < 3) throw f.Error($"a face needs at least 3 vertex indices, this one has {f.ArgCount}");
            var face = new MeshFace { Vertices = new int[f.ArgCount], Line = f.Line, Column = f.Column };
            for (var i = 0; i < f.ArgCount; i++)
                face.Vertices[i] = f.GetInt(i);
            face.Gradient = f.PropString("gradient", "");
            face.Tone = f.PropFloat("tone", DefaultTone);
            face.Smooth = f.Prop("smooth")?.AsBool();
            face.Plane = f.PropString("plane", "");
            foreach (var prop in f.Props)
                if (prop.Name is not ("gradient" or "tone" or "smooth" or "plane"))
                    Warn(f, $"face property `{prop.Name}` is ignored (expected gradient, tone, smooth or plane)");
            foreach (var child in f.Children ?? [])
            {
                if (child.Name != "tone")
                {
                    Warn(child, $"`{child.Name}` in a face is ignored (expected `tone` with one value per corner)");
                    continue;
                }
                if (child.ArgCount != face.Vertices.Length)
                {
                    Warn(child, $"the face has {face.Vertices.Length} corners but `tone` has {child.ArgCount} values; the face uses tone {face.Tone:0.###}");
                    continue;
                }
                face.CornerTones = new float[child.ArgCount];
                for (var i = 0; i < child.ArgCount; i++)
                    face.CornerTones[i] = child.GetFloat(i);
            }
            group.Faces.Add(face);
        }
        Groups.Add(group);
    }

    private void ReadEdges(KdlNode node)
    {
        foreach (var e in node.Children ?? [])
        {
            if (e.Name != "sharp")
            {
                Warn(e, $"`{e.Name}` in edges is ignored (expected `sharp a b`)");
                continue;
            }
            if (e.ArgCount != 2) throw e.Error("a sharp edge is `sharp a b`, two vertex indices");
            SharpEdges.Add(new MeshEdge(e.GetInt(0), e.GetInt(1), e.Line, e.Column));
        }
    }

    private void ReadSockets(KdlNode node)
    {
        foreach (var s in node.Children ?? [])
        {
            if (s.Name != "socket")
            {
                Warn(s, $"`{s.Name}` in sockets is ignored (expected `socket name {{ position x y z }}`)");
                continue;
            }
            var socket = new MeshSocket { Name = s.GetString(0), Bone = s.Prop("bone")?.AsString(), Line = s.Line, Column = s.Column };
            foreach (var prop in s.Props)
                if (prop.Name != "bone")
                    Warn(s, $"socket property `{prop.Name}` is ignored (expected bone)");
            var position = s.Child("position") ?? throw s.Error($"socket `{socket.Name}` needs `position x y z`");
            if (position.ArgCount != 3) throw position.Error("a socket position is `position x y z`");
            socket.Position = new Vector3(position.GetFloat(0), position.GetFloat(1), position.GetFloat(2));
            if (s.Child("rotation") is { } rotation)
            {
                if (rotation.ArgCount != 3) throw rotation.Error("a socket rotation is `rotation x y z` in degrees");
                socket.Rotation = new Vector3(rotation.GetFloat(0), rotation.GetFloat(1), rotation.GetFloat(2));
            }
            Sockets.Add(socket);
        }
    }

    // Problems an import carries on past, found once at load (the importer skips what is reported).
    private void Validate()
    {
        foreach (var face in Faces)
        {
            if (Array.Exists(face.Vertices, v => v < 0 || v >= Vertices.Count))
            {
                Warn(face.Line, face.Column, $"face uses a vertex index outside 0..{Vertices.Count - 1}; the face is skipped");
                continue;
            }
            for (var i = 0; i < face.Vertices.Length; i++)
                for (var j = i + 1; j < face.Vertices.Length; j++)
                    if (face.Vertices[i] == face.Vertices[j])
                        Warn(face.Line, face.Column, $"face uses vertex {face.Vertices[i]} twice; the face is skipped");
        }
        foreach (var edge in SharpEdges)
            if (edge.A < 0 || edge.B < 0 || edge.A >= Vertices.Count || edge.B >= Vertices.Count || edge.A == edge.B)
                Warn(edge.Line, edge.Column, $"sharp edge {edge.A} {edge.B} is not an edge between two vertices");
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (var v = 0; v < VertexNames.Count; v++)
            if (VertexNames[v].Length > 0 && !names.Add(VertexNames[v]))
                Warn(v < VertexLines.Count ? VertexLines[v] : 0, 0, $"two vertices are named `{VertexNames[v]}`; the first is meant by it");
        ValidateSockets();
        ValidateCameras();
        if (Lights.Count > 0 && (Bones.Count > 0 || Parent != null))
            Warn(Lights[0].Line, Lights[0].Column, "lights are a static mesh's (a level piece's); a rigged mesh's are ignored");
        if (Palette.Length == 0 && FaceCount > 0)
            Warn(0, 0, "the mesh names no palette (`palette <name>`); its faces have no colour");
        // A variant's weights and overrides are checked against its parent (Resolve).
        if (Parent == null) ValidateRig();
    }

    // A static mesh's sockets: a name given twice or a bone named (it has none) is said here; a
    // rigged mesh's are its rig's errors (RigImporter.BuildSockets).
    private void ValidateSockets()
    {
        if (Parent != null || Bones.Count > 0) return;
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var socket in Sockets)
        {
            if (!names.Add(socket.Name))
                Warn(socket.Line, socket.Column, $"socket `{socket.Name}` is named twice");
            if (socket.Bone != null)
                Warn(socket.Line, socket.Column, $"socket `{socket.Name}` names bone `{socket.Bone}` but the mesh has no bones; it is in model space");
        }
    }

    public static bool IsFaceUsable(MeshFace face, int vertexCount)
    {
        if (face.Vertices.Length < 3) return false;
        for (var i = 0; i < face.Vertices.Length; i++)
        {
            if ((uint)face.Vertices[i] >= (uint)vertexCount) return false;
            for (var j = i + 1; j < face.Vertices.Length; j++)
                if (face.Vertices[i] == face.Vertices[j]) return false;
        }
        return true;
    }

    // ---- writing ----

    // A kit's faces are its parent's and items': nothing of them is written.
    private int WrittenVersion => OwnSwing is { IsEmpty: false } ? 4 : Items != null ? 1 : VertexNames.Exists(n => n.Length > 0) ? 3 : Faces.Any(f => f.Plane.Length > 0) ? 2 : 1;

    public string Write()
    {
        var document = new KdlDocument { Version = WrittenVersion, NewLine = NewLine };
        // A variant writes what it owns: its parent, palette, own bones, ragdoll overrides, own clips
        // and surface (the parent's bones, clips, sockets and inherited bodies are the parent's); a
        // kit its items in place of a surface (the composed one is its parent's and its items':
        // never written).
        if (Parent != null)
            document.Add(new KdlNode("parent", KdlValue.FromQuotedString(Parent)));
        if (Palette.Length > 0)
            document.Add(new KdlNode("palette", KdlValue.FromString(Palette)));
        if (SmoothAngle is { } angle)
            document.Add(new KdlNode("smooth_angle", Number(angle)));
        if (OwnShading)
            document.Add(new KdlNode("shading", KdlValue.FromString("own")));
        if (IslandNormals is { } strength)
            document.Add(new KdlNode("island_normals", Number(strength)));
        if (Parent == null)
        {
            WriteRig(document);
            WriteProps(document);
            WriteCameras(document);
            // A rigged mesh's effects after its rig, a static mesh's at the end (after its lights).
            if (IsRigged) WriteEffects(document);
        }
        else WriteBones(document, OwnBones);
        WriteRagdoll(document);
        WriteSwing(document);
        if (Items != null)
        {
            WriteItems(document);
            WriteClips(document, OwnClips);
            WriteProps(document);
            WriteEffects(document);
            return KdlWriter.Write(document);
        }
        // A variant's own clips, props and effects: after its ragdoll (and a kit's items), before
        // its surface.
        if (Parent != null)
        {
            WriteClips(document, OwnClips);
            WriteProps(document);
            WriteEffects(document);
        }

        var vertices = document.Add(new KdlNode("vertices") { Children = [] });
        for (var i = 0; i < Vertices.Count; i++)
        {
            var v = Vertices[i];
            var node = new KdlNode("v", Number(v.X), Number(v.Y), Number(v.Z));
            if (NameOf(i) is { Length: > 0 } name) node.SetProp("name", name);
            vertices.AddChild(WriteWeights(node, i));
        }

        foreach (var group in Groups)
        {
            var faces = document.Add(new KdlNode("faces") { Children = [] });
            if (group.Part != null) faces.SetProp("part", group.Part);
            // As read: nothing (smooth by angle), #false (flat) or #true (smooth to the marked
            // edges): three meanings (FaceShading), so a flag is never dropped.
            if (group.Smooth is { } groupSmooth) faces.SetProp("smooth", KdlValue.FromBool(groupSmooth));
            WriteGroupRole(faces, group);
            foreach (var face in group.Faces)
            {
                var f = new KdlNode("f");
                foreach (var index in face.Vertices) f.AddArg(index);
                if (face.Gradient.Length > 0) f.SetProp("gradient", face.Gradient);
                if (face.Tone != DefaultTone) f.SetProp("tone", Number(face.Tone));
                // A face's flag goes when it is its group's as written: in a group with none, any
                // flag is kept (#true and nothing differ: FaceShading).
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
            foreach (var edge in SharpEdges)
                edges.AddChild(new KdlNode("sharp").AddArg(edge.A).AddArg(edge.B));
        }

        if (Parent == null && Sockets.Exists(s => s.Prop == null))
        {
            var sockets = document.Add(new KdlNode("sockets") { Children = [] });
            foreach (var socket in Sockets)
            {
                if (socket.Prop != null) continue;
                var s = new KdlNode("socket", KdlValue.FromString(socket.Name)) { InlineChildren = true };
                if (socket.Bone != null) s.SetProp("bone", socket.Bone);
                s.AddChild(new KdlNode("position", Number(socket.Position.X), Number(socket.Position.Y), Number(socket.Position.Z)));
                if (socket.Rotation != Vector3.Zero)
                    s.AddChild(new KdlNode("rotation", Number(socket.Rotation.X), Number(socket.Rotation.Y), Number(socket.Rotation.Z)));
                sockets.AddChild(s);
            }
        }
        if (Parent == null) WriteLights(document);
        if (Parent == null && !IsRigged) WriteEffects(document);
        return KdlWriter.Write(document);
    }

    // The shortest text that reads back to the same float ("0.1536", "-2", "0"): a value read from
    // the file writes back as it was read; the editor rounds what it computes (0.1 mm, tones 0.001).
    private static KdlValue Number(float value) => KdlValue.FromNumber(value == 0 ? 0f : value);
}
