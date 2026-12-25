//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Edits that are not saved yet, a folder a mesh under .noz/art/drafts, so that nothing is lost when
//  the program ends or is built anew:
//
//      path.txt     the .mesh
//      base.mesh    its text as it was read (or saved) last
//      0.mesh ...   as it was before the first edit, and after each call; the highest is what it is now
//
//  A clip's (`clip`) the same with .anim, and beside each text what made it:
//
//      1.json ...   the mesh, the clip's name and the steps of that call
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
    private string SavedFile => System.IO.Path.Combine(folder, "saved.txt");
    private int SavedLast => File.Exists(SavedFile) && int.TryParse(File.ReadAllText(SavedFile), out var n) ? n : 0;
    // A new clip has no file yet.
    private string Disk => IsClip && !File.Exists(Path) ? "" : File.ReadAllText(Path);

    public int Last => !Directory.Exists(folder) ? -1 : Directory.EnumerateFiles(folder, "*" + _kind)
        .Select(f => int.TryParse(System.IO.Path.GetFileNameWithoutExtension(f), out var n) ? n : -1).DefaultIfEmpty(-1).Max();
    public int First => Directory.EnumerateFiles(folder, "*" + _kind)
        .Select(f => int.TryParse(System.IO.Path.GetFileNameWithoutExtension(f), out var n) ? n : int.MaxValue).DefaultIfEmpty(0).Min();

    // The file that has it as it is meant to be.
    public string Current => Unsaved != null ? At(Last) : Path;
    // What made it as it is now.
    public JsonObject? Recipe => Last is > 0 and var n && File.Exists(RecipeOf(n)) ? JsonNode.Parse(File.ReadAllText(RecipeOf(n)))!.AsObject() : null;

    // The mesh as it is meant to be, null when the file is that.
    public string? Unsaved => Last is >= 0 and var n && File.ReadAllText(At(n)) is var now && now != File.ReadAllText(Base) ? now : null;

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
        Start(disk);
        Push(merged.Text);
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
        var made = new List<string>();
        var text = disk;
        try { foreach (var recipe in recipes) made.Add(text = again(text, disk, recipe)); }
        catch (ArtException e) { throw new ArtException($"{System.IO.Path.GetFileName(Path)} was written by somebody else since, and your steps can't be done on it: {e.Message}. Nothing is written; undo=all drops yours"); }
        Start(disk);
        for (var i = 0; i < made.Count; i++) Push(made[i], recipes[i]);
        return ["somebody else wrote it meanwhile: your steps are done again on that, look at it once more"];
    }

    private string Name => System.IO.Path.GetFileNameWithoutExtension(Path);

    private void Start(string text)
    {
        Drop();
        Directory.CreateDirectory(folder);
        File.WriteAllText(System.IO.Path.Combine(folder, "path.txt"), Path);
        File.WriteAllText(Base, text);
        File.WriteAllText(At(0), text);
    }

    public string Now => File.ReadAllText(At(Last));

    public void Push(string text, JsonObject? recipe = null)
    {
        var n = Last + 1;
        if (recipe != null) File.WriteAllText(RecipeOf(n), recipe.ToJsonString());
        File.WriteAllText(At(n), text);
        // A clip's are few and small, and all of them are needed to do it again.
        while (!IsClip && Last - First >= Kept) File.Delete(At(First));
    }

    // Back by this many calls; what is left is still a draft when it isn't the file's text.
    public int Undo(int count)
    {
        var undone = 0;
        while (undone < count && Last > First) { File.Delete(RecipeOf(Last)); File.Delete(At(Last)); undone++; }
        return undone;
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
        File.WriteAllText(SavedFile, Last.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public void Drop()
    {
        if (!Directory.Exists(folder)) return;
        foreach (var file in Directory.EnumerateFiles(folder)) if (System.IO.Path.GetFileName(file) != "path.txt") File.Delete(file);
    }
}

public sealed class Drafts(Game game)
{
    private string Folder => Path.Combine(game.Work, "drafts");
    private string ToImport => Path.Combine(game.Work, "to_import.txt");

    public Draft Of(string path)
    {
        path = Path.GetFullPath(path);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToLowerInvariant())))[..8];
        return new Draft(Path.Combine(Folder, $"{Path.GetFileNameWithoutExtension(path)}_{hash}"), path);
    }

    public IEnumerable<Draft> Unsaved()
    {
        if (!Directory.Exists(Folder)) yield break;
        foreach (var folder in Directory.EnumerateDirectories(Folder))
            if (Path.Combine(folder, "path.txt") is var name && File.Exists(name) && new Draft(folder, File.ReadAllText(name)) is var draft && (draft.IsClip || File.Exists(draft.Path)) && draft.Unsaved != null)
                yield return draft;
    }

    // Where a clip is as it is now: its draft's file, else itself.
    public string Now(string clip) => Of(clip).Current;

    // The clips' drafts as they are, to know when a mesh made with them is out of date.
    public string Clips() => string.Join(' ', Unsaved().Where(d => d.IsClip).Select(d => FormattableString.Invariant($"{d.Current} {File.GetLastWriteTimeUtc(d.Current).Ticks}")));

    // What this tool saved and nobody has imported yet.
    public string[] NotImported => File.Exists(ToImport) ? File.ReadAllLines(ToImport) : [];
    public void Saved(string path) => File.WriteAllLines(ToImport, NotImported.Append(Path.GetFullPath(path)).Distinct(StringComparer.OrdinalIgnoreCase));
    public void Imported(IEnumerable<string> paths) => File.WriteAllLines(ToImport, NotImported.Except(paths, StringComparer.OrdinalIgnoreCase).ToArray());
}
