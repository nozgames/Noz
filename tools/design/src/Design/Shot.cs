using System.Diagnostics;

namespace NoZ.Design;

// A page as a PNG through headless Chrome (else Edge), so an agent looks at what it made:
//   shot <path-or-url> <out.png> [--width 1280] [--height 2000]
// A path is served by this checkout's site: the running one, else one started in this process
// for the shot and stopped after it.
public static class Shot
{
    static readonly string[] Browsers =
    [
        @"C:\Program Files\Google\Chrome\Application\chrome.exe",
        @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
        @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
        @"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
    ];

    public static async Task<int> Run(List<string> args, SitePaths paths)
    {
        string? problem = null;
        var width = Arguments.TakeNumber(args, "--width", 1280, 10_000, ref problem);
        var height = Arguments.TakeNumber(args, "--height", 2000, 10_000, ref problem);
        if (problem != null || args.Count != 2)
        {
            Console.Error.WriteLine(problem ?? "Usage: shot <path-or-url> <out.png> [--width 1280] [--height 2000]");
            return 2;
        }
        var target = UndoShellPath(args[0], DesignData.Load(paths).Areas.Select(a => a.Id));
        var output = Path.GetFullPath(args[1]);
        var browser = Browsers.FirstOrDefault(File.Exists);
        if (browser == null)
        {
            Console.Error.WriteLine("Neither Chrome nor Edge found: " + string.Join(", ", Browsers));
            return 1;
        }

        var external = target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || target.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        // A site of its own on a free port: as this checkout is now, and several can be taken at a time.
        var started = external ? null : Site.Build(paths, 0);
        if (started != null) await started.StartAsync();
        var url = started == null ? target : $"{started.Urls.First()}{(target.StartsWith('/') ? "" : "/")}{target}";
        try
        {
            return await Take(browser, url, output, width, height, paths.Temp);
        }
        finally
        {
            if (started != null)
            {
                await started.StopAsync();
                await started.DisposeAsync();
            }
        }
    }

    static async Task<int> Take(string browser, string url, string output, int width, int height, string temp)
    {
        var asked = url;
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        if (File.Exists(output)) File.Delete(output);
        // A profile of its own: never the user's running browser.
        var profile = Path.Combine(temp, "browser-" + Environment.ProcessId + "-" + DateTime.UtcNow.Ticks);
        Directory.CreateDirectory(profile);
        // No window is narrower than 500: a phone's page is in a frame of its width, and the rest is cut off.
        var phone = width < 500;
        if (phone)
        {
            var frame = Path.Combine(profile, "frame.html");
            File.WriteAllText(frame, $"<!DOCTYPE html><style>html,body{{margin:0;overflow:hidden}}iframe{{border:0;display:block}}</style><iframe width={width} height={height} src=\"{Html.E(url)}\"></iframe>");
            url = new Uri(frame).AbsoluteUri;
        }
        var info = new ProcessStartInfo(browser) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true, CreateNoWindow = true };
        foreach (var a in new[]
        {
            "--headless=new", "--disable-gpu", "--hide-scrollbars", "--no-first-run", "--no-default-browser-check",
            "--disable-extensions", "--disable-sync", "--force-device-scale-factor=1", "--virtual-time-budget=4000",
            "--user-data-dir=" + profile, $"--window-size={Math.Max(width, 500)},{height}", "--screenshot=" + output, url,
        }) info.ArgumentList.Add(a);
        // A phone's scroll bar takes no room.
        if (phone) info.ArgumentList.Insert(0, "--enable-features=OverlayScrollbar");

        if (Environment.GetEnvironmentVariable("DESIGNSITE_SHOT_DEBUG") == "1") Console.Error.WriteLine(browser + " " + string.Join(" ", info.ArgumentList));
        using var process = Process.Start(info)!;
        _ = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            Console.Error.WriteLine("The browser did not finish in 90 s.");
            return 1;
        }
        for (var i = 0; i < 10; i++)
        {
            try { Directory.Delete(profile, recursive: true); break; }
            catch (IOException) { await Task.Delay(300); }
            catch (UnauthorizedAccessException) { await Task.Delay(300); }
        }
        if (!File.Exists(output))
        {
            Console.Error.WriteLine($"No picture written ({Path.GetFileName(browser)} exited {process.ExitCode}):");
            Console.Error.WriteLine(await errors);
            return 1;
        }
        if (phone)
        {
            using var whole = new System.Drawing.Bitmap(new MemoryStream(File.ReadAllBytes(output)));
            using var cut = whole.Clone(new System.Drawing.Rectangle(0, 0, width, Math.Min(height, whole.Height)), whole.PixelFormat);
            cut.Save(output, System.Drawing.Imaging.ImageFormat.Png);
        }
        Console.WriteLine($"{asked} -> {output} ({width}x{height})");
        return 0;
    }

    // Git Bash turns an argument "/play/ball" into "C:/Program Files/Git/play/ball" before a
    // Windows program sees it. A path with a drive letter is taken back to the site's own first
    // folder in it: an area, or one of Routes. ("play/ball", without the slash, is never changed.)
    static readonly string[] Routes = ["for-you", "for-agents", "status", "todos", "review", "style", "items", "concepts", "images", "api", "health", "site.css", "site.js", "items.js"];

    public static string UndoShellPath(string target, IEnumerable<string> areas)
    {
        if (target.Length < 3 || !char.IsAsciiLetter(target[0]) || target[1] != ':' || target[2] is not ('/' or '\\')) return target;
        var parts = target.Replace('\\', '/').Split('/');
        var routes = areas.Concat(Routes).ToList();
        for (var i = 1; i < parts.Length; i++)
            if (routes.Any(r => parts[i].Equals(r, StringComparison.OrdinalIgnoreCase) || parts[i].StartsWith(r + "?", StringComparison.OrdinalIgnoreCase) || r.Contains('.') && parts[i].StartsWith(r, StringComparison.OrdinalIgnoreCase)))
                return "/" + string.Join('/', parts[i..]);
        return target.EndsWith(":/", StringComparison.Ordinal) || parts[^1].Length == 0 ? "/" : target;
    }
}
