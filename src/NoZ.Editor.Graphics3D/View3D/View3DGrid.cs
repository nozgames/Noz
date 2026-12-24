//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The 3D view's grid (View3D), Blender's look: a square of thin lines on the floor (y = the
//  centre's y) around the origin (or View3D.GridCenter), fading toward its edges, with the axes
//  through the centre in the axis colours (X red, Y green, Z blue, as the navigation gizmo's).
//  It is a shader on a plane in the view's 3D pass (Grid3D, the grid3d shader): the lines are
//  drawn per pixel at a constant width in pixels, antialiased, depth-tested against the shaded
//  scene (hidden where a surface is in front, showing on a floor it lies on), and adaptive like
//  Blender's: lines every Spacing x Subdivision^k metres, a level fading in once its lines are
//  LevelStartPixels apart on screen and whole at LevelWholePixels, so 10 cm lines appear as the
//  view closes in and 10 m ones carry on far out. It fades where the floor is seen edge-on. In
//  an orthographic view straight along an axis (front, side, top...) the grid lies in the plane
//  through the centre across that axis, as Blender draws it there: top and bottom keep the floor
//  grid (y = the centre's y), front and back the XY plane at the centre's z, the sides the ZY
//  plane at its x; depth-tested and pulled toward the eye like the floor grid, so what is in
//  front hides it and a floor it lies on doesn't. Every setting is in View3DGridStyle: Default
//  is what the editors use, OnBright the same with dark lines for a light backdrop (the vfx
//  preview's Game floor and Bright); an editor that needs another extent or spacing (a level, an
//  effect) sets `View3DGridStyle.Default with { Extent = ..., Spacing = ... }` in its
//  View3DOptions.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed record View3DGridStyle
{
    public float Extent { get; init; } = 10f;               // metres, the square's side
    public float Spacing { get; init; } = 1f;               // metres between the main lines
    public float FadeStart { get; init; } = 0.35f;          // share of the half extent where fading begins
    public float LinePixels { get; init; } = 1.2f;
    public float AxisPixels { get; init; } = 1.6f;
    public float Subdivision { get; init; } = GridParams3D.DefaultSubdivision;     // each level's lines this many times the next's
    public float LevelStartPixels { get; init; } = GridParams3D.DefaultLevelStartPixels;
    public float LevelWholePixels { get; init; } = GridParams3D.DefaultLevelWholePixels;
    public float FinestLevel { get; init; } = GridParams3D.DefaultFinestLevel;     // Spacing x Subdivision^this at the finest (1 mm)
    public float WholeFacing { get; init; } = GridParams3D.DefaultWholeFacing;     // below this |cos| of the view to the floor, lines fade
    public float MajorStrength { get; init; } = GridParams3D.DefaultMajorStrength; // a major line's alpha over LineColor's
    public Color LineColor { get; init; } = new(1f, 1f, 1f, 0.11f);
    public Color XAxisColor { get; init; } = new(1f, 0.2f, 0.32f, 0.75f);
    public Color YAxisColor { get; init; } = new(0.55f, 0.86f, 0f, 0.75f);
    public Color ZAxisColor { get; init; } = new(0.16f, 0.57f, 1f, 0.75f);

    public static View3DGridStyle Default { get; set; } = new();
    public static View3DGridStyle OnBright { get; set; } = new() { LineColor = new(0f, 0f, 0f, 0.2f) };
}

internal static class View3DGrid
{
    private const float AxisAligned = 0.9999f;
    // The floor grid lies on its plane: a pixel's pull is enough over a floor drawn there.
    private const float DepthOffsetPixels = 1f;

    // scroll: how far the lines have moved in world X / Z (m), along whichever of the plane's axes
    // is X or Z (the floor's both; a side view's one).
    public static void Draw(View3D view, Vector3 center, ushort layer, View3DGridStyle? style = null, Vector2 scroll = default)
    {
        var shader = View3DShaders.Grid;
        if (shader == null) return;
        style ??= View3DGridStyle.Default;
        var orbit = view.Orbit;
        var normal = PlaneNormal(orbit);
        var (u, v) = normal.Y != 0 ? (Vector3.UnitX, Vector3.UnitZ) : normal.Z != 0 ? (Vector3.UnitX, Vector3.UnitY) : (Vector3.UnitZ, Vector3.UnitY);
        var parameters = new GridParams3D
        {
            View = view.Overlay(DepthOffsetPixels),
            Center = new Vector4(center, style.Extent * 0.5f),
            U = new Vector4(u, style.Spacing),
            V = new Vector4(v, style.FadeStart),
            Lines = new Vector4(style.LinePixels, style.AxisPixels, 0f, style.WholeFacing),
            Levels = new Vector4(MathF.Max(style.Subdivision, 2f), style.LevelStartPixels, MathF.Max(style.LevelWholePixels, style.LevelStartPixels + 1f), style.FinestLevel),
            LineColor = style.LineColor.ToVector4(),
            AxisUColor = AxisColor(style, u).ToVector4(),
            AxisVColor = AxisColor(style, v).ToVector4(),
            Shade = new Vector4(style.MajorStrength, Scroll(u, scroll, style), Scroll(v, scroll, style), 0f),
        };
        using (Graphics.PushState())
        {
            Graphics.SetShader(shader);
            Graphics.SetBlendMode(BlendMode.Alpha);
            Graphics.SetLayer(layer);
            Grid3D.Draw(parameters, view.WorldViewProjection);
            // X-ray: where the surfaces are in front too, with their alpha taken away (Blender's
            // XrayFade over the grid).
            if (view.XRayActive && view.XRayAlpha < 1f)
            {
                parameters.View = parameters.View.WithFade(view.XRayAlpha);
                Graphics.SetDepthMode(DepthMode.Behind);
                Grid3D.Draw(parameters, view.WorldViewProjection);
            }
            Graphics.SetCamera(Workspace.Camera);
        }
    }

    // How far from the eye the grid reaches (the far plane must take it in).
    public static float Reach(OrbitView orbit, Vector3 center, View3DGridStyle style) =>
        Vector3.Distance(orbit.Eye, center) + style.Extent * 0.5f;

    // The grid plane's normal: the floor's (Y), or in an orthographic view along an axis that
    // axis (the plane through the centre across the view, Blender's).
    public static Vector3 PlaneNormal(OrbitView view)
    {
        if (view.Perspective) return Vector3.UnitY;
        var d = view.Direction;
        if (MathF.Abs(d.X) > AxisAligned) return Vector3.UnitX;
        if (MathF.Abs(d.Z) > AxisAligned) return Vector3.UnitZ;
        return Vector3.UnitY;
    }

    // The scroll along a plane axis, wrapped to a whole number of the coarsest lines that can
    // show in the square (Spacing x Subdivision^3, 1000 m by default), so it keeps its precision.
    private static float Scroll(Vector3 axis, Vector2 scroll, View3DGridStyle style)
    {
        var along = axis.X * scroll.X + axis.Z * scroll.Y;
        if (along == 0f) return 0f;
        var wrap = style.Spacing * MathF.Pow(MathF.Max(style.Subdivision, 2f), 3f);
        return wrap > 0f ? along - MathF.Floor(along / wrap) * wrap : along;
    }

    private static Color AxisColor(View3DGridStyle style, Vector3 axis) =>
        axis.X != 0 ? style.XAxisColor : axis.Y != 0 ? style.YAxisColor : style.ZAxisColor;
}
