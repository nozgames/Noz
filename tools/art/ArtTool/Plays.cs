//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Who plays which clip: meshes that share their parent's clips don't all play every one of them. art.cfg's
//
//      [plays]
//      wave_slow = zebra               a clip, and the meshes that play it
//      hop_* = zebra, lion*            `*` stands for any part of a name; a line without one goes before one with it
//
//  A clip no line names is everybody's, and a mesh plays what its own file lists. Calls that go over all clips of
//  a mesh leave out what only others play, and say so; asked for by its name, a clip is looked at all the same. A
//  name in there that nothing has any more is told.
//

using System.Text;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class Plays
{
    private const string Group = "plays";

    private static (string Clip, string[] Meshes)[] Lines(Game game) =>
        [.. game.Art.GetKeys(Group).Select(k => (k, game.Art.GetString(Group, k, "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))).OrderBy(l => l.k.Contains('*'))];

    private static bool Fits(string pattern, string name) => System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(pattern, name);

    // Whether a mesh of this name plays the clip, as art.cfg says it.
    public static bool Has(Game game, string mesh, string clip) =>
        Lines(game) is var lines && lines.FirstOrDefault(l => Fits(l.Clip, clip)) is { Meshes: { } first } line
            // Several lines with `*` may name it: whoever is in one of them.
            ? (line.Clip.Contains('*') ? lines.Where(l => Fits(l.Clip, clip)).SelectMany(l => l.Meshes) : first).Any(m => Fits(m, mesh)) : true;

    public static bool Has(Game game, string mesh, MeshFile source, MeshClipRef clip) => source.Parent == null || clip.Own || Has(game, mesh, clip.Name);

    // For a call that went over all clips of it, or those that fit: how many were left out ...
    public static string Left(Model model, string which = "*") => Left(model, model.Clips.Except(model.Played).Where(c => Fits(which, c)));

    public static string Left(Model model, IEnumerable<string> clips) =>
        clips.ToArray() is { Length: > 0 } left ? $"left out {left.Length} clip{(left.Length > 1 ? "s" : "")} that {model.Name} doesn't play (art.cfg [{Group}]): {Look.Few(left, 6)}; asked for by name, one is looked at\n" : "";

    // ... and what is wrong with the list.
    public static string Note(Game game, Model model, string which = "*") =>
        Left(model, which) + (Stale(game) is { Length: > 0 } stale ? $"art.cfg [{Group}] is out of date: {string.Join("; ", stale)}\n" : "");

    // Each line once, however many meshes were looked at.
    public static void Once(StringBuilder text, StringBuilder left)
    {
        foreach (var line in left.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Distinct()) text.Append(line).Append('\n');
    }

    // ---- what is in it and nowhere else ----

    private static readonly Dictionary<string, (string Stamp, string[] Clips)> _clips = new(StringComparer.OrdinalIgnoreCase);

    private static string[] Stale(Game game)
    {
        var (said, meshes) = (new List<string>(), Lines(game).Length > 0 ? game.ByName(MeshFile.Extension) : []);
        foreach (var (clip, names) in Lines(game))
        {
            var files = new List<string>();
            foreach (var name in names)
            {
                var its = name.Contains('*') ? [.. meshes.Where(m => Fits(name, m.Key)).Select(m => m.Value)] : meshes.TryGetValue(name, out var one) ? [one] : Array.Empty<string>();
                if (its.Length == 0) said.Add($"there is no mesh `{name}` ({clip})"); else files.AddRange(its);
            }
            if (names.Length == 0) said.Add($"{clip} names no mesh");
            else if (files.Count > 0 && !files.Exists(f => ClipsOf(game, f).Any(c => Fits(clip, c)))) said.Add($"{string.Join(", ", names)} {(names.Length > 1 ? "have" : "has")} no clip `{clip}`");
        }
        return [.. said];
    }

    // Read again when it or what it stands on has changed.
    private static string[] ClipsOf(Game game, string file)
    {
        lock (_clips) if (_clips.TryGetValue(file, out var known) && known.Stamp == Stamp(known.Stamp.Split('|').Where((_, i) => i % 2 == 0))) return known.Clips;
        var (files, absent) = (new List<string> { file }, new List<string>());
        string[] clips;
        try
        {
            var mesh = MeshFile.Load(file);
            game.Settle(mesh, null, absent);
            for (var (at, up) = (file, mesh.Parent); up != null && files.Count < 8; )
            {
                at = MeshFile.ResolvePath(at, up);
                files.Add(at);
                up = File.Exists(at) ? MeshFile.Load(at).Parent : null;
            }
            clips = [.. MeshFile.Resolve(mesh).Clips.Select(c => c.Name)];
        }
        catch (Exception e) when (e is KdlException or InvalidDataException or IOException) { return []; }      // read again at the next call
        lock (_clips) _clips[file] = (Stamp(files.Concat(absent)), clips);
        return clips;
    }

    private static string Stamp(IEnumerable<string> files) => string.Join('|', files.SelectMany(f => new[] { f, MeshConvert.FileMark.Of(f) }));
}
