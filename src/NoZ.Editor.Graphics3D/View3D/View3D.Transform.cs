//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The modal transform (Move / Rotate / Scale on Blender's keys) in the shared 3D view, for
//  anything an editor can move: it knows points and a pivot, never what they are.
//
//    target      IView3DTransformTarget: the editor's selection as points (the pivot is their
//                median), a live preview of a delta, commit (one undo step) and cancel (back
//                exactly as it was). The mesh editor moves vertices (MeshEditor.Transform.cs).
//    delta       View3DTransformDelta: pivot, translation, rotation (world space, whichever axes
//                were locked: a target commits it as ever), scale along the view's axes or, a
//                locked local axis, the selection's (ScaleFrame); Apply(p) = pivot + R (S (p - pivot)) + T.
//    modes       Grab (G: the cursor's move in the view plane at the pivot's depth), Rotate (R:
//                the cursor's turn around the pivot on screen, View3DTransformAngle: from where it
//                started, wound past half turns; a held cursor holds the angle), Scale (S: the
//                cursor's distance to the pivot over the starting one, negative across it).
//                G / R / S during one switch modes.
//    constraint  X / Y / Z lock to that axis (move along it, rotate about it, scale along it);
//                Shift+X / Y / Z to the plane across it (move in the plane, rotate about the
//                axis, scale along the other two; Blender's). The same key again switches the
//                lock to the other orientation (below), a third time frees it. Locked, a move
//                takes the point of the axis nearest the view ray through the cursor (Blender's
//                axisProjection), a plane the cursor's move slid along the view into it
//                (planeProjection). The locked axis (a plane: its two) is drawn through the pivot
//                in the theme's axis colour.
//    orientation the axes X / Y / Z are (View3DTransformLock; Editor3DViewSettings.Orientation, L
//                cycles it, the toolbar's orientation button): Global, the world's (default; nested
//                in a turned placement, View3D.GlobalAxes); Local, the selection's own frame as the
//                transform began (IView3DTransformTarget.LocalFrame: a bone as posed, a prop as
//                placed, the mesh's own axes in 1 / 2 / 3); Normal, the selection's normal frame,
//                Y the normal (NormalFrame: the mesh editor's 1 / 2 / 3). A mode without Normal
//                takes its Local, without Local Global; a selection whose normals cancel takes
//                Global and the header says so. The axis key twice: Global from Local or Normal,
//                from Global Normal where the mode has it, else Local (G Y Y: along the normal,
//                the setting kept). L during a transform switches the lock in force in place;
//                the header says `(local)` / `(normal)`. Free moves and turns don't change.
//                While Local or Normal is in force, its frame is drawn as a small triad at its
//                origin (View3D.DrawLocalAxes), during a transform where it began.
//    own snap    a target may take Ctrl on a Grab for its own snap (IView3DTransformTarget.SnapsMove /
//                SnapMove: the mesh editor's, onto the vertex under the cursor) in place of the
//                increment snap; it applies while nothing is typed or locked.
//    proportional Blender's proportional editing (W, Blender's O; the view's Proportional button;
//                Editor3DViewSettings.Proportional / ProportionalSize, kept in .noz/project.cfg): where the
//                target has it (IView3DTransformTarget.HasProportional: the mesh editor's vertices),
//                the delta carries the size (View3DTransformDelta.ProportionalSize) and the target
//                also moves what lies within it of the selection, by Weight (smooth falloff:
//                1 at the selection, 0 at the size) through Apply(p, weight): that share of the
//                move, the turn and the scale. During the transform W turns it on and off, the
//                wheel (up: larger), [ / ] and Page Up / Page Down make the size a tenth larger or
//                smaller (the wheel no longer zooms meanwhile); a circle of the size is drawn round
//                the pivot and the header ends with it.
//    typed       a value typed (View3DNumInput: digits, '.', '-' flips the sign, Backspace):
//                metres along the locked axis (a plane's first, else X; of the orientation in
//                force), degrees, a scale factor.
//    snapping    Ctrl held: Grab to the grid step the view shows at the pivot (or the target's own
//                snap, above), Rotate to 5 degrees, Scale to 0.1. A target may snap by default (IView3DTransformTarget.Snap:
//                the level editor's 0.5 m and 90 degrees, its toolbar magnet), Ctrl then frees,
//                with its own steps; and on an absolute grid (SnapAnchor, Blender's Absolute
//                Increment Snap): the move T becomes snap(anchor + T) - anchor, so the anchor (the
//                active object's origin) lands on the grid. Typed values are never snapped.
//    confirm     left button, Enter, Space; cancel: right button, Escape (the points restored).
//                Meanwhile no other key, click or drag reaches the editor; the wheel still zooms.
//    drawing     DrawTransform: the locked axis, and for Rotate and Scale a dashed line from the
//                pivot to the cursor with arrows (the cursor hidden; Grab: the move cursor),
//                sized by View3D.PixelSize; HeaderText replaces the toolbar's items.
//

using System.Globalization;
using System.Numerics;
using System.Text;

namespace NoZ.Editor.Graphics3D;

public enum View3DTransformMode { Translate, Rotate, Resize }

public readonly struct View3DTransformDelta
{
    public Vector3 Pivot { get; init; }
    public Vector3 Translation { get; init; }
    public Quaternion Rotation { get; init; }
    // Along the engine's axes (View3DControls.Axis), in their order; ScaleFrame set: along its X / Y / Z
    // (a scale locked to a local axis).
    public Vector3 Scale { get; init; }
    public Quaternion? ScaleFrame { get; init; }
    // Proportional editing's size (metres; 0: off): the target also moves what lies within it of
    // the selection, by Weight.
    public float ProportionalSize { get; init; }

    // The share of the delta a point `distance` from the selection takes (Blender's Smooth
    // falloff: 3t^2 - 2t^3, t = 1 - distance / size; 0 at and past the size).
    public float Weight(float distance)
    {
        if (ProportionalSize <= 0f || !(distance < ProportionalSize)) return 0f;
        var t = 1f - MathF.Max(0f, distance) / ProportionalSize;
        return t * t * (3f - 2f * t);
    }

    // That share of the delta (proportional editing): the move times weight, the turn that far
    // round (slerp from none), the scale that far from 1.
    public Vector3 Apply(Vector3 point, float weight)
    {
        if (weight >= 1f) return Apply(point);
        if (weight <= 0f) return point;
        var partial = this with
        {
            Translation = Translation * weight,
            Rotation = Quaternion.Slerp(Quaternion.Identity, Rotation, weight),
            Scale = Vector3.One + (Scale - Vector3.One) * weight,
        };
        return partial.Apply(point);
    }

    // The axis Scale's component i is along.
    public Vector3 ScaleAxis(int i) => ScaleFrame is { } frame
        ? Vector3.Normalize(Vector3.Transform(View3DTransformMath.LocalAxis(i), frame))
        : View3DControls.Axis(i);

    public static View3DTransformDelta None(Vector3 pivot) => new()
    {
        Pivot = pivot,
        Rotation = Quaternion.Identity,
        Scale = Vector3.One,
    };

    public bool IsIdentity => Translation == Vector3.Zero && Rotation.IsIdentity && Scale == Vector3.One;

    public Vector3 Apply(Vector3 point)
    {
        var local = point - Pivot;
        if (Scale != Vector3.One)
        {
            var scaled = local;
            for (var i = 0; i < 3; i++)
            {
                var axis = ScaleAxis(i);
                scaled += axis * (Vector3.Dot(local, axis) * (View3DTransform.Component(Scale, i) - 1f));
            }
            local = scaled;
        }
        return Pivot + Vector3.Transform(local, Rotation) + Translation;
    }
}

// What a transform moves: an editor's selection, as points.
public interface IView3DTransformTarget
{
    // The points the transform moves (where they are now); none: nothing to move.
    void CollectTransformPoints(List<Vector3> points);
    // Shows the points moved by delta (every frame of the transform; from where they started).
    void PreviewTransform(in View3DTransformDelta delta);
    // Makes it so: one undo step.
    void CommitTransform(in View3DTransformDelta delta);
    // Back exactly as before the transform.
    void CancelTransform();
    // How it snaps (default: only with Ctrl held, to the view's grid step, 5 degrees, 0.1).
    View3DSnap Snap => View3DSnap.Off;
    // Where the absolute grid is anchored (null: a move snaps by itself, relative).
    Vector3? SnapAnchor => null;
    // The selection's own frame now (its origin and axes: X / Y / Z are the rotation's of the
    // engine's), for Local (View3DOrientation): asked as a transform begins (after
    // CollectTransformPoints) and while Local is on, for its triad. null: none, the view's axes.
    View3DFrame? LocalFrame => null;
    // Whether its selection can have a frame of its own here (the mode, whatever is selected):
    // where false, Local is Global here (the view's orientation button hides where neither this
    // nor HasNormalFrames).
    bool HasLocalFrames => false;
    // The selection's normal frame (Normal, View3DOrientation: Y along the selection's normal, X
    // along an edge of it), asked as a transform begins and while Normal is on, for its triad.
    // null where HasNormalFrames: the selection's normals cancel out (Global instead, said so).
    View3DFrame? NormalFrame => null;
    // Whether the mode has normal frames (the mesh editor's 1 / 2 / 3); where false, Normal is the
    // mode's Local (else Global).
    bool HasNormalFrames => false;
    // Whether this kind of transform applies (false: its key does nothing, and a running
    // transform's key for it doesn't switch to it; the mesh editor's Animate mode has no scale).
    bool CanTransform(View3DTransformMode mode) => true;
    // Whether proportional editing applies here (the mode, whatever is selected): where false, O
    // and the view's Proportional button do nothing (the button hides) and a transform's delta
    // carries no size.
    bool HasProportional => false;
    // Whether a Grab's Ctrl is the target's own snap (SnapMove) instead of the view's increment
    // snap (the mesh editor's vertex snap); asked as the Grab starts and every frame of it.
    bool SnapsMove => false;
    // The target's snapped move, asked every frame of a Grab when SnapsMove: snapping is Ctrl held
    // with nothing typed and no axis locked (false: it must not snap, and drops what it showed).
    // null: the view's move, unsnapped. label: what it snapped to (or didn't), for the header.
    Vector3? SnapMove(in View3DTransformView view, Vector2 start, Vector2 mouse, bool snapping, out string? label)
    {
        label = null;
        return null;
    }
}

// A frame: an origin and the axes of a rotation (world space).
public readonly record struct View3DFrame(Vector3 Origin, Quaternion Rotation);

// What X / Y / Z lock a transform to (View3DTransform): the axis (-1: none), whether it is the
// axis or the plane across it (Shift+X: X locked out, Y and Z free; Blender's), and the axes it is
// one of, by orientation (View3DOrientation), each a frame taken as the transform began:
//   Global  the world's axes (GlobalFrame: the editor's own space nested in a turned placement;
//           null: the engine's, View3DControls.Axis);
//   Local   the target's frame (Frame; IView3DTransformTarget.LocalFrame);
//   Normal  the selection's normal frame, Y along the normal (NormalFrame; HasNormals: the
//           target's mode has them, so a missing one is a selection whose normals cancel).
// The setting (Wanted) falls back where the target lacks its frame: Normal to Local where the mode
// has no normals (to Global where its selection's normal degenerates: Note says so), Local to
// Global. The axis key pressed twice switches the lock to the other orientation (Alternate:
// Global from Local or Normal; from Global, Normal where the mode has it, else Local), a third
// time frees it; where the other is the same as the chosen one the second press frees it. The
// setting may change with an axis locked (L during a transform): the lock stays on its letter, its
// axis turns to the new orientation's.
public sealed class View3DTransformLock
{
    private static readonly string[] Letters = ["X", "Y", "Z"];

    public int Axis { get; private set; } = -1;
    public bool Plane { get; private set; }
    public bool Alternate { get; private set; }
    public Quaternion? GlobalFrame { get; private set; }
    public Quaternion? Frame { get; private set; }
    public Quaternion? NormalFrame { get; private set; }
    public bool HasNormals { get; private set; }
    public View3DOrientation Wanted { get; set; }
    // Local wanted (the two-way setting's tests and callers): setting it chooses Local or Global.
    public bool LocalWanted
    {
        get => Wanted == View3DOrientation.Local;
        set => Wanted = value ? View3DOrientation.Local : View3DOrientation.Global;
    }

    // The orientation the setting gives here, after the fallbacks.
    public View3DOrientation Chosen => Resolve(Wanted);
    // The orientation a double press switches to from the chosen one.
    public View3DOrientation Other => Chosen != View3DOrientation.Global ? View3DOrientation.Global
        : NormalFrame != null ? View3DOrientation.Normal
        : Frame != null ? View3DOrientation.Local : View3DOrientation.Global;
    // The orientation the axes are in now: the chosen one, or the other after a double press.
    public View3DOrientation InForce => Axis >= 0 && Alternate ? Other : Chosen;
    public bool IsLocal => InForce == View3DOrientation.Local;
    public bool IsNormal => InForce == View3DOrientation.Normal;
    // Normal wanted, the mode has normals, but this selection's cancel out (Global instead).
    public bool NormalDegenerate => Wanted == View3DOrientation.Normal && HasNormals && NormalFrame == null;

    private View3DOrientation Resolve(View3DOrientation wanted) => wanted switch
    {
        View3DOrientation.Normal when HasNormals => NormalFrame != null ? View3DOrientation.Normal : View3DOrientation.Global,
        View3DOrientation.Normal or View3DOrientation.Local => Frame != null ? View3DOrientation.Local : View3DOrientation.Global,
        _ => View3DOrientation.Global,
    };

    public void Begin(Quaternion? frame, bool local) => Begin(frame, local ? View3DOrientation.Local : View3DOrientation.Global);

    public void Begin(Quaternion? frame, View3DOrientation wanted, Quaternion? normal = null, bool hasNormals = false, Quaternion? global = null)
    {
        Axis = -1;
        Plane = false;
        Alternate = false;
        Frame = Unit(frame);
        NormalFrame = Unit(normal);
        HasNormals = hasNormals;
        GlobalFrame = Unit(global);
        Wanted = wanted;
    }

    private static Quaternion? Unit(Quaternion? q) => q is { } r && r.LengthSquared() > 1e-12f && float.IsFinite(r.LengthSquared()) ? Quaternion.Normalize(r) : null;

    // X / Y / Z pressed (plane: with Shift): another axis or kind locks to it in the chosen
    // orientation; the same again switches to the other orientation, a third time frees it.
    public void Press(int axis, bool plane = false)
    {
        if (Axis != axis || Plane != plane)
        {
            Axis = axis;
            Plane = plane;
            Alternate = false;
            return;
        }
        if (!Alternate && Other != Chosen)
        {
            Alternate = true;
            return;
        }
        Free();
    }

    public void Free()
    {
        Axis = -1;
        Plane = false;
        Alternate = false;
    }

    // Set (scripts): -1 free.
    public void Set(int axis, bool plane = false, bool alternate = false)
    {
        Axis = axis is >= 0 and < 3 ? axis : -1;
        Plane = Axis >= 0 && plane;
        Alternate = Axis >= 0 && alternate;
    }

    // The rotation of an orientation's axes (null: the engine's).
    public Quaternion? Rotation(View3DOrientation orientation) => orientation switch
    {
        View3DOrientation.Local => Frame,
        View3DOrientation.Normal => NormalFrame,
        _ => GlobalFrame,
    };

    private static Vector3 Along(Quaternion? rotation, int i) => rotation is { } q
        ? Vector3.Normalize(Vector3.Transform(View3DTransformMath.LocalAxis(i), q))
        : View3DControls.Axis(i);

    // The axis i of the orientation in force (unit, in the target's space).
    public Vector3 Vector(int i) => Along(Rotation(InForce), i);
    // The axis i of Global (a free move's axes).
    public Vector3 GlobalVector(int i) => Along(GlobalFrame, i);

    // A delta's ScaleFrame: the orientation in force's frame (null: the engine's axes).
    public Quaternion? ScaleFrame => Rotation(InForce);

    // The axes a move may take: the locked one, the plane's two, or (free) none.
    public int FirstFree => Axis < 0 ? 0 : Plane ? (Axis == 0 ? 1 : 0) : Axis;

    // " (local)", " (normal)", nothing for Global.
    public static string Suffix(View3DOrientation orientation) => orientation switch
    {
        View3DOrientation.Local => " (local)",
        View3DOrientation.Normal => " (normal)",
        _ => "",
    };

    // The header's: " along X", " along Y (normal)", " locking X (local)"; nothing when free.
    public string Text => Axis < 0 ? "" : $" {(Plane ? "locking" : "along")} {Letters[Axis]}{Suffix(InForce)}";

    // What the header adds when the setting fell back for this selection.
    public string Note => NormalDegenerate ? "   normal: none (the normals cancel), global axes" : "";

    // A typed move (metres): along the locked axis, a plane's first axis, else X.
    public Vector3 TypedMove(float metres) => Vector(FirstFree) * metres;

    // A turn about the locked axis, or the axis a plane locks out (degrees, right-handed; nothing
    // locked: about X).
    public Quaternion Turn(float degrees) =>
        Quaternion.CreateFromAxisAngle(Vector(Axis < 0 ? 0 : Axis), degrees * MathF.PI / 180f);

    // A scale of ratio along the locked axis, across a plane's two, or everywhere (nothing locked).
    public Vector3 Stretch(float ratio)
    {
        if (Axis < 0) return new Vector3(ratio);
        Span<float> s = [1f, 1f, 1f];
        for (var i = 0; i < 3; i++)
            if (Plane ? i != Axis : i == Axis) s[i] = ratio;
        return new Vector3(s[0], s[1], s[2]);
    }
}

// A target's snapping: ByDefault snaps without Ctrl (Ctrl frees); a step of 0 is the view's own
// (Grab: the grid step it shows; Rotate: 5 degrees; Scale: 0.1).
public readonly record struct View3DSnap(bool ByDefault, float MoveStep = 0f, float RotateDegrees = 0f, float ScaleStep = 0f)
{
    public static View3DSnap Off => default;
}

// The view as the transform's math needs it (from View3D.TransformView; tests make their own).
public readonly struct View3DTransformView
{
    public readonly Matrix4x4 ViewProjection;
    public readonly Vector2 Pixels;
    public readonly Vector3 Eye;
    public readonly Vector3 ToEye;          // the view's direction toward the viewer
    public readonly bool Perspective;
    private readonly Matrix4x4 _inverse;

    public View3DTransformView(Matrix4x4 viewProjection, Vector2 pixels, Vector3 eye, Vector3 toEye, bool perspective)
    {
        ViewProjection = viewProjection;
        Pixels = pixels;
        Eye = eye;
        ToEye = Vector3.Normalize(toEye);
        Perspective = perspective;
        Matrix4x4.Invert(viewProjection, out _inverse);
    }

    // From a point toward the viewer.
    public Vector3 ViewVector(Vector3 at) => Perspective && Vector3.DistanceSquared(Eye, at) > 1e-12f ? Vector3.Normalize(Eye - at) : ToEye;

    public bool Project(Vector3 world, out Vector2 pixel)
    {
        var clip = Vector4.Transform(new Vector4(world, 1f), ViewProjection);
        pixel = default;
        if (clip.W <= 1e-6f) return false;
        pixel = new Vector2((clip.X / clip.W + 1f) * 0.5f * Pixels.X, (1f - clip.Y / clip.W) * 0.5f * Pixels.Y);
        return true;
    }

    // A pixel's ray: from the near plane (reversed-Z: depth 1) into the scene.
    public (Vector3 Origin, Vector3 Direction) Ray(Vector2 pixel)
    {
        var x = pixel.X / Pixels.X * 2f - 1f;
        var y = 1f - pixel.Y / Pixels.Y * 2f;
        var near = Unproject(x, y, 1f);
        var far = Unproject(x, y, 0.5f);
        var direction = far - near;
        return (near, direction.LengthSquared() > 0 ? Vector3.Normalize(direction) : -ToEye);
    }

    private Vector3 Unproject(float x, float y, float z)
    {
        var p = Vector4.Transform(new Vector4(x, y, z, 1f), _inverse);
        return new Vector3(p.X, p.Y, p.Z) / p.W;
    }

    // Where a pixel's ray meets the plane through a point across the view.
    public Vector3 AtDepth(Vector2 pixel, Vector3 point)
    {
        var (origin, direction) = Ray(pixel);
        var normal = ToEye;
        var denom = Vector3.Dot(direction, normal);
        if (MathF.Abs(denom) < 1e-12f) return point;
        return origin + direction * (Vector3.Dot(point - origin, normal) / denom);
    }

    // The screen's up at a point (unit, world space).
    public Vector3 ScreenUp(Vector3 at)
    {
        Project(at, out var p);
        var up = AtDepth(p - new Vector2(0f, 1f), at) - AtDepth(p, at);
        return up.LengthSquared() > 0 ? Vector3.Normalize(up) : Vector3.UnitY;
    }
}

public static class View3DTransformMath
{
    public const float AxisFallbackDegrees = 5f;

    // Each vertex's straight-line distance to the nearest of `moved` (skipped ones: infinity; proportional editing): a
    // sweep along X over the moved sorted by X, stopping where X alone is farther than the best.
    public static float[] NearestMoved(Vector3[] positions, int[] moved, bool[] skip)
    {
        var result = new float[positions.Length];
        var sorted = moved.Select(v => positions[v]).OrderBy(p => p.X).ToArray();
        var xs = sorted.Select(p => p.X).ToArray();
        for (var v = 0; v < positions.Length; v++)
        {
            if (skip[v] || sorted.Length == 0)
            {
                result[v] = float.PositiveInfinity;
                continue;
            }
            var p = positions[v];
            var start = Array.BinarySearch(xs, p.X);
            if (start < 0) start = ~start;
            var best = float.PositiveInfinity;
            for (var i = start; i < sorted.Length; i++)
            {
                var dx = sorted[i].X - p.X;
                if (dx * dx >= best) break;
                best = MathF.Min(best, Vector3.DistanceSquared(sorted[i], p));
            }
            for (var i = start - 1; i >= 0; i--)
            {
                var dx = p.X - sorted[i].X;
                if (dx * dx >= best) break;
                best = MathF.Min(best, Vector3.DistanceSquared(sorted[i], p));
            }
            result[v] = MathF.Sqrt(best);
        }
        return result;
    }


    // A frame's own X / Y / Z (before its rotation): the engine's.
    public static Vector3 LocalAxis(int i) => i switch { 0 => Vector3.UnitX, 1 => Vector3.UnitY, _ => Vector3.UnitZ };

    // The move along an axis through center for a free move (Blender's axisProjection): the
    // point of the axis nearest the view ray through center + input. Within 5 degrees of the
    // view the vertical part of the move, squared, goes along the axis instead.
    public static Vector3 AxisProjection(in View3DTransformView view, Vector3 center, Vector3 axis, Vector3 input)
    {
        if (input == Vector3.Zero) return Vector3.Zero;
        axis = Vector3.Normalize(axis);
        var cos = Math.Clamp(Vector3.Dot(axis, view.ToEye), -1f, 1f);
        if (MathF.Acos(MathF.Abs(cos)) < AxisFallbackDegrees * MathF.PI / 180f)
        {
            var factor = Vector3.Dot(input, view.ScreenUp(center)) * 2f;
            factor = factor < 0 ? -factor * factor : factor * factor;
            return axis * -factor;
        }
        var plane = Vector3.Cross(view.ViewVector(center), axis);
        var vec = input;
        var planeLength2 = plane.LengthSquared();
        if (planeLength2 > 0) vec -= plane * (Vector3.Dot(input, plane) / planeLength2);
        var v = vec + center;
        var norm = view.ViewVector(v);
        var along = Vector3.Dot(axis, norm);
        if (1f - MathF.Abs(along) < 0.0002f) return axis * (along > 0 ? 1e9f : -1e9f);
        return RayRay(center, axis, v, norm, out var mul) ? axis * mul : Vector3.Zero;
    }

    // A free move onto the plane through center across normal (a plane lock, Shift+X; Blender's
    // planeProjection): the move slid along the view until it lies in the plane, so the point
    // under the cursor stays under it. Seen edge-on (within 5 degrees) the move less its part
    // along the normal.
    public static Vector3 PlaneProjection(in View3DTransformView view, Vector3 center, Vector3 normal, Vector3 input)
    {
        if (input == Vector3.Zero) return Vector3.Zero;
        normal = Vector3.Normalize(normal);
        var toEye = view.ViewVector(center);
        var facing = Vector3.Dot(toEye, normal);
        var along = Vector3.Dot(input, normal);
        if (MathF.Abs(facing) < MathF.Sin(AxisFallbackDegrees * MathF.PI / 180f)) return input - normal * along;
        return input - toEye * (along / facing);
    }

    // The closest point of line a to line b, as a's parameter.
    public static bool RayRay(Vector3 originA, Vector3 directionA, Vector3 originB, Vector3 directionB, out float lambdaA)
    {
        var w = originA - originB;
        var a = Vector3.Dot(directionA, directionA);
        var b = Vector3.Dot(directionA, directionB);
        var c = Vector3.Dot(directionB, directionB);
        var d = Vector3.Dot(directionA, w);
        var e = Vector3.Dot(directionB, w);
        var denom = a * c - b * b;
        lambdaA = 0;
        if (MathF.Abs(denom) < 1e-20f) return false;
        lambdaA = (b * e - c * d) / denom;
        return true;
    }

    // To the nearest multiple of step.
    public static float Snap(float value, float step) => step > 0 ? MathF.Floor(value / step + 0.5f) * step : value;

    // A move snapped on an absolute grid anchored at a point (Blender's Absolute Increment Snap):
    // where anchor + move lands on the grid, less the anchor: T' = snap(anchor + T) - anchor.
    public static float SnapAbsolute(float move, float anchor, float step) =>
        step > 0 ? (float)(Math.Floor((anchor + (double)move) / step + 0.5) * step - anchor) : move;

    // Whether a cursor position has a direction from center (it isn't on it).
    public static bool HasAngle(Vector2 center, Vector2 point) => (point - center).LengthSquared() >= 1e-12f;

    // The angle a cursor turned around center between two positions (view pixels, y down):
    // counter-clockwise on screen is negative, within a half turn either way, and exactly 0 for
    // the same position. From the cross and dot products (atan2): the arc cosine of a dot product
    // of unit vectors is off by up to 0.04 degrees in floats (a dot of 0.99999994 for one vector
    // with itself), which a transform evaluated every frame added up while the cursor was held.
    public static float AngleDelta(Vector2 center, Vector2 previous, Vector2 current)
    {
        if (!HasAngle(center, previous) || !HasAngle(center, current)) return 0f;
        var a = previous - center;
        var b = current - center;
        // y up (the screen's y is down): counter-clockwise is a positive cross, the negative turn.
        var cross = a.Y * b.X - a.X * b.Y;
        var dot = a.X * b.X + a.Y * b.Y;
        return -MathF.Atan2(cross, dot);
    }

    // The angle that differs from `angle` by whole turns and is nearest `near`.
    public static float Unwind(float angle, float near) => angle + MathF.Round((near - angle) / MathF.Tau) * MathF.Tau;

    // Scale's ratio: the cursor's distance to center over where it started, negative once it has
    // crossed over the centre.
    public static float SpringRatio(Vector2 center, Vector2 start, Vector2 mouse)
    {
        var factor = Vector2.Distance(center, start);
        if (factor == 0) factor = 1f;
        var ratio = Vector2.Distance(center, mouse) / factor;
        return Vector2.Dot(center - mouse, center - start) < 0 ? -ratio : ratio;
    }
}

// Rotate's angle from the cursor (radians, Blender's sign: counter-clockwise on screen negative):
// the turn around the pivot on screen from where the cursor was when it began, wound past half
// turns (the whole turns nearest the last frame's). It is a function of where the cursor is, not
// a sum of every frame's turn, so a held cursor holds the angle exactly. When the pivot moves on
// screen (the wheel zooms during the transform) it measures on from where the cursor was then, so
// the zoom itself turns nothing. A cursor on the pivot has no direction: the angle holds, and a
// start there begins from the first direction it has.
public sealed class View3DTransformAngle
{
    private Vector2 _from;          // where the turn is measured from
    private float _fromAngle;       // the angle there
    private Vector2 _previous;      // the cursor last frame
    private Vector2 _center;        // the pivot on screen it is measured around
    private bool _centered;

    public float Angle { get; private set; }

    public void Begin(Vector2 cursor)
    {
        _from = _previous = cursor;
        _fromAngle = 0f;
        _centered = false;
        Angle = 0f;
    }

    public float Update(Vector2 center, Vector2 cursor)
    {
        if (!_centered || center != _center)
        {
            _centered = true;
            _center = center;
            _from = _previous;
            _fromAngle = Angle;
        }
        if (!View3DTransformMath.HasAngle(center, _from))
        {
            _from = cursor;
            _fromAngle = Angle;
        }
        else if (View3DTransformMath.HasAngle(center, cursor))
            Angle = _fromAngle + View3DTransformMath.Unwind(View3DTransformMath.AngleDelta(center, _from, cursor), Angle - _fromAngle);
        _previous = cursor;
        return Angle;
    }
}

// A typed value: digits and '.', '-' flips the sign, Backspace takes the last character back
// (with nothing left, the mouse's value again). Text that isn't a number keeps the last value.
public sealed class View3DNumInput
{
    public enum Key { Digit, Period, Minus, Backspace }

    private string _text = "";
    private bool _negate;

    public bool HasInput { get; private set; }
    public bool IsValid { get; private set; } = true;
    public float Value { get; private set; }
    public string Unit { get; set; } = "";

    public void Reset()
    {
        _text = "";
        _negate = false;
        HasInput = false;
        IsValid = true;
        Value = 0;
    }

    // A value set directly (scripts): as typing it.
    public void SetValue(float value)
    {
        _text = Format(MathF.Abs(value), 6);
        _negate = value < 0;
        HasInput = true;
        Parse();
    }

    // Characters as typed (tests): digits, '.', '-', '\b'.
    public void Type(string text)
    {
        foreach (var c in text)
        {
            switch (c)
            {
                case >= '0' and <= '9': Handle(Key.Digit, c); break;
                case '.': Handle(Key.Period); break;
                case '-': Handle(Key.Minus); break;
                case '\b': Handle(Key.Backspace); break;
            }
        }
    }

    // false: not a typed value's key.
    public bool Handle(Key key, char digit = '\0')
    {
        switch (key)
        {
            case Key.Digit:
                if (digit is < '0' or > '9') return false;
                _text += digit;
                break;
            case Key.Period:
                _text += '.';
                break;
            case Key.Minus:
                _negate = !_negate;
                break;
            case Key.Backspace:
                if (!HasInput) return true;
                if (_text.Length > 0) _text = _text[..^1];
                else _negate = false;
                if (_text.Length == 0 && !_negate)
                {
                    Reset();
                    return true;
                }
                break;
            default:
                return false;
        }
        HasInput = true;
        Parse();
        return true;
    }

    private void Parse()
    {
        if (_text.Length == 0)
        {
            Value = 0;
            IsValid = true;
            return;
        }
        if (float.TryParse(_text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && float.IsFinite(value))
        {
            Value = _negate ? -value : value;
            IsValid = true;
        }
        else
            IsValid = false;
    }

    // "[text|] = value" (the bar: where typing goes).
    public string Text()
    {
        var value = IsValid ? Format(Value, 5) + Unit : "Invalid";
        return $"[{(_negate ? "-" : "")}{_text}|] = {value}";
    }

    public static string Format(float value, int decimals)
    {
        var text = Math.Round((double)value, decimals).ToString("F" + decimals, CultureInfo.InvariantCulture);
        if (text.Contains('.')) text = text.TrimEnd('0').TrimEnd('.');
        return text is "-0" ? "0" : text;
    }
}

// The modal transform (one per View3D: View3D.Transform).
public sealed class View3DTransform
{
    public const float RotateSnapDegrees = 5f;
    public const float ResizeSnap = 0.1f;

    private readonly View3D _view;
    private IView3DTransformTarget? _target;
    private readonly List<Vector3> _points = [];
    private readonly View3DNumInput _num = new();

    private Vector2 _start;                 // the cursor where the transform began (view pixels)
    private Vector2 _mouse;
    private readonly View3DTransformAngle _angle = new();
    private readonly View3DTransformLock _lock = new();     // the locked axis and its orientation
    private View3DFrame? _frame;            // the target's frame as the transform began
    private View3DFrame? _normalFrame;      // the target's normal frame as the transform began

    public View3DTransform(View3D view) => _view = view;

    public bool IsActive => _target != null;
    public View3DTransformMode Mode { get; private set; }
    public Vector3 PivotPoint { get; private set; }
    public View3DTransformDelta Delta { get; private set; }
    public string HeaderText { get; private set; } = "";
    // What the last transform did, for scripts and `meshxform info`.
    public string LastText { get; private set; } = "none";
    public int ConstraintAxis => _lock.Axis;
    // The local frame is in force (Local on, and the target gave one as it began).
    public bool IsLocal => _lock.IsLocal;
    // The orientation the axes are in now (the setting after its fallbacks, or the other one
    // after a double press).
    public View3DOrientation InForce => _lock.InForce;
    // A plane is locked (Shift+X: X locked out).
    public bool IsPlane => _lock.Plane;
    // The target's frame as the transform began (null: none).
    public View3DFrame? StartFrame => _frame;
    // The frame the orientation in force has, as the transform began (Local or Normal; null:
    // Global), for the triad.
    public View3DFrame? InForceFrame => _lock.InForce switch
    {
        View3DOrientation.Local => _frame,
        View3DOrientation.Normal => _normalFrame,
        _ => null,
    };
    // The axis i of the orientation in force (scripts, tests).
    public Vector3 AxisVector(int i) => _lock.Vector(i);
    // The locked axis as it is now (world space; nothing locked: null).
    public Vector3? ConstraintVector => _lock.Axis >= 0 ? _lock.Vector(_lock.Axis) : null;
    public bool HasNumericInput => _num.HasInput;
    // Proportional editing in force (on, and the target has it).
    public bool IsProportional => _target is { HasProportional: true } && Editor3DViewSettings.Proportional;

    public static float Component(Vector3 v, int i) => i switch { 0 => v.X, 1 => v.Y, _ => v.Z };

    // ---- starting and ending ----

    // Begins on the target's points (false: nothing to move).
    public bool Begin(IView3DTransformTarget target, View3DTransformMode mode)
    {
        if (_target != null || !target.CanTransform(mode)) return false;
        _points.Clear();
        target.CollectTransformPoints(_points);
        if (_points.Count == 0) return false;
        _target = target;
        var sum = Vector3.Zero;
        foreach (var p in _points) sum += p;
        PivotPoint = sum / _points.Count;
        _start = _mouse = _view.MouseViewPixels;
        _frame = target.LocalFrame;
        _normalFrame = target.HasNormalFrames ? target.NormalFrame : null;
        _lock.Begin(_frame?.Rotation, Editor3DViewSettings.Orientation, _normalFrame?.Rotation, target.HasNormalFrames, _view.GlobalAxes);
        SetMode(mode);
        Delta = View3DTransformDelta.None(PivotPoint);
        Evaluate();
        return true;
    }

    public void Confirm()
    {
        if (_target is not { } target) return;
        _target = null;
        LastText = $"{ModeName(Mode)} confirmed: {HeaderText}";
        target.CommitTransform(Delta);
        HeaderText = "";
    }

    public void Cancel()
    {
        if (_target is not { } target) return;
        _target = null;
        LastText = $"{ModeName(Mode)} cancelled";
        target.CancelTransform();
        HeaderText = "";
    }

    public static string ModeName(View3DTransformMode mode) => mode switch
    {
        View3DTransformMode.Translate => "move",
        View3DTransformMode.Rotate => "rotate",
        _ => "scale",
    };

    // Scripted (meshxform): the modal's own path, the value typed, then confirmed. axis -1: free;
    // plane: the plane across it (Shift+axis); other: the axis key pressed twice.
    public bool Run(IView3DTransformTarget target, View3DTransformMode mode, int axis, float value, bool plane = false, bool other = false)
    {
        if (!Begin(target, mode)) return false;
        _lock.Set(axis, plane, other);
        _num.SetValue(value);
        Evaluate();
        Confirm();
        return true;
    }

    private void SetMode(View3DTransformMode mode)
    {
        Mode = mode;
        _angle.Begin(_start);
        _num.Reset();
        _num.Unit = mode == View3DTransformMode.Translate ? " m" : "";
    }

    // ---- the frame ----

    // Input and the preview (View3D.UpdateInput calls it while a transform runs).
    public void Update()
    {
        if (_target == null) return;
        _mouse = _view.MouseViewPixels;
        if (HandleInput() || _target == null) return;
        Evaluate();
    }

    private static readonly InputCode[] MouseButtons = [InputCode.MouseLeft, InputCode.MouseRight, InputCode.MouseMiddle, InputCode.MouseButton4, InputCode.MouseButton5];

    // Every key and button pressed this frame is the transform's (consumed: no command, click or
    // drag sees it): typed values' keys first, then the modal actions. true: the transform ended.
    private bool HandleInput()
    {
        foreach (var button in MouseButtons)
        {
            if (!Input.WasButtonPressed(button, InputScope.All)) continue;
            Input.ConsumeButton(button);
            if (HandleModal(button)) return true;
        }
        for (var code = InputCode.KeyA; code <= InputCode.KeyNumpadDivide; code++)
        {
            if (IsModifier(code)) continue;
            var key = NumericKey(code, out var digit);
            var pressed = Input.WasButtonPressed(code, InputScope.All);
            var repeat = !pressed && key >= 0 && Input.WasButtonPressed(code, true, InputScope.All);
            if (!pressed && !repeat) continue;
            Input.ConsumeButton(code);
            if (key >= 0)
            {
                _num.Handle(key, digit);
                continue;
            }
            if (HandleModal(code)) return true;
        }
        return false;
    }

    private static bool IsModifier(InputCode code) => code is InputCode.KeyLeftShift or InputCode.KeyRightShift or
        InputCode.KeyLeftCtrl or InputCode.KeyRightCtrl or InputCode.KeyLeftAlt or InputCode.KeyRightAlt or
        InputCode.KeyLeftSuper or InputCode.KeyRightSuper;

    private static View3DNumInput.Key NumericKey(InputCode code, out char digit)
    {
        digit = '\0';
        switch (code)
        {
            case >= InputCode.Key0 and <= InputCode.Key9:
                digit = (char)('0' + (code - InputCode.Key0));
                return View3DNumInput.Key.Digit;
            case >= InputCode.KeyNumpad0 and <= InputCode.KeyNumpad9:
                digit = (char)('0' + (code - InputCode.KeyNumpad0));
                return View3DNumInput.Key.Digit;
            case InputCode.KeyPeriod or InputCode.KeyNumpadPeriod:
                return View3DNumInput.Key.Period;
            case InputCode.KeyMinus or InputCode.KeyNumpadMinus:
                return View3DNumInput.Key.Minus;
            case InputCode.KeyBackspace:
                return View3DNumInput.Key.Backspace;
            default:
                return (View3DNumInput.Key)(-1);
        }
    }

    // A key or button through the modal actions. true: the transform ended.
    private bool HandleModal(InputCode code)
    {
        if (View3DControls.ModalMatches(View3DAction.TransformCancel, code))
        {
            Cancel();
            return true;
        }
        if (View3DControls.ModalMatches(View3DAction.TransformConfirm, code))
        {
            Evaluate();
            Confirm();
            return true;
        }
        for (var i = 0; i < 3; i++)
        {
            if (!View3DControls.ModalMatches(View3DAction.TransformAxisX + i, code)) continue;
            // Shift: the plane across it (Blender's).
            _lock.Press(i, Input.IsButtonDownRaw(InputCode.KeyLeftShift) || Input.IsButtonDownRaw(InputCode.KeyRightShift));
            return false;
        }
        // L: the next orientation (the setting; the lock in force turns with it, Evaluate).
        if (View3DControls.ModalMatches(View3DAction.ToggleOrientation, code))
        {
            _view.ToggleOrientation();
            return false;
        }
        // W: proportional editing on / off; [ / ], Page Down / Page Up: its size.
        if (View3DControls.ModalMatches(View3DAction.ToggleProportional, code))
        {
            _view.ToggleProportional();
            return false;
        }
        if (View3DControls.ModalMatches(View3DAction.BrushLarger, code) || code == InputCode.KeyPageUp)
        {
            ResizeProportional(ProportionalStep);
            return false;
        }
        if (View3DControls.ModalMatches(View3DAction.BrushSmaller, code) || code == InputCode.KeyPageDown)
        {
            ResizeProportional(1f / ProportionalStep);
            return false;
        }
        var mode = View3DControls.ModalMatches(View3DAction.Grab, code) ? View3DTransformMode.Translate :
            View3DControls.ModalMatches(View3DAction.Rotate, code) ? View3DTransformMode.Rotate :
            View3DControls.ModalMatches(View3DAction.Scale, code) ? View3DTransformMode.Resize : Mode;
        if (mode != Mode && _target!.CanTransform(mode)) SetMode(mode);
        return false;
    }

    // ---- values ----

    private static bool SnapHeld => View3DControls.IsHeld(View3DAction.TransformSnap);

    // Snapping this frame: Ctrl held, or (a target that snaps by default) not held.
    private bool Snapping => _target is { } target && (target.Snap.ByDefault ? !SnapHeld : SnapHeld);

    // The value from the mouse (or typed), the delta, the preview and the header.
    private void Evaluate()
    {
        if (_target == null) return;
        _lock.Wanted = Editor3DViewSettings.Orientation;
        var axisLocked = _lock.Axis;
        var plane = _lock.Plane;
        var view = _view.TransformView;
        var pivot = PivotPoint;
        view.Project(pivot, out var center2d);
        var snap = Snapping;
        var targetSnap = _target.Snap;
        var anchor = _target.SnapAnchor;
        var delta = View3DTransformDelta.None(pivot);
        switch (Mode)
        {
            case View3DTransformMode.Translate:
            {
                var free = view.AtDepth(_mouse, pivot) - view.AtDepth(_start, pivot);
                var ownSnap = _target.SnapsMove;
                var step = snap && !ownSnap ? targetSnap.MoveStep > 0 ? targetSnap.MoveStep : GridStep(view, pivot) : 0f;
                float SnapAlong(float value, Vector3 along) => anchor is { } a
                    ? View3DTransformMath.SnapAbsolute(value, Vector3.Dot(a, along), step)
                    : View3DTransformMath.Snap(value, step);
                Span<float> values = stackalloc float[3];
                string? snapLabel = null;
                if (ownSnap && _target.SnapMove(view, _start, _mouse, snap && !_num.HasInput && axisLocked < 0, out snapLabel) is { } snapped)
                {
                    for (var i = 0; i < 3; i++) values[i] = Vector3.Dot(snapped, _lock.GlobalVector(i));
                    delta = delta with { Translation = snapped };
                    HeaderText = TranslateHeader(values, snapped.Length(), 0f) + (snapLabel != null ? "   " + snapLabel : "");
                    break;
                }
                // Typed: along the locked axis (a plane's first, else X) of the orientation in
                // force; locked: the axis's point under the cursor; a plane: the cursor's move
                // slid into it, on its two axes; free: the cursor's move, on Global's axes.
                if (_num.HasInput)
                    values[_lock.FirstFree] = _num.Value;
                else if (axisLocked >= 0 && plane)
                {
                    var onPlane = View3DTransformMath.PlaneProjection(view, pivot, _lock.Vector(axisLocked), free);
                    for (var i = 0; i < 3; i++)
                        if (i != axisLocked) values[i] = SnapAlong(Vector3.Dot(onPlane, _lock.Vector(i)), _lock.Vector(i));
                }
                else if (axisLocked >= 0)
                {
                    var axis = _lock.Vector(axisLocked);
                    values[axisLocked] = SnapAlong(Vector3.Dot(View3DTransformMath.AxisProjection(view, pivot, axis, free), axis), axis);
                }
                else
                    for (var i = 0; i < 3; i++) values[i] = SnapAlong(Vector3.Dot(free, _lock.GlobalVector(i)), _lock.GlobalVector(i));
                var t = Vector3.Zero;
                if (_num.HasInput) t = _lock.TypedMove(_num.Value);
                else if (axisLocked >= 0 && plane) { for (var i = 0; i < 3; i++) if (i != axisLocked) t += _lock.Vector(i) * values[i]; }
                else if (axisLocked >= 0) t = _lock.Vector(axisLocked) * values[axisLocked];
                else for (var i = 0; i < 3; i++) t += _lock.GlobalVector(i) * values[i];
                delta = delta with { Translation = t };
                HeaderText = TranslateHeader(values, t.Length(), step) + (snapLabel != null ? "   " + snapLabel : "");
                break;
            }
            case View3DTransformMode.Rotate:
            {
                // The turn from where the cursor started (wound past half turns): held, it holds.
                var turned = _angle.Update(center2d, _mouse);
                var axis = axisLocked >= 0 ? _lock.Vector(axisLocked) : -view.ToEye;
                float degrees;
                if (_num.HasInput)
                    degrees = _num.Value;
                else
                {
                    // An axis toward the viewer turns the other way round, so the points follow
                    // the cursor.
                    var angle = Vector3.Dot(axis, view.ViewVector(pivot)) > 0 ? -turned : turned;
                    degrees = angle * 180f / MathF.PI;
                    if (snap) degrees = View3DTransformMath.Snap(degrees, targetSnap.RotateDegrees > 0 ? targetSnap.RotateDegrees : RotateSnapDegrees);
                }
                delta = delta with { Rotation = axisLocked >= 0 ? _lock.Turn(degrees) : Quaternion.CreateFromAxisAngle(axis, degrees * MathF.PI / 180f) };
                HeaderText = $"Rotation: {(_num.HasInput ? _num.Text() : F(degrees, 2))}{ConstraintText()}";
                break;
            }
            default:
            {
                var ratio = View3DTransformMath.SpringRatio(center2d, _start, _mouse);
                if (snap) ratio = View3DTransformMath.Snap(ratio, targetSnap.ScaleStep > 0 ? targetSnap.ScaleStep : ResizeSnap);
                if (_num.HasInput) ratio = _num.Value;
                delta = delta with { Scale = _lock.Stretch(ratio), ScaleFrame = axisLocked >= 0 ? _lock.ScaleFrame : null };
                HeaderText = $"Scale: {(_num.HasInput ? _num.Text() : F(ratio, 4))}{ConstraintText()}";
                break;
            }
        }
        HeaderText += _lock.Note;
        if (IsProportional)
        {
            delta = delta with { ProportionalSize = Editor3DViewSettings.ProportionalSize };
            HeaderText += "   Proportional " + Metres(Editor3DViewSettings.ProportionalSize);
        }
        Delta = delta;
        _target.PreviewTransform(delta);
    }

    // Proportional editing's size a step larger or smaller (Blender's 1.1 a notch).
    public const float ProportionalStep = 1.1f;

    // The size times factor (proportional editing in force; else nothing), the preview again.
    public void ResizeProportional(float factor)
    {
        if (!IsProportional || !float.IsFinite(factor) || factor <= 0f) return;
        Editor3DViewSettings.ProportionalSize *= factor;
        Evaluate();
    }

    // The preview again (a setting it reads changed: proportional editing on or off).
    public void Refresh() => Evaluate();

    // Grab's snap step: the finest grid level the view shows (at least half faded in) at the
    // pivot's depth (View3DGrid's levels: Spacing x Subdivision^k).
    private float GridStep(in View3DTransformView view, Vector3 pivot)
    {
        var style = _view.Options.Grid;
        view.Project(pivot, out var p);
        var pixel = Vector3.Distance(view.AtDepth(p + new Vector2(1f, 0f), pivot), view.AtDepth(p, pivot));
        if (pixel <= 0) return style.Spacing;
        var shown = (style.LevelStartPixels + MathF.Max(style.LevelWholePixels, style.LevelStartPixels + 1f)) * 0.5f;
        var sub = MathF.Max(style.Subdivision, 2f);
        var level = MathF.Ceiling(MathF.Log(shown * pixel / style.Spacing) / MathF.Log(sub));
        level = MathF.Max(level, style.FinestLevel);
        return style.Spacing * MathF.Pow(sub, level);
    }

    // ---- header ----

    private string ConstraintText() => _lock.Text;

    private static string F(float value, int decimals) => value.ToString("F" + decimals, CultureInfo.InvariantCulture);
    private static string Metres(float value) => View3DNumInput.Format(value, 4) + " m";

    private string TranslateHeader(ReadOnlySpan<float> values, float distance, float snapStep)
    {
        var text = new StringBuilder();
        var typedAt = _num.HasInput ? _lock.FirstFree : -1;
        Span<string> parts = ["", "", ""];
        for (var i = 0; i < 3; i++) parts[i] = i == typedAt ? _num.Text() : Metres(values[i]);
        if (_lock.Axis >= 0 && !_lock.Plane)
            text.Append($"D: {parts[_lock.Axis]} ({Metres(distance)}){ConstraintText()}");
        else if (_lock.Axis >= 0)
        {
            var a = _lock.Axis == 0 ? 1 : 0;
            var b = _lock.Axis == 2 ? 1 : 2;
            text.Append($"D{"xyz"[a]}: {parts[a]}   D{"xyz"[b]}: {parts[b]} ({Metres(distance)}){ConstraintText()}");
        }
        else
        {
            text.Append($"Dx: {parts[0]}   Dy: {parts[1]}   Dz: {parts[2]} ({Metres(distance)})");
            // A typed value with nothing locked runs along X of the orientation in force.
            if (_num.HasInput) text.Append(View3DTransformLock.Suffix(_lock.Chosen));
        }
        if (snapStep > 0) text.Append("   snap ").Append(Metres(snapStep));
        return text.ToString();
    }

    // ---- drawing ----

    // Blender's theme: axis_x #FF3352, axis_y #8BDC00, axis_z #2890FF; a locked axis's line is the
    // axis colour blended halfway into 220 grey and darkened by 10 (make_axis_color, DRAWLIGHT).
    public static readonly Color[] ThemeAxisColors = [Color.FromRgb(0xFF3352), Color.FromRgb(0x8BDC00), Color.FromRgb(0x2890FF)];
    private static readonly Color ThemeLight = Color.FromRgb(0xDCDCDC);
    private const float ConstraintLinePixels = 2f;

    public static Color ConstraintColor(int axis)
    {
        var a = ThemeAxisColors[axis];
        var b = ThemeLight;
        const float shade = 10f / 255f;
        return new Color(MathF.Max((a.R + b.R) * 0.5f - shade, 0f), MathF.Max((a.G + b.G) * 0.5f - shade, 0f), MathF.Max((a.B + b.B) * 0.5f - shade, 0f), 1f);
    }

    private LineMesh3D? _lines;
    private readonly LineInstance3D[] _lineScratch = new LineInstance3D[2];

    // The locked axis through the pivot (a plane: its two axes), then for Rotate and Scale the
    // cursor's helper line.
    public void Draw()
    {
        if (_target == null) return;
        if (_lock.Axis >= 0)
        {
            var reach = MathF.Max(_view.Camera.FarClip, 1f) * 2f;
            for (var k = 0; k < 2; k++)
            {
                // One axis: drawn twice (the mesh has two lines).
                var i = !_lock.Plane ? _lock.Axis : k == 0 ? (_lock.Axis == 0 ? 1 : 0) : (_lock.Axis == 2 ? 1 : 2);
                var axis = _lock.Vector(i);
                _lineScratch[k] = new LineInstance3D(PivotPoint - axis * reach, PivotPoint + axis * reach, ConstraintColor(i));
            }
            _lines ??= LineMesh3D.Create("View3DTransform constraint", _lineScratch);
            if (_lines != null && _lines.CanUpdate) _lines.Update(0, _lineScratch);
            if (_lines != null) _view.DrawLines(_lines, ConstraintLinePixels * View3D.PixelSize, seeThrough: true, behindFade: 0f);
        }
        if (Mode != View3DTransformMode.Translate && _view.TransformView.Project(PivotPoint, out var center))
            _view.DrawHelpLine(center, _mouse, Mode == View3DTransformMode.Rotate ? View3DHelpLine.Angle : View3DHelpLine.Spring);
        if (IsProportional) DrawProportional();
    }

    private static readonly Color ProportionalColor = new(1f, 1f, 1f, 0.8f);
    private static readonly Color ProportionalShadow = new(0f, 0f, 0f, 0.5f);

    // Proportional editing's size: a dashed circle round the pivot as the delta takes it (it
    // follows the selection, Blender's), its radius the size at that depth, with a shadow.
    private void DrawProportional()
    {
        var view = _view.TransformView;
        var at = Delta.Apply(PivotPoint);
        if (!view.Project(at, out var center)) return;
        var metresPerPixel = Vector3.Distance(view.AtDepth(center + new Vector2(1f, 0f), at), view.AtDepth(center, at));
        if (!(metresPerPixel > 0f) || !float.IsFinite(metresPerPixel)) return;
        var radius = Editor3DViewSettings.ProportionalSize / metresPerPixel;
        if (radius < 2f || radius > 20000f) return;
        var pixel = MathF.Max(1f, View3D.PixelSize);
        const int Segments = 96;
        for (var pass = 0; pass < 2; pass++)
        {
            var r = radius + (pass == 0 ? pixel : 0f);
            var previous = center + new Vector2(r, 0f);
            for (var i = 1; i <= Segments; i++)
            {
                var angle = i * MathF.Tau / Segments;
                var next = center + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * r;
                // Dashed: every other segment.
                if ((i & 1) == 0)
                    _view.DrawPixelLine(previous, next, pass == 0 ? 3f * pixel : pixel, pass == 0 ? ProportionalShadow : ProportionalColor);
                previous = next;
            }
        }
    }

    // The cursor: Grab's four-way arrows; the others hide it (their arrows are drawn).
    public void SetCursor()
    {
        if (_target == null) return;
        EditorCursor.SetSystem(Mode == View3DTransformMode.Translate ? SystemCursor.Move : SystemCursor.None);
    }

    public void Dispose()
    {
        if (_lines != null) MeshPreviewRenderer.Retire(_lines);
        _lines = null;
    }
}

public enum View3DHelpLine { Spring, Angle }

public sealed partial class View3D
{
    private View3DTransform? _transform;

    // The view's modal transform (Grab / Rotate / Scale).
    public View3DTransform Transform => _transform ??= new View3DTransform(this);
    public bool IsTransforming => _transform?.IsActive ?? false;
    // What G / R / S move (null: the view has no transform; its commands are left out).
    public IView3DTransformTarget? TransformTarget { get; set; }
    // Text the toolbar shows in place of its items (a running transform's comes first).
    public string? HeaderText { get; set; }

    public View3DTransformView TransformView => new(ViewProjection, TargetPixels, Eye, Direction, Orbit.Perspective);

    // G / R / S: a transform of TransformTarget from where the cursor is (over the view).
    public bool BeginTransform(View3DTransformMode mode)
    {
        if (TransformTarget == null || IsTransforming || IsModal || !IsOverScene) return false;
        if (Transform.Begin(TransformTarget, mode)) return true;
        Log.Info(TransformTarget.CanTransform(mode) ? $"{View3DTransform.ModeName(mode)}: nothing selected" : $"{View3DTransform.ModeName(mode)}: not here");
        return false;
    }

    private IEnumerable<Command> TransformCommands()
    {
        if (TransformTarget == null) yield break;
        yield return Command("Move", View3DAction.Grab, () => BeginTransform(View3DTransformMode.Translate));
        yield return Command("Rotate", View3DAction.Rotate, () => BeginTransform(View3DTransformMode.Rotate));
        yield return Command("Scale", View3DAction.Scale, () => BeginTransform(View3DTransformMode.Resize));
        yield return Command("Cycle Transform Orientation", View3DAction.ToggleOrientation, () => ToggleOrientation());
        yield return Command("Toggle Proportional Editing", View3DAction.ToggleProportional, () => ToggleProportional());
    }

    // ---- proportional editing ----

    // The editor's mode has proportional editing (W and the Proportional button act).
    public bool HasProportional => TransformTarget is { HasProportional: true };

    // W, the Proportional button, `view3d proportional toggle`: on / off (saved with the editor's
    // settings); during a transform the preview follows at once. Where the mode has none it does
    // nothing (false), the setting kept.
    public bool ToggleProportional() => SetProportional(!Editor3DViewSettings.Proportional);

    public bool SetProportional(bool on)
    {
        if (!HasProportional)
        {
            Log.Info("proportional editing: not here (the mesh editor's 1 / 2 / 3)");
            return false;
        }
        Editor3DViewSettings.Proportional = on;
        Log.Info($"proportional editing: {(on ? "on" : "off")}, size {Editor3DViewSettings.ProportionalSize.ToString("0.####", CultureInfo.InvariantCulture)} m");
        if (IsTransforming) Transform.Refresh();
        return true;
    }

    // ---- orientation (Global / Local / Normal) ----

    // The editor's mode gives its selection a frame of its own (Local is the selection's here).
    public bool HasLocalFrames => TransformTarget is { HasLocalFrames: true };
    // The editor's mode has normal frames (Normal is the selection's normal here).
    public bool HasNormalFrames => TransformTarget is { HasNormalFrames: true };

    // The world's axes in the editor's own space (Global): nested in a turned placement, the
    // placement's turn undone; null: the engine's axes (a root, or an unturned placement).
    public Quaternion? GlobalAxes
    {
        get
        {
            if (!InContext || !Matrix4x4.Decompose(ContextFrame, out _, out var rotation, out _)) return null;
            rotation = Quaternion.Normalize(rotation);
            return MathF.Abs(rotation.W) > 1f - 1e-7f ? null : Quaternion.Inverse(rotation);
        }
    }

    // L, the orientation button, `view3d orientation cycle|toggle`: the next orientation, Global ->
    // Local -> Normal -> Global (saved with the editor's settings); during a transform the lock in
    // force turns with it. A mode without the one chosen falls back (Normal to Local, Local to
    // Global) and says so; the setting is kept.
    public bool ToggleOrientation() => SetOrientation(Next(Editor3DViewSettings.Orientation));

    public static View3DOrientation Next(View3DOrientation orientation) => orientation switch
    {
        View3DOrientation.Global => View3DOrientation.Local,
        View3DOrientation.Local => View3DOrientation.Normal,
        _ => View3DOrientation.Global,
    };

    public bool SetOrientation(View3DOrientation orientation)
    {
        Editor3DViewSettings.Orientation = orientation;
        Log.Info($"transform axes: {OrientationName(orientation)}{FallbackText(orientation)}");
        return true;
    }

    // What an orientation is in the editor's mode (whatever is selected): Normal where it has
    // normal frames, else Local where it has local frames, else Global.
    public View3DOrientation OrientationHere(View3DOrientation orientation) => orientation switch
    {
        View3DOrientation.Normal when HasNormalFrames => View3DOrientation.Normal,
        View3DOrientation.Normal or View3DOrientation.Local => HasLocalFrames ? View3DOrientation.Local : View3DOrientation.Global,
        _ => View3DOrientation.Global,
    };

    // " (not here: local axes)" where the mode falls back; nothing where it has it.
    public string FallbackText(View3DOrientation orientation)
    {
        var here = OrientationHere(orientation);
        return here == orientation ? "" : $" (not here: {OrientationName(here)} axes)";
    }

    public static string OrientationName(View3DOrientation orientation) => orientation switch
    {
        View3DOrientation.Local => "local",
        View3DOrientation.Normal => "normal",
        _ => "global",
    };

    public static bool TryParseOrientation(string text, out View3DOrientation orientation)
    {
        switch (text.ToLowerInvariant())
        {
            case "global": orientation = View3DOrientation.Global; return true;
            case "local": orientation = View3DOrientation.Local; return true;
            case "normal": orientation = View3DOrientation.Normal; return true;
        }
        orientation = View3DOrientation.Global;
        return false;
    }

    // The selection's frame for `view3d info|orientation`: ", local frame at (x,y,z) X (..) Y (..)
    // Z (..)" (world space, unit), or nothing.
    public string LocalAxesText()
    {
        static string V(Vector3 v) => FormattableString.Invariant($"({v.X:0.####},{v.Y:0.####},{v.Z:0.####})");
        var here = OrientationHere(Editor3DViewSettings.Orientation);
        View3DFrame? shown = here switch
        {
            View3DOrientation.Normal => TransformTarget!.NormalFrame,
            View3DOrientation.Local => TransformTarget!.LocalFrame,
            _ => null,
        };
        if (here == View3DOrientation.Normal && shown == null) return ", normal frame none (the normals cancel or nothing selected: global axes)";
        if (shown is not { } frame) return "";
        var text = new StringBuilder($", {OrientationName(here)} frame at {V(frame.Origin)}");
        for (var i = 0; i < 3; i++)
            text.Append($" {"XYZ"[i]} {V(Vector3.Normalize(Vector3.Transform(View3DTransformMath.LocalAxis(i), frame.Rotation)))}");
        return text.ToString();
    }

    // The triad's arms (view pixels, times PixelSize) and width; drawn after the bones' and the
    // sockets' overlays (MeshBoneOverlay, MeshSocketOverlay orders), which a bone's Y runs along.
    public const float LocalAxesPixels = 48f;
    private const float LocalAxesLinePixels = 2f;
    private const ushort LocalAxesOrder = 12;
    private LineMesh3D? _localAxes;
    private readonly LineInstance3D[] _localAxesScratch = new LineInstance3D[3];

    // The frame the triad shows: during a transform the one in force as it began (Local or
    // Normal), else the selection's now for the setting here; null: none (Global, or nothing with
    // a frame).
    public View3DFrame? LocalAxesFrame()
    {
        if (IsTransforming) return Transform.InForceFrame;
        return OrientationHere(Editor3DViewSettings.Orientation) switch
        {
            View3DOrientation.Normal => TransformTarget!.NormalFrame,
            View3DOrientation.Local => TransformTarget!.LocalFrame,
            _ => null,
        };
    }

    // While Local or Normal is on: the frame's X / Y / Z from its origin in the theme's axis
    // colours, a fixed size on screen, over everything.
    private void DrawLocalAxes()
    {
        if (LocalAxesFrame() is not { } frame) return;
        var view = TransformView;
        if (!view.Project(frame.Origin, out var p)) return;
        var metresPerPixel = Vector3.Distance(view.AtDepth(p + new Vector2(1f, 0f), frame.Origin), view.AtDepth(p, frame.Origin));
        if (!(metresPerPixel > 0f) || !float.IsFinite(metresPerPixel)) return;
        var length = LocalAxesPixels * PixelSize * metresPerPixel;
        for (var i = 0; i < 3; i++)
        {
            var axis = Vector3.Normalize(Vector3.Transform(View3DTransformMath.LocalAxis(i), frame.Rotation));
            _localAxesScratch[i] = new LineInstance3D(frame.Origin, frame.Origin + axis * length, View3DTransform.ThemeAxisColors[i]);
        }
        _localAxes ??= LineMesh3D.Create("View3D local axes", _localAxesScratch);
        if (_localAxes != null && _localAxes.CanUpdate) _localAxes.Update(0, _localAxesScratch);
        if (_localAxes != null) DrawLines(_localAxes, LocalAxesLinePixels * PixelSize, seeThrough: true, order: LocalAxesOrder, behindFade: 0f);
    }

    // While a transform runs: its input, and the wheel still zooms.
    private void UpdateTransformInput()
    {
        Transform.Update();
        Transform.SetCursor();
        var wheel = View3DControls.Axis(View3DAction.Zoom);
        if (!IsOverScene || wheel is > -0.5f and < 0.5f || !IsTransforming) return;
        // Proportional editing: the wheel is its size (up: larger), not the zoom.
        if (Transform.IsProportional)
            Transform.ResizeProportional(MathF.Pow(View3DTransform.ProportionalStep, wheel));
        else
            Orbit.Dolly(OrbitView.WheelFactor(wheel));
    }

    // The local axes' triad, the transform's lines and the cursor's helper (after the editor's
    // overlays).
    public void DrawTransform()
    {
        DrawLocalAxes();
        if (IsTransforming) Transform.Draw();
    }

    // ---- 2D lines over the view (view pixels): the helper line and arrows ----

    private static readonly Color HelpForeground = Color.White;
    private static readonly Color HelpBackground = new(0f, 0f, 0f, 0.5f);

    // A dashed line from the pivot to the cursor (dark, then light shifted a pixel) and arrows at
    // the cursor: Spring two along the line, Angle two across it (Blender's).
    public void DrawHelpLine(Vector2 center, Vector2 cursor, View3DHelpLine kind)
    {
        var pixel = PixelSize;
        var scale = ScaleFactor;
        var dash = 8f * pixel;
        DrawDashedPixelLine(center, cursor, dash, HelpBackground, 1f);
        DrawDashedPixelLine(center - new Vector2(pixel, pixel), cursor - new Vector2(pixel, pixel), dash, HelpForeground, 1f);
        var radial = cursor - center;
        radial = radial.LengthSquared() > 1e-6f ? Vector2.Normalize(radial) : new Vector2(0f, -1f);
        var direction = kind == View3DHelpLine.Spring ? radial : new Vector2(-radial.Y, radial.X);
        Arrows(cursor, direction, 5f * scale, 6f * scale + 4f * pixel, 3f * scale + 2f * pixel, 2f * pixel);
    }

    // Two arrows from at, along d and -d (a shadow pass, then the light one).
    private void Arrows(Vector2 at, Vector2 d, float offset, float length, float size, float width)
    {
        for (var pass = 0; pass < 2; pass++)
        {
            var w = pass == 0 ? width * 2f : width;
            var c = pass == 0 ? HelpBackground : HelpForeground;
            for (var sign = -1f; sign <= 1f; sign += 2f)
            {
                var dir = d * sign;
                var side = new Vector2(-dir.Y, dir.X);
                var tip = at + dir * (offset + length);
                DrawPixelLine(at + dir * offset, tip, w, c);
                DrawPixelLine(tip, tip - dir * size + side * size, w, c);
                DrawPixelLine(tip, tip - dir * size - side * size, w, c);
            }
        }
    }

    // Dashes of `dash` pixels, every other one drawn, `width` pixels wide.
    public void DrawDashedPixelLine(Vector2 a, Vector2 b, float dash, Color color, float width)
    {
        var length = Vector2.Distance(a, b);
        if (length < 0.5f) return;
        var dir = (b - a) / length;
        for (var at = 0f; at < length; at += dash * 2f)
            DrawPixelLine(a + dir * at, a + dir * MathF.Min(at + dash, length), width, color);
    }

    // A line between two points in view pixels, `width` pixels wide, over the view.
    public void DrawPixelLine(Vector2 a, Vector2 b, float width, Color color)
    {
        var length = Vector2.Distance(a, b);
        if (length < 1e-3f) return;
        var d = (b - a) / length;
        var n = new Vector2(-d.Y, d.X) * (width * 0.5f);
        var camera = Workspace.Camera;
        var origin = ViewOrigin;
        Vector2 W(Vector2 p) => camera.ScreenToWorld(p + origin);
        using (Gizmos.PushState(EditorLayer.Tool))
        {
            Graphics.SetTransform(Matrix3x2.Identity);
            Graphics.SetCamera(Workspace.Camera);
            Graphics.SetColor(color);
            Graphics.Draw(W(a - n), W(b - n), W(b + n), W(a + n));
        }
    }

    private void DisposeTransform()
    {
        _transform?.Cancel();
        _transform?.Dispose();
        if (_localAxes != null) MeshPreviewRenderer.Retire(_localAxes);
        _localAxes = null;
    }
}
