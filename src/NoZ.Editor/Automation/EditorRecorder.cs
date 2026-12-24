//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The editor's side of annotation mode (F11, docs/Annotate.md): where the person was (the
//  workspace or a document's editor, nested or not, with what that editor shows), and what is drawn
//  under a mark (a panel's control, a document in the workspace, or what the editor finds there).
//
//  An editor tells its own part by implementing IAnnotatedEditor; one that doesn't is still
//  named with its document. `state` (EditorAutomation) is what the note's state.json holds, so
//  whatever an extension registers there (RegisterState) is in every note.
//
//  While a note is open the editor's own frames stand still; HeldFrame keeps what drives it from
//  outside going: the script and the live calls (EditorAutomation), and --quit-after.
//

using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using NoZ.Diagnostics;

namespace NoZ.Editor;

// What an editor adds to a note taken in it.
public interface IAnnotatedEditor
{
    // Where in the editor: words for the one-line place ("Animate", "clip idle", "frame 12/48")
    // and lines for the summary. Steps bring the same view back (editor_exec's, in order) once the
    // document is open.
    void Annotate(List<string> place, List<string> lines, List<string> steps);

    // The step that opens a document nested in this editor as that context (null: there is none).
    string? AnnotateNestedStep(NestedContext context) => null;

    // What is drawn at a window pixel, nearest first.
    void AnnotatePick(Vector2 window, List<AnnotateHit> hits);

    // Window pixels of small things worth a look inside a mark's box.
    void AnnotatePoints(Vector2 min, Vector2 max, List<Vector2> points) { }
}

public sealed class EditorRecorder : AnnotateRecorder
{
    private const int LogLines = 20;
    private const float RowReach = 6f;             // pixels over and under a text that still are its row

    // The frame in the picture: its controls and where the document's view was.
    private readonly List<WidgetInfo> _widgets = [];
    private readonly List<(string Text, Rect ScreenRect)> _texts = [];
    private Rect _viewport;

    public override string App => "editor";

    public static void Init(string projectPath)
    {
        NoZ.Diagnostics.Annotate.Init(new EditorRecorder(), projectPath);
        // Kept for the note's log.
        Log.Listener ??= DiagLog.Add;
    }

    public override void HeldFrame()
    {
        EditorApplication.UpdateQuitAfter();
        EditorAutomation.LateUpdate();
    }

    public override void Closed(bool saved)
    {
        _widgets.Clear();
        _texts.Clear();
    }

    public override AnnotateState Record()
    {
        var state = new AnnotateState();
        ElementTree.GetWidgets(_widgets);
        ElementTree.GetTexts(_texts);
        // The workspace draws under the panels too: the part between them.
        _viewport = UI.Camera!.WorldToScreen(Workspace.ViewportRect);
        if (!Project.IsInitialized)
        {
            state.Place = "Editor, loading the project";
            return state;
        }

        var json = EditorAutomation.State();
        state.State = json;
        json["log"] = DiagLog.Query(null, LogLines, warningsOnly: true)["lines"]?.DeepClone();
        var palette = CommandPalette.IsOpen ? "command palette" : AssetPalette.IsOpen ? "asset palette" : null;
        json["open"] = palette;

        var place = new List<string>();
        var steps = new List<string>();
        var editor = Workspace.ActiveEditor;
        if (editor == null)
            RecordWorkspace(state, place);
        else
            RecordEditor(state, editor, place, steps);
        if (palette != null) place.Add(palette + " open");
        state.Place = string.Join(", ", place);

        var modified = Project.Documents.Where(d => d.IsModified).Select(d => Relative(d.Path)).ToList();
        if (modified.Count > 0) state.Lines.Add("Unsaved changes: " + string.Join(", ", modified));

        if (steps.Count == 0) return state;
        state.GoBack.Add(("editor_start", "the editor for an agent (or `editor` by hand)"));
        state.GoBack.Add(("editor_exec " + string.Join(' ', steps.Select(s => $"\"{s.Replace("\"", "\\\"")}\"")), "the same view"));
        json["steps"] = new JsonArray([.. steps.Select(s => (JsonNode)s)]);
        return state;
    }

    private static void RecordWorkspace(AnnotateState state, List<string> place)
    {
        place.Add("Editor, the workspace");
        if (CollectionManager.VisibleCollection is { } collection) place.Add("collection " + collection.Name);
        var selected = Project.Documents.Where(d => d.IsSelected).ToList();
        if (selected.Count > 0)
        {
            place.Add(selected.Count == 1 ? Path.GetFileName(selected[0].Path) + " selected" : $"{selected.Count} documents selected");
            state.Lines.Add("Selected: " + string.Join(", ", selected.Take(12).Select(d => Relative(d.Path))) + (selected.Count > 12 ? $" and {selected.Count - 12} more" : ""));
        }
        var at = Workspace.Camera.Position;
        state.State["workspace"] = new JsonObject
        {
            ["selected"] = new JsonArray([.. selected.Select(d => (JsonNode)Relative(d.Path))]),
            ["camera"] = Numbers(at.X, at.Y),
            ["zoom"] = Round(Workspace.Zoom),
        };
    }

    private static void RecordEditor(AnnotateState state, DocumentEditor editor, List<string> place, List<string> steps)
    {
        var file = Path.GetFileName(editor.Document.Path);
        place.Add(EditorName(editor));
        // A seamless one is a mode of its parent to the person: the kit's body.
        place.Add(editor is { NestedParent: { } over, Context: { } context }
            ? $"{file} ({(context.Seamless ? "edited" : context.Text)} in {Path.GetFileName(over.Document.Path)})" : file);
        state.Lines.Add("File: " + Relative(editor.Document.Path) + (editor.Document.IsModified ? ", with unsaved changes" : ""));
        state.State["path"] = Relative(editor.Document.Path);

        var chain = Workspace.NestedChain;
        if (chain.Count > 1)
            state.Lines.Add("Nested: " + string.Join(" > ", chain.Select(e => Relative(e.Document.Path) + (e.Context is { } c ? $" ({c.Text})" : ""))) +
                (Workspace.NestedContextShown ? "" : ", the context hidden"));
        var root = chain.Count > 0 ? chain[0] : editor;
        steps.Add("open " + Relative(root.Document.Path));
        for (var i = 1; i < chain.Count; i++)
            if (chain[i].Context is { } link && chain[i - 1] is IAnnotatedEditor parent && parent.AnnotateNestedStep(link) is { } step)
                steps.Add(step);

        if (editor is not IAnnotatedEditor annotated) return;
        try { annotated.Annotate(place, state.Lines, steps); }
        catch (Exception e) { Log.Error($"annotate: {EditorName(editor)}: {e}"); }
    }

    // "MeshEditor": "Mesh editor".
    private static string EditorName(DocumentEditor editor)
    {
        var name = editor.GetType().Name;
        return name.EndsWith("Editor", StringComparison.Ordinal) ? name[..^"Editor".Length] + " editor" : name;
    }

    // ---- what is under a mark ----

    private bool InView(Vector2 point) => _viewport.Contains(point);

    public override void PointsOfInterest(Vector2 min, Vector2 max, List<Vector2> points)
    {
        if (Workspace.ActiveEditor is not IAnnotatedEditor annotated) return;
        var found = new List<Vector2>();
        annotated.AnnotatePoints(min, max, found);
        foreach (var point in found)
            if (InView(point) && point.X >= min.X && point.X <= max.X && point.Y >= min.Y && point.Y <= max.Y) points.Add(point);
    }

    public override void Pick(Vector2 point, List<AnnotateHit> hits)
    {
        if (!Project.IsInitialized) return;
        if (Control(point) is { } control)
        {
            hits.Add(control);
            return;
        }
        if (!InView(point)) return;
        if (Workspace.ActiveEditor is IAnnotatedEditor annotated)
        {
            annotated.AnnotatePick(point, hits);
            return;
        }
        var world = Workspace.Camera.ScreenToWorld(point);
        if (Workspace.ActiveEditor is { } editor)
        {
            // A 2D document: the place on it, in its own units.
            var at = world - editor.Document.Position;
            hits.Add(new AnnotateHit(Path.GetFileName(editor.Document.Path), $"at {Text(at.X)} {Text(at.Y)} in it", new JsonObject
            {
                ["file"] = Relative(editor.Document.Path), ["position"] = Numbers(at.X, at.Y),
            }));
        }
        else if (Workspace.HitTestDocuments(world) is { } document)
            hits.Add(new AnnotateHit($"document {document.Name}", Relative(document.Path), new JsonObject { ["file"] = Relative(document.Path) }, Thing: true));
    }

    // What the interface says there: a side panel's row by its texts ("Body giant"), elsewhere the
    // smallest control; over the document's view only what is drawn on top of it (a toolbar, a
    // palette).
    private AnnotateHit? Control(Vector2 point)
    {
        var panel = Panel(point);
        if (panel is "outliner" or "inspector")
        {
            var row = _texts.Where(t => t.ScreenRect.Y - RowReach <= point.Y && t.ScreenRect.Y + t.ScreenRect.Height + RowReach >= point.Y && Panel(t.ScreenRect.Center) == panel)
                .OrderBy(t => t.ScreenRect.X).Select(t => t.Text).ToList();
            if (row.Count > 0) return Said(panel, string.Join("  ", row), null);
        }
        var inView = InView(point);
        var view = MathF.Max(1f, _viewport.Width * _viewport.Height);
        WidgetInfo? best = null;
        foreach (var widget in _widgets)
        {
            var rect = widget.ScreenRect;
            if (widget.Text.Length == 0 && !widget.IsInteractive || !rect.Contains(point) || rect.Width * rect.Height > view * 0.5f) continue;
            if (inView && !widget.IsInteractive) continue;
            if (best is { } had && had.ScreenRect.Width * had.ScreenRect.Height <= rect.Width * rect.Height) continue;
            best = widget;
        }
        return best is { } found ? Said(panel, found.Text, found.ScreenRect) : inView ? null : Said(panel, "", null);
    }

    private static AnnotateHit Said(string panel, string text, Rect? box)
    {
        var data = new JsonObject { ["panel"] = panel, ["text"] = text };
        if (box is { } b) data["box"] = Numbers(b.X, b.Y, b.Width, b.Height);
        var shown = text.Length > 80 ? text[..80] + "..." : text;
        return new AnnotateHit(panel + (shown.Length > 0 ? $": `{shown}`" : ""),
            box is { } at ? string.Create(CultureInfo.InvariantCulture, $"{(shown.Length > 0 ? "a" : "an unnamed")} control at {at.X:0},{at.Y:0} {at.Width:0}x{at.Height:0}") : "", data, Thing: true);
    }

    private string Panel(Vector2 point) =>
        InView(point) ? "over the view" :
        point.Y < _viewport.Y ? "toolbar" :
        point.X < _viewport.X ? "outliner" :
        point.X >= _viewport.X + _viewport.Width ? "inspector" : "under the view";

    // ---- words ----

    public static string Relative(string path)
    {
        var full = Path.GetFullPath(path);
        var relative = Path.GetRelativePath(Path.GetFullPath(Project.Path), full);
        return (relative.StartsWith("..", StringComparison.Ordinal) ? full : relative).Replace('\\', '/');
    }

    public static string Text(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);
    public static string Text(Vector3 v) => $"{Text(v.X)} {Text(v.Y)} {Text(v.Z)}";
    public static float Round(float value) => MathF.Round(value, 4);
    public static JsonArray Numbers(params float[] values) => new([.. values.Select(v => (JsonNode)Round(v))]);
    public static JsonArray Numbers(Vector3 v) => Numbers(v.X, v.Y, v.Z);
}
