//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Many files of one revision at once, the clips of a mesh: one git hands out all of them, where one git for each takes
//  longer to start than to read.
//

using System.Diagnostics;
using System.Text;

namespace NoZ.Editor.Graphics3D;

public sealed partial class MeshPast
{
    // As Other for each. What git doesn't have is left out: whoever asks for that one is told by Other.
    public void Others(IEnumerable<string> paths, string like, string hash)
    {
        var root = RootOf(like);
        var tree = Path.Combine(folder, hash[..16]);
        string[] missing = [.. paths.Where(p => Has(p) && !File.Exists(p)).Distinct(StringComparer.OrdinalIgnoreCase)];
        if (missing.Length < 2) return;
        Shown(root, [.. missing.Select(p => $"{hash}:{Path.GetRelativePath(tree, p).Replace('\\', '/')}")], (n, text) => Write(missing[n], text));
    }

    // The files git has of these (`revision:path from the root`), each by its number.
    private static void Shown(string root, string[] names, Action<int, string> take)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true, StandardInputEncoding = new UTF8Encoding(false) };
        start.ArgumentList.Add("cat-file");
        start.ArgumentList.Add("--batch");
        try
        {
            using var process = Process.Start(start)!;
            // By a thread of its own: git answers before it has read all, and would wait for a reader that still writes.
            var asks = new Thread(() =>
            {
                try { process.StandardInput.Write(string.Concat(names.Select(n => n + "\n"))); process.StandardInput.Close(); }
                catch (IOException) { }
            }) { IsBackground = true, Name = "what git is asked for" };
            asks.Start();
            using var said = new BufferedStream(process.StandardOutput.BaseStream, 1 << 16);
            for (var n = 0; n < names.Length; n++)
            {
                // "<hash> blob <bytes>", the bytes, a line's end; or "<name> missing".
                if (Line() is not { } line) break;
                if (line.EndsWith(" missing", StringComparison.Ordinal) || line.Split(' ') is not [_, var kind, var size] || !int.TryParse(size, out var count)) continue;
                var bytes = new byte[count];
                said.ReadExactly(bytes);
                said.ReadByte();
                if (kind != "blob") continue;
                using var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8);
                take(n, reader.ReadToEnd());
            }
            asks.Join();
            process.WaitForExit();

            string? Line()
            {
                var line = new List<byte>();
                for (var b = said.ReadByte(); b != '\n'; b = said.ReadByte())
                {
                    if (b < 0) return null;
                    line.Add((byte)b);
                }
                return Encoding.UTF8.GetString([.. line]);
            }
        }
        catch (System.ComponentModel.Win32Exception e) { throw new InvalidDataException($"git does not start: {e.Message}"); }
    }
}
