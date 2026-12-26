//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  list: which meshes the game has, by folder, and what of them is not finished yet: drafts nobody saved, files nobody
//  imported, files that are not in the last commit. So nobody has to go through folders or ask git for it.
//

using System.Text;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class Things
{
    public static readonly Call Call = new("list",
        "Which meshes (or effects) the game has, by folder; of a few of them their size, parts, props and clips, of one also what lies in layers; and what is not finished: drafts not saved, files not imported, files not committed. `colours`: the palette in a picture, each gradient with its name.",
        [
            new("what", ParamKind.Text, "a name, or a part of one with `*`: okapi_*, *hat*, *.vfx3d, several with commas (default: every mesh); `colours`, or `colours:*skin*` some of the palette's", Main: true),
        ], Run);

    private const int Whole = 8, InFolder = 60;

    private static Answer Run(Studio studio, Args args)
    {
        var game = studio.Game;
        var what = args.Text("what")?.Trim() is { Length: > 0 } asked ? asked : "*";
        if (PaletteSheet.Means(what)) return PaletteSheet.Run(studio, what, args);
        string[] names = what == "*" ? [.. game.ByName(MeshFile.Extension).Keys] : [.. what.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).SelectMany(one => one.Contains('*') ? game.Named(one, args.From) : [one]).Distinct(StringComparer.OrdinalIgnoreCase)];
        var effects = names.Length > 0 && names.All(n => game.IsEffect(n, args.From));
        var text = new StringBuilder();
        if (what != "*" && names.Length <= Whole && !effects)
            foreach (var name in names) text.Append(Look.Describe(studio.Model(name, args.From), name, whole: true, clips: int.MaxValue)).Append(" (").Append(game.Short(game.Mesh(name, args.From))).Append(")\n").Append(names.Length == 1 && Layers.Said(studio.Model(name, args.From).Body) is { Length: > 0 } layers ? layers + "\n" : "");
        else
            foreach (var folder in names.GroupBy(n => game.Short(Path.GetDirectoryName(effects ? game.Effect(n, args.From) : game.Mesh(n, args.From))!)).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
                text.Append($"{folder.Key} ({folder.Count()}): {Look.Few([.. folder.Select(n => Path.GetFileNameWithoutExtension(n)).Order(StringComparer.OrdinalIgnoreCase)], what == "*" ? InFolder : int.MaxValue)}\n");
        text.Append(Open(studio));
        return new Answer { Text = text.ToString().TrimEnd() };
    }

    // Of everything, whatever was asked for: it is what somebody forgets.
    private static string Open(Studio studio)
    {
        var (game, text) = (studio.Game, new StringBuilder());
        void Say(string title, IEnumerable<string> paths, string step)
        {
            string[] all = [.. paths.Select(game.Short).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
            if (all.Length > 0) text.Append($"{title}: {Look.Few(all)}{step}\n");
        }
        Say("drafts, not saved", studio.Drafts.Unsaved().Select(d => d.Path), " (`save`)");
        Say("saved, not imported", studio.Drafts.NotImported.Where(File.Exists), " (`import`)");
        var own = game.Sources.Where(s => !game.Short(s).Equals(s.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase) && Directory.Exists(s)).ToArray();
        if (own.Length > 0 && Studio.Git(game.Root, ["-c", "core.quotepath=off", "status", "--porcelain", "--ignore-submodules", "--", .. own]) is (0, var said, _))
            Say("not committed", said.Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(l => l.Length > 3).Select(l => Path.Combine(game.Root, l[3..].Trim().Trim('"').Split(" -> ")[^1])).Where(f => f.EndsWith(MeshFile.Extension, StringComparison.OrdinalIgnoreCase) || f.EndsWith(AnimFile.Extension, StringComparison.OrdinalIgnoreCase) || f.EndsWith(".vfx3d", StringComparison.OrdinalIgnoreCase) || f.EndsWith("/")), "");
        return text.ToString();
    }
}
