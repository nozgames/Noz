//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The mesh editor's outliner (the left side, as the vfx editor's stack and the level editor's
//  outliner; their rows are EditorOutliner's): what the mesh holds, a section only when it has
//  one (the rows: MeshOutlinerTree).
//
//    MESH        the name and its counts; a variant's parent (and, where it is not a kit, the
//                body's eye: the parent's surface drawn under this one's or not, and while drawn
//                the worn / full link, MeshEditor.Body.cs); a kit's items; the warnings (a click
//                logs them all). The parent's and each item's row opens it on a double click and
//                from its menu (right click: Open), and in a kit Tab opens the selected one.
//    PARTS       a static mesh's face groups with their roles, the collision view's eye
//                (MeshEditor.Parts.cs)
//    PLANES      the named planes of the surface (MeshEditor.Planes.cs)
//    SKELETON    no eye (the bones' visibility is the toolbar's bone button; `meshrig show|hide`,
//                `meshoutliner show|hide skeleton`); the bones as their hierarchy, the root open
//                at first. A click
//                selects the bone in Animate (6), Ragdoll (7) and weight paint (5); in the select
//                modes (1 / 2 / 3) it selects the faces whose vertices' strongest bone it is (a
//                rigged mesh's rigid part in one click) and highlights it; elsewhere it highlights
//                it in the view (again: off). Animate marks the bones with edits on
//                the clip (a diamond, orange when one is on the frame shown), Ragdoll those with
//                a body, weight paint dims those it can't paint. A bone the view selects opens
//                its branch and scrolls to it.
//    SOCKETS     the eye shows or hides the socket overlay; a click selects a socket in View (from
//                any mode: View entered; again: still selected), at the Bind Pose there. Outside
//                the Bind Pose one thing is picked at a time (a bone's highlight, a socket, prop,
//                effect or camera, or parts): what G / R / S in View move (MeshEditor.Placed.cs).
//    PROPS       each prop with what it is bound to and its eye (hides it, its bones and sockets in
//                the view, and the props nested in it); a double click or its menu's Open opens
//                it nested on its holder; under it its bones, sockets and
//                nested props (a prop's bones select as the mesh's do). A click selects the prop
//                in View (from any mode; a kit's or a static mesh's own as its part), at the Bind
//                Pose there (again: still selected).
//    CAMERAS     each camera with its fov, the look-through toggle (one active: the view's
//                inset, numpad 0) and its eye (its frustum); a click selects it
//                (MeshEditor.Cameras.cs). A mesh without cameras has "+" on MESH instead.
//    ANIMATIONS  Rest, then each clip: length, the loop icon (a click sets the clip's loop flag,
//                one undo step), a diamond when the clip has edits. A click plays the clip (in
//                Animate: shows it, paused; in a mode that shows rest, 1 / 2 / 3 and Ragdoll: in
//                View, the key going back); Rest goes back to rest (not in Animate). The clip
//                shown stays highlighted in the modes that show rest (they keep it).
//    RAGDOLL     the bodies with their joints (a variant's overrides green); a click selects the
//                body, in Ragdoll mode (it enters it).
//
//  Order: MESH (the kit's KIT first when its body is edited in it), PARTS, PLANES, PROPS, EFFECTS,
//  CAMERAS, SKELETON, SOCKETS, ANIMATIONS, RAGDOLL; folded at first all but MESH, KIT, PARTS and
//  PROPS. The eyes and the folds (rows and sections) are the editor's view of the
//  document, remembered with its mode for the editor session (MeshEditor.View.cs): never
//  written to the .mesh or the .meta, not undo steps. The props' eyes are kept per user across
//  restarts (MeshKitHidden) and the mesh's preview follows them.
//
//  Script verb (agents, tests; the same handlers the rows run):
//    meshoutliner show|hide skeleton|sockets|body|prop <name> | select bone|socket|clip|body <name>
//    meshoutliner solo prop <name> | solo off
//        (as the row's click: a socket at the Bind Pose selects, again too; clip rest: Rest) | fold|unfold <section|path> | hover row|fold|eye <path>|body (the mouse
//        onto the row's widget as drawn last frame: then `click`; body: a variant's parent row) |
//        info | reveal <path> (its branch opened and scrolled to)
//    meshoutliner expect visible|hidden skeleton|sockets|body|prop <name> | expect row <path> [shown|folded] |
//        expect chosen <path> | expect highlight bone|socket <name>|none
//    A path is the section and the rows' labels (or names) down to the row: `skeleton/Hips/Spine`,
//    `props/rifle/magazine`, `animations/Rest`, `ragdoll/Hips`.
//

using System.Globalization;
using System.Text;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor
{
    private static partial class WidgetIds
    {
        public static partial WidgetId MeshRowMenu { get; }
        public static partial WidgetId OutlinerLoop { get; }
        public static partial WidgetId OutlinerSocketsEye { get; }
    }

    private const int OpenDepth = 1;              // bone levels open at first (the root's children show)
    private static readonly string[] DefaultFolded = [EffectsSection, CamerasSection, MeshOutlinerTree.SkeletonSection,
        MeshOutlinerTree.SocketsSection, MeshOutlinerTree.AnimationsSection, MeshOutlinerTree.RagdollSection];

    private MeshOutlinerTree? _tree;
    private MeshFile? _treeSource;
    private bool _showBones = true;
    private bool _showSockets = true;
    // The mesh's own sockets hidden by their eyes (view state; the section's eye hides them all).
    private readonly HashSet<string> _hiddenSocketNames = new(StringComparer.Ordinal);
    private HashSet<string> _hiddenProps = new(StringComparer.Ordinal);
    private HashSet<string>? _beforeSolo;
    private string? _soloProp;
    private HashSet<string> NormalHiddenProps => _beforeSolo ?? _hiddenProps;
    private readonly HashSet<string> _openRows = new(StringComparer.Ordinal);
    private readonly HashSet<string> _closedSections = new(StringComparer.OrdinalIgnoreCase);
    private bool _foldsSet;                       // the first levels opened (once per document)
    private string? _highlightBone;
    private bool _propsHaveChildren;              // PROPS needs a fold column
    private string? _highlightSocket;
    // A change of the eyes: the overlays' hidden masks are made again.
    private int _hiddenRevision;
    private (int Revision, Rig? Rig, bool[] Joints) _hiddenJoints = (-1, null, []);
    private (int Revision, List<MeshSocket>? Sockets, bool[] Hidden) _hiddenSockets = (-1, null, []);
    // The rows drawn this frame by their keys (the verbs' hover), and the next one's index.
    private int _rowIndex;
    private readonly Dictionary<string, EditorOutliner.TreeRowIds> _rowIds = new(StringComparer.Ordinal);
    private string? _revealKey;
    private string? _revealedBone;
    // The scroll the outliner starts at (this document's last, else the top), set on the first frame.
    private float? _startScroll = 0f;

    public override bool HasOutliner => true;

    // ---- the tree ----

    private MeshOutlinerTree OutlinerTree()
    {
        var source = _document.Source;
        if (_tree == null || !ReferenceEquals(source, _treeSource))
        {
            _tree = MeshOutlinerTree.Build(source);
            _treeSource = source;
            if (_soloProp != null) SetSolo(_tree, _tree.FindProp(_soloProp));
            if (!_foldsSet)
            {
                _foldsSet = true;
                foreach (var node in _tree.Bones.SelectMany(MeshOutlinerTree.Walk))
                    if (node.Depth < OpenDepth) _openRows.Add(node.Key);
                // Open at first: MESH, PROPS (and a static mesh's PARTS, a kit's KIT); the rest
                // folded until asked for (a bone chosen in the view still opens SKELETON).
                _closedSections.UnionWith(DefaultFolded);
            }
        }
        if (IsRigged) SyncPose();
        _tree.SetClips(_pose.Clips.Select(c => new MeshOutlinerClip(c.Name, c.Duration, _pose.Loops(c), !SavedEdits(c).IsEmpty, c.IsTake, IsVariant && !c.IsTake ? ClipKindWord(c) : null)));
        return _tree;
    }

    // The bone the mode works on (weight paint's, Animate's, Ragdoll's), else the highlighted one.
    private string? ChosenBone =>
        _animating ? _animBone : _ragdolling ? _ragdollBone : _weighting ? _weightBone : _highlightBone;

    private bool IsChosen(MeshOutlinerNode node) => node.Kind switch
    {
        MeshOutlinerKind.Bone => node.Name == ChosenBone,
        MeshOutlinerKind.Socket => node.Name == _highlightSocket,
        MeshOutlinerKind.Prop => node.Name == _restProp || (!IsRestEdit && HasObjectParts && node.Prop == null && _kitSelection.Contains(MeshKitPart.Prop(node.Name))),
        // The clip shown, also while the mode holds rest (MeshEditorModes.ShowsPose).
        MeshOutlinerKind.Rest => !_pose.Shown,
        MeshOutlinerKind.Clip => _pose.Shown && _pose.Clip?.Name == node.Name,
        MeshOutlinerKind.Body => _ragdolling && node.Name == _ragdollBone,
        _ => false,
    };

    private bool IsOpen(MeshOutlinerNode node) => _openRows.Contains(node.Key);

    private void SetOpen(MeshOutlinerNode node, bool open)
    {
        if (open) _openRows.Add(node.Key);
        else _openRows.Remove(node.Key);
    }

    private bool IsPropHidden(string? prop) => prop != null && _hiddenProps.Count > 0 && MeshPropPreview.IsHidden(prop, _hiddenProps);

    private void SetPropHidden(string prop, bool hidden)
    {
        if (!(hidden ? _hiddenProps.Add(prop) : _hiddenProps.Remove(prop))) return;
        _hiddenRevision++;
        SyncKitHidden();
    }

    // Solo uses a temporary set, including any eyes clicked while isolated. Neither it nor
    // those changes escape into the mesh's hide set (MeshKitHidden), nor into its preview.
    private void SetSolo(MeshOutlinerTree tree, MeshOutlinerNode? prop)
    {
        var normal = NormalHiddenProps;
        _beforeSolo = prop == null ? null : normal;
        _hiddenProps = prop == null ? normal : tree.SoloHidden(prop, normal);
        _soloProp = prop?.Name;
        _hiddenRevision++;
    }

    private void ToggleSolo(string name)
    {
        var tree = OutlinerTree();
        SetSolo(tree, _soloProp == name ? null : tree.FindProp(name));
    }

    // ---- picks (rows and the verb) ----

    private void PickBone(string bone)
    {
        if (IsRestEdit) SelectRest(MeshRestKind.Bone, bone);
        else if (_animating) SelectAnimBone(bone);
        else if (_ragdolling) SelectRagdollBone(bone);
        else if (_weighting) SetWeightBone(bone);
        else if (!IsViewing && !_painting && !IsKit && _document.Source.IsRigged)
        {
            ClearPicked();
            _highlightBone = bone;
            SelectBoneFaces(bone);
        }
        else
        {
            // A highlight (again: off), the one thing picked (G / R in View move it at the
            // Bind Pose: MeshEditor.RigKeys.cs).
            ClearPicked();
            _highlightBone = _highlightBone == bone ? null : bone;
        }
    }

    // The select modes' bone row: the selection becomes the faces whose every vertex has `bone` as
    // its strongest weight (one undo step): a rigged mesh's rigid part, such as a plate, whole.
    private void SelectBoneFaces(string bone)
    {
        var mesh = _document.Source;
        var faces = 0;
        ChangeSelection(s =>
        {
            var t = s.Topology;
            if (t.VertexCount != mesh.Vertices.Count) return;
            var mine = new bool[t.VertexCount];
            for (var v = 0; v < mine.Length; v++) mine[v] = StrongestBone(mesh.WeightsOf(v)) == bone;
            s.DeselectAll();
            s.SelectFaces(f =>
            {
                foreach (var v in t.FaceVertices[f])
                    if (!mine[v]) return false;
                return true;
            });
            faces = s.FaceCount;
        });
        Log.Info($"meshselect: bone {bone}: {faces} faces selected");
    }

    private static string? StrongestBone(MeshWeight[]? weights)
    {
        if (weights == null) return null;
        string? best = null;
        var most = 0f;
        foreach (var w in weights)
            if (w.Weight > most) { most = w.Weight; best = w.Bone; }
        return best;
    }

    // At the Bind Pose a socket row selects it (again: still selected; a click on nothing in the
    // view or Escape clears), as a bone row does; elsewhere it is selected in View (entered from
    // any mode; again: still selected), where G / R move it (MeshEditor.Placed.cs).
    private void PickSocket(string socket)
    {
        if (IsRestEdit)
        {
            SelectRest(MeshRestKind.Socket, MeshRigKeys.RowPick(true, _highlightSocket, socket));
            return;
        }
        PickPlacedRow(MeshRestKind.Socket, socket);
    }

    // Outside rig editing one thing is picked at a time: a bone's highlight, a socket, an
    // effect, a camera, a prop, or (in View) parts of a kit or a static mesh (what G / R / S in
    // View move). keepParts: a part was clicked (the parts' own selection stays).
    private void ClearPicked(bool keepParts = false)
    {
        _highlightBone = null;
        _highlightSocket = null;
        _selectedEffect = null;
        _selectedCamera = null;
        if (!IsRestEdit) _restProp = null;
        if (!keepParts && IsViewing && HasObjectParts) _kitSelection.Clear();
    }

    private void PickClip(string? clip)
    {
        if (clip == null)
        {
            GoRest();
            return;
        }
        var index = _pose.FindClip(clip);
        if (index < 0) return;
        if (_animating)
        {
            // From rest editing back to the clip's keys.
            if (_restXform != null && View.IsTransforming) View.Transform.Cancel();
            ChooseClip(index, play: false);
            _pose.SetFrame(AnimFrame);
            _animDiamond = null;
            return;
        }
        // A mode that shows rest (1 / 2 / 3, Ragdoll): a click on a clip is asking to see it,
        // so View (the key goes back to the mode); as a click on a body enters Ragdoll.
        if (!IsViewing && !MeshEditorModes.ShowsPose(CurrentMode)) EnterView();
        _pose.Once = false;
        ChooseClip(index, play: true);
    }

    // A socket picked outside Rest (only highlighted): read-only, what the outliner row leaves out.
    private void SocketInspectorUI()
    {
        if (_highlightSocket == null || IsRestEdit) return;
        var socket = _document.Source.Sockets.Find(s => s.Name == _highlightSocket);
        if (socket == null) return;
        using (EditorInspector.BeginSection("SOCKET"))
        {
            if (EditorInspector.IsSectionCollapsed) return;
            using (EditorInspector.BeginProperty("Socket")) UI.Text(socket.Name, EditorStyle.Text.Primary);
            using (EditorInspector.BeginProperty("On")) UI.Text(socket.Bone ?? "(model)", EditorStyle.Text.Secondary);
            if (socket.Prop != null)
                using (EditorInspector.BeginProperty("Prop")) UI.Text(socket.Prop, EditorStyle.Text.Secondary);
            // Where it moves (MeshEditor.RigKeys.cs): G / R in View at the Bind Pose; on a
            // clip, at the Bind Pose.
            else if (!IsVariant && IsRigged)
                using (EditorInspector.BeginProperty("Move"))
                    UI.Text(IsViewing && !_pose.Shown ? "G / R (at the Bind Pose)" : "at the Bind Pose (ANIMATIONS)", EditorStyle.Text.Secondary);
        }
    }

    // A prop row: selected to place it (Animate at Rest; as a click on a body enters Ragdoll).
    // Again: still selected (rows select, as the bones' and the view's clicks do; a click on
    // nothing in the view or Escape clears).
    // At the Bind Pose a prop row selects it there; elsewhere in View (entered from any mode),
    // where G / R / S place it (MeshEditor.Placed.cs).
    private void PickProp(string prop)
    {
        if (IsRestEdit)
        {
            SelectRest(MeshRestKind.Prop, MeshRigKeys.RowPick(bindPose: true, _restProp, prop));
            return;
        }
        PickPlacedRow(MeshRestKind.Prop, prop);
    }

    private void PickBody(string bone)
    {
        if (!_ragdolling && !EnterRagdoll()) return;
        SelectRagdollBone(bone);
    }

    // ---- the outliner ----

    public override void OutlinerUI()
    {
        var tree = OutlinerTree();
        _rowIndex = 0;
        _rowIds.Clear();
        if (_startScroll is { } scroll)
        {
            EditorOutliner.ScrollOffset = scroll;
            _startScroll = null;
        }
        RevealChosenBone(tree);

        // MESH: a variant's parent, a kit's items and the warnings; a plain mesh has it only for
        // its header's camera button (no rows). A part edited in its kit (the body, an item, a
        // prop) lists the kit's parts here instead, as the kit itself does (MeshEditor.KitParts.cs).
        var kitParts = KitContextParts;
        var warningRows = _document.SourceError != null || _document.Diagnostics.Count > 0;
        var meshRows = kitParts || tree.Mesh.Count > 0 || warningRows;
        var meshHeader = CanEditCameras && !HasCameras;
        if (meshRows || meshHeader)
        {
            if (Section(MeshOutlinerTree.MeshSection, meshHeader ? MeshHeaderUI : null, empty: !meshRows))
            {
                if (kitParts) KitContextRows();
                else MeshRows(tree);
                WarningRows();
            }
            EndSection();
        }

        PartsOutlinerUI();
        PlanesOutlinerUI();

        // What the mesh carries (props, effects, cameras), then its rig (skeleton, sockets), then
        // its clips and ragdoll.
        PropsOutlinerUI(tree);
        EffectsOutlinerUI();
        CamerasOutlinerUI();

        // The bones' visibility is the toolbar's bone button: no eye here.
        if (tree.BoneCount > 0)
        {
            if (Section(MeshOutlinerTree.SkeletonSection, null))
                foreach (var bone in tree.Bones) NodeRows(bone, 0);
            EndSection();
        }

        // Every socket the view draws (the props' too, listed under their props) has the eye.
        if (_document.Source.Sockets.Count > 0)
        {
            if (Section(MeshOutlinerTree.SocketsSection, () =>
            {
                if (EditorOutliner.Eye(WidgetIds.OutlinerSocketsEye, _showSockets)) _showSockets = !_showSockets;
            }, empty: tree.Sockets.Count == 0))
                foreach (var socket in tree.Sockets) NodeRows(socket, 0);
            EndSection();
            EditorInspector.Tooltip(WidgetIds.OutlinerSocketsEye, (_showSockets ? "Hide the sockets" : "Show the sockets") +
                (tree.Sockets.Count < _document.Source.Sockets.Count ? " (the props' too; they are listed under their props)" : ""));
        }

        var canRestore = IsVariant && _document.Source.OwnClips.Exists(c => c.Hidden);
        if (tree.Clips.Count > 0 || canRestore)
        {
            if (Section(MeshOutlinerTree.AnimationsSection, canRestore ? RestoreClipHeader : null))
                foreach (var clip in tree.Clips) NodeRows(clip, 0);
            EndSection();
            if (canRestore) EditorInspector.Tooltip(WidgetIds.RestoreClip, "Restore an inherited animation to this kit");
        }

        if (tree.Bodies.Count > 0)
        {
            if (Section(MeshOutlinerTree.RagdollSection, null))
                foreach (var body in tree.Bodies) NodeRows(body, 0);
            EndSection();
        }
    }

    private void PropsOutlinerUI(MeshOutlinerTree tree)
    {
        // A rigged mesh has the section (empty) for its "+": a prop added from a .mesh file
        // (MeshEditor.Rest.cs); a variant's or a kit's "+" adds one to its own file.
        var canAddProps = IsRigged && MeshRestEdit.PropsRefusal(_document.Source) == null;
        if (tree.Props.Count == 0 && !canAddProps) return;
        _propsHaveChildren = tree.Props.Any(p => p.Children.Count > 0);
        if (Section(MeshOutlinerTree.PropsSection, canAddProps ? PropsHeaderUI : null, empty: tree.Props.Count == 0))
            foreach (var prop in tree.Props) NodeRows(prop, 0);
        EndSection();
        if (canAddProps) EditorInspector.Tooltip(WidgetIds.PropAdd, "Add a prop: a .mesh on the selected socket, else the selected bone, else the root bone" +
            (IsVariant ? $" (to this file; the parent's props are {ParentName}'s)" : ""));
    }

    // A section with its fold kept here (per document): true when open.
    private bool Section(string name, Action? header, bool empty = false)
    {
        var closed = _closedSections.Contains(name);
        EditorOutliner.BeginSection(name.ToUpperInvariant(), content: header, collapsedState: closed, empty: empty);
        if (EditorOutliner.WasHeaderPressed && !_closedSections.Remove(name)) _closedSections.Add(name);
        return !EditorOutliner.IsSectionCollapsed;
    }

    private static void EndSection() => EditorOutliner.EndSection();

    // First of all for every row: false, it is out of view and nothing of it is drawn. The rows sit
    // one level into their section (a fold column each, as the vfx stack's emitters): Row's depth is
    // the tree's depth + 1.
    private bool NextRow(out EditorOutliner.TreeRowIds ids, bool keep = false)
    {
        ids = EditorOutliner.TreeRowIds.At(_rowIndex++);
        return !EditorOutliner.RowOutOfView(keep);
    }

    private void RevealIf(bool isIt)
    {
        if (!isIt) return;
        EditorOutliner.RevealRow();
        _revealKey = null;
    }

    private void MeshRows(MeshOutlinerTree tree)
    {
        var itemIndex = 0;
        foreach (var node in tree.Mesh)
        {
            var parent = node.Kind == MeshOutlinerKind.Parent;
            var item = node.Kind == MeshOutlinerKind.Item ? itemIndex++ : -1;
            if (!NextRow(out var ids)) continue;
            _rowIds[node.Key] = ids;
            // A kit's body and items are its parts (MeshEditor.KitParts.cs): an eye on the kit's
            // hide set, chosen while selected, a click selects.
            var part = !IsKit ? null : parent ? MeshKitPart.Body : item >= 0 ? MeshKitPart.Item(node.Label) : null;
            if (part != null) _rowIds["kit:" + part] = ids;
            var chosen = part != null && _kitSelection.Contains(part);
            // The parent row of a variant with a surface of its own has the body's eye (dim: hidden).
            var eye = part != null ? !KitPartHidden(part) : parent ? BodyEye : null;
            var color = eye == false ? EditorOutliner.TextColor(false, dim: true)
                : chosen ? EditorStyle.Palette.Content
                : parent || item >= 0 ? EditorStyle.Palette.SecondaryText : EditorStyle.Palette.Content;
            // No icon and no kind word: every row here is a mesh, and the parent comes first.
            var row = EditorOutliner.BeginTreeRow(ids, 1, null, node.Label, chosen: chosen,
                textColor: color, eye: eye, eyeColumn: true, foldColumn: false);
            if (eye != null && part == null) BodyChoiceUI();
            EditorOutliner.EndTreeRow(ref row);
            // Opened by a double click on the row or its menu (and in a kit by Tab on the selected
            // part): no Open word on the row.
            if ((parent || item >= 0) && (row.DoubleClicked || row.MenuRequested))
            {
                Action open = parent ? OpenParent : () => OpenItem(item);
                if (row.DoubleClicked) open();
                else UI.OpenPopupMenu(WidgetIds.MeshRowMenu, [PopupMenuItem.Item("Open", open)], EditorStyle.ContextMenu.Style);
            }
            if (part != null)
            {
                if (row.EyeToggled) KitHide?.Toggle(part);
                if (row.Pressed) KitRowPick(part);
                EditorInspector.Tooltip(ids.Eye, KitPartHidden(part) ? $"Show {node.Label}" : $"Hide {node.Label} (H hides the selected parts, Alt+H shows them all)");
            }
            else if (row.EyeToggled && eye is { } shown) SetBodyVisible(!shown);
            if (eye != null && part == null) EditorInspector.Tooltip(ids.Eye, BodyEyeTooltip());
            if (parent && part == null) EditorInspector.Tooltip(ids.Row, $"A variant: its bones, clips and ragdoll are {node.Name}'s (double click: open it)");
            if (part != null) EditorInspector.Tooltip(ids.Row, part == MeshKitPart.Body
                ? $"The body ({node.Name}; click: select, double click or Tab: open it)"
                : $"An item this kit wears ({node.Name}): its surface and weights are edited there (click: select, double click or Tab: open it)");
        }
    }

    private void WarningRows()
    {
        var diagnostics = _document.Diagnostics;
        var error = _document.SourceError;
        if (error == null && diagnostics.Count == 0) return;
        if (!NextRow(out var warningIds)) return;
        var warnings = EditorOutliner.TreeRow(warningIds, 1, EditorAssets.Sprites.IconInfo, eyeColumn: true, foldColumn: false, text:
            error != null ? "Error: " + error : diagnostics.Count == 1 ? "1 warning" : $"{diagnostics.Count} warnings");
        if (warnings.Pressed)
        {
            if (error != null) Log.Error(error);
            foreach (var d in diagnostics) Log.Warning(d.ToString());
        }
        var tip = new StringBuilder(error ?? "");
        foreach (var d in diagnostics.Take(6)) tip.Append(tip.Length > 0 ? "\n" : "").Append(d.Line > 0 ? $"{d.Where(_document.Source.File)}: {d.Message}" : d.Message);
        if (diagnostics.Count > 6) tip.Append($"\n{diagnostics.Count - 6} more (click: all in the log)");
        EditorInspector.Tooltip(warningIds.Row, tip.ToString());
    }

    // A row and (open) its children.
    private void NodeRows(MeshOutlinerNode node, int depth)
    {
        NodeRow(node, depth);
        if (node.Children.Count > 0 && IsOpen(node))
            foreach (var child in node.Children) NodeRows(child, depth + 1);
    }

    private void NodeRow(MeshOutlinerNode node, int depth)
    {
        RevealIf(node.Key == _revealKey);
        if (!NextRow(out var ids)) return;
        var index = _rowIndex - 1;
        _rowIds[node.Key] = ids;
        if (node.Kind == MeshOutlinerKind.Prop && node.Prop == null) _rowIds["kit:" + MeshKitPart.Prop(node.Name)] = ids;
        var chosen = IsChosen(node);
        var isProp = node.Kind == MeshOutlinerKind.Prop;
        var hidden = isProp ? IsPropHidden(node.Name) : IsPropHidden(node.Prop);
        // A prop's socket is its file's (it can't move here): grey, as the view's grey dot, unless chosen.
        var propSocket = node.Kind == MeshOutlinerKind.Socket && node.Prop != null;
        var dim = hidden || (node.Kind == MeshOutlinerKind.Bone && _weighting && !node.Deform) || (propSocket && !chosen);
        var hasChildren = node.Children.Count > 0;

        // No icons: a prop is the row with the eye, its bones under it, its sockets grey; its
        // rows without an eye keep the eye's column.
        var inProps = node.Path.StartsWith(MeshOutlinerTree.PropsSection + "/", StringComparison.Ordinal);
        // Flat lists (a mesh's own sockets, the clips, the ragdoll's bodies) have no fold column.
        var flatList = node.Kind is MeshOutlinerKind.Clip or MeshOutlinerKind.Rest or MeshOutlinerKind.Body
            || (node.Kind == MeshOutlinerKind.Socket && node.Prop == null)
            || (inProps && !_propsHaveChildren);
        // The mesh's own sockets have an eye each, as the props and effects (the section's eye
        // hides them all).
        var ownSocket = node.Kind == MeshOutlinerKind.Socket && node.Prop == null;
        if (ownSocket && _hiddenSocketNames.Contains(node.Name)) dim = true;
        var row = EditorOutliner.BeginTreeRow(ids, depth + 1, null, node.Label, chosen, dim,
            hasChildren, hasChildren && IsOpen(node), eye: isProp ? !_hiddenProps.Contains(node.Name) : ownSocket ? !_hiddenSocketNames.Contains(node.Name) : null,
            tag: isProp && node.Name == _soloProp ? "Solo" : node.Tag, eyeColumn: inProps || ownSocket,
            foldColumn: !flatList);
        MarkUI(node);
        if (node.Kind == MeshOutlinerKind.Clip)
        {
            var loopId = WidgetIds.OutlinerLoop + index;
            if (EditorOutliner.Toggle(loopId, EditorAssets.Sprites.IconLoop, node.Loops, EditorStyle.Palette.Separator) && _pose.Clips.Find(c => c.Name == node.Name) is { } clip)
                SetClipLoop(clip, !node.Loops);
            if (_pose.Clips.Find(c => c.Name == node.Name) is { } shownClip)
                EditorInspector.Tooltip(loopId, ClipLoopTooltip(shownClip, node.Loops));
        }
        EditorOutliner.EndTreeRow(ref row);

        if (isProp)
        {
            var binding = _document.Source.PropBindings.Find(b => b.Name == node.Name);
            var eye = _hiddenProps.Contains(node.Name) ? "Show this prop" : "Hide this prop, its bones and its sockets";
            var alt = _soloProp == node.Name ? "Alt-click to restore visibility" : "Alt-click to isolate this prop";
            EditorInspector.Tooltip(ids.Eye, $"{eye}\n{alt}" + (_soloProp != null ? "\nEye changes during solo are temporary" : ""));
            // What it is on: the tooltip and the inspector (a tag would squeeze the name).
            var ownProp = _document.Source.Props.Find(p => p.Name == node.Name);
            EditorInspector.Tooltip(ids.Row, $"{node.Label}: {Path.GetFileName(binding?.File ?? node.Name)} {node.Bind}" +
                (ownProp?.HasOffset == true ? ", offset" : "") + (ownProp?.HasScale == true ? FormattableString.Invariant($", scale {ownProp.Scale:0.####}") : "") +
                (node.Inherited && binding != null ? $"; the parent's (held by {Path.GetFileName(binding.DeclaredIn)}): read-only here"
                    : IsRestEdit ? "" : " (click: place it, Animate at the Bind Pose)"));
        }
        if (propSocket)
            EditorInspector.Tooltip(ids.Row, $"{node.Label}{(node.Bind != null ? " " + node.Bind : "")}: prop {node.Prop}'s socket, read-only here (edit it in {MeshRestEdit.PropFile(_document.Source, node.Prop!)})");
        else if (node.Kind == MeshOutlinerKind.Socket && node.Bind != null)
            EditorInspector.Tooltip(ids.Row, $"{node.Label} {node.Bind}");
        if (row.MenuRequested && isProp) PropMenu(node.Name);
        if (row.DoubleClicked && isProp) (_document as SkinnedMeshDocument)?.OpenProp(node.Name);
        if (row.MenuRequested && node.Kind == MeshOutlinerKind.Clip && node.Take) TakeMenu(node.Name);
        if (row.MenuRequested && node.Kind == MeshOutlinerKind.Clip && node.Own == "parent")
            UI.OpenPopupMenu(WidgetIds.OwnClipMenu,
                [PopupMenuItem.Item("Hide from this kit", () => HideInheritedClip(node.Name, true))], EditorStyle.ContextMenu.Style);
        if (row.MenuRequested && node.Kind == MeshOutlinerKind.Clip && node.Own is "adjusted" or "own") OwnClipMenu(node.Name, node.Own == "adjusted");
        // A clip's length and, on a variant or kit, whose it is: the tooltip's (the row says neither).
        if (node.Kind == MeshOutlinerKind.Clip)
            EditorInspector.Tooltip(ids.Row, string.Create(CultureInfo.InvariantCulture, $"{node.Name}: {node.Duration:0.00} s") + node.Own switch
            {
                null => "",
                "parent" => $", {ParentName}'s clip (an edit adjusts it for {VariantName} only)",
                "adjusted" => $", {ParentName}'s clip with {VariantName}'s adjustments (right-click: Remove adjustments)",
                _ => $", {VariantName}'s own clip",
            });
        if (row.EyeToggled && ownSocket)
        {
            if (!_hiddenSocketNames.Remove(node.Name)) _hiddenSocketNames.Add(node.Name);
            _hiddenRevision++;
        }
        else if (row.EyeToggled)
        {
            if (Input.IsAltDown(InputScope.All)) ToggleSolo(node.Name);
            else SetPropHidden(node.Name, !_hiddenProps.Contains(node.Name));
        }
        if (row.FoldToggled) SetOpen(node, !IsOpen(node));
        if (row.Pressed) PressRow(node);
    }

    private void PressRow(MeshOutlinerNode node)
    {
        switch (node.Kind)
        {
            case MeshOutlinerKind.Bone: PickBone(node.Name); break;
            case MeshOutlinerKind.Socket: PickSocket(node.Name); break;
            case MeshOutlinerKind.Rest: PickClip(null); break;
            case MeshOutlinerKind.Clip: PickClip(node.Name); break;
            case MeshOutlinerKind.Body: PickBody(node.Name); break;
            // In View (a kit's own prop as its part, Shift adding to the parts selected:
            // MeshEditor.KitParts.cs), else at the Bind Pose.
            case MeshOutlinerKind.Prop when HasObjectParts && IsViewing && node.Prop == null && Input.IsShiftDown(InputScope.All): KitRowPick(MeshKitPart.Prop(node.Name)); break;
            case MeshOutlinerKind.Prop: PickProp(node.Name); break;
        }
    }

    // The mode's mark on a row: Animate's edits, Ragdoll's bodies, a clip's edits.
    private void MarkUI(MeshOutlinerNode node)
    {
        switch (node.Kind)
        {
            case MeshOutlinerKind.Bone when _animating && _pose.Clip is { } clip:
                if (ShownEdits(clip).Find(node.Name) is { IsEmpty: false })
                    EditorOutliner.Icon(EditorAssets.Sprites.IconKeyframe, IsBoneKeyed(node.Name) ? MeshBoneOverlay.KeyedColor : EditorStyle.Palette.SecondaryText);
                break;
            case MeshOutlinerKind.Bone when _ragdolling:
            {
                var source = _document.Source;
                if (source.Ragdoll?.FindBody(node.Name) == null) break;
                EditorOutliner.Icon(EditorAssets.Sprites.IconConstraint, source.IsResolvedVariant && source.IsOverridden(node.Name) ? MeshRagdollOverlay.OverrideLine : RagdollMarkColor);
                break;
            }
            case MeshOutlinerKind.Body when _document.Source is { IsResolvedVariant: true } variant && variant.IsOverridden(node.Name):
                EditorOutliner.Tag("override", MeshRagdollOverlay.OverrideLine);
                break;
            case MeshOutlinerKind.Clip when node.Edited:
                EditorOutliner.Icon(EditorAssets.Sprites.IconKeyframe, MeshBoneOverlay.KeyedColor);
                break;
        }
    }

    // A bone the mode chose elsewhere (the view, a verb): its branch opens and the outliner
    // scrolls to it.
    private void RevealChosenBone(MeshOutlinerTree tree)
    {
        var bone = ChosenBone;
        if (bone == _revealedBone) return;
        _revealedBone = bone;
        if (bone != null && tree.FindBone(bone) is { } node) Reveal(node);
    }

    private void Reveal(MeshOutlinerNode node)
    {
        foreach (var above in MeshOutlinerTree.Ancestors(node)) _openRows.Add(above.Key);
        _closedSections.Remove(node.Path[..node.Path.IndexOf('/')]);
        _revealKey = node.Key;
    }

    // ---- what the view draws ----

    // Per joint of the rig: drawn or not (a hidden prop's bones).
    private ReadOnlySpan<bool> HiddenJoints(Rig rig, out int revision)
    {
        revision = _hiddenRevision;
        if (_hiddenJoints.Revision == _hiddenRevision && ReferenceEquals(_hiddenJoints.Rig, rig)) return _hiddenJoints.Joints;
        var joints = new bool[_hiddenProps.Count > 0 ? rig.JointCount : 0];
        if (joints.Length > 0)
        {
            var propOf = _document.Source.Bones.Where(b => b.Prop != null).ToDictionary(b => b.Name, b => b.Prop!, StringComparer.Ordinal);
            for (var j = 0; j < joints.Length; j++)
                joints[j] = propOf.TryGetValue(rig.BoneNames[j], out var prop) && IsPropHidden(prop);
        }
        _hiddenJoints = (_hiddenRevision, rig, joints);
        return joints;
    }

    private ReadOnlySpan<bool> HiddenSockets(List<MeshSocket> sockets, out int revision)
    {
        revision = _hiddenRevision;
        if (_hiddenSockets.Revision == _hiddenRevision && ReferenceEquals(_hiddenSockets.Sockets, sockets)) return _hiddenSockets.Hidden;
        var hidden = new bool[_hiddenProps.Count > 0 || _hiddenSocketNames.Count > 0 ? sockets.Count : 0];
        for (var i = 0; i < hidden.Length; i++) hidden[i] = IsSocketHidden(sockets[i]);
        _hiddenSockets = (_hiddenRevision, sockets, hidden);
        return hidden;
    }

    private bool IsSocketHidden(MeshSocket socket) =>
        IsPropHidden(socket.Prop) || (socket.Prop == null && _hiddenSocketNames.Contains(socket.Name));

    private int HighlightedSocket() => _highlightSocket == null ? -1 : _document.Source.Sockets.FindIndex(s => s.Name == _highlightSocket);

    // ---- memory ----

    private void RememberOutliner(Memory memory)
    {
        memory.ShowBones = _showBones;
        memory.ShowSockets = _showSockets;
        memory.HiddenSockets = [.. _hiddenSocketNames];
        memory.OpenRows = [.. _openRows];
        memory.ClosedSections = [.. _closedSections];
        memory.FoldsSet = _foldsSet;
        memory.OutlinerScroll = _startScroll ?? EditorOutliner.ScrollOffset;
    }

    private void RestoreOutliner(Memory memory)
    {
        _showBones = memory.ShowBones;
        _showSockets = memory.ShowSockets;
        _hiddenSocketNames.UnionWith(memory.HiddenSockets);
        _openRows.UnionWith(memory.OpenRows);
        _closedSections.UnionWith(memory.ClosedSections);
        _foldsSet = memory.FoldsSet;
        _startScroll = memory.OutlinerScroll;
        _hiddenRevision++;
    }

    // ---- script verb ----

    private static MeshEditor? _outlinerEditor;
    private static bool _outlinerVerbRegistered;

    private void RegisterOutlinerVerb()
    {
        _outlinerEditor = this;
        if (_outlinerVerbRegistered) return;
        _outlinerVerbRegistered = true;
        EditorAutomation.RegisterVerb("meshoutliner", RunOutlinerVerb);
    }

    private const string OutlinerUsage = "meshoutliner: show|hide skeleton|sockets|body|prop <name> | solo prop <name>|off | select bone|socket|clip|body <name> | " +
        "fold|unfold <section|path> | hover row|fold|eye <path>|body | reveal <path> | info | expect visible|hidden skeleton|sockets|body|prop <name> | " +
        "expect row <path> [shown|folded] | expect chosen <path> | expect highlight bone|socket <name>|none";

    private static string? RunOutlinerVerb(string[] args)
    {
        var editor = _outlinerEditor;
        if (editor == null || Workspace.ActiveEditor != editor) return "meshoutliner: no mesh editor is open (open a .mesh)";
        if (args.Length < 2) return OutlinerUsage;
        var tree = editor.OutlinerTree();
        switch (args[1].ToLowerInvariant())
        {
            case "solo" when args.Length == 3 && args[2].Equals("off", StringComparison.OrdinalIgnoreCase):
                editor.SetSolo(tree, null);
                return null;
            case "solo" when args.Length == 4 && args[2].Equals("prop", StringComparison.OrdinalIgnoreCase):
                if (tree.MatchProp(args[3]) is not { } isolated) return $"meshoutliner: no prop `{args[3]}` ({editor.PropNames(tree)})";
                editor.SetSolo(tree, isolated);
                return null;
            case "show" or "hide" when args.Length > 2:
            {
                var show = args[1].Equals("show", StringComparison.OrdinalIgnoreCase);
                switch (args[2].ToLowerInvariant())
                {
                    case "skeleton" or "bones":
                        editor._showBones = show;
                        return null;
                    case "sockets":
                        editor._showSockets = show;
                        return null;
                    case "prop" when args.Length > 3:
                        if (tree.MatchProp(args[3]) is not { } prop) return $"meshoutliner: no prop `{args[3]}` ({editor.PropNames(tree)})";
                        editor.SetPropHidden(prop.Name, !show);
                        return null;
                    case "body":
                        // The parent row's eye, as its click (shown again: the view it had).
                        if (editor.BodyEye == null) return $"meshoutliner: {editor.Document.Name} has no body to show (a kit, or not a variant)";
                        editor.SetBodyVisible(show);
                        return null;
                }
                return OutlinerUsage;
            }
            case "select" when args.Length > 3:
            {
                var name = args[3];
                switch (args[2].ToLowerInvariant())
                {
                    case "bone":
                    {
                        var bone = editor.ResolveBone(name);
                        if (bone == null) return $"meshoutliner: no bone `{name}`";
                        editor.PickBone(bone);
                        return null;
                    }
                    case "socket":
                    {
                        var socket = editor._document.Source.Sockets.Find(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                        if (socket == null) return $"meshoutliner: no socket `{name}`";
                        editor.PickSocket(socket.Name);
                        return null;
                    }
                    case "clip":
                    {
                        if (MeshOutlinerTree.IsBindPoseName(name)) { editor.PickClip(null); return null; }
                        var clip = editor._pose.Clips.Find(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                        if (clip == null) return $"meshoutliner: no clip `{name}` ({editor.ClipNames()})";
                        editor.PickClip(clip.Name);
                        return null;
                    }
                    case "body":
                    {
                        var bone = editor.ResolveBone(name);
                        if (bone == null || editor._document.Source.Ragdoll?.FindBody(bone) == null) return $"meshoutliner: no body on `{name}`";
                        editor.PickBody(bone);
                        return null;
                    }
                }
                return OutlinerUsage;
            }
            case "fold" or "unfold" when args.Length > 2:
            {
                var open = args[1].Equals("unfold", StringComparison.OrdinalIgnoreCase);
                if (!args[2].Contains('/'))
                {
                    if (args[2] != PlanesSection && !tree.Sections().Any(s => s.Section.Equals(args[2], StringComparison.OrdinalIgnoreCase))) return $"meshoutliner: no section `{args[2]}`";
                    if (open) editor._closedSections.Remove(args[2]);
                    else editor._closedSections.Add(args[2]);
                    return null;
                }
                if (tree.Find(args[2]) is not { } node) return $"meshoutliner: no row `{args[2]}`";
                editor.SetOpen(node, open);
                return null;
            }
            case "hover" when args.Length > 3:
            {
                // The mouse onto a row drawn last frame, or its arrow or eye (then `click`); `body`
                // is a variant's parent row.
                var hoverNode = args[3].Equals("body", StringComparison.OrdinalIgnoreCase)
                    ? tree.Mesh.Find(n => n.Kind == MeshOutlinerKind.Parent) : tree.Find(args[3]);
                if (hoverNode is not { } node) return $"meshoutliner: no row `{args[3]}`";
                if (!editor._rowIds.TryGetValue(node.Key, out var ids)) return $"meshoutliner: row `{args[3]}` isn't drawn (folded away, or scrolled out of view?)";
                var target = args[2].ToLowerInvariant() switch { "fold" => ids.Fold, "eye" => ids.Eye, "row" => ids.Row, _ => WidgetId.None };
                if (target.IsNone) return OutlinerUsage;
                var rect = UI.GetElementWorldRect(target);
                if (rect.Width <= 0) return $"meshoutliner: row `{args[3]}` has no {args[2]} drawn";
                EditorAutomation.MoveToUI(rect.Center);
                return null;
            }
            case "reveal" when args.Length > 2:
                if (tree.Find(args[2]) is not { } revealed) return $"meshoutliner: no row `{args[2]}`";
                editor.Reveal(revealed);
                return null;
            case "info":
                Log.Info("meshoutliner: " + editor.OutlinerText(tree));
                return null;
            case "expect" when args.Length > 2:
                return editor.ExpectOutliner(tree, args);
        }
        return OutlinerUsage;
    }

    private string? ExpectOutliner(MeshOutlinerTree tree, string[] args)
    {
        switch (args[2].ToLowerInvariant())
        {
            case "visible" or "hidden" when args.Length > 3:
            {
                var want = args[2].Equals("visible", StringComparison.OrdinalIgnoreCase);
                bool have;
                switch (args[3].ToLowerInvariant())
                {
                    case "skeleton" or "bones": have = _showBones; break;
                    case "sockets": have = _showSockets; break;
                    case "body":
                        if (BodyEye is not { } eye) return $"meshoutliner: {Document.Name} has no body to show (a kit, or not a variant)";
                        have = eye;
                        break;
                    case "prop" when args.Length > 4:
                    {
                        if (tree.MatchProp(args[4]) is not { } prop) return $"meshoutliner: no prop `{args[4]}` ({PropNames(tree)})";
                        var shown = FindShownProp(prop.Name);
                        have = !IsPropHidden(prop.Name);
                        // What the view draws agrees with the eye.
                        if (shown >= 0 && _propPreview.IsDrawn(shown, _hiddenProps) != have)
                            return $"meshoutliner: prop `{prop.Name}`'s eye and the view disagree";
                        break;
                    }
                    default: return OutlinerUsage;
                }
                return have == want ? null : $"meshoutliner: expected {args[3]}{(args.Length > 4 ? " " + args[4] : "")} {args[2]}, it is {(have ? "visible" : "hidden")}";
            }
            case "row" when args.Length > 3:
            {
                if (tree.Find(args[3]) is not { } node) return $"meshoutliner: no row `{args[3]}`";
                if (args.Length < 5) return null;
                var shown = IsRowShown(tree, node);
                return args[4].ToLowerInvariant() switch
                {
                    "shown" => shown ? null : $"meshoutliner: row `{args[3]}` is folded away",
                    "folded" => shown ? $"meshoutliner: row `{args[3]}` is shown" : null,
                    _ => OutlinerUsage,
                };
            }
            case "chosen" when args.Length > 3:
            {
                if (tree.Find(args[3]) is not { } node) return $"meshoutliner: no row `{args[3]}`";
                return IsChosen(node) ? null : $"meshoutliner: row `{args[3]}` isn't chosen ({OutlinerText(tree)})";
            }
            case "highlight" when args.Length > 4:
            {
                var have = args[3].Equals("socket", StringComparison.OrdinalIgnoreCase) ? _highlightSocket : _highlightBone;
                var want = args[4] is "none" or "-" ? null : args[3].Equals("socket", StringComparison.OrdinalIgnoreCase) ? args[4] : ResolveBone(args[4]) ?? args[4];
                return string.Equals(have, want, StringComparison.OrdinalIgnoreCase) ? null : $"meshoutliner: expected {args[3]} highlight {want ?? "none"}, is {have ?? "none"}";
            }
        }
        return OutlinerUsage;
    }

    // Drawn now: its section open, every row above it open.
    private bool IsRowShown(MeshOutlinerTree tree, MeshOutlinerNode node)
    {
        var section = node.Path[..node.Path.IndexOf('/')];
        if (_closedSections.Contains(section)) return false;
        return MeshOutlinerTree.Ancestors(node).All(IsOpen);
    }

    private string PropNames(MeshOutlinerTree tree)
    {
        var props = tree.All().Where(n => n.Kind == MeshOutlinerKind.Prop).Select(n => n.Name).ToList();
        return props.Count == 0 ? "no props" : "props " + string.Join(", ", props);
    }

    private string OutlinerText(MeshOutlinerTree tree)
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"sections {string.Join(" ", tree.Sections().Where(s => s.Rows.Count > 0).Select(s => s.Section + (_closedSections.Contains(s.Section) ? "(folded)" : "")))}");
        if (_soloProp != null) text.Append($"; solo {_soloProp}");
        text.Append($"; skeleton {(_showBones ? "shown" : "hidden")}, sockets {(_showSockets ? "shown" : "hidden")}, hidden props {(_hiddenProps.Count == 0 ? "none" : string.Join(" ", _hiddenProps))}");
        text.Append($"; chosen bone {ChosenBone ?? "none"}, highlight socket {_highlightSocket ?? "none"}");
        var shown = tree.All().Where(n => IsRowShown(tree, n)).ToList();
        text.Append(CultureInfo.InvariantCulture, $"; {shown.Count} rows shown:");
        foreach (var node in shown.Take(80))
            text.Append(' ').Append(node.Path).Append(IsChosen(node) ? "*" : "");
        if (shown.Count > 80) text.Append(" ...");
        return text.ToString();
    }
}
