using System.Diagnostics;
using System.Runtime.CompilerServices;
using Xunit;

namespace NoZ.Eng.Tests;

// The line of a Mac's heavy jobs (mac/lock.sh), by its own check: whole jobs of made-up projects in a temp folder, no
// Mac. mac/lock-check.sh says what its cases are.
public sealed class MacLockTests
{
    [Fact]
    public async Task JobsOfTwoProjectsNeverWaitForEachOther()
    {
        var info = new ProcessStartInfo(Bash(), ["mac/lock-check.sh"]) { WorkingDirectory = Eng(), RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        using var check = Process.Start(info)!;
        var said = check.StandardOutput.ReadToEndAsync();
        var errors = check.StandardError.ReadToEndAsync();
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(15));
        try { await check.WaitForExitAsync(limit.Token); }
        catch (OperationCanceledException) { check.Kill(entireProcessTree: true); }
        Assert.True(check.ExitCode == 0, await said + await errors);
    }

    static string Eng([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));

    // Git Bash on Windows, beside git; never Windows' own.
    public static string Bash()
    {
        if (!OperatingSystem.IsWindows()) return "bash";
        return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Where(d => File.Exists(Path.Combine(d, "git.exe")))
            .SelectMany(d => new[] { Path.Combine(d, ".."), Path.Combine(d, "..", "..") })
            .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git"))
            .Select(d => Path.GetFullPath(Path.Combine(d, "bin", "bash.exe"))).First(File.Exists);
    }
}
