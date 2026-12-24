//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The mesh editor's side of the palette's shine: which of what it shows has it (the document's
//  own surface and its props, each as its export does: MeshDocument.Shines) and the point they take
//  it from (View3D.Shine.cs draws it, MeshShinePanel.cs edits it).
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor
{
    private static MeshEditor? _shineEditor;
    private static bool _shineVerbRegistered;

    private MeshFile? _shineSource;
    private Vector3 _shineMiddle;

    // Before the view begins (its constants) and before a backdrop's draws.
    private void SyncShine()
    {
        _surface.Shines = _document.Shines;
        View.HasShine = _document.Shines || _propPreview.AnyShines();
        if (_document.Shines && !ReferenceEquals(_shineSource, _document.Source))
        {
            _shineSource = _document.Source;
            Vector3 min = new(float.MaxValue), max = new(float.MinValue);
            foreach (var v in _shineSource.Vertices)
            {
                min = Vector3.Min(min, v);
                max = Vector3.Max(max, v);
            }
            _shineMiddle = _shineSource.Vertices.Count > 0 ? (min + max) * 0.5f : Vector3.Zero;
        }
        // A gun and its parts from the gun's middle, as the game draws them.
        View.ShineAt = _document.Shines ? _shineMiddle : null;
    }

    private void RegisterShineVerb()
    {
        _shineEditor = this;
        if (_shineVerbRegistered) return;
        _shineVerbRegistered = true;
        EditorAutomation.RegisterVerb("meshshine", args =>
            _shineEditor is { } editor && Workspace.ActiveEditor == editor ? MeshShinePanel.Verb(editor._document, args)
                : "meshshine: no mesh editor is open (open a .mesh)");
    }
}
