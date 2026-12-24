using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using static NoZ.Design.Html;

namespace NoZ.Design;

// What is asked of the user (/for-you, and on the pages it is about) and of the agents (/for-agents, and at the bottom of the pages).
// items.js sends the answers, brings in what is new, and leaves alone what is being written.
public sealed partial class Pages
{
    const int MostFinished = 50;

    // One flat list, newest first, questions and reviews alike; then what is answered and not acted on yet.
    public string ForYouPage()
    {
        var mine = AllAsked.Where(a => a.Item.ForUser).ToList();
        var first = true;
        var sb = new StringBuilder("<div class=\"asked\" id=\"for-you\"><h1 class=\"list\">For you</h1>\n<p class=\"empty nothing\">Nothing right now. What an agent asks appears here by itself.</p>\n");
        foreach (var a in mine.Where(a => a.Waits)) Entry(sb, a, open: first && !(first = false));
        foreach (var a in mine.Where(a => a.State == "answered" || Going(a)).OrderByDescending(a => a.Answer!.Given)) Entry(sb, a);
        sb.Append("</div>\n");
        Finished(sb, mine.Where(a => !a.Item.Open), "Finished");
        return Page("For you", "for-you", sb.ToString());
    }

    // Sent after an agent had finished it, and on its way: seen to be, as any other.
    static bool Going(Asked a) => a.Late && a.Untaken;

    // What an open page says in the place of one the user is at that is asked no more. Empty: it is still asked, elsewhere.
    public string Closed(string id) => items.Get(id) switch
    {
        null => "An agent removed this. What you send still reaches them.",
        { Item: { Open: false } i } => $"Closed{(i.By.Length > 0 ? " by " + E(i.By) : "")}{(i.Result.Length > 0 ? ": " + Words.Inline(i.Result, data).TrimEnd('.') : "")}. What you send still reaches them.",
        _ => "",
    };

    // The same on the page it is about, above its todos.
    string AskedHere(string page)
    {
        var here = AllAsked.Where(a => a.Item.ForUser && (a.Item.Open || Going(a)) && a.Item.Pages.Contains(page)).OrderBy(a => a.Waits ? 0 : 1).ToList();
        var first = true;
        var sb = new StringBuilder("<div class=\"asked here\" id=\"asked\"><h2>For you</h2>\n");
        foreach (var a in here) Entry(sb, a, open: a.Waits && first && !(first = false));
        return sb.Append("</div>\n").ToString();
    }

    // What was decided, folded: the newest, and how many more there are.
    void Finished(StringBuilder sb, IEnumerable<Asked> finished, string heading)
    {
        var all = finished.OrderByDescending(a => a.Item.Finished).ToList();
        if (all.Count == 0) return;
        sb.Append("<details class=\"finished\"><summary>").Append(heading).Append(" (").Append(all.Count).Append(")</summary>\n<ul>");
        foreach (var a in all.Take(MostFinished))
        {
            sb.Append("<li").Append(Spot("finished/" + a.Id)).Append("><span class=\"tdate\">").Append(a.Item.Finished!.Value.LocalDateTime.ToString("yyyy-MM-dd")).Append("</span> <b>").Append(E(a.Item.Title)).Append("</b>");
            if (a.Answer != null) sb.Append(" <span class=\"said\">").Append(E(SaidShort(a))).Append("</span>");
            if (a.Item.Result.Length > 0) sb.Append(" <span class=\"dim\">").Append(Words.Inline(a.Item.Result, data)).Append("</span>");
            sb.Append("</li>\n");
        }
        if (all.Count > MostFinished) sb.Append("<li class=\"dim\">and ").Append(all.Count - MostFinished).Append(" older</li>");
        sb.Append("</ul></details>\n");
    }

    static string SaidShort(Asked a) => a.Answer!.Answer switch
    {
        ItemAnswer.Accept => "Accepted" + (a.Answer.Chosen.Length > 0 ? ": " + a.Answer.Chosen : "") + Comment(a),
        ItemAnswer.Deny => "Denied" + Comment(a),
        ItemAnswer.Pick => "Your pick: " + a.Item.Pick + Comment(a),
        ItemAnswer.Choice => a.Answer.Chosen + Comment(a),
        _ => "“" + a.Answer.Text + "”",
    };
    static string Comment(Asked a) => a.Answer!.Text.Length > 0 ? ". “" + a.Answer.Text + "”" : "";

    // A question mark and an eye; their names are the tooltips.
    const string QuestionIcon = "<span class=\"kindof\" role=\"img\" aria-label=\"Question\" title=\"Question\"><svg viewBox=\"0 0 16 16\"><circle cx=\"8\" cy=\"8\" r=\"6.75\"/><path d=\"M6 6.2a2 2 0 1 1 2.9 1.8c-.6.3-.9.7-.9 1.3\"/><path d=\"M8 11.6v.01\"/></svg></span>";
    const string ReviewIcon = "<span class=\"kindof\" role=\"img\" aria-label=\"Review\" title=\"Review\"><svg viewBox=\"0 0 16 16\"><path d=\"M1 8s2.5-4.75 7-4.75S15 8 15 8s-2.5 4.75-7 4.75S1 8 1 8z\"/><circle cx=\"8\" cy=\"8\" r=\"2.1\"/></svg></span>";

    // One at a time is open, the first that waits; answered, the next one opens (items.js).
    void Entry(StringBuilder sb, Asked a, bool open = false)
    {
        var i = a.Item;
        var review = i.Kind == Kinds.Review;
        string Url(string file) => $"/items/{i.Id}/{Uri.EscapeDataString(file)}";
        var state = a.Waits ? "waits" : a.Taken != null ? "read" : "answered";
        sb.Append($"<article class=\"item {i.Kind} {state}\" id=\"i-{i.Id}\" data-id=\"{i.Id}\" data-round=\"{i.Round}\" data-key=\"{E(a.Key + (state == "answered" ? Kept(a) ? "k" : "s" : ""))}\">\n");
        // A fold: its title is the line that is clicked. Answered, it is that one line, with the answer.
        sb.Append(open ? "<details class=\"fold\" open>" : "<details class=\"fold\">").Append("<summary>").Append(review ? ReviewIcon : QuestionIcon).Append("<h3>").Append(Words.Inline(i.Title, data)).Append("</h3>");
        if (!a.Waits) sb.Append("<span class=\"short\">").Append(E(SaidShort(a))).Append("</span>");
        // Only what it is about: who asked and when say nothing to whoever answers, so they are the tooltip.
        if (i.Pages.Count > 0) sb.Append("<span class=\"about\" title=\"").Append(E($"{i.From}, {ItemText.Age(i.Added)}")).Append("\">").Append(PageLinks(i)).Append("</span>");
        sb.Append("</summary>\n");
        if (a.Waits && i.Heard is { } heard)
        {
            sb.Append("<div class=\"heard\"><span class=\"dim\">Last time you said</span> ").Append(Lines(heard.Answer == ItemAnswer.Deny ? heard.Text.Length > 0 ? heard.Text : "no" : ItemText.Said(heard.Answer == ItemAnswer.Accept ? "" : heard.Answer, heard.Chosen, heard.Text)));
            Thumbs(sb, heard.Pictures.Select(Url));
            sb.Append("</div>\n");
        }
        if (i.What.Length > 0) sb.Append("<p>").Append(Paragraph(i.What)).Append("</p>\n");
        if (i.Try.Count > 0)
        {
            // One step alone needs no number.
            var steps = i.Try.Count(t => !t.StartsWith("$ ", StringComparison.Ordinal));
            sb.Append(steps > 1 ? "<ol class=\"try\">" : "<ol class=\"try single\">");
            foreach (var t in i.Try)
                sb.Append(t.StartsWith("$ ", StringComparison.Ordinal)
                    ? Command(t[2..].Trim())
                    : $"<li>{Words.Inline(t, data)}</li>");
            sb.Append("</ol>\n");
        }
        if (i.Pictures.Count > 0)
        {
            sb.Append("<div class=\"shown").Append(i.Pictures.Count == 1 ? " one" : "").Append("\">\n");
            foreach (var p in i.Pictures)
            {
                // Its caption as it is read, without the links in it.
                var said = Regex.Replace(Words.Inline(p.Caption, data), "<[^>]*>", "");
                sb.Append(p.Before.Length > 0 ? "<figure class=\"pair\">" : p.File.EndsWith(".wav", StringComparison.Ordinal) ? "<figure class=\"sound\">" : "<figure>");
                if (p.Before.Length > 0) sb.Append("<div>").Append(Media(Url(p.Before), said.Length > 0 ? "Before: " + said : "Before")).Append("<span class=\"which\">Before</span></div><div>").Append(Media(Url(p.File), said.Length > 0 ? "Now: " + said : "Now")).Append("<span class=\"which\">Now").Append(p.Caption.Length > 0 ? $"<i>{Words.Inline(p.Caption, data)}</i>" : "").Append("</span></div>");
                else sb.Append(Media(Url(p.File), said));
                if (p.Caption.Length > 0 && p.Before.Length == 0) sb.Append("<figcaption>").Append(Words.Inline(p.Caption, data)).Append("</figcaption>");
                sb.Append("</figure>\n");
            }
            sb.Append("</div>\n");
        }
        if (i.Look.Count + i.Faults.Count > 0)
        {
            static string List(IEnumerable<string> lines) => $"<ul>{string.Concat(lines.Select(l => $"<li>{l}</li>"))}</ul>\n";
            sb.Append("<details class=\"more\"><summary>").Append(i.Look.Count > 0 ? "What to look at" : "Known faults").Append("</summary>\n");
            if (i.Look.Count > 0) sb.Append(List(i.Look.Select(l => Words.Inline(l, data))));
            if (i.Faults.Count > 0) sb.Append(i.Look.Count > 0 ? "<h4>Known faults</h4>\n" : "").Append(List(i.Faults.Select(l => Words.Inline(l, data))));
            sb.Append("</details>\n");
        }
        if (!a.Waits)
        {
            Answered(sb, a, Url);
            sb.Append("</details></article>\n");
            return;
        }
        if (i.Choices.Count > 0)
        {
            sb.Append("<div class=\"choices\">\n");
            foreach (var c in i.Choices)
            {
                sb.Append("<div class=\"choice\">");
                if (c.File.Length > 0) sb.Append(Media(Url(c.File), E(c.Name)));
                sb.Append($"<button type=\"button\" class=\"choose\" data-choice=\"{E(c.Name)}\" aria-pressed=\"false\">{E(c.Name)}</button>");
                var what = c.Name == i.Pick ? c.What.Length > 0 ? "Our pick. " + c.What : "Our pick" : c.What;
                if (what.Length > 0) sb.Append("<p>").Append(Words.Inline(what, data)).Append("</p>");
                sb.Append("</div>\n");
            }
            sb.Append("</div>\n");
        }
        // The pick is on its button; one of the choices is picked there; a long one stands above.
        var chooses = i.Choices.Any(c => c.Name == i.Pick);
        var fits = i.Pick.Length <= 70 && !i.Pick.Contains("{{");
        if (i.Pick.Length > 0 && !chooses && !fits && !Told(i)) sb.Append("<p>").Append(Words.Inline(i.Pick, data)).Append("</p>\n");
        sb.Append("<div class=\"mine\"></div>\n<div class=\"answer\">");
        if (review) sb.Append("<button type=\"button\" data-answer=\"accept\" class=\"accept\">Accept</button><button type=\"button\" data-answer=\"deny\" class=\"deny\">Deny</button>");
        else if (i.Pick.Length > 0 && !chooses) sb.Append("<button type=\"button\" data-answer=\"pick\" class=\"pick\">").Append(fits ? "Go with: " + E(i.Pick) : "Go with your pick").Append("</button>");
        sb.Append("<textarea rows=\"1\" placeholder=\"").Append(review ? "Comment" : i.Pick.Length + i.Choices.Count > 0 ? "Or your answer" : "Your answer").Append("\"></textarea>");
        if (!review) sb.Append("<button type=\"button\" data-answer=\"own\" class=\"send\">Send</button>");
        sb.Append("<span class=\"problem\"></span></div>\n</details></article>\n");
    }

    // Whether the words above say the pick already.
    static bool Told(Item i) => i.What.Contains(i.Pick, StringComparison.OrdinalIgnoreCase);

    // Nobody could be given it for a while: it waits for the next agent that comes by.
    static bool Kept(Asked a) => a.Answer!.Given < DateTimeOffset.Now - TimeSpan.FromSeconds(60);

    static void Answered(StringBuilder sb, Asked a, Func<string, string> url)
    {
        sb.Append("<p class=\"said\">").Append(Lines(SaidShort(a))).Append("</p>\n");
        Thumbs(sb, a.Answer!.Pictures.Select(url));
        sb.Append("<div class=\"sent\">");
        if (a.Taken != null) sb.Append("<span class=\"tick\">✓</span> ").Append(E(a.Taken.By)).Append(" has it");
        else sb.Append(Kept(a) ? $"Kept until {E(a.Item.From)} is back" : $"Going to {E(a.Item.From)}").Append(a.Late ? "" : " <button type=\"button\" class=\"undo\">Change it</button>");
        sb.Append("<span class=\"problem\"></span></div>\n");
    }

    string Paragraph(string text) => string.Join("<br>", text.ReplaceLineEndings("\n").Split('\n').Select(l => Words.Inline(l, data)));
    static string Lines(string text) => E(text).ReplaceLineEndings("<br>");

    static void Thumbs(StringBuilder sb, IEnumerable<string> urls)
    {
        sb.Append("<div class=\"mine\">").Append(string.Concat(urls.Select(u => $"<span>{Zoom(u, "")}</span>"))).Append("</div>\n");
    }

    static string Media(string url, string alt) => Path.GetExtension(url) switch
    {
        ".mp4" => $"<video src=\"{E(url)}#t=0.1\" controls loop playsinline preload=\"metadata\"></video>",
        ".wav" => $"<audio src=\"{E(url)}\" controls preload=\"metadata\"></audio>",
        _ => Zoom(url, alt),
    };

    // --- for the agents --------------------------------------------------------------------------

    // At the bottom of every page: what is open for the agents there, the user's notes with the todos.
    string TodoSection(string page)
    {
        var sb = new StringBuilder("<section class=\"todos\" id=\"todos\"><h2>For agents</h2>\n<div class=\"inbox here\">\n");
        foreach (var t in ForAgentsOn(page).OrderBy(i => i.Kind == Kinds.Feedback ? 0 : 1)) Card(sb, t);
        return sb.Append("</div>\n</section>\n").ToString();
    }

    // The agents' inbox, one flat list as the user's: their feedback, newest first; the todos, a page's together, the page of the newest first; then what is done, folded.
    public string ForAgentsPage()
    {
        var sb = new StringBuilder("<div class=\"inbox\" id=\"for-agents\"><h1 class=\"list\">For agents</h1>\n<p class=\"empty nothing\">Nothing open.</p>\n");
        foreach (var n in ForAgents.Where(i => i.Kind == Kinds.Feedback)) Card(sb, n);
        foreach (var t in ForAgents.Where(i => i.Kind == Kinds.Todo).GroupBy(t => t.Pages.FirstOrDefault(pages.Has) ?? "").OrderBy(g => g.Key.Length == 0 ? 1 : 0).SelectMany(g => g)) Card(sb, t);
        sb.Append("</div>\n");
        Finished(sb, AllAsked.Where(a => a.Item.Kind is Kinds.Todo or Kinds.Feedback && !a.Item.Open), "Done");
        return Page("For agents", "for-agents", sb.ToString());
    }

    // A speech bubble and a list.
    const string NoteIcon = "<span class=\"kindof\" role=\"img\" aria-label=\"Your note\" title=\"Your note\"><svg viewBox=\"0 0 16 16\"><path d=\"M3 2.25h10A1.75 1.75 0 0 1 14.75 4v5.5A1.75 1.75 0 0 1 13 11.25H7.5L4.25 14v-2.75H3A1.75 1.75 0 0 1 1.25 9.5V4A1.75 1.75 0 0 1 3 2.25z\"/></svg></span>";
    const string TodoIcon = "<span class=\"kindof\" role=\"img\" aria-label=\"Todo\" title=\"Todo\"><svg viewBox=\"0 0 16 16\"><path d=\"M1.5 4l1.4 1.4L5.5 2.8M8.5 4.2h6M1.5 11l1.4 1.4 2.6-2.6M8.5 11.2h6\"/></svg></span>";

    // The same card as a question's: one line, opening to its pictures, the notes a todo is about, and whose it is.
    void Card(StringBuilder sb, Item t)
    {
        var note = t.Kind == Kinds.Feedback;
        var card = new StringBuilder("<details class=\"fold\"><summary>").Append(note ? NoteIcon : TodoIcon).Append("<h3>").Append(E(t.Title)).Append("</h3>");
        if (t.Pages.Count > 0) card.Append("<span class=\"about\">").Append(PageLinks(t)).Append("</span>");
        card.Append("</summary>\n");
        Files(card, t.Id, note ? items.PicturesOf(t.Id) : items.FolderOf(t.Id));
        foreach (var f in AllAsked.Where(a => t.Feedback.Contains(a.Id)))
        {
            if (f.Item.Title != t.Title) card.Append("<p>“").Append(E(f.Item.Title)).Append("”</p>\n");
            Files(card, f.Id, items.PicturesOf(f.Id));
        }
        card.Append("<div class=\"sent\">").Append(note || t.Note.Length > 0 ? "Your note" : t.From == "user" ? "You asked" : E(t.From)).Append(", ").Append(t.Added.LocalDateTime.ToString("yyyy-MM-dd"));
        if (note && AllAsked.FirstOrDefault(a => a.Id == t.Id)?.Taken is { } taken) card.Append(" <span><span class=\"tick\">✓</span> ").Append(E(taken.By)).Append(" has it</span>");
        card.Append("</div>\n</details>");
        // Its key changes with anything on it: items.js puts the new one in its place.
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(card.ToString())))[..16];
        sb.Append($"<article class=\"item {t.Kind}\" id=\"i-{t.Id}\" data-id=\"{t.Id}\" data-round=\"{t.Round}\" data-key=\"{key}\">\n").Append(card).Append("</article>\n");
    }

    static readonly string[] Shown = [".png", ".jpg", ".jpeg", ".gif", ".webp", ".mp4", ".wav"];

    // Its pictures, films and sounds; links to its other files; what the game recorded with a note, folded.
    static void Files(StringBuilder sb, string id, string folder)
    {
        if (!Directory.Exists(folder)) return;
        string Url(string file) => $"/items/{id}/{Uri.EscapeDataString(file)}";
        var files = Directory.GetFiles(folder).Select(Path.GetFileName).OfType<string>().Where(f => !Feedback.Recorded.Contains(f) && f[0] != '.')
            .OrderBy(f => f.StartsWith("marked.", StringComparison.Ordinal) ? 0 : 1).ThenBy(f => f, StringComparer.Ordinal).ToList();
        var shown = files.Where(f => Shown.Contains(Path.GetExtension(f).ToLowerInvariant())).ToList();
        if (shown.Count > 0) sb.Append("<div class=\"shown").Append(shown.Count == 1 ? " one" : "").Append("\">").Append(string.Concat(shown.Select(f => $"<figure>{Media(Url(f), "")}</figure>"))).Append("</div>\n");
        if (files.Count > shown.Count) sb.Append("<p class=\"files\">").Append(string.Join(" ", files.Except(shown).Select(o => $"<a href=\"{Url(o)}\">{E(o)}</a>"))).Append("</p>\n");
        if (!File.Exists(Path.Combine(folder, "note.md"))) return;
        var note = new Note(folder);
        static string List(IEnumerable<string> lines) => string.Concat(lines.Select(l => $"<li>{E(l)}</li>")) is { Length: > 0 } all ? $"<ul>{all}</ul>" : "";
        var state = new StringBuilder();
        if (note.Where.Count > 0) state.Append("<h4>").Append(E(note.Where[0])).Append("</h4>").Append(List(note.Where.Skip(1)));
        var n = 0;
        foreach (var (_, under) in note.Marks)
            if (++n > 0 && under.Count > 0) state.Append("<h4>Mark ").Append(n).Append("</h4>").Append(List(under));
        if (note.BackThere.Count > 0) state.Append("<h4>Back there</h4><ul>").Append(string.Concat(note.BackThere.Select(b => (b.For.Length > 0 ? $"<li>{E(b.For)}</li>" : "") + Command(b.Command)))).Append("</ul>");
        if (state.Length > 0) sb.Append("<details class=\"more\"><summary>Game state</summary>").Append(state).Append("</details>\n");
    }

    string PageLinks(Item i) => string.Join(", ", i.Pages.Select(p => pages.Link(p) is { } link ? $"<a href=\"{E(link)}\">{E(pages.Name(p))}</a>" : E(p)));

    // A line to copy.
    static string Command(string line) => $"<li class=\"cmd\"><code>{E(line)}</code><button type=\"button\" class=\"copy\" title=\"Copy\" aria-label=\"Copy\"><svg viewBox=\"0 0 16 16\"><rect x=\"5.5\" y=\"5.5\" width=\"8\" height=\"8\" rx=\"1.5\"/><path d=\"M10.5 3.5v-.5a1.5 1.5 0 0 0-1.5-1.5H3A1.5 1.5 0 0 0 1.5 3v6A1.5 1.5 0 0 0 3 10.5h.5\"/></svg></button></li>";
}
