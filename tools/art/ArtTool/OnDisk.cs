//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What was worked out, for the next program that is started: what Kept.cs keeps by a key of all it depends on, as numbers in files of
//  one folder for the whole PC, for the next one mostly works in a new worktree. In it a folder for each build of the tool, as another may
//  work it out otherwise; the same source makes the same build wherever it lies (PathMap in the engine's Directory.Build.props). No name
//  and no path is in it, only their sums. Several programs read and write at once: a file is written beside itself and put in its place
//  whole, and one that is damaged is none: nothing here is ever needed. No more than Most; what was not read for the longest goes first.
//

using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace NoZ.Art;

public static class OnDisk
{
    public const long Most = 2L << 30;                  // bytes, of all builds together
    private const int Mark = 0x315A4E4B, Check = 16;    // what a file begins with, and the bytes of its sum that it ends with

    // Beside noz/art, not in it: there Away.Sweep takes for a program's copy whatever it finds.
    public static string Usual => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "noz", "art-known");

    // Set by the program that stays, null: nothing is read or written.
    public static string? Folder { get; set; }

    private static long _written = Most;                // since it was last looked at how much there is: at once for the first

    // All that says how something is worked out: this and every one of ours it is made with.
    private static readonly Lazy<string> Build = new(() =>
    {
        var (key, seen, todo) = (new KeyOf(), new SortedDictionary<string, Guid>(StringComparer.Ordinal), new Stack<System.Reflection.Assembly>([typeof(OnDisk).Assembly]));
        while (todo.TryPop(out var its))
            if (seen.TryAdd(its.GetName().Name!, its.ManifestModule.ModuleVersionId))
                foreach (var other in its.GetReferencedAssemblies())
                    if (other.Name is { } name && !name.StartsWith("System", StringComparison.Ordinal) && !name.StartsWith("Microsoft", StringComparison.Ordinal) && name is not ("netstandard" or "mscorlib"))
                        try { todo.Push(System.Reflection.Assembly.Load(other)); }
                        catch (Exception e) when (e is IOException or BadImageFormatException) { seen.TryAdd(name, default); }
        foreach (var (name, id) in seen) key.Add(name).Add(id.ToString());
        return key.Add(Environment.Version.ToString()).Done.ToString("x32");
    });

    private static string FileOf(string kind, UInt128 key) => Path.Combine(Folder!, Build.Value, $"{kind}-{key:x32}.bin");

    // Numbers by their keys, as they were written; none: there is no such file, or it is no good.
    public static KeyValuePair<UInt128, int[]>[] Read(string kind, UInt128 key)
    {
        if (Folder == null) return [];
        try
        {
            var file = FileOf(kind, key);
            if (!File.Exists(file)) return [];
            byte[] all;
            using (var from = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { all = new byte[from.Length]; from.ReadExactly(all); }
            if (all.Length < 8 + Check || !SHA256.HashData(all.AsSpan(..^Check)).AsSpan(..Check).SequenceEqual(all.AsSpan(^Check..))) return [];
            var ints = MemoryMarshal.Cast<byte, int>(all.AsSpan(..^Check));
            if (ints[0] != Mark) return [];
            var (found, at) = (new KeyValuePair<UInt128, int[]>[ints[1]], 2);
            for (var i = 0; i < found.Length; i++)
            {
                found[i] = new(MemoryMarshal.Read<UInt128>(MemoryMarshal.AsBytes(ints.Slice(at, 4))), ints.Slice(at + 5, ints[at + 4]).ToArray());
                at += 5 + ints[at + 4];
            }
            // Which was read last says which goes first. Another program may be putting a newer one there.
            try { File.SetLastWriteTimeUtc(file, DateTime.UtcNow); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return found;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    public static void Write(string kind, UInt128 key, IReadOnlyCollection<KeyValuePair<UInt128, int[]>> all)
    {
        if (Folder == null) return;
        var (bytes, at) = (new byte[(2 + all.Sum(a => 5 + a.Value.Length)) * sizeof(int) + Check], 2);
        var ints = MemoryMarshal.Cast<byte, int>(bytes.AsSpan(..^Check));
        (ints[0], ints[1]) = (Mark, all.Count);
        foreach (var (its, numbers) in all)
        {
            MemoryMarshal.Write(MemoryMarshal.AsBytes(ints.Slice(at, 4)), its);
            ints[at + 4] = numbers.Length;
            numbers.CopyTo(ints[(at + 5)..]);
            at += 5 + numbers.Length;
        }
        SHA256.HashData(bytes.AsSpan(..^Check)).AsSpan(..Check).CopyTo(bytes.AsSpan(^Check..));
        var file = FileOf(kind, key);
        var beside = $"{file}.{Guid.NewGuid():n}.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(beside, bytes);
            File.Move(beside, file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Another program reads or writes it: what is there is as good.
            try { File.Delete(beside); } catch (Exception again) when (again is IOException or UnauthorizedAccessException) { }
            return;
        }
        if (Interlocked.Add(ref _written, bytes.Length) < Most / 16) return;
        Interlocked.Exchange(ref _written, 0);
        Tidy(Folder, Most);
    }

    // The oldest go, until there is no more than this.
    public static void Tidy(string folder, long most)
    {
        try
        {
            var files = new DirectoryInfo(folder).GetFiles("*", SearchOption.AllDirectories);
            var held = files.Sum(f => f.Length);
            foreach (var file in files.OrderBy(f => f.LastWriteTimeUtc))
            {
                // What another program was writing when it ended.
                var left = file.Extension == ".tmp" && DateTime.UtcNow - file.LastWriteTimeUtc > TimeSpan.FromHours(1);
                if (held <= most && !left) continue;
                try { file.Delete(); held -= file.Length; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            foreach (var build in new DirectoryInfo(folder).GetDirectories()) if (!build.EnumerateFileSystemInfos().Any() && build.Name != Build.Value) build.Delete();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    // One file's, for what is asked for one by one.
    public sealed class Book
    {
        private readonly string _kind;
        private readonly UInt128 _key;
        private readonly ConcurrentDictionary<UInt128, int[]> _all;
        private readonly ConcurrentDictionary<UInt128, bool> _asked = new();
        private int _fresh;

        private Book(string kind, UInt128 key) => (_kind, _key, _all) = (kind, key, new(Read(kind, key)));

        public static Book? Of(string kind, UInt128 key) => Folder == null ? null : Kept.Get($"{kind} on disk", key, () => new Book(kind, key), _ => 1 << 20);

        public int[] Get(UInt128 key, Func<int[]> make)
        {
            _asked[key] = true;
            if (_all.TryGetValue(key, out var its)) return its;
            Interlocked.Increment(ref _fresh);
            return _all[key] = make();
        }

        // When there is something in it that a few more edits would not change again.
        public void Save()
        {
            var fresh = Volatile.Read(ref _fresh);
            if (fresh * 20 <= _asked.Count || Interlocked.CompareExchange(ref _fresh, 0, fresh) != fresh) return;
            if (_all.Count > Math.Max(_asked.Count * 4, 4000)) foreach (var key in _all.Keys) if (!_asked.ContainsKey(key)) _all.TryRemove(key, out _);
            Write(_kind, _key, _all.ToArray());         // its own, which holds up who puts something in: a list made of it does not
        }
    }
}
