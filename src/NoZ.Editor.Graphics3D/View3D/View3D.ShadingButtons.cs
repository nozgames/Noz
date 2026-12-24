//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The shading buttons' meaning, an editor mode's to give (the mesh editor's UV and weight
//  paint: Wireframe a wire over the surface, Solid the tones; MeshPaintViewButtons). Without one
//  (ShadingButtons null) each button chooses its shading (SetShading) and the one shown is lit.
//  With one, everything that presses a shading button goes through it: the toolbar's buttons, the
//  overflow menu's items, Shift+Z (Wireframe's button), the command palette's Shading commands and
//  the `view3d shading <mode>` verb; the buttons show IsLit, and Tooltip (when it gives one) says
//  what they do there. The view's Shading is still what it draws (a mode holds one, HoldShading):
//  the hook only decides what a press does and what shows as pressed. A mode sets it on entering
//  and clears it on leaving, as it holds and releases a shading.
//
//  `view3d shading hover <mode>` puts the mouse on a button (then `click`); `view3d expect button
//  <mode> on|off` checks what it shows.
//

namespace NoZ.Editor.Graphics3D;

public sealed class View3DShadingButtons
{
    // Whether a mode's button shows pressed.
    public required Func<View3DShading, bool> IsLit { get; init; }
    // What a press of a mode's button does.
    public required Action<View3DShading> Press { get; init; }
    // A mode's tooltip here (null: the button's own).
    public Func<View3DShading, string?>? Tooltip { get; init; }
}

public sealed partial class View3D
{
    // The buttons' meaning in the editor's mode; null: they choose the shading.
    public View3DShadingButtons? ShadingButtons { get; set; }

    // A button shows pressed: the mode's rule, else the shading shown.
    public bool IsShadingLit(View3DShading mode) => ShadingButtons is { } buttons ? buttons.IsLit(mode) : Shading == mode;

    // A press of a mode's button (or what stands for one: its menu item, Shift+Z for Wireframe,
    // the verb): the mode's rule, else SetShading. False where this view doesn't offer the mode.
    public bool PressShading(View3DShading mode)
    {
        if (!Supports(mode)) return false;
        if (ShadingButtons is { } buttons) buttons.Press(mode);
        else SetShading(mode);
        return true;
    }

    private string ShadingButtonTooltip(View3DShading mode, string tooltip) =>
        ShadingButtons?.Tooltip?.Invoke(mode) is { } own
            ? mode == View3DShading.Wireframe ? ShadingTooltip(own, View3DAction.ToggleWireframe) : own
            : tooltip;

    private static WidgetId ShadingButtonId(View3DShading mode) => mode switch
    {
        View3DShading.Wireframe => WidgetIds.ShadingWireframe,
        View3DShading.Solid => WidgetIds.ShadingSolid,
        _ => WidgetIds.ShadingMaterial,
    };

    // `view3d shading hover <mode>`: the mouse on that button (window pixels), for a `click`.
    private string? HoverShadingButton(string name, View3DShading mode)
    {
        var rect = UI.GetElementWorldRect(ShadingButtonId(mode));
        if (!Supports(mode) || rect.Width <= 0f) return $"{name}: the {ShadingName(mode)} button isn't shown (not offered, folded away or not laid out yet)";
        EditorAutomation.MoveToUI(rect.Center);
        return null;
    }
}
