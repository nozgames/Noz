//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What was worked out and is asked for again, kept by all it depends on: the key says every one of them, so a thing that changed is
//  another key and never an old answer, whatever mesh, call or edit asks. Two that ask at once: one makes it, the other waits for it.
//  What was not asked for the longest goes when there is more than Most.
//

using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace NoZ.Art;

public static class Kept
{
    public const long Most = 768L << 20;                // bytes, about: what each says of itself

    private sealed class Entry(Func<(object, long)> make)
    {
        public readonly Lazy<(object Value, long Bytes)> Its = new(make);
        public long Asked;
        public bool Counted;
    }

    private static readonly Dictionary<(string Kind, UInt128 Key), Entry> All = [];
    private static long _bytes, _clock;

    public static long Bytes { get { lock (All) return _bytes; } }

    // make: nothing but what the key says may go into it. A thing that can't be made is made anew for the next who asks.
    public static T Get<T>(string kind, UInt128 key, Func<T> make, Func<T, long> bytes) where T : class
    {
        Entry its;
        lock (All)
        {
            if (!All.TryGetValue((kind, key), out its!)) All[(kind, key)] = its = new(() => make() is var made ? (made, bytes(made)) : default);
            its.Asked = ++_clock;
        }
        (object Value, long Bytes) got;
        try { got = its.Its.Value; }
        catch
        {
            lock (All) if (All.GetValueOrDefault((kind, key)) == its) All.Remove((kind, key));
            throw;
        }
        lock (All)
        {
            if (its.Counted || All.GetValueOrDefault((kind, key)) != its) return (T)got.Value;
            its.Counted = true;
            _bytes += got.Bytes + 200;
            if (_bytes > Most) Sweep(Most / 4 * 3);     // so far down that not every one that comes sweeps
        }
        return (T)got.Value;
    }

    private static void Sweep(long most)
    {
        foreach (var (key, its) in All.Where(a => a.Value.Counted).OrderBy(a => a.Value.Asked).ToArray())
        {
            if (_bytes <= most) return;
            All.Remove(key);
            _bytes -= its.Its.Value.Bytes + 200;
        }
    }

    public static void Shrink(long most) { lock (All) Sweep(most); }

    // As in a program that has seen nothing.
    public static void Clear() { lock (All) { All.Clear(); _bytes = 0; } }
}

// Of one mesh as it is, a Model: gone with it. For an answer that all of the mesh goes into.
public static class KeptOf
{
    private static readonly ConditionalWeakTable<Model, ConcurrentDictionary<string, Lazy<object>>> All = [];

    // make: once, whoever asks; one that fails is asked again.
    public static T Get<T>(Model model, string key, Func<T> make) where T : class
    {
        var its = All.GetOrCreateValue(model);
        var one = its.GetOrAdd(key, _ => new Lazy<object>(make));
        try { return (T)one.Value; }
        catch { its.TryRemove(new(key, one)); throw; }
    }

    public static string Sights(IEnumerable<NoZ.Editor.Graphics3D.MeshBacks.Sight> sights) =>
        string.Join('|', sights.Select(s => FormattableString.Invariant($"{s.From.X:R} {s.From.Y:R} {s.From.Z:R} {s.Scale:R}")));
}

// What a key is made of, one after the other.
public sealed class KeyOf
{
    private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

    public KeyOf Add(string text) => Add<char>(text.AsSpan());
    public KeyOf Add<T>(T[] all) where T : unmanaged => Add<T>(all.AsSpan());
    public KeyOf Add(int number) => Add<int>([number]);
    public KeyOf Add(float number) => Add<float>([number]);
    public KeyOf Add(UInt128 key) => Add<UInt128>([key]);

    // With how many, so that one's end is no other's beginning.
    public KeyOf Add<T>(ReadOnlySpan<T> all) where T : unmanaged
    {
        _hash.AppendData(MemoryMarshal.AsBytes<int>([all.Length]));
        _hash.AppendData(MemoryMarshal.AsBytes(all));
        return this;
    }

    public UInt128 Done
    {
        get
        {
            using var _ = _hash;
            return BinaryPrimitives.ReadUInt128LittleEndian(_hash.GetHashAndReset());
        }
    }
}
