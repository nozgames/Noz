using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace NoZ.Design;

// The user's F11 notes as items: each is taken in by itself, from whichever checkout it was
// left in, and brought to the game's main agent as a message (Courier.cs). Its picture and what the game recorded stand
// in artifacts/design/items/<id>/, not in git; the note itself is put away in artifacts/notes/done.
public static class Feedback
{
    public const string Wordless = "(no words: see its picture)";
    // Written by the game, not for reading on a page.
    public static readonly string[] Recorded = ["note.md", "state.json", "taken.json"];

    // The ones left since the last time, as items; how many.
    public static int TakeIn(ItemStore store)
    {
        var paths = store.Paths;
        // Only the main checkout does: a branch that tries these tools out would take the notes away from it.
        if (paths.Root != paths.Home || Note.Open(paths.NoteCheckouts).Count == 0) return 0;
        using var adding = store.Adding();
        PageList? pages = null;
        var count = 0;
        foreach (var note in Enumerable.Reverse(Note.Open(paths.NoteCheckouts)))
        {
            try
            {
                var title = Regex.Replace(note.Words, @"\s+", " ").Trim() is { Length: > 0 } words ? words : Wordless;
                // In already, and only not put away.
                if (store.All().Any(i => i.Kind == Kinds.Feedback && i.Note == note.Name && i.Title == title)) { note.MoveToDone(); continue; }
                pages ??= new PageList(DesignData.Load(paths));
                var id = store.FreeId(title == Wordless ? "note" : ItemText.IdFrom(title));
                var folder = store.PicturesOf(id);
                Directory.CreateDirectory(folder);
                foreach (var f in new[] { "note.md", "state.json" })
                    if (File.Exists(Path.Combine(note.Folder, f))) File.Copy(Path.Combine(note.Folder, f), Path.Combine(folder, f), overwrite: true);
                // At full size, for the marks' pixels are in state.json; as a JPEG a tenth of what the game writes.
                var marked = Path.Combine(note.Folder, "marked.png");
                if (File.Exists(marked) && !Jpeg(marked, Path.Combine(folder, "marked.jpg"))) File.Copy(marked, Path.Combine(folder, "marked.png"), overwrite: true);
                var checkout = Path.GetFullPath(Path.Combine(note.Folder, "..", "..", ".."));
                var elsewhere = checkout.Equals(Path.GetFullPath(paths.Home), StringComparison.OrdinalIgnoreCase) ? "" : "in " + Path.GetFileName(checkout);
                store.Write(new Item
                {
                    Id = id, Kind = Kinds.Feedback, Title = title, From = "user", Note = note.Name, Added = When(note),
                    What = string.Join(", ", new[] { note.Place, elsewhere }.Where(t => t.Length > 0)), Pages = [.. pages.Suggest(note).Take(1)],
                });
                note.MoveToDone();
                count++;
            }
            // One that is in use or can't be read is looked at again the next time; the others come in.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.Error.WriteLine($"The note {note.Name}: {e.Message}"); }
        }
        return count;
    }

    // Its name begins with the time.
    static DateTimeOffset When(Note note) =>
        note.Name.Length >= 15 && DateTime.TryParseExact(note.Name[..15], "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var at) ? at : Directory.GetCreationTime(note.Folder);

    // What the main agent reads: it needs no call to know what the user said.
    public const int MostInALetter = 20;
    public static string Letter(ItemStore store, IReadOnlyList<Asked> all)
    {
        var sb = new StringBuilder("From the design site (").Append(Game.Current.Name).Append("): the user left ").Append(all.Count == 1 ? "a note" : $"{all.Count} notes").Append(" in the game.");
        foreach (var a in all.Take(MostInALetter)) sb.Append("\n\n").Append(Entry(store, a));
        if (all.Count > MostInALetter) sb.Append($"\n\nAnd {all.Count - MostInALetter} more: find kind=feedback.");
        return sb.Append("\n\nThis is their feedback: look at each picture, then act on it. Finish it by its id with what was done, or put it in a todo or a review (feedback=<ids>), which finishes it along with itself. The page is a guess: link puts it right. note.md beside the picture says where they were and how to get back there.").ToString();
    }

    public static string Entry(ItemStore store, Asked a)
    {
        var sb = new StringBuilder(a.Id);
        var about = string.Join("; ", new[] { string.Join(" ", a.Item.Pages), a.Item.What }.Where(t => t.Length > 0));
        if (about.Length > 0) sb.Append(" (").Append(about).Append(')');
        sb.Append(": ").Append(Courier.Short(a.Item.Title, 1200));
        if (Directory.Exists(store.PicturesOf(a.Id))) sb.Append("\n  ").Append(PictureOf(store, a.Id) ?? store.PicturesOf(a.Id));
        return sb.ToString();
    }

    public static string? PictureOf(ItemStore store, string id) =>
        new[] { "marked.jpg", "marked.png" }.Select(f => Path.Combine(store.PicturesOf(id), f)).FirstOrDefault(File.Exists);

    // False: it is no picture Windows can read.
    static bool Jpeg(string from, string to)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var image = System.Drawing.Image.FromFile(from);
            using var quality = new System.Drawing.Imaging.EncoderParameters(1) { Param = { [0] = new(System.Drawing.Imaging.Encoder.Quality, 85L) } };
            image.Save(to, System.Drawing.Imaging.ImageCodecInfo.GetImageEncoders().First(e => e.FormatID == System.Drawing.Imaging.ImageFormat.Jpeg.Guid), quality);
            return true;
        }
        // What it says of a file that is no picture.
        catch (Exception e) when (e is OutOfMemoryException or ArgumentException or System.Runtime.InteropServices.ExternalException) { return false; }
    }
}
