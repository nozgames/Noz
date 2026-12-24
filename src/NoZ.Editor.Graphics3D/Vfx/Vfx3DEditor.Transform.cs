//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The vfx editor as the view's transform target (IView3DTransformTarget; the modal itself, its
//  keys and its math are View3D.Transform.cs): with an emitter chosen in the stack (its row,
//  Main or one of its modules), G / R / S over the view move it, turn it and scale its shape,
//  as Blender's object mode moves an object. Vfx3DEmitterTransform turns the view's delta into
//  the emitter's lines (position, rotation, shape scale).
//
//    pivot       the emitter where the preview plays it: the stand's origin and rotation applied
//                to its position (a sub-emitter: its offset from the stand's origin; it runs at
//                its parent's particles).
//    preview     as an inspector drag: the text follows the transform (Document.Apply, no undo
//                step) and the effect plays again from it.
//    commit      the text put back as it was, then the transformed text as one edit (one undo
//                step; nothing changed, no step).
//    cancel      the text exactly as it was.
//
//  Script verb (agents, tests):
//    vfx xform g|move <metres> [axis x|y|z]    the modal's own path: the value typed (along the
//    vfx xform r|rotate <degrees> [axis x|y|z] axis; a move without one: along X), then
//    vfx xform s|scale <factor> [axis x|y|z]   confirmed
//    vfx xform begin g|r|s                     a modal transform from where the mouse is (left
//                                              running: screenshots, then cancel or confirm)
//    vfx xform cancel | confirm                end a running transform
//    vfx xform info                            state, header, the last transform, the chosen
//                                              emitter's pivot and lines, modified, undo
//    vfx xform expect position|rotation|scale <x> <y> <z> [tolerance] |
//              expect running|idle|modified|unmodified
//

using System.Globalization;
using System.Numerics;
using System.Text;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class Vfx3DEditor : IView3DTransformTarget
{
    private string? _xformEmitter;              // the emitter a running transform moves
    private string _xformText = "";             // the text when it began
    private Vfx3DEmitterFrame _xformFrame;

    // Where the emitter's effect space sits in the view (Vfx3DEmitterFrame).
    private Vfx3DEmitterFrame EmitterFrame(string emitter)
    {
        var origin = StandOrigin(Document.Source.PreviewRadius);
        return Vfx3DEmitterTransform.IsSubEmitter(Document.Parsed, emitter)
            ? new Vfx3DEmitterFrame(origin, Quaternion.Identity)
            : new Vfx3DEmitterFrame(origin, StandRotation());
    }

    // ---- IView3DTransformTarget ----

    void IView3DTransformTarget.CollectTransformPoints(List<Vector3> points)
    {
        _xformEmitter = null;
        var e = ChosenEmitter;
        if (e == null) return;
        // The preview plays the last text without errors: it couldn't follow.
        if (Document.Errors.Count > 0)
        {
            Log.Info("vfx transform: the file has errors (the preview can't follow): fix them first");
            return;
        }
        _xformEmitter = e.Name;
        _xformText = Document.Text;
        _xformFrame = EmitterFrame(e.Name);
        points.Add(Vfx3DEmitterTransform.Pivot(e, _xformFrame));
    }

    void IView3DTransformTarget.PreviewTransform(in View3DTransformDelta delta)
    {
        if (_xformEmitter == null) return;
        Document.Apply(Vfx3DEmitterTransform.Apply(_xformText, _xformEmitter, delta, _xformFrame));
    }

    void IView3DTransformTarget.CommitTransform(in View3DTransformDelta delta)
    {
        if (_xformEmitter == null) return;
        var text = Vfx3DEmitterTransform.Apply(_xformText, _xformEmitter, delta, _xformFrame);
        _xformEmitter = null;
        // The step keeps the text as it was before the preview changed it.
        Document.Apply(_xformText);
        Document.Edit(text);
    }

    void IView3DTransformTarget.CancelTransform()
    {
        if (_xformEmitter == null) return;
        _xformEmitter = null;
        Document.Apply(_xformText);
    }

    // ---- script verb (vfx xform ...) ----

    private const string TransformUsage = "vfx xform: g|move <m> | r|rotate <deg> | s|scale <f> [axis x|y|z] | begin g|r|s | " +
        "cancel | confirm | info | expect position|rotation|scale <x> <y> <z> [tolerance] | expect running|idle|modified|unmodified";

    private string? TransformVerb(string[] a)
    {
        if (a.Length == 0) return TransformUsage;
        var transform = View.Transform;
        switch (a[0].ToLowerInvariant())
        {
            case "g" or "grab" or "move":
                return RunTransform(View3DTransformMode.Translate, a);
            case "r" or "rotate":
                return RunTransform(View3DTransformMode.Rotate, a);
            case "s" or "scale" or "resize":
                return RunTransform(View3DTransformMode.Resize, a);
            case "begin" when a.Length > 1:
            {
                if (View.IsTransforming) return "vfx xform: a transform is running (vfx xform cancel|confirm)";
                var mode = ParseTransformMode(a[1]);
                if (mode == null) return $"vfx xform: unknown mode '{a[1]}' (g|r|s)";
                return transform.Begin(this, mode.Value) ? null : "vfx xform: no emitter chosen (vfx choose <emitter>)";
            }
            case "cancel":
                transform.Cancel();
                return null;
            case "confirm":
                transform.Confirm();
                return null;
            case "info":
                Log.Info("vfx xform: " + TransformText());
                return null;
            case "expect" when a.Length > 1:
                return ExpectTransform(a);
        }
        return TransformUsage;
    }

    private static View3DTransformMode? ParseTransformMode(string word) => word.ToLowerInvariant() switch
    {
        "g" or "grab" or "move" => View3DTransformMode.Translate,
        "r" or "rotate" => View3DTransformMode.Rotate,
        "s" or "scale" or "resize" => View3DTransformMode.Resize,
        _ => null,
    };

    private string? RunTransform(View3DTransformMode mode, string[] a)
    {
        if (View.IsTransforming) return "vfx xform: a transform is running (vfx xform cancel|confirm)";
        float? value = null;
        var axis = -1;
        for (var i = 1; i < a.Length; i++)
        {
            if (a[i].Equals("axis", StringComparison.OrdinalIgnoreCase) && i + 1 < a.Length)
            {
                axis = a[++i].ToLowerInvariant() switch { "x" => 0, "y" => 1, "z" => 2, _ => -2 };
                if (axis < -1) return $"vfx xform: unknown axis '{a[i]}' (x|y|z)";
            }
            else if (value == null && float.TryParse(a[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
                value = v;
            else
                return $"vfx xform: unexpected '{a[i]}'";
        }
        if (value == null) return $"vfx xform: {a[0]} needs a value";
        if (!View.Transform.Run(this, mode, axis, value.Value)) return "vfx xform: no emitter chosen (vfx choose <emitter>), or the file has errors";
        Log.Info($"vfx xform: {View.Transform.LastText}");
        return null;
    }

    private string TransformText()
    {
        var transform = View.Transform;
        var text = new StringBuilder();
        text.Append(transform.IsActive ? $"running {View3DTransform.ModeName(transform.Mode)}, header '{transform.HeaderText}', pivot {Vec(transform.PivotPoint)}, axis {(transform.ConstraintAxis < 0 ? "none" : "XYZ"[transform.ConstraintAxis])}" : "idle");
        text.Append($"; last: {transform.LastText}");
        text.Append($"; document {(Document.IsModified ? "modified" : "not modified")}, undo {(Undo.CanUndo ? "yes" : "no")}, redo {(Undo.CanRedo ? "yes" : "no")}");
        if (ChosenEmitter is { } e)
        {
            text.Append($"; emitter '{e.Name}'{(Vfx3DEmitterTransform.IsSubEmitter(Document.Parsed, e.Name) ? " (sub-emitter)" : "")}");
            text.Append($" pivot {Vec(Vfx3DEmitterTransform.Pivot(e, EmitterFrame(e.Name)))}");
            text.Append($", position {Vec(Vfx3DEmitterTransform.Position(e))}, rotation {Vec(Vfx3DEmitterTransform.Rotation(e))}, shape scale {Vec(Vfx3DEmitterTransform.ShapeScale(e))}");
        }
        else
            text.Append("; no emitter chosen");
        return text.ToString();
    }

    private static string Vec(Vector3 v) => string.Create(CultureInfo.InvariantCulture, $"({v.X:0.######},{v.Y:0.######},{v.Z:0.######})");

    private string? ExpectTransform(string[] a)
    {
        switch (a[1].ToLowerInvariant())
        {
            case "running":
                return View.IsTransforming ? null : "vfx xform: expected a running transform";
            case "idle":
                return View.IsTransforming ? $"vfx xform: expected no transform, one is running ({View.Transform.HeaderText})" : null;
            case "modified":
                return Document.IsModified ? null : "vfx xform: expected the document modified";
            case "unmodified":
                return Document.IsModified ? "vfx xform: expected the document not modified" : null;
            case "position" or "rotation" or "scale" when a.Length > 4:
            {
                if (ChosenEmitter is not { } e) return "vfx xform: no emitter chosen";
                var have = a[1].ToLowerInvariant() switch
                {
                    "position" => Vfx3DEmitterTransform.Position(e),
                    "rotation" => Vfx3DEmitterTransform.Rotation(e),
                    _ => Vfx3DEmitterTransform.ShapeScale(e),
                };
                float F(string s) => float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
                var want = new Vector3(F(a[2]), F(a[3]), F(a[4]));
                var tolerance = a.Length > 5 ? F(a[5]) : 1e-4f;
                return Vector3.Distance(have, want) <= tolerance ? null : $"vfx xform: expected {a[1]} {Vec(want)}, is {Vec(have)}";
            }
        }
        return TransformUsage;
    }
}
