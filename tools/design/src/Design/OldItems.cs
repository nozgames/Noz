using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NoZ.Design;

// `convert`: what a game's site had before this one, made into items, once when a game switches. The
// "? " paragraphs of its pages (up to the first question mark: the question; "We would ...": our pick)
// and its todos, one a line in design/todos/*.md or design/todos.md:
//   - [ ] 2026-12-23 play.throw user: fly faster [files: 20261219-101500-game]
// and its reviews, a folder each in artifacts/review and, done, in artifacts/review/done (not in git, so in the main
// checkout only): item.json, answer.json, taken, the pictures. They are taken as they are, however long.
// Unlike the tools it writes to the checkout it runs in, a worktree too: the items come with the
// switch, in one merge. Run again it takes what has come since. Git has the old files.
public static partial class OldItems
{
    [GeneratedRegex(@"^- (?:\[ \] )?(\d{4}-\d{2}-\d{2}) (\S+) (user|agent|note): (.*?)(?: \[files: ([^\]]+)\])?\s*$")]
    private static partial Regex Entry { get; }

    [GeneratedRegex(@"(?:^|(?<=[.!?] ))(We(?: would|['’]d) .*?[.!?])(?=\s|$)", RegexOptions.Singleline)]
    private static partial Regex OurPick { get; }

    public static int Run(SitePaths paths, TextWriter output)
    {
        paths = paths with { Home = paths.Root };
        var store = new ItemStore(paths);
        using var adding = store.Adding();
        var pages = new PageList(DesignData.Load(paths));
        var game = Path.GetFileName(SitePaths.MainCheckout(paths.Root)).ToLowerInvariant();
        var (problems, says) = (new List<string>(), new List<string>());
        var items = new List<(Item Item, string? Files)>();
        string Free(string title) => store.FreeId(ItemText.IdFrom(title), items.Select(i => i.Item.Id));

        // Questions, in the order they stand; the newest is on top of For you.
        var texts = new List<(string File, string Text)>();
        var now = DateTimeOffset.Now;
        var files = new[] { paths.Pages, paths.Areas }.Where(Directory.Exists).SelectMany(d => Directory.GetFiles(d, "*.md").Order(StringComparer.Ordinal)).ToList();
        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            var (left, asked) = WithoutQuestions(text.ReplaceLineEndings("\n"));
            if (asked.Count == 0) continue;
            foreach (var q in asked)
            {
                var end = q.IndexOf('?');
                var title = Regex.Replace(end < 0 ? q : q[..(end + 1)], @"\s+", " ").Trim();
                var what = Regex.Replace(end < 0 ? "" : q[(end + 1)..], @"\s+", " ").Trim();
                var pick = OurPick.Match(what) is { Success: true } m ? m.Groups[1].Value : "";
                if (pick.Length == 0) says.Add($"\"{Courier.Short(title, 80)}\" says no pick");
                items.Add((new Item { Id = Free(title), Kind = Kinds.Question, Title = title, What = what, Pick = pick, Pages = [Path.GetFileNameWithoutExtension(file)], From = game, Added = now.AddMilliseconds(-items.Count) }, null));
            }
            texts.Add((file, text.Contains("\r\n") ? left.Replace("\n", "\r\n") : left));
        }
        var questions = items.Count;

        // Todos, oldest first: their order in a day is their files'.
        var old = Path.Combine(paths.Design, "todos");
        var lists = (Directory.Exists(old) ? Directory.GetFiles(old, "*.md").Order(StringComparer.Ordinal) : Enumerable.Empty<string>()).Append(old + ".md").Where(File.Exists).ToList();
        var done = new List<string>();
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in lists)
        {
            var name = Path.GetRelativePath(paths.Root, file).Replace('\\', '/');
            var found = 0;
            foreach (var (line, n) in File.ReadLines(file).Select((l, i) => (l, i + 1)).Where(l => l.l.StartsWith("- ", StringComparison.Ordinal)))
            {
                if (Entry.Match(line) is not { Success: true } m || !DateTimeOffset.TryParse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeLocal, out var day)) { problems.Add($"{name}:{n} is no todo: {Courier.Short(line, 120)}"); continue; }
                found++;
                var (page, by, title, folder) = (m.Groups[2].Value, m.Groups[3].Value, m.Groups[4].Value.Trim(), m.Groups[5].Value.Trim());
                if (title.Length == 0) title = "(a note without words: see its picture)";
                string? from = folder.Length == 0 ? null : Path.Combine(old, folder);
                if (from != null && (!SitePaths.SafeName(folder) || !Directory.Exists(from))) { says.Add($"\"{Courier.Short(title, 80)}\": its files {folder} are not there"); from = null; }
                if (from != null) folders.Add(from);
                if (!pages.Has(page)) says.Add($"\"{Courier.Short(title, 80)}\" is on {page}, which is no page");
                items.Add((new Item { Id = Free(title), Kind = Kinds.Todo, Title = title, Pages = [page], From = by == "agent" ? game : "user", Note = by == "note" && folder.Length > 0 ? folder : "", Added = day.AddSeconds(items.Count) }, from));
            }
            // A README among them is none.
            if (found > 0 || file == old + ".md") done.Add(file);
        }
        if (problems.Count > 0)
        {
            output.WriteLine("Nothing converted.\n" + string.Join('\n', problems.Select(p => "- " + p)));
            return 1;
        }

        foreach (var (item, from) in items)
        {
            if (from != null)
            {
                Directory.CreateDirectory(store.FolderOf(item.Id));
                foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(store.FolderOf(item.Id), Path.GetFileName(f)));
            }
            store.Write(item);
        }
        foreach (var (file, text) in texts) ItemStore.WriteText(file, text);
        foreach (var file in done) File.Delete(file);
        foreach (var folder in folders.Where(f => Directory.GetDirectories(f).Length == 0)) Directory.Delete(folder, recursive: true);
        if (Directory.Exists(old))
        {
            if (Directory.EnumerateFileSystemEntries(old).Select(e => Path.GetFileName(e)).ToList() is { Count: > 0 } left) says.Add($"left in design/todos, of no todo: {string.Join(", ", left)}");
            else Directory.Delete(old);
        }

        var reviews = Reviews(paths, store, pages, game, says);
        // Who was given what, from before 0.8.0.
        foreach (var a in store.Asked())
        {
            if (!File.Exists(store.OldTakenFileOf(a.Id))) continue;
            if (a.Taken != null) store.Take(a, a.Taken);
            File.Delete(store.OldTakenFileOf(a.Id));
        }

        var sb = new StringBuilder();
        foreach (var (item, _) in items.Take(questions)) sb.Append("? ").Append(item.Id).Append(" [").Append(item.Pages[0]).Append("]: ").Append(item.Title).Append('\n');
        sb.Append($"{questions} questions, {items.Count - questions} todos and {reviews} reviews are items now, in {paths.Items}.");
        if (items.Count + reviews > 0) sb.Append(" Commit them with the pages and the files that went.");
        foreach (var s in says) sb.Append("\n- ").Append(s);
        output.WriteLine(sb.ToString());
        return 0;
    }

    sealed record OldReview(string Title = "", int Round = 1, DateTimeOffset Added = default, string What = "", List<string>? Try = null, List<string>? Look = null,
        List<ItemPicture>? Pictures = null, List<string>? Faults = null, List<string>? Links = null, List<ItemChoice>? Choices = null, string Worker = "", OldHeard? Heard = null);
    sealed record OldHeard(string Answer = "", string Choice = "", string Comment = "", List<string>? Pictures = null);
    sealed record OldAnswer(int Round = 1, string Answer = "", string Choice = "", string Comment = "", List<string>? Pictures = null, DateTimeOffset? Sent = null);

    // One at a time, each gone from its old place once it is whole in its new one.
    static int Reviews(SitePaths paths, ItemStore store, PageList pages, string game, List<string> says)
    {
        var dir = Path.Combine(paths.Root, "artifacts", "review");
        if (!Directory.Exists(dir)) return 0;
        var done = Path.Combine(dir, "done");
        var count = 0;
        static T? Read<T>(string file) where T : class => File.Exists(file) ? JsonSerializer.Deserialize<T>(File.ReadAllText(file), ItemStore.Json) : null;
        static string Given(string answer) => answer switch { "accept" => ItemAnswer.Accept, "change" => ItemAnswer.Deny, _ => "" };
        // The open ones first: they keep their ids. A done one's folder is <time>-<id>.
        foreach (var folder in Directory.GetDirectories(dir).Where(d => d != done).Order(StringComparer.Ordinal).Concat(Directory.Exists(done) ? Directory.GetDirectories(done).Order(StringComparer.Ordinal) : []))
        {
            var open = Path.GetDirectoryName(folder) == dir;
            var name = Path.GetFileName(folder);
            OldReview? old;
            OldAnswer? answer;
            try { (old, answer) = (Read<OldReview>(Path.Combine(folder, "item.json")), Read<OldAnswer>(Path.Combine(folder, "answer.json"))); }
            catch (JsonException e) { says.Add($"the review {name} is left as it was: {e.Message}"); continue; }
            if (old == null) continue;
            if (answer?.Round != old.Round) answer = null;
            if (open && answer is { Sent: null } && answer.Answer + answer.Choice + answer.Comment.Trim() is { Length: > 0 }) { says.Add($"the review {name} is left as it was: the user is answering it and has not sent it. Convert again once they have"); continue; }
            var id = open ? name : Regex.Replace(name, @"^\d{8}-\d{6}-\d+-", "");
            if (!ItemStore.SafeId(id)) id = ItemText.IdFrom(old.Title);
            id = store.FreeId(id);
            var on = (old.Links ?? []).Select(l => (l, Page: pages.Find(l)?.Id)).ToList();
            foreach (var (link, _) in on.Where(o => o.Page == null)) says.Add($"the review {id} was about {link}, which is no page");
            var item = new Item
            {
                Id = id, Kind = Kinds.Review, Title = old.Title, What = old.What, Round = old.Round, Added = old.Added, From = old.Worker.Length > 0 ? old.Worker : game,
                Pages = [.. on.Select(o => o.Page).OfType<string>().Distinct()], Try = old.Try ?? [], Look = old.Look ?? [], Faults = old.Faults ?? [], Choices = old.Choices ?? [], Pictures = old.Pictures ?? [],
                Heard = old.Heard is { } h ? new(Given(h.Answer), h.Choice, h.Comment, h.Pictures ?? []) : null,
            };
            var said = answer?.Sent is { } at ? new ItemAnswer { Round = old.Round, Answer = Given(answer.Answer), Chosen = answer.Choice, Text = answer.Comment, Pictures = answer.Pictures ?? [], Given = at } : null;
            if (!open) item = item with { Finished = said?.Given ?? old.Added, Result = said != null ? ItemText.Said(item, said) : "" };
            var to = store.PicturesOf(id);
            Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(folder).Where(f => Path.GetFileName(f) is not ("item.json" or "answer.json" or "taken"))) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), overwrite: true);
            store.Write(item);
            if (said != null) store.WriteAnswer(id, said);
            // An agent has had it: it isn't brought again.
            if (said != null && (!open || Path.Combine(folder, "taken") is var taken && File.Exists(taken) && File.ReadAllText(taken).Trim() == said.Given.UtcDateTime.ToString("O"))) store.Take(store.Get(id)!, "convert");
            ItemStore.Again(() => Directory.Delete(folder, recursive: true));
            count++;
        }
        if (Directory.Exists(done) && !Directory.EnumerateFileSystemEntries(done).Any()) Directory.Delete(done);
        if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
        return count;
    }

    // The page without its question paragraphs, and without a heading that had nothing else under it.
    static (string Left, List<string> Asked) WithoutQuestions(string text)
    {
        var lines = text.Split('\n').ToList();
        // The header is none of the words.
        var first = lines[0] == "---" ? lines.IndexOf("---", 1) + 1 : 0;
        var asked = new List<string>();
        var blocks = Words.Blocks(lines.Skip(first).ToList());
        var gone = new HashSet<int>();
        for (var i = 0; i < blocks.Count; i++)
        {
            if (blocks[i].Kind != Words.BlockKind.Question) continue;
            asked.Add(blocks[i].Text);
            for (var n = 0; n <= blocks[i].Text.Count(c => c == '\n'); n++) gone.Add(first + blocks[i].Line + n);
        }
        if (asked.Count == 0) return (text, asked);
        for (var i = 0; i < blocks.Count; i++)
        {
            if (blocks[i].Kind is not (Words.BlockKind.Section or Words.BlockKind.Heading)) continue;
            var under = blocks.Skip(i + 1).TakeWhile(b => b.Kind != Words.BlockKind.Section && !(b.Kind == Words.BlockKind.Heading && blocks[i].Kind == Words.BlockKind.Heading)).ToList();
            if (under.Count > 0 && under.All(b => b.Kind == Words.BlockKind.Question)) gone.Add(first + blocks[i].Line);
        }
        var left = new List<string>();
        for (var i = 0; i < lines.Count; i++)
        {
            if (gone.Contains(i)) continue;
            // The empty line after what went goes with it.
            if (lines[i].Length == 0 && i > 0 && gone.Contains(i - 1) && (left.Count == 0 || left[^1].Length == 0)) continue;
            left.Add(lines[i]);
        }
        return (string.Join('\n', left).TrimEnd('\n') + "\n", asked);
    }
}
