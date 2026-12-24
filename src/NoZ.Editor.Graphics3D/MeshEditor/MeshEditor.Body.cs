//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The body under an item (MeshBodyPreview): a variant that is not a kit can draw its parent's
//  surface under its own, in every mode, at rest and posed.
//
//    switch      the outliner's parent row (`goblin  parent  worn  Open  <eye>`): the eye, where
//                every outliner row has it, shows or hides the body (closed: off, the row dim);
//                while shown, the link beside Open reads `worn` or `full` and a click takes the
//                other (hidden: no link). Shown again, the body comes back as it was before it
//                was hidden, for the session (MeshDocument.BodyShown; worn when it never
//                was shown). DETAILS shows the state too. off: the variant alone. full: the
//                parent's whole surface. worn: the parent's surface without the faces this
//                variant's surface hides (the skin a kit of this one item draws).
//    kept        in the variant's .mesh.meta, `[editor] show_parent = off|full|worn` (off: no
//                key), read when the document loads, so an item opens the way it was left.
//                Changing it is no edit: no undo step, the .mesh is not marked modified; the
//                next save writes the .meta alone (Document.SaveViewMetadata).
//    pose        the joints the view shows the variant in: Ragdoll's Play, else the pose shown
//                (View, UV paint, weight paint, Animate: scrubbing and play), else rest (the
//                select modes and Ragdoll hold the clip, MeshEditor.Anim.cs).
//    drawing     with the surface, on the scene layer (depth tested against it); in weight
//                paint the plain Solid grey whatever the shading. Not in the camera inset.
//                Opened from a kit with its context shown, worn is the kit's to draw (the body as
//                the kit composes it, under every item; MeshEditor.KitContext.cs), full and off
//                stay this editor's.
//    the brush   weight paint doesn't paint through the body: cloth more than the body's
//                default cover margin behind the body drawn is hidden from the brush, cloth
//                just under skin that pokes through is still painted (MeshWeightPaint.
//                SetOccluder). UV paint and the select modes' picking don't see the body.
//
//  Script verb (MeshEditor.Variant.cs): meshvariant body off|full|worn |
//  meshvariant expect body <state>; meshvariant info names the state, the faces hidden and what
//  the last pose cost. The eye (MeshEditor.Outliner.cs): meshoutliner hide|show body (as
//  its click), meshoutliner expect hidden|visible body, meshoutliner hover eye body then `click`.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor
{
    private static partial class WidgetIds
    {
        public static partial WidgetId OutlinerBody { get; }
    }

    private readonly MeshBodyPreview _body = new();

    // A resolved variant with a surface of its own (a kit's is its parent's already).
    private bool ShowsBodySwitch => IsVariant && !IsKit;

    // In its kit's context (ContextKit) the body follows the kit's parts: drawn worn, as the kit
    // composes it, unless the kit hides it (MeshEditor.KitParts.cs); the item's own off is a
    // choice for the item alone (full still draws its own full body). Elsewhere its own choice.
    private MeshBodyView BodyView => !ShowsBodySwitch ? MeshBodyView.Off
        : _document.Body == MeshBodyView.Off && ContextKit != null ? MeshBodyView.Worn
        : _document.Body;

    private bool SetBodyView(MeshBodyView view)
    {
        if (!ShowsBodySwitch)
        {
            Log.Info(IsKit ? $"{Document.Name} is a kit: its surface is the body already" : $"{Document.Name} is not a variant: it has no parent to show");
            return false;
        }
        if (_document.SetBody(view))
            Log.Info($"{Document.Name}: body {MeshBodyViews.Name(view)}" + (view == MeshBodyView.Off ? "" : $" ({ParentName} under it)"));
        return true;
    }

    // The parent row's eye: shown in the view it had, or hidden (what a click on it does).
    private bool SetBodyVisible(bool visible) => SetBodyView(visible ? _document.BodyShown : MeshBodyView.Off);

    // The parent row's eye (null: no switch, a kit or not a variant).
    private bool? BodyEye => ShowsBodySwitch ? _document.Body != MeshBodyView.Off : null;

    // The parent row's link while the body is shown: worn or full, a click takes the other.
    private void BodyChoiceUI()
    {
        var view = _document.Body;
        if (view == MeshBodyView.Off) return;
        if (EditorOutliner.Link(WidgetIds.OutlinerBody, MeshBodyViews.Name(view))) SetBodyView(MeshBodyViews.Other(view));
        EditorInspector.Tooltip(WidgetIds.OutlinerBody, view == MeshBodyView.Worn
            ? $"Worn: {ParentName} without the faces this mesh hides, as a kit wearing it draws. Click: full (all of {ParentName})"
            : $"Full: all of {ParentName}. Click: worn (without the faces this mesh hides, as a kit wearing it draws)");
    }

    private string BodyEyeTooltip() => _document.Body == MeshBodyView.Off
        ? $"Show {ParentName} under this mesh ({MeshBodyViews.Name(_document.BodyShown)})"
        : $"Hide {ParentName} (drawn under this mesh)";

    // With the surface: the body where the view shows the variant (rest, the pose, Ragdoll's Play).
    private void DrawBody()
    {
        var view = BodyView;
        if (view == MeshBodyView.Off)
        {
            _body.Hide();
            return;
        }
        var source = _document.Source;
        var rig = IsRigged ? _pose.Rig : null;
        if (rig != null && RagdollPlayWorld(out var playWorld, out var playRevision))
            _body.Prepare(view, source, rig, playWorld, (1 << 30) + playRevision, Document.Name);
        else if (rig != null && _pose.Posed)
            _body.Prepare(view, source, rig, _pose.World, _pose.Evaluated, Document.Name);
        else
            _body.Prepare(view, source, rig, default, -1, Document.Name);
        // In its kit's context with the body worn, the kit draws it as it composes it
        // (MeshEditor.KitContext.cs); prepared still, for the weight brush's occluder.
        // Hidden in the kit's parts (MeshEditor.KitParts.cs): not drawn either.
        if (KitDrawsBody || KitHidesBody) return;
        _body.Draw(View, plain: _weighting);
        _bodyDrawnFrame = Time.FrameCount;
    }

    private int _bodyDrawnFrame = -1;

    // What the weight brush must not paint through (null: no body drawn).
    private void SyncWeightOccluder(MeshWeightPaint model)
    {
        var tree = BodyView != MeshBodyView.Off ? _body.RayTree() : null;
        model.SetOccluder(tree, tree != null ? _body.BrushSlack : 0f);
    }

    private string BodyText()
    {
        var view = BodyView;
        if (view == MeshBodyView.Off) return "body off";
        var text = $"body {MeshBodyViews.Name(view)}";
        if (_body.Error != null) return $"{text} ({_body.Error})";
        if (_body.Waiting) return $"{text} (waiting for {ParentName}'s import)";
        if (_body.Shown == MeshBodyView.Off) return $"{text} (not drawn yet)";
        return FormattableString.Invariant(
            $"{text}: {_body.Triangles} triangles of {ParentName} drawn") +
            (view == MeshBodyView.Worn ? FormattableString.Invariant($", {_body.HiddenFaces} of {_body.ParentFaces} faces hidden{(_body.Pending ? " (a new set is coming)" : "")}") : "") +
            (_body.Bounds() is var (min, max) ? FormattableString.Invariant($", bounds ({min.X:0.###},{min.Y:0.###},{min.Z:0.###})..({max.X:0.###},{max.Y:0.###},{max.Z:0.###})") : "") +
            FormattableString.Invariant($", {_body.VertexCount} vertices posed {_body.Placements} times (mean {_body.MeanPlaceMs:0.00} ms, slowest {_body.SlowestPlaceMs:0.00} ms, last {_body.LastPlaceMs:0.00} ms with {_body.LastUploadMs:0.00} ms of upload)");
    }

    // DETAILS: the state in words (the switch itself is the outliner's parent row).
    private string? BodyDetailsText()
    {
        if (!ShowsBodySwitch) return null;
        return _document.Body switch
        {
            MeshBodyView.Full => $"full: all of {ParentName} under it",
            MeshBodyView.Worn => _body.Shown == MeshBodyView.Worn
                ? $"worn: {ParentName} without the {_body.HiddenFaces:N0} faces it hides"
                : $"worn: {ParentName} without the faces it hides",
            _ => $"off ({ParentName} is not drawn under it)",
        };
    }
}
