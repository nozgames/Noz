//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Diagnostics;
using System.Formats.Tar;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace NoZ.Drive;

// A game of this worktree running on the Mac (game_build / game_start with on=mac; docs/mac.md "Driving
// a game on the Mac"). One ssh, started and recorded like a local game, runs it there and is its
// process here: it lives as long as the game, its output is the game's log, killing it ends the game.
// It also forwards a port of this PC's loopback to the game's diagnostics pipe, which on macOS is a
// Unix socket, so a request costs no connection of its own.
// The instance's Pipe is then this address, mac://<user@host><folder there>?port=<port here>, which
// DiagClient.ConnectAsync takes as it takes a pipe's name: every tool works on it unchanged.
public sealed partial record MacGame(string Host, string Folder, int Port)
{
    public static string Variable => Driver.Game.Variable("ON");    // <GAME>_ON=mac: what `on` is when a call doesn't say

    [GeneratedRegex(@"^mac://([^/?]+)(/[^?]+)\?port=(\d+)$")]
    private static partial Regex AddressForm();

    public string Address => $"mac://{Host}{Folder}?port={Port}";

    public static MacGame? Parse(string pipe) =>
        AddressForm().Match(pipe) is { Success: true } m ? new(m.Groups[1].Value, m.Groups[2].Value, int.Parse(m.Groups[3].Value)) : null;

    // `on`, else the variable: the Mac, or here.
    public static bool Wanted(string? on)
    {
        if (string.IsNullOrWhiteSpace(on)) on = Environment.GetEnvironmentVariable(Variable);
        return on?.Trim().ToLowerInvariant() switch
        {
            null or "" or "here" => false,
            "mac" => true,
            _ => throw new ToolException($"on must be mac or here, not '{on}'."),
        };
    }

    // ---- the build's answer: where mac.sh play put the game ----

    // Temp: the games' temp folder, where their pipes are (short: eng/mac/send.sh, TMPNAME).
    public sealed record Place(string Host, string Folder, string Temp)
    {
        public string Socket(GameRoot root, string name) => $"{Temp}/CoreFxPipe_{root.PipeFor(name)}";
    }

    public static string PlaceFile(GameRoot root, string config) => Path.Combine(root.Temp, "mac-play", $"there.{config}");

    public static Place ReadPlace(GameRoot root, string config)
    {
        var file = PlaceFile(root, config);
        if (!File.Exists(file)) throw new ToolException($"This worktree has no {config} build on the Mac: game_build with on=mac first.");
        var words = File.ReadAllText(file).Split([' ', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        return words.Length == 3 ? new(words[0], words[1], words[2]) : throw new ToolException($"{file} is not what mac.sh play writes: game_build with on=mac again.");
    }

    // ---- starting ----

    public static string ShQuote(string arg) => "'" + arg.Replace("'", "'\\''") + "'";

    public static List<string> SshArgs(Place place, GameRoot root, string name, string config, int port, List<string> gameArgs)
    {
        // The engine's (tools/eng/mac), or the game's own while it has one: the tree there is the one here.
        var play = File.Exists(Path.Combine(root.Path, "eng", "mac", "play-there.sh")) ? "eng/mac" : "src/noz/tools/eng/mac";
        string[] command = ["bash", $"{place.Folder}/tree/{play}/play-there.sh", place.Folder, place.Temp, config, .. gameArgs];
        return ["-o", "BatchMode=yes", "-o", "ConnectTimeout=15", "-o", "ExitOnForwardFailure=yes", "-o", "ServerAliveInterval=30",
            "-L", $"127.0.0.1:{port}:{place.Socket(root, name)}", place.Host, string.Join(' ', command.Select(ShQuote))];
    }

    public static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    // Windows' own ssh where it is installed (Git's elsewhere on the PATH works as well).
    public static string SshExe()
    {
        var own = Path.Combine(Environment.SystemDirectory, "OpenSSH", "ssh.exe");
        return OperatingSystem.IsWindows() && File.Exists(own) ? own : "ssh";
    }

    // Git Bash, for mac.sh: found beside git, never the bash of Windows itself (WSL's).
    public static string BashExe()
    {
        if (!OperatingSystem.IsWindows()) return "bash";
        var folders = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Where(d => File.Exists(Path.Combine(d, "git.exe")))
            .SelectMany(d => new[] { Path.Combine(d, ".."), Path.Combine(d, "..", "..") })
            .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git"));
        foreach (var folder in folders)
            if (Path.GetFullPath(Path.Combine(folder, "bin", "bash.exe")) is var bash && File.Exists(bash)) return bash;
        throw new ToolException("on=mac needs Git Bash (eng/mac/mac.sh), and no git with a bin\\bash.exe beside it is on the PATH.");
    }

    // ---- requests that write files ----

    // A request that names a path for the game to write to (a frame's .png, a burst's folder) is sent
    // with one on the Mac instead; Fetch brings what it wrote to the path asked for.
    public sealed record Rerouted(JsonObject Args, string There, string Here, string Key, string Path);

    public Rerouted? Reroute(string cmd, JsonNode? args)
    {
        var key = cmd switch { "frame" => "path", "burst" or "standout" => "dir", _ => null };
        if (key == null || args is not JsonObject given || given[key]?.ToString() is not { Length: > 0 } path) return null;
        // As the game says of one here.
        if (!System.IO.Path.IsPathFullyQualified(path)) throw new ToolException($"'{key}' must be absolute, not '{path}'.");
        var there = $"{Folder}/shots/{Guid.NewGuid():N}";
        var sent = given.DeepClone().AsObject();
        sent[key] = key == "dir" ? there : $"{there}/{System.IO.Path.GetFileName(path)}";
        return new(sent, there, key == "dir" ? path : System.IO.Path.GetDirectoryName(path)!, key, path);
    }

    // The files of a folder there into one here, and the folder there removed. (Set by the tests.)
    public static Func<MacGame, string, string, CancellationToken, Task> Fetch { get; set; } = FetchOverSsh;

    static async Task FetchOverSsh(MacGame mac, string there, string here, CancellationToken ct)
    {
        Directory.CreateDirectory(here);
        var dir = ShQuote(there);
        using var ssh = Process.Start(new ProcessStartInfo(SshExe(), ["-o", "BatchMode=yes", "-o", "ConnectTimeout=15", mac.Host,
            $"cd {dir} && COPYFILE_DISABLE=1 tar -cf - . && cd / && rm -rf {dir}"])
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
        })!;
        ssh.StandardInput.Close();
        var said = ssh.StandardError.ReadToEndAsync(ct);
        try
        {
            using var files = new MemoryStream();
            await ssh.StandardOutput.BaseStream.CopyToAsync(files, ct);
            await ssh.WaitForExitAsync(ct);
            if (ssh.ExitCode != 0) throw new ToolException($"The game on the Mac wrote {there}, but fetching it failed (ssh exit {ssh.ExitCode}): {(await said).Trim()}");
            files.Position = 0;
            TarFile.ExtractToDirectory(files, here, overwriteFiles: true);
        }
        catch (OperationCanceledException)
        {
            try { ssh.Kill(); } catch { }
            throw;
        }
    }
}
