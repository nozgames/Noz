//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What every call works with: the game, the engine once a picture needs it, and the meshes as they
//  are now: with this program's unsaved edits, else from their files. A mesh is made again only when
//  a file it is made from has changed. `name@revision` is the mesh as git has it there, `name@file` as
//  it is on disk.
//

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using NoZ.Editor.Graphics3D;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;

namespace NoZ.Art;

public sealed class Studio(Game game) : IDisposable
{
    private const int KeptModels = 24;
    private const int KeptPictures = 400;
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(16);      // of the clock that files are dated by

    public readonly Game Game = game;
    public readonly Drafts Drafts = new(game);
    public readonly Library Library = new(game);
    private readonly MeshPast _past = new(Path.Combine(game.Work, "past"));
    private Host? _host;
    private readonly List<(string Key, string Stamp, Model Model)> _models = [];
    private readonly object[] _making = [.. Enumerable.Range(0, 32).Select(_ => new object())];      // a mesh is made once, whoever asks for it at the same time
    private readonly object _files = new();             // the numbers and folders of what this writes
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private int _picture;
    private bool _swept;

    // The engine's, which is this one thread's alone. Another one asks for a picture with Drawn.
    public Host Host => OnThread ? _host ??= new Host(Game) : throw new InvalidOperationException("the engine is another thread's");
    public Player Player { get; } = new();
    public Cinema Cinema { get; } = new(game);

    // Before each call: what the engine and the importers were started with, and has changed since (the shaders, which it
    // is started anew for, editor.cfg). The rest is looked at where it is used.
    public void Fresh()
    {
        if (Game.Fresh())
        {
            lock (_models) _models.Clear();
            Game.Use();
        }
        if (OnThread) Current();
    }

    private void Current()
    {
        if (_host == null || _host.IsCurrent) return;
        Log.Info("The shaders have changed: the engine starts anew.");
        var old = _host;
        _host = null;
        old.Dispose();
    }

    // Between calls.
    public void Idle() => _host?.Idle();

    // After each. A call beside others holds nothing of the engine's.
    public void Settle() { if (OnThread) _host?.Settle(); }

    // ---- calls side by side (Server) ----

    // How work comes to the engine's thread; null: every call is on it.
    public Action<Action>? Post;
    private bool OnThread => Environment.CurrentManagedThreadId == _thread;

    private void Drawn(Action work)
    {
        if (OnThread) { work(); return; }
        var done = new TaskCompletionSource();
        var queued = Spent.On(Spent.Queued);
        Post!(Spent.Carried(() =>
        {
            queued.Dispose();
            try { Current(); work(); done.SetResult(); }
            catch (Exception e) { done.SetException(e); }
        }));
        using (Doing.For("the engine's thread, which draws and does one thing after the other")) done.Task.GetAwaiter().GetResult();
    }

    // These shots' pictures.
    public void Take(IReadOnlyList<Shot> shots, string? light)
    {
        using var spent = Spent.On(Spent.Drawn);
        Drawn(() => new Photographer(Host, Game).Take(shots, light));
    }

    // ---- meshes ----

    // `which` is a mesh's name or file, with or without @revision.
    // args: a call's, whose `parent` it stands on in place of its own.
    public Model Model(string which, string from, Args? args = null)
    {
        var model = Plain(which, from, args);
        if (args != null && (Jointed.Asked(args) || Silhouette.Asked(args))) return Jointed.In(args, args.Has(Held.Param.Name) ? Held.In(this, model, Held.Of(Game, model, "", args), from) : model);
        if (args?.Text(As.Name) is { Length: > 0 } other) model = model.As(Plain(other, from, null));
        return args?.Has(Held.Param.Name) == true ? Held.In(this, model, Held.Of(Game, model, "", args), from) : model;
    }

    private Model Plain(string which, string from, Args? args)
    {
        var (path, revision) = Split(which, from);
        var parent = args?.Text(Parent.Name) is { Length: > 0 } other ? Game.Mesh(other, from) : null;
        if (parent != null && revision != null) throw new ArtException("`parent` is for a mesh as it is now, not for a revision");
        if (args?.Text(Set.Name) is { Length: > 0 } setting)
        {
            if (revision != null) throw new ArtException("`set` is for a mesh as it is now, not for a revision");
            return Made(path, With(path, setting, parent), parent: parent);
        }
        return revision == null ? Made(path, Drafts.Of(path).Unsaved, parent: parent) : At(path, revision);
    }

    // The mesh with another in a prop's place, for this call's picture: no draft, no file.
    public Model Holding(Model model, MeshPropBinding prop, string file)
    {
        var now = Drafts.Of(model.File).Unsaved;
        var own = MeshFile.Parse(now ?? File.ReadAllText(model.File), model.File);
        if (own.Props.Find(p => p.Name == prop.Name) is not { } its) throw new ArtException($"`{prop.Name}` is held in {Path.GetFileName(prop.DeclaredIn)}, not in {Path.GetFileName(model.File)} itself: look at that one");
        its.Path = file;
        return Made(model.File, own.Write());
    }

    // The mesh's text with a setting changed, for this call's picture: no draft, no file.
    private string With(string path, string setting, string? parent)
    {
        var now = Drafts.Of(path).Unsaved;
        var model = Made(path, now, parent: parent);
        var own = MeshFile.Parse(now ?? File.ReadAllText(path), path);
        if (own.FaceCount == 0) throw new ArtException($"{model.Name} has no surface of its own: `set` changes nothing on it");
        var work = new Steps(own, Game.Palette(model.Source.Palette));
        work.Do("set " + setting);
        return work.Mesh.Write();
    }

    public static readonly Param Set = new("set", ParamKind.Text, "the picture with a setting of the mesh changed, as edit's step takes it, and nothing written: set=island_normals=1, set=\"smooth_angle=30 shading=own\". Its props keep theirs");

    public static readonly Param As = new("as", ParamKind.Text, "the mesh this one is a copy of: judged by that one's name, its clips (art.cfg [plays]), test poses, needs and approved ones");

    // One line under an answer about a copy.
    public static Answer Judged(Answer answer, Args args)
    {
        if (args.Text(As.Name) is { Length: > 0 } other) answer.Text = $"{answer.Text.TrimEnd()}\njudged as {other}: by its clips, test poses, needs and approved ones";
        return answer;
    }

    public static readonly Param Parent = new("parent", ParamKind.Text, "for this call: the mesh stands on this one's bones and clips, not on the parent it names. A draft outside the game's folders finds its parent there by itself");

    // The asset's own file, also of a mesh as it was at a revision, which lies in the tool's folder: what git is asked
    // about. Hash: that revision, "" for one as it is now.
    public (string Path, string Hash) Own(string path) { lock (_past) return _past.Own(path); }

    // A revision by its hash: HEAD is another one after a commit.
    public static string HashOf(string path, string revision)
    {
        if (revision == "file") return revision;
        try { return MeshPast.HashOf(path, revision); }
        catch (InvalidDataException e) { throw new ArtException(e.Message + ", and no mesh or clip"); }
    }

    // The mesh as it was at a git revision, with all it is made from (MeshPast) and its clips.
    public Model At(string path, string revision)
    {
        using var spent = Spent.On(Spent.Older);
        path = Own(path).Path;
        if (revision == "file") return Made(path, File.ReadAllText(path), revision);
        var hash = HashOf(path, revision);
        var model = Made(Then(() => _past.Mesh(path, hash)), null, hash, clip => Then(() => _past.Other(clip, path, hash)));
        // All its clips at once: git by itself for each takes longer than all that is asked of them.
        lock (_past) _past.Others(model.Source.AllClipFiles(), path, hash);
        return model;

        string Then(Func<string> file)
        {
            try { using (Doing.For("the files of a revision, out of git")) lock (_past) return file(); }
            catch (InvalidDataException e) { throw new ArtException(e.Message.Replace(hash, revision)); }
        }
    }

    // A clip that is not a file of the game: under the tool's own folder, by what is in it.
    public string Kept(string name, string text)
    {
        var path = KeptPath(text, name);
        if (File.Exists(path)) return path;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    public string KeptPath(string key, string name)
    {
        var folder = Path.Combine(Game.Work, "clips");
        // Not what another call may be writing or reading right now.
        lock (_files)
        {
            if (!_swept && Directory.Exists(folder))
                foreach (var old in new DirectoryInfo(folder).GetDirectories().OrderByDescending(d => d.CreationTimeUtc).Skip(KeptPictures).Where(d => d.CreationTimeUtc < DateTime.UtcNow.AddHours(-1)))
                    try { old.Delete(recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            _swept = true;
        }
        return Path.Combine(folder, Hash(key), Path.GetFileNameWithoutExtension(name) + ".anim");
    }

    public (string Path, string? Revision) Split(string which, string from)
    {
        var at = which.LastIndexOf('@');
        return at > 0 ? (Game.Mesh(which[..at], from), which[(at + 1)..]) : (Game.Mesh(which, from), null);
    }

    public Model Made(string path, string? text, string revision = "", Func<string, string>? then = null, string? parent = null)
    {
        // By what is in it, wherever that stands: a draft that was saved is the same mesh, and all that is known of it stays.
        if (text == null && revision.Length == 0 && File.Exists(path)) text = File.ReadAllText(path);
        NoZ.Art.Model.Front = Game.Front;
        var key = FormattableString.Invariant($"{path}|{(text == null ? "" : Hash(text))}|{revision}|{parent}|{NoZ.Art.Model.Front}");
        lock (_making[(uint)key.GetHashCode() % _making.Length]) return Made(key, path, text, revision, then, parent);
    }

    // One nobody asks for twice: it takes no other's place among those that are kept.
    public Model Copy(string path, string text) => Read(path, text, Drafts.Now, null, true);

    private Model Made(string key, string path, string? text, string revision, Func<string, string>? then, string? parent)
    {
        (string Key, string Stamp, Model Model) known;
        lock (_models) known = _models.Find(m => m.Key == key);
        if (known.Model != null)
        {
            var same = !known.Model.Mixed && known.Stamp == Stamp(known.Model, text != null) && known.Model.Turns?.Said == Turns.SaidIn(Game.Art);
            lock (_models)
            {
                _models.RemoveAll(m => m.Key == key);
                if (same) _models.Add(known);
            }
            if (same) return known.Model;
        }
        // A clip that is a draft is shown as that; `@file` and a revision have none.
        if (revision.Length == 0) then ??= Drafts.Now;
        Game.Use();
        var began = DateTime.UtcNow - Tick;
        var model = Read(path, text, then, parent, revision.Length == 0);
        var stamp = Stamp(model, text != null);
        // The stamp would be the new file's and the mesh the old one's: it is made anew for the next who asks.
        if (revision.Length == 0 && model.Files.Any(f => File.GetLastWriteTimeUtc(f) >= began && !f.Equals(model.File, StringComparison.OrdinalIgnoreCase))) return model;
        lock (_models)
        {
            _models.Add((key, stamp, model));
            if (_models.Count > KeptModels) _models.RemoveAt(0);
        }
        return model;
    }

    public int Models { get { lock (_models) return _models.Count; } }

    // All but the meshes that were asked for last, with all that is known of them.
    public void Forget(int left) { lock (_models) if (_models.Count > left) _models.RemoveRange(0, _models.Count - left); }

    // drafts: what it holds and stands on is shown as it is meant to be, too.
    private Model Read(string path, string? text, Func<string, string>? at, string? parent, bool drafts)
    {
        try { return new Model(Game, path, text, at, parent, drafts ? file => Drafts.Of(file).Unsaved : null); }
        catch (Exception e) when (e is KdlException or InvalidDataException) { throw new ArtException(e.Message); }
    }

    // told: its own text is in its key, so neither its file nor its draft, which is another one after each edit, says anything of it.
    private string Stamp(Model model, bool told)
    {
        var stamp = new StringBuilder();
        // What was once never changes.
        if (!_past.Has(model.File)) 
        {
            string[] files = [.. told ? model.Files.Where(f => !f.Equals(model.File, StringComparison.OrdinalIgnoreCase)) : model.Files];
            foreach (var file in files) stamp.Append(MeshConvert.FileMark.Of(file)).Append(' ');
            stamp.Append(Drafts.Stamp(files)).Append(' ');
        }
        if (Game.Source(model.Source.Palette, MeshPaletteDocument.Extension) is { } palette) stamp.Append(MeshConvert.FileMark.Of(palette));
        return stamp.ToString();
    }

    private static string Hash(string text) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];

    private readonly ConcurrentDictionary<string, (string Mark, string? Said)> _forms = new(StringComparer.OrdinalIgnoreCase);

    // What is to say of the file's form (MeshFileFormat); null when it is as the editor writes it.
    public string? Form(string which, string from)
    {
        var (path, revision) = Split(which, from);
        if (revision != null || !File.Exists(path)) return null;
        var mark = MeshConvert.FileMark.Of(path);
        if (_forms.TryGetValue(path, out var known) && known.Mark == mark) return known.Said;
        string? said = null;
        try { said = MeshFileFormat.Canonical(File.ReadAllText(path), path) == null ? null : "not written as the editor would"; }
        catch (Exception e) when (e is KdlException or InvalidDataException) { }
        _forms[path] = (mark, said);
        return said;
    }

    // A file's text at a git revision.
    public static string TextAt(string path, string revision)
    {
        if (revision == "file") return File.ReadAllText(path);
        try { return MeshPast.TextAt(path, revision); }
        catch (InvalidDataException e) { throw new ArtException(e.Message); }
    }

    public static (int Code, string Output, string Error) Git(string folder, params string[] arguments)
    {
        try { return MeshPast.Git(folder, arguments); }
        catch (InvalidDataException e) { throw new ArtException(e.Message); }
    }

    // ---- effects ----

    // By name or file, as it is now, at a revision or as it was `@approved` (the commit in its group's row).
    // like: seen as that moment of the game was.
    public Effect Effect(string which, Args args, Filmed? like = null)
    {
        var at = which.LastIndexOf('@');
        var path = Game.Effect(at > 0 ? which[..at] : which, args.From);
        if (at > 0 && which[at..] == "@approved") which = which[..(at + 1)] + (ApprovedAt(path) ?? throw new ArtException($"{which[..at]}: no approved version is named, in the guide's row of its group (art.cfg [vfx] guide, [vfx <name>] group)"));
        return new Effect(this, which, path, at > 0 && HashOf(path, which[(at + 1)..]).Length > 0 ? TextAt(path, which[(at + 1)..]) : File.ReadAllText(path), args, like);
    }

    // The commit in which the user approved it, as the guide says.
    public string? ApprovedAt(string effect) =>
        Setting.Own(Game.Art, Path.GetFileNameWithoutExtension(effect), "group") is { } group ? Style.Of(Game)?.RowsOf(group).Select(r => r.Approved).FirstOrDefault(a => a != null) : null;

    // ---- pictures ----

    // A sheet of meshes for an answer, which says in what light they stand.
    public void Sheet(Answer answer, IReadOnlyList<IReadOnlyList<Cell>> rows, string name, Args args, Func<int, Image<Rgba32>>? under = null)
    {
        answer.Pictures.Add(Sheet(rows, name, args, under));
        var tint = args.List("weights").Length > 0;
        var light = tint ? "plain, no paint and no shadow: the colours are shares of a bone" : LeakSight.Words;
        if (!args.Flag("leaks") && !tint) Drawn(() => light = Host.Places.Of(args.Text("light")) is var (place, why) && place != null ? Host.Places.Words(place) : why);
        if (!Silhouette.Asked(args)) answer.Text = answer.Text.TrimEnd() + "\nlight: " + light;
    }

    // Takes every cell's picture and puts them on one sheet, in the call's `out` or the tool's own folder.
    // under: a strip below them, made for the sheet's width.
    public string Sheet(IReadOnlyList<IReadOnlyList<Cell>> rows, string name, Args args, Func<int, Image<Rgba32>>? under = null)
    {
        // A film's pictures are there: the engine isn't started for them.
        if (rows.Any(r => r.Any(c => c.Shot.Image == null))) foreach (var lit in rows.SelectMany(r => r).Select(c => c.Shot).GroupBy(s => s.Light)) Take([.. lit], lit.Key ?? args.Text("light"));
        using var sheet = Art.Sheet.Compose(rows, under);
        var path = Save(sheet, name, args);
        AtPixel.Keep(path, rows);
        return path;
    }

    public string Save(Image<Rgba32> image, string name, Args args)
    {
        string path;
        if (args.Text("out") is { Length: > 0 } wanted)
        {
            path = Path.GetFullPath(Path.Combine(args.From, wanted));
            if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) throw new ArtException($"out: `{wanted}` is no .png");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        }
        else
        {
            var folder = Directory.CreateDirectory(Path.Combine(Game.Work, "pictures"));
            lock (_files)
            {
                if (_picture == 0)
                {
                    var old = folder.GetFiles("*.png").OrderBy(f => f.LastWriteTimeUtc).ToArray();
                    _picture = old.Select(f => int.TryParse(Path.GetFileNameWithoutExtension(f.Name).Split('_')[0], out var n) ? n : 0).DefaultIfEmpty(0).Max();
                    foreach (var file in old.Take(Math.Max(old.Length - KeptPictures, 0))) file.Delete();
                }
                path = Path.Combine(folder.FullName, $"{++_picture:0000}_{name}.png");
            }
        }
        using var spent = Spent.On(Spent.Packed);
        image.SaveAsPng(path, new PngEncoder { CompressionLevel = PngCompressionLevel.BestSpeed });     // a third of the time, a little larger
        return path;
    }

    public void Dispose()
    {
        Player.Dispose();
        _host?.Dispose();
    }
}
