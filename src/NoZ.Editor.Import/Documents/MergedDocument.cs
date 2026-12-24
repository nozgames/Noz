//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A document whose state is the text of its file (an effect, a level), written by another program
//  while it is open here (Document.cs "the file, which another program may write too"):
//
//    nothing unsaved      the file is taken as it is
//    unsaved edits        the two are put together (MergeTexts; the base is the text as last read or
//                         saved) and stay unsaved
//    refused, or a file   the edits here stay; a save writes them and keeps the other version
//    that doesn't read    beside it (OutsideFile)
//    a drag, or a field   the file waits until it ends (InHand)
//    being typed in
//    undo, redo           a step from before the change gets the change too: it takes back what was
//                         done here, never what the other program did
//    a save               first takes in a change of the file not seen yet
//
//  The workspace shows what happened (DocumentNotes). A mesh does the same its own way
//  (MeshDocument.Outside.cs).
//

namespace NoZ.Editor;

public abstract class MergedDocument : Document
{
    // Its state as text, what a save writes.
    protected abstract string Content { get; }
    // The file's text as Content has it; throws when it can't be read.
    protected abstract string ReadContent();
    protected abstract void SetContent(string text);
    // The file into the state, whatever it holds. False: it doesn't read.
    protected abstract bool ReadState();
    // Two edits of one text put together: what clashed (the edits here hold there); a null text: refused, why.
    protected abstract (string? Text, List<string> Clashes, string Why) MergeTexts(string from, string mine, string theirs);

    // Changes of the file by another program, shared by the document and its undo snapshots.
    private sealed class OutsideChanges
    {
        public readonly List<(string From, string To)> List = [];
        public int Snapshot;        // the most a snapshot was made after
    }

    private OutsideChanges _outside = new();
    private int _seen;              // a snapshot's: the changes it was made after
    private string? _fileText;      // the file as last read or saved (Content itself while nothing is edited)
    private bool _waits;

    // The open editor's: something is being dragged or typed, the state mustn't change under it.
    internal Func<bool>? InHand { get; set; }

    protected internal sealed override bool MergesOutsideChanges => true;

    protected void ReadFile()
    {
        RememberFile();
        var before = _fileText;
        if (!ReadState())
        {
            KnownFile = null;
            return;
        }
        _fileText = Content;
        AddChange(before, _fileText);
    }

    public sealed override void Reload()
    {
        if (_waits = InHand?.Invoke() == true) return;
        if (IsFileAsKnown()) return;
        if (IsModified && CanSave)
        {
            TakeInto();
            return;
        }
        ReadFile();
        DocumentNotes.Settle(this);
    }

    internal void TakeWaitingReload()
    {
        if (_waits && InHand?.Invoke() != true) Reload();
    }

    protected override void TakeUnseenChange()
    {
        if (_fileText != null && File.Exists(Path) && !IsFileAsKnown() && !TakeInto()) KeepOtherVersion();
    }

    protected override void OnWritten() => _fileText = Content;

    // The file into what is edited here. False: it couldn't be, nothing is changed.
    private bool TakeInto()
    {
        var known = KnownFile;
        RememberFile();
        try
        {
            var from = _fileText ?? throw new InvalidDataException("the file never read here");
            var theirs = ReadContent();
            var mine = Content;
            var clashes = new List<string>();
            var both = mine != from && theirs != from && mine != theirs;
            var text = mine == from ? theirs : mine;
            if (both)
            {
                (var merged, clashes, var why) = MergeTexts(from, mine, theirs);
                text = merged ?? throw new InvalidDataException(why);
            }
            if (text != mine) SetContent(text);
            AddChange(from, theirs);
            _fileText = theirs;
            if (both) DocumentNotes.AddMerged(this, "", clashes);
            else DocumentNotes.Settle(this);
            return true;
        }
        catch (Exception e) when (IsUnreadable(e))
        {
            KnownFile = known;
            NoteWaiting($"the file was changed from outside and couldn't be put together with the unsaved edits here, which stay: {e.Message}");
            return false;
        }
    }

    private static bool IsUnreadable(Exception e) => e is KdlException or FormatException or IOException or InvalidDataException or UnauthorizedAccessException;

    private void AddChange(string? from, string to)
    {
        if (from == null || from == to) return;
        var list = _outside.List;
        // No step lies between it and the last one: one change.
        if (list.Count > _outside.Snapshot && list[^1].To == from) list[^1] = (list[^1].From, to);
        else list.Add((from, to));
    }

    // For Clone. A snapshot being made: true, no text (copy the source's state). An undo step being
    // taken: the same when the file hasn't changed since, else the text to take; false: it doesn't
    // go with those changes, the state stays as it is.
    protected bool TakeStep(MergedDocument step, out string? text)
    {
        text = null;
        if (!ReferenceEquals(_outside, step._outside))
        {
            _outside = step._outside;
            _seen = _outside.Snapshot = _outside.List.Count;
            return true;
        }
        for (var i = step._seen; i < _outside.List.Count; i++)
        {
            text ??= step.Content;
            var (from, to) = _outside.List[i];
            if (text == from) { text = to; continue; }
            var (merged, clashes, why) = MergeTexts(from, text, to);
            if (merged == null)
            {
                Log.Warning($"{Name}: this step was made before another program changed the file and doesn't fit it any more; it changes nothing: {why}");
                return false;
            }
            foreach (var clash in clashes) Log.Warning($"{Name}: {clash}");
            text = merged;
        }
        return true;
    }
}
