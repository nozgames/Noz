//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A mesh variant in the native mesh editor (MeshFile.Variant.cs: a `.mesh` that names a
//  parent and owns only its surface). It opens as any rigged mesh does, showing the whole result:
//  its own surface on the parent's rig, the parent's clips with their edits and its own clips
//  (MeshFile.Variant.cs "own clips"), the parent's ragdoll with the variant's overrides. Its own
//  parts (geometry, UV paint, weight paint) edit as on any mesh. The bones are read-only (there
//  are no rig edits anyway), and so are the parent's clips as the parent has them: in Animate (6)
//  an edit of one (R / G, Alt+R / Alt+G, a paste, a retime, a delete) goes into the variant's
//  layer over it, made by the first edit in that edit's undo step (`clip <name> "<variant>/<name>.anim"
//  over=<name>`, the line and the layer's file written at save), with a note in the view: the
//  clip is now adjusted for this variant only, the parent's is unchanged. The timeline shows the
//  layer's edits (the parent's keys and edits are its base); C compares with and without them,
//  so against the parent's clip. The outliner tags a clip `parent`, `adjusted` or `own`; an
//  adjusted clip's row menu has Remove adjustments (the line goes at save; the layer's file stays
//  on disk, said in the log). Ragdoll (7): editing a body makes an override, Revert to parent
//  takes it away (MeshEditor.Ragdoll.cs). The parent changing on disk (a save of it in the
//  editor too) brings its new rig, clips and ragdoll in (MeshDocument.OnSourceDependencyChanged),
//  and so does the parent edited in an editor nested here and closed unsaved (its surface under
//  the Body switch, its rig and ragdoll; MeshDocument.TakeOpenSources). The parent's unsaved
//  clip edits are its document's, not its Source's: the variant shows them as the base of its
//  clips (MeshPose.BaseEditsFor).
//
//  Script verb (agents, tests; the same handlers the inspector's buttons run):
//    meshvariant new [name] (a variant of the open rigged mesh, beside it; then it opens) |
//        parent (open the parent) | info (also what it is resolved on, its clips and which are
//        its own, and the drawn body's bounds)
//    meshvariant clip adjust <name> (the layer over the parent's clip, no edit yet) |
//        clip remove <name> (Remove adjustments, or a clip of its own) | clips (list, tagged)
//    meshvariant expect variant|notvariant | parent <name> | open <name> | overrides <n> |
//        body off|full|worn | resolved edited|file (on the parent document's unsaved edits, or
//        on its file) | clip <name> parent|adjusted|own
//

using System.Globalization;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor
{
    private static partial class WidgetIds
    {
        public static partial WidgetId VariantOpenParent { get; }
        public static partial WidgetId RagdollRevert { get; }
        public static partial WidgetId OwnClipMenu { get; }
        public static partial WidgetId RestoreClip { get; }
    }

    private bool IsVariant => _document.Source.IsResolvedVariant;

    private string ParentName => _document.Source.Parent is { } parent ? Path.GetFileNameWithoutExtension(parent) : "";

    // A clip edit refused: a take or LIVE (a variant's clips take edits: into its layer).
    private bool RefuseClipEdits()
    {
        if (ClipEditsRefusal() is not { } refusal) return false;
        _lastAnim = "refused: " + MeshRigKeys.OneLine(refusal);
        Log.Info("animate: " + _lastAnim);
        return true;
    }

    // Why the clip shown takes no keys, in a person's words (null: it does): G / R's note
    // (MeshEditor.RigKeys.cs). LIVE poses the mesh, not the clip; a take is a recording, never
    // the mesh's clip.
    private string? ClipEditsRefusal() =>
        IsLive ? $"LIVE is on{MeshRigKeys.NoteBreak}the pose shown is the stream's, not the clip's"
        : _pose.Clip is { IsTake: true } take ? $"{take.Name} is a take (a recording){MeshRigKeys.NoteBreak}not one of the mesh's clips"
        : null;

    // The variant's names for the note and the outliner.
    private string VariantName => Path.GetFileNameWithoutExtension(_document.Path);

    // A variant's first edit of its parent's clip (inherited): its layer over it, made in the
    // edit's undo step (the caller recorded it), and the note in the view saying what that means.
    private void AdjustOnEdit(MeshPoseClip clip)
    {
        if (!IsVariant || clip.Kind != MeshClipKind.Inherited) return;
        if (!_document.AdjustClip(clip.Name)) return;
        var note = MeshRigKeys.AdjustedNote(clip.Name, VariantName, ParentName);
        KeyNote(note);
        Log.Info($"animate: {MeshRigKeys.OneLine(note)} (clip {clip.Name} \"{_document.Source.LayerPath(clip.Name)}\" over={clip.Name}, written at save)");
    }

    // A variant's own clip taken out (Remove adjustments on a layer; also a clip of its own): the
    // `clip` line goes at save, the parent's clip plays again; its .anim is left on disk (said).
    private bool RemoveOwnClip(string name)
    {
        if (!IsVariant || !_document.Source.IsOwnClip(name)) return false;
        var reference = _document.Source.FindClip(name)!;
        var path = _document.Source.ClipPath(reference);
        Undo.Record(_document);
        if (!_document.RemoveOwnClip(name)) return false;
        _seenClipEdits = _document.ClipEditsRevision;
        _pose.Invalidate();
        _lastAnim = reference.IsLayer
            ? $"{name}: adjustments removed ({ParentName}'s {name} again)"
            : $"{name}: {VariantName}'s own clip removed{(_document.Source.FindClip(name) != null ? $" ({ParentName}'s {name} again)" : "")}";
        Log.Info($"animate: {_lastAnim}; its file {reference.Path} is left as it is{(File.Exists(path) ? "" : " (not written yet)")}");
        return true;
    }

    private bool HideInheritedClip(string name, bool hidden)
    {
        if (!IsVariant) return false;
        Undo.Record(_document);
        if (!_document.SetInheritedClipHidden(name, hidden)) return false;
        _pose.Invalidate();
        return true;
    }

    private void RestoreClipHeader()
    {
        if (EditorOutliner.HeaderButton(WidgetIds.RestoreClip, EditorAssets.Sprites.IconAdd))
            UI.OpenPopupMenu(WidgetIds.OwnClipMenu, [.. _document.Source.OwnClips.Where(c => c.Hidden)
                .Select(c => PopupMenuItem.Item("Restore " + c.Name, () => HideInheritedClip(c.Name, false)))],
                EditorStyle.ContextMenu.Style);
    }

    // An adjusted clip's row menu (a variant's own clip: Remove clip).
    private void OwnClipMenu(string name, bool adjusted)
    {
        UI.OpenPopupMenu(WidgetIds.OwnClipMenu,
        [
            PopupMenuItem.Item(adjusted ? "Remove adjustments" : "Remove clip", () => RemoveOwnClip(name), icon: EditorAssets.Sprites.IconDelete),
        ], EditorStyle.ContextMenu.Style);
    }

    // A clip's tag in the outliner and `state`: a variant's clip is its parent's (inherited),
    // adjusted (its layer over the parent's), or its own; a body's clips are its own.
    private static string ClipKindWord(MeshPoseClip clip) => clip.Kind switch
    {
        MeshClipKind.Inherited => "parent",
        MeshClipKind.Adjusted => "adjusted",
        _ => "own",
    };

    // The note over a variant's clip in Animate's inspector, with the button that opens the parent.
    private void ClipLayerNoteUI(MeshPoseClip clip)
    {
        var over = clip.BaseName ?? clip.Name;
        VariantNoteUI(clip.Kind switch
        {
            MeshClipKind.Inherited => $"{ParentName}'s; an edit adjusts it",
            MeshClipKind.Adjusted => $"adjusted over {ParentName}'s {over}",
            _ => "a clip of its own",
        });
    }

    private void OpenParent()
    {
        // A kit's body: edited in the kit, in its last mode (MeshEditor.KitBody.cs).
        if (IsKit)
        {
            OpenPartToEdit(MeshKitPart.Body, null);
            return;
        }
        if (_document is SkinnedMeshDocument skinned) skinned.OpenParent();
    }

    // The note an inherited part shows in a variant, with the button that opens the parent.
    private void VariantNoteUI(string note)
    {
        using (EditorInspector.BeginProperty("Variant"))
            UI.Text(note, EditorStyle.Text.Secondary);
        using (EditorInspector.BeginProperty(""))
            if (UI.Button(WidgetIds.VariantOpenParent, "Open parent", EditorStyle.Button.Secondary)) OpenParent();
        EditorInspector.Tooltip(WidgetIds.VariantOpenParent, $"Open {ParentName}, whose bones, clips and ragdoll this variant uses");
    }

    // A variant's body: overridden (with Revert to parent) or inherited.
    private void OverrideUI(string bone)
    {
        if (_document.Source.IsOverridden(bone))
        {
            using (EditorInspector.BeginProperty("Body"))
                UI.Text("override", EditorStyle.Text.Primary with { Color = MeshRagdollOverlay.OverrideLine });
            using (EditorInspector.BeginProperty(""))
                if (UI.Button(WidgetIds.RagdollRevert, "Revert to parent", EditorStyle.Button.Secondary)) RevertRagdollBody(bone);
            EditorInspector.Tooltip(WidgetIds.RagdollRevert, $"Take the override away: {ParentName}'s body again");
        }
        else
            using (EditorInspector.BeginProperty("Body"))
                UI.Text("inherited (an edit overrides it)", EditorStyle.Text.Secondary);
    }

    // ---- script verb ----

    private static MeshEditor? _variantEditor;
    private static bool _variantVerbRegistered;

    private void RegisterVariantVerb()
    {
        _variantEditor = this;
        if (_variantVerbRegistered) return;
        _variantVerbRegistered = true;
        EditorAutomation.RegisterVerb("meshvariant", RunVariantVerb);
    }

    private const string VariantUsage = "meshvariant: new [name] | parent | info | body off|full|worn | clip adjust|remove|hide|restore <name> | clips | expect variant|notvariant | " +
        "expect parent <name> | expect open <name> | expect overrides <n> | expect body off|full|worn | expect resolved edited|file | expect clip <name> parent|adjusted|own";

    private static string? RunVariantVerb(string[] args)
    {
        var editor = _variantEditor;
        if (editor == null || Workspace.ActiveEditor != editor) return "meshvariant: no mesh editor is open (open a .mesh)";
        if (args.Length < 2) return VariantUsage;
        var document = editor._document;
        switch (args[1].ToLowerInvariant())
        {
            case "new":
            {
                if (document is not SkinnedMeshDocument skinned) return "meshvariant: new: the mesh has no rig";
                var created = skinned.CreateVariant(args.Length > 2 ? args[2] : null);
                if (created == null) return "meshvariant: new: refused (see the log)";
                Workspace.BeginEditNextFrame(created);
                EditorAutomation.Insert("frames 4");
                return null;
            }
            case "parent":
                if (document is not SkinnedMeshDocument { VariantParentPath: not null } variant) return "meshvariant: parent: the mesh isn't a variant";
                if (!variant.OpenParent()) return "meshvariant: parent: no parent document";
                EditorAutomation.Insert("frames 4");
                return null;
            case "info":
                Log.Info("meshvariant: " + editor.VariantText());
                return null;
            // The parent's surface under this variant's (MeshEditor.Body.cs); drawn from the
            // next frame.
            case "body":
            {
                if (args.Length < 3 || MeshBodyViews.Parse(args[2]) is not { } view) return VariantUsage;
                if (!editor.SetBodyView(view)) return $"meshvariant: body: {document.Name} is not a variant with a surface of its own (see the log)";
                EditorAutomation.Insert("frames 2");
                return null;
            }
            case "clips":
                Log.Info("meshvariant: clips " + editor.ClipsText());
                return null;
            case "clip":
            {
                if (args.Length < 4) return VariantUsage;
                if (!editor.IsVariant) return $"meshvariant: clip: {document.Name} isn't a variant";
                var name = args[3];
                switch (args[2].ToLowerInvariant())
                {
                    case "adjust":
                    {
                        var clip = editor._pose.Clips.FirstOrDefault(c => c.Name == name);
                        if (clip == null) return $"meshvariant: clip adjust: no clip `{name}`";
                        if (clip.Kind != MeshClipKind.Inherited) return $"meshvariant: clip adjust: `{name}` is {ClipKindWord(clip)} already";
                        Undo.Record(document);
                        editor.AdjustOnEdit(clip);
                        editor._pose.Invalidate();
                        EditorAutomation.Insert("frames 2");
                        return null;
                    }
                    case "hide":
                    case "restore":
                        if (!editor.HideInheritedClip(name, args[2].Equals("hide", StringComparison.OrdinalIgnoreCase))) return $"meshvariant: cannot change visibility of `{name}`";
                        EditorAutomation.Insert("frames 2");
                        return null;
                    case "remove":
                        if (!editor.RemoveOwnClip(name)) return $"meshvariant: clip remove: `{name}` isn't one of {document.Name}'s own clips";
                        EditorAutomation.Insert("frames 2");
                        return null;
                }
                return VariantUsage;
            }
            case "expect":
                return editor.ExpectVariant(args);
        }
        return VariantUsage;
    }

    // `idle (adjusted), walk (parent), shaman_idle (own)`: the clips as the editor shows them.
    private string ClipsText() =>
        string.Join(", ", _pose.Clips.Where(c => !c.IsTake).Select(c => $"{c.Name} ({ClipKindWord(c)}{(c.Kind == MeshClipKind.Adjusted && c.BaseName != c.Name ? " over " + c.BaseName : "")})"));

    private string VariantText()
    {
        var source = _document.Source;
        if (!source.IsVariant) return $"{Document.Name}: not a variant";
        return string.Create(CultureInfo.InvariantCulture,
            $"{Document.Name}: variant of {source.Parent}{(source.IsResolvedVariant ? "" : " (unresolved)")}, {source.Vertices.Count} vertices, {source.FaceCount} faces, " +
            $"{source.Bones.Count} bones, {source.Clips.Count} clips ({string.Join(", ", source.Clips.Select(c => c.Name + (c.IsLayer ? $" adjusted over {c.Base!.Name}" : c.Own ? " own" : "")))}), " +
            $"{source.Ragdoll?.Bodies.Count ?? 0} bodies, overrides: {(source.RagdollOverrides is { } o ? string.Join(", ", o.Bodies.Select(b => b.Bone)) : "none")}, " +
            $"resolved on {(ParentEdited() ? "the parent as edited (unsaved)" : "the parent's file")}") +
            (source.IsKit ? "" : "; " + BodyText());
    }

    // The variant is resolved on its parent document's unsaved edits (MeshDocument.TakeOpenSources).
    private bool ParentEdited() =>
        _document.Source.ParentMesh is { } parent && MeshPropImports.FindDocument(parent.File) is MeshDocument { IsModified: true } document &&
        ReferenceEquals(document.Source, parent);

    private string? ExpectVariant(string[] args)
    {
        if (args.Length < 3) return VariantUsage;
        var source = _document.Source;
        switch (args[2].ToLowerInvariant())
        {
            case "variant":
                return source.IsResolvedVariant ? null : $"meshvariant: expected {Document.Name} to be a resolved variant";
            case "notvariant":
                return !source.IsVariant ? null : $"meshvariant: expected {Document.Name} not to be a variant";
            case "parent":
                if (args.Length < 4) return VariantUsage;
                return ParentName.Equals(args[3], StringComparison.OrdinalIgnoreCase) ? null : $"meshvariant: expected parent {args[3]}, is {(ParentName.Length > 0 ? ParentName : "none")}";
            case "open":
                if (args.Length < 4) return VariantUsage;
                return Workspace.ActiveEditor?.Document.Name.Equals(args[3], StringComparison.OrdinalIgnoreCase) == true
                    ? null : $"meshvariant: expected {args[3]} open, is {Workspace.ActiveEditor?.Document.Name ?? "none"}";
            case "overrides":
            {
                if (args.Length < 4 || !int.TryParse(args[3], out var n)) return VariantUsage;
                var have = source.RagdollOverrides?.Bodies.Count ?? 0;
                return have == n ? null : $"meshvariant: expected {n} overrides, has {have}";
            }
            // Resolved on the parent document's unsaved edits (edited) or on its file.
            case "resolved":
                if (args.Length < 4) return VariantUsage;
                return args[3].ToLowerInvariant() switch
                {
                    "edited" => ParentEdited() ? null : $"meshvariant: expected {Document.Name} resolved on its parent as edited (unsaved), it is on the file",
                    "file" => !ParentEdited() ? null : $"meshvariant: expected {Document.Name} resolved on its parent's file, it is on the parent as edited (unsaved)",
                    _ => VariantUsage,
                };
            // A clip's kind as the editor shows it (the pose's list: unsaved changes too).
            case "clip":
            {
                if (args.Length < 5) return VariantUsage;
                var clip = _pose.Clips.FirstOrDefault(c => c.Name == args[3]);
                if (clip == null) return $"meshvariant: expected a clip `{args[3]}`, there is none ({string.Join(", ", _pose.Clips.Select(c => c.Name))})";
                var want = args[4].ToLowerInvariant();
                if (want is not ("parent" or "adjusted" or "own")) return VariantUsage;
                return ClipKindWord(clip) == want ? null : $"meshvariant: expected clip {clip.Name} {want}, is {ClipKindWord(clip)}";
            }
            // The Body switch, and for full / worn that the body is drawn in that state.
            case "body":
            {
                if (args.Length < 4 || MeshBodyViews.Parse(args[3]) is not { } view) return VariantUsage;
                if (BodyView != view) return $"meshvariant: expected body {MeshBodyViews.Name(view)}, is {MeshBodyViews.Name(BodyView)}";
                return _body.Shown == view ? null : $"meshvariant: body {MeshBodyViews.Name(view)} is chosen but not drawn ({BodyText()})";
            }
        }
        return VariantUsage;
    }
}
