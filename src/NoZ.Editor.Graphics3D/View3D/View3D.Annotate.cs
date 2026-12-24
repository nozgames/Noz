//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The 3D editors' side of annotation mode (docs/Annotate.md), once for all of them:
//
//    state     `view3d` in `state` (EditorAutomation.RegisterState): the camera, the shading and
//              the view's toggles; a note's state.json has it, as scripts do.
//    place     AnnotateView (the editor's own words, lines and steps), then the camera as a step
//              (`view3d camera ...`: the exact view again).
//    picks     one ray through the picture's pixel. The open editor and every ancestor drawn
//              behind it (nested editors) are asked what it meets, each in its own space
//              (AnnotateRay); what is nearest is what the person sees there, so it is the answer.
//

using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using NoZ.Diagnostics;

namespace NoZ.Editor.Graphics3D;

public sealed partial class View3D
{
    private static void RegisterStates() =>
        EditorAutomation.RegisterState("view3d", () => Workspace.ActiveEditor is View3DEditor editor ? editor.View.StateJson() : null);

    private const float Degrees = 180f / MathF.PI;

    private JsonObject StateJson() => new()
    {
        ["yaw"] = EditorRecorder.Round(Orbit.Yaw * Degrees),
        ["pitch"] = EditorRecorder.Round(Orbit.Pitch * Degrees),
        ["distance"] = EditorRecorder.Round(Orbit.Distance),
        ["target"] = EditorRecorder.Numbers(Orbit.Target),
        ["eye"] = EditorRecorder.Numbers(Orbit.Eye),
        ["perspective"] = Orbit.Perspective,
        ["fieldOfView"] = EditorRecorder.Round(Orbit.Camera.FieldOfView * Degrees),
        ["viewport"] = EditorRecorder.Numbers(ViewOrigin.X, ViewOrigin.Y, TargetPixels.X, TargetPixels.Y),
        ["shading"] = ShadingName(Shading),
        ["xray"] = XRay,
        ["grid"] = ShowGrid,
        ["gradients"] = GradientsName,
        ["shine"] = ShineName,
        ["sceneWorld"] = SceneWorld,
        ["orientation"] = OrientationName(Editor3DViewSettings.Orientation),
        ["inContext"] = InContext,
        ["tool"] = ToolJson(),
    };

    // The step that gives this camera again.
    internal string CameraStep() => string.Create(CultureInfo.InvariantCulture,
        $"view3d camera {Orbit.Yaw * Degrees:0.###} {Orbit.Pitch * Degrees:0.###} {Orbit.Distance:0.####} {Orbit.Target.X:0.####} {Orbit.Target.Y:0.####} {Orbit.Target.Z:0.####} {(Orbit.Perspective ? "persp" : "ortho")}");

    private string? SetCameraVerb(string name, string[] args)
    {
        const string usage = "camera <yaw> <pitch> <distance m> <x> <y> <z> [persp|ortho]";
        if (args.Length < 8) return $"{name}: {usage}";
        Span<float> v = stackalloc float[6];
        for (var i = 0; i < 6; i++)
            if (!float.TryParse(args[2 + i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i])) return $"{name}: '{args[2 + i]}' is not a number ({usage})";
        if (v[2] <= 0f) return $"{name}: the distance must be over 0";
        var perspective = args.Length > 8 ? args[8] is "persp" or "perspective" : Orbit.Perspective;
        Orbit.Restore(new OrbitState(v[0] / Degrees, Math.Clamp(v[1] / Degrees, -MathF.PI / 2, MathF.PI / 2), new Vector3(v[3], v[4], v[5]), v[2], perspective, false));
        return null;
    }
}

// Something a ray through the picture meets: how far along it (the editor's own space).
public readonly record struct AnnotateFound(float Distance, AnnotateHit Hit);

public abstract partial class View3DEditor : IAnnotatedEditor
{
    // The editor's own part of a note: see IAnnotatedEditor.Annotate.
    protected virtual void AnnotateView(List<string> place, List<string> lines, List<string> steps) { }

    // What a ray meets here, in this editor's own space. omit: what the editor nested over it is
    // (that one answers for it), null for the open editor.
    protected virtual void AnnotateRay(Vector3 origin, Vector3 direction, NestedContext? omit, List<AnnotateFound> found) { }

    // What has no surface (a light, a bone's dot, a particle), by how near its pixel is: told
    // before what is behind it.
    protected virtual void AnnotateNear(Vector2 view, List<AnnotateHit> hits) { }

    // Where such things are, in view pixels.
    protected virtual void AnnotateSmall(List<Vector2> view) { }

    public virtual string? AnnotateNestedStep(NestedContext context) => null;

    public void Annotate(List<string> place, List<string> lines, List<string> steps)
    {
        AnnotateView(place, lines, steps);
        steps.Add(View.CameraStep());
        var orbit = View.Orbit;
        lines.Add(string.Create(CultureInfo.InvariantCulture,
            $"View: yaw {orbit.Yaw * 180 / MathF.PI:0.#}, pitch {orbit.Pitch * 180 / MathF.PI:0.#}, {orbit.Distance:0.##} m from {EditorRecorder.Text(orbit.Target)}, {(orbit.Perspective ? "perspective" : "orthographic")}, {View.Shading.ToString().ToLowerInvariant()}"));
    }

    public void AnnotatePick(Vector2 window, List<AnnotateHit> hits)
    {
        var pixel = View.WindowToView(window);
        AnnotateNear(pixel, hits);
        var (origin, direction) = View.TransformView.Ray(pixel);
        var found = new List<AnnotateFound>();
        AnnotateRay(origin, direction, null, found);
        if (View.InContext)
        {
            // The ray in the backdrop's space, then in each ancestor's.
            var worldOrigin = Vector3.Transform(origin, View.ContextFrame);
            var worldDirection = Vector3.Normalize(Vector3.TransformNormal(direction, View.ContextFrame));
            for (var i = 0; i < found.Count; i++) found[i] = found[i] with { Distance = found[i].Distance * View.ContextScale };
            for (var i = 0; i < Workspace.BackdropCount; i++)
            {
                if (Workspace.BackdropEditor(i) is not View3DEditor ancestor) continue;
                var frame = Workspace.NestedFrame(ancestor);
                if (!Matrix4x4.Invert(frame, out var inverse)) continue;
                var local = Vector3.TransformNormal(worldDirection, inverse);
                var scale = local.Length();
                if (scale < 1e-9f) continue;
                var first = found.Count;
                ancestor.AnnotateRay(Vector3.Transform(worldOrigin, inverse), local / scale, Workspace.BackdropOmit(ancestor), found);
                for (var k = first; k < found.Count; k++) found[k] = found[k] with { Distance = found[k].Distance / scale };
            }
        }
        if (found.Count > 0) hits.Add(found.MinBy(f => f.Distance).Hit);
    }

    public void AnnotatePoints(Vector2 min, Vector2 max, List<Vector2> points)
    {
        var first = points.Count;
        AnnotateSmall(points);
        for (var i = first; i < points.Count; i++) points[i] = View.ViewToWindow(points[i]);
    }
}
