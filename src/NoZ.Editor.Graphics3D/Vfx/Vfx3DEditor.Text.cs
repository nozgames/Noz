//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The text pane: the file itself, edited in place (the editor's text area) beside the preview.
//  Its lines are numbered, a line with an error is marked and the errors are listed under it.
//  Typing re-reads the file at once: the stack, the inspector and the preview follow (a file with
//  errors keeps the last version that read for the preview). A burst of typing is one undo step,
//  so Ctrl+Z outside the pane takes back typed text and inspector edits alike.
//

namespace NoZ.Editor.Graphics3D;

internal sealed partial class Vfx3DEditor
{
    private static partial class WidgetIds
    {
        public static partial WidgetId TextToggle { get; }
        public static partial WidgetId TextScroll { get; }
        public static partial WidgetId TextBox { get; }
    }

    private const float GutterWidth = 26f;
    private static readonly Color ErrorBand = EditorStyle.ErrorColor.WithAlpha(0.22f);

    private bool _showText;
    private readonly int[] _lineRows = new int[UI.MaxTextRows];
    private readonly HashSet<int> _errorLines = [];
    private int _lineCount;
    private int _typedRevision = -1;        // Document.TextRevision the focused pane's own text is of

    private static readonly TextInputStyle TextPaneStyle = EditorStyle.TextArea with
    {
        Width = Size.Percent(1), Height = Size.Fit, BackgroundColor = Color.Transparent, BorderWidth = 0,
        Padding = EdgeInsets.Zero, FontSize = EditorStyle.Text.Size, Resolve = null,
    };

    // The pane takes the left half of the view; the preview moves to the right half. The view is
    // framed once the preview's half has its new width (the side panels don't change).
    private int _frameIn;

    private void ToggleText()
    {
        _showText = !_showText;
        _frameIn = 3;
    }

    public override void UpdateUI()
    {
        PlanToolbar();
        using (UI.BeginContainer(WidgetIds.PreviewColumn, ContainerStyle.Default))
        {
            using (UI.BeginRow())
            {
                if (_showText) TextPaneUI();
                using (UI.BeginFlex())
                using (UI.BeginContainer(WidgetIds.PreviewArea, ContainerStyle.Default))
                {
                    View.ToolbarUI();
                    if (_toolbarInHalf) PreviewToolbarUI();
                }
            }
            if (!_toolbarInHalf) PreviewToolbarUI();
        }
    }

    private void TextPaneUI()
    {
        // The preview's toolbar under the whole column (it doesn't fit under the preview's half)
        // stands over the pane's bottom: the text ends above it.
        var under = _toolbarInHalf ? 0f : UI.GetElementWorldRect(WidgetIds.Toolbar).Height + EditorStyle.FloatingToolbar.Root.Margin.B;
        using (UI.BeginFlex())
        using (UI.BeginContainer(new ContainerStyle { Background = EditorStyle.Palette.Panel, Padding = new EdgeInsets(6, 6, 6 + under, 6) }))
        using (UI.BeginColumn(new ContainerStyle { Spacing = EditorStyle.Control.Spacing }))
        {
            var errors = Document.Errors;
            UI.Text(errors.Count == 0 ? $"{Document.Name}.vfx3d" : $"{Document.Name}.vfx3d   {errors.Count} error{(errors.Count == 1 ? "" : "s")}",
                errors.Count == 0 ? EditorStyle.Text.Secondary : EditorStyle.Text.Primary with { Color = EditorStyle.ErrorColor });
            using (UI.BeginFlex())
            using (UI.BeginScrollable(WidgetIds.TextScroll))
                TextUI();
            for (var i = 0; i < Math.Min(errors.Count, 6); i++)
                UI.Text($"{errors[i].Line}:  {errors[i].Message}", Wrapped(EditorStyle.Text.SecondarySmall with { Color = EditorStyle.ErrorColor }));
            if (errors.Count > 6) UI.Text($"and {errors.Count - 6} more", EditorStyle.Text.SecondarySmall);
        }
    }

    private void TextUI()
    {
        var shown = Document.ShownText;

        var font = UI.DefaultFont;
        var size = TextPaneStyle.FontSize;
        var lineHeight = font.LineHeight * size;
        var width = UI.GetElementWorldRect(WidgetIds.TextBox).Width;
        if (width <= 0f) width = 300f;
        var lines = UI.TextLineRows(shown, font, size, width, _lineRows, out var rows);
        _lineCount = lines;
        _errorLines.Clear();
        foreach (var e in Document.Errors) _errorLines.Add(e.Line);
        float Rows(int line) => (line + 1 < lines ? _lineRows[line + 1] : rows) - _lineRows[line];

        using (UI.BeginRow(new ContainerStyle { Height = Size.Fit, Spacing = 4 }))
        {
            // The gutter: each line's number, at the row it starts on (long lines wrap).
            using (UI.BeginColumn(new ContainerStyle { Width = GutterWidth, Height = Size.Fit }))
                for (var i = 0; i < lines; i++)
                    using (UI.BeginContainer(new ContainerStyle { Height = Rows(i) * lineHeight, AlignX = Align.Max, AlignY = Align.Min }))
                        UI.Text((i + 1).ToString(), _errorLines.Contains(i + 1)
                            ? EditorStyle.Text.Primary with { Color = EditorStyle.ErrorColor, FontSize = size, Align = new Align2(Align.Max, Align.Min) }
                            : EditorStyle.Text.Disabled with { FontSize = size, Align = new Align2(Align.Max, Align.Min) });
            using (UI.BeginFlex())
            using (UI.BeginContainer(new ContainerStyle { Height = Size.Fit }))
            {
                // Behind the text, a band on each line with an error.
                using (UI.BeginColumn(new ContainerStyle { Height = Size.Fit }))
                    for (var i = 0; i < lines; i++)
                        UI.Container(WidgetId.None, new ContainerStyle { Height = Rows(i) * lineHeight, Background = _errorLines.Contains(i + 1) ? ErrorBand : Color.Transparent });
                var typed = UI.TextInput(WidgetIds.TextBox, shown, TextPaneStyle, multiLine: true);
                // Changed by something else while it is typed in (a save that took in a change from
                // outside): the pane's own text would write over it, so it gets the new one (after
                // the box: a widget not drawn yet this frame can't be set).
                if (_typedRevision != Document.TextRevision && ElementTree.IsHot(WidgetIds.TextBox)) UI.SetWidgetText(WidgetIds.TextBox, shown);
                else if (typed != shown && Document.Typed(typed, Time.TotalTime)) FixChoice();
                _typedRevision = Document.TextRevision;
            }
        }
    }
}
