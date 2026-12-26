//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;

namespace NoZ;

public struct AssetHandle<T> where T : Asset
{
    public int Index;
    public static implicit operator T(AssetHandle<T> handle) => Asset.Get<T>(handle.Index);
    public static implicit operator AssetHandle<T>(T asset) => new() { 
        Index = asset.Index
        };
    public readonly bool HasValue() => Index > 0;
}

public class Asset : IDisposable {
    internal AssetDef Def { get; }
    protected internal nuint Native { get; protected set; }
    public string Name { get; private set; }
    public StringId Id { get; private set; }
    // The asset's place for an AssetHandle, given the first time one is made and kept for good
    // (main thread). Nothing else is held here: an asset nobody keeps (a level's own meshes, an
    // editor preview's) is freed.
    public int Index
    {
        get
        {
            if (_index != 0) return _index;
            _index = _handled.Count;
            _handled.Add(this);
            return _index;
        }
    }
    private int _index;
    private static readonly ConcurrentDictionary<AssetType, AssetDef> Defs = new();      // tools read assets on many threads, and the first of a kind registers it
    private static readonly Dictionary<(AssetType, string), Asset> _registry = new();
    private static readonly List<Asset> _handled = new(128) { null! };
    /// <summary>Changes after a compiled asset is reloaded or becomes available.</summary>
    public static long ReloadRevision { get; private set; }

    protected internal Asset(AssetType type, string name)
    {
        Id = StringId.Get(name);
        Name = name;
        Def = GetDef(type) ?? throw new InvalidOperationException($"No AssetDef registered for type {type}");
    }

    protected internal Asset(AssetType type) : this(type, string.Empty) { }

    protected virtual void Load(BinaryReader reader) { }

    public void Load(string name)
    {
        Name = name;
        Id = StringId.Get(name);
        var type = Def.Type;

        var stream = LoadAssetStream(name, type);
        if (stream == null)
        {
            // A build that leaves the asset out (LeaveOut) means it: the asset stays empty.
            if (!IsLeftOut(type, name))
                Log.Error($"Asset not found: {type}/{name}");
            return;
        }

        using (stream)
        {
            if (!ValidateAssetHeader(stream, type))
            {
                Log.Error($"Invalid asset header: {type}/{name}");
                return;
            }
            using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
            try { Load(reader); }
            catch (Exception e) when (IsDamage(e))
            {
                Log.Error($"Damaged asset: {type}/{name}: {e.Message}");
                return;
            }
        }

        _registry[(type, name)] = this;
    }

    public void LoadFromStream(Stream stream, string name)
    {
        Name = name;
        Id = StringId.Get(name);
        var type = Def.Type;

        if (!ValidateAssetHeader(stream, type))
        {
            Log.Error($"Invalid asset header: {type}/{name}");
            return;
        }
        using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        Load(reader);

        _registry[(type, name)] = this;
    }

    public static Asset? Load(AssetType type, string name, bool useRegistry=true, string? libraryPath = null)
    {
        if (useRegistry && _registry.TryGetValue((type, name), out var cached))
            return cached;

        var def = GetDef(type);
        if (def == null)
        {
            Log.Error($"No asset def registered for type {type}");
            return null;
        }

        var loadStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        var stream = LoadAssetStream(name, type, libraryPath);
        if (stream == null)
        {
            if (IsLeftOut(type, name))
                Log.Warning($"Asset {type}/{name} is not in this build");
            else
                Log.Error($"Asset not found: {type}/{name}");
            return null;
        }

        Asset? asset;
        using (stream)
        {
            if (!ValidateAssetHeader(stream, type))
            {
                Log.Error($"Invalid asset header: {type}/{name}");
                return null;
            }
            try { asset = def.Load(stream, name); }
            catch (Exception e) when (IsDamage(e))
            {
                Log.Error($"Damaged asset: {type}/{name}: {e.Message}");
                return null;
            }
        }

        if (useRegistry && asset != null)
            _registry[(type, name)] = asset;

        FrameProfiler.Note(FrameCounter.AssetLoad, name, FrameProfiler.Ms(System.Diagnostics.Stopwatch.GetTimestamp() - loadStarted));
        return asset;
    }

    // Assets this build leaves out on purpose (a shipping payload without development levels),
    // as library paths "<type>/<name>" ("level/camp"). Loading one is not an error: the
    // instance Load leaves the asset empty without a word, the static Load warns and returns null.
    private static readonly HashSet<string> _leftOut = new(StringComparer.Ordinal);

    public static void LeaveOut(string libraryPath) => _leftOut.Add(libraryPath);

    public static bool IsLeftOut(AssetType type, string name)
    {
        if (_leftOut.Count == 0) return false;
        var typeName = GetDef(type)?.Name.ToLowerInvariant() ?? type.ToString().ToLowerInvariant();
        return _leftOut.Contains($"{typeName}/{name}");
    }

    public static T? Get<T>(AssetType type, string name) where T : Asset
    {
        if (string.IsNullOrEmpty(name))
            return null;
        
        _registry.TryGetValue((type, name), out var asset);
        return asset as T;
    }

    public static T? Get<T>(AssetType type, nuint handle) where T : Asset
    {
        foreach (var asset in _registry.Values)
            if (asset.Def.Type == type && asset.Native == handle)
                return asset as T;

        return null;
    }

    public static IEnumerable<Asset> GetAllOfType(AssetType type)
    {
        foreach (var asset in _registry.Values)
            if (asset.Def.Type == type)
                yield return asset;
    }

    private static Stream? LoadAssetStream(string assetName, AssetType assetType, string? libraryPath = null)
    {
        var stream = Application.Platform?.OpenAssetStream(assetType, assetName, "", libraryPath);
        if (stream != null)
            return stream;

        var typeName = GetDef(assetType)?.Name.ToLowerInvariant() ?? assetType.ToString().ToLowerInvariant();
        return LoadEmbeddedResource($"assets.library.{typeName}.{assetName}");
    }

    private static Stream? LoadEmbeddedResource(string resourceSuffix)
    {
        var assembly = Application.ResourceAssembly;
        if (assembly == null)
            return null;

        try
        {
            resourceSuffix = resourceSuffix.Replace('/', '.').Replace('\\', '.');
            var names = assembly.GetManifestResourceNames();
            foreach (var name in names)
            {
                if (name.EndsWith(resourceSuffix, StringComparison.OrdinalIgnoreCase))
                {
                    var stream = assembly.GetManifestResourceStream(name);
                    if (stream != null)
                        return stream;
                }
            }
        }
        catch
        {
        }

        return null;
    }

    private protected static bool ValidateAssetHeader(Stream stream, AssetType expectedType)
    {
        Span<byte> header = stackalloc byte[12];
        if (stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) < header.Length) return false;
        if (BinaryPrimitives.ReadUInt32LittleEndian(header) != Constants.AssetSignature) return false;
        if (new AssetType(BinaryPrimitives.ReadUInt32LittleEndian(header[4..])) != expectedType) return false;

        // An older one a type's own Load still reads, or not; a newer one nobody here knows. (Then the flags.)
        var version = BinaryPrimitives.ReadUInt16LittleEndian(header[8..]);
        return GetDef(expectedType) is not { Version: > 0 } def || version <= def.Version;
    }

    // Half a file, or numbers in it that can't be: refused as a wrong header is.
    private static bool IsDamage(Exception e) => e is InvalidDataException or EndOfStreamException;

    public static ushort ReadAssetVersion(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var reader = new BinaryReader(stream);
            if (stream.Length < 12) return 0;
            reader.ReadUInt32(); // signature
            reader.ReadUInt32(); // type FourCC
            return reader.ReadUInt16();
        }
        catch
        {
            return 0;
        }
    }

    public static void RegisterDef(AssetDef def)
    {
        Debug.Assert(!Defs.ContainsKey(def.Type));
        Defs[def.Type] = def;
    }

    // The same for a kind that whoever needs it first registers, on any thread: the one there stays.
    public static void RegisterOnce(AssetDef def)
    {
        if (Defs.GetOrAdd(def.Type, def) is var known && known.RuntimeType != def.RuntimeType)
            throw new InvalidOperationException($"Asset type {def.Type} is already registered by {known.RuntimeType.FullName}.");
    }

    public static AssetDef? GetDef(AssetType type)
        => Defs.TryGetValue(type, out var def) ? def : null;

    public static IEnumerable<AssetDef> GetAllDefs() => Defs.Values;

    protected void Register() => _registry[(Def.Type, Name)] = this;
    protected void Unregister() => _registry.Remove((Def.Type, Name));

    // The engine shuts down, and what the assets have on the graphics card goes with it: started again in the same
    // program, it has to load them anew and not find the old ones.
    internal static void ForgetAll() => _registry.Clear();

    public virtual void PostLoad()
    {
    }

    public static void PostLoadAll()
    {
        foreach (var asset in _registry.Values)
            asset.PostLoad();
    }

    public static Asset? LoadFromStream(AssetType type, Stream stream, string name, bool useRegistry = true)
    {
        var def = GetDef(type);
        if (def == null)
        {
            Log.Error($"No asset def registered for type {type}");
            return null;
        }

        if (!ValidateAssetHeader(stream, type))
        {
            Log.Error($"Invalid asset header: {type}/{name}");
            return null;
        }

        Asset? asset;
        try { asset = def.Load(stream, name); }
        catch (Exception e) when (IsDamage(e))
        {
            Log.Error($"Damaged asset: {type}/{name}: {e.Message}");
            return null;
        }

        if (useRegistry && asset != null)
            _registry[(type, name)] = asset;

        FrameProfiler.Note(FrameCounter.AssetLoad, name);
        return asset;
    }

    public virtual void Reload() => Reload(dispose: true);

    protected void Reload(bool dispose)
    {
        if (string.IsNullOrEmpty(Name)) return;
        // Finish reading before releasing the previous asset or touching GPU state.
        // Sharing violations and invalid headers leave the working asset intact.
        using var source = LoadAssetStream(Name, Def.Type)
            ?? throw new FileNotFoundException($"Asset not found: {Def.Type}/{Name}");
        using var snapshot = new MemoryStream();
        source.CopyTo(snapshot);
        snapshot.Position = 0;
        if (!ValidateAssetHeader(snapshot, Def.Type))
            throw new InvalidDataException($"Invalid asset header: {Def.Type}/{Name}");
        using var reader = new BinaryReader(snapshot);
        if (dispose) Dispose();
        Load(reader);
        Register();
    }

    public static void ReloadByName(AssetType type, string name)
    {
        if (_registry.TryGetValue((type, name), out var asset))
            asset.Reload();
        ReloadRevision++;
    }

    public virtual void Dispose()
    {
    }

    public static T Get<T>(int index) where T : Asset => (T)_handled[index];
    // The assets kept for good, for their handles.
    public static int HandledCount => _handled.Count - 1;
}

public static class AssetExtensions
{
    // A number of things that follow, each at least so many bytes long.
    internal static int CheckCount(this BinaryReader reader, int count, int bytesEach)
    {
        var stream = reader.BaseStream;
        if (count < 0 || stream.CanSeek && (long)count * bytesEach > stream.Length - stream.Position)
            throw new InvalidDataException($"Damaged asset: {count} things said, more than the file holds.");
        return count;
    }

    // As many bytes as the file says; fewer left, or a number that can't be, is a damaged file.
    internal static byte[] ReadExactly(this BinaryReader reader, long count)
    {
        var stream = reader.BaseStream;
        if (count < 0 || count > Array.MaxLength || stream.CanSeek && count > stream.Length - stream.Position)
            throw new InvalidDataException($"Damaged asset: {count} bytes said, {(stream.CanSeek ? stream.Length - stream.Position : 0)} there.");
        var bytes = reader.ReadBytes((int)count);
        return bytes.Length == count ? bytes : throw new InvalidDataException($"Damaged asset: {count} bytes said, {bytes.Length} there.");
    }

    public static void WriteAssetHeader(this BinaryWriter writer, AssetType type, ushort version, ushort flags=0)
    {
        writer.Write(Constants.AssetSignature);
        writer.Write(type.Value);
        writer.Write(version);
        writer.Write(flags);
    }
}
