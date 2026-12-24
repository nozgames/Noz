using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace NoZ.Design;

// Brings the user's answers to the agent that asked, as a message in its chat (README.md
// "How an answer reaches the agent"), and their F11 notes to the game's main agent (Feedback.cs). The main checkout's site has one;
// nobody has to wait for anything.
public interface IMessenger
{
    // False: that chat can't be reached.
    Task<bool> Send(string chat, string text);
    // The chat open in the game's main checkout, and its name: who gets an answer whose asker is gone.
    Task<(string Chat, string Name)?> MainChat();
}

public sealed class Courier(ItemStore store, IMessenger messenger)
{
    // The user may still change it, and several answers go together.
    public static readonly TimeSpan Quiet = TimeSpan.FromSeconds(20);
    // They go on playing, and the next note comes: not a message each. But the first doesn't wait for ever.
    public static readonly TimeSpan QuietNotes = TimeSpan.FromSeconds(60), LongestNotes = TimeSpan.FromMinutes(5);
    static readonly TimeSpan TryAgain = TimeSpan.FromSeconds(60);
    readonly Dictionary<string, DateTimeOffset> _notBefore = [];

    public async Task Run(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await Round(DateTimeOffset.Now); }
            // One bad round (a disk that is busy, a file cut off) must not end it: the next looks again.
            catch (Exception e) when (e is not OperationCanceledException) { Console.WriteLine($"Answers: {e.Message}"); }
            try { await Task.Delay(TimeSpan.FromSeconds(2), ct); } catch (OperationCanceledException) { return; }
        }
    }

    public async Task Round(DateTimeOffset now)
    {
        Feedback.TakeIn(store);
        await Answers(now);
        await Notes(now);
    }

    async Task Notes(DateTimeOffset now)
    {
        var left = store.Asked().Where(a => a.Item.Kind == Kinds.Feedback && a.Untaken).OrderBy(a => a.Given).ToList();
        if (left.Count == 0 || _notBefore.GetValueOrDefault(Kinds.Feedback) > now) return;
        if (left[^1].Given + QuietNotes > now && left[0].Given + LongestNotes > now) return;
        if (await messenger.MainChat() is { } main && await messenger.Send(main.Chat, Feedback.Letter(store, left)))
            foreach (var a in left) store.Take(a, main.Name);
        else _notBefore[Kinds.Feedback] = now + TryAgain;
    }

    async Task Answers(DateTimeOffset now)
    {
        foreach (var group in store.Asked().Where(a => a.Untaken && a.Answer != null).GroupBy(a => a.Item.Chat).ToList())
        {
            if (group.Max(a => a.Answer!.Given) + Quiet > now || _notBefore.GetValueOrDefault(group.Key) > now) continue;
            var held = new List<(Asked Asked, IDisposable Hold)>();
            try
            {
                foreach (var a in group)
                    // Looked at again once it is held: the user may have taken it back.
                    if (store.Hold(a.Id) is { } hold)
                    {
                        if (store.Get(a.Id) is { Untaken: true } still) held.Add((still, hold));
                        else hold.Dispose();
                    }
                if (held.Count == 0) continue;
                var answers = held.Select(h => h.Asked).OrderBy(a => a.Answer!.Given).ToList();
                var notes = store.Asked().Where(a => a.Item.Kind == Kinds.Feedback && a.Item.Open).ToList();
                string? by = null;
                if (group.Key.Length > 0 && await messenger.Send(group.Key, Letter(answers, notes))) by = answers[0].Item.From;
                else if (await messenger.MainChat() is { } main && main.Chat != group.Key && await messenger.Send(main.Chat, Letter(answers, notes, forAnother: true))) by = main.Name;
                if (by == null) { _notBefore[group.Key] = now + TryAgain; continue; }
                foreach (var a in answers) store.Take(a, by);
                _notBefore.Remove(group.Key);
            }
            finally { foreach (var (_, hold) in held) hold.Dispose(); }
        }
    }

    // What an agent reads: it needs no call to know what the user said.
    public static string Letter(IReadOnlyList<Asked> answers, IReadOnlyList<Asked> notes, bool forAnother = false)
    {
        var sb = new StringBuilder("From the design site (").Append(Game.Current.Name).Append("): the user answered ")
            .Append(answers.Count == 1 ? "what was asked." : $"{answers.Count} things.");
        if (forAnother) sb.Append(" The agent that asked can't be reached, so it comes to you.");
        foreach (var a in answers) sb.Append("\n\n").Append(Entry(a, forAnother));
        var since = answers.Min(a => a.Item.Added);
        var left = notes.Where(n => n.Given >= since).Take(5).ToList();
        if (left.Count > 0)
        {
            sb.Append("\n\nNotes they left in the game since (feedback: the main agent has them too; find <id> shows the picture):");
            foreach (var n in left) sb.Append("\n- ").Append(n.Id).Append(": ").Append(Short(n.Item.Title, 300));
        }
        return sb.Append(answers.All(a => a.Late) ? "\n\nAct on it: it is finished already, so see whether that still stands." : "\n\nAct on it. Then finish it by its id, with what was decided or done (finish).").ToString();
    }

    public static string Entry(Asked a, bool from)
    {
        var sb = new StringBuilder(a.Id).Append(" (").Append(a.Item.Kind);
        if (a.Item.Round > 1) sb.Append(", round ").Append(a.Item.Round);
        if (from && a.Item.From.Length > 0) sb.Append(", asked by ").Append(a.Item.From);
        if (a.Item.Pages.Count > 0) sb.Append(", ").Append(string.Join(", ", a.Item.Pages));
        sb.Append("): ").Append(a.Item.Title);
        if (a.Late) sb.Append("\n(finished before they sent this").Append(a.Item.Result.Length > 0 ? ": " + Short(a.Item.Result, 300) : "").Append(')');
        sb.Append("\n> ").Append(ItemText.Said(a.Item, a.Answer!) is { Length: > 6000 } most ? Short(most, 6000).ReplaceLineEndings("\n> ") + "\n(cut: find shows all of it)" : ItemText.Said(a.Item, a.Answer!).ReplaceLineEndings("\n> "));
        return sb.ToString();
    }

    public static string Short(string text, int most) => text.Length <= most ? text : text[..most].TrimEnd() + "...";
}

// Orca, the program the user's agents run in: `orca agent send` types a message into a chat as a
// person's would be; a busy one gets it after its turn.
public sealed class Orca(string mainCheckout) : IMessenger
{
    // The site is started outside Orca and has none of its variables.
    static string? Program() => new[]
    {
        Environment.GetEnvironmentVariable("ORCA_CLI_COMMAND"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "orca", "resources", "bin", "orca.exe"),
        "/Applications/Orca.app/Contents/Resources/bin/orca",
    }.FirstOrDefault(p => p is { Length: > 0 } && File.Exists(p));

    public async Task<bool> Send(string chat, string text) =>
        await Call("agent", "send", "orca_session_id:" + chat, text, "--json") is { } answer && answer.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True;

    public async Task<(string Chat, string Name)?> MainChat()
    {
        if (await Call("agent", "list", "--worktree", "path:" + mainCheckout.Replace('\\', '/'), "--json") is not { } answer
            || !answer.TryGetProperty("result", out var result) || !result.TryGetProperty("agents", out var agents) || agents.ValueKind != JsonValueKind.Array) return null;
        var chats = agents.EnumerateArray().Where(a => Text(a, "kind") == "chat" && Text(a, "orcaSessionId").Length > 0).ToList();
        // The main agent's chat has the game's or the folder's name; else the only one there is.
        var names = new[] { Game.Current.Name, Path.GetFileName(mainCheckout) };
        var named = chats.Where(a => names.Contains(Text(a, "title"), StringComparer.OrdinalIgnoreCase)).ToList();
        return (named.Count > 0 ? named : chats) switch
        {
            [var one, ..] when named.Count > 0 || chats.Count == 1 => (Text(one, "orcaSessionId"), named.Count > 0 ? Text(one, "title") : Path.GetFileName(mainCheckout)),
            _ => null,
        };
    }

    static string Text(JsonElement e, string key) => Note.Text(e, key) ?? "";

    static async Task<JsonElement?> Call(params string[] args)
    {
        if (Program() is not { } program) return null;
        var info = new ProcessStartInfo(program) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8 };
        foreach (var a in args) info.ArgumentList.Add(a);
        try
        {
            using var p = Process.Start(info)!;
            p.StandardInput.Close();
            var text = p.StandardOutput.ReadToEndAsync();
            _ = p.StandardError.ReadToEndAsync();
            using var late = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try { await p.WaitForExitAsync(late.Token); }
            catch (OperationCanceledException) { p.Kill(entireProcessTree: true); return null; }
            using var doc = JsonDocument.Parse(await text);
            return doc.RootElement.Clone();
        }
        catch (Exception e) when (e is JsonException or System.ComponentModel.Win32Exception or IOException) { return null; }
    }
}
