using System.Net;
using System.Text;

namespace NoZ.Design;

// The pieces every page is made of. A value, row or picture carries data-id, its key (one id for
// one value wherever it is shown): the tests find what a page shows by it.
public static class Html
{
    // This build of the library: an open page of another one reads itself again (items.js).
    public static readonly string Made = typeof(Html).Module.ModuleVersionId.ToString("N")[..12];

    public static string E(string? s) => WebUtility.HtmlEncode(s ?? "");

    public static string Spot(string id, string? label = null, string? shown = null) => $" data-id=\"{E(id)}\"";

    // The nav: Home, every area in order, then the user's inbox and the agents', and how far everything is.
    // The two counts follow what an agent adds (items.js).
    public static string Layout(string title, string nav, string body, int todos, int waiting, IEnumerable<AreaRow>? areas = null, (bool Css, bool Js)? own = null)
    {
        var links = new StringBuilder();
        foreach (var a in areas ?? [])
            links.Append("<a").Append(nav == a.Id ? " class=\"on\"" : "").Append(" href=\"/").Append(E(a.Id)).Append("\">").Append(E(a.Name)).Append("</a>");
        string On(string id) => nav == id ? " class=\"on\"" : "";
        var game = Game.Current;
        return $"""
        <!DOCTYPE html>
        <html lang="en" data-made="{Made}">
        <head>
        <meta charset="utf-8">
        <title>{E(title)} - {E(game.Name)} design</title>
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <link rel="stylesheet" href="/site.css">
        <style>:root {"{"} --accent: {E(game.Accent)}; {"}"}</style>{(own?.Css == true ? "\n<link rel=\"stylesheet\" href=\"/game.css\">" : "")}
        </head>
        <body>
        <nav>
          <a class="brand{(nav == "home" ? " on" : "")}" href="/">{E(game.Name.ToUpperInvariant())}</a>
          {links}<span class="gap"></span><a id="nav-for-you"{On("for-you")} href="/for-you" data-count="{waiting}">For you <b>{waiting}</b></a><a id="nav-for-agents"{On("for-agents")} href="/for-agents" data-count="{todos}">For agents ({todos})</a><a{On("status")} href="/status">Status</a>
        </nav>
        <main>
        {body}
        </main>
        <script src="/site.js"></script>
        <script src="/items.js"></script>{(own?.Js == true ? "\n<script src=\"/game.js\"></script>" : "")}
        </body>
        </html>
        """;
    }

    public static void Stat(StringBuilder sb, string id, string label, string value, string unit = "", bool calc = false, string? title = null, bool proposal = false)
    {
        var shown = unit.Length > 0 ? value + " " + unit : value;
        sb.Append("<div class=\"stat\"").Append(Spot(id, label, shown));
        if (title != null) sb.Append(" title=\"").Append(E(title)).Append('"');
        sb.Append("><div class=\"k\">").Append(E(label)).Append(calc ? " <span class=\"calc\">calculated</span>" : proposal ? " <span class=\"calc prop\">proposal</span>" : "").Append(value.Length > 14 ? "</div><div class=\"v words\">" : "</div><div class=\"v\">").Append(E(value));
        if (unit.Length > 0) sb.Append("<span class=\"u\">").Append(E(unit)).Append("</span>");
        sb.Append("</div></div>\n");
    }

    // A number in a table cell, with its own key.
    public static string Cell(string id, string label, string value, string cls = "n", string? shown = null) =>
        $"<td class=\"{cls}\"{Spot(id, label, shown ?? value)}>{E(value)}</td>";

    // One that opens over the page at a click (site.js); without script the link is the file. alt: encoded already.
    public static string Zoom(string url, string alt, bool lazy = true) =>
        $"<a class=\"zoom\" href=\"{E(url)}\"><img src=\"{E(url)}\" alt=\"{alt}\"{(lazy ? " loading=\"lazy\"" : "")}></a>";

    public static string Picture(string url, string id, string alt, bool icon = false) =>
        $"<div class=\"pic{(icon ? " icon" : "")}\"{Spot(id)}><img src=\"{E(url)}\" alt=\"{E(alt)}\"></div>";
}

// A thing's picture: design/images/<id>/main.png, put there by hand, else the one the game says (Game.Picture), at
// the same address. A Git LFS pointer (a checkout that hasn't pulled it) is none.
public static class Pictures
{
    public static string? Of(SitePaths paths, string id) => FileOf(paths, id) != null ? "/images/" + Uri.EscapeDataString(id) + "/main.png" : null;

    public static string? FileOf(SitePaths paths, string id)
    {
        static bool There(string file) => File.Exists(file) && !Concepts.IsLfsPointer(file);
        var file = Path.Combine(paths.Images, id, "main.png");
        return There(file) ? file : Game.Current.Picture(id, paths) is { } own && There(own) ? own : null;
    }

    // A white shape drawn on a dark square: its record beside it (main.json) says "source": "generated icon".
    public static bool IsIcon(SitePaths paths, string id)
    {
        if (FileOf(paths, id) is not { } file || Path.ChangeExtension(file, ".json") is var json && !File.Exists(json)) return false;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(json));
            return Note.Text(doc.RootElement, "source")?.StartsWith("generated icon", StringComparison.Ordinal) == true;
        }
        catch (System.Text.Json.JsonException) { return false; }
    }

    // On a list's row; null: it has none.
    public static string? Thumb(SitePaths paths, string id) =>
        Of(paths, id) is { } url ? $"<img class=\"thumb{(IsIcon(paths, id) ? " icon" : "")}\" src=\"{Html.E(url)}\" alt=\"\">" : null;
}
