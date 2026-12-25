//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;

namespace NoZ.Editor;

/// <summary>
/// Stable public facade for custom editor inspectors. Internal inspector layout
/// and control implementations can evolve without becoming part of the custom
/// editor API surface.
/// </summary>
public static partial class EditorInspector
{
    public static void Tooltip(WidgetId id, string text) => EditorUI.Tooltip(id, text);
    public static string? OpenPaletteFile() => NativeFileDialog.ShowOpenPaletteDialog();
    public static int PaletteField(WidgetId id, IPaletteSource palette, int selected, Document? undoDocument = null)
    {
        var result = EditorUI.PaletteButton(id, palette, selected);
        if (result != selected && undoDocument != null) Undo.Record(undoDocument);
        return result;
    }
    public readonly struct AutoSection : IDisposable
    {
        public void Dispose() => Inspector.EndSection();
    }

    public readonly struct AutoProperty : IDisposable
    {
        public void Dispose() => Inspector.EndProperty();
    }

    public static bool IsSectionCollapsed => Inspector.IsSectionCollapsed;
    public static bool HasOpenSection => Inspector.HasOpenSection;

    public static AutoSection BeginSection(
        string name,
        Sprite? icon = null,
        Action? content = null,
        bool isActive = false,
        bool collapsed = false,
        bool empty = false,
        bool defaultCollapsed = false)
    {
        Inspector.BeginSection(name, icon, content, isActive, collapsed, empty, defaultCollapsed);
        return new AutoSection();
    }

    public static AutoProperty BeginProperty(string name, Align labelAlignY = Align.Center)
    {
        Inspector.BeginProperty(name, labelAlignY);
        return new AutoProperty();
    }

    private static WidgetId _typedInto;

    public static string TextField(WidgetId id, string value, Document? undoDocument = null)
    {
        var result = UI.TextInput(id, value, EditorStyle.Inspector.TextBox);
        // One undo step for the typing, from its first change: a field only clicked into makes none.
        if (undoDocument != null && result != value && _typedInto != id)
        {
            _typedInto = id;
            Undo.Record(undoDocument);
        }
        if (_typedInto == id && !UI.IsHot()) _typedInto = WidgetId.None;
        return result;
    }

    // After a text field that is taken only when it is left: it was now, and not by Escape.
    public static bool TextEntered() => UI.HotExit() && !Input.WasButtonPressed(InputCode.KeyEscape, InputScope.All);

    // hdr: the picker gets an intensity slider (values above 1); fillWidth: the swatch fills the row;
    // clipPreview (hdr): the colour is added to an 8-bit target, the picker shows it clipped too.
    public static Color ColorField(WidgetId id, Color value, Document? undoDocument = null, bool showAlpha = true, bool hdr = false, bool fillWidth = false, bool clipPreview = false)
    {
        var result = EditorUI.ColorButton(id, value, new ColorButtonStyle { ShowAlpha = showAlpha, ShowHDR = hdr, FillWidth = fillWidth, ClipPreview = clipPreview });
        RecordChangeStart(undoDocument);
        return result;
    }

    // Whether the color picker of a ColorField is open (an editor holds its own selection while it is).
    public static bool IsColorPickerOpen(WidgetId id) => ColorPicker.IsOpen(id);

    public static float FloatField(
        WidgetId id,
        float value,
        Document? undoDocument = null,
        float step = 1f,
        float fineStep = 0.1f,
        float min = float.MinValue,
        float max = float.MaxValue,
        string format = "0.##",
        string? placeholder = null)
    {
        var result = EditorUI.FloatInput(
            id,
            value,
            EditorStyle.Inspector.TextBox,
            step,
            fineStep,
            min,
            max,
            format,
            placeholder);
        RecordChangeStart(undoDocument);
        return result;
    }

    public static Vector3 Vector3Field(
        WidgetId id,
        Vector3 value,
        Document? undoDocument = null,
        float step = 0.1f,
        float fineStep = 0.01f,
        float min = float.MinValue,
        float max = float.MaxValue,
        string format = "0.##")
    {
        using var _ = UI.BeginRow(EditorStyle.Control.Spacing);
        float x, y, z;
        using (UI.BeginFlex())
            x = FloatField(id, value.X, undoDocument, step, fineStep, min, max, format);
        using (UI.BeginFlex())
            y = FloatField(id + 2, value.Y, undoDocument, step, fineStep, min, max, format);
        using (UI.BeginFlex())
            z = FloatField(id + 4, value.Z, undoDocument, step, fineStep, min, max, format);
        return new Vector3(x, y, z);
    }

    private static void RecordChangeStart(Document? document)
    {
        if (document != null && UI.WasChangeStarted())
            Undo.Record(document);
    }
}
