//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Edits that are not saved yet, a folder a mesh under .noz/art/drafts, so that nothing is lost when
//  the program ends or is built anew:
//
//      path.txt     the .mesh
//      base.mesh    its text as it was read (or saved) last
//      0.mesh ...   as it was before the first edit, and after each call; the highest is what it is now
//      1.steps ...  that call's steps, a line each
//      failed.txt   the steps of the last call, when it failed and so left nothing to take back
//
//  A clip's (`clip`) the same with .anim, and beside each text what made it:
//
//      1.json ...   the mesh, the clip's name and the steps of that call
//
//      saved.txt    the last one that is in the file
//
//  Another program may write the file at any time. What it wrote is put together with the draft
//  before an edit and before a save (a mesh's by MeshMerge, a clip's steps done again on it), or the call
//  says why it can't be.
//

using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed class Draft(string folder, string path)
{
    private const int Kept = 40;
    public readonly string Path = path;

    private readonly string _kind = System.IO.Path.GetExtension(path);
    public bool IsClip => _kind.Equals(AnimFile.Extension, StringComparison.OrdinalIgnoreCase);
    private string Base => System.IO.Path.Combine(folder, "base" + _kind);
    private string At(int n) => System.IO.Path.Combine(folder, n + _kind);
    private string RecipeOf(int n) => System.IO.Path.Combine(folder, $"{n}.json");
    private string StepsOf(int n) => System.IO.Path.Combine(folder, $"{n}.steps");
    private string NamedOf(int n) => System.IO.Path.Combine(folder, $"{n}.last");
    private string SeenFile => System.IO.Path.Combine(folder, "seen.txt");      // the file as this tool last knew it
    private string FailedFile => System.IO.Path.Combine(folder, "failed.txt");
    private string SavedFile => System.IO.Path.Combine(folder, "saved.txt");
    private int SavedLast => File.Exists(SavedFile) && int.TryParse(File.ReadAllText(SavedFile), out var n) ? n : 0;
    // A new clip has no file yet.
    private string Disk => IsClip && !File.Exists(Path) ? "" : File.ReadAllText(Path);

    public int Last => !Directory.Exists(folder) ? -1 : Directory.EnumerateFiles(folder, "*" + _kind)
        .Select(f => int.TryParse(System.IO.Path.GetFileNameWithoutExtension(f), out var n) ? n : -1).DefaultIfEmpty(-1).Max();
    public int First => Directory.EnumerateFiles(folder, "*" + _kind)
        .Select(f => int.TryParse(System.IO.Path.GetFileNameWithoutExtension(f), out var n) ? n : int.MaxValue).DefaultIfEmpty(0).Min();

    // The file that has it as it is meant to be.
    public string Current => IsUnsaved ? At(Last) : Path;
    // What made it as it is now.
    public JsonObject? Recipe => Last is > 0 and var n && File.Exists(RecipeOf(n)) ? JsonNode.Parse(File.ReadAllText(RecipeOf(n)))!.AsObject() : null;

    // The mesh as it is meant to be, null when the file is that.
    public string? Unsaved => Last is >= 0 and var n && File.ReadAllText(At(n)) is var now && now != File.ReadAllText(Base) ? now : null;
    // The same without a word of it: two of another length are not read.
    public bool IsUnsaved => Last is >= 0 and var n && (new FileInfo(At(n)).Length != new FileInfo(Base).Length || Unsaved != null);

    // Takes up the file as it is now. Answers with what the two of us both changed.
    public List<string> Follow()
    {
        var disk = File.ReadAllText(Path);
        if (Last < 0) { Start(disk); return []; }
        var known = File.ReadAllText(Base);
        if (disk == known) return [];
        if (Unsaved is not { } mine) { Start(disk); return []; }
        var merged = MeshMerge.Merge(known, mine, disk, Path);
        if (merged.Text == null)
            throw new ArtException($"{System.IO.Path.GetFileName(Path)} was written by somebody else since, and the two can't be put together: {merged.Why}. Nothing is written. `compare {Name} with=file` shows the two; `edit {Name} undo=all` drops yours");
        // From here on it is one call: what came before was made on another file.
        var steps = Enumerable.Range(First, Last - First + 1).SelectMany(Steps).ToArray();
        Start(disk);
        Push(merged.Text, steps);
        return merged.Clashes;
    }

    // The same of a clip: what is not saved yet is done again on what somebody else wrote. again: a text, the
    // file's and a call's recipe to what that call makes of it.
    public List<string> Follow(Func<string, string, JsonObject, string> again)
    {
        var disk = Disk;
        if (Last < 0 || disk == File.ReadAllText(Base) || Unsaved == null)
        {
            if (Last < 0 || disk != File.ReadAllText(Base)) Start(disk);
            return [];
        }
        var recipes = Enumerable.Range(SavedLast + 1, Math.Max(Last - SavedLast, 0)).Where(n => File.Exists(RecipeOf(n))).Select(n => JsonNode.Parse(File.ReadAllText(RecipeOf(n)))!.AsObject()).ToArray();
        if (recipes.Length == 0 || recipes.Length != Last - SavedLast)
            throw new ArtException($"{System.IO.Path.GetFileName(Path)} was written by somebody else since you took back steps that were saved: nothing is written. undo=all takes the file as it is");
        var steps = Enumerable.Range(SavedLast + 1, recipes.Length).Select(Steps).ToArray();
        var made = new List<string>();
        var text = disk;
        try { foreach (var recipe in recipes) made.Add(text = again(text, disk, recipe)); }
        catch (ArtException e) { throw new ArtException($"{System.IO.Path.GetFileName(Path)} was written by somebody else since, and your steps can't be done on it: {e.Message}. Nothing is written; undo=all drops yours"); }
        Start(disk);
        for (var i = 0; i < made.Count; i++) Push(made[i], steps[i], recipes[i]);
        return ["somebody else wrote it meanwhile: your steps are done again on that, look at it once more"];
    }

    private string Name => System.IO.Path.GetFileNameWithoutExtension(Path);

    private void Start(string text)
    {
        // Dropped and taken up again it is the same file; somebody else's is another beginning.
        var known = File.Exists(SeenFile) ? File.ReadAllText(SeenFile) : null;
        Drop();
        Directory.CreateDirectory(folder);
        File.WriteAllText(System.IO.Path.Combine(folder, "path.txt"), Path);
        if (!IsClip && (known != text || !File.Exists(BeginFile))) File.WriteAllText(BeginFile, text);
        if (!IsClip) File.WriteAllText(SeenFile, text);
        File.WriteAllText(Base, text);
        File.WriteAllText(At(0), text);
    }

    public string Now => File.ReadAllText(At(Last));

    // What `from=start` begins with: as `new` made it, else as it was when it was first edited here, or somebody else wrote it. Kept over
    // a save and an `undo=all`; the middle is that of the mesh an empty one was made from, which has no vertex to tell it.
    private string BeginFile => System.IO.Path.Combine(folder, "start.txt");
    private string MiddleFile => System.IO.Path.Combine(folder, "middle.txt");
    public string Begin => File.Exists(BeginFile) ? File.ReadAllText(BeginFile) : File.Exists(Base) ? File.ReadAllText(Base) : File.ReadAllText(Path);
    public string BeginsAt => File.Exists(BeginFile) ? $"on {File.GetLastWriteTime(BeginFile).ToString("d MMMM, HH:mm", System.Globalization.CultureInfo.InvariantCulture)}" : "in its file";
    public float Middle => File.Exists(MiddleFile) && float.TryParse(File.ReadAllText(MiddleFile), System.Globalization.CultureInfo.InvariantCulture, out var x) ? x : 0f;
    public void New(string text, float middle)
    {
        Start(text);
        File.WriteAllText(BeginFile, text);
        if (middle != 0f) File.WriteAllText(MiddleFile, middle.ToString("R", System.Globalization.CultureInfo.InvariantCulture)); else File.Delete(MiddleFile);
    }

    private string[] Steps(int n) => File.Exists(StepsOf(n)) ? File.ReadAllLines(StepsOf(n)) : [];

    // The steps of the calls that aren't saved yet.
    public string[] Waiting => Last < 0 ? [] : [.. Enumerable.Range(Math.Max(First, SavedLast) + 1, Math.Max(0, Last - Math.Max(First, SavedLast))).SelectMany(Steps)];

    // What the last call left for the word `last`, by number.
    public int[] Named => Last is >= 0 and var n && File.Exists(NamedOf(n)) ? [.. File.ReadAllText(NamedOf(n)).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse)] : [];

    // A call's steps as undo names them.
    private string Called(int n) => Steps(n) is { Length: > 0 } steps ? string.Join("; ", steps.Take(6).Select(Shown)) + (steps.Length > 6 ? $" and {steps.Length - 6} more" : "") : $"call {n}";
    private static string Shown(string step) => $"`{(step.Length > 120 ? step[..120] + "..." : step)}`";

    public void Push(string text, IReadOnlyList<string> steps, JsonObject? recipe = null, IReadOnlyList<int>? named = null)
    {
        var n = Last + 1;
        File.Delete(FailedFile);
        File.WriteAllLines(StepsOf(n), steps);
        if (recipe != null) File.WriteAllText(RecipeOf(n), recipe.ToJsonString());
        if (named is { Count: > 0 }) File.WriteAllText(NamedOf(n), string.Join(' ', named));
        File.WriteAllText(At(n), text);
        // A clip's are few and small, and all of them are needed to do it again.
        while (!IsClip && Last - First >= Kept) { File.Delete(NamedOf(First)); File.Delete(StepsOf(First)); File.Delete(At(First)); }
    }

    // A call that was refused and changed nothing: `undo=1` after it takes nothing back, for who asks that means this one. undoing: it was to
    // take something back itself, which it did not: that is still wanted.
    public void Failed(IReadOnlyList<string> steps, bool undoing = false)
    {
        if (undoing) File.Delete(FailedFile);
        else if (Last >= 0 && Last > First) File.WriteAllLines(FailedFile, steps);
    }

    public bool HasFailed => File.Exists(FailedFile);
    public bool Undoable(string undo) => undo == "all" ? Unsaved != null : Last >= 0 && Last > First;

    // The draft with all its calls as it is now, to be put back when what follows an undo fails.
    public Action Keep()
    {
        var files = Directory.Exists(folder) ? Directory.EnumerateFiles(folder).Where(f => f != FailedFile).Select(f => (Name: f, Bytes: File.ReadAllBytes(f))).ToArray() : [];
        return () =>
        {
            Drop();
            // Without a failed call's mark: what is said about that is said once.
            foreach (var (name, bytes) in files) File.WriteAllBytes(name, bytes);
        };
    }

    // `undo` of a call, a number or `all`, in words: what each call taken back had done.
    public string TakeBack(string undo, string name)
    {
        var count = 0;
        if (undo != "all" && !(int.TryParse(undo, out count) && count > 0)) throw new ArtException($"undo: `{undo}` is a number of calls or `all`");
        if (undo == "all")
        {
            // As wanted already: what comes with it is done all the same.
            if (Unsaved == null) return $"{name}: nothing to undo, it is as its file has it";
            var gone = Enumerable.Range(Math.Max(First, SavedLast) + 1, Math.Max(0, Last - Math.Max(First, SavedLast))).Reverse().Select(Called).ToArray();
            Drop();
            return $"{name} is as its file has it{(gone.Length > 0 ? $", without {string.Join(", ", gone)}" : "")}";
        }
        if (Last < 0 || Last <= First) throw new ArtException($"{name}: nothing to undo");
        // A refused call is one of those counted, though it left nothing: `undo=1` after it means it, not the good one before.
        var refused = HasFailed ? string.Join("; ", File.ReadAllLines(FailedFile).Take(3).Select(Shown)) : null;
        File.Delete(FailedFile);
        if (refused != null && --count == 0) return $"{name}: nothing taken back: the last call was refused and had changed nothing ({refused}). The one before it stands, {Called(Last)}: undo=1 once more takes that back";
        var taken = new List<string>();
        while (taken.Count < count && Last > First)
        {
            taken.Add(Called(Last));
            foreach (var file in new[] { RecipeOf(Last), NamedOf(Last), StepsOf(Last), At(Last) }) File.Delete(file);
        }
        return $"{name}: {taken.Count} call{(taken.Count > 1 ? "s" : "")} taken back: {string.Join(", ", taken)}{(refused != null ? $", and the refused one after it had changed nothing ({refused})" : "")}{(Last > First ? $". The last is now {Called(Last)}" : "")}";
    }

    // Writes it, unless somebody wrote the file since Follow.
    public void Save()
    {
        var text = Now;
        var temporary = Path + ".art-tmp";
        File.WriteAllText(temporary, text);
        try
        {
            if (Disk != File.ReadAllText(Base)) throw new ArtException($"{Name} was written by somebody else just now: save again");
            File.Move(temporary, Path, overwrite: true);
        }
        finally { File.Delete(temporary); }
        File.WriteAllText(Base, text);
        if (!IsClip) File.WriteAllText(SeenFile, text);
        File.Delete(FailedFile);
        File.WriteAllText(SavedFile, Last.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public void Drop()
    {
        if (!Directory.Exists(folder)) return;
        foreach (var file in Directory.EnumerateFiles(folder)) if (System.IO.Path.GetFileName(file) is not ("path.txt" or "start.txt" or "middle.txt" or "seen.txt")) File.Delete(file);
    }
}

public sealed class Drafts(Game game)
{
    private string Folder => Path.Combine(game.Work, "drafts");
    public readonly Hints Hints = new(game);
    private string ToImport => Path.Combine(game.Work, "to_import.txt");

    public Draft Of(string path)
    {
        path = Path.GetFullPath(path);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToLowerInvariant())))[..8];
        return new Draft(Path.Combine(Folder, $"{Path.GetFileNameWithoutExtension(path)}_{hash}"), path);
    }

    // its: only of these files, and clips; null: all.
    public IEnumerable<Draft> Unsaved(HashSet<string>? its = null)
    {
        if (!Directory.Exists(Folder)) yield break;
        foreach (var folder in Directory.EnumerateDirectories(Folder))
            if (Path.Combine(folder, "path.txt") is var name && File.Exists(name) && new Draft(folder, File.ReadAllText(name)) is var draft && (its == null || draft.IsClip || its.Contains(draft.Path)) && (draft.IsClip || File.Exists(draft.Path)) && draft.IsUnsaved)
                yield return draft;
    }

    // Where a clip is as it is now: its draft's file, else itself.
    public string Now(string clip) => Of(clip).Current;

    // The drafts of clips and of these files as they are, to know when a mesh made with them is out of date.
    public string Stamp(IEnumerable<string> files)
    {
        var its = files.Select(Path.GetFullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Said(Unsaved(its));
    }

    private static string Said(IEnumerable<Draft> drafts) => string.Join(' ', drafts.Select(d => $"{d.Current} {MeshConvert.FileMark.Of(d.Current)}"));

    // What this tool saved and nobody has imported yet.
    public string[] NotImported => File.Exists(ToImport) ? File.ReadAllLines(ToImport) : [];
    public void Saved(string path)
    {
        if (!game.IsOwn(path)) return;               // no import takes it
        Directory.CreateDirectory(game.Work);        // `new` may be a game's very first call
        Hints.Wrote(path);
        File.WriteAllLines(ToImport, NotImported.Append(Path.GetFullPath(path)).Distinct(StringComparer.OrdinalIgnoreCase));
    }
    public void Imported(IEnumerable<string> paths) => File.WriteAllLines(ToImport, NotImported.Except(paths, StringComparer.OrdinalIgnoreCase).ToArray());
}
