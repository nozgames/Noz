//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ.Editor;

public class BinDocument : Document
{
    public const string Extension = ".bin";

    // The project's own data extensions exported the same way (EditorConfig.BinExtensions,
    // editor.cfg [bin_extensions]); set before the defs register.
    public static string[] ExtraExtensions = [];

    public static void RegisterDef()
    {
        DocumentDef<BinDocument>.Register(new DocumentDef
        {
            Type = AssetType.Bin,
            Name = "Bin",
            Extensions = [Extension, .. ExtraExtensions],
            Factory = _ => new BinDocument(),
            Icon = () => EditorAssets.Sprites.AssetIconBin
        });
    }

    public override void Export(string outputPath, PropertySet meta)
    {
        var data = File.ReadAllBytes(Path);
        using var writer = new BinaryWriter(File.OpenWrite(outputPath));
        writer.WriteAssetHeader(AssetType.Bin, Bin.Version);
        writer.Write(data.Length);
        writer.Write(data);
    }

    public override void Draw()
    {
        using (Graphics.PushState())
        {
            Graphics.SetShader(EditorAssets.Shaders.Sprite);
            Graphics.SetLayer(EditorLayer.Document);
            Graphics.SetColor(Color.White);
            Graphics.Draw(EditorAssets.Sprites.AssetIconBin);
        }
    }
}
