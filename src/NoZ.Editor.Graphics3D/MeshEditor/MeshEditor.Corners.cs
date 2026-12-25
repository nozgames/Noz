//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A named corner in the mesh editor (MeshCorners, docs/MeshFormat.md "Corners"): with one vertex selected the
//  inspector shows its name, and it is given, changed or taken away there. One undo step each.
//
//  Script verb (agents, tests; the same handler):
//    meshcorner name <name>|none | expect name <name>|none
//

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor
{
    private static partial class WidgetIds
    {
        public static partial WidgetId CornerName { get; }
    }

    private string _cornerEdit = "";
    private (MeshFile? Source, int Vertex) _cornerOf = (null, -1);

    // The one vertex that is selected, or -1.
    private int OneCorner()
    {
        if (CurrentMode != MeshEditorMode.Select || !HasPlanes) return -1;
        var selection = _document.BoundSelection();
        return selection.Modes.HasFlag(MeshSelectModes.Vertex) && selection.VertexCount == 1 ? selection.SelectedVertices().First() : -1;
    }

    private void CornerInspectorUI()
    {
        var vertex = OneCorner();
        if (vertex < 0) { _cornerOf = (null, -1); return; }
        if (_cornerOf != (_document.Source, vertex)) (_cornerOf, _cornerEdit) = ((_document.Source, vertex), _document.Source.NameOf(vertex));
        using (EditorInspector.BeginSection("CORNER"))
        {
            if (EditorInspector.IsSectionCollapsed) return;
            using (EditorInspector.BeginProperty("Name"))
            {
                _cornerEdit = EditorInspector.TextField(WidgetIds.CornerName, _cornerEdit);
                var its = _document.Source.NameOf(vertex);
                if (EditorInspector.TextEntered() && _cornerEdit.Trim() != its && NameCorner(vertex, _cornerEdit.Trim())) return;
                if (!UI.IsHot()) _cornerEdit = its;
            }
            EditorInspector.Tooltip(WidgetIds.CornerName, "The name this corner of the form is moved and built by, `brow_in.L` with .L or .R for a side (empty: none)");
        }
    }

    private bool NameCorner(int vertex, string name) => RunOp("corner", (m, s) => MeshCorners.Rename(m, s, vertex, name));

    private static bool _cornerVerbRegistered;

    private static void RegisterCornerVerb()
    {
        if (_cornerVerbRegistered) return;
        _cornerVerbRegistered = true;
        EditorAutomation.RegisterVerb("meshcorner", args =>
        {
            var editor = _planeEditor;
            if (editor == null || Workspace.ActiveEditor != editor) return "meshcorner: no mesh editor is open (open a .mesh)";
            var vertex = editor.OneCorner();
            if (vertex < 0) return "meshcorner: select one vertex";
            var name = args.Length > 2 && args[^1] != "none" ? args[^1] : "";
            return args.Length == 3 && args[1] == "name" ? editor.NameCorner(vertex, name) ? null : $"meshcorner: {editor._lastOp}"
                : args.Length == 4 && args[1] == "expect" && args[2] == "name" ? editor._document.Source.NameOf(vertex) is var its && its == name ? null : $"meshcorner: expected `{name}`, it is `{its}`"
                : "meshcorner: name <name>|none | expect name <name>|none";
        });
    }
}
