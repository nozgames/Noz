//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The .mesh written by another program (an agent) while it is open here: docs/MeshFormat.md
//  "Two at one mesh".
//
//    nothing unsaved      the file is taken as it is
//    unsaved edits        the two are put together (MeshMerge; the base is the file as last read or
//                         saved) and stay unsaved
//    refused, or a file   the edits here stay as they are, the inspector's Status says so; a save
//    that doesn't read    writes them and keeps the other version beside it (<file>.theirs)
//    a drag or a stroke   the file waits until it ends (InHand)
//    undo, redo           a step from before the change gets the change too (WithOutsideChanges):
//                         it takes back what was done here, never what the other program did
//    a save               first takes in a change of the file not seen yet
//
//  The clips' .anim files, which this document writes too: MeshDocument.Clips.cs, the same way.
//
//  The selection stays on the vertices it was on (MeshSelection.Follow).
//

namespace NoZ.Editor.Graphics3D;

public partial class MeshDocument
{
    // Puts two edits of one .mesh together: base, mine, theirs and the path to the text (null:
    // refused), what clashed and why refused. It is NoZ.Editor.MeshTools' (MeshMerge.Merge), which is
    // built on this project: MeshMerge.Register sets it. Unset, a file changed under unsaved edits is refused.
    public static Func<string, string, string, string, (string? Text, List<string> Clashes, string Why)>? Merge { get; set; }

    // A change of the file by another program: the file before it and after. The list is shared by
    // the document and its undo snapshots; a snapshot knows how many it was made after.
    private sealed class OutsideChanges
    {
        public readonly List<(MeshFile From, MeshFile To)> List = [];
        public int Snapshot;        // the most a snapshot was made after
        // The clips' files (MeshDocument.Clips.cs).
        public readonly Dictionary<string, ClipFile> Clips = [];
        public readonly List<(string Clip, AnimFile From, AnimFile To)> ClipList = [];
        public int ClipSnapshot;
        // The .meta's [entity].
        public readonly List<(EntityMeta? From, EntityMeta? To)> EntityList = [];
    }

    private OutsideChanges _outside = new();
    private int _outsideSeen;       // a snapshot's
    private MeshFile? _lastRead;    // the file as last read or saved, while it doesn't read
    private bool _reloadWaits;

    // The editor's: something is being dragged or painted, Source mustn't change under it.
    internal Func<bool>? InHand { get; set; }

    // What the Status row says of a file that couldn't be taken in ("": nothing).
    public string OutsideNote => _meshNote.Length > 0 && _clipNote.Length > 0 ? $"{_meshNote}; {_clipNote}" : _meshNote + _clipNote;
    private string _meshNote = "";
    private string _clipNote = "";

    protected internal override bool MergesOutsideChanges => true;

    protected override void OnWritten()
    {
        _fileSource = Source;
        _meshNote = "";
    }

    private bool WaitsForTheHand() => _reloadWaits = InHand?.Invoke() == true;

    internal void TakeWaitingReload()
    {
        if (!(_reloadWaits || _clipsWait) || InHand?.Invoke() == true) return;
        if (_reloadWaits) Reload();     // the clips' files too
        else TakeClipFiles();
    }

    private void TakeFile()
    {
        if (IsModified && SourceError == null)
        {
            if (!IsFileAsKnown()) TakeInto();
            return;
        }
        if (SourceError == null) _lastRead = _fileSource;
        var selection = Selection;
        ReadSource();
        _meshNote = "";
        if (SourceError != null) return;
        AddOutsideChange(_lastRead, Source);
        _lastRead = null;
        Selection = Followed(selection);
    }

    // The file into what is edited here. False: it couldn't be, nothing is changed.
    private bool TakeInto()
    {
        var before = (Source, VariantParentPath, KitItemPaths, _parent, _shownFrom);
        var known = KnownFile;
        RememberFile();
        try
        {
            Take(MeshFile.LoadShared(Path));
            var theirs = Source;
            var mine = before.Source;
            var edited = !ReferenceEquals(mine, _fileSource);
            var clashes = new List<string>();
            var merged = edited ? Merged(_fileSource!, mine, theirs, out clashes, out var why) ?? throw new InvalidDataException(why) : theirs;
            if (!ReferenceEquals(merged, theirs)) Take(merged);
            AddOutsideChange(_fileSource, theirs);
            _fileSource = theirs;
            if (!ReferenceEquals(mine.Ragdoll, Source.Ragdoll)) RagdollRevision++;
            if (!ReferenceEquals(mine.Bones, Source.Bones) || !ReferenceEquals(mine.Sockets, Source.Sockets) || !ReferenceEquals(mine.Cameras, Source.Cameras) || !ReferenceEquals(mine.Props, Source.Props)) RigRevision++;
            SourceRevision++;
            Selection = Followed(Selection);
            _meshNote = "";
            if (edited) DocumentNotes.AddMerged(this, "", clashes);
            return true;
        }
        catch (Exception e) when (e is KdlException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            (Source, VariantParentPath, KitItemPaths, _parent, _shownFrom) = before;
            KnownFile = known;
            SourceError = null;
            _meshNote = "the file was changed from outside and doesn't fit the edits here";
            NoteWaiting($"the file was changed from outside and couldn't be put together with the unsaved edits here, which stay: {e.Message}");
            return false;
        }
    }

    // Before a save: a change of the file no reload has brought yet.
    protected override void TakeUnseenChange()
    {
        if (_fileSource == null || !File.Exists(Path) || IsFileAsKnown() || TakeInto()) return;
        KeepOtherVersion();
    }

    // Not resolved: Take does that. Null: refused, with why.
    private MeshFile? Merged(MeshFile from, MeshFile mine, MeshFile theirs, out List<string> clashes, out string why)
    {
        clashes = [];
        why = "nothing here puts two edits of a mesh together";
        if (Merge == null) return null;
        (var text, clashes, why) = Merge(from.Write(), mine.Write(), theirs.Write(), Path);
        if (text == null) return null;
        return MeshFile.Parse(text, Path);
    }

    private void AddOutsideChange(MeshFile? from, MeshFile to)
    {
        if (from == null || ReferenceEquals(from, to)) return;
        // No step lies between it and the last one: one change.
        if (_outside.List.Count > _outside.Snapshot) _outside.List[^1] = (_outside.List[^1].From, to);
        else _outside.List.Add((from, to));
    }

    private void ShareOutsideChanges(MeshDocument other)
    {
        if (ReferenceEquals(_outside, other._outside)) return;
        _outside = other._outside;
        _outsideSeen = _outside.Snapshot = _outside.List.Count;
        _clipsSeen = _outside.ClipSnapshot = _outside.ClipList.Count;
        _entitySeen = _outside.EntityList.Count;
    }

    // An undo step's mesh with the changes the file has had since it was made. One that doesn't go
    // with them changes nothing: the mesh stays as it is.
    private MeshFile WithOutsideChanges(MeshDocument step)
    {
        var mesh = step.Source;
        for (var i = step._outsideSeen; i < _outside.List.Count; i++)
        {
            var (from, to) = _outside.List[i];
            if (ReferenceEquals(mesh, from)) { mesh = to; continue; }
            try
            {
                var merged = Merged(from, mesh, to, out var clashes, out var why) ?? throw new InvalidDataException(why);
                foreach (var clash in clashes) Log.Warning($"{Name}: {clash}");
                mesh = MeshFile.Resolve(merged.IsKit ? merged.KeepingCovered() : merged);
            }
            catch (Exception e) when (e is KdlException or InvalidDataException)
            {
                Log.Warning($"{Name}: this step was made before another program changed the file and doesn't fit it any more; the mesh stays as it is: {e.Message}");
                return Source;
            }
        }
        return mesh;
    }

    // ---- the .meta's [entity] ----
    //
    // Not watched: a save looks at it. Not changed here, the file's sections stay as they are;
    // else the two are put together key by key (EntityMeta.Merge).

    private EntityMeta? _entityRead;        // as last read or saved
    private int _entitySeen;                // a snapshot's
    private (EntityMeta? Theirs, bool Changed)? _entitySaving;

    private void SaveEntity(PropertySet meta)
    {
        EntityMeta? theirs;
        try { theirs = EntityMeta.FromMeta(meta); }
        catch (FormatException e)
        {
            if (EntityMeta.Same(Entity, _entityRead)) return;
            DocumentNotes.AddKept(this, $"[entity] doesn't read ({e.Message}):", OutsideFile.Keep(Path + ".meta"));
            theirs = _entityRead;
        }
        var changed = !EntityMeta.Same(theirs, _entityRead);
        if (EntityMeta.Same(Entity, _entityRead))
        {
            if (changed) Entity = theirs?.Clone();
        }
        else
        {
            if (changed)
            {
                var clashes = new List<string>();
                Entity = EntityMeta.Merge(_entityRead, Entity, theirs, clashes)?.Clone();
                DocumentNotes.AddMerged(this, "[entity]", clashes);
            }
            if (Entity != null) Entity.WriteTo(meta);
            else EntityMeta.RemoveFrom(meta);
        }
        _entitySaving = (theirs, changed);
    }

    protected override void OnMetadataWritten()
    {
        if (_entitySaving is not { } saved) return;
        if (saved.Changed) _outside.EntityList.Add((_entityRead, saved.Theirs));
        _entityRead = Entity?.Clone();
        _entitySaving = null;
    }

    // An undo step's with the changes the file has had since it was made.
    private EntityMeta? WithEntityChanges(MeshDocument step)
    {
        var entity = step.Entity;
        for (var i = step._entitySeen; i < _outside.EntityList.Count; i++)
            entity = EntityMeta.Merge(_outside.EntityList[i].From, entity, _outside.EntityList[i].To, []);
        return entity?.Clone();
    }

    private MeshSelection Followed(MeshSelection selection) =>
        selection.Topology.VertexCount == 0 ? selection : selection.Follow(Topology);
}
