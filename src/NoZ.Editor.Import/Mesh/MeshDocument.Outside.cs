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
    public const string TheirsExtension = ".theirs";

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
    }

    private OutsideChanges _outside = new();
    private int _outsideSeen;       // a snapshot's
    private MeshFile? _lastRead;    // the file as last read or saved, while it doesn't read
    private (long Length, DateTime Written) _fileStamp;
    private bool _reloadWaits;

    // The editor's: something is being dragged or painted, Source mustn't change under it.
    internal Func<bool>? InHand { get; set; }

    // What the Status row says of a file that couldn't be taken in ("": nothing).
    public string OutsideNote => _meshNote.Length > 0 && _clipNote.Length > 0 ? $"{_meshNote}; {_clipNote}" : _meshNote + _clipNote;
    private string _meshNote = "";
    private string _clipNote = "";

    private static (long, DateTime) StampOf(string path)
    {
        var file = new FileInfo(path);
        return file.Exists ? (file.Length, file.LastWriteTimeUtc) : default;
    }

    protected override void OnWritten()
    {
        _fileSource = Source;
        _fileStamp = StampOf(Path);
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
            TakeInto();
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
        var stamp = StampOf(Path);
        var before = (Source, VariantParentPath, KitItemPaths, _parent, _shownFrom);
        try
        {
            Take(MeshFile.LoadShared(Path));
            var theirs = Source;
            var mine = before.Source;
            var merged = ReferenceEquals(mine, _fileSource) ? theirs : Merged(_fileSource!, mine, theirs, out var why) ?? throw new InvalidDataException(why);
            if (!ReferenceEquals(merged, theirs)) Take(merged);
            AddOutsideChange(_fileSource, theirs);
            _fileSource = theirs;
            _fileStamp = stamp;
            if (!ReferenceEquals(mine.Ragdoll, Source.Ragdoll)) RagdollRevision++;
            if (!ReferenceEquals(mine.Bones, Source.Bones) || !ReferenceEquals(mine.Sockets, Source.Sockets) || !ReferenceEquals(mine.Cameras, Source.Cameras) || !ReferenceEquals(mine.Props, Source.Props)) RigRevision++;
            SourceRevision++;
            Selection = Followed(Selection);
            _meshNote = "";
            Log.Info($"{Name}: the file was changed by another program; put together with the unsaved edits here");
            return true;
        }
        catch (Exception e) when (e is KdlException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            (Source, VariantParentPath, KitItemPaths, _parent, _shownFrom) = before;
            SourceError = null;
            _meshNote = "the file was changed by another program and doesn't fit the edits here";
            Log.Warning($"{Name}: the file was changed by another program and couldn't be put together with the unsaved edits here, which stay: {e.Message}. " +
                $"A save keeps the other version as {System.IO.Path.GetFileName(Path)}{TheirsExtension}");
            return false;
        }
    }

    // Before a save: a change of the file no reload has brought yet.
    private void TakeUnseenChange()
    {
        if (_fileSource == null || !File.Exists(Path) || StampOf(Path) == _fileStamp || TakeInto()) return;
        File.Copy(Path, Path + TheirsExtension, overwrite: true);
        Log.Warning($"{Name}: saved over another program's version, kept as {Path}{TheirsExtension}");
    }

    // Not resolved: Take does that. Null: refused, with why.
    private MeshFile? Merged(MeshFile from, MeshFile mine, MeshFile theirs, out string why)
    {
        why = "nothing here puts two edits of a mesh together";
        if (Merge == null) return null;
        var (text, clashes, refused) = Merge(from.Write(), mine.Write(), theirs.Write(), Path);
        why = refused;
        if (text == null) return null;
        foreach (var clash in clashes) Log.Warning($"{Name}: {clash}");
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
                var merged = Merged(from, mesh, to, out var why) ?? throw new InvalidDataException(why);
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

    private MeshSelection Followed(MeshSelection selection) =>
        selection.Topology.VertexCount == 0 ? selection : selection.Follow(Topology);
}
