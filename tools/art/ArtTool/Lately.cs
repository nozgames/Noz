//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  check changed=true: what the edits since the last whole check broke and mended, in seconds (Broke). Held against the mesh as that
//  check saw it, and not as the last quick one did: what is still broken is told each time. Its first line says what it did not look at.
//  What a whole check saw is kept in the tool's folder, so that a new program knows it: when, the marks of its clips and all else it is
//  made of, and its text.
//

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class Lately
{
    public static readonly Param Param = new("changed", ParamKind.Flag, "in seconds: only what the edits since its last whole check broke or mended");

    private const int Told = 8;
    private static readonly string[] Whole = ["mesh", "all", "full", "picture", "size", "light", "beside", "out"];      // what takes nothing from what a check looks at

    private static string FileOf(Studio studio, string mesh) =>
        Path.Combine(studio.Game.Work, "checked", $"{Path.GetFileNameWithoutExtension(mesh)}.{Mark(Encoding.UTF8.GetBytes(Path.GetFullPath(mesh).ToLowerInvariant()))[..8]}.txt");

    private static string Mark(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes))[..16];

    // All it is made of but its own text, as it is meant to be: a clip's draft goes before its file.
    private static string[] Marks(Studio studio, Model model) =>
        [.. model.Files.Select(Path.GetFullPath).Where(f => !f.Equals(Path.GetFullPath(model.File), StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)
            .Select(f => studio.Drafts.Of(f).Current is var now && File.Exists(now) ? $"{Mark(File.ReadAllBytes(now))} {f}" : $"none {f}")];

    // ---- a whole look at it, by `check` or `ready` ----

    public static void Keep(Studio studio, Model model, Args? args = null, string verdict = "")
    {
        if (args != null && Array.Exists(Check.Call.Params, p => args.Has(p.Name) && !Whole.Contains(p.Name))) return;
        try
        {
            var text = studio.Drafts.Of(model.File).Unsaved ?? File.ReadAllText(model.File);
            // An edit that came while it was looked at is not what was seen; nor is a mesh of a revision.
            if (!ReferenceEquals(studio.Made(model.File, text), model)) return;
            var file = FileOf(studio, model.File);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var own = $"{file}.{Environment.ProcessId}.{Environment.CurrentManagedThreadId}";
            File.WriteAllText(own, $"{DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}\t{verdict}\n{string.Join('\n', Marks(studio, model))}\n\n{text}");
            File.Move(own, file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArtException) { }       // then the next quick check goes by an older one, and says which
    }

    // ---- the quick one ----

    public static Answer Run(Studio studio, Args args)
    {
        if (Check.Call.Params.FirstOrDefault(p => args.Has(p.Name) && p.Name is not ("mesh" or "changed" or "full" or "picture") && p.Name != Cameras.Param.Name) is { } more)
            throw new ArtException($"changed=true picks its own poses and holds the mesh against its last whole check: `{more.Name}` is for a check without it");
        var names = args.List("mesh").SelectMany(n => n.Contains('*') ? studio.Game.Named(n, args.From) : [n]).Distinct().ToArray();
        if (Array.Find(names, n => ClipFaults.Parse(n) != null || Filmed.Means(n) || n.Contains('@') || studio.Game.IsEffect(n, args.From)) is { } other) throw new ArtException($"changed=true is for a mesh as it is now, `{other}` is none: check {other}");
        var (text, broken, missed) = (new StringBuilder(), 0, 0);
        foreach (var name in names)
            try { broken += One(studio, name, args, text) ? 1 : 0; }
            catch (Exception e) when (names.Length > 1) { text.Append($"{name}: {Unforeseen.Tell($"check {name} changed=true", e)}\n"); missed++; }
        return new Answer { Text = text.ToString().TrimEnd(), Failed = missed == names.Length, Code = missed > 0 ? 2 : broken > 0 ? 1 : 0 };
    }

    private static bool One(Studio studio, string name, Args args, StringBuilder text)
    {
        var model = studio.Model(name, args.From);
        var again = studio.Game.Again(model.File, model.Name);
        var (before, then, stands, others) = Before(studio, model, again);
        var change = new Difference(before, model);
        string[] all = [.. model.Rigged ? model.Played : []];
        model.Readable(out var unread);
        var beside = others.Length == 0 ? "" : $"also another one since then, and not looked at: {string.Join(", ", others.Take(4).Select(studio.Game.Short))}{(others.Length > 4 ? $" and {others.Length - 4} more" : "")}{(others.Any(o => o.EndsWith(AnimFile.Extension, StringComparison.OrdinalIgnoreCase)) ? $" (a clip: check {again}:<clip>)" : "")}\n";
        if (!change.Any)
        {
            text.Append($"{name}: nothing in it has changed since {then}, so NOTHING WAS LOOKED AT; what that found still stands{(stands.Length > 0 ? $": {stands}" : "")} (whole: check {again})\n{beside}");
            return false;
        }
        var its = new Broke(studio, before, model, args);
        string reached = its.Faces == 0 ? $"{Steps.Of(its.Gone, "faces")} gone" : its.Gone > its.Faces ? $"{Steps.Of(its.Faces, "faces")} and {its.Gone - its.Faces} gone" : Steps.Of(its.Faces, "faces");
        string[] not = [.. all.Length > its.Clips.Length ? [its.Clips.Length == 0 ? $"its {Steps.Of(all.Length, "clips")}" : $"{all.Length - its.Clips.Length} of its {Steps.Of(all.Length, "clips")}"] : Array.Empty<string>(), "what lies further off", $"what was so at that check already{(stands.Length > 0 ? $", which said: {stands}" : ", whatever it was")}", "whether it is like the approved ones and has what the game needs", .. model.Rigged ? ["the twist test"] : Array.Empty<string>(), .. SwingThrough.Swings(model) ? ["what swings"] : Array.Empty<string>()];
        text.Append($"{name}: {(its.Worse.Count == 0 ? "nothing newly broken" : $"newly broken in {Steps.Of(its.Worse.Count, "places")}")}{(its.Mended.Count > 0 ? $", {its.Mended.Count} mended" : "")}"
            + $" by what changed since {then}{(its.Faces + its.Gone > 0 ? $" ({reached})" : "")}; looked at: holes, borders and islands all round, seams with the arms raised, cloth, light, joints and the ends of its limbs near it, at rest{(its.Clips.Length > 0 ? $" and in {string.Join(", ", its.Clips)}, which bend that most" : "")}"
            + $"; NOT LOOKED AT: {string.Join(", ", not)} (whole, once at the end: check {again}{(model.Rigged ? $", rig {again}" : "")}, or ready {again})\n");
        text.Append(beside);
        if (unread.Length > 0) text.Append($"{Steps.Of(unread.Length, "clips")} can't be read: {string.Join("; ", unread.Take(4))}{(unread.Length > 4 ? $"; and {unread.Length - 4} more" : "")}\n");
        for (var i = 0; i < Math.Min(Told, its.Worse.Count); i++) text.Append($"{i + 1}. {its.Worse[i].TrimStart('!', ' ')}\n");
        if (its.Worse.Count > Told) text.Append($"and {its.Worse.Count - Told} more\n");
        if (its.Uncaused) text.Append($"{Broke.NoCause}: check {again}\n");
        foreach (var line in its.Unseen) text.Append(line).Append('\n');
        if (its.Mended.Count > 0) text.Append($"mended: {string.Join("; ", its.Mended.Take(Told))}{(its.Mended.Count > Told ? $"; and {its.Mended.Count - Told} more" : "")}\n");
        return its.Worse.Count > 0;
    }

    // As its last whole check saw it; where there was none, as git has it, or its file.
    private static (Model Model, string Then, string Stands, string[] Others) Before(Studio studio, Model model, string again)
    {
        var file = FileOf(studio, model.File);
        if (File.Exists(file) && File.ReadAllText(file) is var kept && kept.IndexOf("\n\n", StringComparison.Ordinal) is > 0 and var end)
        {
            var lines = kept[..end].Split('\n');
            var (when, stands) = lines[0].Split('\t') is [var at, var said, ..] ? (at, said) : (lines[0], "");
            var were = lines.Skip(1).ToHashSet(StringComparer.Ordinal);
            string[] now = Marks(studio, model);
            // Each by its path: what is another one, and what is there no more or only now.
            string[] others = [.. now.Where(m => !were.Contains(m)).Concat(were.Where(m => !now.Contains(m))).Select(m => m[(m.IndexOf(' ') + 1)..]).Distinct(StringComparer.OrdinalIgnoreCase)];
            var day = DateTime.Now.ToString("yyyy-MM-dd ", CultureInfo.InvariantCulture);
            return (studio.Made(model.File, kept[(end + 2)..]), $"its whole check at {(when.StartsWith(day, StringComparison.Ordinal) ? when[day.Length..] : when)}", stands, others);
        }
        try { return (studio.At(model.File, "HEAD"), "HEAD (no whole check of it is known)", "", []); }
        catch (ArtException) { }
        if (studio.Drafts.Of(model.File).Unsaved == null) throw new ArtException($"{model.Name}: no whole check of it is known and git has none, so nobody knows what changed: check {again} first, changed=true after your edits");
        return (studio.At(model.File, "file"), "its file (no whole check of it is known)", "", []);
    }
}
