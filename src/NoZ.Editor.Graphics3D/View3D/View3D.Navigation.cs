//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The view's navigation, Blender's navigation gizmo in the top right corner of the view, under
//  the toolbar strip:
//
//    axis gizmo  a ball at each end of our three axes (Y up), turning with the view: the
//                positive ends filled and labelled X, Y, Z in the theme's axis colours with a
//                line from the centre, the negative ends dimmer and hollow; nearer balls drawn
//                over farther ones. The ball under the mouse lights (a negative one shows its
//                label). A click on a ball looks along that axis from its side, the numpad views
//                (X: right, -X: left, Y: top, -Y: bottom, Z: front, -Z: back; with Auto
//                Perspective orthographic, as the keys); a click on the ball of the view shown
//                goes to the opposite one. A drag that starts on the disc orbits. Snaps are
//                instant: the camera has no smooth view transition.
//    buttons     none: zoom and pan are the mouse's, perspective / orthographic Numpad 5
//                (NavButton is kept for a button the view may want again).
//    tooltips    the gizmo's and the buttons' name the active scheme's bindings
//                (View3DControls.DescribeMouse / DescribeButton), worked out again when the
//                scheme changes (View3DControls.Revision).
//
//  Its shape is laid out in UI units (NavigationUI: one box for the gizmo, a UI button each) and
//  drawn into the workspace on NavigationLayer, over the scene and its overlays. It takes only
//  its own presses: IsOverScene is false over the disc and the buttons, so box select, picking,
//  the knife and the transforms never see them, and a press anywhere else is the scene's.
//  `view3d gizmo [hover <part>]` and `view3d expect view|projection|gizmo` drive it in scripts.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

// A part of the navigation gizmo: an axis ball, the disc round them, or a button.
public enum View3DNavPart { None, PosX, NegX, PosY, NegY, PosZ, NegZ, Disc, Zoom, Pan, Projection }

public sealed partial class View3D
{
    // In UI units.
    private const float NavGizmoSize = 80f;
    private const float NavBallRadius = 9f;
    private const float NavNegativeBallRadius = 7f;
    private const float NavAxisLength = NavGizmoSize * 0.5f - NavBallRadius - 1f;
    private const float NavLineWidth = 2f;
    // The labels' letters: stroked, this tall and this thick.
    private const float NavLabelHeight = 7f;
    private const float NavLabelStroke = 1.7f;
    private const float NavButtonSize = 28f;
    private const float NavMargin = 8f;
    private const float NavSpacing = 6f;
    // How far (pixels) a press on the gizmo moves before it is an orbit, not a click.
    private const float NavDragThreshold = 3f;
    private const int NavCircleSegments = 24;
    public const ushort NavigationLayer = EditorLayer.Tool + 50;

    private static readonly string[] NavPartNames = ["none", "x", "-x", "y", "-y", "z", "-z", "disc", "zoom", "pan", "persp"];
    private static readonly string[] NavAxisViews = ["right", "left", "top", "bottom", "front", "back"];

    private View3DNavPart _navHover, _navPress;
    // The tooltips for View3DControls.Revision (the scheme's bindings named).
    private static int _navTooltipRevision = -1;
    private static string _navGizmoTooltip = "", _navZoomTooltip = "", _navPanTooltip = "";
    private Vector2 _navPressAt;
    private bool _navDragged;

    private static partial class WidgetIds
    {
        public static partial WidgetId NavGizmo { get; }
        public static partial WidgetId NavZoom { get; }
        public static partial WidgetId NavPan { get; }
        public static partial WidgetId NavProjection { get; }
    }

    // What the mouse is over (lit), or held since a press on it.
    public View3DNavPart NavigationHover => _navPress != View3DNavPart.None ? _navPress : _navHover;
    public bool IsOverNavigation => NavigationPartAt(UI.MouseWorldPosition) != View3DNavPart.None;

    public static string NavPartName(View3DNavPart part) => NavPartNames[(int)part];

    public static bool TryParseNavPart(string text, out View3DNavPart part)
    {
        part = text.ToLowerInvariant() switch
        {
            "x" or "+x" => View3DNavPart.PosX,
            "-x" => View3DNavPart.NegX,
            "y" or "+y" => View3DNavPart.PosY,
            "-y" => View3DNavPart.NegY,
            "z" or "+z" => View3DNavPart.PosZ,
            "-z" => View3DNavPart.NegZ,
            "disc" => View3DNavPart.Disc,
            "zoom" => View3DNavPart.Zoom,
            "pan" => View3DNavPart.Pan,
            "persp" or "ortho" or "projection" => View3DNavPart.Projection,
            "none" => View3DNavPart.None,
            _ => (View3DNavPart)(-1),
        };
        return (int)part >= 0;
    }

    private static bool IsAxis(View3DNavPart part) => part is >= View3DNavPart.PosX and <= View3DNavPart.NegZ;

    // The axis an axis ball stands for, in our space (Y up).
    private static Vector3 NavAxis(View3DNavPart part)
    {
        var index = (int)part - (int)View3DNavPart.PosX;
        var axis = (index / 2) switch { 0 => Vector3.UnitX, 1 => Vector3.UnitY, _ => Vector3.UnitZ };
        return (index & 1) == 0 ? axis : -axis;
    }

    private static View3DNavPart NavOpposite(View3DNavPart part) =>
        (View3DNavPart)((int)View3DNavPart.PosX + (((int)part - (int)View3DNavPart.PosX) ^ 1));

    // The named view the eye looks from (front: from +Z...), or None: along no axis.
    public View3DNavPart AxisView
    {
        get
        {
            var direction = Orbit.Direction;
            for (var part = View3DNavPart.PosX; part <= View3DNavPart.NegZ; part++)
                if (Vector3.Dot(direction, NavAxis(part)) > 0.9999f) return part;
            return View3DNavPart.None;
        }
    }

    public static string AxisViewName(View3DNavPart part) => IsAxis(part) ? NavAxisViews[(int)part - (int)View3DNavPart.PosX] : "none";

    // ---- layout (UI units) ----

    // The gizmo box and the buttons, top right of the container the toolbar is drawn in, under
    // the strip (as tall as it was last laid out).
    private void NavigationUI()
    {
        var strip = UI.GetElementWorldRect(WidgetIds.Toolbar);
        var top = (strip.Height > 0f ? strip.Height : 0f) + NavMargin;
        using (UI.BeginContainer(new ContainerStyle
               {
                   AlignX = Align.Max, AlignY = Align.Min, Width = Size.Fit, Height = Size.Fit,
                   Margin = new EdgeInsets(top, 0f, 0f, NavMargin),
               }))
        using (UI.BeginColumn(new ContainerStyle { Width = Size.Fit, Height = Size.Fit, Spacing = NavSpacing }))
        {
            // Widgets that don't take presses (a UI button would eat the press before the view's
            // input sees it): UpdateNavigationInput takes them, the look follows NavigationHover.
            UpdateNavTooltips();
            using (UI.BeginContainer(new ContainerStyle { Width = NavGizmoSize, Height = NavGizmoSize }))
            {
                ElementTree.BeginWidget(WidgetIds.NavGizmo, interactive: false);
                ElementTree.EndWidget();
            }
            // Not over a drag that started on it (an orbit from the disc).
            if (!IsDragging) EditorInspector.Tooltip(WidgetIds.NavGizmo, _navGizmoTooltip);
            // No zoom, pan or projection buttons under it (the mouse and Numpad 5 do those).
        }
    }

    // The tooltips naming the active scheme's bindings, again when they change.
    private static void UpdateNavTooltips()
    {
        if (_navTooltipRevision == View3DControls.Revision) return;
        _navTooltipRevision = View3DControls.Revision;
        _navGizmoTooltip = NavGizmoTooltip();
        _navZoomTooltip = NavTooltip("Zoom   drag up or down", View3DAction.Zoom);
        _navPanTooltip = NavTooltip("Pan   drag", View3DAction.Pan);
    }

    private static string NavTooltip(string text, View3DAction action)
    {
        var bindings = View3DControls.DescribeMouse(action);
        return bindings.Length > 0 ? $"{text} ({bindings})" : text;
    }

    // The gizmo: orbit, the axis clicks, and how to fly (Unreal: the look button; Blender: the
    // orbit's middle button).
    public static string NavGizmoTooltip()
    {
        var text = NavTooltip("Orbit   drag", View3DAction.Orbit) + "; click an axis to look along it";
        var look = View3DControls.DescribeButton(View3DAction.Look);
        var fly = View3DControls.DescribeButton(View3DAction.Fly);
        if (look.Length > 0) text += $". Look   hold {look} and move; fly with W A S D, E / Q up and down, Shift faster, wheel speed";
        else if (fly.Length > 0) text += $". Fly   hold {fly}: W A S D, E / Q up and down, Shift faster, wheel speed";
        return text;
    }

    public static string NavZoomTooltip() => NavTooltip("Zoom   drag up or down", View3DAction.Zoom);
    public static string NavPanTooltip() => NavTooltip("Pan   drag", View3DAction.Pan);

    // A round button, centred under the gizmo: lit (the projection button while orthographic),
    // ringed while the mouse is on it or holds it.
    private void NavButton(WidgetId id, View3DNavPart part, Sprite icon, string tooltip, bool lit)
    {
        var hot = NavigationHover == part;
        using (UI.BeginContainer(new ContainerStyle { Width = NavGizmoSize, Height = Size.Fit }))
        using (UI.BeginContainer(new ContainerStyle
               {
                   AlignX = Align.Center, Width = NavButtonSize, Height = NavButtonSize, BorderRadius = NavButtonSize * 0.5f,
                   Background = lit ? EditorStyle.Palette.Active : EditorStyle.Palette.Popup.WithAlpha(0.85f),
                   BorderWidth = hot ? 1f : 0f, BorderColor = EditorStyle.Palette.FocusRing,
               }))
        {
            ElementTree.BeginWidget(id, interactive: false);
            UI.Image(icon, new ImageStyle
            {
                Size = 15, Align = Align.Center,
                Color = lit || hot ? EditorStyle.Palette.Content : EditorStyle.Palette.SecondaryText,
            });
            ElementTree.EndWidget();
        }
        EditorInspector.Tooltip(id, tooltip);
    }

    // The gizmo's centre (UI units, last layout), or false before one.
    private static bool NavGizmoCenter(out Vector2 center)
    {
        var rect = UI.GetElementWorldRect(WidgetIds.NavGizmo);
        center = rect.Center;
        return rect.Width > 0f && rect.Height > 0f;
    }

    // Where an axis ball is drawn (UI units, y down) and how near the eye its end is.
    private Vector2 NavBallAt(Vector2 center, View3DNavPart part, out float depth)
    {
        var axis = NavAxis(part);
        depth = Vector3.Dot(axis, Orbit.Direction);
        return center + new Vector2(Vector3.Dot(axis, Orbit.Right), -Vector3.Dot(axis, Orbit.Up)) * NavAxisLength;
    }

    private static float NavBallRadiusOf(View3DNavPart part) => ((int)part & 1) == 1 ? NavBallRadius : NavNegativeBallRadius;

    // The balls far to near (the drawing order; hit tests go the other way).
    private void NavBallsByDepth(Vector2 center, Span<View3DNavPart> parts, Span<Vector2> at)
    {
        Span<float> depths = stackalloc float[6];
        for (var i = 0; i < 6; i++)
        {
            parts[i] = View3DNavPart.PosX + i;
            at[i] = NavBallAt(center, parts[i], out depths[i]);
        }
        for (var i = 1; i < 6; i++)
            for (var j = i; j > 0 && depths[j] < depths[j - 1]; j--)
            {
                (depths[j], depths[j - 1]) = (depths[j - 1], depths[j]);
                (parts[j], parts[j - 1]) = (parts[j - 1], parts[j]);
                (at[j], at[j - 1]) = (at[j - 1], at[j]);
            }
    }

    // The part at a point of the UI (the last layout): the nearest ball under it, the disc, a button.
    public View3DNavPart NavigationPartAt(Vector2 ui)
    {
        if (NavGizmoCenter(out var center) && Vector2.Distance(ui, center) <= NavGizmoSize * 0.5f)
        {
            Span<View3DNavPart> parts = stackalloc View3DNavPart[6];
            Span<Vector2> at = stackalloc Vector2[6];
            NavBallsByDepth(center, parts, at);
            for (var i = 5; i >= 0; i--)
                if (Vector2.Distance(ui, at[i]) <= NavBallRadiusOf(parts[i]) + 1f) return parts[i];
            return View3DNavPart.Disc;
        }
        if (InRoundButton(WidgetIds.NavZoom, ui)) return View3DNavPart.Zoom;
        if (InRoundButton(WidgetIds.NavPan, ui)) return View3DNavPart.Pan;
        if (InRoundButton(WidgetIds.NavProjection, ui)) return View3DNavPart.Projection;
        return View3DNavPart.None;
    }

    private static bool InRoundButton(WidgetId id, Vector2 ui)
    {
        var rect = UI.GetElementWorldRect(id);
        return rect.Width > 0f && Vector2.Distance(ui, rect.Center) <= rect.Width * 0.5f;
    }

    // Where a part is (UI units), for scripts: a ball's centre, the disc's (its free edge), a button's.
    public bool NavigationPartPosition(View3DNavPart part, out Vector2 ui)
    {
        ui = default;
        if (part is View3DNavPart.Zoom or View3DNavPart.Pan or View3DNavPart.Projection)
        {
            var rect = UI.GetElementWorldRect(part switch
            {
                View3DNavPart.Zoom => WidgetIds.NavZoom,
                View3DNavPart.Pan => WidgetIds.NavPan,
                _ => WidgetIds.NavProjection,
            });
            ui = rect.Center;
            return rect.Width > 0f;
        }
        if (!NavGizmoCenter(out var center)) return false;
        if (IsAxis(part))
        {
            ui = NavBallAt(center, part, out _);
            return true;
        }
        if (part != View3DNavPart.Disc) return false;
        // A point of the disc no ball covers: round its edge, the first clear one.
        for (var step = 0; step < 32; step++)
        {
            var angle = step * MathF.Tau / 32f;
            var p = center + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * (NavGizmoSize * 0.5f - 3f);
            if (NavigationPartAt(p) != View3DNavPart.Disc) continue;
            ui = p;
            return true;
        }
        return false;
    }

    // ---- input ----

    // A press on a part is the gizmo's: on a ball or the disc a click (released without moving)
    // snaps, a drag orbits; on zoom or pan a drag; on the projection button a click toggles.
    private void UpdateNavigationInput()
    {
        var mouse = UI.MouseWorldPosition;
        if (_navPress != View3DNavPart.None)
        {
            if (!Input.IsButtonDownRaw(InputCode.MouseLeft))
            {
                var pressed = _navPress;
                _navPress = View3DNavPart.None;
                if (!_navDragged && NavigationPartAt(mouse) == pressed) ActivateNavigation(pressed);
                _navDragged = false;
            }
            else if (!_navDragged && (IsAxis(_navPress) || _navPress == View3DNavPart.Disc) &&
                     Vector2.Distance(Input.MousePosition, _navPressAt) > NavDragThreshold)
            {
                _navDragged = true;
                Orbit.BeginDrag(View3DAction.Orbit, InputCode.MouseLeft);
            }
            _navHover = NavigationPartAt(mouse);
            return;
        }
        _navHover = Orbit.IsDragging || UI.IsPopupMenuOpen() || !Workspace.IsMouseOverViewport ? View3DNavPart.None : NavigationPartAt(mouse);
        if (_navHover == View3DNavPart.None || !Input.WasButtonPressed(InputCode.MouseLeft, InputScope.All)) return;
        _navPress = _navHover;
        _navPressAt = Input.MousePosition;
        _navDragged = false;
        switch (_navPress)
        {
            case View3DNavPart.Zoom:
                _navDragged = true;
                Orbit.BeginDrag(View3DAction.Zoom, InputCode.MouseLeft);
                break;
            case View3DNavPart.Pan:
                _navDragged = true;
                Orbit.BeginDrag(View3DAction.Pan, InputCode.MouseLeft);
                break;
        }
    }

    // A click on a part: a ball's view (the opposite one when it is shown), or the projection.
    public void ActivateNavigation(View3DNavPart part)
    {
        if (part == View3DNavPart.Projection)
        {
            Orbit.ToggleOrthographic();
            return;
        }
        if (!IsAxis(part)) return;
        if (AxisView == part) part = NavOpposite(part);
        Orbit.SetNamedView(AxisViewName(part));
    }

    // ---- drawing (in the workspace, over everything the view draws) ----

    private void DrawNavigation()
    {
        if (!NavGizmoCenter(out var center) || UI.Camera == null) return;
        // UI units to the workspace: the centre and one unit along each UI axis.
        var origin = NavToWorkspace(center);
        var ex = NavToWorkspace(center + Vector2.UnitX) - origin;
        var ey = NavToWorkspace(center + Vector2.UnitY) - origin;
        Vector2 W(Vector2 offset) => origin + ex * offset.X + ey * offset.Y;

        var hover = NavigationHover;
        Span<View3DNavPart> parts = stackalloc View3DNavPart[6];
        Span<Vector2> at = stackalloc Vector2[6];
        NavBallsByDepth(center, parts, at);
        using (Gizmos.PushState(NavigationLayer))
        {
            Graphics.SetTransform(Matrix3x2.Identity);
            Graphics.SetCamera(Workspace.Camera);
            if (hover != View3DNavPart.None && hover is not (View3DNavPart.Zoom or View3DNavPart.Pan or View3DNavPart.Projection))
                FillCircle(origin, ex, ey, NavGizmoSize * 0.5f, new Color(1f, 1f, 1f, 0.12f));
            for (var i = 0; i < 6; i++)
            {
                var part = parts[i];
                var axisIndex = ((int)part - (int)View3DNavPart.PosX) / 2;
                var color = View3DTransform.ThemeAxisColors[axisIndex];
                var offset = at[i] - center;
                var lit = part == hover;
                if (((int)part & 1) == 1)
                {
                    // A positive end: a line from the centre, the ball filled, its label.
                    var length = offset.Length();
                    if (length > NavBallRadius)
                    {
                        var dir = offset / length;
                        Line(W(Vector2.Zero), W(dir * (length - NavBallRadius * 0.5f)), ex, ey, NavLineWidth, color);
                    }
                    FillCircle(W(offset), ex, ey, NavBallRadius, lit ? Brighten(color, 0.45f) : color);
                    NavLabel(part, W(offset), ex, ey, new Color(0f, 0f, 0f, 0.85f));
                }
                else
                {
                    // A negative end: dimmer and hollow, its label only while lit.
                    FillCircle(W(offset), ex, ey, NavNegativeBallRadius, lit ? Brighten(color, 0.2f) : new Color(color.R * 0.35f, color.G * 0.35f, color.B * 0.35f, 0.9f));
                    Ring(W(offset), ex, ey, NavNegativeBallRadius, 1.5f, color);
                    if (lit) NavLabel(part, W(offset), ex, ey, Color.White);
                }
            }
        }
    }

    private static Vector2 NavToWorkspace(Vector2 ui) => Workspace.Camera.ScreenToWorld(UI.Camera!.WorldToScreen(ui));

    private static Color Brighten(Color c, float t) => new(c.R + (1f - c.R) * t, c.G + (1f - c.G) * t, c.B + (1f - c.B) * t, 1f);

    private static void FillCircle(Vector2 center, Vector2 ex, Vector2 ey, float radius, Color color)
    {
        Span<MeshVertex> verts = stackalloc MeshVertex[NavCircleSegments + 1];
        Span<ushort> indices = stackalloc ushort[NavCircleSegments * 3];
        verts[0] = new MeshVertex { Position = center, Color = Color.White };
        for (var i = 0; i < NavCircleSegments; i++)
        {
            var angle = i * MathF.Tau / NavCircleSegments;
            verts[i + 1] = new MeshVertex { Position = center + (ex * MathF.Cos(angle) + ey * MathF.Sin(angle)) * radius, Color = Color.White };
            indices[i * 3] = 0;
            indices[i * 3 + 1] = (ushort)(i + 1);
            indices[i * 3 + 2] = (ushort)((i + 1) % NavCircleSegments + 1);
        }
        Graphics.SetColor(color);
        Graphics.Draw(verts, indices);
    }

    private static void Ring(Vector2 center, Vector2 ex, Vector2 ey, float radius, float width, Color color)
    {
        Span<MeshVertex> verts = stackalloc MeshVertex[NavCircleSegments * 2];
        Span<ushort> indices = stackalloc ushort[NavCircleSegments * 6];
        for (var i = 0; i < NavCircleSegments; i++)
        {
            var angle = i * MathF.Tau / NavCircleSegments;
            var d = ex * MathF.Cos(angle) + ey * MathF.Sin(angle);
            verts[i * 2] = new MeshVertex { Position = center + d * radius, Color = Color.White };
            verts[i * 2 + 1] = new MeshVertex { Position = center + d * (radius - width), Color = Color.White };
            var a = (ushort)(i * 2);
            var b = (ushort)((i + 1) % NavCircleSegments * 2);
            indices[i * 6] = a;
            indices[i * 6 + 1] = (ushort)(a + 1);
            indices[i * 6 + 2] = b;
            indices[i * 6 + 3] = b;
            indices[i * 6 + 4] = (ushort)(a + 1);
            indices[i * 6 + 5] = (ushort)(b + 1);
        }
        Graphics.SetColor(color);
        Graphics.Draw(verts, indices);
    }

    private static void Line(Vector2 a, Vector2 b, Vector2 ex, Vector2 ey, float width, Color color)
    {
        var d = b - a;
        if (d.LengthSquared() < 1e-12f) return;
        // Across the line by half the width in UI units, whatever the workspace's scale.
        var across = Vector2.Normalize(new Vector2(-d.Y, d.X)) * (ex.Length() * width * 0.5f);
        Graphics.SetColor(color);
        Graphics.Draw(a - across, a + across, b + across, b - across);
    }

    // An axis's letter (X, Y or Z; a negative end's with a minus before it), stroked, centred on
    // the ball: the strokes in a box NavLabelHeight tall, y down.
    private static void NavLabel(View3DNavPart part, Vector2 center, Vector2 ex, Vector2 ey, Color color)
    {
        var axis = ((int)part - (int)View3DNavPart.PosX) / 2;
        var negative = ((int)part & 1) == 0;
        var h = NavLabelHeight * 0.5f;
        var w = h * 0.8f;
        // The letter's centre; with a minus the pair is centred.
        var shift = negative ? w * 0.75f : 0f;
        Vector2 P(float x, float y) => center + ex * (x + shift) + ey * y;
        switch (axis)
        {
            case 0:
                Line(P(-w, -h), P(w, h), ex, ey, NavLabelStroke, color);
                Line(P(w, -h), P(-w, h), ex, ey, NavLabelStroke, color);
                break;
            case 1:
                Line(P(-w, -h), P(0f, 0f), ex, ey, NavLabelStroke, color);
                Line(P(w, -h), P(0f, 0f), ex, ey, NavLabelStroke, color);
                Line(P(0f, 0f), P(0f, h), ex, ey, NavLabelStroke, color);
                break;
            default:
                Line(P(-w, -h), P(w, -h), ex, ey, NavLabelStroke, color);
                Line(P(w, -h), P(-w, h), ex, ey, NavLabelStroke, color);
                Line(P(-w, h), P(w, h), ex, ey, NavLabelStroke, color);
                break;
        }
        if (negative) Line(P(-w * 2.6f, 0f), P(-w * 1.5f, 0f), ex, ey, NavLabelStroke, color);
    }

    // ---- automation ----

    // `view3d gizmo`: where its parts are (window pixels) and what is lit; `gizmo hover <part>`
    // puts the mouse on one (then `click`, or `down` / `moveby` / `up` to drag).
    private string? NavigationVerb(string name, string[] args)
    {
        if (args.Length > 3 && args[2] == "hover")
        {
            if (!TryParseNavPart(args[3], out var part) || part == View3DNavPart.None)
                return $"{name}: gizmo hover x|-x|y|-y|z|-z|disc|zoom|pan|persp";
            if (!NavigationPartPosition(part, out var ui)) return $"{name}: the gizmo isn't laid out yet";
            EditorAutomation.MoveToUI(ui);
            return null;
        }
        if (args.Length > 2) return $"{name}: gizmo [hover <part>]";
        if (!NavGizmoCenter(out var center) || UI.Camera == null) return $"{name}: the gizmo isn't laid out yet";
        var text = new System.Text.StringBuilder();
        var c = UI.Camera.WorldToScreen(center);
        text.Append(FormattableString.Invariant($"{name}: gizmo at {c.X:0} {c.Y:0}, hover {NavPartName(NavigationHover)}, view {AxisViewName(AxisView)} {(Orbit.Perspective ? "persp" : "ortho")}"));
        for (var part = View3DNavPart.PosX; part <= View3DNavPart.Projection; part++)
        {
            if (!NavigationPartPosition(part, out var ui)) continue;
            var p = UI.Camera.WorldToScreen(ui);
            text.Append(FormattableString.Invariant($", {NavPartName(part)} {p.X:0} {p.Y:0}"));
            if (IsAxis(part))
            {
                NavBallAt(center, part, out var depth);
                text.Append(FormattableString.Invariant($" ({(depth >= 0f ? "near" : "far")} {depth:0.##})"));
            }
        }
        Log.Info(text.ToString());
        return null;
    }

    // `view3d expect view <name>|projection persp|ortho|gizmo hover <part>`; false: not one of these.
    private bool TryExpectNavigation(string name, string[] args, out string? error)
    {
        error = null;
        switch (args[2])
        {
            case "view" when args.Length > 3:
            {
                var shown = AxisViewName(AxisView);
                var want = args[3] == "side" ? "right" : args[3];
                if (shown != want) error = $"{name}: expected view {want}, is {shown}";
                return true;
            }
            case "projection" when args.Length > 3:
            {
                var shown = Orbit.Perspective ? "persp" : "ortho";
                var want = args[3] is "perspective" ? "persp" : args[3] is "orthographic" ? "ortho" : args[3];
                if (shown != want) error = $"{name}: expected projection {want}, is {shown}";
                return true;
            }
            case "gizmo" when args.Length > 4 && args[3] == "hover":
            {
                if (!TryParseNavPart(args[4], out var part)) error = $"{name}: expect gizmo hover x|-x|y|-y|z|-z|disc|zoom|pan|persp|none";
                else if (NavigationHover != part) error = $"{name}: expected the gizmo's {NavPartName(part)} lit, is {NavPartName(NavigationHover)}";
                return true;
            }
        }
        return false;
    }
}
