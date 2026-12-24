//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A kit's item, or its body, edited in the kit's context (docs/NestedEditors.md "The
//  pairs"): the mantle opened from the Shaman is edited with the Shaman around it, its mask, its
//  staff and its effects, posed as the mantle is.
//
//    frame       identity: an item and the body are in the kit's own model space (an item is a
//                variant of the kit's body). The kit gives it for an `item` context naming one
//                of its items and a `parent` context naming its body (the outliner's parent row,
//                "Open the file that holds it"); anything else stays in isolation.
//    pose        the kit follows the editor nested over it (MeshPose.Follow): that editor's
//                joints as it shows them this frame (its clip and frame, rest or the Bind Pose,
//                Ragdoll's Play), by joint name, the kit's own prop bones on their holders (and
//                their own clips); rest when it is at rest. The kit's own clip, frame and
//                playback are kept and come back when it resumes.
//    drawn       the kit's composed surface without the item edited (the editor over it draws
//                that, as edited) and, unless the item editor asks the kit for it, without the
//                body: the body is drawn once. The kit's parts decide (the body's eye in the
//                kit's hide set, the outliner's body row here): shown, the kit's body as the kit
//                composes it (the faces hidden
//                under every item it wears left out, the item as edited included: the kit takes
//                its unsaved edits as it is drawn, MeshDocument.TakeOpenSources), whatever the
//                item's own parent row says (off is for the item alone); its full, the item's
//                own full body (the item editor draws it). The body opened from the kit
//                draws itself; the kit adds its items. Then the kit's props and effects. In
//                weight paint the composed surface is the body's plain grey, so the heat map
//                stands out; otherwise the view's shading.
//    tools       the context is only drawn: never picked, selected, painted or snapped to (every
//                tool works on the edited mesh's own CPU data), but it hides what it covers
//                from the selection without X-ray, as one mesh would (DrawSelectOccluders: the
//                kit's surface drawn and its props, the item's own body, into the selection
//                pass's depth with no id, a little behind where they are drawn,
//                SelectOccluderBias). The weight brush's occluder is the item's own body as
//                before (prepared, not drawn, when the kit draws it): the other items don't
//                stop the brush.
//    toggle      the breadcrumb's context eye hides the kit (the item alone, as before, with its
//                own body if its row shows one).
//
//  Script: `meshkit context` (what the kit under the nested editor last drew),
//  `meshkit expect context drawn|notdrawn | body kit|item|none | omits <item>|none |
//  posed|rest | props <n>` (from the item or body editor nested in a kit).
//

using System.Globalization;
using System.Numerics;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor
{
    // What the kit drew last as the context of the editor over it (`meshkit context`).
    private sealed class KitContextShot
    {
        public int Frame = -1;
        public string Child = "";
        public string Omitted = "";             // the item left out (the editor over it draws it), or none
        public bool BodyByKit;
        public bool Posed;
        public int FollowedJoints;
        public int Triangles;
        public int Props;
        public bool Plain;
    }

    private readonly KitContextShot _kitShot = new();
    private Mesh? _kitShotSurface;               // the surface the kit drew last as a context
    private bool _kitShotProps;                  // and whether it drew its props

    // How far behind where it is drawn an occluder's depth is in the selection pass, so what
    // lies right on it (a strap on the skin) is still picked.
    private const float SelectOccluderBias = 0.002f;
    private readonly List<int> _omitRanges = [];

    // As a kit: the editor nested over this one when it is an item of this kit or its body, with
    // that context (null: none, or something else).
    private MeshEditor? KitContextChild(NestedContext context)
    {
        if (!IsKit || _document.Source.Kit is null) return null;
        if (Workspace.NestedChild(this) is not MeshEditor child || !ReferenceEquals(child.Context, context)) return null;
        return KitChildIndex(child) >= -1 ? child : null;
    }

    // The item index of a child editor's document in this kit, -1 for the body, -2 for neither.
    private int KitChildIndex(MeshEditor child)
    {
        if (_document.Source.Kit is not { } kit) return -2;
        var path = child.Document.Path;
        if (child.Context?.Kind == ItemContext)
        {
            for (var i = 0; i < kit.ItemFiles.Length; i++)
                if (MeshFile.SamePath(kit.ItemFiles[i], path)) return i;
            return -2;
        }
        if (child.Context?.Kind == ParentContext && _document.VariantParentPath is { } parent && MeshFile.SamePath(parent, path)) return -1;
        return -2;
    }

    // As an item: the kit this one is drawn in this frame (its context shown), else null.
    private MeshEditor? ContextKit =>
        Context?.Kind == ItemContext && NestedParent is MeshEditor { IsKit: true } kit && Workspace.IsBackdropEditor(kit) ? kit : null;

    // As an item in its kit's context: the kit draws the body (worn: as the kit composes it).
    private bool KitDrawsBody => ContextKit != null && BodyView == MeshBodyView.Worn;

    // The joints as this editor shows them this frame, for a kit following it: empty at rest.
    private ReadOnlySpan<Matrix4x4> ShownWorld(out Rig? rig, out int key)
    {
        rig = IsRigged ? _pose.Rig : null;
        key = 0;
        if (rig == null) return default;
        if (RagdollPlayWorld(out var playWorld, out var playRevision))
        {
            key = HashCode.Combine(1, playRevision);
            return playWorld;
        }
        if (RestPreviewWorld(out var restWorld, out var restRevision, out _))
        {
            key = HashCode.Combine(2, restRevision);
            return restWorld;
        }
        if (!_pose.Posed) return default;
        _pose.Evaluate();
        key = HashCode.Combine(3, _pose.Evaluated);
        return _pose.World;
    }

    // DrawBackdrop for the item or body nested over this kit: see the top of the file.
    private void DrawKitContext(MeshEditor child)
    {
        var source = _document.Source;
        if (source.Kit is not { } kit) return;
        var at = KitChildIndex(child);
        var wireframe = View.Shading == View3DShading.Wireframe;

        // Posed as the editor over it shows its mesh.
        if (IsRigged)
        {
            SyncPose();
            var world = child.ShownWorld(out var childRig, out var key);
            _pose.Follow(childRig, world, child, key);
            PushPose(wireframe);
        }

        // Without the item edited, the parts hidden (MeshEditor.KitParts.cs) and, unless the item
        // asks for the kit's, the body.
        var bodyByKit = at >= 0 && child.BodyView == MeshBodyView.Worn;
        SyncKitHidden();
        ApplyKitOmits(at, omitBody: !bodyByKit);

        var selection = _document.BoundSelection();
        var surface = _surface.Prepare(source, selection, _exports, Document.Name, showHidden: true);
        if (RepushPose(wireframe))
            surface = _surface.Prepare(source, selection, _exports, Document.Name, showHidden: true);
        var plain = child._weighting && !wireframe;
        if (surface != null && surface.RenderMesh.Handle != nuint.Zero && surface.Indices.Length > 0)
        {
            if (plain) View.DrawSolid(surface.RenderMesh, surface.Indices.Length, 0, MeshBodyPreview.BodyColor);
            else View.DrawMesh(surface, _surface.Rebuilds);
        }
        DrawProps();
        DrawEffects();
        _kitShotSurface = surface != null && surface.RenderMesh.Handle != nuint.Zero && surface.Indices.Length > 0 ? surface : null;
        _kitShotProps = source.PropBindings.Count > 0 && IsRigged && _pose.Rig != null;

        _kitShot.Frame = Time.FrameCount;
        _kitShot.Child = child.Document.Name;
        _kitShot.Omitted = at >= 0 ? Path.GetFileNameWithoutExtension(kit.ItemFiles[at]) : "";
        _kitShot.BodyByKit = bodyByKit;
        _kitShot.Posed = _pose.Posed;
        _kitShot.FollowedJoints = _pose.FollowedJoints;
        _kitShot.Triangles = surface != null ? surface.Indices.Length / 3 : 0;
        _kitShot.Props = source.PropBindings.Count > 0 && IsRigged ? _propPreview.Count : 0;
        _kitShot.Plain = plain;
    }

    // The selection pass without X-ray (MeshEditor.Select.cs): what is drawn around the mesh
    // edited hides what it covers, as if it were one mesh: the kit around an item or its body
    // (its surface as drawn, its props), and the item's own body. Never picked: no id. Each a
    // little behind where it is drawn (SelectOccluderBias).
    private int DrawSelectOccluders()
    {
        var model = Matrix4x4.CreateTranslation(View.Direction * SelectOccluderBias);
        var drawn = 0;
        if (KitUnder is { } kit && KitContextDrawn(kit))
        {
            if (kit._kitShotSurface is { } surface && surface.RenderMesh.Handle != nuint.Zero)
            {
                View.DrawSelectMesh(surface.RenderMesh, surface.Indices.Length, 0, model, 0, writeId: false);
                drawn++;
            }
            if (kit._kitShotProps && kit._propPreview.Count > 0)
            {
                kit._propPreview.DrawSelect(View, model, kit.PropsHiddenNow());
                drawn += kit._propPreview.Count;
            }
        }
        if (_bodyDrawnFrame >= Time.FrameCount - 2 && BodyView != MeshBodyView.Off && !KitDrawsBody && !KitHidesBody)
        {
            _body.DrawSelect(View, model);
            drawn++;
        }
        return drawn;
    }


    // Back to the kit itself: its own clip, all its faces.
    private void EndKitContext()
    {
        _pose.Unfollow();
        ApplyKitOmits();
    }

    // ---- script ----

    // The kit under this (nested) editor, as its context.
    private MeshEditor? KitUnder => NestedParent is MeshEditor { IsKit: true } kit ? kit : null;

    private bool KitContextDrawn(MeshEditor kit) => kit._kitShot.Frame >= Time.FrameCount - 2 && kit._kitShot.Child == Document.Name;

    private string KitContextText()
    {
        if (KitUnder is not { } kit) return $"{Document.Name} is not nested in a kit";
        var shot = kit._kitShot;
        if (!KitContextDrawn(kit))
            return $"{kit.Document.Name} is not drawn around {Document.Name} (context {(Workspace.NestedContextShown ? "shown" : "hidden")})";
        var body = shot.BodyByKit ? "the kit's (worn)"
            : Context?.Kind == ParentContext ? "the body editor's own"
            : BodyView == MeshBodyView.Off ? "none"
            : $"the item's own ({MeshBodyViews.Name(BodyView)})";
        return string.Create(CultureInfo.InvariantCulture,
            $"{kit.Document.Name} drawn around {Document.Name}: {shot.Triangles} triangles{(shot.Omitted.Length > 0 ? $" without {shot.Omitted}" : "")}, body {body}, " +
            $"{(shot.Posed ? $"posed as {Document.Name} ({shot.FollowedJoints} joints followed)" : "at rest")}, {shot.Props} props{(shot.Plain ? ", plain (weight paint)" : "")}");
    }

    private string? ExpectKitContext(string[] args)
    {
        if (args.Length < 4) return KitUsage;
        if (KitUnder is not { } kit) return $"meshkit: expect context: {Document.Name} is not nested in a kit";
        var shot = kit._kitShot;
        var drawn = KitContextDrawn(kit);
        var what = args[3].ToLowerInvariant();
        string Fail(string expected) => $"meshkit: expected context {expected}; {KitContextText()}";
        switch (what)
        {
            case "drawn": return drawn ? null : Fail("drawn");
            case "notdrawn": return !drawn ? null : Fail("not drawn");
        }
        if (!drawn) return Fail(string.Join(' ', args[3..]));
        switch (what)
        {
            case "posed": return shot.Posed ? null : Fail("posed");
            case "rest": return !shot.Posed ? null : Fail("at rest");
            case "body" when args.Length > 4:
            {
                // item: the editor over the kit draws it (the item's own body, or the body itself).
                var by = shot.BodyByKit ? "kit" : Context?.Kind == ParentContext || BodyView != MeshBodyView.Off ? "item" : "none";
                return by.Equals(args[4], StringComparison.OrdinalIgnoreCase) ? null : Fail($"body {args[4]} (it is {by})");
            }
            case "omits" when args.Length > 4:
            {
                var omitted = shot.Omitted.Length > 0 ? shot.Omitted : "none";
                return omitted.Equals(args[4], StringComparison.OrdinalIgnoreCase) ? null : Fail($"omits {args[4]}");
            }
            case "props" when args.Length > 4:
                return int.TryParse(args[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n == shot.Props ? null : Fail($"props {args[4]}");
            case "triangles" when args.Length > 4:
                return int.TryParse(args[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var t) && t == shot.Triangles ? null : Fail($"triangles {args[4]}");
        }
        return KitUsage;
    }
}
