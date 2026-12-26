//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Raw bytes as an asset: a .bin source, or any text data file whose extension the project lists
//  under [bin_extensions] in editor.cfg (the editor exports it as a Bin, byte for byte), so a
//  game's own data files (KDL tables and the like) go through the import and ship embedded like
//  every other asset. Reloads in place when the asset watcher sees it change (Data is a new array).
//

namespace NoZ;

public class Bin : Asset
{
    internal const ushort Version = 1;

    public byte[] Data { get; private set; } = [];

    public Bin() : base(AssetType.Bin) { }

    private Bin(string name) : base(AssetType.Bin, name) { }

    protected override void Load(BinaryReader reader)
    {
        var size = reader.ReadInt32();
        Data = reader.ReadExactly(size);
    }

    private static Asset Load(Stream stream, string name)
    {
        var bin = new Bin(name);
        using var reader = new BinaryReader(stream);
        bin.Load(reader);
        return bin;
    }

    // Tools and tests without an Application register it themselves (Asset.LoadFromStream);
    // a second call does nothing.
    public static void RegisterDef()
    {
        if (GetDef(AssetType.Bin) != null) return;
        RegisterDef(new AssetDef(AssetType.Bin, "Bin", typeof(Bin), Load, Version));
    }
}
