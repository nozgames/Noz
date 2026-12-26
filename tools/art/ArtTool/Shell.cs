//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Who calls from a shell. An agent whose session has these calls as MCP tools is told so, at the top of its answer: each call from a
//  shell starts a program, and its pictures have to be opened by another call.
//
//  Told apart like this: the session is an agent's when its shell has a mark of one in its environment (CLAUDECODE, AI_AGENT,
//  CODEX_*); the agent typed the call itself when the shell right above art.cmd was started with a line that has `art.cmd` in it.
//  A person's shell has no such mark. A script's own run has another program above it (python), or a shell that was started
//  with the script's name. And only where the game's .mcp.json has the server.
//

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace NoZ.Art;

public static class Shell
{
    private static readonly string[] Shells = ["bash", "sh", "zsh", "pwsh", "powershell", "cmd"];

    public sealed record Above(string Name, string Line, DateTime Began);

    // The line to begin with, "" for none. asked: how long the answer itself took.
    public static string Note(string root, TimeSpan asked)
    {
        try
        {
            if (!OperatingSystem.IsWindows()) return "";
            var marks = Environment.GetEnvironmentVariables().Keys.Cast<string>();
            if (!marks.Any(IsAgents) || !HasServer(root)) return "";
            return Of(Ancestors(), DateTime.Now, asked);
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or IOException or FormatException) { return ""; }
    }

    public static bool IsAgents(string variable) => variable is "CLAUDECODE" or "AI_AGENT" || variable.StartsWith("CODEX_", StringComparison.Ordinal);

    private static bool HasServer(string root) => Path.Combine(root, ".mcp.json") is var file && File.Exists(file) && File.ReadAllText(file).Contains("art.cmd", StringComparison.OrdinalIgnoreCase);

    // above: from the nearest on.
    public static string Of(IReadOnlyList<Above> above, DateTime now, TimeSpan asked)
    {
        // An older build of this, and the shell of art.cmd itself.
        var at = 0;
        while (at < above.Count && above[at].Name == "art") at++;
        if (at >= above.Count || above[at].Name != "cmd" || !Calls_(above[at].Line)) return "";
        var began = above[at].Began;
        at++;
        if (at >= above.Count || !Shells.Contains(above[at].Name) || !Calls_(Plain(above[at].Line))) return "";
        var longer = Math.Max((now - began - asked).TotalSeconds, 0);
        return FormattableString.Invariant($"Use the MCP server `art`, whose tools are these calls: from a shell this took {longer:0.0} s longer, and its pictures don't come with the answer.");
    }

    private static bool Calls_(string line) => line.Contains("art.cmd", StringComparison.OrdinalIgnoreCase);

    // What PowerShell was given in letters of its own.
    private static string Plain(string line)
    {
        var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var at = Array.FindIndex(words, w => w.StartsWith("-enc", StringComparison.OrdinalIgnoreCase) || w.Equals("-e", StringComparison.OrdinalIgnoreCase) || w.Equals("-ec", StringComparison.OrdinalIgnoreCase));
        return at >= 0 && at + 1 < words.Length ? Encoding.Unicode.GetString(Convert.FromBase64String(words[at + 1].Trim('"'))) : line;
    }

    // ---- the programs above this one ----

    private static List<Above> Ancestors()
    {
        var all = new List<Above>();
        using var own = Process.GetCurrentProcess();
        var (id, below) = (ParentOf(own), own.StartTime);
        while (all.Count < 6 && id > 0)
        {
            Process process;
            try { process = Process.GetProcessById(id); }
            catch (ArgumentException) { break; }        // it has ended
            using (process)
            {
                if (process.StartTime > below) break;   // another one with its number
                all.Add(new Above(process.ProcessName.ToLowerInvariant(), LineOf(process), process.StartTime));
                (id, below) = (ParentOf(process), process.StartTime);
            }
        }
        return all;
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(nint process, int what, nint into, int size, out int needed);

    private static int ParentOf(Process process)
    {
        var size = nint.Size * 6;
        var into = Marshal.AllocHGlobal(size);
        try { return NtQueryInformationProcess(process.Handle, 0, into, size, out _) == 0 ? (int)Marshal.ReadIntPtr(into, nint.Size * 5) : 0; }
        finally { Marshal.FreeHGlobal(into); }
    }

    private static string LineOf(Process process)
    {
        const int CommandLine = 60;
        _ = NtQueryInformationProcess(process.Handle, CommandLine, 0, 0, out var size);
        if (size <= 0) return "";
        var into = Marshal.AllocHGlobal(size);
        try { return NtQueryInformationProcess(process.Handle, CommandLine, into, size, out _) == 0 ? Marshal.PtrToStringUni(Marshal.ReadIntPtr(into, nint.Size), (ushort)Marshal.ReadInt16(into) / 2) : ""; }
        finally { Marshal.FreeHGlobal(into); }
    }
}
