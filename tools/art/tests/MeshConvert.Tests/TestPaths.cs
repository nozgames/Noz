using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

namespace MeshConvert.Tests;

// Where a run's files are: one folder in temp, named by the process. The runner ends the process
// before a folder this size is gone, so the next run clears what the last ones left. The tests'
// project is copied into it (Fixtures/project, TestProject.cs) and is the tool's project for every test.
public static class TestPaths
{
    private static readonly string Runs = Path.Combine(Path.GetTempPath(), "noz-meshconvert-tests");
    private static readonly string Run = Path.Combine(Runs, Environment.ProcessId.ToString());

    public static readonly string Root = Path.Combine(Run, "project");
    public static string Rows => Path.Combine(Root, "art", "palette_rows.json");
    public static string Palette => Path.Combine(Root, "assets", "texture", "palette.palette");

    // The folder this source file is in: the tool's own files are read from there (LoopToolsTests).
    public static string Source([CallerFilePath] string file = "") => Path.GetDirectoryName(file)!;
    public static readonly string Tool = Path.GetFullPath(Path.Combine(Source(), "..", "..", "MeshConvert"));

    public static string Scratch(string name)
    {
        var dir = Path.Combine(Run, Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, name);
    }

    // Cases that have nothing to do with each other, at most three at a time.
    public static void Beside<T>(IEnumerable<T> cases, Action<T> test)
    {
        try { Parallel.ForEach(cases, new ParallelOptions { MaxDegreeOfParallelism = 3 }, test); }
        catch (AggregateException e) { ExceptionDispatchInfo.Throw(e.InnerExceptions[0]); }
    }

    public static string Save(this TestGlb glb, string name)
    {
        var path = Scratch(name);
        File.WriteAllBytes(path, glb.Build());
        return path;
    }

    [ModuleInitializer]
    internal static void Begin()
    {
        Clear();
        var from = Path.Combine(AppContext.BaseDirectory, "Fixtures", "project");
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(Root, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }
        TestProject.Build(Root);
        Project.Fixed = Project.Load(Root);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Delete(Run);
    }

    // The folders of runs that ended, and of an earlier process with this one's number.
    private static void Clear()
    {
        if (!Directory.Exists(Runs)) return;
        var running = System.Diagnostics.Process.GetProcesses().Select(p => p.Id).ToHashSet();
        running.Remove(Environment.ProcessId);
        foreach (var folder in Directory.GetDirectories(Runs))
            if (!int.TryParse(Path.GetFileName(folder), out var id) || !running.Contains(id)) Delete(folder);
    }

    private static void Delete(string folder)
    {
        try { Directory.Delete(folder, recursive: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
