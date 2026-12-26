//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The game the tool works for: the nearest folder up from where it was started with an art.cfg,
//  else with an editor.cfg. Its sources are found where editor.cfg says ([source]), the engine's own
//  at the engine this tool is built from when the game has none there. Nothing is imported: meshes,
//  palettes, levels and shaders are read from their sources. The tool's own files (compiled shaders
//  and palettes, pictures) are under <root>/.noz/art.
//

using NoZ.Editor;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

// What an agent did wrong or what isn't there: its message is the call's answer.
public class ArtException(string message) : Exception(message);

// All that is named is there, but no face lies where the words say (x>0.13, facing:up).
public sealed class NoneException(string message) : ArtException(message);

// A step that is right and finds nothing to do: `edit` says so and goes on with the others.
public sealed class IdleException(string message) : ArtException(message);

public sealed class Game
{
    public readonly string Root;
    public EditorConfig Config { get; private set; } = null!;
    public string[] Sources { get; private set; } = [];                   // full paths, in the order a name is looked for
    public string Work => Path.Combine(Root, ".noz", "art");

    private readonly Dictionary<string, (MeshPalette Palette, string Mark)> _palettes = new(StringComparer.Ordinal);

    public Game(string root)
    {
        Root = Path.GetFullPath(root);
        Fresh();
    }

    // Reads editor.cfg again when it is another one. True: it was.
    public bool Fresh()
    {
        var file = Path.Combine(Root, "editor.cfg");
        var mark = MeshConvert.FileMark.Now(file);
        lock (_palettes)
        {
            if (mark == _configMark) return false;
            Config = new EditorConfig(PropertySet.LoadFile(file) ?? new PropertySet());
            Sources = [.. Config.SourcePaths.Select(p => Path.GetFullPath(Path.Combine(Root, p))).Concat(EngineSources()).Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase)];
            _configMark = mark;
            return true;
        }
    }

    private string _configMark = "";

    // One look at the settings for a whole call, which asks for them thousands of times and never writes them.
    private sealed class OneCall
    {
        public PropertySet? Art;
        public readonly System.Runtime.CompilerServices.ConditionalWeakTable<Model, Lazy<Model[]>> Beside = [];
    }
    private static readonly AsyncLocal<OneCall?> _call = new();
    public static void Begin() => _call.Value = new OneCall();

    // The approved ones beside a mesh, looked up once a call: a step that is tried asks for them again and again. An edit in the call makes another Model.
    public static Model[] Beside(Model model, Func<Model[]> look) => _call.Value is { } call ? call.Beside.GetValue(model, _ => new(look)).Value : look();

    // art.cfg as it is now, or was when this call first asked; empty without one: the program stays while it is being written.
    public PropertySet Art => _call.Value is { } call ? call.Art ??= Read() : Read();

    private PropertySet Read()
    {
        var file = Path.Combine(Root, "art.cfg");
        var mark = MeshConvert.FileMark.Now(file);
        lock (_palettes)
        {
            if (_art == null || mark != _artMark) (_art, _artMark) = (PropertySet.LoadFile(file) ?? new PropertySet(), mark);
            return _art;
        }
    }

    public bool Switch(string group, string key)
    {
        try { return MeshConvert.Project.Switch(Art, group, key, false); }
        catch (FormatException e) { throw new ArtException($"art.cfg [{group}] {key}: {e.Message}"); }
    }

    private PropertySet? _art;
    private string _artMark = "";

    public static string? FindRoot(string from)
    {
        foreach (var name in new[] { "art.cfg", "editor.cfg" })
            for (var dir = new DirectoryInfo(from); dir != null; dir = dir.Parent)
                if (System.IO.File.Exists(Path.Combine(dir.FullName, name))) return dir.FullName;
        return null;
    }

    // The assets of the engine this program was built from: up from its folder (Away.Home).
    private static IEnumerable<string> EngineSources()
    {
        for (var dir = new DirectoryInfo(Away.Home); dir != null; dir = dir.Parent)
            foreach (var engine in new[] { dir.FullName, Path.Combine(dir.FullName, "src", "noz") })
                if (Directory.Exists(Path.Combine(engine, "assets", "graphics3d")))
                    return [Path.Combine(engine, "assets", "engine"), Path.Combine(engine, "assets", "graphics3d")];
        return [];
    }

    // ---- finding files ----

    public IEnumerable<string> Files(string extension)
    {
        foreach (var source in Sources)
            foreach (var file in Directory.EnumerateFiles(source, "*" + extension, SearchOption.AllDirectories))
                yield return file;
    }

    // Every source of a kind by its asset name.
    public Dictionary<string, string> ByName(string extension)
    {
        var all = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Files(extension)) all.TryAdd(Path.GetFileNameWithoutExtension(file), file);
        return all;
    }

    // A source by its asset name; null when there is none.
    public string? Source(string name, string extension) =>
        Files(extension).FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).Equals(name, StringComparison.OrdinalIgnoreCase));

    public IEnumerable<string> Meshes() => Files(MeshFile.Extension);
    public IEnumerable<string> Effects() => Files(Vfx3DDocument.Extension).DistinctBy(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase);

    // A mesh by its file (absolute, from the root or from where the call was made) or its asset name.
    public string Mesh(string which, string? from = null) => File(which, from, MeshFile.Extension, "mesh");

    // An effect, the same way.
    public string Effect(string which, string? from = null) => File(which, from, Vfx3DDocument.Extension, "effect");

    // Whether a name is an effect's: a moment of the game, or it says so, or there is one and no mesh of that name.
    public bool IsEffect(string which, string from)
    {
        if (Filmed.MeansAny(which)) return true;
        var at = which.LastIndexOf('@');
        if (at > 0) which = which[..at];
        if (which.EndsWith(Vfx3DDocument.Extension, StringComparison.OrdinalIgnoreCase)) return true;
        if (which.EndsWith(MeshFile.Extension, StringComparison.OrdinalIgnoreCase) || Source(Path.GetFileNameWithoutExtension(which), Vfx3DDocument.Extension) == null) return false;
        try { return Mesh(which, from) == null; }
        catch (ArtException) { return true; }
    }

    private string File(string which, string? from, string extension, string kind)
    {
        foreach (var folder in new[] { from, Root })
            if (folder != null && Path.Combine(folder, which) is var path)
            {
                if (System.IO.File.Exists(path) && path.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) return Path.GetFullPath(path);
                if (System.IO.File.Exists(path + extension)) return Path.GetFullPath(path + extension);
            }
        var name = Path.GetFileNameWithoutExtension(which);
        if (Source(name, extension) is { } found) return found;
        var near = Files(extension).Select(f => Path.GetFileNameWithoutExtension(f)).Where(n => n.Contains(name, StringComparison.OrdinalIgnoreCase)).Take(12).ToArray();
        throw new ArtException($"no {kind} `{which}`" + (near.Length > 0 ? $"; there is {string.Join(", ", near)}" : ""));
    }

    // A mesh that lies outside the game's folders, a draft of a script's, names its parent, props, items and
    // clips as if it lay in them: what is not beside it is the game's own. parent: another one than it names.
    // The answer: what was found in the game so. absent: where it was looked for first, and is taken from once it is there.
    public string[] Settle(MeshFile mesh, string? parent, List<string> absent)
    {
        if (parent != null)
        {
            if (mesh.Parent == null) throw new ArtException($"`{Path.GetFileNameWithoutExtension(mesh.File)}` names no parent, it has {(mesh.IsRigged ? "bones of its own" : "no bones")}: `parent` is for one that stands on another's");
            mesh.Parent = parent;
        }
        if (IsOwn(mesh.File)) return [];
        var found = new List<string>();
        string At(string path)
        {
            var beside = MeshFile.ResolvePath(mesh.File, path);
            if (System.IO.File.Exists(beside) || Alike(path) is not { } own) return path;
            absent.Add(beside);
            if (!found.Contains(Short(own))) found.Add(Short(own));
            return own;
        }
        if (mesh.Parent != null) mesh.Parent = At(mesh.Parent);
        foreach (var prop in mesh.Props) prop.Path = At(prop.Path);
        foreach (var item in mesh.Items?.Items ?? []) item.Path = At(item.Path);
        foreach (var clip in mesh.Clips.Concat(mesh.OwnClips)) if (clip.Path.Length > 0) clip.Path = At(clip.Path);
        foreach (var effect in mesh.Effects) effect.Path = At(effect.Path);
        return [.. found];
    }

    // The .meta that says how a file is imported: a draft's is that of the game's mesh of its name.
    public string MetaOf(string file)
    {
        if (!System.IO.File.Exists(file + ".meta") && !IsOwn(file) && Source(Path.GetFileNameWithoutExtension(file), MeshFile.Extension) is { } own) file = own;
        return file + ".meta";
    }

    // In a folder of its sources, or a version of such a file that the tool has laid down (Past).
    public bool IsOwn(string file) => Sources.Append(Work).Any(s => !Path.GetRelativePath(s, Path.GetFullPath(file)).StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(Path.GetRelativePath(s, Path.GetFullPath(file))));

    // A file of the game at the end of whose path this one is, else the one of its name.
    private string? Alike(string path)
    {
        path = path.Replace('\\', '/');
        while (path.StartsWith("../", StringComparison.Ordinal) || path.StartsWith("./", StringComparison.Ordinal)) path = path[(path.IndexOf('/') + 1)..];
        var files = Files(Path.GetExtension(path)).ToArray();
        return files.FirstOrDefault(f => f.Replace('\\', '/').EndsWith("/" + path, StringComparison.OrdinalIgnoreCase)) ?? files.FirstOrDefault(f => Path.GetFileName(f).Equals(Path.GetFileName(path), StringComparison.OrdinalIgnoreCase));
    }

    // The files a pattern with a folder of its own fits, `D:/try/okapi_*`; none when it is a name's.
    public string[] Beside(string pattern, string? from)
    {
        pattern = pattern.Replace('\\', '/');
        if (pattern.LastIndexOf('/') is not (>= 0 and var at) || pattern[..at].Contains('*')) return [];
        var (folder, name) = (pattern[..(at + 1)], pattern[(at + 1)..]);
        if (name.EndsWith(MeshFile.Extension, StringComparison.OrdinalIgnoreCase)) name = name[..^MeshFile.Extension.Length];
        foreach (var root in new[] { from, Root })
            if (root != null && Path.GetFullPath(Path.Combine(root, folder)) is var there && Directory.Exists(there))
                return [.. Directory.EnumerateFiles(there, "*" + MeshFile.Extension).Where(f => System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(name, Path.GetFileNameWithoutExtension(f))).Order(StringComparer.OrdinalIgnoreCase)];
        return [];
    }

    // The meshes whose names fit a pattern with `*`; effects where it ends in .vfx3d or no mesh fits.
    public string[] Named(string pattern, string? from = null)
    {
        if (Beside(pattern, from) is { Length: > 0 } beside) return beside;
        string[] Fit(string extension, string name) => [.. Files(extension).Select(f => Path.GetFileNameWithoutExtension(f)).Where(f => System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(name, f)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
        var effects = pattern.EndsWith(Vfx3DDocument.Extension, StringComparison.OrdinalIgnoreCase);
        if (!effects && Fit(MeshFile.Extension, pattern) is { Length: > 0 } names) return names;
        // With the extension: a mesh may have the same name.
        names = [.. Fit(Vfx3DDocument.Extension, effects ? pattern[..^Vfx3DDocument.Extension.Length] : pattern).Select(n => n + Vfx3DDocument.Extension)];
        return names.Length > 0 ? names : throw new ArtException($"no {(effects ? "" : "mesh and no ")}effect is called `{pattern}`");
    }

    // What finds a mesh again in the next call: its name, or its file when it lies outside of the game's folders.
    public string Again(string path, string name) => Source(name, MeshFile.Extension) is { } own && MeshFile.SamePath(own, path) ? name : Short(path) is var file && file.Contains(' ') ? $"\"{file}\"" : file;

    public string Short(string path)
    {
        var relative = Path.GetRelativePath(Root, path);
        return (relative.StartsWith("..", StringComparison.Ordinal) ? path : relative).Replace('\\', '/');
    }

    // Where a game's things look at rest, in degrees from +Z: art.cfg `[look] front`, +z, -z, +x or -x.
    public float Front
    {
        get
        {
            try { return MeshSight.FrontOf(Art); }
            catch (ArgumentException e) { throw new ArtException(e.Message); }
        }
    }

    // ---- what the importers ask for ----

    // The importers work here without a Project: palettes by name from their sources, and the
    // project's own rules for shading.
    public void Use()
    {
        MeshNormals.ForceFlat = Config.FlatNormals;
        IslandWeights.On = Config.IslandWeights;
        MeshDocument.Palettes = Palette;
        MeshPropImports.Documents = _ => null;
        Environment3D.ModelNeutral = Config.ModelNeutral;
        Environment3D.SkyGrain = Config.SkyGrain;
        (Environment3D.GridAcross, Environment3D.GridUp) = (Config.GridAcross, Config.GridUp);
    }

    public string[] PaletteNames() => [.. ByName(MeshPaletteDocument.Extension).Keys.Order(StringComparer.Ordinal)];

    public MeshPalette? Palette(string name)
    {
        lock (_palettes)
        {
            if (Source(name, MeshPaletteDocument.Extension) is not { } path) return null;
            var mark = MeshConvert.FileMark.Of(path);
            if (_palettes.TryGetValue(name, out var known) && known.Mark == mark) return known.Palette;
            var palette = MeshPalette.Load(path, name);
            _palettes[name] = (palette, mark);
            return palette;
        }
    }

    // The light an effect is seen in, and a mesh without a level (Places): a level named by the call, else by
    // art.cfg `[look] level`, else by editor.cfg `[mesh] picture_level`, else the engine's own. A level that
    // sets no light has none of its own to show: the engine's then, and `Unlit` says so.
    public LevelEnvironment Light(string? level)
    {
        Unlit = "";
        if (level == Places.Studio) level = "";
        if (level?.IndexOf('@') is >= 0 and var spot) level = level[..spot];
        if (LevelOf(level) is not { } file) return LevelEnvironment.Defaults;
        var light = LevelAssembly.Environment(file);
        if (light.Enabled) return light;
        Unlit = $"{Path.GetFileName(file.File)} has no `environment`: this is the engine's own light, not the game's";
        return LevelEnvironment.Defaults;
    }

    public string Unlit { get; private set; } = "";

    public LevelFile? LevelOf(string? level)
    {
        if (level == Places.Studio) return null;
        if (string.IsNullOrEmpty(level)) level = Art.GetString("look", "level", Config.PictureLevel);
        if (string.IsNullOrEmpty(level)) return null;
        var path = Path.Combine(Root, level);
        if (!System.IO.File.Exists(path)) path = Source(Path.GetFileNameWithoutExtension(level), ".level") ?? throw new ArtException($"no level `{level}` to light it");
        return LevelFile.Load(path);
    }
}
