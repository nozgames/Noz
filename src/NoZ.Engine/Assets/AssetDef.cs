//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ;

public delegate Asset? LoadAssetDelegate(Stream stream, string name);

// version: what the editor writes now; an exported file of another version is exported again.
// oldestCurrentVersion (0: version): the oldest version that is still current, for a type that
// writes an older version when a newer section is empty (a level without a shot mesh).
public class AssetDef(AssetType type, string name, Type runtimeType, LoadAssetDelegate load, ushort version = 0, ushort oldestCurrentVersion = 0)
{
    public AssetType Type { get; } = type;
    public string Name { get; } = name;
    public Type RuntimeType { get; } = runtimeType;
    public ushort Version { get; } = version;
    public ushort OldestCurrentVersion { get; } = oldestCurrentVersion == 0 ? version : oldestCurrentVersion;
    public bool IsCurrentVersion(ushort fileVersion) => Version == 0 || (fileVersion >= OldestCurrentVersion && fileVersion <= Version);
    internal LoadAssetDelegate Load { get; } = load;
}

