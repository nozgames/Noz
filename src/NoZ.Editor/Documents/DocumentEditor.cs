//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;

namespace NoZ.Editor;

public abstract class DocumentEditor(Document document) : IDisposable
{
    public Document Document { get; } = document;
    public EditorMode? Mode { get; private set; }

    public Command[]? Commands { get; protected set; }

    // What the editor puts in the workspace's side panels. The panels themselves (shown or hidden,
    // their widths) are the workspace's, the same in every editor: an editor without an outliner of
    // its own leaves the project tree there, one without inspector content a short hint
    // (InspectorUI is called only while HasInspector). Their content copes with any width the
    // user drags them to (names and labels end in an ellipsis).
    public virtual bool HasInspector => false;
    public virtual bool HasOutliner => false;
    // The workspace's target format while this editor is open; null: the editor's (HDR). An
    // 8-bit target blends as a game without HDR does (each blend clamps colour and alpha to 1).
    public virtual TextureFormat? SceneFormat => null;
    public virtual bool ShowWorkspaceGrid => true;
    public virtual ushort WorkspaceGridLayer => EditorLayer.PixelGrid;
    public virtual bool ForceIsolation => false;
    public virtual bool RequiresDepth => false;
    public virtual bool RunInBackground => false;
    public virtual bool MiddleMouseOrbits => false;
    // The editor reads the view's controls itself (the middle button, the wheel) and pans and
    // zooms its own camera (a 3D view's orbit, View3D); the workspace's 2D pan and zoom leave it
    // alone.
    public virtual bool HandlesViewInput => false;
    // The mouse button a drag of the editor's own view holds (a 3D view's look, orbit, pan or
    // dolly, View3D.DragButton), or None: while it does, that button is the view's alone and the
    // workspace starts no drag, pan, tool or context menu from it (Workspace.UpdateMouse).
    public virtual InputCode ViewDragButton => InputCode.None;
    // Before anything else reads this frame's input (the editor's PreUpdate, the commands' keys):
    // keys the editor's view holds for itself are taken here (a 3D view's fly keys).
    public virtual void CaptureInput() { }
    public virtual PowerMode PowerMode => PowerMode.Balanced;

    public void SetMode(EditorMode? mode)
    {
        Mode?.OnExit();
        Mode = mode;
        if (mode != null)
            mode.Editor = this;
        Mode?.OnEnter();
    }

    public void SetMode<T>(T mode) where T : EditorMode
    {
        SetMode((EditorMode?)mode);
    }

    public virtual void PreUpdate() { }
    public virtual void Update() { }
    public virtual void UpdateUI() { }
    public virtual void UpdateOverlayUI() { }
    public virtual void LateUpdate() { }
    public virtual void OnUndoRedo() { Mode?.OnUndoRedo(); }
    public virtual void Dispose()
    {
        Mode?.OnExit();
        Mode = null;
        GC.SuppressFinalize(this);
    }

    // ---- nesting (Workspace.Nested.cs, docs/NestedEditors.md) ----
    //
    // An editor can open a document it refers to as an editor nested inside it, edited in its
    // context (Unity's prefab stage): the opener stays alive and suspended (no input, commands or
    // panels; drawn as the backdrop and still advancing what the backdrop shows), the workspace
    // drives only the top editor and shows the chain as a breadcrumb. Closing the nested editor
    // resumes the opener as it was; it neither saves nor discards, and every document keeps its
    // own undo.

    // The editor this one was opened from (null: a root, opened from the workspace).
    public DocumentEditor? NestedParent { get; internal set; }
    // What refers to this document in the parent ("effect wisp", "prop staff"; null for a root).
    public NestedContext? Context { get; internal set; }
    public bool IsNested => NestedParent != null;
    // A nested editor is open over this one: it is only drawn as the backdrop.
    public bool IsSuspended { get; internal set; }

    // Opens a document this editor refers to as an editor nested in this one (at the start of the
    // next frame: a button inside the editor's own UI can't swap it out from under itself). False
    // when the document has no editor.
    public bool OpenNested(Document document, NestedContext context) => Workspace.OpenNested(this, document, context);

    // As a parent: where the reference is now, in this editor's own space (a socket's frame on
    // the pose this frame). False: it has no place (the nested editor is then shown in isolation).
    public virtual bool TryGetContextFrame(NestedContext context, out Matrix4x4 frame)
    {
        frame = Matrix4x4.Identity;
        return false;
    }

    // As a parent, every frame while suspended, before any frame is asked for: advance what the
    // backdrop shows (a playing clip).
    public virtual void UpdateBackdrop() { }

    // As a parent: draw this editor as the backdrop of the nested editor `top` (in top's view, not
    // editable, not pickable), leaving out what `omit` refers to (the nested editor draws it).
    // Called from top's drawing (View3D.Begin), so it is drawn in top's view.
    public virtual void DrawBackdrop(DocumentEditor top, NestedContext? omit) { }

    // As a child: opened nested (NestedParent and Context set), before its first Update.
    public virtual void OnNested() { }

    // As a child: the context toggle (Workspace.NestedContextShown) changed while this is the top.
    public virtual void OnContextShownChanged(bool shown) { }

    // As a parent: a nested editor opens over this one, or the one over it closes (closed: still
    // alive, disposed right after: take what to keep of it, the camera).
    public virtual void OnSuspend() { }
    public virtual void OnResume(DocumentEditor closed) { }

    public virtual void InspectorUI() { }
    public virtual void OutlinerUI() { }
    public virtual void ToolbarUI() { }
    public virtual void OpenContextMenu(WidgetId popupId) { }
}

// What refers to a nested editor's document in its parent: the kind of reference ("effect",
// "prop", "item", "parent", "placement"), its name there ("wisp", "staff/wisp", "12") and the
// words the breadcrumb and `nested` show.
//
// Seamless: the nested editor is presented as a mode of its parent rather than a document of
// its own (a kit's body edited in the kit, MeshEditor.KitBody.cs): no crumb of its own (the
// parent's crumb reads as the current one), always in the parent's context (the context toggle
// doesn't hide it), and it leaves back to the parent by its own rules (Tab as ever).
public sealed record NestedContext(string Kind, string Name, string? Label = null)
{
    public bool Seamless { get; init; }
    public string Text => Label ?? $"{Kind} {Name}";
}
