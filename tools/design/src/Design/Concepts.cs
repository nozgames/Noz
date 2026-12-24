using System.Text;
using System.Text.Json;
using static NoZ.Design.Html;

namespace NoZ.Design;

// Concept art on the site. A thing's concepts are the files under design/images/<id>/concepts/ (sub
// folders too), captioned by design/images/<id>/concepts.json beside that folder; the ones of no
// thing are under design/concepts/<topic>/,
// captioned by the one design/concepts.json beside it (/concepts). The captions file is an array in
// display order of { "file", "title", "note" }, "file" a path relative to the concepts folder
// ("body/views/front.png", "mood/dusk.png"); a file it does not list comes after the listed ones
// under its file name. Shown: pictures (png, jpg, webp) and clips (mp4); never prompts (.txt) or
// sheets (.html). An entry whose note starts "Retired" or "Not chosen" is left out (nothing retired
// on the site). Each folder is a group headed by its path. A Git LFS pointer (a worktree's copy of a
// file it has not pulled) is not shown, so a site run from a worktree never shows a broken picture.
public static class Concepts
{
    // File: the path relative to the concepts folder, '/' between folders.
    public sealed record Item(string File, string Url, string Title, string Note, bool Video);

    // Path "": the concepts folder's own files; else a sub folder's path ("body/views").
    public sealed record Group(string Path, IReadOnlyList<Item> Items);

    sealed record Caption(string? File, string? Title, string? Note);

    // A group shows this many, the rest behind "Show all n".
    public const int Folded = 8;

    static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public static string? ContentType(string file) => System.IO.Path.GetExtension(file).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".webp" => "image/webp",
        ".mp4" => "video/mp4",
        _ => null,
    };

    static bool IsVideo(string file) => System.IO.Path.GetExtension(file).Equals(".mp4", StringComparison.OrdinalIgnoreCase);

    // A pointer is a few hundred bytes of text: "version https://git-lfs.github.com/spec/v1", its oid, its size.
    public static bool IsLfsPointer(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length > 1024) return false;
        var head = new byte[23];
        using var f = info.OpenRead();
        var n = f.Read(head, 0, head.Length);
        return Encoding.ASCII.GetString(head, 0, n).StartsWith("version https://git-lfs", StringComparison.Ordinal);
    }

    // An entry the gallery leaves out: a concept not taken (the user wants nothing retired on the site).
    static bool Dropped(Caption c) =>
        c.Note != null && (c.Note.StartsWith("Retired", StringComparison.OrdinalIgnoreCase) || c.Note.StartsWith("Not chosen", StringComparison.OrdinalIgnoreCase) || c.Note.StartsWith("Replaced", StringComparison.OrdinalIgnoreCase));

    // The groups of a concepts folder: the listed files in the captions' order, each folder a group
    // where its first file comes, then the files no entry names, by path. url: the folder's address
    // ("/images/play.ball/concepts").
    public static List<Group> Read(string dir, string captions, string url)
    {
        if (!Directory.Exists(dir)) return [];
        var files = Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
            .Where(f => ContentType(f) != null && !IsLfsPointer(f))
            .Select(f => System.IO.Path.GetRelativePath(dir, f).Replace('\\', '/'))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var items = new List<Item>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Item Make(string file, Caption? c) => new(file, url + "/" + string.Join('/', file.Split('/').Select(Uri.EscapeDataString)),
            string.IsNullOrWhiteSpace(c?.Title) ? System.IO.Path.GetFileName(file) : c.Title!, c?.Note ?? "", IsVideo(file));
        foreach (var c in Captions(captions))
        {
            var file = c.File!.Replace('\\', '/').TrimStart('/');
            if (!seen.Add(file)) continue;            // a file's first entry decides, a dropped one too
            if (Dropped(c) || !files.Contains(file)) continue;
            items.Add(Make(files.First(f => string.Equals(f, file, StringComparison.OrdinalIgnoreCase)), c));
        }
        foreach (var file in files.OrderBy(f => f.Count(ch => ch == '/')).ThenBy(f => f, StringComparer.OrdinalIgnoreCase))
            if (seen.Add(file)) items.Add(Make(file, null));
        return [.. items.GroupBy(i => Folder(i.File)).Select(g => new Group(g.Key, [.. g]))];
    }

    static string Folder(string file)
    {
        var slash = file.LastIndexOf('/');
        return slash < 0 ? "" : file[..slash];
    }

    static List<Caption> Captions(string path)
    {
        if (!File.Exists(path) || IsLfsPointer(path)) return [];
        try { return JsonSerializer.Deserialize<List<Caption>>(File.ReadAllText(path), Json)?.Where(c => !string.IsNullOrWhiteSpace(c.File)).ToList() ?? []; }
        catch (JsonException) { return []; }
    }

    // The grid: a figure a file, keyed by its own id (spot + its path: "play.ball/
    // concepts/body/views/front.png"), its picture opening large, its caption under it; a
    // group past its first eight folds the rest behind "Show all n". heading: a group's shown path
    // (null: none).
    public static void Grid(StringBuilder sb, IEnumerable<Group> groups, string spot, string label, Func<Group, string?> heading)
    {
        foreach (var g in groups)
        {
            var head = heading(g);
            if (!string.IsNullOrEmpty(head)) sb.Append("<h3 class=\"cgroup\">").Append(E(head)).Append("</h3>\n");
            sb.Append("<div class=\"concepts\">\n");
            for (var n = 0; n < g.Items.Count; n++)
            {
                if (n == Folded)
                    sb.Append("</div>\n<details class=\"cmore\"><summary>Show all ").Append(g.Items.Count).Append("</summary>\n<div class=\"concepts\">\n");
                Figure(sb, g.Items[n], spot, label);
            }
            sb.Append(g.Items.Count > Folded ? "</div>\n</details>\n" : "</div>\n");
        }
    }

    static void Figure(StringBuilder sb, Item i, string spot, string label)
    {
        sb.Append("<figure class=\"concept\"").Append(Spot(spot + i.File, label + " / Concepts / " + i.Title, "concept " + i.File)).Append('>');
        if (i.Video)
            sb.Append("<video src=\"").Append(E(i.Url)).Append("\" muted loop autoplay playsinline controls preload=\"metadata\"></video>");
        else
            sb.Append(Zoom(i.Url, E(i.Title)));
        sb.Append("<figcaption><span class=\"ctitle\">").Append(E(i.Title)).Append("</span>");
        if (i.Video) sb.Append(" <a class=\"copen\" href=\"").Append(E(i.Url)).Append("\">open</a>");
        if (i.Note.Length > 0) sb.Append("<span class=\"cnote\">").Append(E(i.Note)).Append("</span>");
        sb.Append("</figcaption></figure>\n");
    }
}
