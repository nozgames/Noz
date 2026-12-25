using System.Diagnostics;
using System.Text;

namespace NoZ.Design;

// What a game's tools/DesignSite runs. Without a command: serve the site (and open the browser,
// unless --no-browser). The tools (Tools.cs), and commands for agents: check, shot.
//   DesignSite [--no-browser] [--port n] [--idle <s>]
//     --root <checkout> --site <folder>    for a site with a folder of its own (SitePaths.Own), as DESIGN_ROOT and DESIGN_SITE say it
//   DesignSite --stay [--port n]          as the launcher starts it: no console, no browser, never stops by itself
//   DesignSite mcp                        the tools as an MCP server
//   DesignSite <tool> [--name value]...   one of them from a shell; help lists them, help <tool> its arguments
//   DesignSite check
//   DesignSite convert                    when a game switches: its old questions, todos and reviews into items
//   DesignSite lan on|off                 what design.cmd --lan and --no-lan run (Lan.cs)
//   DesignSite shot <path-or-url> <out.png> [--width 1280] [--height 2000]
public static class DesignProgram
{
    public static async Task<int> Run(string[] args, Game game)
    {
        Game.Current = game;
        var rest = new List<string>(args);
        foreach (var (name, variable) in new[] { ("--root", "DESIGN_ROOT"), ("--site", "DESIGN_SITE") })
            if (args is ["--stay", ..] && Arguments.Take(rest, name) is { } folder) Environment.SetEnvironmentVariable(variable, folder);
        if (args is ["mcp"]) return await Tools.Serve();
        if (!args.Contains("--stay")) Console.OutputEncoding = new UTF8Encoding(false);
        if (args is ["help"]) { Console.Write(Tools.Help()); return 0; }
        if ((args is ["help", _] ? args[1] : args is [_, "--help"] ? args[0] : null) is { } about && Tools.All.FirstOrDefault(t => t.Name == about) is { } asked) { Console.Write(Tools.Help(asked)); return 0; }
        if (args.Length > 0 && Tools.All.FirstOrDefault(t => t.Name == args[0]) is { } tool) return Tools.Shell(tool, rest.Skip(1).ToList());

        if (args is ["help", ..]) { Console.Error.WriteLine($"No tool {string.Join(' ', args[1..])}: {string.Join(", ", Tools.All.Select(t => t.Name))}"); return 2; }

        SitePaths paths;
        try { paths = SitePaths.Resolve(); }
        catch (InvalidOperationException e) { Console.Error.WriteLine(e.Message); return 2; }
        string? problem = null;
        var portAsked = rest.Contains("--port");
        var port = Arguments.TakeNumber(rest, "--port", paths.DefaultPort, 65535, ref problem);
        var idle = Arguments.TakeNumber(rest, "--idle", 600, 7 * 24 * 3600, ref problem);
        if (problem != null)
        {
            Console.Error.WriteLine(problem);
            return 2;
        }

        if (rest is ["lan", "on" or "off"]) return Lan.Turn(rest[1] == "on", paths, port, Console.Out);
        if (rest is ["check"]) return Check.Run(paths, Console.Out);
        if (rest is ["convert"]) return OldItems.Run(paths, Console.Out);
        if (rest.Count > 0 && rest[0] == "shot") return await Shot.Run(rest.Skip(1).ToList(), paths);

        var stay = rest.Remove("--stay");
        var noBrowser = rest.Remove("--no-browser") || stay;
        // Without a console what it says goes beside the program, where design.ps1 looks for the address.
        if (stay)
        {
            var log = TextWriter.Synchronized(new StreamWriter(Path.Combine(AppContext.BaseDirectory, "site.log")) { AutoFlush = true });
            Console.SetOut(log);
            Console.SetError(log);
        }
        if (rest.Count > 0)
        {
            Console.Error.WriteLine($"Unknown argument '{rest[0]}'. Usage: DesignSite [--no-browser | --stay] [--port n] | mcp | help | <tool> ... | check | convert | shot <path> <out.png>");
            return 2;
        }

        var (at, running, taken) = await Site.Find(paths, portAsked ? port : null);
        if (at == null)
        {
            Console.Error.WriteLine($"{taken} {(portAsked ? "Give another --port." : "None of the next is free either: give one with --port.")}");
            return 1;
        }
        port = at.Value;
        var url = $"http://127.0.0.1:{port}/";
        if (running)
        {
            Console.WriteLine($"The design site is already running: {url}");
            if (!noBrowser) OpenBrowser(url);
            return 0;
        }

        // The site the user reads brings their answers to the agents; a worktree's is for trying a page out.
        var lan = Lan.Of(paths);
        var app = Site.Build(paths, port, paths.Root == paths.Home ? new Orca(paths.Home) : null, lan);
        await app.StartAsync();
        // Before the address, which is what design.ps1 waits for.
        if (taken != null) Console.WriteLine($"{taken} This one, of {paths.Root}, is at {port}.");
        if (lan != null) Console.WriteLine(lan.Say(port));
        Console.WriteLine($"Design site: {url}");
        Console.WriteLine($"Items: {paths.Items}");
        if (stay) Console.WriteLine("Runs until it is stopped.");
        else if (noBrowser)
        {
            Console.WriteLine($"Stops after {idle} s without a request.");
            _ = Site.StopWhenIdle(app, TimeSpan.FromSeconds(idle));
        }
        else
        {
            Console.WriteLine("Ctrl+C stops it.");
            OpenBrowser(url);
        }
        await app.WaitForShutdownAsync();
        return 0;
    }

    static void OpenBrowser(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception e) { Console.Error.WriteLine($"Could not open the browser ({e.Message}): open {url}"); }
    }
}
