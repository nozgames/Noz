//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The level editor in a chain of nested editors (docs/NestedEditors.md), Unity's prefab in a
//  scene: a placed mesh or entity opens its `.mesh` in its own editor nested here (Tab on the
//  active object, the Open in Context command, a double click on its outliner row, `level open
//  <name>` / `level tab`), in its placement, the room around it as the backdrop (every other
//  object, in the nested view's shading; not editable, not pickable). Tab there closes back with
//  that object the active one (LevelTab.cs, the model).
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class LevelEditor
{
    public const string PlacementContext = "placement";

    // The object the backdrop leaves out (the nested editor shows it).
    private string? _omitObject;

    // A placed mesh or entity's own .mesh, nested in its placement. False: not one, or no document.
    internal bool OpenPlacement(string name)
    {
        Table();
        var obj = _objects.Find(o => o.Name == name && !o.IsGroup);
        if (obj == null || obj.Kind is not (LevelObjectKind.Mesh or LevelObjectKind.Entity) || obj.Asset.Length == 0)
        {
            Log.Info($"level: no placed mesh `{name}`");
            return false;
        }
        var document = Project.Documents.OfType<MeshDocument>().FirstOrDefault(d => d.Name.Equals(obj.Asset, StringComparison.OrdinalIgnoreCase));
        if (document == null)
        {
            Log.Info($"level: no document for `{obj.Asset}` in the project");
            return false;
        }
        return OpenNested(document, new NestedContext(PlacementContext, obj.Name, $"placement {obj.Name}"));
    }

    private void OpenActiveInContext()
    {
        if (_document.Active is { } active) OpenPlacement(active);
    }

    // Tab (the view's Exit Edit Mode): into the active placed mesh or entity, else out as
    // everywhere (LevelTab.Tab). Not in a transform or a modal tool (their own keys).
    private void TabKey()
    {
        var active = !View.IsTransforming && !View.IsModal ? Find(_document.Active) : null;
        if (LevelTab.Tab(active) == LevelTab.TabAction.Open && OpenPlacement(active!.Name)) return;
        Workspace.EndEdit();
    }

    // The placed object an editor nested over this one is (null: none).
    private string? NestedObject => Workspace.NestedChild(this)?.Context is { Kind: PlacementContext } context ? context.Name : null;

    public override void OnResume(DocumentEditor closed)
    {
        base.OnResume(closed);
        // Back from a placement: it is the active object (LevelTab.Back).
        if (closed.Context is not { Kind: PlacementContext } context) return;
        Table();
        if (Find(context.Name) is not { IsGroup: false } obj) return;
        switch (LevelTab.Back(obj.Name, IsSelected(obj), _document.Active))
        {
            case LevelTab.BackAction.MakeActive:
                SetSelection(_document.Selected.Append(obj.Name), obj.Name);
                break;
            case LevelTab.BackAction.SelectAlone:
                SetSelection([obj.Name], obj.Name);
                break;
        }
    }

    public override bool TryGetContextFrame(NestedContext context, out Matrix4x4 frame)
    {
        frame = Matrix4x4.Identity;
        if (context.Kind != PlacementContext) return false;
        Table();
        return LevelTab.Frame(_objects.Find(o => o.Name == context.Name && !o.IsGroup), out frame);
    }

    public override void UpdateBackdrop()
    {
        _scene.Update();
        Table();
    }

    public override void DrawBackdrop(DocumentEditor top, NestedContext? omit)
    {
        _omitObject = omit?.Kind == PlacementContext ? omit.Name : null;
        try { DrawObjects(); }
        finally { _omitObject = null; }
    }
}
