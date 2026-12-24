//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A mesh kit in the native mesh editor (MeshFile.Kit.cs: a variant that wears items and has
//  no surface of its own). It opens as any variant does, showing the composed result: the body
//  without the faces hidden under the items (kept, and shown while the items over them are
//  hidden: MeshFile.Kit.cs, "The editor's composition"), then the items, on the parent's bones, clips (View
//  and Animate play them) and ragdoll (Ragdoll mode edits the kit's overrides).
//
//  The kit's own props (its file's `props`) are edited at the Bind Pose (Animate) as a
//  variant's are (MeshEditor.Rest.cs): added, placed, scaled, bound and removed.
//
//  The kit's own surface is not edited: it is the body's and the items'. The modes that edit a
//  surface (the select modes 1 / 2 / 3 with their operators and the knife, UV paint 4, weight
//  paint 5) edit the body in the kit, or the active item or prop (MeshEditor.KitBody.cs), the
//  kit itself staying in View; leaving Animate or Ragdoll goes to View. So the kit is never in a
//  state where something changes its own surface, and its document refuses surface edits on top
//  of that (MeshDocument.RefuseKitEdit): a save writes `parent`, `palette`, the ragdoll
//  overrides and `items`, nothing else.
//
//  The outliner's MESH section lists the items after the parent, each with Open; the inspector
//  starts with a KIT section (the body, the items, the hidden faces).
//
//  Script verb (agents, tests; the same handlers the rows run):
//    meshkit info (also its props: its own with bind, offset and scale, then the inherited ones) |
//        open <item name|index> (an item's file name without `.mesh` or its path as
//        the kit writes it, any case; or its index from 0) |
//    meshkit expect kit|notkit | items <n> | hidden <n> | faces <n> | vertices <n> | triangles <n>
//        (the composed surface's counts as the import has them; hidden: the body's faces left
//        out under the items) | revealed <n> (of those, drawn now: the items over them hidden;
//        the editor keeps them, MeshFile.Kit.cs "The editor's composition") |
//        item <name|index> edited|file (composed from the item document's unsaved edits, or from
//        its file) | item <name|index> center <x> <y> <z> [tolerance] (the middle of the item's
//        bounds in the composed surface, metres; tolerance 0.001)
//    info lists each item's bounds and whether it was taken as edited.
//    meshkit context | expect context drawn|notdrawn|posed|rest | body kit|item|none |
//        omits <item>|none | props <n> | triangles <n>: from an item or the body nested in a kit,
//        what the kit drew around it last frame (MeshEditor.KitContext.cs).
//    meshkit expect editing body|none|<part>: what of the kit is edited (MeshEditor.KitBody.cs).
//
//  The composed surface is the items as the editor has them: an item edited in an editor nested
//  here and closed unsaved is shown so (MeshDocument.TakeOpenSources); the export composes
//  the files.
//

using System.Globalization;
using System.Numerics;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor
{
    private bool IsKit => _document.Source.IsKit;

    // The kit's own painting or weighting asked from inside (a remembered mode, a mode ended):
    // never; what a person asks goes to the body first (MeshEditor.KitBody.cs).
    private bool RefuseKit(MeshEditorMode mode) => IsKit && MeshEditorModes.EditsSurface(mode);

    // Each frame: a kit is never left in a mode that edits the surface (the mode after Animate
    // or Ragdoll ends, a remembered one from before the file became a kit): View instead.
    private void HoldKitMode()
    {
        if (IsKit && !IsViewing && MeshEditorModes.EditsSurface(CurrentMode)) EnterView();
    }

    private void OpenItem(int index)
    {
        if (_document is SkinnedMeshDocument skinned) skinned.OpenItem(index);
    }

    // The kit's composition at the top of the inspector: what it is made of, where it is edited.
    private void KitInspectorUI()
    {
        if (!IsKit) return;
        using (EditorInspector.BeginSection("KIT"))
        {
            if (EditorInspector.IsSectionCollapsed) return;
            var primary = EditorStyle.Text.Primary;
            var secondary = EditorStyle.Text.Secondary with { Overflow = TextOverflow.Wrap };
            var source = _document.Source;
            using (EditorInspector.BeginProperty("Body")) UI.Text(ParentName, primary);
            using (EditorInspector.BeginProperty("Items"))
                UI.Text(source.Items!.Items.Count == 0 ? "none" : string.Join(", ", source.Items.Items.Select(i => Path.GetFileNameWithoutExtension(i.Path))), primary with { Overflow = TextOverflow.Wrap });
            if (source.Kit is { } kit)
                using (EditorInspector.BeginProperty("Hidden faces"))
                    UI.Text(source.Items.Cover ? $"{kit.HiddenFaceCount:N0} of the body's {kit.HiddenParentFaces.Length:N0}" : "none (cover off)", primary);
            using (EditorInspector.BeginProperty(""))
                UI.Text("The surface is the body's and the items': 1 / 2 / 3, 4 and 5 edit the body here (or the selected item or prop); Tab or View comes back.", secondary);
        }
    }

    // ---- script verb ----

    private static bool _kitVerbRegistered;

    private void RegisterKitVerb()
    {
        if (_kitVerbRegistered) return;
        _kitVerbRegistered = true;
        EditorAutomation.RegisterVerb("meshkit", RunKitVerb);
    }

    private const string KitUsage = "meshkit: info | open <item name|index> | expect kit|notkit | expect items <n> | expect hidden <n> | expect revealed <n> | " +
        "expect faces <n> | expect vertices <n> | expect triangles <n> | expect item <name|index> edited|file | " +
        "expect item <name|index> center <x> <y> <z> [tolerance] | context | " +
        "expect context drawn|notdrawn|posed|rest | expect context body kit|item|none | expect context omits <item>|none | " +
        "expect context props <n> | expect context triangles <n> | parts | select <part>|none [add] | selectall | hide <part> | show <part> | " +
        "hideselected | showall | tab | hover row|eye|part <part> | expect selected <part>|none [active] | expect hidden|shown <part> | expect hiddencount <n> | " +
        "expect editing body|none|<part>";

    private static string? RunKitVerb(string[] args)
    {
        // The editor the variant verb serves (the one open): kits are variants.
        var editor = _variantEditor;
        if (editor == null || Workspace.ActiveEditor != editor) return "meshkit: no mesh editor is open (open a .mesh)";
        if (args.Length < 2) return KitUsage;
        var document = editor._document;
        if (IsKitPartVerb(args)) return editor.RunKitPartVerb(args);
        switch (args[1].ToLowerInvariant())
        {
            case "info":
                Log.Info("meshkit: " + editor.KitText());
                return null;
            case "context":
                Log.Info("meshkit: context: " + editor.KitContextText());
                return null;
            case "open":
            {
                if (args.Length < 3) return KitUsage;
                if (document is not SkinnedMeshDocument skinned || !document.Source.IsKit) return "meshkit: open: the mesh isn't a kit";
                var index = editor.FindItem(args[2]);
                if (index < 0) return $"meshkit: open: no item `{args[2]}` ({string.Join(", ", document.Source.Items!.Items.Select(i => i.Path))})";
                if (!skinned.OpenItem(index)) return $"meshkit: open: no document for item `{args[2]}` in the project";
                EditorAutomation.Insert("frames 4");
                return null;
            }
            case "expect" when args.Length > 2 && args[2].Equals("context", StringComparison.OrdinalIgnoreCase):
                return editor.ExpectKitContext(args);
            case "expect":
                return editor.ExpectKit(args);
        }
        return KitUsage;
    }

    // An item by its index (from 0), its file name without the extension or its path as written.
    private int FindItem(string text)
    {
        var items = _document.Source.Items?.Items;
        if (items == null) return -1;
        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
            return (uint)index < (uint)items.Count ? index : -1;
        var at = items.FindIndex(i => i.Path.Equals(text, StringComparison.OrdinalIgnoreCase));
        return at >= 0 ? at : items.FindIndex(i => Path.GetFileNameWithoutExtension(i.Path).Equals(text, StringComparison.OrdinalIgnoreCase));
    }

    // The body's faces under the items drawn now (the hide set's).
    private int Revealed(MeshKit kit) => MeshKitPart.Revealed(kit, MeshKitHidden.For(Document.Name).IsHidden);

    private static int TriangleCount(MeshFile source, int firstFace = 0, int count = int.MaxValue)
    {
        var triangles = 0;
        var f = 0;
        foreach (var face in source.Faces)
        {
            if (f >= firstFace && f - firstFace < count) triangles += Math.Max(0, face.Vertices.Length - 2);
            f++;
        }
        return triangles;
    }

    private string KitText()
    {
        var source = _document.Source;
        if (!source.IsKit) return $"{Document.Name}: not a kit";
        if (source.Kit is not { } kit) return $"{Document.Name}: a kit of {source.Parent} (unresolved: {_document.SourceError})";
        var hiddenTriangles = 0;
        var parentTriangles = 0;
        {
            var f = 0;
            foreach (var face in source.ParentMesh!.Faces)
            {
                var triangles = Math.Max(0, face.Vertices.Length - 2);
                parentTriangles += triangles;
                if (kit.HiddenParentFaces[f++]) hiddenTriangles += triangles;
            }
        }
        var coveredTriangles = 0;
        foreach (var f in kit.CoveredFaces) coveredTriangles += TriangleCount(source, f, 1);
        var items = new List<string>();
        for (var i = 0; i < kit.Items.Length; i++)
        {
            var (min, max) = ItemBounds(source, kit, i);
            items.Add(string.Create(CultureInfo.InvariantCulture,
                $"{Path.GetFileNameWithoutExtension(kit.ItemFiles[i])} ({kit.Items[i].Vertices.Count} vertices from {kit.ItemFirstVertex[i]}, {kit.ItemFaceCounts[i]} faces from {kit.ItemFirstFace[i]}, {TriangleCount(source, kit.ItemFirstFace[i], kit.ItemFaceCounts[i])} triangles, bounds {Vec(min)}..{Vec(max)}, {(ItemEdited(kit, i) ? "as edited (unsaved)" : "its file")})"));
        }
        var cover = source.Items!.Cover
            ? FormattableString.Invariant($"margin {kit.Margin:0.####} m{(source.Items.Margin == null ? " (default)" : "")}")
            : "cover off";
        return string.Join("", [
            $"{Document.Name}: kit of {source.Parent} wearing {kit.Items.Length} item{(kit.Items.Length == 1 ? "" : "s")}: {(items.Count > 0 ? string.Join(", ", items) : "none")}; ",
            FormattableString.Invariant($"composed {source.Vertices.Count - kit.CoveredOnlyVertices} vertices, {source.FaceCount - kit.CoveredFaces.Length} faces, {TriangleCount(source) - coveredTriangles} triangles; "),
            FormattableString.Invariant($"body {kit.ParentVertexCount - kit.CoveredOnlyVertices} of {source.ParentMesh.Vertices.Count} vertices, {kit.ParentFaceCount - kit.CoveredFaces.Length} of {kit.HiddenParentFaces.Length} faces, "),
            FormattableString.Invariant($"{parentTriangles - hiddenTriangles} of {parentTriangles} triangles; hidden {kit.HiddenFaceCount} faces ({hiddenTriangles} triangles), "),
            kit.KeepsCovered ? FormattableString.Invariant($"kept for the editor ({kit.CoveredOnlyVertices} vertices more), {Revealed(kit)} drawn now (their items hidden), ") : "",
            cover,
            $"; overrides: {(source.RagdollOverrides is { } o ? string.Join(", ", o.Bodies.Select(b => b.Bone)) : "none")}",
            $"; props: {PropsText(source)}",
        ]);
    }

    // A variant's props for `meshkit info`: its own (bind, offset, scale, clip), then the inherited ones.
    private static string PropsText(MeshFile source)
    {
        var own = source.Props.Select(p => $"{p.Name} ({p.Path} on {(p.Socket != null ? "socket " + p.Socket : p.Bone)}" +
            (p.HasOffset ? $" offset {Vec(p.Position)} {Vec(p.Rotation)}" : "") +
            (p.HasScale ? FormattableString.Invariant($" scale {p.Scale:0.####}") : "") +
            (p.Clip != null ? $" clip {p.Clip}" : "") + ")").ToList();
        var inherited = source.PropBindings.Take(source.InheritedPropCount).Where(b => b.Parent < 0)
            .Select(b => $"{b.Name} ({Path.GetFileName(b.DeclaredIn)}'s{(b.Clip != null ? $", clip {b.Clip}" : "")})").ToList();
        if (own.Count == 0 && inherited.Count == 0) return "none";
        return $"own {(own.Count > 0 ? string.Join(", ", own) : "none")}; inherited {(inherited.Count > 0 ? string.Join(", ", inherited) : "none")}";
    }

    // Item i's vertices in the composed surface: their bounds.
    private static (Vector3 Min, Vector3 Max) ItemBounds(MeshFile source, MeshKit kit, int i)
    {
        var first = kit.ItemFirstVertex[i];
        var count = kit.Items[i].Vertices.Count;
        if (count == 0) return (Vector3.Zero, Vector3.Zero);
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        for (var v = first; v < first + count && v < source.Vertices.Count; v++)
        {
            min = Vector3.Min(min, source.Vertices[v]);
            max = Vector3.Max(max, source.Vertices[v]);
        }
        return (min, max);
    }

    // Item i was composed from its document's unsaved edits, not its file.
    private static bool ItemEdited(MeshKit kit, int i) =>
        MeshPropImports.FindDocument(kit.ItemFiles[i]) is MeshDocument { IsModified: true } document &&
        ReferenceEquals(document.Source.Vertices, kit.Items[i].Vertices);

    private string? ExpectKit(string[] args)
    {
        if (args.Length < 3) return KitUsage;
        var source = _document.Source;
        var what = args[2].ToLowerInvariant();
        switch (what)
        {
            case "kit":
                return source.IsResolvedKit ? null : $"meshkit: expected {Document.Name} to be a resolved kit";
            case "notkit":
                return !source.IsKit ? null : $"meshkit: expected {Document.Name} not to be a kit";
            case "item":
                return ExpectItem(args);
        }
        if (args.Length < 4 || !int.TryParse(args[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) return KitUsage;
        if (source.Kit is not { } kit) return $"meshkit: expect {what}: {Document.Name} isn't a resolved kit";
        int have;
        switch (what)
        {
            case "items": have = kit.Items.Length; break;
            case "hidden": have = kit.HiddenFaceCount; break;
            case "revealed": have = Revealed(kit); break;
            case "faces": have = source.FaceCount - kit.CoveredFaces.Length; break;
            case "vertices": have = source.Vertices.Count - kit.CoveredOnlyVertices; break;
            case "triangles":
                have = TriangleCount(source);
                foreach (var f in kit.CoveredFaces) have -= TriangleCount(source, f, 1);
                break;
            default: return KitUsage;
        }
        return have == n ? null : $"meshkit: expected {what} {n}, is {have} ({KitText()})";
    }

    // meshkit expect item <name|index> edited|file | center <x> <y> <z> [tolerance]
    private string? ExpectItem(string[] args)
    {
        if (args.Length < 5) return KitUsage;
        var source = _document.Source;
        if (source.Kit is not { } kit) return $"meshkit: expect item: {Document.Name} isn't a resolved kit";
        var index = FindItem(args[3]);
        if (index < 0) return $"meshkit: expect item: no item `{args[3]}`";
        var name = Path.GetFileNameWithoutExtension(kit.ItemFiles[index]);
        switch (args[4].ToLowerInvariant())
        {
            case "edited":
                return ItemEdited(kit, index) ? null : $"meshkit: expected item {name} composed as edited (unsaved), it is its file's";
            case "file":
                return !ItemEdited(kit, index) ? null : $"meshkit: expected item {name} composed from its file, it is as edited (unsaved)";
            case "center":
            {
                if (args.Length < 8) return KitUsage;
                var at = new float[4];
                at[3] = 0.001f;
                for (var k = 0; k < 4 && 5 + k < args.Length; k++)
                    if (!float.TryParse(args[5 + k], NumberStyles.Float, CultureInfo.InvariantCulture, out at[k])) return KitUsage;
                var (min, max) = ItemBounds(source, kit, index);
                var center = (min + max) * 0.5f;
                var expected = new Vector3(at[0], at[1], at[2]);
                return Vector3.Distance(center, expected) <= at[3] ? null
                    : string.Create(CultureInfo.InvariantCulture, $"meshkit: expected item {name}'s center {Vec(expected)} (within {at[3]}), it is {Vec(center)}");
            }
        }
        return KitUsage;
    }
}
