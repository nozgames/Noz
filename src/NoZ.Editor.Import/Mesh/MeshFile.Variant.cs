//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Mesh variants (docs/MeshFormat.md, "Variants"): a `.mesh` that names a parent mesh and
//  shares everything but its own surface.
//
//      version 1
//      parent "figure.mesh"
//      palette palette
//      ragdoll {
//          body mixamorig:LeftUpLeg { radius 0.07 0.05; mass 2.6; ball swing=60 min=-30 max=30 }
//      }
//      vertices { v 0.06 0.56 -0.02 { w mixamorig:LeftUpLeg 1 } ... }
//      faces { f 0 1 2 gradient=skin ... }
//
//  The variant owns its geometry (vertices, faces, tones, sharp edges) and its weights, which
//  name the parent's bones and its own. It inherits the parent's skeleton (names, hierarchy, rest pose), its
//  clips with their edits (unless it has its own of a name: below), its ragdoll and its sockets. A body in the variant's `ragdoll` block
//  replaces the parent's body on that bone entirely (an override); a variant can't add or remove
//  bodies. One level: the parent is a rigged mesh that is not itself a variant.
//
//  Own clips: a variant (a kit) may have a `clips` block of its own, in two forms.
//
//      clips {
//          clip idle "figure_mage/idle.anim" over=idle          // a layer on the parent's idle
//          clip mage_cast "figure_mage/mage_cast.anim"      // a clip of its own
//      }
//
//  A layer's .anim holds only an `edits` section: the clip it resolves to is the parent's clip
//  named by over= (its keys, its own edits, length, markers, root speed and loop flag) with the
//  layer's edits on top (AnimFile.Layered), so it follows the parent's clip as that changes. A
//  clip without over= is a complete clip of its own. Either kind with a parent clip's name
//  replaces that clip in its place; a new name is added after the parent's clips (a held prop's
//  baked clips, `staff/bob`, stay after all of them). Their edits may key the variant's own
//  bones and its own props'. Errors (file(line,col) at the `clip` line): a name given twice, over= naming a
//  clip the parent doesn't have, a layer whose file has keys of its own (when it is read). A
//  layer's edits past the parent clip's last frame are dropped with a warning; a missing file
//  leaves the clip out at import as any clip (a layer: the parent's clip is played as it is).
//
//  Own bones: a variant's `bones` block adds bones to its parent's skeleton (hair that swings, a
//  loose hem), each on a bone of the parent's or on another of its own. Its joints start with the
//  parent's all the same, at the same indices, and the parent's clips leave the added ones at rest.
//  Errors (file(line,col) at the `bone`): a name the parent has already, or given twice, and a bone
//  on nothing. A kit has none: its surface is made of its items'.
//
//  Parse keeps the variant as the file says (Parent, its own surface, OwnBones, RagdollOverrides,
//  OwnClips; no rig yet) and refuses a `sockets` or `cameras` node in it. Resolve reads the
//  parent and gives the complete mesh the importer and the editor use: the parent's Bones and its own,
//  Clips (their paths relative to the parent, MeshClipRef.From) merged with its own (Own; a
//  layer's Base the parent's clip) and Sockets, the merged Ragdoll (InheritedRagdoll with the
//  overrides in place), and ParentMesh. Write on either writes only what the variant owns.
//  Errors (InvalidDataException, every one file(line,col)): a parent that is missing, doesn't
//  read, is itself a variant, makes a cycle or has no rig that builds; a weight on a bone the
//  parent doesn't have; an override on a bone without a parent body, or two on one bone; the own
//  clips' errors above.
//
//  A variant with `items` instead of a surface is a kit (MeshFile.Kit.cs): ResolveWith composes
//  its surface from the parent's and its items' (Compose), and Own drops it again.
//

namespace NoZ.Editor.Graphics3D;

public sealed partial class MeshFile
{
    // `parent "<path>"`, relative to this .mesh (null: not a variant).
    public string? Parent;
    public int ParentLine;
    public int ParentColumn;
    // A variant's own `ragdoll` block: the bodies that replace its parent's.
    public MeshRagdoll? RagdollOverrides;
    // A resolved variant: its parent as read, and the parent's ragdoll (bodies marked with the
    // parent's file) before the overrides.
    public MeshFile? ParentMesh;
    public MeshRagdoll? InheritedRagdoll;
    // A variant's own `clips` block as written: layers on its parent's clips (over=) and clips of
    // its own (Clips, resolved, has them merged into the parent's).
    public List<MeshClipRef> OwnClips = [];
    // A variant's own `bones` block as written (Bones, resolved, has them after the parent's).
    public List<MeshBone> OwnBones = [];
    // Where a weight on each bone is first written (a variant's unknown-bone errors).
    private Dictionary<string, (int Line, int Column)>? _firstWeightAt;

    public bool IsVariant => Parent != null;
    public bool IsResolvedVariant => Parent != null && ParentMesh != null;

    // The ragdoll the file writes: a variant's overrides, else the whole ragdoll.
    public MeshRagdoll? OwnRagdoll => Parent != null ? RagdollOverrides : Ragdoll;

    // The parent's file, absolute (null: not a variant).
    public string? ParentPath => Parent == null ? null : ResolvePath(File, Parent);

    public bool IsOverridden(string bone) => RagdollOverrides?.FindBody(bone) != null;

    public static string ResolvePath(string from, string path) =>
        System.IO.Path.IsPathRooted(path) || from.Length == 0
            ? System.IO.Path.GetFullPath(path)
            : System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(from)) ?? "", path));

    public static bool SamePath(string a, string b) =>
        string.Equals(System.IO.Path.GetFullPath(a), System.IO.Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    // ---- reading ----

    private void ReadParent(KdlNode node)
    {
        if (Parent != null)
        {
            Warn(node, "a second `parent` node is ignored");
            return;
        }
        if (node.ArgCount != 1) throw node.Error("a variant's parent is `parent \"path.mesh\"` (relative to this .mesh)");
        var path = node.GetString(0);
        if (path.Length == 0) throw node.Error("a variant's parent path is empty");
        Parent = path;
        ParentLine = node.Line;
        ParentColumn = node.Column;
        foreach (var prop in node.Props)
            Warn(node, $"parent property `{prop.Name}` is ignored");
    }

    // The file read and it names a parent: the rig is the parent's alone, the ragdoll block is
    // the overrides, the clips block its own clips, the bones block its own bones.
    private void EndVariant(KdlNode? rigNode, KdlNode? bonesNode)
    {
        if (rigNode != null)
            throw rigNode.Error($"a variant (`parent`) can't have `{rigNode.Name}`: its cameras and sockets are its parent's (it may have bones, clips and props of its own)");
        if (bonesNode != null && Items != null)
            throw bonesNode.Error("a kit (`items`) can't have `bones`: its rig is its parent's (it may have clips and props of its own)");
        OwnBones = Bones;
        Bones = [];
        RagdollOverrides = Ragdoll;
        Ragdoll = null;
        SwingOverrides = Swing;
        Swing = null;
        OwnClips = Clips;
        Clips = [];
    }

    private void NoteWeightAt(string bone, KdlNode w)
    {
        _firstWeightAt ??= new Dictionary<string, (int, int)>(StringComparer.Ordinal);
        _firstWeightAt.TryAdd(bone, (w.Line, w.Column));
    }

    // ---- resolving ----

    private InvalidDataException VariantError(string message) =>
        new(new MeshDiagnostic(File, ParentLine, ParentColumn, message).ToString());

    public static MeshFile LoadResolved(string path) => Resolve(Load(path));

    public static MeshFile ParseResolved(string text, string file) => Resolve(Parse(text, file));

    // The complete mesh: a variant on its parent read from disk, props read from theirs
    // (MeshFile.Props.cs); any other mesh as it is.
    public static MeshFile Resolve(MeshFile mesh) => ResolveAll(mesh, []);

    // The same with what isn't saved yet: live gives a file it reads (a parent, a prop, an item, theirs too) as
    // the caller has it, null: as the file is.
    public static MeshFile Resolve(MeshFile mesh, Func<string, MeshFile?>? live)
    {
        var outer = _live;
        _live = live;
        try { return Resolve(mesh); }
        finally { _live = outer; }
    }

    [ThreadStatic] private static Func<string, MeshFile?>? _live;

    private static MeshFile Read(string path) => _live?.Invoke(path) ?? LoadShared(path);

    private static MeshFile ResolveAll(MeshFile mesh, List<string> holding)
    {
        if (mesh.Parent == null) return ResolveProps(mesh, holding);
        if (mesh.ParentMesh != null) return mesh;
        var path = mesh.ParentPath!;
        if (mesh.File.Length > 0 && SamePath(path, mesh.File))
            throw mesh.VariantError($"parent `{mesh.Parent}` is this mesh itself (a cycle)");
        if (!System.IO.File.Exists(path))
            throw mesh.VariantError($"parent `{mesh.Parent}` not found ({path})");
        MeshFile parent;
        try { parent = Read(path); }
        catch (Exception e) when (e is KdlException or IOException or UnauthorizedAccessException)
        {
            throw mesh.VariantError($"parent `{mesh.Parent}` doesn't read: {e.Message}");
        }
        return ResolveWith(mesh, parent, holding);
    }

    // The variant (its own parts, as Parse or Own give them) on a parent already read (its props
    // are resolved here when they aren't yet). items: a kit's item as the caller has it (an open
    // document's unsaved edits, its own parts), by its full path; null, or null for a path: the
    // item's file (MeshFile.Kit.cs, Compose). Only an editor's view passes it: an import or an
    // export composes from the files alone.
    public static MeshFile ResolveWith(MeshFile mesh, MeshFile parent, Func<string, MeshFile?>? items = null) => ResolveWith(mesh, parent, [], items);

    private static MeshFile ResolveWith(MeshFile mesh, MeshFile parent, List<string> holding, Func<string, MeshFile?>? items = null)
    {
        if (mesh.Parent == null) throw new ArgumentException("the mesh is not a variant", nameof(mesh));
        if (parent.Parent != null)
        {
            if (mesh.File.Length > 0 && SamePath(parent.ParentPath!, mesh.File))
                throw mesh.VariantError($"parent `{mesh.Parent}` names this mesh as its parent (a cycle)");
            throw mesh.VariantError($"parent `{mesh.Parent}` is itself a variant (of `{parent.Parent}`); a variant's parent must be a mesh with its own rig (one level)");
        }
        if (!parent.IsRigged)
            throw mesh.VariantError($"parent `{mesh.Parent}` has no bones; only a rigged mesh can have variants");
        try { parent = ResolveProps(parent, mesh.File.Length > 0 ? [.. holding, System.IO.Path.GetFullPath(mesh.File)] : holding); }
        catch (InvalidDataException e)
        {
            throw mesh.VariantError($"parent `{mesh.Parent}`'s props don't resolve: {e.Message}");
        }
        try { RigImporter.BuildRig(parent, []); }
        catch (InvalidDataException e)
        {
            throw mesh.VariantError($"parent `{mesh.Parent}`'s rig doesn't build: {e.Message}");
        }

        var errors = new List<MeshDiagnostic>();
        var bones = new HashSet<string>(StringComparer.Ordinal);
        foreach (var bone in parent.Bones) bones.Add(bone.Name);
        foreach (var bone in mesh.OwnBones)
            if (!bones.Add(bone.Name))
                errors.Add(new MeshDiagnostic(mesh.File, bone.Line, bone.Column, parent.FindBone(bone.Name) >= 0
                    ? $"bone `{bone.Name}`: the parent `{mesh.Parent}` has it already (a variant adds bones, it can't change its parent's)"
                    : $"bone `{bone.Name}` is given twice"));
        foreach (var bone in mesh.OwnBones)
            if (bone.Parent == null || !bones.Contains(bone.Parent))
                errors.Add(new MeshDiagnostic(mesh.File, bone.Line, bone.Column, bone.Parent == null
                    ? $"bone `{bone.Name}` needs a parent: a bone of `{mesh.Parent}` or another of this mesh's own"
                    : $"bone `{bone.Name}` has parent `{bone.Parent}`, which is neither a bone of `{mesh.Parent}` nor one of this mesh's own"));

        // Weights name the parent's bones and its own. A kit has none of its own: its items' do, and its
        // surface is composed from the parent's and theirs (MeshFile.Kit.cs).
        Composition? composed = null;
        var kitWarnings = new List<MeshDiagnostic>();
        if (mesh.Items != null) composed = Compose(mesh, parent, bones, errors, kitWarnings, items);
        else UnknownBoneErrors(mesh, bones, errors);

        // Overrides replace the parent's bodies; they can't add one.
        if (mesh.RagdollOverrides is { } overrides)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var body in overrides.Bodies)
            {
                if (!seen.Add(body.Bone))
                    errors.Add(new MeshDiagnostic(mesh.File, body.Line, body.Column, $"bone `{body.Bone}` has two ragdoll overrides"));
                else if (!bones.Contains(body.Bone))
                    errors.Add(new MeshDiagnostic(mesh.File, body.Line, body.Column, $"ragdoll override on `{body.Bone}`: the parent `{mesh.Parent}` has no such bone"));
                else if (parent.Ragdoll?.FindBody(body.Bone) == null)
                    errors.Add(new MeshDiagnostic(mesh.File, body.Line, body.Column,
                        $"ragdoll override on `{body.Bone}`: the parent `{mesh.Parent}` has no body there (a variant overrides its parent's bodies; it can't add one)"));
            }
        }
        var clips = MergeClips(mesh, parent, errors);
        if (errors.Count > 0)
            throw new InvalidDataException(string.Join("\n", errors));

        var resolved = mesh.Copy();
        resolved.Bones = mesh.BonesOn(parent);
        resolved.Sockets = [.. parent.Sockets.Select(s => { var c = s.Clone(); c.File ??= parent.File; return c; })];
        resolved.Cameras = [.. parent.Cameras.Select(s => { var c = s.Clone(); c.File ??= parent.File; return c; })];
        resolved.PropBindings = parent.PropBindings;
        resolved.PropFiles = parent.PropFiles;
        resolved.PropsResolved = false;
        resolved.Clips = clips;
        resolved.ParentMesh = parent;
        resolved.InheritedRagdoll = parent.Ragdoll is { } inherited
            ? new MeshRagdoll
            {
                Line = inherited.Line,
                Column = inherited.Column,
                Bodies = [.. inherited.Bodies.Select(b => { var c = b.Clone(); c.File ??= parent.File; return c; })],
            }
            : null;
        resolved.Ragdoll = Merge(resolved.InheritedRagdoll, mesh.RagdollOverrides);
        resolved.Swing = MergeSwing(parent, mesh.SwingOverrides);
        resolved.Diagnostics = [.. mesh.Diagnostics];
        if (composed != null)
        {
            resolved.Vertices = composed.Vertices;
            resolved.VertexLines = composed.VertexLines;
            resolved.VertexNames = [];
            resolved.Weights = composed.Weights;
            resolved.Groups = composed.Groups;
            resolved.SharpEdges = composed.SharpEdges;
            resolved.Kit = composed.Kit;
            resolved._kitDiagnostics = kitWarnings;
            resolved.Diagnostics.AddRange(kitWarnings);
        }
        // Its own props after the parent's (MeshFile.Props.cs).
        return AppendOwnProps(resolved, mesh.File.Length > 0 ? [.. holding, System.IO.Path.GetFullPath(mesh.File)] : holding, null);
    }

    // The parent's bones, then its own.
    private List<MeshBone> BonesOn(MeshFile parent) => OwnBones.Count == 0 ? parent.Bones : [.. parent.Bones, .. OwnBones];

    // Weights on bones neither has: one error a bone, where it is first written.
    private static void UnknownBoneErrors(MeshFile mesh, HashSet<string> bones, List<MeshDiagnostic> errors)
    {
        var unknown = new Dictionary<string, int>(StringComparer.Ordinal);
        var order = new List<string>();
        var firstVertex = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var v = 0; v < mesh.Weights.Count; v++)
        {
            if (mesh.Weights[v] is not { } weights) continue;
            foreach (var w in weights)
            {
                if (bones.Contains(w.Bone)) continue;
                if (!unknown.ContainsKey(w.Bone)) order.Add(w.Bone);
                unknown[w.Bone] = unknown.GetValueOrDefault(w.Bone) + 1;
                firstVertex.TryAdd(w.Bone, v);
            }
        }
        foreach (var bone in order)
        {
            var (line, column) = mesh._firstWeightAt != null && mesh._firstWeightAt.TryGetValue(bone, out var at) ? at
                : (firstVertex[bone] < mesh.VertexLines.Count ? mesh.VertexLines[firstVertex[bone]] : 0, 0);
            var count = unknown[bone];
            errors.Add(new MeshDiagnostic(mesh.File, line, column,
                $"{count} weight{(count == 1 ? "" : "s")} name bone `{bone}`, which the parent `{mesh.Parent}` doesn't have"));
        }
    }

    // ---- own clips ----

    // The variant's clips: the parent's (their paths from the parent's file), each one the
    // variant has a clip of the same name for replaced by it in place, the variant's new names
    // after them in its file's order. A layer (over=) is on the parent's clip of that name (Base).
    // Errors at the variant's `clip` node: a name given twice, over= naming a clip the parent
    // doesn't have.
    private static List<MeshClipRef> MergeClips(MeshFile mesh, MeshFile parent, List<MeshDiagnostic> errors)
    {
        var inherited = parent.Clips.Select(c => new MeshClipRef { Name = c.Name, Path = c.Path, From = c.From ?? parent.File, Line = c.Line, Column = c.Column }).ToList();
        if (mesh.OwnClips.Count == 0) return inherited;
        var clips = new List<MeshClipRef>(inherited);
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var own in mesh.OwnClips)
        {
            void Error(string message) => errors.Add(new MeshDiagnostic(mesh.File, own.Line, own.Column, message));
            if (!names.Add(own.Name))
            {
                Error($"clip `{own.Name}` is listed twice in the variant's clips");
                continue;
            }
            if (own.Hidden)
            {
                if (clips.RemoveAll(c => c.Name == own.Name) == 0)
                    Error($"cannot hide `{own.Name}` because the parent `{mesh.Parent}` has no such clip");
                continue;
            }
            MeshClipRef? over = null;
            if (own.Over != null && (over = inherited.Find(c => c.Name == own.Over)) == null)
            {
                Error($"clip `{own.Name}` is over `{own.Over}`, which the parent `{mesh.Parent}` doesn't have ({(inherited.Count == 0 ? "it has no clips" : "its clips: " + string.Join(", ", inherited.Select(c => c.Name)))})");
                continue;
            }
            var resolved = own.Clone();
            resolved.From = null;
            resolved.Own = true;
            resolved.Base = over;
            var at = clips.FindIndex(c => c.Name == own.Name && !c.Own);
            if (at >= 0) clips[at] = resolved;
            else clips.Add(resolved);
        }
        return clips;
    }

    // A resolved variant's clip by name.
    public MeshClipRef? FindClip(string name) => Clips.Find(c => c.Name == name);

    // A clip the variant declares (a layer or a clip of its own), as opposed to its parent's.
    public bool IsOwnClip(string name) => IsResolvedVariant && FindClip(name) is { Own: true };

    public MeshFile? WithInheritedClipHidden(string name, bool hidden)
    {
        if (!IsResolvedVariant) return null;
        var alreadyHidden = OwnClips.Exists(c => c.Hidden && c.Name == name);
        if (hidden == alreadyHidden || (hidden && FindClip(name) is not { Own: false })) return null;
        var own = Copy();
        own.OwnClips = hidden
            ? [.. OwnClips, new MeshClipRef { Name = name, Hidden = true }]
            : [.. OwnClips.Where(c => !c.Hidden || c.Name != name)];
        return own.Rebased();
    }

    // The file a variant's new layer over its parent's clip goes to: `<variant name>/<clip>.anim`
    // beside the variant (as `figure.mesh` keeps `figure/idle.anim`), relative to the variant.
    public string LayerPath(string clip) =>
        $"{System.IO.Path.GetFileNameWithoutExtension(File)}/{clip}{AnimFile.Extension}";

    // The resolved variant with a layer over its parent's clip `name` (same name: it replaces it
    // in place), at LayerPath. Null when the clip is the variant's already or the parent hasn't it.
    public MeshFile? WithClipLayer(string name)
    {
        if (!IsResolvedVariant || FindClip(name) is not { Own: false } || ParentMesh!.Clips.Find(c => c.Name == name) == null) return null;
        var own = Copy();
        own.OwnClips = [.. OwnClips, new MeshClipRef { Name = name, Path = LayerPath(name), Over = name }];
        return own.Rebased();
    }

    // The resolved variant without its own clip `name` (the parent's of that name again, or none).
    // Null when it has no such clip. The clip's file is left as it is.
    public MeshFile? WithoutOwnClip(string name)
    {
        if (!IsResolvedVariant || !IsOwnClip(name)) return null;
        var own = Copy();
        own.OwnClips = [.. OwnClips.Where(c => c.Name != name)];
        return own.Rebased();
    }

    // The same variant with its clips merged again (its own clips changed; nothing else is
    // resolved again: the rest is shared).
    private MeshFile Rebased()
    {
        var errors = new List<MeshDiagnostic>();
        Clips = MergeClips(this, ParentMesh!, errors);
        if (errors.Count > 0) throw new InvalidDataException(string.Join("\n", errors));
        return this;
    }

    // The .anim files a clip is read from: a layer's file and its parent clip's, else its own.
    public IEnumerable<string> ClipFiles(MeshClipRef clip)
    {
        yield return ClipPath(clip);
        if (clip.Base is { } over) yield return ClipPath(over);
    }

    // Every clip's files (a variant's source dependencies: its layers and the parent clips under them).
    public IEnumerable<string> AllClipFiles() => Clips.SelectMany(ClipFiles);

    // A clip's .anim as the bake reads it: a layer read with the parent's clip under it
    // (AnimFile.Layered; a layer whose own file is missing: the parent's clip as it is, said in
    // diagnostics when given), else the clip's file. Throws as AnimFile.Load does (the clip, or a
    // layer's parent clip, doesn't read) and InvalidDataException for a layer with keys.
    public AnimFile LoadClip(MeshClipRef clip, List<MeshDiagnostic>? diagnostics = null)
    {
        if (clip.Base is not { } over) return AnimFile.Load(ClipPath(clip));
        var baseClip = AnimFile.Load(ClipPath(over));
        var path = ClipPath(clip);
        AnimFile? layer = null;
        if (System.IO.File.Exists(path)) layer = AnimFile.Load(path);
        else diagnostics?.Add(new MeshDiagnostic(File, clip.Line, clip.Column,
            $"clip `{clip.Name}`: its layer {clip.Path} isn't there ({path}); `{over.Name}` is played as the parent has it"));
        return AnimFile.Layered(baseClip, layer, path, clip.Name, over.Name);
    }

    // A variant's clip with the parent's clip under it as a layer with no edits yet, for the mesh
    // editor (an edit makes it a layer: MeshEditor.Variant.cs): the parent clip's keys, its edits
    // as BaseEdits, none on top. Any other clip as LoadClip reads it.
    public AnimFile LoadClipForEditing(MeshClipRef clip)
    {
        if (!IsResolvedVariant || clip.Own) return LoadClip(clip);
        return AnimFile.Layered(AnimFile.Load(ClipPath(clip)), null, ClipPath(clip), clip.Name, clip.Name);
    }

    // The `clips` block alone, as Write writes a variant's ("" for none).
    public static string ClipsText(List<MeshClipRef> clips, string newLine = "\n")
    {
        if (clips.Count == 0) return "";
        var document = new KdlDocument { NewLine = newLine };
        WriteClips(document, clips);
        return KdlWriter.Write(document);
    }

    // A variant's file text with only its `clips` block changed (the editor's save of a layer
    // made or removed): the block's lines replaced, removed (no own clips), or put in where Write
    // puts it (before the props, effects or surface; at the end of a kit without them). Every
    // other byte stays as it was, comments too.
    public static string WithClipsText(string text, List<MeshClipRef> clips, string file = "")
    {
        var document = KdlDocument.Parse(text, file);
        var block = ClipsText(clips, document.NewLine);
        var at = document.Nodes.FindIndex(n => n.Name == "clips");
        if (at >= 0)
        {
            var start = LineOffset(text, document.Nodes[at].Line);
            return string.Concat(text.AsSpan(0, start), block, text.AsSpan(NodeEnd(text, start)));
        }
        if (block.Length == 0) return text;
        var before = document.Nodes.FindIndex(n => n.Name is "props" or "effects" or "vertices" or "faces" or "edges");
        if (before >= 0)
        {
            var offset = LineOffset(text, document.Nodes[before].Line);
            return string.Concat(text.AsSpan(0, offset), block, text.AsSpan(offset));
        }
        var separator = text.Length == 0 || text.EndsWith('\n') ? "" : document.NewLine;
        return text + separator + block;
    }

    // The parent's bodies in the parent's order, each overridden one replaced.
    private static MeshRagdoll? Merge(MeshRagdoll? inherited, MeshRagdoll? overrides)
    {
        if (inherited == null) return null;
        return new MeshRagdoll
        {
            Line = inherited.Line,
            Column = inherited.Column,
            Bodies = [.. inherited.Bodies.Select(b => overrides?.FindBody(b.Bone) ?? b)],
        };
    }

    // The variant's own parts again (what Parse gives): no rig, no merged ragdoll, no parent read.
    public MeshFile Own()
    {
        if (Parent == null) return this;
        var own = Copy();
        own.Bones = [];
        own.Clips = [];
        own.Sockets = [];
        own.Cameras = [];
        own.PropBindings = [];
        own.PropFiles = [];
        own.PropsResolved = false;
        own.Ragdoll = null;
        own.Swing = null;
        own.ParentMesh = null;
        own.InheritedRagdoll = null;
        // A kit owns no surface: the composed one goes, with what composing it said.
        if (Items != null)
        {
            own.Vertices = [];
            own.VertexLines = [];
            own.VertexNames = [];
            own.Weights = [];
            own.Groups = [];
            own.SharpEdges = [];
            own.Kit = null;
            if (_kitDiagnostics is { Count: > 0 } said) own.Diagnostics = [.. Diagnostics.Where(d => !said.Contains(d))];
            own._kitDiagnostics = null;
        }
        return own;
    }

    // The same variant on another reading of its parent (the parent changed on disk, or the one an
    // editor has with unsaved edits); a kit's items are read again too (one of them changed), or
    // taken as `items` gives them (ResolveWith).
    public MeshFile Rebase(MeshFile parent, Func<string, MeshFile?>? items = null) => ResolveWith(Own(), parent, items);

    // ---- ragdoll overrides (a resolved variant) ----

    // The overrides as given, the merged ragdoll made again.
    public MeshFile WithRagdollOverrides(MeshRagdoll? overrides)
    {
        if (!IsResolvedVariant) throw new InvalidOperationException("only a resolved variant has ragdoll overrides");
        if (overrides is { Bodies.Count: 0 }) overrides = null;
        var mesh = Copy();
        mesh.RagdollOverrides = overrides;
        mesh.Ragdoll = Merge(InheritedRagdoll, overrides);
        return mesh;
    }

    // The bone's body back to the parent's (Revert to parent).
    public MeshFile WithoutOverride(string bone) =>
        IsOverridden(bone) ? WithRagdollOverrides(RagdollOverrides!.WithoutBody(bone)) : this;

    // An edit of the merged ragdoll as overrides: a body already overridden stays so (with its
    // new values), a body whose values changed becomes one. Bodies can't be added (a body on a
    // bone without a parent body is dropped) or removed (a body left out keeps what it had).
    private MeshFile WithMergedRagdoll(MeshRagdoll? next)
    {
        if (InheritedRagdoll is not { } inherited) return Copy();
        var previous = Ragdoll;
        var bodies = new List<MeshRagdollBody>();
        foreach (var current in RagdollOverrides?.Bodies ?? [])
        {
            var edited = next?.FindBody(current.Bone) ?? current;
            bodies.Add(ReferenceEquals(edited, current) ? current : AsOverride(edited));
        }
        foreach (var body in inherited.Bodies)
        {
            if (bodies.Exists(b => b.Bone == body.Bone)) continue;
            if (next?.FindBody(body.Bone) is not { } edited) continue;
            var shown = previous?.FindBody(body.Bone) ?? body;
            if (ReferenceEquals(edited, shown) || edited.SameAs(shown)) continue;
            bodies.Add(AsOverride(edited));
        }
        return WithRagdollOverrides(bodies.Count > 0
            ? new MeshRagdoll { Line = RagdollOverrides?.Line ?? 0, Column = RagdollOverrides?.Column ?? 0, Bodies = bodies }
            : null);
    }

    // A body as the variant's own (an edited copy of an inherited one no longer points at the
    // parent's file and lines).
    private static MeshRagdollBody AsOverride(MeshRagdollBody body)
    {
        if (body.File == null) return body;
        var own = body.Clone();
        own.File = null;
        own.Line = own.Column = own.JointLine = own.JointColumn = 0;
        return own;
    }
}
