//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What the person at the editor must know of a file two write at: a change from outside was put
//  together with the edits here, or couldn't be, another version was kept beside the file, a save
//  failed, an earlier run couldn't save. The workspace shows them in every mode (Workspace.Notes.cs); each goes to
//  the log too. Editor thread only.
//

namespace NoZ.Editor;

public enum DocumentNoteKind
{
    Merged,         // put together, nothing changed by both: goes by itself
    Clash,          // put together, both changed something: the edits here hold there
    Waiting,        // not taken in; true until the document is saved or takes the file
    Kept,           // the other version was kept as a file
    Failed,         // not saved; true until it is
}

// Document is null for a file that is none of the open ones' (an earlier run's).
public sealed record DocumentNote(Document? Document, string Name, DocumentNoteKind Kind, string Text, long Added);

public static class DocumentNotes
{
    public const int MergedMilliseconds = 10_000;
    private const int Max = 12;
    private static readonly List<DocumentNote> _shown = [];

    // The oldest first.
    public static IReadOnlyList<DocumentNote> Shown => _shown;

    public static void Add(Document document, DocumentNoteKind kind, string text)
    {
        // One write often comes as several events of the watcher.
        if (_shown.Exists(n => ReferenceEquals(n.Document, document) && n.Kind == kind && n.Text == text) && kind is DocumentNoteKind.Waiting or DocumentNoteKind.Failed) return;
        if (kind is DocumentNoteKind.Merged or DocumentNoteKind.Clash) Log.Info($"{document.Name}: {text}");
        else if (kind == DocumentNoteKind.Failed) Log.Error($"{document.Name}: {text}");
        else Log.Warning($"{document.Name}: {text}");
        Settle(document);
        _shown.RemoveAll(n => ReferenceEquals(n.Document, document) && (n.Kind == DocumentNoteKind.Merged || n.Text == text));
        if (_shown.Count >= Max) _shown.RemoveAt(0);
        _shown.Add(new DocumentNote(document, document.Name, kind, text, Environment.TickCount64));
    }

    // A change put together with the edits here, with what both changed.
    public static void AddMerged(Document document, string subject, List<string> clashes)
    {
        var what = subject.Length > 0 ? $"{subject} put together with a change from outside" : "put together with a change from outside";
        if (clashes.Count == 0)
        {
            Add(document, DocumentNoteKind.Merged, what);
            return;
        }
        foreach (var clash in clashes) Log.Warning($"{document.Name}: {(subject.Length > 0 ? subject + ": " : "")}{clash}");
        var more = clashes.Count > 1 ? $" (and {clashes.Count - 1} more, see the log)" : "";
        Add(document, DocumentNoteKind.Clash, $"{what}; both changed this, yours stays: {clashes[0]}{more}");
    }

    public static void AddKept(Document document, string what, string kept) =>
        Add(document, DocumentNoteKind.Kept, $"{(what.Length > 0 ? what + " " : "")}saved over a change from outside; the other version is kept as {System.IO.Path.GetFileName(kept)}");

    // What an earlier run couldn't save.
    public static void AddUnsaved(string path, string kept)
    {
        var name = System.IO.Path.GetFileName(path);
        var text = $"couldn't be saved when the editor closed; what it was is kept beside it as {System.IO.Path.GetFileName(kept)}: put that in its place, or delete it";
        Log.Warning($"{name}: {text} ({kept})");
        if (_shown.Count < Max) _shown.Add(new DocumentNote(null, name, DocumentNoteKind.Kept, text, Environment.TickCount64));
    }

    // What was true until now of a document that was saved, or took its file in.
    public static void Settle(Document document) =>
        _shown.RemoveAll(n => ReferenceEquals(n.Document, document) && n.Kind is (DocumentNoteKind.Waiting or DocumentNoteKind.Failed));

    public static void Close(DocumentNote note) => _shown.Remove(note);
    public static void Clear() => _shown.Clear();

    // Those whose time is over, and a deleted document's.
    public static void Update()
    {
        for (var i = _shown.Count - 1; i >= 0; i--)
            if (_shown[i].Document is { IsDisposed: true } || (_shown[i].Kind == DocumentNoteKind.Merged && Environment.TickCount64 - _shown[i].Added > MergedMilliseconds))
                _shown.RemoveAt(i);
    }
}
