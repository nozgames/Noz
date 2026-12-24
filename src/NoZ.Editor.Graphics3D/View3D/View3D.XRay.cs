//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The 3D view's X-ray, Blender's (the header's X-ray button left of the shading modes, Alt+Z):
//  "so you can select stuff under faces". Solid's state per kind of editor, saved
//  (Editor3DViewSettings, View3DXRay: off, alpha 0.5, as Blender's factory startup), on or off
//  with the surfaces' alpha while on. Wireframe is always X-ray at alpha 0 (Blender's factory
//  startup for Wireframe, fixed: Editor3DViewSettings.WireframeXRay), in every view, those
//  without the button too (the .mesh editor's View mode): no surface hides anything, the grid and
//  every edge show through it, and picking reaches every element; the button shows it on, greyed
//  out (still pressable: it toggles Solid's). Material Preview has none: the button is greyed out
//  there, as Blender's is outside edit mode (still pressable: it toggles Solid's); in an edit-mode
//  view (View3DOptions.EditMode: the .mesh editor) it stays live and Material Preview follows
//  Solid's toggle for the editor's overlays and picking, the surface staying opaque (Blender's
//  XRAY_FLAG_ENABLED there).
//
//    XRay          the shown shading's toggle (Blender's XRAY_FLAG_ENABLED; always in Wireframe):
//                  an edit-mode editor's overlays see through the surface (what it hides drawn at
//                  BackwireOpacity) and its picking reaches every element, hidden ones too.
//    XRayActive    on, alpha below 1, in Solid, or Wireframe (Blender's XRAY_ACTIVE): surfaces
//                  are see-through. Solid draws the surface alpha blended at XRayAlpha without
//                  writing depth, then its depth alone (XRayDepthLayer, no colour): what the grid
//                  and overlays test, so they show through the surface and what it hides is
//                  faded by the surface's alpha (Blender's XrayFade, 1 - alpha of it kept), and
//                  the particles of the vfx editor are still hidden behind it as in Solid.
//                  Wireframe draws a faint see-through tint of the surfaces (DrawWireSurface,
//                  WireFaceColor: the form reads, the grid and the far side show through it)
//                  and, in an edit-mode view only, their depth after it, for its overlays to dim
//                  what the surface hides (BackwireOpacity); nothing else reads it (alpha 0).
//    overlays      DrawLines / DrawPoints / DrawFaces / the grid: depth-tested, or with X-ray two
//                  passes of the same instances, tested as usual and again where the scene is in
//                  front (DepthMode.Behind) with a fade (OverlayView3D.Fade): every fragment in
//                  exactly one of them, so nothing doubles.
//

namespace NoZ.Editor.Graphics3D;

// How a view picks: the selection pass on the GPU (only what shows) or every element projected
// on the CPU (X-ray: hidden ones too).
public enum View3DPickPath { GpuPass, Projected }

// X-ray's rules, from Solid's state (Editor3DViewSettings.GetXRay), whether the view offers
// X-ray (View3DOptions.XRay) and the shading shown: Wireframe is always X-ray.
public static class View3DXRayRules
{
    // The state the shading shows: Wireframe's fixed one, else Solid's.
    public static View3DXRay State(View3DXRay solid, View3DShading shading) =>
        shading == View3DShading.Wireframe ? Editor3DViewSettings.WireframeXRay : solid;

    // Blender's XRAY_FLAG_ENABLED.
    public static bool Flag(View3DXRay solid, bool offered, View3DShading shading) =>
        shading == View3DShading.Wireframe || (offered && solid.On);

    // Blender's XRAY_ACTIVE: surfaces see-through.
    public static bool Active(View3DXRay solid, bool offered, View3DShading shading) =>
        shading == View3DShading.Wireframe || (Flag(solid, offered, shading) && solid.Alpha < 1f && shading == View3DShading.Solid);

    // The button is live: Solid, and Material Preview in edit mode (Blender's header); Wireframe
    // shows it on, greyed out.
    public static bool Available(bool offered, bool editMode, View3DShading shading) =>
        offered && (shading == View3DShading.Solid || (shading == View3DShading.Material && editMode));

    // Blender's edit-mode selection: no depth buffer while the X-ray flag is on; without the
    // selection shaders, projected too.
    public static View3DPickPath PickPath(View3DXRay solid, bool offered, View3DShading shading, bool canSelectOnGpu) =>
        Flag(solid, offered, shading) || !canSelectOnGpu ? View3DPickPath.Projected : View3DPickPath.GpuPass;
}

public sealed partial class View3D
{
    // Blender's edit-mode overlays under X-ray: what the surface hides at half opacity
    // (overlay_mesh backwire_opacity).
    public const float BackwireOpacity = 0.5f;

    // The state of the shading shown (Wireframe's fixed one, Solid's in Solid and Material
    // Preview).
    public View3DXRay XRayState => View3DXRayRules.State(Editor3DViewSettings.GetXRay(Options.ShadingKind), Shading);

    // The toggle, Blender's XRAY_FLAG_ENABLED (picking reaches through; edit overlays see through).
    public bool XRay => _backdropXRay ?? View3DXRayRules.Flag(Editor3DViewSettings.GetXRay(Options.ShadingKind), Options.XRay, Shading);

    // The surfaces' alpha while X-ray is on (1: opaque).
    public float XRayAlpha => XRayState.Alpha;

    // Surfaces are see-through (Blender's XRAY_ACTIVE): Wireframe, or Solid on below alpha 1.
    public bool XRayActive => View3DXRayRules.Active(Editor3DViewSettings.GetXRay(Options.ShadingKind), Options.XRay, Shading);

    // The button is live (not greyed out): Solid, and Material Preview in edit mode.
    public bool XRayAvailable => View3DXRayRules.Available(Options.XRay, Options.EditMode, Shading);

    // Picking every element, hidden ones too (Blender: no depth buffer when the X-ray flag is on).
    public bool PicksThrough => XRay;

    // How an editor picks this frame (CanSelect: the selection shaders are there).
    public View3DPickPath PickPath => View3DXRayRules.PickPath(Editor3DViewSettings.GetXRay(Options.ShadingKind), Options.XRay, Shading, CanSelect);

    // Solid's X-ray on or off (the one there is: Wireframe's is fixed, Material Preview follows
    // Solid's, Blender's toggle_xray), optionally its alpha; false where the view has no X-ray.
    public bool SetXRay(bool on, float? alpha = null)
    {
        if (!Options.XRay) return false;
        var state = Editor3DViewSettings.GetXRay(Options.ShadingKind) with { On = on };
        if (alpha is { } a) state = state.WithAlpha(a);
        Editor3DViewSettings.SetXRay(Options.ShadingKind, state);
        return true;
    }

    // Alt+Z, the toolbar's button.
    public void ToggleXRay() => SetXRay(!Editor3DViewSettings.GetXRay(Options.ShadingKind).On);

    // What an overlay's second pass (behind the scene) takes away; NaN: no second pass.
    private float BehindFade(bool? seeThrough, float? behindFade)
    {
        var through = seeThrough ?? XRayActive;
        if (!through) return float.NaN;
        // Blender's XrayFade: overlays the surfaces hide keep 1 - alpha of themselves.
        var fade = behindFade ?? (seeThrough == null ? XRayAlpha : 0f);
        return fade >= 1f ? float.NaN : Math.Clamp(fade, 0f, 1f);
    }

    // Who shows the button and why it is greyed, for `view3d info`.
    private string XRayText()
    {
        if (Shading == View3DShading.Wireframe)
            return "x-ray always on in wireframe (alpha 0), surfaces see-through" + (Options.XRay ? ", button greyed out" : "");
        if (!Options.XRay) return "x-ray not offered";
        var state = XRayState;
        var text = FormattableString.Invariant($"x-ray {(state.On ? "on" : "off")} alpha {state.Alpha:0.##} (solid's)");
        if (!XRayAvailable) text += ", button greyed out";
        else if (XRayActive) text += ", surfaces see-through";
        else if (XRay) text += ", overlays and picking see through";
        return text;
    }
}
