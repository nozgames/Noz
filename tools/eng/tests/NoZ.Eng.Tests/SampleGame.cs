using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace NoZ.Eng.Tests;

// A made-up game in a temp folder: its root scripts, eng/game.env, two projects and the engine's scripts in src/noz,
// where it has them. dotnet is a script that writes down what it was asked and leaves what a restore and a build leave.
public sealed class SampleGame : IDisposable
{
    public static bool Windows => OperatingSystem.IsWindows();
    public string Root { get; } = Path.Combine(Path.GetTempPath(), $"noz-eng-{Guid.NewGuid():N}");
    string Tools => Path.Combine(Root, "src", "noz", "tools", "eng");
    string Asked => Path.Combine(Root, "asked.txt");

    public SampleGame(bool assets = true)
    {
        Write("eng/game.env", "# A game's words\nNAME=Sample\nPROJECT=src/app/App.csproj\nBUILT_IN=artifacts/assets data\n");
        foreach (var script in new[] { "game", "editor", "import" })
            Write(script + ".cmd", $"@echo off\r\nsetlocal DisableDelayedExpansion\r\nset \"here=%~dp0\"\r\n\"%here%src\\noz\\tools\\eng\\{script}.cmd\" %*\r\n");
        Directory.CreateDirectory(Tools);
        foreach (var file in Directory.GetFiles(Here(), "*.*").Where(f => Path.GetExtension(f) is ".cmd" or ".ps1")) File.Copy(file, Path.Combine(Tools, Path.GetFileName(file)));
        Write("src/app/App.csproj", """<Project><ProjectReference Include="..\lib\Lib.csproj" /></Project>""");
        Write("src/app/App.cs", "");
        Write("src/lib/Lib.csproj", "<Project />");
        Write("src/lib/deep/Lib.cs", "");
        Write("src/noz/src/Hosts/NoZ.Editor.Desktop/NoZ.Editor.Desktop.csproj", """<Project><ProjectReference Include="../../../../lib/Lib.csproj" /></Project>""");
        Write("Directory.Packages.props", "<Project />");
        if (assets) Write("artifacts/assets/a.txt", "");
        File.Copy(Said.Value, Path.Combine(Root, "said.exe"));
        Write("bin/dotnet.cmd", "@echo off\r\n>>\"%~dp0..\\asked.txt\" echo %*\r\nif \"%~1\"==\"run\" (\r\n    echo GOT %*\r\n    exit /b 7\r\n)\r\n" +
            "if exist \"%~dp0..\\broken\" exit /b 5\r\nif \"%~1\"==\"msbuild\" echo %~dp0..\\said.dll\r\n" +
            "if not \"%~1\"==\"restore\" exit /b 0\r\n" +
            "for %%p in (App Lib NoZ.Editor.Desktop) do (\r\n    mkdir \"%~dp0..\\artifacts\\src\\%%p\\obj\" 2>nul\r\n" +
            "    >\"%~dp0..\\artifacts\\src\\%%p\\obj\\project.assets.json\" echo {}\r\n)\r\n");
    }

    // The editor's program and the game's: it says what it got, as it was given. "import" makes the assets, unless it is to
    // fail. A program and no script, which would not come back to the .cmd that started it.
    static readonly Lazy<string> Said = new(() =>
    {
        var exe = Path.Combine(Path.GetTempPath(), $"noz-eng-said-{Environment.ProcessId}.exe");
        const string code = """
            using System; using System.IO;
            static class Said { static int Main(string[] a) {
                var line = Environment.CommandLine; var at = AppDomain.CurrentDomain.BaseDirectory;
                Console.WriteLine("GOT " + line.Substring(line.IndexOf("said.exe") + 8).TrimStart('"', ' '));
                if (a.Length == 0 || a[0] != "import") return 7;
                if (File.Exists(at + "noassets")) return 0;
                Directory.CreateDirectory(at + @"artifacts\assets");
                if (File.Exists(at + "fail")) return 3;
                File.Delete(at + @"artifacts\assets.importing");
                return 0; } }
            """;
        using var made = Process.Start(new ProcessStartInfo("powershell.exe", ["-NoProfile", "-Command", "-"]) { RedirectStandardInput = true, CreateNoWindow = true, Environment = { ["PSModulePath"] = null } })!;
        made.StandardInput.Write($"Add-Type -OutputType ConsoleApplication -OutputAssembly '{exe}' -TypeDefinition @'\n{code}\n'@\n\n");
        made.StandardInput.Close();
        made.WaitForExit();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => File.Delete(exe);
        return exe;
    });

    // game.cmd from what was typed to what is started, by its own lines: what stands between them, the assets and the restore, is left out.
    public void OnlyTheLine()
    {
        var path = Path.Combine(Tools, "game.cmd");
        var text = File.ReadAllText(path);
        const string cut = "call \"%tools%cut-options.cmd\"", start = "pushd \"%here%\"";
        var (from, to) = (text.IndexOf(cut, StringComparison.Ordinal), text.IndexOf(start, StringComparison.Ordinal));
        if (from < 0 || to < from) throw new InvalidOperationException($"game.cmd has no `{cut}` before `{start}`");
        File.WriteAllText(path, text[..(from + cut.Length)] + "\r\nif not %errorlevel%==0 exit /b 1\r\n" + text[to..]);
    }

    public static string Here([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));

    public string Write(string path, string text)
    {
        var file = Path.Combine(Root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
        return file;
    }

    // What dotnet was asked since the last time.
    public string[] Dotnet()
    {
        var asked = File.Exists(Asked) ? File.ReadAllLines(Asked) : [];
        File.Delete(Asked);
        return [.. asked.Select(a => a.Split(' ')[0])];
    }

    public (int Code, string Out, string Err) Run(string script, string typed = "", bool powerShell = false)
    {
        var path = Path.Combine(Root, script);
        return Start(powerShell ? new(PowerShell(), ["-NoProfile", "-Command", $"& '{path}' {typed}; exit $LASTEXITCODE"]) : new("cmd.exe", $"/d /s /c \"\"{path}\" {typed}\""));
    }

    public (int Code, string Out, string Err) Script(string name, params string[] args) => Script(null, name, args);

    // heard: each line as it is said.
    public (int Code, string Out, string Err) Script(Action<string>? heard, string name, params string[] args) =>
        Start(new("powershell.exe", ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(Tools, name), .. args]), heard);

    (int Code, string Out, string Err) Start(ProcessStartInfo start, Action<string>? heard = null)
    {
        start.RedirectStandardOutput = start.RedirectStandardError = start.CreateNoWindow = true;
        // Another folder than the game's: the scripts find it themselves.
        start.WorkingDirectory = Path.GetTempPath();
        start.Environment["PATH"] = Path.Combine(Root, "bin") + ";" + Environment.GetEnvironmentVariable("PATH");
        // PowerShell 7's modules are not Windows PowerShell's.
        start.Environment.Remove("PSModulePath");
        using var process = Process.Start(start)!;
        var errors = process.StandardError.ReadToEndAsync();
        // One that waits for ever is ended.
        using var limit = new Timer(_ => { try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } }, null, 120_000, Timeout.Infinite);
        var said = new System.Text.StringBuilder();
        while (process.StandardOutput.ReadLine() is { } line)
        {
            said.AppendLine(line);
            heard?.Invoke(line);
        }
        process.WaitForExit();
        return (process.ExitCode, said.ToString().Trim(), errors.Result.Trim());
    }

    // PowerShell 7 where there is one, as in a user's terminal; else Windows' own.
    static string PowerShell() =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';').Any(p => p.Length > 0 && File.Exists(Path.Combine(p, "pwsh.exe"))) ? "pwsh.exe" : "powershell.exe";

    public void Dispose() => Directory.Delete(Root, true);
}
