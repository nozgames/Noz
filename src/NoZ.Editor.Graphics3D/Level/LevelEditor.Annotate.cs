//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The level editor's side of annotation mode (docs/Annotate.md; View3D.Annotate.cs) and
//  its `level` in `state`: the selection and what is hidden. Under a mark: the placed mesh or
//  entity drawn there with the place hit, in the level and on the piece; or the light, marker or
//  clip box whose middle is within a few pixels.
//

using System.Numerics;
using System.Text.Json.Nodes;
using NoZ.Diagnostics;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class LevelEditor
{
    private const float AnnotateNearPixels = 12f;
    private const int AnnotatedNames = 64;
    private static bool _annotateRegistered;

    private static void RegisterAnnotateState()
    {
        if (_annotateRegistered) return;
        _annotateRegistered = true;
        // The level's, also under an editor nested over it (its selection stays as it was).
        EditorAutomation.RegisterState("level", () => (Workspace.ActiveEditor as LevelEditor ?? Workspace.NestedChain.OfType<LevelEditor>().LastOrDefault())?.LevelState());
    }

    private JsonObject LevelState()
    {
        Table();
        return new JsonObject
        {
            ["objects"] = _objects.Count(o => !o.IsGroup),
            ["selected"] = new JsonArray([.. _document.Selected.Order(StringComparer.Ordinal).Take(AnnotatedNames).Select(n => (JsonNode)(Find(n) is { } o ? Json(o) : n))]),
            ["selectedCount"] = _document.Selected.Count,
            ["active"] = _document.Active,
            ["hidden"] = new JsonArray([.. _hidden.Order(StringComparer.Ordinal).Take(AnnotatedNames).Select(n => (JsonNode)n)]),
            ["hiddenCount"] = _hidden.Count,
            ["snap"] = _snapOn,
            ["nested"] = NestedObject,
            ["outline"] = new JsonObject
            {
                ["drawn"] = OutlineShown,
                ["selected"] = _outlineSelected,
                ["active"] = _outlineActive,
                ["objects"] = _outlineObjects,
            },
        };
    }

    private static JsonObject Json(LevelObject obj) => new()
    {
        ["name"] = obj.Name,
        ["kind"] = obj.Kind.ToString().ToLowerInvariant(),
        ["asset"] = obj.Asset.Length > 0 ? obj.Asset : null,
        ["position"] = EditorRecorder.Numbers(obj.Position),
        ["yaw"] = obj.Yaw,
        ["line"] = obj.Line,
    };

    protected override void AnnotateView(List<string> place, List<string> lines, List<string> steps)
    {
        var selected = _document.Selected.Order(StringComparer.Ordinal).ToList();
        if (_document.Active is { } active) place.Add($"{active} selected" + (selected.Count > 1 ? $" and {selected.Count - 1} more" : ""));
        else if (selected.Count > 0) place.Add($"{selected.Count} selected");
        if (selected.Count > 0)
        {
            lines.Add("Selected: " + string.Join(", ", selected.Take(12)) + (selected.Count > 12 ? $" and {selected.Count - 12} more" : ""));
            steps.Add("level select " + string.Join(",", selected.Take(AnnotatedNames)));
        }
        if (_hidden.Count > 0) lines.Add("Hidden: " + string.Join(", ", _hidden.Order(StringComparer.Ordinal).Take(12)) + (_hidden.Count > 12 ? $" and {_hidden.Count - 12} more" : ""));
    }

    public override string? AnnotateNestedStep(NestedContext context) => context.Kind == PlacementContext ? "level open " + context.Name : null;

    protected override void AnnotateRay(Vector3 origin, Vector3 direction, NestedContext? omit, List<AnnotateFound> found)
    {
        if (omit?.Kind == PlacementContext) _omitObject = omit.Name;
        LevelObject? obj;
        Vector3 point, normal;
        try { obj = RayHit(origin, direction, out point, out normal, pickableOnly: false); }
        finally { _omitObject = null; }
        if (obj == null) return;
        var data = Json(obj);
        data["level"] = EditorRecorder.Relative(_document.Path);
        data["hit"] = EditorRecorder.Numbers(point);
        data["normal"] = EditorRecorder.Numbers(normal);
        if (Matrix4x4.Invert(obj.Matrix, out var inverse)) data["onPiece"] = EditorRecorder.Numbers(Vector3.Transform(point, inverse));
        found.Add(new AnnotateFound(Vector3.Distance(origin, point), new AnnotateHit($"{obj.Name} ({obj.Asset})", $"placed at {EditorRecorder.Text(obj.Position)}, hit at {EditorRecorder.Text(point)}", data, Thing: true)));
    }

    private IEnumerable<(LevelObject Object, Vector2 Pixel)> Small()
    {
        foreach (var obj in _objects)
            if (obj.Kind is LevelObjectKind.Light or LevelObjectKind.Marker or LevelObjectKind.Clip && !IsHidden(obj) && View.Project(obj.Position, out var pixel))
                yield return (obj, pixel);
    }

    protected override void AnnotateSmall(List<Vector2> view)
    {
        foreach (var (_, pixel) in Small()) view.Add(pixel);
    }

    protected override void AnnotateNear(Vector2 view, List<AnnotateHit> hits)
    {
        var reach = AnnotateNearPixels * View3D.PixelSize;
        foreach (var (obj, pixel) in Small().Where(s => Vector2.Distance(s.Pixel, view) <= reach).OrderBy(s => Vector2.Distance(s.Pixel, view)).Take(3))
            hits.Add(new AnnotateHit($"{obj.Kind.ToString().ToLowerInvariant()} {obj.Name}", $"at {EditorRecorder.Text(obj.Position)}", Json(obj), Thing: true));
    }
}
