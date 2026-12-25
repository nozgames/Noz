# The editor's start must never leave its window unanswered ("Not Responding", a window that
# can't be moved or closed): this starts the editor on this project a few times (built first, as
# editor.cmd does; in the background, no focus taken) and fails when its window went longer than
# -MaxGapMs without reading its messages, from the moment it exists until the editor's startup
# timeline ends (StartupTimeline: 10 s after the first interactive frame).
#
# Two measures, both must pass:
#   - outside: a thread here sends the window WM_NULL every 20 ms and times each answer (the
#     longest wait is the longest the window went unanswered, as the system sees it),
#   - inside: the editor's own "Startup: ... done, longest pump gap N ms" line.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File src\noz\tools\eng\editor-startup-check.ps1 [-Configuration Debug|Release] [-Runs 3] [-MaxGapMs 1000]
#
# Each run's timeline (window shown, first frame, first interactive frame, long steps, gaps) is
# printed; -LogDir keeps each run's whole log. Exit code: 0 when every run passed, 1 otherwise.
param(
    [string]$Configuration = "Release",
    [int]$Runs = 3,
    [int]$MaxGapMs = 1000,
    [string]$LogDir = ""
)
$ErrorActionPreference = "Stop"
. "$PSScriptRoot\build-paths.ps1"
$root = Get-GameRoot
$project = [IO.Path]::GetFullPath("$PSScriptRoot\..\..\src\Hosts\NoZ.Editor.Desktop\NoZ.Editor.Desktop.csproj")

& (Join-Path $PSScriptRoot "build-if-needed.ps1") $project $Configuration
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
$exe = (Get-Content (Join-Path (Get-BuildDir $project obj) "$((Get-GameEnv $root).NAME.ToLowerInvariant()).build.$Configuration") -Raw).Trim()

Add-Type -TypeDefinition @"
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

public sealed class EditorPinger
{
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeoutW(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint ms, out IntPtr result);

    readonly uint _pid;
    readonly Stopwatch _clock;
    volatile bool _stop;
    Thread _thread;
    public long WindowAt = -1;
    public long LongestMs;
    public long LongestAt = -1;
    public readonly List<string> Gaps = new List<string>();

    public EditorPinger(int pid, Stopwatch clock) { _pid = (uint)pid; _clock = clock; }
    public void Start() { _thread = new Thread(Run) { IsBackground = true }; _thread.Start(); }
    public void Stop() { _stop = true; if (_thread != null) _thread.Join(15000); }

    IntPtr Find()
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, l) =>
        {
            uint p; GetWindowThreadProcessId(h, out p);
            if (p != _pid) return true;
            var sb = new StringBuilder(64); GetClassNameW(h, sb, 64);
            if (sb.ToString() == "NoZWindow") { found = h; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    void Run()
    {
        var window = IntPtr.Zero;
        while (!_stop)
        {
            if (window == IntPtr.Zero)
            {
                window = Find();
                if (window == IntPtr.Zero) { Thread.Sleep(5); continue; }
                WindowAt = _clock.ElapsedMilliseconds;
            }
            var sent = _clock.ElapsedMilliseconds;
            IntPtr result;
            // SMTO_NORMAL, 10 s: the wait is how long the window took to read its messages.
            var ok = SendMessageTimeoutW(window, 0, IntPtr.Zero, IntPtr.Zero, 0, 10000, out result) != IntPtr.Zero;
            var waited = _clock.ElapsedMilliseconds - sent;
            if (!ok && !_stop) waited = Math.Max(waited, 10000);
            if (_stop) break;
            if (waited > LongestMs) { LongestMs = waited; LongestAt = sent; }
            if (waited >= 150) lock (Gaps) Gaps.Add(sent + ".." + (sent + waited) + " ms: unanswered " + waited + " ms");
            Thread.Sleep(20);
        }
    }
}
"@

$manifest = Join-Path $root "src/game/GameAssets.cs"
$manifestBefore = if (Test-Path $manifest) { [System.IO.File]::ReadAllBytes($manifest) } else { $null }

$failed = 0
for ($run = 1; $run -le $Runs; $run++) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo $exe
    # --quit-after counts from the first interactive frame: past the timeline's end (10 s).
    $psi.Arguments = "--project `"$root`" --background --log-console --quit-after 12"
    $psi.WorkingDirectory = $root
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $clock = [System.Diagnostics.Stopwatch]::StartNew()
    $process = [System.Diagnostics.Process]::Start($psi)
    $pinger = New-Object EditorPinger $process.Id, $clock
    $pinger.Start()
    $stderr = $process.StandardError.ReadToEndAsync()
    $lines = New-Object System.Collections.Generic.List[string]
    $internal = -1
    while ($null -ne ($line = $process.StandardOutput.ReadLine())) {
        $lines.Add($line)
        if ($line -match "Startup: .* done, longest pump gap (\d+) ms") {
            $internal = [int]$Matches[1]
            # The rest is the quit: the window going away is no hang.
            $pinger.Stop()
        }
    }
    $process.WaitForExit()
    $pinger.Stop()
    $null = $stderr.Result

    $ok = $process.ExitCode -eq 0 -and $internal -ge 0 -and $internal -le $MaxGapMs -and $pinger.LongestMs -le $MaxGapMs
    if (-not $ok) { $failed++ }
    "run {0}: {1}; window after {2} ms, longest unanswered {3} ms (outside) / {4} ms (inside), limit {5} ms, exit {6}" -f `
        $run, $(if ($ok) { "ok" } else { "FAILED" }), $pinger.WindowAt, $pinger.LongestMs, $internal, $MaxGapMs, $process.ExitCode
    foreach ($g in $pinger.Gaps) { "    $g" }
    foreach ($l in $lines) { if ($l -match "Startup: \+\d+ ms (window shown|first frame|first interactive frame|done)|Editor: project loaded|unread for") { "    $l" } }
    if ($internal -lt 0) { "    (no 'Startup: ... done' line: the editor ended before its startup timeline did)" }
    if ($LogDir) {
        New-Item -ItemType Directory -Force $LogDir | Out-Null
        $lines | Set-Content (Join-Path $LogDir ("editor-startup-{0}.log" -f $run))
    }
}

# An editor run may rewrite the project's generated manifest: put back as it was before the check.
if ($manifestBefore -ne $null -and -not [System.Linq.Enumerable]::SequenceEqual([byte[]]$manifestBefore, [System.IO.File]::ReadAllBytes($manifest))) {
    [System.IO.File]::WriteAllBytes($manifest, $manifestBefore)
}

if ($failed -gt 0) { "$failed of $Runs run(s) went over $MaxGapMs ms"; exit 1 }
"all $Runs run(s) under $MaxGapMs ms"
exit 0
