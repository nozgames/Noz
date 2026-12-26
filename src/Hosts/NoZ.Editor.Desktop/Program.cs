//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace NoZ.Editor;

public static class Program
{
    public static void Main(string[] args)
    {
        var editorPath = FindEditorPath();
        if (editorPath == null)
        {
            Console.WriteLine("Could not find the editor's sources (the folder of NoZ.Editor.csproj) above the executable or in noz.editor.path beside it");
            return;
        }

        // The editor's own assets (its UI's sprites, fonts and shaders) are imported output, not
        // kept in the source tree: the editor imports them (the editor's project, EditorProject) before going on when they are missing or stale (their sources, editor.cfg,
        // the output or the generated EditorAssets.cs changed since the last import's stamp: a
        // pull bringing a new icon). Only the editor's window reads them: a headless import (of
        // any project) reads nothing from there.
        var editorAssetPath = EditorAssetPath(editorPath);
        var command = args.Length > 0 && !args[0].StartsWith("--") ? args[0] : null;
        if (command is null && !EnsureEditorAssets(editorPath, editorAssetPath))
        {
            Environment.ExitCode = 1;
            return;
        }

        if (args.Length > 0 && !args[0].StartsWith("--"))
        {
            switch(args[0])
            {
                case "import":
                    ImportProject(editorPath!, args);
                    return;

                case "bake":
                    Environment.ExitCode = BakeLevels(args);
                    return;

                case "host":
                    RunRemoteHost(args).Wait();
                    return;

                case "vmc":
                    Environment.ExitCode = SendVmc(args);
                    return;

                case "mesh" when args.Length > 1 && args[1] == "holes":
                    AttachParentConsole();
                    Log.ConsoleOutput = true;
                    Environment.ExitCode = NoZ.Editor.Graphics3D.MeshHoles.Run(args[2..]);
                    return;

                case "mesh":
                    Environment.ExitCode = FormatCommand(args, NoZ.Editor.Graphics3D.MeshFileFormat.Usage + "\n" + NoZ.Editor.Graphics3D.MeshHoles.Usage, NoZ.Editor.Graphics3D.MeshFileFormat.Run);
                    return;

                case "level":
                    Environment.ExitCode = FormatCommand(args, NoZ.Editor.Graphics3D.LevelFileFormat.Usage, NoZ.Editor.Graphics3D.LevelFileFormat.Run);
                    return;

                case "init":
                    InitProject(editorPath!, args);
                    break;
                    
                default:
                    Console.WriteLine($"Unknown command: {args[0]}");
                    return;
            }
        }
        else
        {
            OpenProject(editorPath, args);
        }

    }

    private static void ImportProject(string editorPath, string[] args)
    {
        AttachParentConsole();

        string projectPath = Environment.CurrentDirectory;
        bool clean = false, force = false, times = false;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--project" && i + 1 < args.Length)
                projectPath = args[++i];
            else if (args[i] == "--clean")
                clean = true;
            else if (args[i] == "--force")
                force = true;
            else if (args[i] == "--times")
                times = true;
        }

        var configProps = PropertySet.LoadFile(Path.Combine(projectPath, "editor.cfg"));
        if (configProps == null)
        {
            Console.WriteLine("error: editor.cfg not found");
            Environment.ExitCode = 1;
            return;
        }

        // The stamp (ImportStamp) first: an import with nothing to do stops at one line. A failed export, or an import
        // that didn't complete, fails the command (exit code 1), so that a script stops there.
        Log.ConsoleOutput = true;
        ProjectImport.Outcome outcome;
        ImportReport? report;
        try
        {
            outcome = ProjectImport.Run(projectPath, new EditorConfig(configProps), EditorExtensions.RegisterDocumentTypes,
                new ImportOptions { Clean = clean, Force = force, Times = times }, out report);
        }
        catch (ImportException e)
        {
            Console.Error.WriteLine("error: " + e.Message);
            Environment.ExitCode = 1;
            return;
        }
        if (outcome == ProjectImport.Outcome.ImportedWithFailures || report is { Completed: false })
        {
            Console.Error.WriteLine(report is { ExportFailures: > 0 } r ? $"error: {r.ExportFailures} export(s) failed" : "error: the import didn't complete");
            Environment.ExitCode = 1;
        }
    }


    // `bake <level>... [--project <p>]`: a level's fixed light into its `<level>.lighting`
    // (LevelBakeCommand says the rest); Ctrl+C stops it and writes nothing.
    private static int BakeLevels(string[] args)
    {
        AttachParentConsole();
        Log.ConsoleOutput = true;
        var projectPath = Environment.CurrentDirectory;
        for (var i = 0; i + 1 < args.Length; i++)
            if (args[i] == "--project") projectPath = args[i + 1];
        var props = PropertySet.LoadFile(Path.Combine(projectPath, "editor.cfg"));
        if (props == null)
        {
            Log.Error("editor.cfg not found");
            return 1;
        }
        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
        return NoZ.Editor.Graphics3D.LevelBakeCommand.Run(args[1..], projectPath, new EditorConfig(props), cts.Token);
    }

    // `mesh format <mesh|folder>... [--check]` and `level format <level|folder>... [--check]`: files
    // into the canonical form, formatting only (MeshFileFormat and LevelFileFormat say the rest).
    private static int FormatCommand(string[] args, string usage, Func<string[], int> run)
    {
        AttachParentConsole();
        Log.ConsoleOutput = true;
        if (args.Length < 2 || args[1] != "format")
        {
            Console.WriteLine("usage: " + usage);
            return 2;
        }
        return run(args[2..]);
    }

    // `vmc send <character.mesh> <clip> [--port 39539] [--fps 30] [--seconds s] [--lead 1] [--once]`:
    // the clip played out as a VMC tracker would send it (docs/LiveCapture.md "Trying it
    // without a camera"), to 127.0.0.1; looping until Ctrl+C unless --seconds or --once.
    private static int SendVmc(string[] args)
    {
        AttachParentConsole();
        Log.ConsoleOutput = true;
        if (args.Length < 4 || args[1] != "send")
        {
            Console.WriteLine("usage: vmc send <character.mesh> <clip> [--port 39539] [--fps 30] [--seconds s] [--lead 1] [--once]");
            return 2;
        }
        int port = NoZ.Editor.Graphics3D.VmcReceiver.DefaultPort;
        float fps = 30f, seconds = -1f, lead = 1f;
        var once = false;
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        for (var i = 4; i < args.Length; i++)
        {
            if (args[i] == "--port" && i + 1 < args.Length) port = int.Parse(args[++i], ci);
            else if (args[i] == "--fps" && i + 1 < args.Length) fps = float.Parse(args[++i], ci);
            else if (args[i] == "--seconds" && i + 1 < args.Length) seconds = float.Parse(args[++i], ci);
            else if (args[i] == "--lead" && i + 1 < args.Length) lead = float.Parse(args[++i], ci);
            else if (args[i] == "--once") once = true;
            else if (args[i] == "--project") i++;       // editor.cmd names it to every command; a clip sent needs none
            else
            {
                Console.WriteLine($"vmc send: unknown option {args[i]}");
                return 2;
            }
        }
        try
        {
            var sender = NoZ.Editor.Graphics3D.VmcSender.Load(Path.GetFullPath(args[2]), args[3]);
            sender.Loops = !once;
            using var cts = new CancellationTokenSource();
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
            sender.Run(port, fps, once ? 0f : seconds, lead, cts.Token, Console.WriteLine);
            return 0;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or KdlException or FormatException)
        {
            Console.WriteLine("vmc send: " + e.Message);
            return 1;
        }
    }

    private static void InitProject(string editorPath, string[] args)
    {
        AttachParentConsole();

        var projectPath = Environment.CurrentDirectory;
        string? projectName = null;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--project" && i + 1 < args.Length)
                projectPath = args[++i];
            else if (args[i] == "--name" && i + 1 < args.Length)
                projectName = args[++i];
        }

        projectName ??= Path.GetFileName(Path.GetFullPath(projectPath));

        try
        {
            ProjectCreator.Create(projectPath, projectName, editorPath);
            return;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"error: failed to initialize project: {ex.Message}");
            Environment.Exit(1);
        }
    }

    private static async Task RunRemoteHost(string[] args)
    {
        var remotePort = RemoteProtocol.DefaultPort;
        var projectPath = Environment.CurrentDirectory;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--port" && i + 1 < args.Length)
                remotePort = int.Parse(args[++i]);
            else if (args[i] == "--project" && i + 1 < args.Length)
                projectPath = args[++i];
        }

        AttachParentConsole();
        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
        await RemoteHost.RunAsync(Path.GetFullPath(projectPath), remotePort, cts.Token);
    }

    private static void OpenProject(string editorPath, string[] args)
    {
        var forwardArgs = new List<string>();
        var projectPath = Environment.CurrentDirectory;
        var tablet = false;
        var quitAfter = 0f;
        var background = false;
        int windowWidth = 0, windowHeight = 0;
        var screenshotAfter = 2f;
        string? open = null, screenshot = null, script = null, live = null;
        var liveIdle = 600f;

        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--project" && i + 1 < args.Length)
                projectPath = args[++i];
            else if (args[i] == "--tablet")
                tablet = true;
            else if (args[i] == "--quit-after" && i + 1 < args.Length)
                float.TryParse(args[++i], System.Globalization.CultureInfo.InvariantCulture, out quitAfter);
            else if (args[i] == "--log-console")
            {
                Log.ConsoleOutput = true;
                AttachParentConsole(allocate: false);
            }
            else if (args[i] == "--background")
                background = true;
            else if (args[i] == "--window" && i + 1 < args.Length)
            {
                var size = args[++i].Split('x');
                if (size.Length == 2) { int.TryParse(size[0], out windowWidth); int.TryParse(size[1], out windowHeight); }
            }
            else if (args[i] == "--open" && i + 1 < args.Length)
                open = args[++i];
            else if (args[i] == "--screenshot" && i + 1 < args.Length)
                screenshot = args[++i];
            else if (args[i] == "--screenshot-after" && i + 1 < args.Length)
                float.TryParse(args[++i], System.Globalization.CultureInfo.InvariantCulture, out screenshotAfter);
            else if (args[i] == "--script" && i + 1 < args.Length)
                script = Path.GetFullPath(args[++i]);
            else if (args[i] == "--live" && i + 1 < args.Length)
                live = args[++i];
            else if (args[i] == "--live-idle" && i + 1 < args.Length)
                float.TryParse(args[++i], System.Globalization.CultureInfo.InvariantCulture, out liveIdle);
            else
                forwardArgs.Add(args[i]);
        }

        EditorApplication.Run(new EditorApplicationConfig
        {
            RegisterDocumentTypes = EditorExtensions.RegisterDocumentTypes, Update = EditorExtensions.Update,
            ProjectPath = Path.GetFullPath(projectPath),
            EditorPath = editorPath,
            EditorAssetPath = EditorAssetPath(editorPath),
            IsTablet = tablet,
            QuitAfterSeconds = quitAfter,
            Background = background,
            WindowWidth = windowWidth,
            WindowHeight = windowHeight,
            OpenAsset = open,
            ScreenshotPath = screenshot,
            ScreenshotAfterSeconds = screenshotAfter,
            ScriptPath = script,
            LivePipe = live,
            LiveIdleSeconds = liveIdle,
        }, [.. forwardArgs]);

        EditorExtensions.Shutdown();
        Application.Shutdown();

        // A script that failed (EditorAutomation: its first failed step ended it).
        if (EditorAutomation.Failed)
            Environment.ExitCode = 1;
    }

    // The editor's sources (the folder of NoZ.Editor.csproj): where the build recorded them
    // (noz.editor.path beside the executable, for build output kept outside the source tree), else
    // the first folder above the executable that holds them.
    private static string? FindEditorPath()
    {
        var recorded = Path.Combine(AppContext.BaseDirectory, "noz.editor.path");
        if (File.Exists(recorded) && File.ReadAllText(recorded).Trim() is { Length: > 0 } fromBuild &&
            File.Exists(Path.Combine(fromBuild, "NoZ.Editor.csproj")))
            return Path.GetFullPath(fromBuild);

        for (var dir = Path.GetDirectoryName(AppContext.BaseDirectory); dir != null; dir = Path.GetDirectoryName(dir))
        {
            if (File.Exists(Path.Combine(dir, "NoZ.Editor.csproj")))
                return dir;
        }
        return null;
    }

    // The editor's own project (editor.cfg, assets/): the engine's folder, two above the editor's
    // sources (src/NoZ.Editor).
    internal static string EditorProject(string editorPath) => Path.GetFullPath(Path.Combine(editorPath, "..", ".."));

    // Where the editor's own assets are imported to: the output_path of the editor's project.
    private static string EditorAssetPath(string editorPath)
    {
        var project = EditorProject(editorPath);
        var props = PropertySet.LoadFile(Path.Combine(project, "editor.cfg"));
        var output = props != null ? new EditorConfig(props).OutputPath : "editor/library";
        return Path.GetFullPath(Path.Combine(project, output));
    }

    // The editor's own assets imported by a child run of this executable (`import --project <the
    // editor's project>`) when their folder is missing or their import stamp doesn't hold for
    // their sources (ImportStamp without the importer's code: a rebuilt editor alone doesn't
    // import them again; checking takes a few milliseconds); true when they are there afterwards
    // (stale ones that failed to import again are used as they are, with an error logged).
    private static bool EnsureEditorAssets(string editorPath, string assetPath)
    {
        var project = EditorProject(editorPath);
        var exists = Directory.Exists(assetPath);
        if (exists && EditorAssetsCurrent(project, assetPath))
            return true;

        Log.Info(exists
            ? $"The editor's own assets are stale ({assetPath}): importing {project} first"
            : $"The editor's own assets are missing ({assetPath}): importing {project} first");
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = false,
                WorkingDirectory = project,
            };
            psi.ArgumentList.Add("import");
            psi.ArgumentList.Add("--project");
            psi.ArgumentList.Add(project);
            using var import = System.Diagnostics.Process.Start(psi)!;
            import.WaitForExit();
            if (import.ExitCode != 0)
                Log.Error($"Importing the editor's own assets exited with {import.ExitCode}");
        }
        catch (Exception e)
        {
            Log.Error($"Importing the editor's own assets failed: {e.Message}");
            if (!exists) return false;
        }

        if (Directory.Exists(assetPath))
            return true;
        Log.Error($"Importing the editor's own assets made no {assetPath}");
        return false;
    }

    // The editor's own assets' import stamp holds for their sources as they are now.
    internal static bool EditorAssetsCurrent(string project, string assetPath)
    {
        try
        {
            var props = PropertySet.LoadFile(Path.Combine(project, "editor.cfg"));
            if (props == null) return true;     // nothing to compare with: use what is there
            var snapshot = ImportStamp.Take(project, new EditorConfig(props), code: false);
            return ImportStamp.HoldsWithoutCode(ImportStamp.PathFor(assetPath), snapshot);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warning($"The editor's own assets' stamp could not be checked: {e.Message}");
            return true;
        }
    }

    // The editor is a Windows (not console) program: its output goes where the launcher already
    // sent it (a file, a pipe, a console handle it passed on), else to the console of the
    // program that started it, else (allocate) to a console of its own.
    [SupportedOSPlatform("windows")]
    private static void AttachParentConsole(bool allocate = true)
    {
        if (!OperatingSystem.IsWindows())
            return;

        const int STD_OUTPUT_HANDLE = -11;
        const uint FILE_TYPE_UNKNOWN = 0;
        if (GetFileType(GetStdHandle(STD_OUTPUT_HANDLE)) != FILE_TYPE_UNKNOWN)
            return;

        const int ATTACH_PARENT_PROCESS = -1;
        if (!AttachConsole(ATTACH_PARENT_PROCESS) && (!allocate || !AllocConsole()))
            return;

        try
        {
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true });
            Console.SetError(new StreamWriter(Console.OpenStandardError()) { AutoFlush = true });
            Console.SetIn(new StreamReader(Console.OpenStandardInput()));
        }
        catch
        {
        }
    }

    [DllImport("kernel32.dll")]
    [SupportedOSPlatform("windows")]
    private static extern bool AttachConsole(int dwProcessId);

    [DllImport("kernel32.dll")]
    [SupportedOSPlatform("windows")]
    private static extern bool AllocConsole();

    [DllImport("kernel32.dll")]
    [SupportedOSPlatform("windows")]
    private static extern nint GetStdHandle(int handle);

    [DllImport("kernel32.dll")]
    [SupportedOSPlatform("windows")]
    private static extern uint GetFileType(nint file);
}


