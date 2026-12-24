//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Props (docs/MeshFormat.md, "Props"): other `.mesh` files a rigged mesh holds, each bound
//  to one of its bones or sockets.
//
//      props {
//          prop rifle "../weapon/rifle/rifle.mesh" bone=weapon
//          prop scope "scope.mesh" socket=rifle/optic { position 0 0.01 0; rotation 0 0 90 }
//          prop staff "../prop/shaman_staff.mesh" bone=RightHand clip=bob
//      }
//
//  clip=<name> names one of the prop's own clips (a skinned prop's) that runs on the prop's own
//  clock while it is held (RigImporter.BakePropClips bakes it onto the holder's skeleton as
//  `<prop>/<clip>`; SkinnedMesh.SamplePropClip plays it); left out: none.
//
//  A prop is drawn from its own asset (its geometry is never merged into the holder's). What the
//  holder takes from it is its skeleton: every bone of the prop becomes a non-deform bone of the
//  holder named `<prop>/<bone>` under the bind bone (the socket's bone for socket=), so the
//  holder's clips key them (`rifle/mag`) and a game reads them; and its sockets, named
//  `<prop>/<socket>`. Props nest: a prop's own props come along under its name (the rifle's
//  `magazine` prop on its `mag` bone is the holder's `rifle/magazine`, its bones
//  `rifle/magazine/<bone>`).
//
//  Rest frames: the prop's model space is placed on the bind frame (the bind bone's rest frame,
//  or the socket's frame on its bone), after its optional placement offset (`position`,
//  `rotation`: the socket notation, in the bind frame; omitted when identity): a prop bone's
//  holder rest frame is its own model-space rest frame times offset times the bind frame. A bind on a socket on no bone puts the prop in the holder's model
//  space at the socket. A prop's own [mesh] import options (yaw, height, origin) don't apply.
//
//  Parse keeps what the file says (Props). Resolve (ResolveProps) reads the prop files (or takes
//  them from `reuse`: an editor resolving again after an edit of the holder) and gives
//  the complete holder: its Bones and Sockets with the props' appended (marked with Prop, never
//  written), PropBindings (every prop, nested ones too, with its rig and joint names) and
//  PropFiles (every file read: the holder's source dependencies). Errors (InvalidDataException,
//  file(line,col) at the prop node; one inside a prop file quotes that file's position too):
//  a prop file missing or not reading, a cycle, an unknown bone or socket, a name clash, more than
//  SkinnedMesh.MaxJoints joints in all, props in a mesh without bones, a clip= the prop doesn't
//  have, a clip= on a static prop.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed class MeshProp
{
    public string Name = "";
    public string Path = "";                // relative to the .mesh
    public string? Bone;                    // bound to this bone of the holder, or
    public string? Socket;                  // to this socket
    public string? Clip;                    // its own clip that runs while it is held (null: none)
    // Its placement on the bind frame (the socket notation: rotation, then position, in the
    // bind's frame); zero: on the bind exactly.
    public Vector3 Position;
    public Vector3 Rotation;                // degrees about X, then Y, then Z (Blender's XYZ Euler)
    // Its uniform size on the bind (`scale s`; 1: as its file has it), about its own origin.
    public float Scale = 1f;
    public int Line;
    public int Column;

    public bool HasOffset => Position != Vector3.Zero || Rotation != Vector3.Zero;
    public bool HasScale => Scale != 1f;

    // The offset as a frame relative to the bind's: the rotation, then the position.
    public Matrix4x4 Offset => HasOffset
        ? Matrix4x4.CreateFromQuaternion(MeshImporter.SocketRotation(Rotation)) * Matrix4x4.CreateTranslation(Position)
        : Matrix4x4.Identity;

    public MeshProp Clone() => (MeshProp)MemberwiseClone();
}

// A prop file already read (an editor resolving its holder again): its mesh, resolved, and its rig.
public readonly record struct MeshPropSource(MeshFile Mesh, Rig? Rig);

// A prop as the holder resolved it (nested props too, by their full names).
public sealed class MeshPropBinding
{
    public required string Name { get; init; }          // `rifle`, `rifle/magazine`
    public required string File { get; init; }          // the prop's .mesh, absolute
    public required string Asset { get; init; }         // its asset's name (the file's name)
    public required MeshFile Mesh { get; init; }      // resolved (its own props in it)
    public required Rig? Rig { get; init; }       // its rig (null: a static mesh)
    public string? Bone { get; init; }                  // the holder bone it is bound to (null: model space)
    public string? Socket { get; init; }                // the holder socket it was bound by
    public string? Clip { get; init; }                  // its own clip running while held (null: none)
    public Matrix4x4 Local { get; init; }               // its model frame relative to Bone's rest frame (its offset and scale in)
    public float Scale { get; init; } = 1f;             // its size in the holder: its own scale times its holder prop's
    public int Parent { get; init; } = -1;              // the prop it is nested in (index), -1: the holder's own
    public required string[] JointNames { get; init; }  // per joint of Rig: the holder bone driving it
    public required string DeclaredIn { get; init; }    // the file whose `prop` node made it
    public int Line { get; init; }
    public int Column { get; init; }

    public bool IsSkinned => Rig != null;
}

public sealed partial class MeshFile
{
    // The `props` node as written.
    public List<MeshProp> Props = [];
    // Resolved: every prop (nested ones after their holder prop) and every file read for them.
    public List<MeshPropBinding> PropBindings = [];
    public List<string> PropFiles = [];
    public bool PropsResolved;

    public bool HasProps => Props.Count > 0 || PropBindings.Count > 0;

    // ---- reading ----

    private void ReadProps(KdlNode node)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in node.Children ?? [])
        {
            if (p.Name != "prop")
            {
                Warn(p, $"`{p.Name}` in props is ignored (expected `prop name \"path.mesh\" bone=name` or `socket=name`)");
                continue;
            }
            if (p.ArgCount != 2) throw p.Error("a prop is `prop name \"path.mesh\" bone=name` (or socket=name), the path relative to this .mesh, with an optional `{ position x y z; rotation x y z }`");
            var prop = new MeshProp
            {
                Name = p.GetString(0),
                Path = p.GetString(1),
                Bone = p.Prop("bone")?.AsString(),
                Socket = p.Prop("socket")?.AsString(),
                Clip = p.Prop("clip")?.AsString(),
                Line = p.Line,
                Column = p.Column,
            };
            if (prop.Name.Length == 0 || prop.Name.Contains('/'))
                throw p.Error($"a prop's name can't be empty or have a `/` in it (`{prop.Name}`; its bones are named `<prop>/<bone>`)");
            if (prop.Path.Length == 0) throw p.Error($"prop `{prop.Name}` has an empty path");
            if ((prop.Bone == null) == (prop.Socket == null))
                throw p.Error($"prop `{prop.Name}` needs one of bone=<bone> or socket=<socket>");
            if (!names.Add(prop.Name)) throw p.Error($"prop `{prop.Name}` is named twice");
            if (prop.Clip is { Length: 0 }) throw p.Error($"prop `{prop.Name}` has an empty clip= (leave it out for none)");
            foreach (var property in p.Props)
                if (property.Name is not ("bone" or "socket" or "clip"))
                    Warn(p, $"prop property `{property.Name}` is ignored (expected bone, socket or clip)");
            foreach (var child in p.Children ?? [])
            {
                switch (child.Name)
                {
                    case "position":
                        prop.Position = ReadVector(child, "a prop's position is `position x y z` (metres, in the bind's frame)");
                        break;
                    case "rotation":
                        prop.Rotation = ReadVector(child, "a prop's rotation is `rotation x y z` in degrees");
                        break;
                    case "scale":
                        if (child.ArgCount != 1) throw child.Error("a prop's scale is `scale s`: one number, the same on every axis");
                        prop.Scale = child.GetFloat(0);
                        if (!float.IsFinite(prop.Scale) || !(prop.Scale > 0f))
                            throw child.Error($"prop `{prop.Name}`'s scale must be above 0 (is {child.GetFloat(0).ToString(System.Globalization.CultureInfo.InvariantCulture)})");
                        break;
                    default:
                        Warn(child, $"`{child.Name}` in a prop is ignored (expected position, rotation or scale)");
                        break;
                }
            }
            Props.Add(prop);
        }
    }

    private void WriteProps(KdlDocument document) => WriteProps(document, Props);

    private static void WriteProps(KdlDocument document, List<MeshProp> list)
    {
        if (list.Count == 0) return;
        var props = document.Add(new KdlNode("props") { Children = [] });
        foreach (var prop in list)
        {
            var p = new KdlNode("prop", KdlValue.FromString(prop.Name), KdlValue.FromQuotedString(prop.Path));
            if (prop.Bone != null) p.SetProp("bone", prop.Bone);
            if (prop.Socket != null) p.SetProp("socket", prop.Socket);
            if (prop.Clip != null) p.SetProp("clip", prop.Clip);
            if (prop.Position != Vector3.Zero)
                p.AddChild(new KdlNode("position", Number(prop.Position.X), Number(prop.Position.Y), Number(prop.Position.Z)));
            if (prop.Rotation != Vector3.Zero)
                p.AddChild(new KdlNode("rotation", Number(prop.Rotation.X), Number(prop.Rotation.Y), Number(prop.Rotation.Z)));
            if (prop.HasScale)
                p.AddChild(new KdlNode("scale", Number(prop.Scale)));
            if (p.Children != null) p.InlineChildren = true;
            props.AddChild(p);
        }
    }

    // The `props` block alone, as Write writes it ("" for none).
    public static string PropsText(List<MeshProp> props, string newLine = "\n")
    {
        if (props.Count == 0) return "";
        var document = new KdlDocument { NewLine = newLine };
        WriteProps(document, props);
        return KdlWriter.Write(document);
    }

    // A variant's file text with only its `props` block changed (the editor's save of a prop
    // edit on a variant or a kit): the block's lines replaced, removed (no props), or put in
    // where Write puts it (before the surface; at the end of a kit) when the file had none.
    // Every other byte stays as it was, comments too.
    public static string WithPropsText(string text, List<MeshProp> props, string file = "")
    {
        var document = KdlDocument.Parse(text, file);
        var block = PropsText(props, document.NewLine);
        var at = document.Nodes.FindIndex(n => n.Name == "props");
        if (at >= 0)
        {
            var start = LineOffset(text, document.Nodes[at].Line);
            return string.Concat(text.AsSpan(0, start), block, text.AsSpan(NodeEnd(text, start)));
        }
        if (block.Length == 0) return text;
        var before = document.Nodes.FindIndex(n => n.Name is "vertices" or "faces" or "edges");
        if (before >= 0)
        {
            var offset = LineOffset(text, document.Nodes[before].Line);
            return string.Concat(text.AsSpan(0, offset), block, text.AsSpan(offset));
        }
        var separator = text.Length == 0 || text.EndsWith('\n') ? "" : document.NewLine;
        return text + separator + block;
    }

    // ---- resolving ----

    // A bone's model-space rest rotation (a prop bone's is exact, not an Euler).
    public static Quaternion BoneRestRotation(MeshBone bone) =>
        bone.RestRotation ?? Quaternion.Normalize(RigImporter.EulerXyz(bone.Rotation));

    private InvalidDataException PropError(MeshProp prop, string message) =>
        new(new MeshDiagnostic(File, prop.Line, prop.Column, message).ToString());

    // The holder with its props in (nothing to do without props, or when they are in already).
    public static MeshFile ResolveProps(MeshFile mesh) => ResolveProps(mesh, []);

    // The same, the prop files given in `reuse` (by full path) taken as they are instead of read:
    // an editor resolving its holder again after editing its own bones, sockets or props.
    public static MeshFile ResolveProps(MeshFile mesh, IReadOnlyDictionary<string, MeshPropSource>? reuse) =>
        ResolveProps(mesh, [], reuse);

    // The .anim files of the props' own clips (clip=): the holder's source dependencies too.
    public IEnumerable<string> PropClipFiles()
    {
        foreach (var binding in PropBindings)
            if (binding.Clip != null && binding.Mesh.Clips.Find(c => c.Name == binding.Clip) is { } clip)
                yield return binding.Mesh.ClipPath(clip);
    }

    // The prop files a resolved holder read, for ResolveProps' reuse (its own props', by full path).
    public Dictionary<string, MeshPropSource> PropSources()
    {
        var sources = new Dictionary<string, MeshPropSource>(StringComparer.OrdinalIgnoreCase);
        foreach (var binding in PropBindings)
            if (binding.Parent < 0)
                sources.TryAdd(System.IO.Path.GetFullPath(binding.File), new MeshPropSource(binding.Mesh, binding.Rig));
        return sources;
    }

    private static MeshFile ResolveProps(MeshFile mesh, List<string> holding, IReadOnlyDictionary<string, MeshPropSource>? reuse = null)
    {
        if (mesh.PropsResolved) return mesh;
        // A variant's own props go on what it inherits (its parent's bones, sockets and props).
        if (mesh.Parent != null)
        {
            if (mesh.ParentMesh == null) return ResolveAll(mesh, holding);
            return AppendOwnProps(mesh.WithoutResolvedProps(), holding, reuse);
        }
        if (mesh.Props.Count == 0) return mesh;
        if (!mesh.IsRigged)
            throw mesh.PropError(mesh.Props[0], "props need a rigged mesh (a `bones` node): their bones become the holder's");

        var resolved = mesh.Copy();
        resolved.Bones = [.. mesh.Bones];
        resolved.Sockets = [.. mesh.Sockets];
        resolved.PropBindings = [];
        resolved.PropFiles = [];
        AppendProps(mesh, resolved, holding, reuse);
        resolved.PropsResolved = true;
        return resolved;
    }

    // A resolved variant (its parent's bones, sockets, props and prop files in, none of its own)
    // with its own props after the parent's. Without own props it is the variant as it is.
    private static MeshFile AppendOwnProps(MeshFile variant, List<string> holding, IReadOnlyDictionary<string, MeshPropSource>? reuse)
    {
        var resolved = variant.Copy();
        resolved.PropsResolved = true;
        if (variant.Props.Count == 0) return resolved;
        resolved.Bones = [.. variant.Bones];
        resolved.Sockets = [.. variant.Sockets];
        resolved.PropBindings = [.. variant.PropBindings];
        resolved.PropFiles = [.. variant.PropFiles];
        AppendProps(variant, resolved, holding, reuse);
        return resolved;
    }

    // mesh's props (Props) resolved onto `resolved`: its lists (new ones, the holder's own or a
    // variant's inherited parts in them) get each prop's bones, sockets, bindings and files.
    private static void AppendProps(MeshFile mesh, MeshFile resolved, List<string> holding, IReadOnlyDictionary<string, MeshPropSource>? reuse)
    {
        var self = mesh.File.Length > 0 ? System.IO.Path.GetFullPath(mesh.File) : "";
        var stack = new List<string>(holding);
        if (self.Length > 0) stack.Add(self);
        var owner = mesh.ParentMesh != null ? $"the parent `{mesh.Parent}`" : "the mesh";

        foreach (var prop in mesh.Props)
        {
            // A variant's prop is named apart from everything it inherits (its parent's props,
            // bones and sockets). A holder's own props and bones may share a name (a shotgun's
            // `shell` prop on its `shell` bone): its prop bones are `<prop>/<bone>` either way.
            if (resolved.PropBindings.Exists(b => b.Name == prop.Name))
                throw mesh.PropError(prop, $"prop `{prop.Name}`: {owner} has a prop `{prop.Name}` already");
            if (mesh.ParentMesh != null && resolved.FindBone(prop.Name) >= 0)
                throw mesh.PropError(prop, $"prop `{prop.Name}`: {owner} has a bone `{prop.Name}` already");
            if (mesh.ParentMesh != null && resolved.Sockets.Exists(s => s.Name == prop.Name))
                throw mesh.PropError(prop, $"prop `{prop.Name}`: {owner} has a socket `{prop.Name}` already");

            var path = ResolvePath(mesh.File, prop.Path);
            if (stack.Exists(p => SamePath(p, path)))
                throw mesh.PropError(prop, $"prop `{prop.Name}` ({prop.Path}) holds this mesh again (a cycle: {string.Join(" > ", stack.Select(System.IO.Path.GetFileName))} > {System.IO.Path.GetFileName(path)})");
            if (!System.IO.File.Exists(path))
                throw mesh.PropError(prop, $"prop `{prop.Name}`: `{prop.Path}` not found ({path})");
            MeshFile child;
            Rig? childRig;
            if (reuse != null && reuse.TryGetValue(System.IO.Path.GetFullPath(path), out var known))
                (child, childRig) = (known.Mesh, known.Rig);
            else try
            {
                child = LoadShared(path);
                child = ResolveAll(child, stack);
                childRig = child.IsRigged ? RigImporter.BuildRig(child, []) : null;
            }
            catch (Exception e) when (e is KdlException or IOException or UnauthorizedAccessException or InvalidDataException)
            {
                throw mesh.PropError(prop, $"prop `{prop.Name}` ({prop.Path}): {e.Message}");
            }
            if (prop.Clip != null)
            {
                if (childRig == null)
                    throw mesh.PropError(prop, $"prop `{prop.Name}` has clip={prop.Clip}, but {prop.Path} is a static mesh (no bones, no clips)");
                if (!child.Clips.Exists(c => c.Name == prop.Clip))
                    throw mesh.PropError(prop, $"prop `{prop.Name}` has clip={prop.Clip}, which {prop.Path} doesn't have ({(child.Clips.Count == 0 ? "it has no clips" : "its clips: " + string.Join(", ", child.Clips.Select(c => c.Name)))})");
            }
            if (!resolved.PropFiles.Exists(f => SamePath(f, path))) resolved.PropFiles.Add(path);
            if (child.ParentPath is { } parentPath && !resolved.PropFiles.Exists(f => SamePath(f, parentPath))) resolved.PropFiles.Add(parentPath);
            foreach (var file in child.PropFiles)
                if (!resolved.PropFiles.Exists(f => SamePath(f, file))) resolved.PropFiles.Add(file);

            // The bind frame: the bone's rest frame, or the socket's frame on its bone; the prop's
            // offset before it (rigid: the bones' frames), its scale before that (Local).
            string? bindBone;
            Matrix4x4 local;
            if (prop.Bone != null)
            {
                if (resolved.FindBone(prop.Bone) < 0)
                    throw mesh.PropError(prop, $"prop `{prop.Name}` is on bone `{prop.Bone}`, which {owner} doesn't have");
                bindBone = prop.Bone;
                local = Matrix4x4.Identity;
            }
            else
            {
                var socket = resolved.Sockets.Find(s => s.Name == prop.Socket);
                if (socket == null)
                    throw mesh.PropError(prop, $"prop `{prop.Name}` is on socket `{prop.Socket}`, which {owner} doesn't have");
                if (socket.Bone != null && resolved.FindBone(socket.Bone) < 0)
                    throw mesh.PropError(prop, $"prop `{prop.Name}` is on socket `{prop.Socket}`, whose bone `{socket.Bone}` the mesh doesn't have");
                bindBone = socket.Bone;
                local = socket.Local;
            }
            if (prop.HasOffset) local = prop.Offset * local;
            var scale = prop.Scale;
            var scaled = prop.HasScale ? Matrix4x4.CreateScale(scale) * local : local;
            var (bindRotation, bindPosition) = RigidFrame(local);
            if (bindBone != null)
            {
                var bone = resolved.Bones[resolved.FindBone(bindBone)];
                var boneRotation = BoneRestRotation(bone);
                bindPosition = Vector3.Transform(bindPosition, boneRotation) + bone.Head;
                bindRotation = Quaternion.Normalize(boneRotation * bindRotation);
            }

            var prefix = prop.Name + "/";
            var first = resolved.PropBindings.Count;

            // Its bones (its nested props' among them), under the bind bone. A scaled prop's bone
            // frames stay rigid: their heads are where the scaled prop has them (the skin takes
            // the scale: SkinnedMesh.ComputePropSkin).
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var bone in resolved.Bones) names.Add(bone.Name);
            var jointNames = new string[childRig?.JointCount ?? 0];
            for (var j = 0; j < jointNames.Length; j++)
            {
                var source = child.Bones[childRig!.SourceBones[j]];
                var name = prefix + childRig.BoneNames[j];
                if (!names.Add(name))
                    throw mesh.PropError(prop, $"prop `{prop.Name}`'s bone `{childRig.BoneNames[j]}` would be `{name}`, which the mesh has already");
                jointNames[j] = name;
                resolved.Bones.Add(new MeshBone
                {
                    Name = name,
                    Parent = childRig.Parents[j] >= 0 ? prefix + childRig.BoneNames[childRig.Parents[j]] : bindBone,
                    Deform = false,
                    Head = Vector3.Transform(prop.HasScale ? source.Head * scale : source.Head, bindRotation) + bindPosition,
                    RestRotation = Quaternion.Normalize(bindRotation * BoneRestRotation(source)),
                    Length = prop.HasScale ? source.Length * scale : source.Length,
                    Prop = source.Prop != null ? prefix + source.Prop : prop.Name,
                    Line = prop.Line,
                    Column = prop.Column,
                });
            }
            var joints = resolved.Bones.Select(b => b.Name).Distinct(StringComparer.Ordinal).Count();
            if (joints > SkinnedMesh.MaxJoints)
                throw mesh.PropError(prop, $"with prop `{prop.Name}` the mesh has {joints} bones; a skinned mesh can have {SkinnedMesh.MaxJoints}");

            // Its sockets: on its bones (renamed), or on its model space (the bind frame); a
            // scaled prop's where the scale puts them (their frames rigid).
            foreach (var socket in child.Sockets)
            {
                var name = prefix + socket.Name;
                if (resolved.Sockets.Exists(s => s.Name == name))
                    throw mesh.PropError(prop, $"prop `{prop.Name}`'s socket `{socket.Name}` would be `{name}`, which the mesh has already");
                var copy = socket.Clone();
                copy.Name = name;
                copy.Prop = socket.Prop != null ? prefix + socket.Prop : prop.Name;
                copy.File ??= child.File;
                if (socket.Bone != null)
                {
                    copy.Bone = prefix + socket.Bone;
                    if (prop.HasScale) copy.Position = socket.Position * scale;
                }
                else
                {
                    copy.Bone = bindBone;
                    var socketLocal = socket.Local;
                    if (prop.HasScale) socketLocal.Translation *= scale;
                    var (rotation, position) = RigidFrame(socketLocal * local);
                    copy.Position = position;
                    copy.LocalRotation = rotation;
                }
                resolved.Sockets.Add(copy);
            }

            resolved.PropBindings.Add(new MeshPropBinding
            {
                Name = prop.Name,
                File = path,
                Asset = System.IO.Path.GetFileNameWithoutExtension(path),
                Mesh = child,
                Rig = childRig,
                Bone = bindBone,
                Socket = prop.Socket,
                Clip = prop.Clip,
                Local = scaled,
                Scale = scale,
                Parent = -1,
                JointNames = jointNames,
                DeclaredIn = mesh.File,
                Line = prop.Line,
                Column = prop.Column,
            });
            // Its nested props, under their full names (in the prop's scale).
            foreach (var nested in child.PropBindings)
            {
                var onModel = nested.Bone == null;
                resolved.PropBindings.Add(new MeshPropBinding
                {
                    Name = prefix + nested.Name,
                    File = nested.File,
                    Asset = nested.Asset,
                    Mesh = nested.Mesh,
                    Rig = nested.Rig,
                    Bone = onModel ? bindBone : prefix + nested.Bone,
                    Socket = nested.Socket != null ? prefix + nested.Socket : null,
                    Clip = nested.Clip,
                    Local = onModel ? nested.Local * scaled : prop.HasScale ? nested.Local * Matrix4x4.CreateScale(scale) : nested.Local,
                    Scale = nested.Scale * scale,
                    Parent = nested.Parent < 0 ? first : first + 1 + nested.Parent,
                    JointNames = [.. nested.JointNames.Select(n => prefix + n)],
                    DeclaredIn = nested.DeclaredIn,
                    Line = nested.Line,
                    Column = nested.Column,
                });
            }
        }
    }

    // A rigid matrix (rotation then translation) as its rotation and translation.
    private static (Quaternion Rotation, Vector3 Position) RigidFrame(in Matrix4x4 m) =>
        (Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(m)), m.Translation);

    // The holder without its props' bones, sockets and bindings (what Parse gave), to resolve
    // them again (a prop file changed).
    // A resolved variant: what it inherits alone (its parent's bones, sockets, props and prop
    // files), its own props to be resolved on it again.
    public MeshFile WithoutResolvedProps()
    {
        if (ParentMesh is { } parent)
        {
            var inherited = Copy();
            inherited.Bones = BonesOn(parent);
            inherited.Sockets = Sockets.Count > parent.Sockets.Count ? Sockets.GetRange(0, parent.Sockets.Count) : Sockets;
            inherited.PropBindings = parent.PropBindings;
            inherited.PropFiles = parent.PropFiles;
            inherited.PropsResolved = false;
            return inherited;
        }
        if (!PropsResolved && PropBindings.Count == 0) return this;
        var own = Copy();
        own.Bones = [.. Bones.Where(b => b.Prop == null)];
        own.Sockets = [.. Sockets.Where(s => s.Prop == null)];
        own.PropBindings = [];
        own.PropFiles = [];
        own.PropsResolved = false;
        return own;
    }

    // The props read again from their files (a prop changed on disk).
    public MeshFile ReresolveProps() => Props.Count == 0 ? this : ResolveProps(WithoutResolvedProps());

    // A resolved variant's props: the parent's come first, then its own (the file's `props`).
    public int InheritedPropCount => ParentMesh?.PropBindings.Count ?? 0;

    // Whether a prop (by its full name) is one the variant inherits (its parent's, or nested in one).
    public bool IsInheritedProp(string name)
    {
        var index = PropBindings.FindIndex(b => b.Name == name);
        return index >= 0 && index < InheritedPropCount;
    }
}
