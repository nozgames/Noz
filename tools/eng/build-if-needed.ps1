# Builds a host project only when something it is built from changed, for the launchers (editor.cmd): `dotnet run`
# spends about a second on MSBuild's own up-to-date check on every launch, so the launcher checks here (a few hundred
# milliseconds with PowerShell's start) and starts the executable itself. It
#   - restores packages when needed (restore-if-needed.ps1),
#   - builds (`dotnet build --no-restore`) when the stamp (<name>.build.<configuration> in the host's obj folder,
#     build-paths.ps1) is missing, its executable is gone, or anything the build reads is newer than the stamp: every
#     file under the folder of a project in the host's reference graph (but bin\, obj\ and folders of other projects,
#     which are checked as projects of their own when referenced), every such folder (a file added, removed or renamed),
#     each project's project.assets.json (a restore), a Directory.Build.props/.targets, Directory.Packages.props,
#     nuget.config or global.json above them, and for the game's own hosts what is in the folders game.env's BUILT_IN
#     names (assets a game has inside its program),
#   - writes the executable's full path into the stamp, dated when the build started (an edit made during the build is
#     newer, so the next launch builds again).
# Anything newer than the stamp builds, an asset beside the code too: a needless build costs MSBuild's no-op check, a
# missed one would run stale code. Exit code: restore's or build's, or 0.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File build-if-needed.ps1 <host.csproj> <Debug|Release>
#   then run the executable named in artifacts\<top>\<host project>\obj\<name>.build.<configuration>
param(
    [Parameter(Mandatory = $true)][string]$Project,
    [string]$Configuration = "Release"
)
$ErrorActionPreference = "Stop"
. "$PSScriptRoot\build-paths.ps1"

$host_ = (Resolve-Path $Project).Path
$root = Get-GameRoot $host_
$game = Get-GameEnv $root
$projects = Get-References $host_
# One at a time in a working copy (build-paths.ps1): the second then finds nothing left to do.
$turn = Wait-BuildTurn $root
try {
& "$PSScriptRoot\restore-if-needed.ps1" $host_ $Configuration $projects -InTurn
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$stamp = "$(Get-BuildDir $host_ obj)\$($game.NAME.ToLowerInvariant()).build.$Configuration"

function Get-Why {
    if (-not [IO.File]::Exists($stamp)) { return "no build recorded yet" }
    $exe = [IO.File]::ReadAllText($stamp).Trim()
    if (-not $exe -or -not [IO.File]::Exists($exe)) { return "the executable is missing" }
    $since = [IO.File]::GetLastWriteTimeUtc($stamp)

    $files = @($projects | ForEach-Object { "$(Get-BuildDir $_ obj)\project.assets.json" }) +
        @(Get-Above $projects "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props", "nuget.config", "global.json")
    # (A file that is not there has a time long past.)
    foreach ($f in $files) { if ([IO.File]::GetLastWriteTimeUtc($f) -gt $since) { return "$f changed" } }

    foreach ($p in $projects) {
        $dirs = New-Object System.Collections.Stack
        $dirs.Push([IO.DirectoryInfo][IO.Path]::GetDirectoryName($p))
        $first = $true
        while ($dirs.Count -gt 0) {
            $d = $dirs.Pop()
            if (-not $first -and $d.EnumerateFiles("*.csproj").GetEnumerator().MoveNext()) { continue }
            $first = $false
            if ($d.LastWriteTimeUtc -gt $since) { return "$($d.FullName) changed" }
            foreach ($f in $d.EnumerateFiles()) {
                if ($f.LastWriteTimeUtc -gt $since) { return "$($f.FullName) changed" }
            }
            foreach ($s in $d.EnumerateDirectories()) {
                if ($s.Name -ne "bin" -and $s.Name -ne "obj") { $dirs.Push($s) }
            }
        }
    }

    # The engine's own programs have nothing of the game inside.
    $engine = [IO.Path]::GetFullPath("$PSScriptRoot\..\..") + "\"
    if ($game.BUILT_IN -and -not $host_.StartsWith($engine, [StringComparison]::OrdinalIgnoreCase)) {
        foreach ($folder in -split $game.BUILT_IN) {
            $from = [IO.DirectoryInfo]"$root\$folder"
            if (-not $from.Exists) { continue }
            foreach ($f in $from.EnumerateFileSystemInfos("*", [IO.SearchOption]::AllDirectories)) {
                if ($f.LastWriteTimeUtc -gt $since) { return "$($f.FullName) changed" }
            }
        }
    }
}

$why = Get-Why
if (-not $why) { exit 0 }

Write-Host "building ($why)"
$started = [DateTime]::UtcNow
& dotnet build $host_ -c $Configuration --no-restore --nologo -v q -clp:ErrorsOnly
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

# The apphost beside the built assembly.
$target = (& dotnet msbuild $host_ -nologo "-p:Configuration=$Configuration" -getProperty:TargetPath | Out-String).Trim()
if ($LASTEXITCODE -ne 0 -or -not $target) { Write-Error "could not read the build's TargetPath"; exit 1 }
$exe = [IO.Path]::ChangeExtension($target, ".exe")
if (-not (Test-Path $exe)) { Write-Error "no executable at $exe"; exit 1 }
Set-Content -Path $stamp -Value $exe -NoNewline
(Get-Item $stamp).LastWriteTimeUtc = $started
exit 0
} finally { $turn.Dispose() }
