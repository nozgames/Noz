//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A generated sprite's picture asked of the generation server (GenerationClient) and put into its
//  document.
//

using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace NoZ.Editor;

public static class SpriteGenerator
{
    public static PipelineRequest BuildGenerationRequest(this GeneratedSpriteDocument doc)
    {
        var gen = doc.Generation;
        var config = gen.Config.Value;
        var prompt = GenerationConfig.FormatPrompt(config?.Prompt ?? "", gen.Prompt);
        var negPrompt = GenerationConfig.FormatPrompt(config?.NegativePrompt ?? "", gen.NegativePrompt);
        var server = EditorApplication.Config?.GenerationServer ?? "http://127.0.0.1:7860";

        var references = new List<Dictionary<string, object>>();

        // Use vector paths as reference if available
        var imageBytes = doc.RasterizeColorToPng();
        if (imageBytes.Length > 0)
        {
            references.Add(new Dictionary<string, object>
            {
                ["data"] = Convert.ToBase64String(imageBytes)
            });
        }

        var workflow = "concept";
        var genArgs = new Dictionary<string, object> { ["prompt"] = prompt, ["workflow"] = workflow };
        if (!string.IsNullOrEmpty(negPrompt))
            genArgs["negative"] = negPrompt;
        if (!string.IsNullOrEmpty(config?.ModelName))
            genArgs["model"] = config!.ModelName;
        if (!string.IsNullOrEmpty(config?.StyleKey))
            genArgs["style"] = config!.StyleKey;
        if (!string.IsNullOrEmpty(gen.Seed))
            genArgs["seed"] = gen.Seed;
        if (references.Count > 0)
            genArgs["references"] = references;

        var steps = new List<PipelineStep>
        {
            new() { Type = "generate", Output = "sprite", Args = genArgs },
        };

        if (config?.RemoveBackground == true)
            steps.Add(new() { Type = "rmbg", Output = "clean", Args = new Dictionary<string, object> { ["image"] = "sprite" } });

        if (config?.OutlineColor.A > 0)
        {
            var lastOutput = steps[^1].Output!;
            Span<char> hex = stackalloc char[6];
            Strings.ColorHex(config.OutlineColor, hex);
            steps.Add(new()
            {
                Type = "outline",
                Output = "outlined",
                Args = new Dictionary<string, object>
                {
                    ["image"] = lastOutput,
                    ["thickness"] = config.OutlineThickness,
                    ["color"] = $"#{hex}"
                }
            });
        }

        return new PipelineRequest
        {
            Server = server,
            Steps = steps,
        };
    }

    private static byte[] RasterizeColorToPng(this GeneratedSpriteDocument doc)
    {
        if (doc.Root.Children.Count == 0)
            return [];

        // Rasterize any vector paths that may exist as references
        var w = doc.RasterBounds.Width;
        var h = doc.RasterBounds.Height;
        if (w <= 0 || h <= 0) return [];

        var dpi = doc.PixelsPerUnit;
        const int rasterizeSize = 1024;
        var scale = (float)rasterizeSize / MathF.Max(w, h);
        var scaledDpi = (int)MathF.Round(dpi * scale);
        var outW = (int)MathF.Round(w * scale);
        var outH = (int)MathF.Round(h * scale);

        using var pixels = new PixelData<Color32>(outW, outH);
        var targetRect = new RectInt(0, 0, outW, outH);
        var sourceOffset = new Vector2Int(
            (int)MathF.Round(-doc.RasterBounds.X * scale),
            (int)MathF.Round(-doc.RasterBounds.Y * scale));

        VectorSpriteDocument.RasterizeLayer(doc.Root, pixels, targetRect, sourceOffset, scaledDpi);

        using var image = SixLabors.ImageSharp.Image.LoadPixelData<Rgba32>(pixels.AsReadonlySpan(), outW, outH);
        using var ms = new MemoryStream();
        image.SaveAsPng(ms);
        return ms.ToArray();
    }

    public static void ApplyGenerationResult(this GeneratedSpriteDocument doc, GenerationStatus status, bool createTexture = true)
    {
        var gen = doc.Generation;
        var cs = doc.ConstrainedSize ?? new Vector2Int(256, 256);

        if (status.Result == null)
        {
            Log.Error($"Generation completed but no result for '{doc.Name}'");
            return;
        }

        try
        {
            var imageResultBytes = Convert.FromBase64String(status.Result.Image);

            using var ms = new MemoryStream(imageResultBytes);
            using var srcImage = SixLabors.ImageSharp.Image.Load<Rgba32>(ms);

            if (srcImage.Width != cs.X || srcImage.Height != cs.Y)
                srcImage.Mutate(x => x.Resize(cs.X, cs.Y));

            using var outMs = new MemoryStream();
            srcImage.SaveAsPng(outMs);
            gen.Job.ImageData = outMs.ToArray();

            if (createTexture)
            {
                gen.Job.Dispose();
                gen.Job.Texture = SpriteDocument.CreateTextureFromImage(srcImage, $"{doc.Name}_gen");
            }

            try
            {
                var tmpDir = System.IO.Path.Combine(Project.Path, "tmp");
                Directory.CreateDirectory(tmpDir);
                File.WriteAllBytes(System.IO.Path.Combine(tmpDir, $"{doc.Name}_gen.png"), gen.Job.ImageData);
            }
            catch { }

            if (!string.IsNullOrEmpty(status.Result.Seed) && string.IsNullOrEmpty(gen.Seed))
                gen.Seed = status.Result.Seed;

            if (doc.ImageFilePath == null)
            {
                var dir = System.IO.Path.GetDirectoryName(doc.Path) ?? "";
                var stem = System.IO.Path.GetFileNameWithoutExtension(doc.Path);
                doc.ImageFilePath = System.IO.Path.Combine(dir, stem + ".png");
            }

            Log.Info($"Generation complete for '{doc.Name}' ({status.Result.Width}x{status.Result.Height}, seed={status.Result.Seed})");
            doc.IncrementVersion();
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to process generated image for '{doc.Name}': {ex.Message}");
        }
    }

    public static void GenerateAsync(this GeneratedSpriteDocument doc)
    {
        var gen = doc.Generation;

        if (string.IsNullOrEmpty(gen.Prompt))
        {
            Log.Error($"No prompt set for '{doc.Name}'");
            return;
        }

        if (string.IsNullOrEmpty(gen.Config.Value?.ModelName))
        {
            Log.Error($"Invalid style for '{doc.Name}': no model specified");
            return;
        }

        if (gen.IsGenerating)
            return;

        var request = doc.BuildGenerationRequest();

        Log.Info($"Starting generation for '{doc.Name}' on {request.Server}...");

        var job = gen.Job;
        job.IsGenerating = true;
        job.GenerationError = null;

        var cts = new System.Threading.CancellationTokenSource();
        job.CancellationSource = cts;

        GenerationClient.Generate(request, status =>
        {
            if (job.CancellationSource == null)
                return;

            switch (status.State)
            {
                case GenerationState.Queued:
                    if (job.GenerationState != GenerationState.Queued || job.QueuePosition != status.QueuePosition)
                        Log.Info($"Generation queued for '{doc.Name}' (position {status.QueuePosition})");
                    job.GenerationState = GenerationState.Queued;
                    job.QueuePosition = status.QueuePosition;
                    job.GenerationProgress = 0f;
                    break;

                case GenerationState.Running:
                    job.GenerationState = GenerationState.Running;
                    job.GenerationProgress = status.Progress;
                    break;

                case GenerationState.Completed:
                    job.IsGenerating = false;
                    job.CancellationSource = null;
                    job.GenerationState = GenerationState.Completed;
                    job.GenerationProgress = 1f;
                    doc.ApplyGenerationResult(status);
                    doc.Save();
                    doc.SaveMetadata();
                    Project.QueueExport(doc, force: true);
                    AtlasManager.UpdateSource(doc);
                    break;

                case GenerationState.Failed:
                    job.IsGenerating = false;
                    job.CancellationSource = null;
                    job.GenerationState = GenerationState.Failed;
                    job.GenerationError = status.Error;
                    Log.Error($"Generation failed for '{doc.Name}': {status.Error}");
                    break;
            }
        }, cts.Token);
    }
}
