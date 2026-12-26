namespace NoZ.Design;

// The files the site serves besides its own two, by their address: the one rule for what a request
// gets (Site.cs) and what a link in the words may name (DesignData.NoPage).
//   /images/...            pictures, videos and sounds of design/images
//   /concepts/...          those of design/concepts
//   /items/<id>/<file>     an item's pictures and a todo's files, whatever they are
// Never one that Git LFS has not brought yet: a pointer is no picture.
public sealed record ServedFile(string Path, string Type)
{
    const int Deepest = 10;

    // address: as a link or a request has it, its names percent-encoded. Null: the site has no such file.
    public static ServedFile? At(SitePaths paths, string address) =>
        // A thing's picture may be a file of the game's.
        address.Split('/') is ["", "images", var id, "main.png"] && SitePaths.SafeName(Uri.UnescapeDataString(id)) ? Pictures.FileOf(paths, Uri.UnescapeDataString(id)) is { } picture ? new(picture, Concepts.ContentType(picture) ?? "image/png") : null
        : Named(paths, address) is { } file && File.Exists(file.Path) && !Concepts.IsLfsPointer(file.Path) ? file : null;

    // The same whether the file is there or not; null: none of that name is served.
    public static ServedFile? Named(SitePaths paths, string address)
    {
        var names = address.Split('/');
        if (names.Length is < 3 or > Deepest || names[0].Length > 0) return null;
        // Each name decoded on its own, then looked at: what it means, not how it is written.
        names = [.. names.Skip(1).Select(Uri.UnescapeDataString)];
        if (!names.All(SitePaths.SafeName)) return null;
        var (folder, type) = names[0] switch
        {
            "images" => (paths.Images, Concepts.ContentType(names[^1]) ?? Sound.ContentType(names[^1])),
            "concepts" => (paths.Concepts, Concepts.ContentType(names[^1])),
            "items" when names.Length == 3 => (Directory.Exists(System.IO.Path.Combine(paths.Items, names[1])) ? paths.Items : paths.ItemPictures, ItemType(names[^1])),
            _ => ("", null),
        };
        return type == null ? null : new(System.IO.Path.Combine([folder, .. names[1..]]), type);
    }

    static string ItemType(string file) => Concepts.ContentType(file) ?? Sound.ContentType(file) ?? System.IO.Path.GetExtension(file).ToLowerInvariant() switch
    {
        ".gif" => "image/gif",
        ".json" => "application/json; charset=utf-8",
        ".md" or ".txt" or ".log" => "text/plain; charset=utf-8",
        _ => "application/octet-stream",
    };
}
