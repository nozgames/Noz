//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Whether a file is still the one something was made from. By what is in it: two writes within one step of the clock
//  (up to 16 ms) have the same time, and who writes a file and asks at once would be told of the one before.
//

using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace MeshConvert;

public static class FileMark
{
    private const string None = "-";                    // of a file that isn't there
    private static readonly TimeSpan Settled = TimeSpan.FromSeconds(3);     // more than a step of any disk's clock

    private static readonly ConcurrentDictionary<string, (DateTime Time, long Length, string Mark)> _known = new(StringComparer.OrdinalIgnoreCase);

    // Read once, and again when its time or size is another one. A time that is hardly past says nothing yet: until it is, at each call.
    public static string Of(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists) return None;
        var (time, length) = (file.LastWriteTimeUtc, file.Length);
        if (_known.TryGetValue(file.FullName, out var known) && known.Time == time && known.Length == length) return known.Mark;
        var settled = DateTime.UtcNow - time > Settled;
        string mark;
        try { mark = Read(path); }
        // Somebody has it open for himself: whoever wants what is in it is told so then.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return FormattableString.Invariant($"{time.Ticks:x}.{length:x}"); }
        if (settled) _known[file.FullName] = (time, length, mark); else _known.TryRemove(file.FullName, out _);
        return mark;
    }

    // Read at each call, also when somebody gave it an old time back: for a small file.
    public static string Now(string path) => File.Exists(path) ? Read(path) : None;

    private static string Read(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(stream))[..32];
    }
}
