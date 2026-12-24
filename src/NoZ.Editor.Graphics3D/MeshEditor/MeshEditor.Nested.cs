//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The .mesh editor in a chain of nested editors (docs/NestedEditors.md):
//
//    as a parent   an effect's frame (own, inherited, a prop's `staff/wisp`: its bind on this
//                  frame's pose) and a prop's frame (where the pose holds it: its binding on its
//                  holder bone, the prop's own clip left to the nested editor); the backdrop is
//                  the surface at its pose (the clip keeps playing), the body, the props (their
//                  eyes respected) and the effects, leaving out what the nested editor is.
//    as a child    nothing of its own: the view places it (View3D.Nested.cs), so every mode
//                  (edit, UV and weight paint, sockets, Animate on its own timeline) works in
//                  its own space.
//                  As a kit, an item's or its body's frame (identity: the same model space)
//                  and a backdrop of the kit around it, posed as it is (MeshEditor.KitContext.cs).
//    opens         an effect's .vfx3d (mesheffects open, the row's Open), a prop's mesh
//                  (meshprops open), the file that holds an inherited prop or effect, a kit's
//                  item and a variant's parent: nested (a variant's parent that is not a kit's
//                  without a frame, in isolation with the breadcrumb).
//    shows         what it draws of a child's document as the child left it, unsaved edits
//                  included: a prop's mesh (MeshPropImports.Live), and a kit's items and a
//                  variant's parent (MeshDocument.TakeOpenSources, asked as a nested editor
//                  closes and each frame this one is drawn, as the top or a backdrop; nothing
//                  while it is suspended and not drawn).
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

// What a mesh drawn as a backdrop leaves out for the nested editor over it, so nothing is drawn
// or played twice: the prop it is (and the effects that prop carries, `staff/wisp`), or the
// effect it is.
public static class MeshBackdropOmit
{
    public const string EffectContext = "effect";
    public const string PropContext = "prop";
    public const string ItemContext = "item";
    public const string ParentContext = "parent";

    public static string? Prop(NestedContext? omit) => omit?.Kind == PropContext ? omit.Name : null;

    public static bool Effect(NestedContext? omit, string effect)
    {
        if (omit == null) return false;
        if (omit.Kind == EffectContext) return effect == omit.Name;
        if (omit.Kind != PropContext) return false;
        var slash = effect.LastIndexOf('/');
        if (slash <= 0) return false;
        var prop = effect[..slash];
        return prop == omit.Name || prop.StartsWith(omit.Name + "/", StringComparison.Ordinal);
    }
}

internal sealed partial class MeshEditor
{
    public const string EffectContext = MeshBackdropOmit.EffectContext;
    public const string PropContext = MeshBackdropOmit.PropContext;
    public const string ItemContext = MeshBackdropOmit.ItemContext;
    public const string ParentContext = MeshBackdropOmit.ParentContext;

    // What the backdrop leaves out while it is drawn (DrawProps, DrawEffects).
    private NestedContext? _omit;
    private readonly HashSet<string> _hiddenWithOmit = new(StringComparer.Ordinal);
    // A nested editor closed: the props' clips read again at the next pose sync.
    private bool _propClipsStale;

    // ---- opening ----

    // A document this one refers to, nested; a document that isn't open in the project: false.
    internal bool OpenNestedFile(string file, string kind, string name)
    {
        var document = Project.Documents.FirstOrDefault(d => MeshFile.SamePath(d.Path, file));
        if (document == null)
        {
            Log.Info($"no document {file} in the project");
            return false;
        }
        return OpenNested(document, new NestedContext(kind, name));
    }

    internal bool OpenEffectNested(string name)
    {
        var binding = EffectBindingsShown(_document.Source).Find(b => b.Name == name);
        if (binding == null)
        {
            Log.Info($"{Document.Name}: no effect `{name}`");
            return false;
        }
        return OpenNestedFile(binding.File, EffectContext, name);
    }

    internal bool OpenPropNested(string name)
    {
        var binding = _document.Source.PropBindings.Find(b => b.Name == name);
        if (binding == null)
        {
            Log.Info($"{Document.Name}: no prop `{name}`");
            return false;
        }
        return OpenNestedFile(binding.File, PropContext, name);
    }

    // ---- as a parent ----

    public override bool TryGetContextFrame(NestedContext context, out Matrix4x4 frame)
    {
        frame = Matrix4x4.Identity;
        switch (context.Kind)
        {
            case EffectContext:
            {
                var world = EffectWorld(out var source);
                EffectBindingsShown(source);
                var effect = Array.Find(_fxEffects, e => e.Name == context.Name);
                if (effect == null) return false;
                frame = effect.Joint >= 0 && effect.Joint < world.Length ? effect.Local * world[effect.Joint] : effect.Local;
                return true;
            }
            case PropContext:
            {
                var binding = _document.Source.PropBindings.Find(b => b.Name == context.Name);
                if (binding == null) return false;
                var rig = IsRigged ? _pose.Rig : null;
                if (binding.Bone == null || rig == null)
                {
                    frame = binding.Local;
                    return true;
                }
                var joint = rig.FindJoint(binding.Bone);
                if (joint < 0) return false;
                var world = _pose.World;
                frame = binding.Local * (joint < world.Length ? world[joint] : rig.RestModel[joint]);
                return true;
            }
            case ItemContext:
            case ParentContext:
                // A kit's item or its body: the kit's own model space (MeshEditor.KitContext.cs).
                return KitContextChild(context) != null;
        }
        return false;
    }

    // The joints an effect's bind is read from this frame (Ragdoll's Play, a rest edit, the pose).
    private ReadOnlySpan<Matrix4x4> EffectWorld(out MeshFile source)
    {
        source = _document.Source;
        if (IsRigged && _pose.Rig != null && RagdollPlayWorld(out var playWorld, out _)) return playWorld;
        // A transform's preview (the Bind Pose's, or View's: a static mesh's effects too).
        if (RestPreviewWorld(out var restWorld, out _, out var restSource))
        {
            source = restSource;
            return restWorld;
        }
        if (!IsRigged || _pose.Rig == null) return default;
        return _pose.World;
    }

    // Suspended: the pose keeps going (a playing clip), as Update would advance it.
    public override void UpdateBackdrop()
    {
        if (!_drawn) return;
        UpdatePose(View.Shading == View3DShading.Wireframe);
    }

    // The mesh as this editor was showing it, in the nested editor's view and shading: the
    // surface at its pose, the body, the props and the effects, without what `omit` refers to.
    public override void DrawBackdrop(DocumentEditor top, NestedContext? omit)
    {
        if (!_drawn) return;
        _omit = omit;
        SyncShine();
        // Around an item being edited, the faces hidden under it may lag its edits (a worker).
        _document.TakeOpenSources(coverMayLag: IsKit && omit?.Kind == ItemContext);
        SyncKitHidden();
        try
        {
            if (omit != null && KitContextChild(omit) is { } child)
            {
                DrawKitContext(child);
                return;
            }
            EndKitContext();
            var selection = _document.BoundSelection();
            // As a backdrop the mesh shows no paint mask (its own paint mode is suspended).
            _surface.SetMasked(null);
            var surface = _surface.Prepare(_document.Source, selection, _exports, Document.Name, showHidden: IsViewing);
            if (RepushPose(View.Shading == View3DShading.Wireframe))
                surface = _surface.Prepare(_document.Source, selection, _exports, Document.Name, showHidden: IsViewing);
            if (surface != null && surface.RenderMesh.Handle != nuint.Zero) View.DrawMesh(surface, _surface.Rebuilds);
            DrawBody();
            DrawProps();
            DrawEffects();
        }
        finally
        {
            _omit = null;
        }
    }

    // The props' eyes, and the prop the nested editor shows.
    private IReadOnlySet<string> PropsHiddenNow()
    {
        if (MeshBackdropOmit.Prop(_omit) is not { } omitted) return _hiddenProps;
        _hiddenWithOmit.Clear();
        _hiddenWithOmit.UnionWith(_hiddenProps);
        _hiddenWithOmit.Add(omitted);
        return _hiddenWithOmit;
    }

    // Left out of the effects drawn: the one the nested editor shows, or one on the prop it shows.
    private bool EffectOmitted(string name) => MeshBackdropOmit.Effect(_omit, name);

    // ---- as a child or a parent being given back ----

    // The outliner's scroll as this editor left it for a nested one (the outliner is shared):
    // back at it when it resumes.
    private float _suspendedScroll;

    public override void OnSuspend()
    {
        base.OnSuspend();
        _suspendedScroll = EditorOutliner.ScrollOffset;
    }

    public override void OnResume(DocumentEditor closed)
    {
        base.OnResume(closed);
        _startScroll = _suspendedScroll;
        ClaimVerbs();
        _propClipsStale = true;
        // A kit following the item or body it was drawn around: its own clip and faces again.
        EndKitContext();
        // Back from a kit's part: it stays selected (MeshEditor.KitParts.cs).
        KitResumedFrom(closed);
        // The closed editor's document as it left it (unsaved): a kit's item, a variant's parent.
        _document.TakeOpenSources();
    }

    // The script verbs' editor: this one again (a nested editor that closed had them).
    private void ClaimVerbs()
    {
        RegisterAnimVerbs();
        RegisterCameraVerb();
        RegisterEffectsVerb();
        RegisterKnifeVerb();
        RegisterOpVerb();
        RegisterOutlinerVerb();
        RegisterPaintVerb();
        RegisterPartVerb();
        RegisterPlaneVerb();
        RegisterRagdollVerb();
        RegisterRestVerbs();
        RegisterSelectVerb();
        RegisterTransformVerb();
        RegisterVariantVerb();
        RegisterWeightVerb();
        RegisterKitVerb();
    }
}
