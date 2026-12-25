//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.IO.Compression;
using System.Text.Json.Nodes;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace NoZ.Drive;

public static partial class Driver
{
    // Only read the layout produced by note_review. A manifest cannot redirect an
    // image to another directory, or make a local collection of unrelated files public.
    public static string ReviewInput(string folder, string relative)
    {
        var path = folder;
        foreach (var component in relative.Split('/'))
        {
            path = Path.Combine(path, component);
            if (!Path.Exists(path)) throw new ToolException($"Missing review file {relative}.");
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new ToolException($"Unexpected link in review file {relative}.");
        }
        return path;
    }

    public static async Task<ToolResult> NoteExport(JsonObject a, CancellationToken ct)
    {
        var root = GameRoot.Resolve(Str(a, "root")).Path;
        var folders = new List<string> { ReqStr(a, "review") };
        if (a["also"] != null)
        {
            if (a["also"] is not JsonArray { Count: >= 1 and <= 15 } additional)
                throw new ToolException("also takes 1–15 more review folders.");
            foreach (var path in additional)
                if (path is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text))
                    folders.Add(text);
                else throw new ToolException("Expected a review folder in also.");
        }
        var destination = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Str(a, "out") ??
            $"artifacts/shots/site-{Guid.NewGuid().ToString("N")[..10]}", root));
        if (Path.Exists(destination)) throw new ToolException($"Choose a new export path. {destination} already exists.");
        var zip = destination.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
        var marks = Bool(a, "marks");
        var views = new List<(string Folder, string Level, JsonNode? View)>();
        foreach (var path in folders)
        {
            var folder = Path.GetFullPath(path, root);
            var manifest = JsonNode.Parse(await File.ReadAllTextAsync(ReviewInput(folder, "review.json"), ct));
            if (manifest?["level"]?.GetValue<string>() is not { Length: > 0 } sourceLevel ||
                manifest["views"] is not JsonArray { Count: > 0 } sourceViews)
                throw new ToolException("Expected a saved review with a level and at least one view.");
            foreach (var view in sourceViews) views.Add((folder, sourceLevel, view));
        }
        var level = views[0].Level;

        var output = new JsonArray();
        var files = new List<(string Input, string Output, string? Thumb)>();
        var clips = new List<(string Input, string Output)>();
        foreach (var (folder, sourceLevel, view) in views)
        {
            if (view?["id"]?.GetValue<string>() is not { Length: > 0 } id ||
                id.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')))
                throw new ToolException("Invalid note ID in review.");
            var number = (output.Count + 1).ToString("D2");
            var text = view["text"]?.GetValue<string>() ?? "";
            var title = view["title"]?.GetValue<string>()?.Trim();
            // The default title in a capture is the full, unedited feedback.
            if (string.IsNullOrEmpty(title) || (!marks && title == text.Trim())) title = $"Note {number}";
            var item = new JsonObject { ["title"] = title, ["summary"] = view["summary"]?.GetValue<string>() ?? "" };
            if (folders.Count > 1) item["level"] = sourceLevel;
            if (marks) item["text"] = text;
            var thumb = $"views/{number}-thumb.webp";
            item["thumb"] = thumb;
            foreach (var key in new[] { "after", "before", "detail", "marked" })
            {
                if (key == "marked" && !marks) continue;
                if (key != "after" && view[key] == null) continue;
                var expected = key == "after" ? $"{id}.png" : $"{key}/{id}.png";
                if (view[key]?.GetValue<string>() != expected)
                    throw new ToolException($"Expected {expected} for the {key} image of note {number}.");
                var name = $"views/{number}-{key}.webp";
                item[key] = name;
                files.Add((ReviewInput(folder, expected), name, key == (view["detail"] == null ? "after" : "detail") ? thumb : null));
            }
            if (view["gallery"] is { } variants)
            {
                if (variants is not JsonArray { Count: >= 2 and <= 24 } images || view["detail"] == null)
                    throw new ToolException($"Invalid gallery for note {number}.");
                var gallery = new JsonArray();
                foreach (var image in images)
                {
                    var expected = DetailPath(id, gallery.Count);
                    if (image?["label"]?.GetValue<string>() is not { Length: > 0 } label ||
                        image["image"]?.GetValue<string>() != expected)
                        throw new ToolException($"Expected a labelled {expected} in the gallery for note {number}.");
                    var name = gallery.Count == 0 ? $"views/{number}-detail.webp" : $"views/{number}-detail-{gallery.Count + 1:00}.webp";
                    if (gallery.Count != 0) files.Add((ReviewInput(folder, expected), name, null));
                    gallery.Add(new JsonObject { ["label"] = label, ["image"] = name });
                }
                item["gallery"] = gallery;
            }
            if (Bool(a, "audio") && view["audio"]?.GetValue<string>() is { } clip)
            {
                if (clip != $"audio/{id}.wav") throw new ToolException($"Invalid clip for note {number}.");
                var input = ReviewInput(folder, clip);
                CheckWave(input, false);
                var dest = $"views/{number}-mix.wav";
                clips.Add((input, dest));
                item["audio"] = dest;
            }
            output.Add(item);
        }

        // Build beside the destination so a failed or cancelled run never leaves a
        // half-ready website at the requested path. No original HTML or metadata is copied.
        var staging = destination + $".tmp-{Guid.NewGuid():N}";
        var site = zip ? Path.Combine(staging, "site") : staging;
        try
        {
            Directory.CreateDirectory(Path.Combine(site, "views"));
            foreach (var (input, name) in clips) File.Copy(input, Path.Combine(site, name));
            var options = new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = 2 };
            await Parallel.ForEachAsync(files, options, async (file, token) =>
            {
                var decoder = new DecoderOptions { SkipMetadata = true, MaxFrames = 1 };
                using var image = await Image.LoadAsync<Rgba32>(decoder, file.Input, token);
                if (image.Metadata.DecodedImageFormat != PngFormat.Instance)
                    throw new ToolException($"Expected a PNG in {file.Input}.");
                var encoder = new WebpEncoder { FileFormat = WebpFileFormatType.Lossless, SkipMetadata = true };
                await image.SaveAsWebpAsync(Path.Combine(site, file.Output), encoder, token);
                if (file.Thumb != null)
                {
                    image.Mutate(x => x.Resize(new ResizeOptions { Size = new Size(128, 80), Mode = ResizeMode.Crop }));
                    await image.SaveAsWebpAsync(Path.Combine(site, file.Thumb), new WebpEncoder { Quality = 85, SkipMetadata = true }, token);
                }
            });
            var data = new JsonObject { ["level"] = level, ["views"] = output };
            await WriteReviewPage(site, level, data.ToJsonString(), ct);
            // Archive only the generated site. Keep the original review and private replay files out.
            var archive = Path.Combine(staging, "review.zip");
            if (zip)
                await ZipFile.CreateFromDirectoryAsync(site, archive, CompressionLevel.Fastest, includeBaseDirectory: false, ct);
            ct.ThrowIfCancellationRequested();
            if (zip) File.Move(archive, destination);
            else Directory.Move(site, destination);
        }
        finally
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        }
        var open = zip ? $"Extract {destination} and open index.html" : $"Open {Path.Combine(destination, "index.html")}";
        static string Count(int n, string noun) => n == 1 ? $"1 {noun}" : $"{n} {noun}s";
        return ToolResult.Text($"{Count(views.Count, "note")}, {Count(files.Count, "image")}, " +
            $"{Count(views.Count, "thumbnail")} and {Count(clips.Count, "audio clip")}. " +
            $"Original annotations {(marks ? "included" : "omitted")}. {open}. Local export only.");
    }
}
