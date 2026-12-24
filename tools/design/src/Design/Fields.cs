using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NoZ.Design;

// What a call can't do, in words for the caller: nothing was changed.
public sealed class DesignToolException(string message) : Exception(message);

// A call's arguments as JSON (an MCP call's, a shell's, a file's), read forgivingly: one text where a
// list is asked for is a list of one. A name it doesn't know is an error, not ignored.
public sealed class Fields(JsonObject json, string where)
{
    public string Where { get; } = where;
    public bool Has(string key) => json[key] != null;

    public string Text(string key) => json[key] switch
    {
        null => "",
        JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>().Trim(),
        JsonValue v => v.ToJsonString(),
        _ => throw new DesignToolException($"{Where}: {key} is one text"),
    };

    public bool Flag(string key) => Text(key).ToLowerInvariant() switch
    {
        "" or "false" or "0" => false,
        "true" or "1" => true,
        var x => throw new DesignToolException($"{Where}: {key} is true or false, not {x}"),
    };

    public List<JsonNode> List(string key) => json[key] switch
    {
        null => [],
        JsonArray list => [.. list.OfType<JsonNode>()],
        var one => [one],
    };

    public List<string> Texts(string key) => [.. List(key).Select(n => n is JsonValue v ? (v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : v.ToJsonString()).Trim()
        : throw new DesignToolException($"{Where}: {key} is a list of texts")).Where(t => t.Length > 0)];

    // Ids, also as one text with commas: none has one in it.
    public List<string> Ids(string key) => [.. Texts(key).SelectMany(t => t.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))];

    // The names given that aren't any of these.
    public List<string> Others(params string[] known) => [.. json.Select(p => p.Key).Where(k => !known.Contains(k))];
}

// Git on one checkout, for the todos' commit. Its stdin is closed, never the MCP server's own.
public static class Git
{
    public static (int Code, string Out) Run(string root, params string[] args)
    {
        var info = new ProcessStartInfo("git") { WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) info.ArgumentList.Add(a);
        using var p = Process.Start(info)!;
        p.StandardInput.Close();
        var errors = p.StandardError.ReadToEndAsync();
        var text = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode, p.ExitCode == 0 ? text : (text + errors.Result).Trim());
    }

    // The history of a site with a folder of its own: all that changed in it, at every change. Null, or why it is not in it:
    // what was done is done, and goes in with the next.
    public static string? Keep(SitePaths paths, string message)
    {
        if (paths.Own is not { } own || !Directory.Exists(Path.Combine(own, ".git"))) return null;
        try
        {
            using var one = new ItemStore(paths).Adding();
            if (Run(own, "add", "-A") is { Code: not 0 } add) return "Not in the site's git yet: " + add.Out;
            if (Run(own, "diff", "--cached", "--quiet").Code == 0) return null;
            return Run(own, "commit", "-q", "-m", message) is { Code: not 0 } commit ? "Not in the site's git yet: " + commit.Out : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { return "Not in the site's git yet: " + e.Message; }
    }

    // What git says of these paths (files or folders), a line a file ("?? <path>"); a file that is as committed has none.
    public static List<string> Status(string root, IEnumerable<string> paths)
    {
        var (code, text) = Run(root, ["-c", "core.quotepath=off", "status", "--porcelain=v1", "--no-renames", "--untracked-files=all", "--", .. paths]);
        if (code != 0) throw new DesignToolException("git status: " + text);
        return [.. text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 3)];
    }

    // The files under these paths that git has.
    public static List<string> Tracked(string root, IEnumerable<string> paths) =>
        [.. Run(root, ["-c", "core.quotepath=off", "ls-files", "--", .. paths]).Out.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)];

    // Commits just these paths, whatever else is changed or staged. Returns "1a2b3c4 on main".
    public static string Commit(string root, IReadOnlyCollection<string> there, IReadOnlyCollection<string> gone, string message)
    {
        if (there.Count > 0 && Run(root, ["add", "--", .. there]) is { Code: not 0 } add) throw new DesignToolException("git add: " + add.Out);
        if (Run(root, ["commit", "-q", "-m", message, "--", .. there, .. gone]) is { Code: not 0 } commit) throw new DesignToolException("git commit: " + commit.Out);
        var (_, head) = Run(root, "log", "-1", "--format=%h %D");
        var at = head.IndexOf("-> ", StringComparison.Ordinal);
        return head.Split(' ')[0].Trim() + (at < 0 ? "" : " on " + head[(at + 3)..].Split(',')[0].Trim());
    }
}
