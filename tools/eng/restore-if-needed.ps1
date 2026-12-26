# Restores a host project's packages only when needed: a restore costs seconds on every run, so the launchers
# (game.cmd, editor.cmd) run with --no-restore once this has restored. It restores when
#   - a project in the host's reference graph has no project.assets.json in its obj folder (a new project), or one
#     newer than the stamp (another build, e.g. `dotnet build` of the solution, restored it),
#   - the host's stamp (<name>.restore in its obj folder, build-paths.ps1) is missing, or was written for another
#     configuration (Release adds a runtime identifier to the assets), or
#   - a project file of the graph, or a Directory.Build.props, Directory.Packages.props or nuget.config above one,
#     is newer than the stamp (references or versions may have changed).
# Otherwise it does nothing (a fraction of a second). Exit code: dotnet restore's, or 0.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File restore-if-needed.ps1 <host.csproj> <Debug|Release>
param(
    [Parameter(Mandatory = $true)][string]$Project,
    [string]$Configuration = "Release",
    # From build-if-needed.ps1, which has them already.
    [string[]]$References,
    # It has the turn, too.
    [switch]$InTurn
)
$ErrorActionPreference = "Stop"
. "$PSScriptRoot\build-paths.ps1"

$host_ = (Resolve-Path $Project).Path
$root = Get-GameRoot $host_
$stamp = "$(Get-BuildDir $host_ obj)\$((Get-GameEnv $root).NAME.ToLowerInvariant()).restore"
if (-not $References) { $References = Get-References $host_ }

function Get-Why {
    if (-not [IO.File]::Exists($stamp)) { return "no restore recorded yet" }
    if ([IO.File]::ReadAllText($stamp).Trim() -ne $Configuration) { return "the last restore was for another configuration" }
    $since = [IO.File]::GetLastWriteTimeUtc($stamp)
    foreach ($p in $References) {
        $assets = "$(Get-BuildDir $p obj)\project.assets.json"
        if (-not [IO.File]::Exists($assets)) { return "$(Split-Path $p -Leaf) has not been restored" }
        # Restored since the stamp by something else (a plain `dotnet build` of the solution restores without the
        # Release runtime identifier): its assets may not fit this one.
        if ([IO.File]::GetLastWriteTimeUtc($assets) -gt $since) { return "$(Split-Path $p -Leaf) was restored by another build" }
    }
    foreach ($f in @($References) + @(Get-Above $References "Directory.Build.props", "Directory.Packages.props", "nuget.config")) {
        if ([IO.File]::GetLastWriteTimeUtc($f) -gt $since) { return "$(Split-Path $f -Leaf) changed" }
    }
}

# One at a time in a working copy (build-paths.ps1).
$turn = if (-not $InTurn) { Wait-BuildTurn $root }
try {
$why = Get-Why
if (-not $why) { exit 0 }

Write-Host "restoring packages ($why)"
& dotnet restore $host_ -p:Configuration=$Configuration --nologo -v q
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
New-Item -ItemType Directory -Force (Split-Path $stamp) | Out-Null
Set-Content -Path $stamp -Value $Configuration -NoNewline
exit 0
} finally { if ($turn) { $turn.Dispose() } }
