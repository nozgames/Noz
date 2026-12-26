//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Clips to choose from: those of this PC, and the game's own.
//
//      .noz/art.cfg        this PC's settings, never in git (in a worktree the main one's do as well):
//          [clips]
//          folders = D:/clips/one, D:/clips/two
//          [recorded]
//          folder = D:/clips/people    what people do, measured (People.cs); the game's own art.cfg may say it as well
//          [known]
//          folder = D:/art-known       (OnDisk.cs)
//
//  A folder's clips (.fbx, .glb) are named by their place in it: run/sprint.fbx, and
//  every call takes that name for a clip. An index.csv in it (first line the columns, one of them `file`) gives
//  them words; without it there are the files' names. Nothing of them is ever written into the game: measures
//  and what is put onto a mesh lie in .noz/art, on this PC.
//

using System.Text.Json;
using MeshConvert.AutoRig;
using MeshConvert.Rig;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

// name: what `clip=` takes, on any mesh. Words: by how much they say (0 the file's own name).
public sealed record LibraryClip(string Name, string Path, string[] Words, string Told)
{
    public string Grade = "";                           // the index's: good, maybe
    public string? Mesh;                                // the game's own: whose
    public ClipFile File = Path;
    public bool Approved;
}

public sealed class Library(Game game)
{
    private static readonly string[] Kinds = [".fbx", ".glb"];
    private static readonly string[] Silent = ["bytes", "sha256", "size", "hash", "id", "url"];

    // The folders this PC has clips in.
    public string[] Folders => Said("clips", "folders");

    // Clips of people, recorded, and which grade of them: by the game's art.cfg, else this PC's. "": none.
    public (string Folder, string Grade) Recorded
    {
        get
        {
            var grade = game.Art.GetString("recorded", "grade", "good").Trim();
            return game.Art.GetString("recorded", "folder", "").Trim() is { Length: > 0 } folder ? (System.IO.Path.GetFullPath(System.IO.Path.Combine(game.Root, folder)), grade)
                : (Said("recorded", "folder") is [var own, ..] ? own : "", grade);
        }
    }

    // Where what was worked out lies for the next program.
    public string Known => Said("known", "folder") is [var folder, ..] ? folder : OnDisk.Usual;

    private string[] Said(string section, string key)
    {
        foreach (var root in Roots())
            if (PropertySet.LoadFile(System.IO.Path.Combine(root, ".noz", "art.cfg")) is { } settings && settings.GetString(section, key, "") is { Length: > 0 } folders)
                return [.. folders.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(f => System.IO.Path.GetFullPath(System.IO.Path.Combine(root, f)))];
        return [];
    }

    // The game's folder, and the one its worktree is of.
    private IEnumerable<string> Roots()
    {
        yield return game.Root;
        var (code, common, _) = Studio.Git(game.Root, "rev-parse", "--path-format=absolute", "--git-common-dir");
        if (code == 0 && System.IO.Path.GetDirectoryName(common.Trim()) is { } main) yield return main;
    }

    // A clip of these folders by its name there; null: none.
    public string? Find(string name)
    {
        foreach (var folder in Recorded.Folder is { Length: > 0 } people ? [.. Folders, people] : Folders)
            if (System.IO.Path.GetFullPath(System.IO.Path.Combine(folder, name)) is var path && File.Exists(path)) return path;
        return null;
    }

    public List<LibraryClip> Clips()
    {
        var clips = new List<LibraryClip>();
        foreach (var folder in Folders)
        {
            if (!Directory.Exists(folder)) throw new ArtException($"no folder {folder}: .noz/art.cfg [clips] names it");
            clips.AddRange(In(folder));
        }
        return clips;
    }

    public IEnumerable<LibraryClip> In(string folder)
    {
        var index = Index(System.IO.Path.Combine(folder, "index.csv"));
        foreach (var path in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Where(f => Kinds.Contains(System.IO.Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)).Order(StringComparer.OrdinalIgnoreCase))
        {
            var name = System.IO.Path.GetRelativePath(folder, path).Replace('\\', '/');
            var said = index.GetValueOrDefault(name) ?? [];
            var told = said.Where(s => s.Key is not ("file" or "grade") && !Silent.Contains(s.Key)).Select(s => s.Value).Where(v => v.Length > 0).ToArray();
            yield return new LibraryClip(name, path, [System.IO.Path.GetFileNameWithoutExtension(name), .. told, System.IO.Path.GetDirectoryName(name) ?? ""], told.Length > 0 ? told[^1] : "") { Grade = said.GetValueOrDefault("grade", "") };
        }
    }

    // The game's own: each mesh's that has some, under the names it lists them by.
    // failed: the meshes whose clips can't be read, and why.
    public List<LibraryClip> Own(List<string>? failed = null)
    {
        var clips = new List<LibraryClip>();
        foreach (var file in game.Meshes().Where(HasClips).Order(StringComparer.OrdinalIgnoreCase))
        {
            List<MeshClip> listed;
            try { listed = MeshClip.Of(file); }
            catch (Exception e) when (e is KdlException or InvalidDataException or IOException or FormatException)
            {
                failed?.Add($"{System.IO.Path.GetRelativePath(game.Root, file).Replace('\\', '/')}: {e.Message}");
                continue;
            }
            var mesh = System.IO.Path.GetFileNameWithoutExtension(file);
            foreach (var clip in listed.Where(c => c.Own))
            {
                // One that is gone or broken stays in, and Measure says what is the matter.
                ClipFile played = clip.Path;
                try { played = clip.Played(listed); }
                catch (Exception e) when (e is KdlException or IOException or FormatException) { }
                clips.Add(new LibraryClip($"{mesh}:{clip.Name}", clip.Path, [clip.Name, "", mesh], "") { Mesh = file, File = played, Approved = Approved.Has(game, $"{mesh}:{clip.Name}") });
            }
        }
        return clips;
    }

    // It says so before its vertices, which are most of the file.
    private static bool HasClips(string mesh)
    {
        foreach (var line in File.ReadLines(mesh))
        {
            if (line.StartsWith("clips", StringComparison.Ordinal)) return true;
            if (line.StartsWith("vertices", StringComparison.Ordinal)) return false;
        }
        return false;
    }

    // ---- what the index says ----

    private static Dictionary<string, Dictionary<string, string>> Index(string path)
    {
        var index = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(path)) return index;
        var rows = Csv(File.ReadAllText(path));
        if (rows.Count == 0 || Array.FindIndex(rows[0], c => c.Trim().Equals("file", StringComparison.OrdinalIgnoreCase)) is not (>= 0 and var at)) throw new ArtException($"{path}: its first line has no column `file`");
        foreach (var row in rows.Skip(1))
        {
            if (row.Length <= at) continue;
            var said = index[row[at].Trim().Replace('\\', '/')] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var c = 0; c < Math.Min(row.Length, rows[0].Length); c++) said[rows[0][c].Trim().ToLowerInvariant()] = row[c].Trim();
        }
        return index;
    }

    public static List<string[]> Csv(string text)
    {
        var rows = new List<string[]>();
        var (row, cell, quoted) = (new List<string>(), new System.Text.StringBuilder(), false);
        text = text.TrimStart('\uFEFF');
        for (var i = 0; i <= text.Length; i++)
        {
            var c = i < text.Length ? text[i] : '\n';
            if (quoted && i < text.Length)
            {
                if (c != '"') cell.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else quoted = false;
            }
            else if (c == '"') quoted = true;
            else if (c is ',' or '\n')
            {
                row.Add(cell.ToString().TrimEnd('\r'));
                cell.Clear();
                if (c == ',') continue;
                if (row.Count > 1 || row[0].Length > 0) rows.Add([.. row]);
                row.Clear();
            }
            else cell.Append(c);
        }
        return rows;
    }

    // ---- measures ----

    private sealed record Kept(string Stamp, Facts Facts);
    private readonly record struct Measured(LibraryClip Clip, string Stamp, Facts? Facts, string Error = "", bool New = false);

    private Dictionary<string, Kept>? _kept;
    private readonly object _measuring = new();         // two calls beside each other write into the same

    // What each clip is, or why that can't be said; measured once until a file of it changes.
    public Dictionary<string, (Facts? Facts, string Error)> Measure(IReadOnlyCollection<LibraryClip> clips) { lock (_measuring) return Measured_(clips); }

    private Dictionary<string, (Facts? Facts, string Error)> Measured_(IReadOnlyCollection<LibraryClip> clips)
    {
        var file = System.IO.Path.Combine(game.Work, "facts.json");
        if (_kept == null)
            try { _kept = File.Exists(file) ? JsonSerializer.Deserialize<Dictionary<string, Kept>>(File.ReadAllText(file)) ?? [] : []; }
            catch (JsonException) { _kept = []; }
        var known = _kept;
        var bones = clips.Where(c => c.Mesh != null).Select(c => c.Mesh!).Distinct().ToDictionary(m => m, m => new Lazy<List<RigBone>>(() => RigMath.ReadBones(m)));
        var measured = Parallel.Select([.. clips], clip =>
        {
            var stamp = Stamp(clip);
            if (known.TryGetValue(clip.Name + "|" + clip.Path, out var kept) && kept.Stamp == stamp) return new Measured(clip, stamp, kept.Facts);
            try
            {
                if (clip.Mesh == null) return new Measured(clip, stamp, Facts.Of(SourceClip.Load(clip.Path)), New: true);
                var skeleton = bones[clip.Mesh].Value;
                var played = new GameClip(skeleton, clip.File.Path, clip.File.Layer, under: clip.File.Under);
                var fps = played.Anim.Fps > 0 ? played.Anim.Fps : MeshConvert.Rig.Clips.DefaultFps;
                return new Measured(clip, stamp, Facts.Of(new SourceClip
                {
                    Names = [.. skeleton.Select(b => b.Name)], Parents = [.. skeleton.Select(b => b.ParentIndex)], Rest = [.. skeleton.Select(b => b.Model)],
                    Duration = played.Anim.EndFrame / fps, WorldsAt = (time, into) => played.World(time * fps, into),
                }, played.Anim.Loop, Math.Abs(played.Anim.RootSpeed)), New: true);
            }
            // Another's file can be broken in any way; the search goes on, and says so.
            catch (Exception e) when (e is not OutOfMemoryException) { return new Measured(clip, stamp, null, e.Message); }
        }, most: Math.Clamp(Environment.ProcessorCount / 4, 1, 8));
        foreach (var m in measured.Where(m => m.New)) known[m.Clip.Name + "|" + m.Clip.Path] = new Kept(m.Stamp, m.Facts!);
        if (measured.Any(m => m.New))
        {
            Directory.CreateDirectory(game.Work);
            File.WriteAllText(file, JsonSerializer.Serialize(known));
        }
        return measured.ToDictionary(m => m.Clip.Name + "|" + m.Clip.Path, m => (m.Facts, m.Error));
    }

    private static string Stamp(LibraryClip clip) =>
        string.Join(' ', new[] { clip.Path, clip.File.Layer, clip.File.Under?.Path, clip.Mesh }.OfType<string>().Select(MeshConvert.FileMark.Of).Append($"{Facts.Version}"));
}
