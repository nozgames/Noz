//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What happened to a file two write at (DocumentNotes), a line each along the bottom of the
//  window, the same place in the workspace and in every editor (it covers nothing). A change simply put together goes by
//  itself; the others stay until closed or no longer true.
//

namespace NoZ.Editor;

public static partial class Workspace
{
    private static partial class NoteIds
    {
        public static partial WidgetId Close { get; }
    }

    private static class NoteStyle
    {
        public const int Shown = 5;
        public static readonly ContainerStyle Column = new() { Height = Size.Fit, Background = EditorStyle.Palette.Popup };
        public static readonly ContainerStyle Row = new() { Height = Size.Fit, Padding = EdgeInsets.Symmetric(1f, 8f), Spacing = 6f };
        public static readonly TextStyle Text = EditorStyle.Text.Primary with { Overflow = TextOverflow.Wrap };
        public static readonly TextStyle Failed = Text with { Color = EditorStyle.ErrorColor };
        public static readonly TextStyle Name = EditorStyle.Text.Primary with { Color = EditorStyle.Palette.SecondaryText };
    }

    private static void NotesUI()
    {
        DocumentNotes.Update();
        var notes = DocumentNotes.Shown;
        if (notes.Count == 0) return;
        DocumentNote? closed = null;
        using (UI.BeginColumn(NoteStyle.Column))
            for (var i = Math.Max(0, notes.Count - NoteStyle.Shown); i < notes.Count; i++)
                using (UI.BeginRow(NoteStyle.Row))
                {
                    UI.Text(notes[i].Document.Name, NoteStyle.Name);
                    using (UI.BeginFlex()) UI.Text(notes[i].Text, notes[i].Kind == DocumentNoteKind.Failed ? NoteStyle.Failed : NoteStyle.Text);
                    if (UI.Button(NoteIds.Close + i, EditorAssets.Sprites.IconClose, EditorStyle.Button.IconOnly)) closed = notes[i];
                }
        if (closed != null) DocumentNotes.Close(closed);
    }
}
