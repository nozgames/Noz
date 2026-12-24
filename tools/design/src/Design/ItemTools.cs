using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace NoZ.Design;

// Who calls: its Orca chat ("" outside Orca), and the name of its checkout.
public sealed record Caller(string Chat, string Name)
{
    public static Caller Of(string root) => new(Environment.GetEnvironmentVariable("ORCA_AGENT_SESSION_ID") ?? "", Path.GetFileName(root).ToLowerInvariant());
}

// The tools for what is asked: ask, review, todo, finish, remove, find. One call does the whole job.
// Everything wrong with it is said at once, and then nothing is changed. None answers an item: that is
// the user's, on their page (Answers.cs).
public sealed partial class ItemTools(SitePaths paths, Caller caller)
{
    const long MaxBytes = Answers.MaxBytes;
    static readonly string[] MediaTypes = [".png", ".jpg", ".jpeg", ".webp", ".mp4", ".wav"];
    static readonly string[] Common = ["root", "commit"];
    public static readonly string[] QuestionFields = ["id", "question", "why", "pick", "page", "choices", "pictures"];
    public static readonly string[] ReviewFields = ["id", "title", "what", "try", "look", "page", "choices", "pictures", "faults", "again", "feedback"];
    public static readonly string[] TodoFields = ["id", "page", "text", "user", "feedback", "attach"];

    readonly ItemStore _store = new(paths);
    PageList? _pages;
    PageList Pages => _pages ??= new PageList(DesignData.Load(paths));

    // One item to write. Copies: a file and its new name; Before: what was there under its id.
    sealed record Wanted(Item Item, List<(string From, string To)> Copies, Asked? Before, string Said = "");

    // --- adding ---

    public string Ask(JsonObject args) => Add(args, "questions", QuestionFields, Kinds.Question);
    public string Review(JsonObject args) => Add(args, "reviews", ReviewFields, Kinds.Review);
    public string Todo(JsonObject args) => Add(args, "todos", TodoFields, Kinds.Todo);

    string Add(JsonObject args, string several, string[] fields, string kind)
    {
        var a = new Fields(args, several);
        var errors = a.Others([.. Common, .. fields, several]).Select(o => $"no argument '{o}' (there are {string.Join(", ", fields)}, or {several}: a list of them)").ToList();
        var nodes = Try(errors, "", () => a.List(several)) ?? [];
        if (fields.Any(a.Has))
        {
            var own = new JsonObject();
            foreach (var f in fields) if (args[f] is { } v) own[f] = v.DeepClone();
            nodes.Insert(0, own);
        }
        if (nodes.Count == 0 && errors.Count == 0) errors.Add($"give {(kind == Kinds.Question ? "question and pick" : kind == Kinds.Review ? "title and try" : "page and text")}, or several as {several}");
        var commit = Commits(a, errors);

        using var adding = _store.Adding();
        var wanted = new List<Wanted>();
        var now = DateTimeOffset.Now;      // the page has the newest on top: the first of a call is a moment newer than its next
        for (var i = 0; i < nodes.Count; i++)
        {
            var mine = new List<string>();
            var w = Read(nodes[i], fields, kind, now.AddMilliseconds(-i), wanted, mine);
            if (mine.Count > 0) errors.AddRange(mine.Select(e => (nodes.Count > 1 ? $"{(w is { Item.Title.Length: > 0 } ? Courier.Short(w.Item.Title, 40) : "number " + (i + 1))}: " : "") + e));
            else wanted.Add(w!);
        }
        foreach (var twice in wanted.GroupBy(w => w.Item.Id).Where(g => g.Count() > 1)) errors.Add($"the id {twice.Key} is there twice");
        Refuse("Nothing added", errors);

        var made = new List<Wanted>();
        try
        {
            foreach (var w in wanted)
            {
                made.Add(w);
                Write(w);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            foreach (var w in made)
                if (w.Before != null) _store.Write(w.Before.Item); else _store.Remove(w.Item.Id);
            throw new DesignToolException($"Nothing added: {e.Message}");
        }

        var sb = new StringBuilder();
        foreach (var w in made)
        {
            sb.Append(w.Before != null ? "~ " : "+ ").Append(w.Item.Id).Append(": ").Append(Courier.Short(w.Item.Title, 60));
            if (w.Item.Round > 1 && w.Item.Round != w.Before?.Item.Round) sb.Append($" (round {w.Item.Round})");
            if (kind == Kinds.Todo) sb.Append($" [{string.Join(", ", w.Item.Pages)}]");
            if (w.Copies.Count > 0) sb.Append($" [{w.Copies.Count} file{(w.Copies.Count == 1 ? "" : "s")}]");
            sb.Append(w.Said);
            foreach (var f in w.Item.Feedback) if (_store.Get(f) is { } note) Hand(note);
            sb.Append('\n');
        }
        return End(sb, commit, made.Select(m => m.Item.Id), kind switch { Kinds.Question => "Asked", Kinds.Review => "To try", _ => "Todo" });
    }

    Wanted? Read(JsonNode node, string[] fields, string kind, DateTimeOffset at, List<Wanted> others, List<string> errors)
    {
        // The short way: a question's or a todo's text alone ("page: text").
        if (node is JsonValue v)
        {
            var text = v.ToString();
            var m = Regex.Match(text, @"^\s*(\S[^:]{0,60}?)\s*:\s+(.+)$", RegexOptions.Singleline);
            if (kind == Kinds.Todo && m.Success) node = new JsonObject { ["page"] = m.Groups[1].Value, ["text"] = m.Groups[2].Value };
            else { errors.Add($"'{Courier.Short(text, 60)}' is not {(kind == Kinds.Todo ? "\"page: text\"" : "an object with " + string.Join(", ", fields))}"); return null; }
        }
        if (node is not JsonObject o) { errors.Add("not an object with " + string.Join(", ", fields)); return null; }
        var f = new Fields(o, kind);
        errors.AddRange(f.Others(fields).Select(x => $"no field '{x}' (there are {string.Join(", ", fields)})"));
        string Text(string key) => Try(errors, f.Where, () => f.Text(key)) ?? "";
        List<string> Texts(string key) => Try(errors, f.Where, () => f.Texts(key)) ?? [];

        var id = Text("id");
        Asked? before = null;
        if (id.Length > 0)
        {
            if (!ItemStore.SafeId(id)) errors.Add($"the id {id}: small letters, digits and -, 64 at most");
            else before = _store.Get(id);
            if (before != null && before.Item.Kind != kind) { errors.Add($"{id} is a {before.Item.Kind}"); before = null; }
        }
        var again = kind == Kinds.Review && (Try<bool?>(errors, f.Where, () => f.Flag("again")) ?? false);
        if (again && before == null) errors.Add(id.Length == 0 ? "again needs the id of the round before" : $"again, but there is no {id}");
        if (before != null && !again && !before.Item.Open) errors.Add($"{id} is finished ({ItemText.Age(before.Item.Finished!.Value)}): {(kind == Kinds.Review ? "again=true for its next round, or " : "")}another id");
        if (before != null && !again && before.Item.Open && before.Answer != null) errors.Add($"{id} is answered already, \"{ItemText.Said(before.Item, before.Answer)}\": {(kind == Kinds.Review ? "again=true for its next round" : "finish it, and ask anew")}");
        var was = before?.Item;

        var title = Text(kind switch { Kinds.Question => "question", Kinds.Review => "title", _ => "text" });
        // Asked for by the user, in the chat or by an F11 note, or thought of by the agent.
        var users = kind == Kinds.Todo && (Try<bool?>(errors, f.Where, () => f.Flag("user")) ?? false);
        var said = "";
        var feedback = new List<Asked>();
        foreach (var name in Try(errors, f.Where, () => f.Ids("feedback")) ?? [])
            if (FeedbackOf(name) is not { } one) errors.Add(NoFeedback(name));
            else if (!one.Item.Open) errors.Add($"the feedback {one.Id} is finished already");
            else feedback.Add(one);
        // A todo about one note needs nothing more: its words and its page are the note's.
        if (kind == Kinds.Todo && title.Length == 0 && was == null && feedback.Count == 1) title = feedback[0].Item.Title;
        title = Regex.Replace(title, @"\s+", " ").Trim();
        if (title.Length == 0) title = was?.Title ?? "";
        if (title.Length == 0) errors.Add(kind switch { Kinds.Question => "no question", Kinds.Review => "no title", _ => "no text" });

        var pages = new List<string>();
        foreach (var p in Texts("page"))
            if (Pages.Find(p) is { } page) { if (!pages.Contains(page.Id)) pages.Add(page.Id); }
            else errors.Add(Pages.NoPage(p));
        if (!f.Has("page") && was != null) pages = was.Pages;
        else if (!f.Has("page") && feedback.SelectMany(x => x.Item.Pages).FirstOrDefault() is { } its) pages = [its];
        else if (kind == Kinds.Todo && !f.Has("page")) errors.Add("no page");
        if (kind == Kinds.Todo && pages.Count > 1) errors.Add("a todo is on one page");

        // The files, each copied under its place and its own name.
        var copies = new List<(string From, string To)>();
        string Take(string path, bool media)
        {
            var full = Path.GetFullPath(path, paths.Root);
            if (!File.Exists(full)) full = Path.GetFullPath(path, paths.Site);
            var type = Path.GetExtension(full).ToLowerInvariant();
            if (media && !MediaTypes.Contains(type)) errors.Add($"{path} is no png, jpg, webp, mp4 or wav");
            else if (!File.Exists(full)) errors.Add($"no file {full}");
            else if (new FileInfo(full).Length is var size && size > MaxBytes) errors.Add($"{path} is {size / 1048576.0:0} MB, {MaxBytes / 1048576} at most" + (type == ".mp4" ? ": ffmpeg -i in.mp4 -vf scale=1280:-2 -crf 28 out.mp4 makes it smaller" : ""));
            else if (Concepts.IsLfsPointer(full)) errors.Add($"{path} is only a Git LFS pointer here: git lfs pull --include=\"{path}\"");
            var name = media ? $"{copies.Count + 1:00}-{Regex.Replace(Path.GetFileNameWithoutExtension(full).ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-')}{type}" : Path.GetFileName(full);
            if (copies.Any(c => c.To == name)) errors.Add($"two files called {name}");
            // A new round has its own names: a page that is open still shows the old ones.
            if (media && again) name = $"r{was?.Round + 1}-{name}";
            else if (media && was != null) name = $"{DateTime.Now:HHmmss}-{name}";
            copies.Add((full, name));
            return name;
        }
        // "path | caption", {path, caption}, or two side by side: "before.png -> now.png | caption", {before, now, caption}.
        ItemPicture Picture(JsonNode n)
        {
            if (n is JsonObject p)
            {
                var g = new Fields(p, "a picture");
                foreach (var x in g.Others("path", "caption", "before", "now")) errors.Add($"a picture has no '{x}': {{path, caption}} or {{before, now, caption}}");
                if (g.Has("path") == g.Has("now") || g.Has("before") != g.Has("now")) { errors.Add("a picture is {path, caption} or {before, now, caption}"); return new(""); }
                var old = g.Has("before") ? Take(g.Text("before"), media: true) : "";
                return new(Take(g.Has("now") ? g.Text("now") : g.Text("path"), media: true), g.Text("caption"), old);
            }
            var parts = n.ToString().Split(" | ", 2);
            var two = parts[0].Split(" -> ", 2);
            var first = two.Length == 2 ? Take(two[0].Trim(), media: true) : "";
            return new(Take(two[^1].Trim(), media: true), parts.Length > 1 ? parts[1].Trim() : "", first);
        }
        // "name", "name | path", or {name, what, picture}.
        ItemChoice Choice(JsonNode n)
        {
            if (n is JsonObject c)
            {
                var g = new Fields(c, "a choice");
                foreach (var x in g.Others("name", "what", "picture")) errors.Add($"a choice has no '{x}': {{name, what, picture}}");
                return new(g.Text("name"), g.Text("what"), g.Has("picture") ? Take(g.Text("picture"), media: true) : "");
            }
            var parts = n.ToString().Split(" | ", 2);
            return new(parts[0].Trim(), "", parts.Length > 1 ? Take(parts[1].Trim(), media: true) : "");
        }
        var pictures = Try(errors, f.Where, () => f.List("pictures").Select(Picture).ToList()) ?? [];
        var choices = Try(errors, f.Where, () => f.List("choices").Select(Choice).ToList()) ?? [];
        if (choices.Count == 1) errors.Add("one choice is none: two or more");
        if (choices.Any(c => c.Name.Length == 0)) errors.Add("a choice without a name");
        if (choices.GroupBy(c => c.Name).FirstOrDefault(g => g.Count() > 1) is { } same) errors.Add($"two choices called {same.Key}");
        foreach (var x in Texts("attach")) Take(x, media: false);

        var pick = Text("pick");
        var tries = Texts("try");
        if (kind == Kinds.Question && pick.Length == 0 && was == null) errors.Add("no pick: what you would do, so that the user can go with it");
        if (kind == Kinds.Review)
        {
            if (tries.Count == 0 && pictures.Count == 0 && was is not { Try.Count: > 0 } and not { Pictures.Count: > 0 }) errors.Add("no way to judge it: try (the commands, each \"$ command\", and the steps), or pictures");
            if (Text("what").Length == 0 && string.IsNullOrEmpty(was?.What)) errors.Add("no what: in one sentence, what was made and what is different, for someone who has not followed the work");
        }
        // The user goes through these quickly: only what they need to decide, and it is said how much that is.
        if (kind != Kinds.Todo)
        {
            void Short(string name, IEnumerable<string> texts, int most, int many = int.MaxValue)
            {
                var all = texts.ToList();
                foreach (var t in all.Where(t => t.Length > most && !t.StartsWith("$ ", StringComparison.Ordinal))) errors.Add($"{name} is {t.Length} letters, {most} at most: \"{Courier.Short(t, 30)}\". Only what the user needs to decide; the rest belongs on the page");
                if (all.Count > many) errors.Add($"{all.Count} lines of {name}, {many} at most");
            }
            if (kind == Kinds.Question && f.Has("question") && !title.EndsWith('?')) errors.Add("the question doesn't end with a ?: ask the one thing the user decides");
            Short(kind == Kinds.Question ? "question" : "title", [title], kind == Kinds.Question ? 100 : 60);
            Short(kind == Kinds.Question ? "why" : "what", [Text(kind == Kinds.Question ? "why" : "what")], 180);
            Short("pick", [pick], 80);
            Short("try", tries, 120, 5);
            Short("look", Texts("look"), 100, 3);
            Short("faults", Texts("faults"), 100, 3);
            Short("a caption", pictures.Select(p => p.Caption), 60);
            Short("a choice's name", choices.Select(c => c.Name), 40);
            Short("a choice's what", choices.Select(c => c.What), 80);
        }

        Heard? heard = was?.Heard;
        if (again && before is { Answer: { } answer })
        {
            said = $" (last time: {ItemText.Said(before.Item, answer)})";
            heard = new(answer.Answer, answer.Chosen, answer.Text, [.. answer.Pictures.Where(p => File.Exists(Path.Combine(_store.PicturesOf(id), p)))]);
        }
        else if (again && was != null) heard = null;
        // What a changed item doesn't say stays as it was.
        var item = (was ?? new Item()) with
        {
            Kind = kind, Title = title, Pages = pages, Heard = heard, Finished = null, Result = "", Branch = "", By = "",
            What = f.Has("why") || f.Has("what") ? Text(kind == Kinds.Question ? "why" : "what") : was?.What ?? "",
            Pick = f.Has("pick") ? pick : was?.Pick ?? "",
            Choices = f.Has("choices") ? choices : was?.Choices ?? [],
            Try = f.Has("try") ? tries : was?.Try ?? [],
            Look = f.Has("look") ? Texts("look") : was?.Look ?? [],
            Faults = f.Has("faults") ? Texts("faults") : was?.Faults ?? [],
            Pictures = f.Has("pictures") ? pictures : was?.Pictures ?? [],
            Note = was?.Note ?? "",
            Feedback = [.. (was?.Feedback ?? []).Concat(feedback.Select(x => x.Id)).Distinct()],
            // A todo the user wrote stays theirs, whoever puts it right.
            From = kind != Kinds.Todo ? caller.Name : was?.From == "user" || feedback.Count > 0 || users ? "user" : was?.From ?? caller.Name,
            Chat = caller.Chat,
            Round = again ? (was?.Round ?? 0) + 1 : was?.Round ?? 1,
            Added = was != null && !again ? was.Added : at,
        };
        if (kind == Kinds.Todo) item = item with { Chat = "" };
        if (id.Length == 0) id = _store.FreeId(ItemText.IdFrom(title), others.Select(w => w.Item.Id));
        return new(item with { Id = id }, copies, before, said);
    }

    void Write(Wanted w)
    {
        var folder = w.Item.Kind == Kinds.Todo ? _store.FolderOf(w.Item.Id) : _store.PicturesOf(w.Item.Id);
        if (w.Copies.Count > 0) Directory.CreateDirectory(folder);
        foreach (var (from, to) in w.Copies) File.Copy(from, Path.Combine(folder, to), overwrite: true);
        _store.Write(w.Item);
    }

    // --- the user's feedback ---

    public static readonly string[] LinkFields = ["ids", "to"];

    // What feedback is about: a page, or the todo or the review it goes with.
    public string Link(JsonObject args)
    {
        var a = new Fields(args, "links");
        var errors = a.Others([.. Common, .. LinkFields, "links"]).Select(o => $"no argument '{o}' (there are ids, to, or links: a list of them)").ToList();
        var nodes = Try(errors, "", () => a.List("links")) ?? [];
        if (LinkFields.Any(a.Has)) nodes.Insert(0, new JsonObject { ["ids"] = args["ids"]?.DeepClone(), ["to"] = args["to"]?.DeepClone() });
        if (nodes.Count == 0 && errors.Count == 0) errors.Add("give ids and to");
        var commit = Commits(a, errors);
        using var adding = _store.Adding();
        var changed = new Dictionary<string, Item>(StringComparer.Ordinal);
        Item Now(Item i) => changed.GetValueOrDefault(i.Id) ?? i;
        var said = new StringBuilder();
        var given = new List<Asked>();
        foreach (var node in nodes)
        {
            if (node is not JsonObject o) { errors.Add("not an object with ids, to"); continue; }
            var f = new Fields(o, "link");
            errors.AddRange(f.Others(LinkFields).Select(x => $"no field '{x}' (there are ids, to)"));
            var notes = new List<Asked>();
            foreach (var name in Try(errors, f.Where, () => f.Ids("ids")) ?? [])
                if (FeedbackOf(name) is { } one) notes.Add(one); else errors.Add(NoFeedback(name));
            var to = Try(errors, f.Where, () => f.Texts("to")) ?? [];
            if (notes.Count == 0 && errors.Count == 0) errors.Add("no ids of feedback");
            if (to.Count == 0) errors.Add("no to: a page, or the id of a todo or a review");
            var on = new List<string>();
            foreach (var t in to)
            {
                if (_store.Get(t) is { } item)
                {
                    if (item.Item.Kind is not (Kinds.Todo or Kinds.Review)) errors.Add($"{t} is a {item.Item.Kind}: feedback goes with a todo or a review");
                    else if (!item.Item.Open) errors.Add($"{t} is finished: finish the feedback too, or make another todo");
                    else changed[item.Id] = Now(item.Item) is var now ? now with { Feedback = [.. now.Feedback.Concat(notes.Select(n => n.Id)).Distinct()] } : now;
                }
                else if (Pages.Find(t) is { } page) on.Add(page.Id);
                else errors.Add($"no todo or review {t}, and {Pages.NoPage(t)}");
            }
            foreach (var n in notes)
            {
                if (on.Count > 0) changed[n.Id] = Now(n.Item) with { Pages = [.. on.Distinct()] };
                said.Append("~ ").Append(n.Id).Append(" -> ").Append(string.Join(", ", to)).Append('\n');
            }
            given.AddRange(notes);
        }
        Refuse("Nothing linked", errors);
        foreach (var item in changed.Values) _store.Write(item);
        foreach (var n in given) Hand(n);
        return End(said, commit, changed.Keys, "Linked");
    }

    // By its id, or by the name of the note it was, or a part of that.
    Asked? FeedbackOf(string name)
    {
        if (_store.Get(name) is { Item.Kind: Kinds.Feedback } one) return one;
        var all = _store.Asked().Where(a => a.Item.Kind == Kinds.Feedback).ToList();
        return all.FirstOrDefault(a => a.Item.Note == name) ?? (all.Where(a => a.Item.Note.Contains(name, StringComparison.OrdinalIgnoreCase)).ToList() is [var part] ? part : null);
    }
    string NoFeedback(string name) => $"no feedback '{name}': find kind=feedback shows the open ones";

    // --- finishing and removing ---

    // Finished is kept, and found again with what was decided or done.
    public string Finish(JsonObject args)
    {
        var a = new Fields(args, "finish");
        var errors = a.Others([.. Common, "ids", "result"]).Select(o => $"no argument '{o}' (there are ids, result)").ToList();
        var commit = Commits(a, errors);
        var result = Try(errors, "", () => a.Text("result")) ?? "";
        var items = ByIds(a, errors);
        foreach (var i in items)
        {
            if (!i.Item.Open) errors.Add($"{i.Id} is finished already ({ItemText.Age(i.Item.Finished!.Value)})");
            else if (i.Untaken && i.Answer != null) { Hand(i); errors.Add($"{i.Id}: the user answered it and nobody has read that yet: \"{ItemText.Said(i.Item, i.Answer!)}\". Now you have: act on it, then finish it"); }
            else if (i.Item.Kind == Kinds.Feedback && result.Length == 0) errors.Add($"{i.Id} is the user's note: say in result what came of it");
            else if (i.Waits && result.Length == 0) errors.Add($"{i.Id} has no answer: say in result what the user decided elsewhere, or remove it");
        }
        Refuse("Nothing finished", errors);
        var branch = paths.Root != paths.Home ? Git.Run(paths.Root, "branch", "--show-current").Out.Trim() : "";
        var sb = new StringBuilder();
        foreach (var i in items)
        {
            _store.Write(i.Item with { Finished = DateTimeOffset.Now, Result = result, Branch = branch, By = caller.Name });
            sb.Append("v ").Append(i.Id).Append(": ").Append(Courier.Short(i.Item.Title, 60)).Append('\n');
        }
        // The feedback they were about, unless something else that is open is about it too.
        var ids = items.Select(i => i.Id).ToList();
        var still = _store.All().Where(i => i.Open).SelectMany(i => i.Feedback).ToHashSet(StringComparer.Ordinal);
        foreach (var (item, id) in items.SelectMany(i => i.Item.Feedback.Select(id => (i.Item, id))).Where(f => !still.Contains(f.id) && !ids.Contains(f.id)).DistinctBy(f => f.id).ToList())
        {
            if (_store.Get(id) is not { Item.Open: true } note) continue;
            _store.Write(note.Item with { Finished = DateTimeOffset.Now, Result = result.Length > 0 ? result : item.Title, Branch = branch, By = caller.Name });
            ids.Add(id);
            sb.Append("v ").Append(id).Append(", its note: ").Append(Courier.Short(note.Item.Title, 60)).Append('\n');
        }
        SweepPictures();
        return End(sb, commit, ids, "Finished");
    }

    // The pictures of a question, a review or a note are large: they go 30 days after it is finished, the words stay.
    void SweepPictures()
    {
        foreach (var i in _store.Asked().Where(a => a.Item.Finished < DateTimeOffset.Now.AddDays(-30) && !a.Late))
            if (Directory.Exists(_store.PicturesOf(i.Id))) ItemStore.Again(() => Directory.Delete(_store.PicturesOf(i.Id), recursive: true));
    }

    public string Remove(JsonObject args)
    {
        var a = new Fields(args, "remove");
        var errors = a.Others([.. Common, "ids", "force"]).Select(o => $"no argument '{o}' (there are ids, force)").ToList();
        var commit = Commits(a, errors);
        var force = Try<bool?>(errors, "", () => a.Flag("force")) ?? false;
        var items = ByIds(a, errors);
        foreach (var i in items)
        {
            if (i.Untaken && i.Answer != null) { Hand(i); errors.Add($"{i.Id}: the user answered it and nobody has read that yet: \"{ItemText.Said(i.Item, i.Answer!)}\". Now you have: finish it, or remove it"); }
            else if (i.Item.From == "user" && !force) errors.Add($"{i.Id} is the user's own: finish it when it is done; force=true only when they said to remove it");
            else if (!i.Item.Open && !force) errors.Add($"{i.Id} is finished, and kept so that nobody asks twice: force=true removes it all the same");
        }
        Refuse("Nothing removed", errors);
        var tracked = commit ? Git.Tracked(paths.Home, items.SelectMany(i => FilesOf(i.Id))) : [];
        var sb = new StringBuilder();
        foreach (var i in items)
        {
            _store.Remove(i.Id);
            sb.Append("- ").Append(i.Id).Append(": ").Append(i.Item.Title).Append('\n');
        }
        return End(sb, commit, items.Select(i => i.Id), "Removed", tracked);
    }

    // --- finding ---

    // Without anything: what is open. With words: everything that has them all, finished too, and the pages.
    public string Find(JsonObject args)
    {
        const int Most = 40;
        var a = new Fields(args, "find");
        var errors = a.Others("root", "words", "kind", "state", "page").Select(o => $"no argument '{o}' (there are words, kind, state, page)").ToList();
        string Text(string key) => Try(errors, "", () => a.Text(key)) ?? "";
        var (words, kind, state) = (Text("words"), Text("kind").ToLowerInvariant().TrimEnd('s'), Text("state").ToLowerInvariant());
        if (kind.Length > 0 && !Kinds.All.Contains(kind) && kind != "page") errors.Add($"kind is {string.Join(", ", Kinds.All)} or page, not {kind}");
        if (state is not ("" or "open" or "answered" or "finished" or "all")) errors.Add($"state is open, answered, finished or all, not {state}");
        PageRow? page = null;
        if (a.Has("page") && (page = Pages.Find(Text("page"))) == null) errors.Add(Pages.NoPage(Text("page")));
        Refuse("Nothing searched", errors);
        var asked = Regex.Split(words.ToLowerInvariant(), @"\s+").Where(w => w.Length > 0).ToList();
        bool Has(string text) => asked.All(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));

        var sb = new StringBuilder();
        var found = kind == "page" ? [] : _store.Asked().Where(i => (kind.Length == 0 || i.Item.Kind == kind) && (page == null || i.Item.Pages.Contains(page.Id))
            && (state == "all" || (state.Length > 0 ? i.State == state : asked.Count > 0 || page != null || i.Item.Open))
            && Has(string.Join(' ', [i.Id, i.Item.Note, i.Item.Title, i.Item.What, i.Item.Pick, i.Item.Result, i.Item.From, .. i.Item.Pages, .. i.Item.Pages.Select(Pages.Name), i.Answer != null ? ItemText.Said(i.Item, i.Answer) : "", i.Item.Heard?.Text ?? ""]))).ToList();
        var within = _store.All().Where(i => i.Open).SelectMany(i => i.Feedback.Select(f => (f, i.Id))).GroupBy(x => x.f).ToDictionary(g => g.Key, g => string.Join(", ", g.Select(x => x.Id)));
        foreach (var i in found.Take(Most))
        {
            sb.Append(i.Id).Append(", ").Append(i.Item.Kind).Append(' ').Append(i.State).Append(", ").Append(ItemText.Age(i.Item.Finished ?? i.Item.Added));
            if (i.Item.Pages.Count > 0) sb.Append(", ").Append(string.Join(" ", i.Item.Pages));
            if (i.Item.From.Length > 0) sb.Append(", by ").Append(i.Item.From);
            sb.Append(": ").Append(i.Item.Title).Append('\n');
            if (i.Answer != null)
            {
                sb.Append("  the user: ").Append(ItemText.Said(i.Item, i.Answer).ReplaceLineEndings("\n  ")).Append('\n');
                foreach (var p in i.Answer.Pictures) sb.Append("  picture: ").Append(Path.Combine(_store.PicturesOf(i.Id), p)).Append('\n');
                if (i.Untaken) Hand(i);
            }
            if (i.Item.Kind == Kinds.Feedback)
            {
                if (i.Item.What.Length > 0) sb.Append("  where: ").Append(i.Item.What).Append('\n');
                if (Feedback.PictureOf(_store, i.Id) is { } picture) sb.Append("  picture: ").Append(picture).Append(" (and note.md)\n");
                if (within.GetValueOrDefault(i.Id) is { } with_) sb.Append("  goes with: ").Append(with_).Append('\n');
                if (i.Untaken) Hand(i);
            }
            if (i.Item.Feedback.Count > 0) sb.Append("  the user's notes: ").Append(string.Join(", ", i.Item.Feedback)).Append('\n');
            if (i.Item.Result.Length > 0) sb.Append("  result: ").Append(i.Item.Result).Append(i.Item.Branch.Length > 0 ? $" (on {i.Item.Branch})" : "").Append('\n');
            if (i.Item.Kind == Kinds.Todo && Directory.Exists(_store.FolderOf(i.Id))) sb.Append("  files: ").Append(_store.FolderOf(i.Id)).Append('\n');
        }
        if (found.Count > Most) sb.Append($"... and {found.Count - Most} more: give more words, a kind or a page\n");
        if (page == null && state.Length == 0 && (kind == "page" || kind.Length == 0 && asked.Count > 0))
        {
            var data = DesignData.Load(paths);
            var states = new StateView(ItemTree.From(data), new StateStore(paths.StateFile).Read(out _));
            var pages = data.Things.Select(t => (t.Id, t.Name, t.Words.Summary, File: Path.Combine(paths.Design, t.File)))
                .Concat(data.Areas.Select(r => (r.Id, r.Name, r.Intro, File: Path.Combine(paths.Design, r.File)))).Where(p => Has(p.Id + " " + p.Name + " " + (File.Exists(p.File) ? File.ReadAllText(p.File) : ""))).ToList();
            foreach (var p in pages.Take(Most)) sb.Append("page ").Append(p.Id).Append(" (").Append(p.Name).Append(states.Shown(p.Id) is { } s ? $", {States.Key(s)}" : "").Append("): ").Append(Courier.Short(p.Item3, 160)).Append('\n');
            if (pages.Count > Most) sb.Append($"... and {pages.Count - Most} more pages\n");
        }
        if (sb.Length == 0) sb.Append("Nothing found.\n");
        return End(sb, false, [], "");
    }

    // --- what they share ---

    static T? Try<T>(List<string> errors, string where, Func<T> read)
    {
        try { return read(); }
        catch (DesignToolException e) { errors.Add(where.Length > 0 ? e.Message.Replace(where + ": ", "") : e.Message); return default; }
    }

    static void Refuse(string what, List<string> errors)
    {
        if (errors.Count > 0) throw new DesignToolException($"{what}.\n{string.Join('\n', errors.Distinct().Select(e => "- " + e))}");
    }

    List<Asked> ByIds(Fields a, List<string> errors)
    {
        var ids = (Try(errors, "", () => a.Ids("ids")) ?? []).Distinct().ToList();
        if (ids.Count == 0) errors.Add("give ids (find shows them)");
        var found = new List<Asked>();
        List<Asked>? all = null;
        foreach (var id in ids)
        {
            if ((_store.Get(id) ?? FeedbackOf(id)) is { } i) { found.Add(i); continue; }
            var near = (all ??= _store.Asked()).Where(x => x.Item.Open && x.Id.Contains(id, StringComparison.OrdinalIgnoreCase)).Take(3).Select(x => x.Id).ToList();
            errors.Add($"no {id}" + (near.Count > 0 ? $", nearest: {string.Join(", ", near)}" : ""));
        }
        return found;
    }

    readonly HashSet<string> _handed = [];

    // The caller reads the answer in this call's result: it needs no message any more.
    void Hand(Asked a)
    {
        // Feedback is the main agent's: a worker who sees it does not take it from them.
        if (a.Item.Kind == Kinds.Feedback && paths.Root != paths.Home || a.Taken != null || !_handed.Add(a.Id)) return;
        // Also while the courier is bringing it to a chat: then it is read twice, not refused again.
        _store.Take(a, caller.Name);
    }

    bool Commits(Fields a, List<string> errors)
    {
        var commit = Try<bool?>(errors, "", () => a.Flag("commit")) ?? false;
        // A site of its own keeps every change by itself (Git.Keep).
        if (paths.Own != null) return false;
        if (commit && paths.Root != paths.Home) errors.Add($"commit only from {paths.Home}: that is where the items are, and its own agent commits there");
        return commit;
    }

    IEnumerable<string> FilesOf(string id) => new[] { _store.FileOf(id), _store.AnswerFileOf(id), _store.FolderOf(id) }.Select(f => Path.GetRelativePath(paths.Home, f).Replace('\\', '/'));

    // The answers the courier could not bring (no Orca, no such chat) come with the next call of anybody.
    static readonly TimeSpan Overdue = TimeSpan.FromSeconds(90), OverdueNotes = Courier.LongestNotes + TimeSpan.FromMinutes(1);

    string End(StringBuilder sb, bool commit, IEnumerable<string> ids, string what, List<string>? gone = null)
    {
        if (commit)
        {
            var list = ids.ToList();
            var there = list.SelectMany(FilesOf).Where(f => File.Exists(Path.Combine(paths.Home, f)) || Directory.Exists(Path.Combine(paths.Home, f))).ToList();
            var message = $"{what}: {(list.Count == 1 ? sb.ToString().Split('\n')[0][2..] : string.Join(", ", list))}";
            try { sb.Append("Committed ").Append(Git.Commit(paths.Home, there, gone ?? [], Courier.Short(message, 200))).Append('\n'); }
            catch (DesignToolException e) { sb.Append("NOT COMMITTED, it is done on disk: ").Append(e.Message).Append('\n'); }
        }
        var all = _store.Asked();
        var late = all.Where(a => a.Untaken && a.Answer != null && a.Given < DateTimeOffset.Now - Overdue && !_handed.Contains(a.Id)).ToList();
        if (late.Count > 0)
        {
            sb.Append("\nThe user's answers that could not be brought to who asked:\n");
            foreach (var a in late)
            {
                sb.Append(Courier.Entry(a, from: true)).Append('\n');
                Hand(a);
            }
            sb.Append('\n');
        }
        var left = paths.Root != paths.Home ? [] : all.Where(a => a.Item.Kind == Kinds.Feedback && a.Untaken && a.Given < DateTimeOffset.Now - OverdueNotes && !_handed.Contains(a.Id)).OrderBy(a => a.Given).ToList();
        if (left.Count > 0)
        {
            sb.Append('\n').Append(Feedback.Letter(_store, left)).Append("\n\n");
            foreach (var a in left) Hand(a);
        }
        var notes = ItemStore.ForAgents([.. all.Select(a => a.Item)]).Count(i => i.Kind == Kinds.Feedback);
        var (waits, answered, todos) = (all.Count(a => a.Waits), all.Count(a => a.State == "answered"), all.Count(a => a.Item.Kind == Kinds.Todo && a.Item.Open));
        return sb.Append($"For the user: {waits}. Answered, to finish: {answered}. {(notes > 0 ? $"Feedback: {notes}. " : "")}Todos: {todos}.").ToString();
    }
}
