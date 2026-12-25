//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Diagnostics;
using System.Text;

namespace NoZ.Drive;

// Short helper processes with captured output.
public static class Processes
{
    public sealed record Output(int Code, string Stdout, string Stderr);

    public static async Task<Output> RunAsync(string exe, IEnumerable<string> args, string cwd, TimeSpan timeout, CancellationToken ct,
        IReadOnlyDictionary<string, string>? environment = null, TimeSpan? outputWait = null, bool low = false)
    {
        var psi = new ProcessStartInfo(exe)
        {
            WorkingDirectory = cwd,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        psi.Environment["PYTHONDONTWRITEBYTECODE"] = "1";   // no __pycache__ in the repository
        if (environment != null)
            foreach (var (key, value) in environment) psi.Environment[key] = value;
        Process? started;
        try { started = Process.Start(psi); }
        catch (System.ComponentModel.Win32Exception e) { throw new ToolException($"Can't start {exe}: {e.Message}"); }
        using var p = started ?? throw new ToolException($"Can't start {exe}.");
        p.StandardInput.Close();
        if (low)
            try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }     // gone already
        var stdout = p.StandardOutput.ReadToEndAsync(ct);
        var stderr = p.StandardError.ReadToEndAsync(ct);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException)
        {
            try { p.Kill(entireProcessTree: true); } catch { }
            ct.ThrowIfCancellationRequested();
            throw new ToolException($"{Path.GetFileName(exe)} {string.Join(' ', psi.ArgumentList.Take(3))} timed out after {timeout.TotalSeconds:0} s.");
        }
        var what = $"{Path.GetFileName(exe)} {string.Join(' ', psi.ArgumentList.Take(3))}";
        var wait = outputWait ?? OutputWait;
        return new Output(p.ExitCode, await RestAsync(stdout, what, wait), await RestAsync(stderr, what, wait));
    }

    // How long a program's output may stay open once the program itself has ended.
    public static readonly TimeSpan OutputWait = TimeSpan.FromSeconds(20);

    // The rest of what a program that has ended wrote. Its output closes with it, unless one it started
    // and left running holds it (a build's helpers live on for 15 minutes): then this says so.
    public static async Task<string> RestAsync(Task<string> output, string what, TimeSpan wait)
    {
        try { return await output.WaitAsync(wait); }
        catch (TimeoutException) { throw new ToolException($"{what} ended, but its output was still open {wait.TotalSeconds:0} s later: a program it started and left running holds it."); }
    }

    public static string? FindOnPath(string exe)
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var p = Path.Combine(dir.Trim('"'), exe);
                if (File.Exists(p)) return p;
            }
            catch { }
        }
        return null;
    }
}

public static class Strings
{
    // A name as a file name: lower case, anything but letters, digits, _ and - as _, at most 48.
    public static string Sanitize(string s)
    {
        var sb = new StringBuilder();
        foreach (var c in s) sb.Append(char.IsAsciiLetterOrDigit(c) || c is '_' or '-' ? char.ToLowerInvariant(c) : '_');
        var r = sb.ToString().Trim('_');
        return r.Length == 0 ? "x" : r.Length > 48 ? r[..48] : r;
    }

    public static string Trim(string s, int max) => s.Length <= max ? s : s[..max] + "…";
}
