//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace NoZ.Drive;

// Starts a process whose stdout and stderr go to a log file and whose stdin is NUL, and which
// inherits no other handle of ours (PROC_THREAD_ATTRIBUTE_HANDLE_LIST). That matters twice: in MCP
// mode our stdout is the protocol channel, and in CLI mode a shell waiting on our stdout would
// otherwise wait for the game to exit too. It also tries to break away from our job object, so a
// game started from a CLI call outlives the shell that ran it.
public static unsafe class Launcher
{
    public static string Quote(string arg)
    {
        if (arg.Length > 0 && arg.IndexOfAny([' ', '\t', '"']) < 0) return arg;
        var sb = new StringBuilder("\"");
        var slashes = 0;
        foreach (var c in arg)
        {
            if (c == '\\') { slashes++; continue; }
            if (c == '"') sb.Append('\\', slashes * 2 + 1).Append('"');
            else sb.Append('\\', slashes).Append(c);
            slashes = 0;
        }
        sb.Append('\\', slashes * 2).Append('"');
        return sb.ToString();
    }

    public static string CommandLine(string exe, IEnumerable<string> args) =>
        string.Join(' ', new[] { Quote(exe) }.Concat(args.Select(Quote)));

    // Returns the started process's id and its start time (UTC ticks, 0 if unreadable).
    public static (int Pid, long StartTicks) Start(string exe, IReadOnlyList<string> args, string workingDirectory, string logPath)
    {
        if (!OperatingSystem.IsWindows())
        {
            using var p = StartElsewhere(exe, args, workingDirectory, logPath);
            return (p.Id, p.StartTime.ToUniversalTime().Ticks);
        }
        var (pid, ticks, handle) = StartWithHandle(exe, args, workingDirectory, logPath);
        CloseHandle(handle);
        return (pid, ticks);
    }

    static (int Pid, long StartTicks, nint Handle) StartWithHandle(string exe, IReadOnlyList<string> args, string workingDirectory, string logPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);

        var sa = new SECURITY_ATTRIBUTES { nLength = sizeof(SECURITY_ATTRIBUTES), bInheritHandle = 1 };
        var log = CreateFileW(logPath, GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, &sa, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, 0);
        if (log == -1) throw new Win32Exception(Marshal.GetLastWin32Error(), $"Can't create log file {logPath}");
        var nul = CreateFileW("NUL", GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE, &sa, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, 0);
        if (nul == -1) { CloseHandle(log); throw new Win32Exception(Marshal.GetLastWin32Error(), "Can't open NUL"); }

        nint attrList = 0;
        try
        {
            nint size = 0;
            InitializeProcThreadAttributeList(0, 1, 0, &size);
            attrList = Marshal.AllocHGlobal(size);
            if (!InitializeProcThreadAttributeList(attrList, 1, 0, &size))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            var handles = stackalloc nint[2] { log, nul };
            if (!UpdateProcThreadAttribute(attrList, 0, PROC_THREAD_ATTRIBUTE_HANDLE_LIST, handles, (nint)(2 * sizeof(nint)), 0, 0))
                throw new Win32Exception(Marshal.GetLastWin32Error());

            var si = new STARTUPINFOEX();
            si.StartupInfo.cb = sizeof(STARTUPINFOEX);
            si.StartupInfo.dwFlags = STARTF_USESTDHANDLES;
            si.StartupInfo.hStdInput = nul;
            si.StartupInfo.hStdOutput = log;
            si.StartupInfo.hStdError = log;
            si.lpAttributeList = attrList;

            var cmd = CommandLine(exe, args);
            const uint baseFlags = EXTENDED_STARTUPINFO_PRESENT | CREATE_NO_WINDOW | CREATE_NEW_PROCESS_GROUP;
            PROCESS_INFORMATION pi;
            if (!TryCreate(cmd, baseFlags | CREATE_BREAKAWAY_FROM_JOB, workingDirectory, &si, &pi))
            {
                var err = Marshal.GetLastWin32Error();
                // Our job may not allow breakaway: start inside it instead.
                if (err != 5 || !TryCreate(cmd, baseFlags, workingDirectory, &si, &pi))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), $"Can't start: {cmd}");
            }

            long ticks = 0;
            try
            {
                using var p = Process.GetProcessById(pi.dwProcessId);
                ticks = p.StartTime.ToUniversalTime().Ticks;
            }
            catch { }
            CloseHandle(pi.hThread);
            return (pi.dwProcessId, ticks, pi.hProcess);
        }
        finally
        {
            if (attrList != 0)
            {
                DeleteProcThreadAttributeList(attrList);
                Marshal.FreeHGlobal(attrList);
            }
            CloseHandle(log);
            CloseHandle(nul);
        }
    }

    static bool TryCreate(string cmd, uint flags, string cwd, STARTUPINFOEX* si, PROCESS_INFORMATION* pi)
    {
        var buf = (cmd + "\0").ToCharArray();
        fixed (char* p = buf)
            return CreateProcessW(null, p, 0, 0, 1, flags, 0, cwd, si, pi);
    }

    // Runs a process to completion with output to `logPath`, returning its exit code (or null on timeout, after killing it).
    public static Task<int?> RunAsync(string exe, IReadOnlyList<string> args, string workingDirectory, string logPath, TimeSpan timeout, CancellationToken ct) =>
        Task.Run(() => Run(exe, args, workingDirectory, logPath, timeout, ct), ct);

    static int? Run(string exe, IReadOnlyList<string> args, string workingDirectory, string logPath, TimeSpan timeout, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) return RunElsewhere(exe, args, workingDirectory, logPath, timeout, ct);
        var (pid, _, handle) = StartWithHandle(exe, args, workingDirectory, logPath);
        using var exited = new ManualResetEvent(false) { SafeWaitHandle = new Microsoft.Win32.SafeHandles.SafeWaitHandle(handle, ownsHandle: true) };
        var deadline = DateTime.UtcNow + timeout;
        while (!exited.WaitOne(100))
        {
            if (ct.IsCancellationRequested || DateTime.UtcNow > deadline)
            {
                try { using var p = Process.GetProcessById(pid); p.Kill(entireProcessTree: true); } catch { }
                ct.ThrowIfCancellationRequested();
                return null;
            }
        }
        uint code;
        return GetExitCodeProcess(handle, &code) ? (int)code : -1;
    }

    // The same off Windows (a Mac's tests, eng/mac/mac.sh test): sh puts the output in the log file itself
    // and then becomes the program, so nothing of ours is inherited and the program outlives us.
    static Process StartElsewhere(string exe, IReadOnlyList<string> args, string workingDirectory, string logPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);
        return Process.Start(new ProcessStartInfo("/bin/sh", ["-c", "log=$1; shift; exec \"$@\" > \"$log\" 2>&1 < /dev/null", "sh", logPath, exe, .. args])
        {
            WorkingDirectory = workingDirectory, UseShellExecute = false,
        })!;
    }

    static int? RunElsewhere(string exe, IReadOnlyList<string> args, string workingDirectory, string logPath, TimeSpan timeout, CancellationToken ct)
    {
        using var p = StartElsewhere(exe, args, workingDirectory, logPath);
        var deadline = DateTime.UtcNow + timeout;
        while (!p.WaitForExit(100))
        {
            if (!ct.IsCancellationRequested && DateTime.UtcNow <= deadline) continue;
            try { p.Kill(entireProcessTree: true); } catch { }
            ct.ThrowIfCancellationRequested();
            return null;
        }
        return p.ExitCode;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetExitCodeProcess(nint h, uint* code);

    const uint GENERIC_READ = 0x80000000, GENERIC_WRITE = 0x40000000;
    const uint FILE_SHARE_READ = 1, FILE_SHARE_WRITE = 2, FILE_SHARE_DELETE = 4;
    const uint CREATE_ALWAYS = 2, OPEN_EXISTING = 3, FILE_ATTRIBUTE_NORMAL = 0x80;
    const uint EXTENDED_STARTUPINFO_PRESENT = 0x00080000, CREATE_NO_WINDOW = 0x08000000;
    const uint CREATE_NEW_PROCESS_GROUP = 0x00000200, CREATE_BREAKAWAY_FROM_JOB = 0x01000000;
    const int STARTF_USESTDHANDLES = 0x100;
    const nint PROC_THREAD_ATTRIBUTE_HANDLE_LIST = 0x20002;

    [StructLayout(LayoutKind.Sequential)]
    struct SECURITY_ATTRIBUTES { public int nLength; public nint lpSecurityDescriptor; public int bInheritHandle; }

    [StructLayout(LayoutKind.Sequential)]
    struct STARTUPINFO
    {
        public int cb;
        public nint lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public nint lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct STARTUPINFOEX { public STARTUPINFO StartupInfo; public nint lpAttributeList; }

    [StructLayout(LayoutKind.Sequential)]
    struct PROCESS_INFORMATION { public nint hProcess, hThread; public int dwProcessId, dwThreadId; }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern nint CreateFileW(string name, uint access, uint share, SECURITY_ATTRIBUTES* sa, uint disposition, uint flags, nint template);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CloseHandle(nint h);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool InitializeProcThreadAttributeList(nint list, int count, int flags, nint* size);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool UpdateProcThreadAttribute(nint list, uint flags, nint attribute, void* value, nint size, nint prev, nint retSize);

    [DllImport("kernel32.dll")]
    static extern void DeleteProcThreadAttributeList(nint list);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CreateProcessW(string? app, char* cmdLine, nint procAttr, nint threadAttr, int inherit, uint flags, nint env, string? cwd, STARTUPINFOEX* si, PROCESS_INFORMATION* pi);
}
