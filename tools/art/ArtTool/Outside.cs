//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A program of the game's, as a line of art.cfg names it: its importer, its build, the game itself. Started
//  from the game's root without a window, below the others' priority and on half the cores.
//

using System.Diagnostics;

namespace NoZ.Art;

public static class Outside
{
    public readonly record struct Ended(int Code, string Output, double Seconds, bool Late)
    {
        public string[] Lines => Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    // The program a line starts, by its full path: a shell may be told not to look in its own folder. What the
    // game's folder doesn't have is a word for the shell.
    public static (string Program, string Words) Split(string root, string line)
    {
        line = line.Trim();
        var end = line.StartsWith('"') ? line.IndexOf('"', 1) : line.IndexOf(' ');
        var (first, rest) = end < 0 ? (line, "") : line.StartsWith('"') ? (line[1..end], line[(end + 1)..]) : (line[..end], line[end..]);
        var path = Path.GetFullPath(Path.Combine(root, first));
        return (File.Exists(path) ? path : first, rest.Trim());
    }

    // After so many seconds it is ended, with all it started. 0: it takes what it takes.
    public static Ended Run(string root, string line, float seconds = 0f)
    {
        var (program, rest) = Split(root, line);
        var start = Path.IsPathRooted(program) && program.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !OperatingSystem.IsWindows()
            ? new ProcessStartInfo(program, rest) : new ProcessStartInfo("cmd.exe") { Arguments = $"/d /c \"\"{program}\" {rest}\"" };
        return Run(root, start, seconds);
    }

    public static Ended Run(string root, ProcessStartInfo start, float seconds = 0f)
    {
        start.WorkingDirectory = root;
        (start.UseShellExecute, start.CreateNoWindow) = (false, true);
        (start.RedirectStandardInput, start.RedirectStandardOutput, start.RedirectStandardError) = (true, true, true);
        var clock = Stopwatch.StartNew();
        Process process;
        try { process = Process.Start(start) ?? throw new ArtException($"{start.FileName} does not start"); }
        catch (System.ComponentModel.Win32Exception e) { throw new ArtException($"{start.FileName} does not start: {e.Message}"); }
        using (process)
        {
            try
            {
                process.PriorityClass = ProcessPriorityClass.BelowNormal;       // others work here too
                if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux()) process.ProcessorAffinity = (nint)((1L << Math.Clamp(Environment.ProcessorCount / 2, 1, 62)) - 1);
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            process.StandardInput.Close();
            using var waits = Doing.For($"`{Path.GetFileName(start.FileName)} {start.Arguments}{string.Join(' ', start.ArgumentList)}`, a program it started", outside: true);
            var (output, error) = (process.StandardOutput.ReadToEndAsync(), process.StandardError.ReadToEndAsync());
            var late = !process.WaitForExit(seconds > 0f ? (int)(seconds * 1000f) : -1);
            if (late)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit();
            }
            // Something it left running may hold on to its output: what came until now, then.
            Task.WaitAll([output, error], late ? 2000 : 10000);
            return new Ended(process.ExitCode, (output.IsCompletedSuccessfully ? output.Result : "") + "\n" + (error.IsCompletedSuccessfully ? error.Result : ""), clock.Elapsed.TotalSeconds, late);
        }
    }
}
