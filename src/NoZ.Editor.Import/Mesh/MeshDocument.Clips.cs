//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The clips' .anim files as edited here: each clip's edits, loop flag, root speed and direction
//  (set here, else the file's own), and their save, which writes only those into the file.
//
//  Another program may write a clip's file meanwhile (docs/MeshFormat.md "Two at one mesh"). From
//  a clip's first change here on the document knows its file as last read or saved (ClipFile), and:
//
//    the file changes    what was set here is put together with it (MergeClip, by bone and key;
//                        the base is the file as known) and stays unsaved; what was saved before
//                        follows the file
//    a save              does that first, so it never writes over a key it hasn't seen
//    it doesn't read     what was set here stays, the inspector's Status says so; a save writes it
//                        and keeps the other version beside it (<clip>.anim.theirs)
//    it is gone          a save writes it again when something was changed here
//    a drag              the file waits until it ends (InHand)
//    undo, redo          a step gets the changes the file has had since (TakeClipsOf): it takes
//                        back what was done here, saved or not, never what the other program did
//

namespace NoZ.Editor.Graphics3D;

public partial class MeshDocument
{
    // Puts two edits of one clip together: base, mine and theirs to the clip (null: refused), what
    // clashed and why refused. NoZ.Editor.MeshTools' (AnimMerge), set with Merge by MeshMerge.Register.
    public static Func<AnimFile, AnimFile, AnimFile, (AnimFile? Merged, List<string> Clashes, string Why)>? MergeClip { get; set; }

    // Clip name -> its edits as edited (immutable; the dictionary is replaced, never changed).
    private Dictionary<string, AnimEdits> _clipEdits = [];
    // Clip name -> its loop flag as set here (the inspector's loop button; replaced, never changed).
    private Dictionary<string, bool> _clipLoops = [];
    // Clip name -> its root_speed as set here (the inspector's Ground row; replaced, never changed).
    private Dictionary<string, float> _clipRootSpeeds = [];
    // Clip name -> its direction as set here (the Ground row; null: taken out).
    private Dictionary<string, AnimDirection?> _clipDirections = [];
    // Bumped when the edits or a loop flag change (both change what a clip evaluates to).
    public int ClipEditsRevision { get; private set; }

    // A clip's file as last read or saved here. Shared by the document and its undo snapshots.
    private sealed class ClipFile
    {
        public required string Path;
        public required string? Text;       // null: not there yet (a new layer)
        public required AnimFile File;
        public required AnimFile First;     // as it was before anything was set here
    }

    // What the editor sets of a clip.
    private readonly record struct ClipValues(AnimEdits Edits, bool Loop, float RootSpeed, AnimDirection? Direction)
    {
        public static ClipValues Of(AnimFile file) => new(file.Edits, file.Loop == true, file.RootSpeed, file.Direction);

        public bool SameSpeed(float speed) => MathF.Abs(RootSpeed - speed) <= 1e-5f;
        public bool SameAs(ClipValues other) =>
            Loop == other.Loop && Direction == other.Direction && SameSpeed(other.RootSpeed) && Edits.SameAs(other.Edits);

        // The file with these: what is the same stays as the file says it.
        public AnimFile Onto(AnimFile file)
        {
            var clip = file.Copy();
            clip.Edits = Edits;
            if (Loop != (file.Loop == true)) clip.Loop = Loop;
            if (!SameSpeed(file.RootSpeed)) clip.RootSpeed = RootSpeed;
            clip.Direction = Direction;
            return clip;
        }
    }

    private int _clipsSeen;         // a snapshot's: the changes of the clips' files it was made after
    private bool _clipsWait;

    // A clip's edits as edited (null: not edited here, the file's own).
    public AnimEdits? ClipEdits(string clip) => _clipEdits.TryGetValue(clip, out var edits) ? edits : null;

    // A clip's edits changed (the caller records the undo step first). from: the clip they were
    // made from as it was read, where that may be older than the file (the pose's); a change of
    // the file since is put together with them.
    public void SetClipEdits(string clip, AnimEdits edits, AnimFile? from = null)
    {
        var known = KnownClip(clip, from);
        if (known != null && from != null && !_clipEdits.ContainsKey(clip) && MeshFile.SamePath(from.File, known.Path) &&
            (from.FileEdits ?? from.Edits) is var was && !was.SameAs(known.File.Edits))
        {
            var theirs = ClipValues.Of(known.File);
            if (MergedClip(clip, (theirs with { Edits = was }).Onto(known.File), theirs with { Edits = edits }, known.File, out var clashes, out _) is { } merged)
            {
                LogClashes(clip, clashes);
                edits = merged.Edits;
            }
        }
        _clipEdits = new Dictionary<string, AnimEdits>(_clipEdits) { [clip] = edits };
        ClipEditsRevision++;
    }

    // A clip's loop flag as set here (null: not set here, the file's own).
    public bool? ClipLoop(string clip) => _clipLoops.TryGetValue(clip, out var loop) ? loop : null;

    // A clip's loop flag changed (the caller records the undo step first).
    public void SetClipLoop(string clip, bool loop)
    {
        KnownClip(clip);
        _clipLoops = new Dictionary<string, bool>(_clipLoops) { [clip] = loop };
        ClipEditsRevision++;
    }

    // A clip's root_speed as set here (null: not set here, the file's own).
    public float? ClipRootSpeed(string clip) => _clipRootSpeeds.TryGetValue(clip, out var speed) ? speed : null;

    // A clip's root_speed changed (the caller records the undo step first).
    public void SetClipRootSpeed(string clip, float speed)
    {
        KnownClip(clip);
        _clipRootSpeeds = new Dictionary<string, float>(_clipRootSpeeds) { [clip] = speed };
        ClipEditsRevision++;
    }

    // A clip's direction as set here: (false, _) not set here, the file's own.
    public (bool Set, AnimDirection? Direction) ClipDirection(string clip) =>
        _clipDirections.TryGetValue(clip, out var direction) ? (true, direction) : (false, null);

    // A clip's direction changed (the caller records the undo step first).
    public void SetClipDirection(string clip, AnimDirection? direction)
    {
        KnownClip(clip);
        _clipDirections = new Dictionary<string, AnimDirection?>(_clipDirections) { [clip] = direction };
        ClipEditsRevision++;
    }

    // The document whose clips these are, which keeps their loop flags and saves them: this one,
    // or a variant's (a kit's, an item's) parent's (OpenParentDocument), up the parents to the
    // mesh that lists the clips. Null when a parent's document isn't in the project.
    public MeshDocument? ClipOwner()
    {
        var document = this;
        for (var depth = 0; depth < 8 && document.VariantParentPath != null; depth++)
        {
            var next = document.OpenParentDocument;
            if (next == null || next.IsDisposed || ReferenceEquals(next, document)) return null;
            document = next;
        }
        return document;
    }

    // The clips whose edits or loop flag differ from their files' as known here (what a save
    // writes), with the text it writes: only the `edits` section and the header's `loop`,
    // `root_speed` and `direction` change. A loop set off on a file that doesn't say (taken as not
    // looping) changes nothing.
    public List<(string Clip, string Path, string Text)> ChangedClipFiles()
    {
        var changed = new List<(string, string, string)>();
        // And a variant's layers not on disk yet (made, then every edit taken away: an empty one).
        var names = _clipEdits.Keys.Concat(_clipLoops.Keys).Concat(_clipRootSpeeds.Keys).Concat(_clipDirections.Keys).Concat(Source.IsResolvedVariant
            ? Source.Clips.Where(c => c.Base != null && !File.Exists(Source.ClipPath(c))).Select(c => c.Name) : []).Distinct();
        foreach (var name in names)
        {
            if (OwnClip(name) is not { } reference || KnownClip(name) is not { } known) continue;
            var path = Source.ClipPath(reference);
            var file = known.File;
            var values = ValuesOf(name, file);
            // A layer not on disk yet: a new file, the parent clip's fps and the edits.
            if (known.Text == null || (reference.Base != null && !File.Exists(path)))
            {
                changed.Add((name, path, AnimFile.LayerText(file.Fps, values.Edits)));
                continue;
            }
            var next = known.Text;
            // A layer loops as its parent clip does: its file never gets a loop line.
            if (reference.Base == null)
            {
                if (values.Loop != (file.Loop == true)) next = AnimFile.WithLoop(next, values.Loop, path);
                if (!values.SameSpeed(file.RootSpeed)) next = AnimFile.WithRootSpeed(next, values.RootSpeed, path);
                if (values.Direction != file.Direction) next = AnimFile.WithDirection(next, values.Direction, path);
            }
            if (!file.Edits.SameAs(values.Edits)) next = AnimFile.WithEdits(next, values.Edits, path);
            if (!ReferenceEquals(next, known.Text)) changed.Add((name, path, next));
        }
        return changed;
    }

    private void SaveClipFiles()
    {
        var unread = TakeClipFiles();
        foreach (var (clip, path, text) in ChangedClipFiles())
        {
            if (unread.Remove(clip))
            {
                DocumentNotes.AddKept(this, $"clip {clip}", OutsideFile.Keep(path));
            }
            if (System.IO.Path.GetDirectoryName(path) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
            File.WriteAllBytes(path, Utf8.GetBytes(text));
            var known = _outside.Clips[clip];
            (known.Path, known.Text, known.File) = (path, text, AnimFile.Parse(text, path));
            Log.Info($"{Name}: saved clip `{clip}` ({path})");
        }
        if (unread.Count == 0) _clipNote = "";
    }

    // ---- the files ----

    // A clip whose file this document writes (a variant: its own; its parent's are its
    // document's to save).
    private MeshClipRef? OwnClip(string name) =>
        Source.Clips.Find(c => c.Name == name) is { } reference && (!Source.IsResolvedVariant || reference.Own) ? reference : null;

    private static bool IsUnreadable(Exception e) => e is KdlException or IOException or UnauthorizedAccessException or InvalidDataException;

    // A layer not on disk yet reads as one without edits, at its parent clip's fps.
    private (string? Text, AnimFile File) ReadClip(MeshClipRef reference, string path)
    {
        if (reference.Base is { } over && !File.Exists(path))
        {
            var fps = 30f;
            try { fps = AnimFile.Load(Source.ClipPath(over)).Fps; }
            catch (Exception e) when (IsUnreadable(e)) { }
            return (null, new AnimFile { File = path, Fps = fps });
        }
        var text = Utf8.GetString(StripBom(File.ReadAllBytes(path)));
        return (text, AnimFile.Parse(text, path));
    }

    // The clip's file as known here, read the first time it is asked for (null: not this
    // document's clip, or it doesn't read). It doesn't read and `from` is that clip: as it was then.
    private ClipFile? KnownClip(string name, AnimFile? from = null)
    {
        if (OwnClip(name) is not { } reference) return null;
        if (_outside.Clips.TryGetValue(name, out var known)) return known;
        var path = Source.ClipPath(reference);
        string? text;
        AnimFile file;
        try { (text, file) = ReadClip(reference, path); }
        catch (Exception e) when (IsUnreadable(e))
        {
            if (from == null || !MeshFile.SamePath(from.File, path))
            {
                Log.Error($"{Name}: clip `{name}` doesn't read, what is set on it can't be saved: {e.Message}");
                return null;
            }
            file = reference.Base != null ? new AnimFile { File = path, Fps = from.Fps, Edits = from.FileEdits ?? from.Edits } : from;
            text = file.Write();
        }
        return _outside.Clips[name] = new ClipFile { Path = path, Text = text, File = file, First = file };
    }

    // A layer made anew over a file left from an earlier one: that file is what a save replaces.
    private void ReadClipFileAgain(string name)
    {
        if (!_outside.Clips.TryGetValue(name, out var known) || OwnClip(name) is not { } reference) return;
        var path = Source.ClipPath(reference);
        try { (known.Path, (known.Text, known.File)) = (path, ReadClip(reference, path)); }
        catch (Exception e) when (IsUnreadable(e)) { }
    }

    // A clip's file changed on disk (a dependency's change).
    private void TakeClipFile(string path)
    {
        foreach (var known in _outside.Clips.Values)
            if (MeshFile.SamePath(known.Path, path))
            {
                if (InHand?.Invoke() == true) _clipsWait = true;
                else TakeClipFiles();
                return;
            }
    }

    // The files of the clips changed here as they are now, into what is set here. The clips whose
    // file couldn't be taken in.
    private HashSet<string> TakeClipFiles()
    {
        _clipsWait = false;
        _clipNote = "";
        var unread = new HashSet<string>();
        foreach (var (name, known) in _outside.Clips)
        {
            if (OwnClip(name) is not { } reference) continue;
            var path = Source.ClipPath(reference);
            if (!File.Exists(path))
            {
                if (known.Text != null && !ValuesOf(name, known.File).SameAs(ClipValues.Of(known.File)))
                    Log.Warning($"{Name}: the file of clip `{name}` was taken away by another program; a save writes it again with what was changed here");
                continue;
            }
            var why = "";
            try
            {
                var (text, theirs) = ReadClip(reference, path);
                if (text == known.Text && MeshFile.SamePath(path, known.Path)) continue;
                var mine = ValuesOf(name, known.File);
                var changed = !mine.SameAs(ClipValues.Of(known.File));
                if (MergedClip(name, known.File, mine, theirs, out var clashes, out why) is { } merged)
                {
                    AddClipChange(name, known.File, theirs);
                    (known.Path, known.Text, known.File) = (path, text, theirs);
                    SetClipValues(name, ClipValues.Of(merged));
                    if (changed) DocumentNotes.AddMerged(this, $"clip {name}", clashes);
                    continue;
                }
            }
            catch (Exception e) when (IsUnreadable(e)) { why = e.Message; }
            unread.Add(name);
            _clipNote = $"clip {name} was changed from outside and doesn't fit the edits here";
            DocumentNotes.Add(this, DocumentNoteKind.Waiting, $"clip {name} was changed from outside and couldn't be put together with the edits here, which stay: {why}. " +
                $"A save of them keeps the other version as {System.IO.Path.GetFileName(path)}{OutsideFile.Extension}");
        }
        return unread;
    }

    // Null: refused, with why.
    private AnimFile? MergedClip(string name, AnimFile from, ClipValues mine, AnimFile theirs, out List<string> clashes, out string why)
    {
        clashes = [];
        why = "";
        if (mine.SameAs(ClipValues.Of(from))) return theirs;
        why = "nothing here puts two edits of a clip together";
        if (MergeClip == null) return null;
        (var merged, clashes, why) = MergeClip(from, mine.Onto(from), theirs);
        return merged;
    }

    private void LogClashes(string name, List<string> clashes)
    {
        foreach (var clash in clashes) Log.Warning($"{Name}: clip {name}: {clash}");
    }

    private void AddClipChange(string name, AnimFile from, AnimFile to)
    {
        var list = _outside.ClipList;
        // No step and no save lies between it and the last one: one change.
        if (list.Count > _outside.ClipSnapshot && list[^1].Clip == name && ReferenceEquals(list[^1].To, from)) list[^1] = (name, list[^1].From, to);
        else list.Add((name, from, to));
    }

    // ---- what is set here ----

    // A clip's values here: what was set, else the file's.
    private ClipValues ValuesOf(string name, AnimFile file)
    {
        var values = ClipValues.Of(file);
        if (_clipEdits.TryGetValue(name, out var edits)) values = values with { Edits = edits };
        if (_clipLoops.TryGetValue(name, out var loop)) values = values with { Loop = loop };
        if (_clipRootSpeeds.TryGetValue(name, out var speed)) values = values with { RootSpeed = speed };
        if (_clipDirections.TryGetValue(name, out var direction)) values = values with { Direction = direction };
        return values;
    }

    // Those of a clip's values that are set here take these.
    private void SetClipValues(string name, ClipValues values)
    {
        if (_clipEdits.TryGetValue(name, out var edits) && !edits.SameAs(values.Edits)) _clipEdits = new(_clipEdits) { [name] = values.Edits };
        if (_clipLoops.TryGetValue(name, out var loop) && loop != values.Loop) _clipLoops = new(_clipLoops) { [name] = values.Loop };
        if (_clipRootSpeeds.TryGetValue(name, out var speed) && speed != values.RootSpeed) _clipRootSpeeds = new(_clipRootSpeeds) { [name] = values.RootSpeed };
        if (_clipDirections.TryGetValue(name, out var direction) && direction != values.Direction) _clipDirections = new(_clipDirections) { [name] = values.Direction };
        ClipEditsRevision++;
    }

    // Another document's clips as set there (Clone). step: an undo step's, which get what the files
    // have been changed to since; what wasn't set yet then is the file's before anything was,
    // which a save since may have changed.
    private void TakeClipsOf(MeshDocument other, bool step)
    {
        var before = (_clipEdits, _clipLoops, _clipRootSpeeds, _clipDirections);
        (_clipEdits, _clipLoops, _clipRootSpeeds, _clipDirections) = (other._clipEdits, other._clipLoops, other._clipRootSpeeds, other._clipDirections);
        if (step)
            foreach (var (name, known) in _outside.Clips)
            {
                if (OwnClip(name) == null) continue;
                SetClipValues(name, WithClipChanges(name, ValuesOf(name, known.File), other._clipsSeen, log: true));
                var unset = WithClipChanges(name, ClipValues.Of(known.First), 0, log: false);
                var now = ClipValues.Of(known.File);
                if (!_clipEdits.ContainsKey(name) && !unset.Edits.SameAs(now.Edits)) _clipEdits = new(_clipEdits) { [name] = unset.Edits };
                if (!_clipLoops.ContainsKey(name) && unset.Loop != now.Loop) _clipLoops = new(_clipLoops) { [name] = unset.Loop };
                if (!_clipRootSpeeds.ContainsKey(name) && !unset.SameSpeed(now.RootSpeed)) _clipRootSpeeds = new(_clipRootSpeeds) { [name] = unset.RootSpeed };
                if (!_clipDirections.ContainsKey(name) && unset.Direction != now.Direction) _clipDirections = new(_clipDirections) { [name] = unset.Direction };
            }
        if (!ReferenceEquals(before._clipEdits, _clipEdits) || !ReferenceEquals(before._clipLoops, _clipLoops) ||
            !ReferenceEquals(before._clipRootSpeeds, _clipRootSpeeds) || !ReferenceEquals(before._clipDirections, _clipDirections))
            ClipEditsRevision++;
    }

    // Values with the changes another program made to the clip's file from the `seen`th on.
    private ClipValues WithClipChanges(string name, ClipValues values, int seen, bool log)
    {
        for (var i = seen; i < _outside.ClipList.Count; i++)
        {
            var (clip, from, to) = _outside.ClipList[i];
            if (clip != name || MergedClip(name, from, values, to, out var clashes, out _) is not { } merged) continue;
            if (log) LogClashes(name, clashes);
            values = ClipValues.Of(merged);
        }
        return values;
    }
}
