//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The mesh editor's topology operators (the operators themselves: MeshOps.cs, on MeshEdit),
//  one direct key each (View3DControls' actions, Blender's keys; no menus, no options):
//
//    X / Delete          Delete, by the select mode
//    Shift+X / Ctrl+X    Dissolve, by the select mode
//    Alt+J               Triangles to quads: the selected faces, or all with nothing selected
//    Shift+J, Ctrl+J     Thin rows: rows of quads out of the selected faces, their border kept, or with it
//    M                   Merge the selected vertices at their centre
//    Shift+M             Merge at the first vertex selected (the select history; else the active)
//    Alt+M               Merge by distance: the selected vertices on one spot joined
//    Ctrl+E              Rotate the selected edges (clockwise)
//    Shift+F             Make a face of the selected vertices
//    Shift+E             Mark the selected edges sharp, or clear them when all already are
//
//  An operator that changes the mesh is one undo step that marks the document modified
//  (Undo.Record, then MeshDocument.SetTopology: Source, its topology and the selection
//  replaced together, so an undo restores all three exactly); the surface and the overlay are
//  made again from the new Source and topology on the next frame. One that can't (nothing
//  selected, an invalid result) logs why and changes nothing. Not during a transform or the knife,
//  nor in View, paint, weight paint, Animate or Ragdoll mode (the keys, Shift+F among them, do
//  nothing there; the script verb says so in View and the paint modes). The select modes show rest
//  (a clip shown is held: MeshEditorModes.ShowsPose), so the operators always see rest positions.
//
//  Script verb (agents, tests; the same handlers the keys run):
//    meshop delete | dissolve | quads | thin [border] | merge [center|first|distance [mm]] | rotate | face | sharp
//    meshop expect faces|vertices|edges <n> | expect refused|changed   the mesh's counts, the last operator
//    meshop expect sharp|notsharp <a> <b> | expect sharpcount <n>      an edge's mark (by its ends), the sharp edges
//    meshop info                                                       counts, the last operator and its time
//

using System.Diagnostics;
using System.Globalization;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor
{
    private string _lastOp = "none";
    private bool _lastOpChanged;
    private double _lastOpMs;

    private Command[] OpCommands() =>
    [
        OpCommand("Delete", View3DAction.Delete),
        OpCommand("Dissolve", View3DAction.Dissolve),
        OpCommand("Triangles to Quads", View3DAction.Quads),
        OpCommand("Thin Rows", View3DAction.Thin),
        OpCommand("Thin Rows, Border Too", View3DAction.ThinBorder),
        OpCommand("Merge at Center", View3DAction.MergeCenter),
        OpCommand("Merge at First", View3DAction.MergeFirst),
        OpCommand("Merge by Distance", View3DAction.MergeByDistance),
        OpCommand("Rotate Edge", View3DAction.RotateEdge),
        OpCommand("Make Face", View3DAction.MakeFace),
        OpCommand("Mark Sharp", View3DAction.MarkSharp),
    ];

    private Command OpCommand(string name, View3DAction action) => new(name, () => RunOp(action), View3DControls.Shortcuts(action));

    // An operator's action: what its key and the script verb both run.
    private bool RunOp(View3DAction action) => action switch
    {
        View3DAction.Delete => RunOp("delete", MeshOps.Delete),
        View3DAction.Dissolve => RunOp("dissolve", MeshOps.Dissolve),
        View3DAction.Quads => RunOp("quads", MeshOps.Quads),
        View3DAction.Thin => RunOp("thin", MeshOps.Thin),
        View3DAction.ThinBorder => RunOp("thin border", MeshOps.ThinBorder),
        View3DAction.MergeCenter => RunOp("merge", (m, s) => MeshOps.Merge(m, s, MeshMergeAt.Center)),
        View3DAction.MergeFirst => RunOp("merge at first", (m, s) => MeshOps.Merge(m, s, MeshMergeAt.First)),
        View3DAction.MergeByDistance => RunOp("merge by distance", (m, s) => MeshOps.MergeByDistance(m, s)),
        View3DAction.RotateEdge => RunOp("rotate edge", MeshOps.RotateEdges),
        View3DAction.MakeFace => RunOp("make face", MeshOps.MakeFace),
        View3DAction.MarkSharp => RunOp("sharp", MeshOps.ToggleSharp),
        _ => false,
    };

    private bool RunOp(string name, Func<MeshFile, MeshSelection, MeshOpResult> op)
    {
        // Inert in paint mode (its keys are the brush's; the selection is only Fill's there)
        // and in View mode (nothing edits there), quietly.
        if (IsViewing || _painting || _weighting || _animating || _ragdolling || View.IsTransforming || View.IsModal || _document.SourceError != null) return false;
        var selection = _document.BoundSelection();
        var clock = Stopwatch.StartNew();
        var result = op(_document.Source, selection);
        _lastOpMs = clock.Elapsed.TotalMilliseconds;
        _lastOpChanged = result.Changed;
        _lastOp = $"{name}: {result.Message}";
        if (!result.Changed)
        {
            Log.Info(result.Message);
            return false;
        }
        Undo.Record(_document);
        _document.SetTopology(result.Mesh!, result.Topology!, result.Selection!);
        CancelPicks();
        Log.Info(FormattableString.Invariant($"{result.Message} ({_lastOpMs:0.#} ms)"));
        return true;
    }

    // ---- script verb ----

    private static MeshEditor? _opEditor;
    private static bool _opVerbRegistered;

    private void RegisterOpVerb()
    {
        _opEditor = this;
        if (_opVerbRegistered) return;
        _opVerbRegistered = true;
        EditorAutomation.RegisterVerb("meshop", RunOpVerb);
    }

    private const string OpUsage = "meshop: delete | dissolve | quads | thin [border] | merge [center|first|distance [mm]] | rotate | face | sharp | expect faces|vertices|edges|sharpcount <n> | expect sharp|notsharp <a> <b> | expect refused|changed | info";

    private static string? RunOpVerb(string[] args)
    {
        var editor = _opEditor;
        if (editor == null || Workspace.ActiveEditor != editor) return "meshop: no mesh editor is open (open a .mesh)";
        if (args.Length < 2) return OpUsage;
        var command = args[1].ToLowerInvariant() switch
        {
            "delete" or "x" => View3DAction.Delete,
            "dissolve" => View3DAction.Dissolve,
            "quads" => View3DAction.Quads,
            "merge" when args.Length < 3 || args[2].Equals("center", StringComparison.OrdinalIgnoreCase) => View3DAction.MergeCenter,
            "merge" when args[2].Equals("first", StringComparison.OrdinalIgnoreCase) => View3DAction.MergeFirst,
            "merge" when args[2].Equals("distance", StringComparison.OrdinalIgnoreCase) => View3DAction.MergeByDistance,
            "rotate" => View3DAction.RotateEdge,
            "face" or "fill" => View3DAction.MakeFace,
            "sharp" => View3DAction.MarkSharp,
            _ => View3DAction.Count,
        };
        if (command != View3DAction.Count)
        {
            if (editor.IsViewing)
            {
                Log.Info($"meshop: {args[1]} refused in View mode (1 / 2 / 3 to edit)");
                return null;
            }
            if (editor._painting) return "meshop: in paint mode the operators do nothing (meshpaint mode off, or 1 / 2 / 3)";
            if (editor._weighting) return "meshop: in weight paint mode the operators do nothing (meshweight mode off, or 1 / 2 / 3)";
            if (command == View3DAction.MergeByDistance && args.Length > 3)
            {
                if (!float.TryParse(args[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var mm) || !(mm >= 0)) return OpUsage;
                editor.RunOp("merge by distance", (m, s) => MeshOps.MergeByDistance(m, s, mm / 1000f));
                return null;
            }
            editor.RunOp(command);
            return null;
        }
        switch (args[1].ToLowerInvariant())
        {
            case "info":
                Log.Info("meshop: " + editor.OpText());
                return null;
            case "expect" when args.Length > 2:
                return editor.ExpectOp(args);
        }
        return OpUsage;
    }

    private string OpText()
    {
        var t = _document.Topology;
        return FormattableString.Invariant($"vertices {t.VertexCount}, edges {t.Edges.Length}, faces {t.FaceCount}, sharp {SharpCount(t)}, last {_lastOp} ({(_lastOpChanged ? "changed" : "refused")}, {_lastOpMs:0.##} ms), document {(_document.IsModified ? "modified" : "not modified")}, undo {(Undo.CanUndo ? "yes" : "no")}");
    }

    private string? ExpectOp(string[] args)
    {
        var t = _document.Topology;
        switch (args[2].ToLowerInvariant())
        {
            case "refused":
                return _lastOpChanged ? $"meshop: expected the last operator refused ({_lastOp})" : null;
            case "changed":
                return _lastOpChanged ? null : $"meshop: expected the last operator to change the mesh ({_lastOp})";
            case "sharp" or "notsharp" when args.Length > 4:
            {
                var want = args[2].Equals("sharp", StringComparison.OrdinalIgnoreCase);
                if (!int.TryParse(args[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var a) || !int.TryParse(args[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var b))
                    return OpUsage;
                var edge = t.FindEdge(a, b);
                if (edge < 0) return $"meshop: no edge {a}-{b} ({OpText()})";
                return t.EdgeSharp[edge] == want ? null : $"meshop: expected edge {a}-{b} {(want ? "sharp" : "not sharp")}, is {(t.EdgeSharp[edge] ? "sharp" : "not sharp")}";
            }
            case "faces" or "vertices" or "edges" or "sharpcount" when args.Length > 3:
            {
                var count = args[2].ToLowerInvariant() switch { "faces" => t.FaceCount, "vertices" => t.VertexCount, "sharpcount" => SharpCount(t), _ => t.Edges.Length };
                var want = int.TryParse(args[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : -1;
                return count == want ? null : $"meshop: expected {args[3]} {args[2]}, are {count} ({OpText()})";
            }
        }
        return OpUsage;
    }

    private static int SharpCount(MeshTopology t)
    {
        var count = 0;
        foreach (var sharp in t.EdgeSharp)
            if (sharp) count++;
        return count;
    }
}
