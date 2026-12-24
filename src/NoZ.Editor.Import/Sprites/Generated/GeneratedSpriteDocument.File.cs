//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ.Editor;

public partial class GeneratedSpriteDocument
{
    protected override string? FileType => SpriteFile.GeneratedType;

    protected override void LoadContent(SpriteFile file)
    {
        if (file.Generate is not { } generate)
            return;

        var gen = Generation;
        gen.Prompt = generate.Prompt;
        gen.NegativePrompt = generate.NegativePrompt;
        gen.Seed = generate.Seed;
        if (generate.Style != null)
            gen.Config.Name = generate.Style;

        if (!gen.Job.HasImageData && ImageFilePath != null && File.Exists(ImageFilePath))
            gen.Job.ImageData = File.ReadAllBytes(ImageFilePath);
    }

    protected override void SaveContent(SpriteFile file)
    {
        var gen = Generation;
        file.Generate = new SpriteFileGenerate
        {
            Prompt = gen.Prompt,
            NegativePrompt = gen.NegativePrompt,
            Seed = gen.Seed,
            Style = gen.Config.Name,
        };
        if (gen.Job.HasImageData && ImageFilePath != null)
            File.WriteAllBytes(ImageFilePath, gen.Job.ImageData!);
    }

    public static void WriteNewFile(StreamWriter writer)
    {
        var file = new SpriteFile
        {
            Type = SpriteFile.GeneratedType,
            Generate = new SpriteFileGenerate { Seed = SpriteGeneration.GenerateRandomSeed() },
        };
        writer.Write(file.Write());
    }
}
