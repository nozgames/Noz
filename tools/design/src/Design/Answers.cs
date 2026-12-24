namespace NoZ.Design;

// The user's answers, written by their page and by nothing else: Site.cs has the only one of these,
// and no tool calls it. An answer can be taken back until an agent was given it.
public sealed class Answers(ItemStore store)
{
    public const int MostPictures = 12;
    public const long MaxBytes = 20 * 1024 * 1024;
    readonly Lock _lock = new();

    public sealed record Given(int Round, string? Answer, string? Chosen, string? Text, List<string>? Pictures, string? Title = null);

    // Null: done. Else the HTTP status and what is wrong; the page still has what was typed.
    public (int Status, string Why)? Give(string id, Given given)
    {
        lock (_lock)
        {
            if (Open(id, given.Round, out var a) is { } no) return a == null && given.Title is { Length: > 0 } title ? Left(id, title, given) : no;
            if (a!.Answer != null) return (409, "this was answered already");
            var item = a.Item;
            var (answer, chosen, text) = (given.Answer ?? "", given.Chosen ?? "", (given.Text ?? "").Trim());
            var pictures = given.Pictures ?? [];
            if (pictures.Any(p => !Mine(p) || !File.Exists(Path.Combine(store.PicturesOf(id), p)))) return (400, "a picture that is not there");
            var good = item.Kind == Kinds.Review ? answer is ItemAnswer.Accept or ItemAnswer.Deny : answer is ItemAnswer.Own or ItemAnswer.Pick or ItemAnswer.Choice;
            if (!good) return (400, "no such answer");
            if (answer == ItemAnswer.Own && text.Length == 0 && pictures.Count == 0) return (400, "Nothing written yet");
            if (answer == ItemAnswer.Pick && item.Pick.Length == 0) return (400, "it has no pick");
            if (chosen.Length > 0 && item.Choices.All(c => c.Name != chosen)) return (400, "no such choice");
            if (answer == ItemAnswer.Choice && chosen.Length == 0 || answer == ItemAnswer.Accept && chosen.Length == 0 && item.Choices.Count > 0) return (400, "Choose one first");
            store.WriteAnswer(id, new ItemAnswer { Round = item.Round, Answer = answer, Chosen = chosen, Text = text, Pictures = pictures, Given = DateTimeOffset.Now });
            return null;
        }
    }

    // An agent removed it while they were at it: what they say goes to the game's main agent, as their notes do.
    public const int AsNote = 202;
    (int Status, string Why) Left(string id, string title, Given given)
    {
        var said = ItemText.Said(given.Answer ?? "", given.Chosen ?? "", given.Text ?? "");
        if (said.Length == 0) return (400, "Nothing written yet");
        if (!ItemStore.SafeId(id)) return (404, "This is no longer asked");
        using var adding = store.Adding();
        store.Write(new Item
        {
            Id = store.FreeId("re-" + (id.Length > 50 ? id[..50].TrimEnd('-') : id)), Kind = Kinds.Feedback, From = "user", Added = DateTimeOffset.Now,
            Title = $"{said} (their answer to “{Courier.Short(title.Trim(), 200)}”, which an agent had removed)",
        });
        return (AsNote, "Sent to the agents");
    }

    // Taken back, to be given again.
    public (int Status, string Why)? Undo(string id, int round)
    {
        lock (_lock)
        {
            using var hold = store.Hold(id);
            if (Open(id, round, out var a) is { } no) return no;
            if (a!.Answer == null) return null;
            if (hold == null || a.Taken != null) return (409, "It has been read already: write a todo, or say it in the chat");
            ItemStore.Again(() => File.Delete(store.AnswerFileOf(id)));
            return null;
        }
    }

    // A picture pasted into an answer that is being written; its name, for Give.
    public (string? Name, int Status, string Why) AddPicture(string id, int round, byte[] bytes)
    {
        lock (_lock)
        {
            if (Open(id, round, out _) is { } no) return (null, no.Status, no.Why);
            // By what it is, not by what it says it is.
            var type = bytes.AsSpan().StartsWith(Png) ? "png" : bytes.AsSpan().StartsWith(Jpeg) ? "jpg" : null;
            if (type == null) return (null, 400, "a png or a jpg");
            var folder = store.PicturesOf(id);
            Directory.CreateDirectory(folder);
            var name = $"mine-{Guid.NewGuid().ToString("N")[..8]}.{type}";
            File.WriteAllBytes(Path.Combine(folder, name), bytes);
            return (name, 200, "");
        }
    }

    static ReadOnlySpan<byte> Png => [0x89, (byte)'P', (byte)'N', (byte)'G'];
    static ReadOnlySpan<byte> Jpeg => [0xFF, 0xD8, 0xFF];

    static bool Mine(string name) => name.StartsWith("mine-", StringComparison.Ordinal) && SitePaths.SafeName(name);

    (int Status, string Why)? Open(string id, int round, out Asked? a)
    {
        a = store.Get(id);
        if (a == null || !a.Item.ForUser) return (404, "This is no longer asked");
        // Finished under their hands, with no answer: they still have their say.
        if (!a.Item.Open && a.Answer != null && !a.Late) return (409, "This is finished already");
        return a.Item.Round != round ? (409, "There is a newer round of this") : null;
    }
}
