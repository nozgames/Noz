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
//      undone.txt   the steps that were taken back, each with the place it was at: no answer offers one again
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

using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed class Draft(string folder, string path)
{
    private const int Kept = 40;
    public readonly string Path = path;

    private readonly string _kind = System.IO.Path.GetExtension(path);

    // A save goes on while others read (Order): they find a draft before or after it, and none half written.
    private static readonly ReaderWriterLockSlim Files = new(LockRecursionPolicy.SupportsRecursion);
    private static T Whole<T>(Func<T> read)
    {
        Files.EnterReadLock();
        try { return read(); }
        finally { Files.ExitReadLock(); }
    }
    // In the place of a file that somebody may be reading right now.
    public static void Put(string from, string to)
    {
        for (var n = 0; ; n++)
            try { File.Move(from, to, overwrite: true); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && n < 40) { Thread.Sleep(25); }
    }
    private static void Changing(Action write)
    {
        Files.EnterWriteLock();
        try { write(); }
        finally { Files.ExitWriteLock(); }
    }
    public bool IsClip => _kind.Equals(AnimFile.Extension, StringComparison.OrdinalIgnoreCase);
    private string Base => System.IO.Path.Combine(folder, "base" + _kind);
    private string At(int n) => System.IO.Path.Combine(folder, n + _kind);
    private string RecipeOf(int n) => System.IO.Path.Combine(folder, $"{n}.json");
    private string StepsOf(int n) => System.IO.Path.Combine(folder, $"{n}.steps");
    private string NamedOf(int n) => System.IO.Path.Combine(folder, $"{n}.last");
    private string SeenFile => System.IO.Path.Combine(folder, "seen.txt");      // the file as this tool last knew it
    private string FailedFile => System.IO.Path.Combine(folder, "failed.txt");
    private string UndoneFile => System.IO.Path.Combine(folder, "undone.txt");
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
    public string? Unsaved => Whole(() => Last is >= 0 and var n && File.ReadAllText(At(n)) is var now && now != File.ReadAllText(Base) ? now : null);
    // The same without a word of it: two of another length are not read.
    public bool IsUnsaved => Whole(() => Last is >= 0 and var n && (new FileInfo(At(n)).Length != new FileInfo(Base).Length || Unsaved != null));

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
        Changing(() => { Start(disk); Push(merged.Text, steps); });      // as one: between the two it is the file, without a step of yours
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
        Changing(() =>
        {
            Start(disk);
            for (var i = 0; i < made.Count; i++) Push(made[i], steps[i], recipes[i]);
        });
        return ["somebody else wrote it meanwhile: your steps are done again on that, look at it once more"];
    }

    private string Name => System.IO.Path.GetFileNameWithoutExtension(Path);

    private void Start(string text) => Changing(() =>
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
    });

    public string Now => Whole(() => File.ReadAllText(At(Last)));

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

    public void Push(string text, IReadOnlyList<string> steps, JsonObject? recipe = null, IReadOnlyList<int>? named = null) => Changing(() =>
    {
        var n = Last + 1;
        File.Delete(FailedFile);
        File.WriteAllLines(StepsOf(n), steps);
        if (recipe != null) File.WriteAllText(RecipeOf(n), recipe.ToJsonString());
        if (named is { Count: > 0 }) File.WriteAllText(NamedOf(n), string.Join(' ', named));
        File.WriteAllText(At(n), text);
        // Done again, it is meant after all.
        if (!IsClip && steps.Count > 0 && File.Exists(UndoneFile) && Last > First) Undid(n, false);
        // A clip's are few and small, and all of them are needed to do it again.
        while (!IsClip && Last - First >= Kept) { File.Delete(NamedOf(First)); File.Delete(StepsOf(First)); File.Delete(At(First)); }
    });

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
            File.Delete(UndoneFile);
            // Without a failed call's mark: what is said about that is said once.
            foreach (var (name, bytes) in files) File.WriteAllBytes(name, bytes);
        };
    }

    // How it would be after `undo`, which nothing is done of: the text, and what the call before had left named.
    public (string Text, int[] Named) Before(string undo, string name)
    {
        var count = 0;
        if (undo != "all" && !(int.TryParse(undo, out count) && count > 0)) throw new ArtException($"undo: `{undo}` is a number of calls or `all`");
        if (Unsaved == null && undo == "all") return (File.ReadAllText(Path), []);
        if (undo == "all") return (File.ReadAllText(Base), []);
        if (Last < 0 || Last <= First) throw new ArtException($"{name}: nothing to undo");
        // As TakeBack counts: a refused call is one of them.
        var n = Math.Max(Last - (HasFailed ? count - 1 : count), First);
        return (File.ReadAllText(At(n)), File.Exists(NamedOf(n)) ? [.. File.ReadAllText(NamedOf(n)).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse)] : []);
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
            int[] calls = [.. Enumerable.Range(Math.Max(First, SavedLast) + 1, Math.Max(0, Last - Math.Max(First, SavedLast))).Reverse()];
            var gone = calls.Select(Called).ToArray();
            foreach (var n in calls) Undid(n, true);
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
            Undid(Last, true);
            foreach (var file in new[] { RecipeOf(Last), NamedOf(Last), StepsOf(Last), At(Last) }) File.Delete(file);
        }
        return $"{name}: {taken.Count} call{(taken.Count > 1 ? "s" : "")} taken back: {string.Join(", ", taken)}{(refused != null ? $", and the refused one after it had changed nothing ({refused})" : "")}{(Last > First ? $". The last is now {Called(Last)}" : "")}";
    }

    // ---- what was taken back ----

    private const int Remembered = 60;
    private const float Same = 0.02f;                   // of the height: a step at another place is another

    // By its words and its place: the numbers of faces are others after the next cut.
    private static readonly Regex Numbers = new(@"\b(faces|vertices):([0-9,-]+)", RegexOptions.Compiled), Spot = new(@"\bnear:(-?[0-9.]+),(-?[0-9.]+),(-?[0-9.]+)", RegexOptions.Compiled);

    private static (string Words, Vector3 At) PlaceOf(string step, MeshFile? mesh)
    {
        var (sum, count) = (Vector3.Zero, 0);
        foreach (Match m in Spot.Matches(step))
            if (float.TryParse(m.Groups[1].Value, CultureInfo.InvariantCulture, out var x) && float.TryParse(m.Groups[2].Value, CultureInfo.InvariantCulture, out var y) && float.TryParse(m.Groups[3].Value, CultureInfo.InvariantCulture, out var z)) (sum, count) = (sum + new Vector3(x, y, z), count + 1);
        if (mesh != null && Numbers.Matches(step) is { Count: > 0 } lists)
        {
            var faces = mesh.Faces.ToArray();
            foreach (Match m in lists)
                foreach (var part in m.Groups[2].Value.Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    var ends = part.Split('-');
                    if (!int.TryParse(ends[0], out var from) || !int.TryParse(ends[^1], out var to)) continue;
                    var last = (m.Groups[1].Value == "faces" ? faces.Length : mesh.Vertices.Count) - 1;
                    for (var i = from; i <= Math.Min(to, last); i++) (sum, count) = (sum + (m.Groups[1].Value == "faces" ? Choice.Middle(mesh, faces[i]) : mesh.Vertices[i]), count + 1);
                }
        }
        return (Spot.Replace(Numbers.Replace(step.Trim(), "$1"), "near"), count > 0 ? sum / count : Vector3.Zero);
    }

    // A call's steps are written down as taken back, or struck out.
    private void Undid(int n, bool back)
    {
        if (IsClip || Steps(n) is not { Length: > 0 } steps || n <= First) return;
        var mesh = steps.Any(Numbers.IsMatch) ? MeshFile.Parse(File.ReadAllText(At(n - 1)), Path) : null;
        var places = steps.Select(s => PlaceOf(s, mesh)).ToArray();
        var height = mesh != null ? HeightOf(mesh) : 1f;
        (string Words, Vector3 At)[] left = [.. Undone().Where(u => !Array.Exists(places, p => p.Words == u.Words && Vector3.Distance(p.At, u.At) < Same * height)), .. back ? places : []];
        File.WriteAllLines(UndoneFile, left.TakeLast(Remembered).Select(u => FormattableString.Invariant($"{u.At.X:0.####} {u.At.Y:0.####} {u.At.Z:0.####} {u.Words}")));
    }

    private IEnumerable<(string Words, Vector3 At)> Undone()
    {
        if (IsClip || !File.Exists(UndoneFile)) yield break;
        foreach (var line in File.ReadAllLines(UndoneFile))
            if (line.Split(' ', 4) is { Length: 4 } its && float.TryParse(its[0], CultureInfo.InvariantCulture, out var x) && float.TryParse(its[1], CultureInfo.InvariantCulture, out var y) && float.TryParse(its[2], CultureInfo.InvariantCulture, out var z)) yield return (its[3], new(x, y, z));
    }

    private static float HeightOf(MeshFile mesh) => MathF.Max(mesh.Vertices.Aggregate(Box.Empty, (box, p) => box.With(p)).Size.Y, 1e-3f);

    // Whether one of these steps was done here and taken back. mesh: as it is now.
    public bool WasUndone(IReadOnlyList<string> steps, MeshFile mesh)
    {
        (string Words, Vector3 At)[] undone = [.. Undone()];
        if (undone.Length == 0) return false;
        var near = Same * HeightOf(mesh);
        return steps.Any(s => PlaceOf(s, mesh) is var its && Array.Exists(undone, u => u.Words == its.Words && Vector3.Distance(u.At, its.At) < near));
    }

    // By which an answer that was kept goes with it.
    public string UndoneKey => File.Exists(UndoneFile) ? File.ReadAllText(UndoneFile) : "";

    // Writes it, unless somebody wrote the file since Follow.
    public void Save() => Changing(() =>
    {
        var text = Now;
        var temporary = Path + ".art-tmp";
        File.WriteAllText(temporary, text);
        try
        {
            if (Disk != File.ReadAllText(Base)) throw new ArtException($"{Name} was written by somebody else just now: save again");
            Put(temporary, Path);
        }
        finally { File.Delete(temporary); }
        File.WriteAllText(Base, text);
        if (!IsClip) File.WriteAllText(SeenFile, text);
        File.Delete(FailedFile);
        File.WriteAllText(SavedFile, Last.ToString(System.Globalization.CultureInfo.InvariantCulture));
    });

    public void Drop()
    {
        if (!Directory.Exists(folder)) return;
        foreach (var file in Directory.EnumerateFiles(folder)) if (System.IO.Path.GetFileName(file) is not ("path.txt" or "start.txt" or "middle.txt" or "seen.txt" or "undone.txt")) File.Delete(file);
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
