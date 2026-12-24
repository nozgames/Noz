// `surface`: every model's surface checked (Surface/).
using MeshConvert.Surface;
using NoZ;

namespace MeshConvert;

public static partial class Program
{
    private const string SurfaceUsage =
        "MeshConvert surface <mesh|folder> [...] [--edges] [--all] [--json <file>] [--shots <folder>] [--cores <n>]   what is wrong with each model's surface, one line a model, worst first:\n" +
        "          holes and turned faces a player sees (pixels on a 1440 px tall screen: a piece in its levels, an item on its kits, a character over its clips, a gun\n" +
        "          in the hands), twins to join, turned faces, edges with more than two faces, faces without area, doubled ones. --edges: no looking (seconds);\n" +
        "          --all: the clean ones too; --shots: each place that shows drawn from its worst look, as the game lights it and with\n" +
        "          the backs red. Exit 2 when something is found\n" +
        "MeshConvert surface <mesh> --turn [--drop] [--cap x,y,z[;x,y,z]] [--shots <folder>]   mended in place, only the lines meant: the turned faces wound the other way, the faces\n" +
        "          without area and the second of two on one place dropped, the hole nearest each point closed with faces on its own corners, coloured as its rim; --shots: before and after, from where it shows most";

    private static int SurfaceCommand(string[] args)
    {
        string[] flags = ["--edges", "--all", "--turn", "--drop"];
        var (positional, opts) = Parse([.. args.Where(a => !flags.Contains(a))]);
        var json = Take(opts, "json");
        var cores = (int)Num(opts, "cores", Math.Max(1, Environment.ProcessorCount / 2));
        var shots = Take(opts, "shots");
        var cap = Take(opts, "cap");
        NoMore(opts);
        var caps = SurfaceFix.Points(cap);
        if (positional.Count == 0 || cores < 1) throw new ArgumentException(SurfaceUsage);
        var check = SurfaceCheck.Run(MeshesOf(positional), !args.Contains("--edges"), cores);
        if (args.Contains("--turn") || args.Contains("--drop") || caps.Count > 0)
        {
            if (check.Results.Count != 1) throw new ArgumentException("surface --turn, --drop, --cap: one model at a time");
            return SurfaceFix.Run(check, check.Results[0], args.Contains("--turn"), args.Contains("--drop"), caps, shots);
        }
        foreach (var result in check.Results)
            if (args.Contains("--all") || check.Results.Count == 1 || !result.Clean) Log.Info(SurfaceCheck.Line(result));
        if (check.Results.Count == 1)
        {
            var only = check.Results[0];
            Log.Info($"looked at {only.Where}, {only.Sight.Count} looks");
            foreach (var place in only.Shows.Skip(1).Take(WeldListed)) Log.Info("  " + SurfaceCheck.Describe(only, place));
        }
        if (shots != null) Log.Info($"{SurfaceShot.Write(check, shots, cores)} pictures in {shots}");
        var report = check.Json();
        if (json != null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(json))!);
            File.WriteAllText(json, report.ToJsonString(new() { WriteIndented = true }));
        }
        report.Remove("meshes");
        report.Remove("levels");
        Log.Info("RESULT " + report.ToJsonString());
        return check.Results.All(r => r.Clean) ? 0 : 2;
    }

    // The .mesh files named, and those under the folders named, each once.
    private static List<string> MeshesOf(IReadOnlyList<string> paths)
    {
        var files = new List<string>();
        foreach (var path in paths)
            if (Directory.Exists(path)) files.AddRange(Directory.EnumerateFiles(path, "*.mesh", SearchOption.AllDirectories).Order(StringComparer.Ordinal));
            else if (File.Exists(path)) files.Add(path);
            else throw new ArgumentException($"no {path}");
        return [.. files.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase)];
    }
}
