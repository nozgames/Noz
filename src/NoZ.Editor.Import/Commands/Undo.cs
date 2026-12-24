//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ.Editor;

internal class UndoStack
{
    private struct UndoItem
    {
        public Document Doc;
        public Document Snapshot;
        public int GroupId;
        public bool Modifies;   // false: editor state only (a selection), the document isn't changed by it
    }

    private readonly List<UndoItem> _undoItems;
    private readonly List<UndoItem> _redoItems;
    private readonly int _maxItems;

    public bool CanUndo => _undoItems.Count > 0;
    public bool CanRedo => _redoItems.Count > 0;

    public UndoStack(int maxItems)
    {
        _maxItems = maxItems;
        _undoItems = new List<UndoItem>(maxItems);
        _redoItems = new List<UndoItem>(maxItems);
    }

    public void Record(Document doc, int groupId, bool modifies = true)
    {
        // The oldest steps make room, but never part of the group being recorded: a group larger
        // than the stack (e.g. arranging a whole collection) stays one whole undo step.
        while (_undoItems.Count >= _maxItems && (groupId == -1 || _undoItems[0].GroupId != groupId))
        {
            _undoItems[0].Snapshot.Dispose();
            _undoItems.RemoveAt(0);
        }

        _undoItems.Add(new UndoItem
        {
            Doc = doc,
            Snapshot = Undo.CloneDocument(doc),
            GroupId = groupId,
            Modifies = modifies
        });

        if (modifies) doc.IncrementVersion();
        ClearRedo();
    }

    public bool DoUndo(List<Document> pendingCallbacks)
    {
        if (_undoItems.Count == 0)
            return false;

        var lastItem = _undoItems[^1];
        var groupId = lastItem.GroupId;

        while (_undoItems.Count > 0)
        {
            var item = _undoItems[^1];
            if (groupId != -1 && item.GroupId != groupId)
                break;

            var currentState = Undo.CloneDocument(item.Doc);
            Undo.RestoreDocument(item.Doc, item.Snapshot);

            if (_redoItems.Count >= _maxItems)
            {
                _redoItems[0].Snapshot.Dispose();
                _redoItems.RemoveAt(0);
            }

            _redoItems.Add(new UndoItem
            {
                Doc = item.Doc,
                Snapshot = currentState,
                GroupId = item.GroupId,
                Modifies = item.Modifies
            });

            if (item.Modifies) item.Doc.IncrementVersion();
            pendingCallbacks.Add(item.Doc);

            var itemGroupId = item.GroupId;
            item.Snapshot.Dispose();
            _undoItems.RemoveAt(_undoItems.Count - 1);

            if (itemGroupId == -1)
                break;
        }

        return true;
    }

    public bool DoRedo(List<Document> pendingCallbacks)
    {
        if (_redoItems.Count == 0)
            return false;

        var lastItem = _redoItems[^1];
        var groupId = lastItem.GroupId;

        while (_redoItems.Count > 0)
        {
            var item = _redoItems[^1];
            if (groupId != -1 && item.GroupId != groupId)
                break;

            var currentState = Undo.CloneDocument(item.Doc);
            Undo.RestoreDocument(item.Doc, item.Snapshot);

            if (_undoItems.Count >= _maxItems)
            {
                _undoItems[0].Snapshot.Dispose();
                _undoItems.RemoveAt(0);
            }

            _undoItems.Add(new UndoItem
            {
                Doc = item.Doc,
                Snapshot = currentState,
                GroupId = item.GroupId,
                Modifies = item.Modifies
            });

            if (item.Modifies) item.Doc.IncrementVersion();
            pendingCallbacks.Add(item.Doc);

            var itemGroupId = item.GroupId;
            item.Snapshot.Dispose();
            _redoItems.RemoveAt(_redoItems.Count - 1);

            if (itemGroupId == -1)
                break;
        }

        return true;
    }

    public void Cancel(List<Document> pendingCallbacks)
    {
        if (_undoItems.Count == 0)
            return;

        var lastItem = _undoItems[^1];
        var groupId = lastItem.GroupId;

        while (_undoItems.Count > 0)
        {
            var item = _undoItems[^1];
            if (groupId != -1 && item.GroupId != groupId)
                break;

            Undo.RestoreDocument(item.Doc, item.Snapshot);

            if (item.Modifies) item.Doc.IncrementVersion();
            pendingCallbacks.Add(item.Doc);

            var itemGroupId = item.GroupId;
            item.Snapshot.Dispose();
            _undoItems.RemoveAt(_undoItems.Count - 1);

            if (itemGroupId == -1)
                break;
        }
    }

    public void RemoveDocument(Document doc)
    {
        for (var i = _undoItems.Count - 1; i >= 0; i--)
        {
            if (_undoItems[i].Doc == doc)
            {
                _undoItems[i].Snapshot.Dispose();
                _undoItems.RemoveAt(i);
            }
        }

        for (var i = _redoItems.Count - 1; i >= 0; i--)
        {
            if (_redoItems[i].Doc == doc)
            {
                _redoItems[i].Snapshot.Dispose();
                _redoItems.RemoveAt(i);
            }
        }
    }

    public void Clear()
    {
        foreach (var item in _undoItems)
            item.Snapshot.Dispose();
        _undoItems.Clear();
        ClearRedo();
    }

    private void ClearRedo()
    {
        foreach (var item in _redoItems)
            item.Snapshot.Dispose();
        _redoItems.Clear();
    }
}

public static class Undo
{
    private const int MaxDocumentUndo = 64;
    private const int MaxWorkspaceUndo = 128;

    private static readonly UndoStack _workspaceStack = new(MaxWorkspaceUndo);
    private static readonly List<Document> _pendingCallbacks = new(16);
    private static int _nextGroupId = 1;
    private static int _currentGroupId = -1;
    private static UndoStack? _lastRecordStack;

    // Whose steps are undone: the document open in an editor, null in the workspace. And what is
    // told of a step taken back once the documents have been. Both are the editor's (Workspace.Init).
    public static Func<Document?>? EditedDocument { get; set; }
    public static Action? Undone { get; set; }
    private static Document? Edited => EditedDocument?.Invoke();

    public static bool CanUndo => ActiveStack.CanUndo;
    public static bool CanRedo => ActiveStack.CanRedo;

    public static void BeginGroup()
    {
        _currentGroupId = _nextGroupId++;
    }

    public static void EndGroup()
    {
        _currentGroupId = -1;
    }

    public static void Record(Document doc)
    {
        UndoStack stack;
        if (_currentGroupId != -1)
        {
            // Groups stay together on one stack
            if (Edited is { } edited)
                stack = edited.UndoHistory;
            else
                stack = _workspaceStack;
        }
        else if (doc.IsEditing)
            stack = doc.UndoHistory;
        else
            stack = _workspaceStack;

        stack.Record(doc, _currentGroupId);
        _lastRecordStack = stack;
    }

    // A step on another document than the one being edited (a mesh variant's loop button sets its
    // parent's clip flag), kept on `editing`'s stack: the undo in the editor where it was made
    // takes it back, and `doc` (not `editing`) is the one marked modified.
    public static void RecordOn(Document editing, Document doc)
    {
        if (ReferenceEquals(editing, doc) || !editing.IsEditing || _currentGroupId != -1)
        {
            Record(doc);
            return;
        }
        editing.UndoHistory.Record(doc, -1);
        _lastRecordStack = editing.UndoHistory;
    }

    // A step of editor state kept in the document but not saved with it (a mesh's selection, as
    // Blender's undo has selection steps): undone and redone like any step, but it doesn't
    // change the document's version, so it never marks it modified or makes it save.
    public static void RecordState(Document doc)
    {
        var stack = _currentGroupId != -1 && Edited is { } edited ? edited.UndoHistory
            : doc.IsEditing ? doc.UndoHistory : _workspaceStack;
        stack.Record(doc, _currentGroupId, modifies: false);
        _lastRecordStack = stack;
    }

    public static bool DoUndo()
    {
        var result = ActiveStack.DoUndo(_pendingCallbacks);
        if (result)
            CallPendingCallbacks();
        return result;
    }

    public static bool DoRedo()
    {
        var result = ActiveStack.DoRedo(_pendingCallbacks);
        if (result)
            CallPendingCallbacks();
        return result;
    }

    public static void Cancel()
    {
        // Cancel routes to whichever stack the last Record() went to
        var stack = _lastRecordStack;
        if (stack == null)
            return;

        stack.Cancel(_pendingCallbacks);
        CallPendingCallbacks();
        _lastRecordStack = null;
    }

    public static void RemoveDocument(Document doc)
    {
        _workspaceStack.RemoveDocument(doc);
        doc.UndoHistory.Clear();
    }

    public static void Clear()
    {
        _workspaceStack.Clear();
        _pendingCallbacks.Clear();
        _currentGroupId = -1;
        _nextGroupId = 1;
        _lastRecordStack = null;
    }

    private static UndoStack ActiveStack => Edited?.UndoHistory ?? _workspaceStack;

    private static void CallPendingCallbacks()
    {
        foreach (var doc in _pendingCallbacks)
            doc.OnUndoRedo();

        Undone?.Invoke();
        _pendingCallbacks.Clear();
    }

    internal static Document CloneDocument(Document source)
    {
        var clone = (Document)Activator.CreateInstance(source.GetType())!;
        clone.Def = source.Def;
        clone.Name = source.Name;
        clone.Path = source.Path;
        clone.Position = source.Position;
        clone.SavedPosition = source.SavedPosition;
        clone.Bounds = source.Bounds;
        clone.Clone(source);
        return clone;
    }

    internal static void RestoreDocument(Document target, Document snapshot)
    {
        var wasEditing = target.IsEditing;
        target.Position = snapshot.Position;
        target.SavedPosition = snapshot.SavedPosition;
        target.Bounds = snapshot.Bounds;
        target.Name = snapshot.Name;
        target.Path = snapshot.Path;
        target.Clone(snapshot);
        target.IsEditing = wasEditing;
    }
}
