using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;

namespace NoZ.Design;

// What an agent asks of the user (a question, or a review: something to try) and what is asked of
// the agents (a todo, or feedback: an F11 note of the user's, Feedback.cs). One file each, in the main checkout's design/items, whichever worktree asks:
//   <id>.json           the item; the tools write it
//   <id>.answer.json    the user's answer; only their page writes it (Answers.cs), and who was given it is added (Take)
//   <id>/               a todo's files, in git
// and in its artifacts/design/items/<id>/, not in git: the pictures of a question or a review, what an F11 note recorded, and
// those pasted into an answer (mine-<hex>.png).
public static class Kinds
{
    public const string Question = "question", Review = "review", Todo = "todo", Feedback = "feedback";
    public static readonly string[] All = [Question, Review, Todo, Feedback];
}

public sealed record ItemPicture(string File = "", string Caption = "", string Before = "");
public sealed record ItemChoice(string Name = "", string What = "", string File = "");
// What the user said in the round before, shown above the new one.
// What is empty isn't in the file, so each has its default.
public sealed record Heard(string Answer = "", string Chosen = "", string Text = "", List<string>? Pictures = null)
{
    public List<string> Pictures { get; init; } = Pictures ?? [];
}

public sealed record Item
{
    public string Id { get; init; } = "";
    public string Kind { get; init; } = "";
    // What is asked, what there is to try, what is to be done.
    public string Title { get; init; } = "";
    public string What { get; init; } = "";
    public List<string> Pages { get; init; } = [];
    // Who asks: "user" (a todo they asked for), else the agent, by its checkout's name; Chat: its Orca chat.
    public string From { get; init; } = "";
    public string Chat { get; init; } = "";
    public DateTimeOffset Added { get; init; }
    public int Round { get; init; } = 1;

    public string Pick { get; init; } = "";
    public List<ItemChoice> Choices { get; init; } = [];
    // A line that starts "$ " is a command, any other a step.
    public List<string> Try { get; init; } = [];
    public List<string> Look { get; init; } = [];
    public List<string> Faults { get; init; } = [];
    public List<ItemPicture> Pictures { get; init; } = [];
    public Heard? Heard { get; init; }
    // The F11 note it was made from.
    public string Note { get; init; } = "";
    // The feedback a todo or a review is about, by id: finished along with it.
    public List<string> Feedback { get; init; } = [];
    // Feedback: who was given it.
    public Taken? Taken { get; init; }

    public DateTimeOffset? Finished { get; init; }
    public string Result { get; init; } = "";
    public string By { get; init; } = "";
    // The worktree's branch a todo was finished on: it may not be merged yet.
    public string Branch { get; init; } = "";

    [JsonIgnore] public bool Open => Finished == null;
    [JsonIgnore] public bool ForUser => Kind is Kinds.Question or Kinds.Review;
}

public sealed record ItemAnswer
{
    public const string Own = "own", Pick = "pick", Choice = "choice", Accept = "accept", Deny = "deny";
    public int Round { get; init; } = 1;
    // A question: own (Text says it), pick (the agent's), choice (Chosen). A review: accept or deny.
    public string Answer { get; init; } = "";
    public string Chosen { get; init; } = "";
    public string Text { get; init; } = "";
    public List<string> Pictures { get; init; } = [];
    public DateTimeOffset Given { get; init; }
    public Taken? Taken { get; init; }
}

// The agent that was given an answer, or feedback, and when.
public sealed record Taken(string By, DateTimeOffset At);
// Until 0.8.0 that was a file of its own, taken.json beside the item's pictures: still read, and `convert` puts it where it is now.
sealed record OldTaken(DateTimeOffset Given, string By, DateTimeOffset At);

// An item with its answer, if it has one for its round, and who was given that.
public sealed record Asked(Item Item, ItemAnswer? Answer, Taken? Taken)
{
    public string Id => Item.Id;
    public bool Waits => Item.Open && Item.ForUser && Answer == null;
    public bool Untaken => (Item.Open || Late) && (Answer != null || Item.Kind == Kinds.Feedback) && Taken == null;
    // They were at it when an agent finished it: their word still goes to the agent. For a week: who was given an older one may not be known.
    public bool Late => Item.ForUser && Answer?.Given > Item.Finished && Answer.Given > DateTimeOffset.Now.AddDays(-7);
    // What there is to be given to an agent: the user's answer, or the feedback itself; when they gave it.
    public DateTimeOffset Given => Answer?.Given ?? Item.Added;
    public string State => !Item.Open ? "finished" : Answer != null ? "answered" : "open";
    // Changes when anything of it does: a page keeps what is the same.
    public string Key => $"{Item.Round}.{Item.Added.UtcTicks:x}.{Item.Finished?.UtcTicks:x}.{Answer?.Given.UtcTicks:x}.{Taken?.At.UtcTicks:x}.{Item.GetHashOf()}";
}

public static class ItemText
{
    // The same in every process, unlike a string's own.
    public static string GetHashOf(this Item item)
    {
        ulong h = 14695981039346656037;
        foreach (var c in JsonSerializer.Serialize(item, ItemStore.Json)) h = (h ^ c) * 1099511628211;
        return h.ToString("x", CultureInfo.InvariantCulture);
    }

    // The user's answer in words.
    public static string Said(Item item, ItemAnswer a) => Said(a.Answer, a.Chosen, a.Text, item.Pick);
    public static string Said(string answer, string chosen, string text, string pick = "")
    {
        var head = answer switch
        {
            ItemAnswer.Accept => "ACCEPT",
            ItemAnswer.Deny => "DENY",
            ItemAnswer.Pick => "go with your pick" + (pick.Length > 0 ? $" ({pick})" : ""),
            ItemAnswer.Choice => "",
            _ => "",
        };
        if (chosen.Length > 0) head += (head.Length > 0 ? ", chose " : "chose ") + chosen;
        text = text.Trim();
        return head.Length == 0 ? text : text.Length == 0 ? head : head + ": " + text;
    }

    // An id out of what is asked: its first words that say something.
    static readonly HashSet<string> Small = [.. "a an the is are be do does did to of in on at it its we you i our your or and for with should would could can will what which how that this there from as by".Split(' ')];
    public static string IdFrom(string title)
    {
        var words = Regex.Matches(title.ToLowerInvariant().Replace("'", "").Replace("’", ""), "[a-z0-9]+").Select(m => m.Value).ToList();
        var telling = words.Where(w => !Small.Contains(w)).ToList();
        var id = "";
        foreach (var w in telling.Count > 0 ? telling : words)
        {
            if (id.Length > 0 && (id.Length + 1 + w.Length > 32 || id.Count(c => c == '-') == 3)) break;
            id += (id.Length > 0 ? "-" : "") + w;
        }
        return id.Length == 0 ? "item" : id.Length > 40 ? id[..40] : id;
    }

    // "3 todos, 1 note": what of the agents' is open somewhere.
    public static string Counted(IReadOnlyCollection<Item> open)
    {
        static string Of(int n, string what) => n == 0 ? "" : $"{n} {what}{(n == 1 ? "" : "s")}";
        return string.Join(", ", new[] { Of(open.Count(i => i.Kind == Kinds.Feedback), "note"), Of(open.Count(i => i.Kind == Kinds.Todo), "todo") }.Where(t => t.Length > 0));
    }

    public static string Age(DateTimeOffset at)
    {
        var t = DateTimeOffset.Now - at;
        return t.TotalMinutes < 1 ? "just now" : t.TotalMinutes < 60 ? $"{(int)t.TotalMinutes} min ago" : t.TotalHours < 24 ? $"{(int)t.TotalHours} h ago" : (int)t.TotalDays == 1 ? "yesterday" : $"{((int)t.TotalDays).ToString(CultureInfo.InvariantCulture)} days ago";
    }
}

public class ItemStore(SitePaths paths)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
        // What is empty isn't written: the files are read in git.
        TypeInfoResolver = new DefaultJsonTypeInfoResolver
        {
            Modifiers = { type => { foreach (var p in type.Properties) if (p.PropertyType == typeof(string)) p.ShouldSerialize = (_, v) => v is string { Length: > 0 }; else if (p.PropertyType.IsAssignableTo(typeof(System.Collections.ICollection))) p.ShouldSerialize = (_, v) => v is System.Collections.ICollection { Count: > 0 }; } },
        },
    };

    public SitePaths Paths { get; } = paths;
    public string Dir => Paths.Items;
    public string FileOf(string id) => Path.Combine(Dir, id + ".json");
    public string AnswerFileOf(string id) => Path.Combine(Dir, id + ".answer.json");
    // A todo's files; an item's pictures.
    public string FolderOf(string id) => Path.Combine(Dir, id);
    public string PicturesOf(string id) => Path.Combine(Paths.ItemPictures, id);
    public string OldTakenFileOf(string id) => Path.Combine(PicturesOf(id), "taken.json");

    public static bool SafeId(string id) => id is { Length: > 0 and <= 64 } && id.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-') && id[0] != '-' && id[^1] != '-';

    // --- reading ---

    // A file is read again only when it changed: the finished ones pile up, and a page asks for all.
    static readonly ConcurrentDictionary<string, (long Time, long Size, object? Value)> Read_ = new(StringComparer.OrdinalIgnoreCase);

    static T? Read<T>(FileInfo file) where T : class
    {
        if (!file.Exists) return null;
        if (Read_.TryGetValue(file.FullName, out var had) && had.Time == file.LastWriteTimeUtc.Ticks && had.Size == file.Length) return (T?)had.Value;
        T? value;
        try { value = ReadText(file.FullName) is { } text ? JsonSerializer.Deserialize<T>(text, Json) : null; }
        catch (JsonException) { value = null; }
        // One written this very moment can change again within the clock's step.
        if (DateTime.UtcNow - file.LastWriteTimeUtc > TimeSpan.FromSeconds(1)) Read_[file.FullName] = (file.LastWriteTimeUtc.Ticks, file.Length, value);
        return value;
    }

    // Newest first.
    public List<Asked> Asked()
    {
        if (!Directory.Exists(Dir)) return [];
        var files = new DirectoryInfo(Dir).GetFiles("*.json").ToDictionary(f => f.Name, StringComparer.Ordinal);
        var all = new List<Asked>();
        foreach (var (name, file) in files)
        {
            var id = name[..^5];
            if (!SafeId(id) || Read<Item>(file) is not { } item || item.Kind.Length == 0) continue;
            all.Add(With(item with { Id = id }, files.GetValueOrDefault(id + ".answer.json")));
        }
        return [.. all.OrderByDescending(a => a.Item.Added).ThenBy(a => a.Id, StringComparer.Ordinal)];
    }

    public List<Item> All() => [.. Asked().Select(a => a.Item)];
    // What is open for the agents on a page, oldest first: its todos, and the feedback that is in none.
    public List<Item> Todos(string page) => [.. ForAgents(All()).Where(i => i.Pages.Contains(page)).Reverse()];
    public static IEnumerable<Item> ForAgents(IReadOnlyCollection<Item> all)
    {
        var within = all.Where(i => i.Open).SelectMany(i => i.Feedback).ToHashSet(StringComparer.Ordinal);
        return all.Where(i => i.Open && (i.Kind == Kinds.Todo || i.Kind == Kinds.Feedback && !within.Contains(i.Id)));
    }

    public Asked? Get(string id) => SafeId(id) && Read<Item>(new FileInfo(FileOf(id))) is { } item ? With(item with { Id = id }, new FileInfo(AnswerFileOf(id))) : null;

    Asked With(Item item, FileInfo? answerFile)
    {
        var answer = answerFile != null ? Read<ItemAnswer>(answerFile) : null;
        // One given to an earlier round is not this round's.
        if (answer != null && answer.Round != item.Round) answer = null;
        var asked = new Asked(item, answer, item.Kind == Kinds.Feedback ? item.Taken : answer?.Taken);
        if (asked.Taken != null || answer == null && item.Kind != Kinds.Feedback) return asked;
        return Read<OldTaken>(new FileInfo(OldTakenFileOf(item.Id))) is { } old && old.Given.UtcTicks == asked.Given.UtcTicks ? asked with { Taken = new(old.By, old.At) } : asked;
    }

    // Changes when an item or an answer does, who has it too: what an open page asks every few seconds.
    public string Version()
    {
        ulong h = 14695981039346656037;
        void Add(string s) { foreach (var c in s) h = (h ^ c) * 1099511628211; }
        if (Directory.Exists(Dir))
            foreach (var f in new DirectoryInfo(Dir).GetFiles("*.json").OrderBy(f => f.Name, StringComparer.Ordinal))
                Add(f.Name + f.LastWriteTimeUtc.Ticks);
        return h.ToString("x", CultureInfo.InvariantCulture);
    }

    // --- writing ---

    public void Write(Item item) => WriteText(FileOf(item.Id), JsonSerializer.Serialize(item with { Id = "" }, Json) + "\n");

    // One program adds at a time, whatever checkout it is of: an id is free until the item is written.
    // The file goes with the program that has it, also when that is killed.
    public IDisposable Adding()
    {
        Directory.CreateDirectory(Paths.Locks);
        FileStream? held = null;
        Again(() => held = new FileStream(Path.Combine(Paths.Locks, ".adding"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose), 400);
        return held!;
    }

    // An id nobody has or had: the one asked for, else with -2, -3 ... after it.
    public string FreeId(string wanted, IEnumerable<string>? also = null)
    {
        var id = wanted;
        for (var n = 2; Exists(id) || also?.Contains(id) == true; n++) id = $"{wanted}-{n}";
        return id;
    }
    public bool Exists(string id) => File.Exists(FileOf(id)) || Directory.Exists(FolderOf(id));

    public void Remove(string id)
    {
        foreach (var f in new[] { FileOf(id), AnswerFileOf(id) }) if (File.Exists(f)) Again(() => File.Delete(f));
        foreach (var d in new[] { FolderOf(id), PicturesOf(id) }) if (Directory.Exists(d)) Again(() => Directory.Delete(d, recursive: true));
    }

    // Nobody else gives this answer out while it is held; null: somebody does. A program that ends lets go of it, and
    // a file left by a PC that lost its power holds nothing: it is held by being open.
    public IDisposable? Hold(string id)
    {
        Directory.CreateDirectory(Paths.Locks);
        try { return new FileStream(Path.Combine(Paths.Locks, id), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    // As it is on disk now, and only if it is still what was given.
    public void Take(Asked a, string by) => Take(a, new Taken(by, DateTimeOffset.Now));
    public void Take(Asked a, Taken taken)
    {
        if (Get(a.Id) is not { } now || now.Given.UtcTicks != a.Given.UtcTicks) return;
        if (a.Item.Kind == Kinds.Feedback) Write(now.Item with { Taken = taken });
        else if (now.Answer != null) WriteAnswer(a.Id, now.Answer with { Taken = taken });
    }
    public void WriteAnswer(string id, ItemAnswer answer) => WriteText(AnswerFileOf(id), JsonSerializer.Serialize(answer, Json) + "\n");

    public static void WriteText(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temp = file + "." + Guid.NewGuid().ToString("N")[..6] + ".tmp";
        File.WriteAllText(temp, text);
        Again(() => File.Move(temp, file, overwrite: true));
        Read_.TryRemove(file, out _);
    }

    // Read while another program may be writing or moving it: gone is null, held is tried again.
    static string? ReadText(string file)
    {
        for (var i = 0; ; i++)
        {
            try
            {
                using var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
                return reader.ReadToEnd();
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && i < 20) { Thread.Sleep(10); }
        }
    }

    // Another program reads a file for a moment now and then (the site serving a picture, a virus scanner).
    public static void Again(Action act, int times = 40)
    {
        for (var i = 0; ; i++)
        {
            try { act(); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && i < times) { Thread.Sleep(50); }
        }
    }
}
