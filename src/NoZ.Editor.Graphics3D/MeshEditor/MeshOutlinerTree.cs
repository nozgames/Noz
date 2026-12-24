//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What the mesh editor's outliner lists (MeshEditor.Outliner.cs), built from a resolved
//  `.mesh` with no UI, so it is tested:
//
//    mesh        the mesh itself, a variant's parent, and a kit's items (kind Item: Name the
//                path the kit writes, Label the file's name)
//    skeleton    the mesh's own bones as their hierarchy (a held prop's bones aren't here)
//    sockets     the mesh's own sockets, each with its bone
//    props       each prop the mesh holds, with what it is bound to (Bind); under it its bones (their
//                hierarchy, named as in the prop), its sockets and the props nested in it. A
//                variant's: its parent's first (Inherited, tagged `parent`), then its own
//    animations  Bind Pose (the rest pose: kind Rest), then the clips (length, loop flag, whether it
//                has additive edits; a variant's tagged `parent`, `adjusted` or `own`); a rigged
//                mesh without clips has Bind Pose alone (Animate's rig editing is on it)
//    ragdoll     the ragdoll's bodies, each with its joint
//
//  A row's Name is what the holder calls it (`mixamorig:Hips`, `rifle/mag`, `rifle/magazine`);
//  its Label what the row shows: a prop's bones, sockets and nested props by their names in the
//  prop (`mag`, `magazine`), the mesh's bones without the namespace most of them share
//  (Mixamo's `mixamorig:`; a bone added by hand keeps its name). A Path is the section and the labels down to the row
//  (`skeleton/Hips/Spine`, `props/rifle/magazine`); Find takes labels or names, any case.
//

namespace NoZ.Editor.Graphics3D;

public enum MeshOutlinerKind { Parent, Bone, Socket, Prop, Rest, Clip, Body, Item }

public sealed class MeshOutlinerNode
{
    public required MeshOutlinerKind Kind { get; init; }
    public required string Name { get; init; }
    public required string Label { get; init; }
    public required string Path { get; init; }
    public int Depth { get; init; }
    public MeshOutlinerNode? Parent { get; init; }
    public List<MeshOutlinerNode> Children { get; } = [];
    public string? Tag { get; init; }
    // A prop's binding (`on socket rail_rear`) or a socket's bone (`on weapon`): not a tag (the
    // name wins the row's room), the row's tooltip and the inspector show it.
    public string? Bind { get; init; }
    public string? Prop { get; init; }          // the prop (its full name) a row belongs to
    public bool Deform { get; init; }           // a bone that moves vertices
    public bool Loops { get; init; }            // a clip's loop flag
    public bool Edited { get; init; }           // a clip with additive edits
    public float Duration { get; init; }        // a clip's length in seconds
    public bool Inherited { get; init; }        // a variant's prop that is its parent's (or nested in one)
    public bool Take { get; init; }             // a clip that is a live take (<staging_path>/mocap, LiveTake)
    public string? Own { get; init; }           // a variant's clip: `parent`, `adjusted` or `own` (its tag)

    // Folds and eyes are kept by this (unique across the tree).
    public string Key => $"{Kind}:{Name}";

    public override string ToString() => Path;
}

// A clip as the editor has it now (its flags change with undo: rows made again each frame).
// Own: a variant's clip's kind word (`parent`, `adjusted`, `own`; null: a body's clip).
public readonly record struct MeshOutlinerClip(string Name, float Duration, bool Loops, bool Edited, bool Take = false, string? Own = null);

public sealed class MeshOutlinerTree
{
    public const string MeshSection = "mesh";
    public const string SkeletonSection = "skeleton";
    public const string SocketsSection = "sockets";
    public const string PropsSection = "props";
    public const string AnimationsSection = "animations";
    public const string RagdollSection = "ragdoll";
    // The rest pose's row (kind Rest): "Bind Pose" to the user; paths and verbs also take
    // `bind`, `bindpose` and the old `rest`.
    public const string BindPoseLabel = "Bind Pose";

    public static bool IsBindPoseName(string name) =>
        name.Equals(BindPoseLabel, StringComparison.OrdinalIgnoreCase) || name.Equals("bindpose", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("bind", StringComparison.OrdinalIgnoreCase) || name.Equals("rest", StringComparison.OrdinalIgnoreCase);

    public List<MeshOutlinerNode> Mesh { get; } = [];       // the parent, then the items
    public List<MeshOutlinerNode> Bones { get; } = [];      // roots
    public List<MeshOutlinerNode> Sockets { get; } = [];
    public List<MeshOutlinerNode> Props { get; } = [];      // roots
    public List<MeshOutlinerNode> Clips { get; } = [];      // Bind Pose first
    public List<MeshOutlinerNode> Bodies { get; } = [];

    // The namespace the mesh's bones share, left out of their labels ("" for none).
    public string BoneNamespace { get; private set; } = "";
    public int BoneCount { get; private set; }
    // A mesh with bones: Bind Pose is listed even without clips.
    public bool Rigged { get; private set; }

    public static MeshOutlinerTree Build(MeshFile source, IEnumerable<MeshOutlinerClip>? clips = null)
    {
        var tree = new MeshOutlinerTree { Rigged = source.IsRigged };
        tree.BoneNamespace = SharedNamespace(source.Bones.Where(b => b.Prop == null).Select(b => b.Name));

        // MESH: a variant's parent, then a kit's items (the mesh's own name is the tab's and the breadcrumb's).
        if (source.Parent is { } parent)
        {
            var parentName = System.IO.Path.GetFileNameWithoutExtension(parent);
            tree.Mesh.Add(new MeshOutlinerNode
            {
                Kind = MeshOutlinerKind.Parent, Name = parentName, Label = parentName, Path = $"{MeshSection}/{parentName}",
            });
        }
        foreach (var item in source.Items?.Items ?? [])
        {
            var itemName = System.IO.Path.GetFileNameWithoutExtension(item.Path);
            tree.Mesh.Add(new MeshOutlinerNode
            {
                Kind = MeshOutlinerKind.Item, Name = item.Path, Label = itemName, Path = $"{MeshSection}/{itemName}",
            });
        }

        // The mesh's own bones, by their hierarchy.
        var own = source.Bones.Where(b => b.Prop == null).ToList();
        tree.BoneCount = own.Count;
        AddBones(tree, own, null, SkeletonSection, 0, null, tree.BoneNamespace, tree.Bones);

        foreach (var socket in source.Sockets)
            if (socket.Prop == null)
                tree.Sockets.Add(new MeshOutlinerNode
                {
                    Kind = MeshOutlinerKind.Socket, Name = socket.Name, Label = socket.Name, Path = $"{SocketsSection}/{socket.Name}",
                    Bind = socket.Bone != null ? "on " + Strip(socket.Bone, tree.BoneNamespace) : null,
                });

        // Props: the mesh's own (Parent -1), each with its bones, sockets and nested props.
        var bindings = source.PropBindings;
        for (var i = 0; i < bindings.Count; i++)
            if (bindings[i].Parent < 0)
                tree.Props.Add(PropNode(tree, source, i, null, PropsSection, 0));

        if (source.Ragdoll is { } ragdoll)
            foreach (var body in ragdoll.Bodies)
            {
                var label = Strip(body.Bone, tree.BoneNamespace);
                tree.Bodies.Add(new MeshOutlinerNode
                {
                    Kind = MeshOutlinerKind.Body, Name = body.Bone, Label = label, Path = $"{RagdollSection}/{label}",
                    Tag = body.Joint switch { MeshJointType.Ball => "ball", MeshJointType.Hinge => "hinge", _ => null },
                });
            }

        tree.SetClips(clips ?? []);
        return tree;
    }

    // The clip rows again (Bind Pose first; none without clips, unless the mesh is rigged: Bind Pose alone).
    public void SetClips(IEnumerable<MeshOutlinerClip> clips)
    {
        Clips.Clear();
        if (Rigged) AddRest();
        foreach (var clip in clips)
        {
            if (Clips.Count == 0) AddRest();
            Clips.Add(new MeshOutlinerNode
            {
                Kind = MeshOutlinerKind.Clip, Name = clip.Name, Label = clip.Name, Path = $"{AnimationsSection}/{clip.Name}",
                Loops = clip.Loops, Edited = clip.Edited, Duration = clip.Duration, Take = clip.Take, Own = clip.Own,
                // A take (a live recording in <staging_path>/mocap, never the mesh's clip) says so;
                // nothing else (the length is the timeline's, whose clip it is the tooltip's).
                Tag = clip.Take ? "take" : null,
            });
        }
    }

    private void AddRest() =>
        Clips.Add(new MeshOutlinerNode { Kind = MeshOutlinerKind.Rest, Name = BindPoseLabel, Label = BindPoseLabel, Path = $"{AnimationsSection}/{BindPoseLabel}" });

    private static MeshOutlinerNode PropNode(MeshOutlinerTree tree, MeshFile source, int index, MeshOutlinerNode? parent, string parentPath, int depth)
    {
        var binding = source.PropBindings[index];
        var holder = binding.Parent >= 0 ? source.PropBindings[binding.Parent].Name : null;
        var label = Relative(binding.Name, holder);
        var bind = binding.Socket != null ? "socket " + Relative(binding.Socket, holder) : binding.Bone != null ? Strip(Relative(binding.Bone, holder), tree.BoneNamespace) : "model";
        var inherited = index < source.InheritedPropCount;
        var node = new MeshOutlinerNode
        {
            Kind = MeshOutlinerKind.Prop, Name = binding.Name, Label = label, Path = $"{parentPath}/{label}", Depth = depth, Parent = parent,
            Bind = "on " + bind, Prop = holder, Inherited = inherited,      // the parent's: said by the tooltip
        };
        var bones = source.Bones.Where(b => b.Prop == binding.Name).ToList();
        AddBones(tree, bones, node, node.Path, depth + 1, binding.Name, "", node.Children);
        foreach (var socket in source.Sockets)
            if (socket.Prop == binding.Name)
            {
                var socketLabel = Relative(socket.Name, binding.Name);
                node.Children.Add(new MeshOutlinerNode
                {
                    Kind = MeshOutlinerKind.Socket, Name = socket.Name, Label = socketLabel, Path = $"{node.Path}/{socketLabel}", Depth = depth + 1, Parent = node,
                    Bind = socket.Bone != null ? "on " + Relative(socket.Bone, binding.Name) : null, Prop = binding.Name,
                });
            }
        for (var i = index + 1; i < source.PropBindings.Count; i++)
            if (source.PropBindings[i].Parent == index)
                node.Children.Add(PropNode(tree, source, i, node, node.Path, depth + 1));
        return node;
    }

    // Bones (one set: the mesh's own, or one prop's) under parent, roots those whose parent isn't
    // in the set; file order kept among siblings.
    private static void AddBones(MeshOutlinerTree tree, List<MeshBone> bones, MeshOutlinerNode? parent, string parentPath, int depth,
        string? prop, string ns, List<MeshOutlinerNode> into)
    {
        var names = new HashSet<string>(bones.Select(b => b.Name), StringComparer.Ordinal);
        var children = new Dictionary<string, List<MeshBone>>(StringComparer.Ordinal);
        var roots = new List<MeshBone>();
        foreach (var bone in bones)
        {
            if (bone.Parent != null && names.Contains(bone.Parent) && bone.Parent != bone.Name)
            {
                if (!children.TryGetValue(bone.Parent, out var list)) children[bone.Parent] = list = [];
                list.Add(bone);
            }
            else roots.Add(bone);
        }
        var placed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var root in roots) Add(root, parent, parentPath, depth, into);
        // A parent cycle (the rig reports it): its bones flat, so none is lost.
        foreach (var bone in bones)
            if (!placed.Contains(bone.Name)) Add(bone, parent, parentPath, depth, into);

        void Add(MeshBone bone, MeshOutlinerNode? under, string path, int d, List<MeshOutlinerNode> list)
        {
            if (!placed.Add(bone.Name)) return;
            var label = Strip(Relative(bone.Name, prop), ns);
            var node = new MeshOutlinerNode
            {
                Kind = MeshOutlinerKind.Bone, Name = bone.Name, Label = label, Path = $"{path}/{label}", Depth = d, Parent = under,
                Deform = bone.Deform, Prop = prop,
            };
            list.Add(node);
            if (children.TryGetValue(bone.Name, out var kids))
                foreach (var kid in kids) Add(kid, node, node.Path, d + 1, node.Children);
        }
    }

    private static string Relative(string name, string? prefix) =>
        prefix != null && name.StartsWith(prefix + "/", StringComparison.Ordinal) ? name[(prefix.Length + 1)..] : name;

    private static string Strip(string name, string ns) =>
        ns.Length > 0 && name.StartsWith(ns, StringComparison.Ordinal) && name.Length > ns.Length ? name[ns.Length..] : name;

    private static string SharedNamespace(IEnumerable<string> names)
    {
        // The `prefix:` most bones have (more than half, at least two): Mixamo's `mixamorig:`,
        // with a bone added by hand (arms' `weapon`) left as it is.
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var total = 0;
        foreach (var name in names)
        {
            total++;
            var colon = name.LastIndexOf(':');
            if (colon <= 0 || colon == name.Length - 1) continue;
            var ns = name[..(colon + 1)];
            counts[ns] = counts.GetValueOrDefault(ns) + 1;
        }
        foreach (var (ns, count) in counts)
            if (count >= 2 && count * 2 > total) return ns;
        return "";
    }

    // ---- lookups ----

    public IEnumerable<(string Section, List<MeshOutlinerNode> Rows)> Sections()
    {
        yield return (MeshSection, Mesh);
        yield return (SkeletonSection, Bones);
        yield return (SocketsSection, Sockets);
        yield return (PropsSection, Props);
        yield return (AnimationsSection, Clips);
        yield return (RagdollSection, Bodies);
    }

    public IEnumerable<MeshOutlinerNode> All()
    {
        foreach (var (_, rows) in Sections())
            foreach (var row in rows)
                foreach (var node in Walk(row))
                    yield return node;
    }

    public static IEnumerable<MeshOutlinerNode> Walk(MeshOutlinerNode node)
    {
        yield return node;
        foreach (var child in node.Children)
            foreach (var n in Walk(child))
                yield return n;
    }

    // A row by its path: the section, then each row's label or name (any case).
    public MeshOutlinerNode? Find(string path)
    {
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return null;
        var rows = Sections().FirstOrDefault(s => s.Section.Equals(parts[0], StringComparison.OrdinalIgnoreCase)).Rows;
        if (rows == null) return null;
        MeshOutlinerNode? node = null;
        // Names with a `/` (a prop's bones, nested props) may span parts: the longest match first.
        var at = 1;
        while (at < parts.Length)
        {
            MeshOutlinerNode? next = null;
            var used = 0;
            for (var take = parts.Length - at; take >= 1 && next == null; take--)
            {
                var part = string.Join('/', parts, at, take);
                next = rows.FirstOrDefault(r => r.Label.Equals(part, StringComparison.OrdinalIgnoreCase))
                    ?? rows.FirstOrDefault(r => r.Name.Equals(part, StringComparison.OrdinalIgnoreCase))
                    ?? (IsBindPoseName(part) ? rows.FirstOrDefault(r => r.Kind == MeshOutlinerKind.Rest) : null);
                used = take;
            }
            if (next == null) return null;
            node = next;
            rows = next.Children;
            at += used;
        }
        return node;
    }

    public MeshOutlinerNode? FindBone(string name) => All().FirstOrDefault(n => n.Kind == MeshOutlinerKind.Bone && n.Name == name);
    public MeshOutlinerNode? FindSocket(string name) => All().FirstOrDefault(n => n.Kind == MeshOutlinerKind.Socket && n.Name == name);
    public MeshOutlinerNode? FindProp(string name) => All().FirstOrDefault(n => n.Kind == MeshOutlinerKind.Prop && n.Name == name);

    // Keep the path down to this prop and the user's choices under it. At each level
    // only the sibling props need hiding, since a hidden holder hides everything on it.
    public HashSet<string> SoloHidden(MeshOutlinerNode prop, IEnumerable<string> previous)
    {
        var hidden = new HashSet<string>(previous, StringComparer.Ordinal);
        for (var branch = prop; branch != null; branch = branch.Parent)
        {
            hidden.Remove(branch.Name);
            foreach (var sibling in branch.Parent?.Children ?? Props)
                if (sibling.Kind == MeshOutlinerKind.Prop && sibling != branch)
                    hidden.Add(sibling.Name);
        }
        return hidden;
    }

    // A prop by its full name or its label (`magazine` for `rifle/magazine`), any case.
    public MeshOutlinerNode? MatchProp(string name)
    {
        var props = All().Where(n => n.Kind == MeshOutlinerKind.Prop).ToList();
        return props.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? props.FirstOrDefault(p => p.Label.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    // The rows above a node, its parent first.
    public static IEnumerable<MeshOutlinerNode> Ancestors(MeshOutlinerNode node)
    {
        for (var p = node.Parent; p != null; p = p.Parent) yield return p;
    }
}
