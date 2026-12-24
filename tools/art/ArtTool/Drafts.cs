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
//  Another program may write the file at any time. What it wrote is put together with the draft
//  (MeshMerge) before an edit and before a save, or the call says why it can't be.
//

using System.Security.Cryptography;
using System.Text;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed class Draft(string folder, string path)
{
    private const int Kept = 40;
    public readonly string Path = path;

    private string Base => System.IO.Path.Combine(folder, "base.mesh");
    private string At(int n) => System.IO.Path.Combine(folder, $"{n}.mesh");

    public int Last => !Directory.Exists(folder) ? -1 : Directory.EnumerateFiles(folder, "*.mesh")
        .Select(f => int.TryParse(System.IO.Path.GetFileNameWithoutExtension(f), out var n) ? n : -1).DefaultIfEmpty(-1).Max();
    public int First => Directory.EnumerateFiles(folder, "*.mesh")
        .Select(f => int.TryParse(System.IO.Path.GetFileNameWithoutExtension(f), out var n) ? n : int.MaxValue).DefaultIfEmpty(0).Min();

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

    public void Push(string text)
    {
        File.WriteAllText(At(Last + 1), text);
        while (Last - First >= Kept) File.Delete(At(First));
    }

    // Back by this many calls; what is left is still a draft when it isn't the file's text.
    public int Undo(int count)
    {
        var undone = 0;
        while (undone < count && Last > First) { File.Delete(At(Last)); undone++; }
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
            if (File.ReadAllText(Path) != File.ReadAllText(Base)) throw new ArtException($"{Name} was written by somebody else just now: save again");
            File.Move(temporary, Path, overwrite: true);
        }
        finally { File.Delete(temporary); }
        File.WriteAllText(Base, text);
    }

    public void Drop()
    {
        if (!Directory.Exists(folder)) return;
        foreach (var file in Directory.EnumerateFiles(folder, "*.mesh")) File.Delete(file);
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
            if (Path.Combine(folder, "path.txt") is var name && File.Exists(name) && new Draft(folder, File.ReadAllText(name)) is var draft && File.Exists(draft.Path) && draft.Unsaved != null)
                yield return draft;
    }

    // What this tool saved and nobody has imported yet.
    public string[] NotImported => File.Exists(ToImport) ? File.ReadAllLines(ToImport) : [];
    public void Saved(string path) => File.WriteAllLines(ToImport, NotImported.Append(Path.GetFullPath(path)).Distinct(StringComparer.OrdinalIgnoreCase));
    public void Imported(IEnumerable<string> paths) => File.WriteAllLines(ToImport, NotImported.Except(paths, StringComparer.OrdinalIgnoreCase).ToArray());
}
