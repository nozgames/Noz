//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Started by art.cmd from <engine>/.noz/art/app/<n>: when a source of the tool or of an engine
//  project it is made from is newer than that build, it is built again into app/<n + 1> and the call
//  goes there. Started from anywhere else (a build of one's own, a test) nothing is looked at.
//

using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace NoZ.Art;

public static class Upkeep
{
    // The exit code of the newer build that did the call; null: this one is new enough.
    public static int? Newer(string[] args)
    {
        var here = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd('\\', '/'));
        var app = here.Parent;
        if (app is not { Name: "app", Parent: { Name: "art", Parent: { Name: ".noz", Parent: { } engine } } }) return null;
        var project = Path.Combine(engine.FullName, "tools", "art", "ArtTool", "ArtTool.csproj");
        if (!File.Exists(project) || Newest(project) <= Built(here.FullName)) return null;

        if (args is ["mcp", ..] && !Mcp.Launched)
            using (var output = Console.OpenStandardOutput()) Mcp.Greet(Console.OpenStandardInput(), output);
        var next = Build(app.FullName, project);
        if (next == null || Path.GetFullPath(next).Equals(Path.GetFullPath(here.FullName), StringComparison.OrdinalIgnoreCase)) return null;
        // This build's running program has had its day; drafts are on disk.
        if (Game.FindRoot(Directory.GetCurrentDirectory()) is { } root) Front.Ask(root, Front.Request("stop", [], ""), start: false);
        var start = new ProcessStartInfo(Path.Combine(next, "art.exe")) { UseShellExecute = false };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        process.WaitForExit();
        return process.ExitCode;
    }

    // Whether a source was written since this program began: what was older then is either in it or does not build.
    // Looked at every few seconds at most, for it goes through all files.
    public static bool Outdated()
    {
        if (Environment.TickCount64 - _looked < 3000) return false;
        _looked = Environment.TickCount64;
        var here = new DirectoryInfo(Away.Home);
        if (here.Parent is not { Name: "app", Parent: { Name: "art", Parent: { Name: ".noz", Parent: { } engine } } }) return false;
        var project = Path.Combine(engine.FullName, "tools", "art", "ArtTool", "ArtTool.csproj");
        return File.Exists(project) && Newest(project) > Began;
    }
    private static long _looked = long.MinValue / 2;
    private static readonly DateTime Began = Process.GetCurrentProcess().StartTime.ToUniversalTime();

    private static DateTime Built(string folder) => File.GetLastWriteTimeUtc(Path.Combine(folder, "built.txt"));

    // The newest source of a project and of those it references.
    private static DateTime Newest(string project)
    {
        var newest = DateTime.MinValue;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Visit(string path)
        {
            path = Path.GetFullPath(path);
            if (!seen.Add(path) || !File.Exists(path)) return;
            var folder = new DirectoryInfo(Path.GetDirectoryName(path)!);
            foreach (var file in folder.EnumerateFiles("*", SearchOption.AllDirectories))
                if (file.Extension is ".cs" or ".csproj" or ".hlsl" or ".hlsli" or ".md" && file.LastWriteTimeUtc > newest) newest = file.LastWriteTimeUtc;
            foreach (Match match in Regex.Matches(File.ReadAllText(path), "<ProjectReference Include=\"([^\"]+)\""))
                Visit(Path.Combine(folder.FullName, match.Groups[1].Value.Replace('\\', Path.DirectorySeparatorChar)));
        }
        Visit(project);
        return newest;
    }

    private static string? Build(string app, string project)
    {
        // One at a time: whoever waited finds it done.
        FileStream? gate = null;
        for (var clock = Stopwatch.StartNew(); gate == null; Thread.Sleep(100))
            try { gate = new FileStream(Path.Combine(app, "building"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (clock.Elapsed < TimeSpan.FromMinutes(3)) { }
        using (gate)
        {
            var record = Path.Combine(app, "app.txt");
            var n = File.Exists(record) && int.TryParse(File.ReadAllText(record), out var last) ? last : 1;
            var current = Path.Combine(app, n.ToString(CultureInfo.InvariantCulture));
            if (File.Exists(Path.Combine(current, "art.exe")) && Newest(project) <= Built(current)) return current;

            Console.Error.WriteLine("the art tool's source is newer: building it");
            var next = Path.Combine(app, (n + 1).ToString(CultureInfo.InvariantCulture));
            Directory.CreateDirectory(next);
            File.WriteAllText(Path.Combine(next, "built.txt"), "built from the source as it was when this was written");
            var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, RedirectStandardOutput = true, WorkingDirectory = Path.GetDirectoryName(project)! };
            foreach (var arg in new[] { "build", project, "-c", "Release", "-v", "q", "-nologo", "-m:" + Math.Max(Environment.ProcessorCount / 2, 1), "-o", next }) start.ArgumentList.Add(arg);
            start.Environment["NOZ_BUILD"] = "art";
            start.RedirectStandardInput = true;         // which is the client's
            using var build = Process.Start(start)!;
            build.StandardInput.Close();
            var output = build.StandardOutput.ReadToEnd();
            build.WaitForExit();
            if (build.ExitCode != 0)
            {
                Console.Error.WriteLine("it does not build, so the build before goes on:\n" + string.Join("\n", output.Split('\n').Where(l => l.Contains("error", StringComparison.Ordinal)).Distinct().Take(8)));
                Delete(next);
                return null;
            }
            File.WriteAllText(record, (n + 1).ToString(CultureInfo.InvariantCulture));
            // What nobody runs any more.
            foreach (var folder in Directory.GetDirectories(app))
                if (int.TryParse(Path.GetFileName(folder), out var old) && old <= n) Delete(folder);
            return next;
        }
    }

    public static void Delete(string folder)
    {
        // The exe first: while it runs it can't go, and then nothing else of the folder does either.
        try
        {
            File.Delete(Path.Combine(folder, "art.exe"));
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
