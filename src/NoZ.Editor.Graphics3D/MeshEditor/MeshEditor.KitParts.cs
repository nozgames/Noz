//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A kit's parts in object mode (Blender's): the body, the items, the kit's props and effects
//  (the model: MeshKitParts.cs). A static mesh's face groups are parts the same way, through the
//  same selection, outline, hide set and verbs (MeshEditor.PartEdit.cs: its Tab edits a part in
//  place).
//
//    hide        every part has an eye in the outliner (MESH: the body's parent row and each item;
//                PROPS and EFFECTS as before); H hides the selected parts, Shift+H the others,
//                Alt+H shows every part again. A hidden part is not drawn and not picked. One hide
//                set per kit (MeshKitHidden), kept per user across restarts in `.noz/project.cfg`,
//                never in the .mesh or its .meta: view state, no undo step, nothing modified.
//    in context  an item, the body or a prop opened from the kit (nested) lists the kit's body,
//                items and props in its outliner's MESH section, each with its eye on the same hide set
//                (the pauldron hidden while painting the wrist band is hidden in the kit too), the
//                part being edited the chosen row. In that editor's View a row's click selects a
//                part of the kit (Shift adds) and H / Shift+H / Alt+H, A / Alt+A act on the kit's
//                parts as on faces, a part as a whole (never the one edited). The kit drawn around it leaves the hidden parts out; a
//                hidden body is not drawn under the item either. The breadcrumb's context eye
//                still hides the whole kit.
//    select      in View (the kit's mode until Animate or Ragdoll) a click on a part selects it
//                (drawn with Blender's orange outline, View3D.Outline.cs: the active one light
//                orange, over a light tint; its outliner row chosen),
//                Shift+click adds one or takes the active one out, a click on nothing or Alt+A
//                clears, A selects every part shown. The outliner's rows select the same way (a
//                prop row in View too; in Animate it places the prop as before).
//    Tab         with a part selected, Tab opens the active one nested in the kit's context (as
//                its Open; the body is edited in the kit, seamlessly: MeshEditor.KitBody.cs);
//                Tab there closes back to the kit with the part still selected (an
//                Open from the outliner leaves it selected too), and Tab again goes back in, in
//                the mode that editor was left in (its document's remembered mode: weight paint,
//                UV paint, face select ...). With nothing selected Tab leaves the kit as it leaves
//                every editor (nested: back to the opener; the root: the workspace).
//    any holder  a rigged mesh that holds props (arms and their guns) has no parts, but the prop
//                picked in its View or at the Bind Pose (MeshEditor.Placed.cs, MeshEditor.Rest.cs)
//                is outlined as a part is, Tab opens it and X removes it.
//
//  Script verb `meshkit` (MeshEditor.Kit.cs): select <part>|none [add] | selectall | hide <part> |
//  show <part> | hideselected | showall | tab | hover row|eye|part <part> (the mouse onto its
//  outliner row or eye, or onto a pixel of the view where it is drawn and picked; then `click`) |
//  parts | expect selected <part>|none [active] | expect hidden|shown <part> | expect hiddencount <n> |
//  expect editing body|none|<part> (MeshEditor.KitBody.cs).
//  A part: `body`, `item:<name>`, `prop:<name>`, `effect:<name>` or a bare item, prop or effect
//  name. From an editor nested in a kit the hide verbs and expects act on that kit. `state` has
//  `meshKit` (kit, selection, active, hidden, editing).
//

using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor
{
    // Under the outline: a light tint, as Blender's selected objects have none (the outline says it).
    private static readonly Color KitSelectedTint = new(1f, 0.55f, 0.1f, 0.14f);
    private static readonly Color KitActiveTint = new(1f, 0.72f, 0.3f, 0.2f);

    private readonly MeshKitSelection _kitSelection = new();
    private int _kitHiddenSeen = -1;
    private HashSet<string>? _kitPropsSynced;
    private HashSet<string>? _kitEffectsSynced;
    private readonly List<Vector3> _kitTriangles = [];
    private FaceVertex3D[] _kitTintVertices = [];
    private uint[] _kitTintIndices = [];
    private FaceMesh3D? _kitTintFaces;
    private FaceMesh3D? _kitOutlineFaces;
    private readonly List<(int End, int Mark)> _kitMarks = [];
    private int _kitTintCount;
    private int _kitOutlineCount;
    private int _kitSelectedFaces;
    private string? _kitLastPick;
    private static bool _kitStateRegistered;

    // A static mesh's face groups are parts too (MeshEditor.PartEdit.cs): picked, selected,
    // hidden and edited one at a time as a kit's are (a rigged mesh's groups are its skin).
    private bool HasPlainParts => !IsKit && !IsRigged && _document.SourceError == null && _document.Source.Groups.Count > 0;
    private bool HasObjectParts => IsKit || HasPlainParts;

    // The mesh whose parts this editor shows: itself (a kit, a static mesh with parts), or the
    // kit it is nested in.
    private MeshEditor? KitOwner => HasObjectParts ? this : KitUnder;

    // The hide set this editor draws by (null: not a kit, nor nested in one).
    private MeshKitHidden? KitHide => KitOwner is { } kit ? MeshKitHidden.For(kit.Document.Name) : null;

    private bool KitPartHidden(string part) => KitHide?.IsHidden(part) == true;

    // In its kit's context (shown), an item whose kit hides the body: no body under it either.
    private bool KitHidesBody => ContextKit is { } kit && MeshKitHidden.For(kit.Document.Name).IsHidden(MeshKitPart.Body);

    private List<string> KitPartNames() => IsKit
        ? MeshKitPart.Of(_document.Source, EffectBindingsShown(_document.Source).Select(b => b.Name))
        : MeshKitPart.OfPlain(_document.Source, Document.Name, EffectBindingsShown(_document.Source).Select(b => b.Name));

    private void RegisterKitState()
    {
        if (_kitStateRegistered) return;
        _kitStateRegistered = true;
        EditorAutomation.RegisterState("meshKit", () => Workspace.ActiveEditor is MeshEditor editor ? editor.KitState() : null);
    }

    // ---- the hide set ----

    // The props' eyes (this editor's own set, without a solo's) and, of a kit, the effects' agree
    // with the mesh's hide set: an eye changed here goes into the set, a change from elsewhere (a
    // nested editor's KIT rows, a verb, H) comes back into the eyes.
    private void SyncKitHidden()
    {
        var store = MeshKitHidden.For(Document.Name);
        var props = NormalHiddenProps;
        HashSet<string> effects = HasObjectParts ? _hiddenEffects : [];
        if (_kitPropsSynced != null && (!props.SetEquals(_kitPropsSynced) || !effects.SetEquals(_kitEffectsSynced!)))
        {
            store.SetProps(props);
            store.SetEffects(effects);
        }
        else if (_kitPropsSynced == null || store.Revision != _kitHiddenSeen)
        {
            props.Clear();
            props.UnionWith(store.Props());
            effects.Clear();
            effects.UnionWith(store.Effects());
            _hiddenRevision++;
        }
        _kitHiddenSeen = store.Revision;
        _kitPropsSynced = [.. props];
        _kitEffectsSynced = [.. effects];
        _kitSelection.Keep(p => !store.IsHidden(p));
    }

    // The composed surface's faces left out: the hidden body and items, and what the editor
    // nested over the kit draws itself.
    private void ApplyKitOmits(int omitItem = -1, bool omitBody = false)
    {
        if (_document.Source.Kit is not { } kit)
        {
            _surface.SetOmitted([]);
            return;
        }
        var hide = MeshKitHidden.For(Document.Name);
        MeshKitPart.Omits(kit, hide.IsHidden, omitItem, omitBody, _omitRanges);
        _surface.SetOmitted(CollectionsMarshal.AsSpan(_omitRanges));
    }

    // The kit whose parts H / Shift+H / Alt+H, A and Alt+A act on: this kit, or, in View, the kit
    // this part is edited in (its MESH rows select them; the part edited is never hidden).
    // A static mesh's own parts in its View (editing one, H hides faces as ever).
    private MeshEditor? KitActing => IsKit ? this : IsViewing && HasPlainParts ? this : IsViewing && KitContextParts ? KitUnder : null;

    // The part this editor is of its kit (null: the kit itself).
    private string? KitEditingOf(MeshEditor kit) => kit == this ? null : kit.KitChildPart(this);

    private bool KitHideSelected(bool unselected)
    {
        if (KitActing is not { } kit) return false;
        var hide = MeshKitHidden.For(kit.Document.Name);
        var editing = KitEditingOf(kit);
        var selected = kit._kitSelection.Parts.Where(p => p != editing).ToList();
        if (unselected)
            hide.Hide(kit.KitPartNames().Where(p => MeshKitPart.Selectable(p) && p != editing && !kit._kitSelection.Contains(p)).ToList());
        else if (selected.Count == 0)
            Log.Info($"{kit.Document.Name}: H hides the selected parts (click one in the view or its outliner row)");
        else
            hide.Hide(selected);
        kit.SyncKitHidden();
        return true;
    }

    private bool KitShowAll()
    {
        if (KitActing is not { } kit) return false;
        MeshKitHidden.For(kit.Document.Name).ShowAll();
        kit.SyncKitHidden();
        return true;
    }

    private bool KitDeselect()
    {
        if (KitActing is not { } kit) return false;
        kit._kitSelection.Clear();
        return true;
    }

    private bool KitSelectAll()
    {
        if (KitActing is not { } kit) return false;
        var hide = MeshKitHidden.For(kit.Document.Name);
        var editing = KitEditingOf(kit);
        kit._kitSelection.SelectAll(kit.KitPartNames().Where(p => MeshKitPart.Selectable(p) && p != editing && !hide.IsHidden(p)));
        return true;
    }

    // ---- picking and selecting ----

    // View on a kit: a click picks a part (Shift: adds or takes the active one out).
    private bool UpdateKitPick()
    {
        if (!HasObjectParts || !View.IsOverScene || View.IsDragging) return false;
        var extend = false;
        if (!View3DControls.WasPressed(View3DAction.Select, out _))
        {
            if (!View3DControls.WasPressed(View3DAction.SelectExtend, out _)) return false;
            extend = true;
        }
        var part = PickKitPartAt(View.MouseViewPixels);
        _kitLastPick = part ?? "nothing";
        // One thing at a time: an effect, socket, camera or prop picked before goes (a click on
        // nothing clears it too; MeshEditor.Placed.cs).
        if (!extend || part != null) ClearPicked(keepParts: true);
        _kitSelection.Click(part, extend);
        return true;
    }

    // Where the composed surface is drawn now: posed, or rest.
    private ReadOnlySpan<Vector3> KitPositions()
    {
        // A static mesh's parts moving in View: where the transform shows them (MeshEditor.Placed.cs).
        if (_xformParts && _xformPositions.Length == _document.Source.Vertices.Count) return _xformPositions;
        if (IsRigged)
        {
            SyncPose();
            if (_pose.Posed)
            {
                _pose.Evaluate();
                return _pose.Positions;
            }
        }
        return CollectionsMarshal.AsSpan(_document.Source.Vertices);
    }

    // The part under a view pixel: the nearest of the surface's faces and the props drawn.
    private string? PickKitPartAt(Vector2 pixel)
    {
        var source = _document.Source;
        if (!HasObjectParts) return null;
        var (origin, direction) = View.TransformView.Ray(pixel);
        var hide = MeshKitHidden.For(Document.Name);
        var best = source.Kit is { } kit
            ? MeshKitPart.Pick(source, kit, KitPositions(), origin, direction, hide.IsHidden, out var distance)
            : MeshKitPart.PickPlain(source, Document.Name, KitPositions(), origin, direction, hide.IsHidden, out distance);
        if (_propPreview.Count > 0)
        {
            var hit = _propPreview.Pick(origin, direction, distance, PropsHiddenNow(), out _);
            if (hit >= 0) best = MeshKitPart.Prop(TopProp(_propPreview.Name(hit)));
        }
        return best;
    }

    // A prop nested in another goes with its holder.
    private static string TopProp(string name)
    {
        var slash = name.IndexOf('/');
        return slash > 0 ? name[..slash] : name;
    }

    // An outliner row of a part: selects as a click in the view does.
    private void KitRowPick(string part)
    {
        ClearPicked(keepParts: true);
        _kitSelection.Click(part, Input.IsShiftDown(InputScope.All));
    }

    // The selection over the surface: each part's triangles where they are drawn, tinted.
    // The selected parts drawn as selected: Blender's object outline (View3D.Outline.cs), orange
    // around each, light orange around the active one, whatever their colour, over what they lie
    // on; and a light tint over them. The outline's mask is every part shown, at its own depth,
    // the selected ones marked, so a part in front of a selected one hides its outline there.
    // The mask is drawn before the view draws anything this frame (with this frame's camera,
    // pose and props), the outline and the tint with the overlays (DrawKitSelection).
    private void PrepareKitOutline()
    {
        _kitTintCount = 0;
        _kitOutlineCount = 0;
        _kitSelectedFaces = 0;
        var prop = OutlinedProp;
        if (prop == null && (!HasObjectParts || !IsViewing || _kitSelection.Count == 0)) return;
        var kit = _document.Source.Kit;
        SyncKitHidden();
        PrepareProps();
        var positions = KitPositions();
        var hide = MeshKitHidden.For(Document.Name);
        var hiddenProps = PropsHiddenNow();

        // The parts shown, the selected ones last (each corner's id its mark).
        _kitTriangles.Clear();
        _kitMarks.Clear();
        int firstSelected;
        if (prop != null)
        {
            AppendSurface(positions);
            var top = TopProp(prop);
            foreach (var binding in _document.Source.PropBindings)
                if (binding.Parent < 0 && binding.Name != top)
                    AppendKitPart(null, MeshKitPart.Prop(binding.Name), positions, hiddenProps, Outline3D.None);
            firstSelected = _kitTriangles.Count;
            AppendKitPart(null, MeshKitPart.Prop(prop), positions, hiddenProps, Outline3D.Active);
        }
        else
        {
            foreach (var part in KitPartNames())
                if (MeshKitPart.Selectable(part) && !hide.IsHidden(part) && !_kitSelection.Contains(part))
                    AppendKitPart(kit, part, positions, hiddenProps, Outline3D.None);
            firstSelected = _kitTriangles.Count;
            foreach (var part in _kitSelection.Parts)
                AppendKitPart(kit, part, positions, hiddenProps, part == _kitSelection.Active ? Outline3D.Active : Outline3D.Selected);
        }
        var count = _kitTriangles.Count;
        if (count == firstSelected) return;

        EnsureKitFaces(count);
        var m = 0;
        for (var i = 0; i < count; i++)
        {
            while (i >= _kitMarks[m].End) m++;
            var mark = _kitMarks[m].Mark;
            var tint = mark == Outline3D.Active ? KitActiveTint : mark == Outline3D.Selected ? KitSelectedTint : Color.Transparent;
            _kitTintVertices[i] = new FaceVertex3D(_kitTriangles[i], mark, tint);
        }
        _kitOutlineFaces ??= FaceMesh3D.Create("MeshEditor kit outline mask", [], [], _kitTintVertices.Length, _kitTintIndices.Length, dynamic: true);
        _kitTintFaces ??= FaceMesh3D.Create("MeshEditor kit selection", [], [], _kitTintVertices.Length, _kitTintIndices.Length, dynamic: true);
        if (_kitOutlineFaces == null || _kitTintFaces == null) return;
        _kitOutlineFaces.Update(_kitTintVertices.AsSpan(0, count), _kitTintIndices.AsSpan(0, count));
        _kitSelectedFaces = count - firstSelected;
        _kitTintFaces.Update(_kitTintVertices.AsSpan(firstSelected, _kitSelectedFaces), _kitTintIndices.AsSpan(0, _kitSelectedFaces));

        if (!View.BeginOutline()) return;
        View.DrawOutlineFaces(_kitOutlineFaces);
        View.EndOutlineMask();
        _kitOutlineCount = _kitSelectedFaces / 3;
    }

    // The one prop selected in a mesh whose props aren't its parts (a rigged one that holds them),
    // in View or at the Bind Pose: outlined as a selected part is.
    private string? OutlinedProp => !HasObjectParts && (IsViewing || IsRestEdit) ? _restProp : null;

    // The mesh's whole drawn surface into the outline's mask: it hides what is behind it.
    private void AppendSurface(ReadOnlySpan<Vector3> positions)
    {
        foreach (var group in _document.Source.Groups)
        {
            if (!group.Drawn) continue;
            foreach (var face in group.Faces)
            {
                var v = face.Vertices;
                for (var k = 1; k + 1 < v.Length; k++)
                {
                    if ((uint)v[0] >= (uint)positions.Length || (uint)v[k] >= (uint)positions.Length || (uint)v[k + 1] >= (uint)positions.Length) continue;
                    _kitTriangles.Add(positions[v[0]]);
                    _kitTriangles.Add(positions[v[k]]);
                    _kitTriangles.Add(positions[v[k + 1]]);
                }
            }
        }
        _kitMarks.Add((_kitTriangles.Count, Outline3D.None));
    }

    private void DrawKitSelection()
    {
        if (_kitSelectedFaces == 0 || _kitTintFaces == null) return;
        View.DrawFaces(_kitTintFaces, seeThrough: true, behindFade: 0.85f);
        _kitTintCount = _kitSelectedFaces / 3;
        View.DrawOutline();
    }

    // Frame Selected in View on a kit (or a part edited in it): the selected parts where they are
    // drawn (their triangles, posed; a prop's as held), null with none selected or none drawn.
    private (Vector3 Min, Vector3 Max)? KitSelectionBounds()
    {
        if (KitActing is not { } kit || !kit.HasObjectParts || (kit == this && !IsViewing)) return null;
        if (kit._kitSelection.Count == 0) return null;
        var parts = kit._document.Source.Kit;
        kit.SyncKitHidden();
        kit.PrepareProps();
        var positions = kit.KitPositions();
        var hiddenProps = kit.PropsHiddenNow();
        _kitFrameTriangles.Clear();
        foreach (var part in kit._kitSelection.Parts)
        {
            if (MeshKitPart.IsProp(part, out var prop)) kit._propPreview.AppendTriangles(prop, _kitFrameTriangles, hiddenProps);
            else if (parts != null) MeshKitPart.Triangles(kit._document.Source, parts, part, positions, _kitFrameTriangles);
            else MeshKitPart.PlainTriangles(kit._document.Source, kit.Document.Name, part, positions, _kitFrameTriangles);
        }
        if (_kitFrameTriangles.Count == 0) return null;
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var p in _kitFrameTriangles)
        {
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        return (min, max);
    }

    private readonly List<Vector3> _kitFrameTriangles = [];

    private void AppendKitPart(MeshKit? kit, string part, ReadOnlySpan<Vector3> positions, IReadOnlySet<string> hiddenProps, int mark)
    {
        if (MeshKitPart.IsProp(part, out var prop)) _propPreview.AppendTriangles(prop, _kitTriangles, hiddenProps);
        else if (kit != null) MeshKitPart.Triangles(_document.Source, kit, part, positions, _kitTriangles);
        else MeshKitPart.PlainTriangles(_document.Source, Document.Name, part, positions, _kitTriangles);
        _kitMarks.Add((_kitTriangles.Count, mark));
    }

    private void EnsureKitFaces(int count)
    {
        if (_kitTintVertices.Length >= count) return;
        _kitTintVertices = new FaceVertex3D[count + count / 2];
        _kitTintIndices = new uint[_kitTintVertices.Length];
        for (var i = 0; i < _kitTintIndices.Length; i++) _kitTintIndices[i] = (uint)i;
        _kitTintFaces?.Dispose();
        _kitTintFaces = null;
        _kitOutlineFaces?.Dispose();
        _kitOutlineFaces = null;
    }

    private void DisposeKitParts()
    {
        _kitTintFaces?.Dispose();
        _kitTintFaces = null;
        _kitOutlineFaces?.Dispose();
        _kitOutlineFaces = null;
    }

    // ---- Tab ----

    // Tab (the view's Exit Edit Mode): into the selected part of a kit (a static mesh's part: edited
    // in place, MeshEditor.PartEdit.cs) or the prop selected in any other mesh, back to View from
    // editing a part, else out as everywhere.
    private void TabKey()
    {
        if (View.IsTransforming || View.IsModal) return;
        if (OutlinedProp is { } prop && OpenPropNested(prop)) return;
        var active = HasObjectParts && (IsKit || IsViewing) ? _kitSelection.Active : null;
        switch (MeshKitPart.Tab(HasObjectParts, active, _partEdit != null && !IsViewing))
        {
            case MeshKitPart.TabAction.BackToView:
                EnterView();
                return;
            case MeshKitPart.TabAction.EditPart:
                if (EditPlainPart(active!, null)) return;
                break;
            // The body: edited in the kit in its last mode (MeshEditor.KitBody.cs); another part nested.
            case MeshKitPart.TabAction.OpenPart:
                if (active == MeshKitPart.Body ? OpenPartToEdit(active, null) : OpenKitPart(active!)) return;
                break;
        }
        Workspace.EndEdit();
    }

    private bool OpenKitPart(string part)
    {
        if (MeshKitPart.IsProp(part, out var held)) return OpenPropNested(held);
        if (_document is not SkinnedMeshDocument skinned) return false;
        if (part == MeshKitPart.Body) return skinned.OpenParent();
        if (MeshKitPart.IsItem(part, out var item))
        {
            var index = FindItem(item);
            return index >= 0 && skinned.OpenItem(index);
        }
        return false;
    }

    // The part an editor nested over this kit is (null: none of its parts).
    private string? KitChildPart(MeshEditor child)
    {
        if (!HasObjectParts || child.Context is not { } context) return null;
        if (context.Kind == PropContext) return MeshKitPart.Prop(TopProp(context.Name));
        if (!IsKit) return null;
        var at = KitChildIndex(child);
        if (at == -1) return MeshKitPart.Body;
        if (at >= 0 && _document.Source.Kit is { } kit) return MeshKitPart.Item(MeshKitPart.ItemName(kit.ItemFiles[at]));
        return null;
    }

    // Back from a part (Tab, the breadcrumb): it stays selected, the active one.
    private void KitResumedFrom(DocumentEditor closed)
    {
        if (closed is not MeshEditor child || KitChildPart(child) is not { } part) return;
        _kitSelection.Returned(part);
    }

    // ---- the outliner ----

    // A part edited in its kit lists the kit's parts in its MESH section.
    private bool KitContextParts => !IsKit && KitUnder is { } kit && kit._document.Source.Kit is not null;

    // The kit's parts, each with its eye on the kit's hide set; the part edited is the chosen row.
    private void KitContextRows()
    {
        if (KitUnder is not { } kit) return;
        var hide = MeshKitHidden.For(kit.Document.Name);
        var editing = kit.KitChildPart(this);
        {
            // The kit's meshes: the body, the items, then its props (not shown otherwise in a
            // part's own editor), no icon, no tag. The part edited is the chosen row; in View a
            // click selects another (Shift adds) for H / Shift+H.
            foreach (var part in kit.KitPartNames())
            {
                if (part != MeshKitPart.Body && !MeshKitPart.IsItem(part, out _) && !MeshKitPart.IsProp(part, out _)) continue;
                if (!NextRow(out var ids)) continue;
                _rowIds["kit:" + part] = ids;
                var mine = part == editing;
                var hidden = !mine && hide.IsHidden(part);
                var selected = !mine && IsViewing && kit._kitSelection.Contains(part);
                var label = KitPartLabel(kit, part);
                var row = EditorOutliner.BeginTreeRow(ids, 1, null, label, chosen: mine || selected, dim: hidden,
                    eye: mine ? null : !hidden, eyeColumn: true, foldColumn: false);
                EditorOutliner.EndTreeRow(ref row);
                if (!mine) EditorInspector.Tooltip(ids.Eye, (hidden ? "Show " : "Hide ") + $"{label} (in {kit.Document.Name}, here and in the kit)");
                EditorInspector.Tooltip(ids.Row, mine
                    ? IsSeamless ? $"{label}: the body, edited in {kit.Document.Name} (saved to its own file, worn by every kit of it; Tab or View: back to the kit)" : $"{label}: edited here, in {kit.Document.Name}'s context"
                    : $"{label}: part of {kit.Document.Name}, drawn around this one");
                if (row.EyeToggled) hide.Toggle(part);
                else if (row.Pressed && !mine && IsViewing) kit._kitSelection.Click(part, Input.IsShiftDown(InputScope.All));
            }
        }
    }

    // A part's name (the body comes first; no kind word).
    private static string KitPartLabel(MeshEditor kit, string part)
    {
        if (part == MeshKitPart.Body) return kit.ParentName;
        if (MeshKitPart.IsItem(part, out var item)) return item;
        if (MeshKitPart.IsProp(part, out var prop)) return prop;
        MeshKitPart.IsEffect(part, out var effect);
        return effect;
    }

    // ---- script ----

    private string? RunKitPartVerb(string[] args)
    {
        var owner = KitOwner;
        if (owner == null) return $"meshkit: {Document.Name} has no parts (not a kit, nor a static mesh, nor nested in a kit)";
        var hide = MeshKitHidden.For(owner.Document.Name);
        var parts = owner.KitPartNames();
        string? Part(int i) => args.Length > i ? MeshKitPart.Parse(args[i], parts) : null;
        string NoPart(int i) => $"meshkit: no part `{(args.Length > i ? args[i] : "")}` ({string.Join(", ", parts)})";
        switch (args[1].ToLowerInvariant())
        {
            case "parts":
                Log.Info($"meshkit: {owner.Document.Name}: parts {string.Join(" ", parts)}; selected {owner._kitSelection}; hidden {hide}");
                return null;
            case "select":
            {
                if (!HasObjectParts) return "meshkit: select: open the kit (the parts are selected there)";
                if (args.Length > 2 && args[2] is "none" or "-")
                {
                    _kitSelection.Clear();
                    return null;
                }
                if (Part(2) is not { } part || !MeshKitPart.Selectable(part)) return NoPart(2);
                _kitSelection.Click(part, args.Length > 3 && args[3] is "add" or "shift");
                return null;
            }
            case "selectall":
                return KitSelectAll() ? null : "meshkit: selectall: not a kit, nor a static mesh in View";
            case "hide" or "show":
            {
                if (Part(2) is not { } part) return NoPart(2);
                hide.Set(part, args[1].Equals("hide", StringComparison.OrdinalIgnoreCase));
                return null;
            }
            case "hideselected":
                return KitHideSelected(false) ? null : "meshkit: hideselected: not a kit, nor a static mesh in View";
            case "showall":
                hide.ShowAll();
                return null;
            case "tab":
                TabKey();
                _kitVerbFrames = false;
                EditorAutomation.Insert("frames 4");
                return null;
            case "hover" when args.Length > 3:
            {
                if (Part(3) is not { } part) return NoPart(3);
                switch (args[2].ToLowerInvariant())
                {
                    case "row" or "eye":
                    {
                        if (!_rowIds.TryGetValue("kit:" + part, out var ids)) return $"meshkit: hover: {part}'s row isn't drawn (folded away, or scrolled out of view?)";
                        var rect = UI.GetElementWorldRect(args[2].Equals("eye", StringComparison.OrdinalIgnoreCase) ? ids.Eye : ids.Row);
                        if (rect.Width <= 0) return $"meshkit: hover: {part} has no {args[2]} drawn";
                        EditorAutomation.MoveToUI(rect.Center);
                        return null;
                    }
                    case "part":
                    {
                        if (!HasObjectParts) return "meshkit: hover part: open the kit or the mesh";
                        if (KitPixelOf(part) is not { } pixel) return $"meshkit: hover part: {part} isn't where a click picks it in the view";
                        var at = View.ViewToWindow(pixel);
                        EditorAutomation.Insert(FormattableString.Invariant($"move {at.X:0.#} {at.Y:0.#}"), "frames 1");
                        return null;
                    }
                }
                return KitUsage;
            }
            case "expect" when args.Length > 3:
                switch (args[2].ToLowerInvariant())
                {
                    case "selected":
                    {
                        var selection = owner._kitSelection;
                        if (args[3] is "none" or "-") return selection.Count == 0 ? null : $"meshkit: expected nothing selected, selected {selection}";
                        if (Part(3) is not { } part) return NoPart(3);
                        if (!selection.Contains(part)) return $"meshkit: expected {part} selected, selected {selection}";
                        return args.Length > 4 && args[4] == "active" && selection.Active != part ? $"meshkit: expected {part} active, selected {selection}" : null;
                    }
                    case "hidden" or "shown":
                    {
                        if (Part(3) is not { } part) return NoPart(3);
                        var want = args[2].Equals("hidden", StringComparison.OrdinalIgnoreCase);
                        return hide.IsHidden(part) == want ? null : $"meshkit: expected {part} {args[2]}, hidden {hide}";
                    }
                    case "editing":
                        return ExpectKitEditing(args);
                    case "hiddencount":
                        return int.TryParse(args[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n == hide.Count
                            ? null : $"meshkit: expected {args[3]} hidden, hidden {hide}";
                }
                return KitUsage;
        }
        return KitUsage;
    }

    private static bool IsKitPartVerb(string[] args) =>
        args[1].ToLowerInvariant() is "parts" or "select" or "selectall" or "hide" or "show" or "hideselected" or "showall" or "tab" or "hover" ||
        args[1].Equals("expect", StringComparison.OrdinalIgnoreCase) && args.Length > 2 &&
        (args[2].ToLowerInvariant() is "selected" or "shown" or "hiddencount" or "editing" ||
         // `expect hidden <n>` is the body's faces hidden under the items (a number).
         args[2].Equals("hidden", StringComparison.OrdinalIgnoreCase) && args.Length > 3 && !int.TryParse(args[3], out _));

    // A view pixel where the part is drawn and a click picks it: of a sample of its triangles'
    // middles, the one nearest the middle of the others on screen.
    private Vector2? KitPixelOf(string part)
    {
        var source = _document.Source;
        if (!HasObjectParts) return null;
        var triangles = new List<Vector3>();
        if (MeshKitPart.IsProp(part, out var prop)) _propPreview.AppendTriangles(prop, triangles);
        else if (source.Kit is { } kit) MeshKitPart.Triangles(source, kit, part, KitPositions(), triangles);
        else MeshKitPart.PlainTriangles(source, Document.Name, part, KitPositions(), triangles);
        var count = triangles.Count / 3;
        if (count == 0) return null;
        var step = Math.Max(1, count / 300);
        var pixels = new List<Vector2>();
        var size = View.TargetPixels;
        for (var t = 0; t < count; t += step)
        {
            var middle = (triangles[t * 3] + triangles[t * 3 + 1] + triangles[t * 3 + 2]) / 3f;
            if (View.Project(middle, out var p) && p.X > 2 && p.Y > 2 && p.X < size.X - 2 && p.Y < size.Y - 2) pixels.Add(p);
        }
        if (pixels.Count == 0) return null;
        var centre = Vector2.Zero;
        foreach (var p in pixels) centre += p;
        centre /= pixels.Count;
        foreach (var p in pixels.OrderBy(p => Vector2.DistanceSquared(p, centre)).Take(60))
            if (PickKitPartAt(p) == part) return p;
        return null;
    }

    private JsonNode? KitState()
    {
        if (KitOwner is not { } owner) return null;
        var hide = MeshKitHidden.For(owner.Document.Name);
        // As JsonNodes: JsonArray.Add<T> needs reflection's type info, which the editor runs without
        // (it threw on any selected or hidden part, and every F11 note taken then lost its state).
        var selected = new JsonArray([.. owner._kitSelection.Parts.Select(p => (JsonNode)p)]);
        var hidden = new JsonArray([.. hide.Parts.Select(p => (JsonNode)p)]);
        return new JsonObject
        {
            ["kit"] = owner.Document.Name,
            ["selected"] = selected,
            ["active"] = owner._kitSelection.Active,
            ["hidden"] = hidden,
            ["editing"] = owner == this ? _partEdit : owner.KitChildPart(this),
            ["bodyEdit"] = IsSeamless,
            ["lastPick"] = owner._kitLastPick,
            ["tintTriangles"] = owner._kitTintCount,
            ["outlineTriangles"] = owner._kitOutlineCount,
        };
    }
}
