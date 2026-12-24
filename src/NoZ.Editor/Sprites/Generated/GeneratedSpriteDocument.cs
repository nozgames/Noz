//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;
using CrypticWizard.RandomWordGenerator;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace NoZ.Editor;

public class SpriteGeneration : IDisposable
{
    private static readonly WordGenerator _wordGenerator = new();

    public string Prompt = "";
    public string NegativePrompt = "";
    public string Seed = "";
    public DocumentRef<GenerationConfig> Config;
    public GenerationJob Job { get; private set; } = new();

    public bool IsGenerating => Job.IsGenerating;
    public bool HasImageData => Job.HasImageData;

    public void RestoreJob(GenerationJob job) => Job = job;

    public void Dispose() => Job.Dispose();

    public static string GenerateRandomSeed()
    {
        var adj = _wordGenerator.GetWord(WordGenerator.PartOfSpeech.adj);
        var noun = _wordGenerator.GetWord(WordGenerator.PartOfSpeech.noun);
        return $"{adj}-{noun}";
    }
}

public partial class GeneratedSpriteDocument : SpriteDocument
{
    public SpriteGeneration Generation { get; set; } = new();
    public string? ImageFilePath { get; set; }

    private GenerationJob? _pendingGenerationJob;

    public override Color32 GetPixelAt(Vector2 worldPos)
    {
        var texture = Generation.Job.Texture;
        if (texture == null)
            return default;

        Matrix3x2.Invert(Transform, out var invTransform);
        var local = Vector2.Transform(worldPos, invTransform);

        var nx = (local.X - Bounds.X) / Bounds.Width;
        var ny = (local.Y - Bounds.Y) / Bounds.Height;
        return texture.GetPixel((int)(nx * texture.Width), (int)(ny * texture.Height));
    }

    public static Document? CreateNew(Vector2? position = null)
    {
        return Project.New(AssetType.Sprite, Extension, null, WriteNewFile, position);
    }

    protected override void UpdateContentBounds()
    {
        var cs = ConstrainedSize ?? new Vector2Int(256, 256);
        RasterBounds = new RectInt(-cs.X / 2, -cs.Y / 2, cs.X, cs.Y);
        Bounds = RasterBounds.ToRect().Scale(1.0f / PixelsPerUnit);
    }

    public override void Reload()
    {
        if (Generation.IsGenerating)
        {
            _pendingGenerationJob = Generation.Job;
            Generation = new SpriteGeneration();
        }
        else
        {
            Generation.Dispose();
            Generation = new SpriteGeneration();
        }

        base.Reload();

        if (_pendingGenerationJob != null)
        {
            Generation.Job.Dispose();
            Generation.RestoreJob(_pendingGenerationJob);
            _pendingGenerationJob = null;
        }
        else
        {
            LoadGeneratedTexture();
        }

        Generation.Config.Resolve();
    }

    public override void PostLoad()
    {
        base.PostLoad();
        LoadGeneratedTexture();
        Generation.Config.Resolve();
    }

    protected override void CloneContent(SpriteDocument source)
    {
        if (source is not GeneratedSpriteDocument src) return;

        Generation = new SpriteGeneration
        {
            Prompt = src.Generation.Prompt,
            NegativePrompt = src.Generation.NegativePrompt,
            Seed = src.Generation.Seed,
            Config = src.Generation.Config,
        };
        ConstrainedSize = src.ConstrainedSize;
        if (src.Generation.Job.HasImageData)
            Generation.Job.ImageData = (byte[])src.Generation.Job.ImageData!.Clone();
    }

    protected override void LoadContentMetadata(PropertySet meta)
    {
        if (string.IsNullOrEmpty(Generation.Config.Name))
        {
            var style = meta.GetString("sprite", "style", "");
            if (!string.IsNullOrEmpty(style))
                Generation.Config.Name = style;
        }
    }

    protected override void SaveContentMetadata(PropertySet meta)
    {
        meta.RemoveKey("sprite", "prompt_hash");
        meta.RemoveKey("sprite", "style");
    }

    internal void LoadGeneratedTexture()
    {
        var gen = Generation;
        gen.Job.Dispose();

        if (!gen.Job.HasImageData) return;

        try
        {
            using var ms = new MemoryStream(gen.Job.ImageData!);
            using var srcImage = SixLabors.ImageSharp.Image.Load<Rgba32>(ms);

            var cs = ConstrainedSize ?? new Vector2Int(256, 256);
            if (srcImage.Width != cs.X || srcImage.Height != cs.Y)
                srcImage.Mutate(x => x.Resize(cs.X, cs.Y));

            gen.Job.Texture = CreateTextureFromImage(srcImage, $"{Name}_gen");
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to create generated texture for '{Name}': {ex.Message}");
        }
    }

    public override void Dispose()
    {
        _pendingGenerationJob?.Dispose();
        _pendingGenerationJob = null;
        Generation.Dispose();
        base.Dispose();
    }
}
