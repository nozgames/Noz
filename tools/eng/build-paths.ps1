# What the scripts here know of the game they run for. Dot-sourced by them and by a game's own:
#
#   . "$root\src\noz\tools\eng\build-paths.ps1"
#   $root = Get-GameRoot $somePathInIt     the folder with eng\game.env, there or above
#   (Get-GameEnv $root).NAME               what that file says (README.md)
#   Get-BuildDir <project.csproj> obj      where a project's build output goes: artifacts\<src|tests|tools|other>\<project
#                                          name>\bin|obj, keyed by the top folder it is in, as the game's
#                                          Directory.Build.props has it
#   Get-References <host.csproj>           the host and every project it references, directly or not
#   $turn = Wait-BuildTurn $root           one restore or build at a time in a working copy; $turn.Dispose() ends it

function Get-GameRoot([string]$From = $PSScriptRoot) {
    for ($d = [IO.Path]::GetFullPath($From); $d; $d = [IO.Path]::GetDirectoryName($d)) {
        if ([IO.File]::Exists("$d\eng\game.env")) { return $d.TrimEnd('\') }
    }
    throw "No eng\game.env in or above ${From}: src\noz\tools\eng\README.md says what goes in it."
}

function Get-GameEnv([string]$Root) {
    $all = @{}
    foreach ($line in [IO.File]::ReadAllLines("$Root\eng\game.env")) {
        if ($line -match '^([A-Z_]+)=(.*)$') { $all[$Matches[1]] = $Matches[2].Trim() }
    }
    if (-not $all.NAME) { throw "$Root\eng\game.env has no NAME=" }
    return $all
}

function Get-BuildDir([string]$Project, [string]$Kind) {
    $full = [IO.Path]::GetFullPath($Project)
    if (-not $script:buildRoot -or -not $full.StartsWith("$script:buildRoot\", [StringComparison]::OrdinalIgnoreCase)) { $script:buildRoot = Get-GameRoot $full }
    $top = ($full.Substring($script:buildRoot.Length + 1) -split '\\')[0].ToLowerInvariant()
    if ($top -notin "src", "tests", "tools") { $top = "other" }
    return "$script:buildRoot\artifacts\$top\$([IO.Path]::GetFileNameWithoutExtension($full))\$Kind"
}

function Get-References([string]$Project) {
    $seen = [ordered]@{}
    $queue = New-Object System.Collections.Queue
    $queue.Enqueue((Resolve-Path $Project).Path)
    while ($queue.Count -gt 0) {
        $p = $queue.Dequeue()
        if ($seen.Contains($p)) { continue }
        $seen[$p] = $true
        $dir = [IO.Path]::GetDirectoryName($p)
        foreach ($m in [regex]::Matches([IO.File]::ReadAllText($p), '<ProjectReference\s+Include="([^"]+)"')) {
            $ref = [IO.Path]::GetFullPath([IO.Path]::Combine($dir, $m.Groups[1].Value))
            if ([IO.File]::Exists($ref)) { $queue.Enqueue($ref) }
        }
    }
    return @($seen.Keys)
}

# Two builds at once write the same files in obj. The turn is a file held open, artifacts\build-turn.lock, which the
# system lets go of when this process ends, however it ends. (Not artifacts\temp\build.lock: a game's tools may hold
# that one round a call of these scripts.)
function Wait-BuildTurn([string]$Root) {
    $path = "$Root\artifacts\build-turn.lock"
    New-Item -ItemType Directory -Force "$Root\artifacts" | Out-Null
    $since = [DateTime]::UtcNow
    $said = $false
    while ($true) {
        try {
            # (Others may read it: who has it.)
            $turn = New-Object IO.FileStream $path, "OpenOrCreate", "ReadWrite", "Read"
            $who = [Text.Encoding]::ASCII.GetBytes("process $PID")
            $turn.SetLength(0)
            $turn.Write($who, 0, $who.Length)
            $turn.Flush()
            return $turn
        } catch {
            $e = $_.Exception.GetBaseException()
            # Another has it: a sharing violation. Anything else would not end by waiting.
            if ($e -isnot [IO.IOException] -or ($e.HResult -band 0xFFFF) -ne 32) { throw "Can't build: $path, which keeps two builds apart, can't be opened: $($e.Message)" }
        }
        if (-not $said) {
            $said = $true
            $who = try { (New-Object IO.StreamReader (New-Object IO.FileStream $path, "Open", "Read", "ReadWrite, Delete")).ReadToEnd() } catch { "" }
            Write-Host "waiting for another build in this working copy ($who)"
        }
        if (([DateTime]::UtcNow - $since).TotalMinutes -gt 30) { throw "Can't build: waited 30 minutes for another build in $Root ($who)" }
        Start-Sleep -Milliseconds 100
    }
}

# Every file of these names beside the projects or above them, once.
function Get-Above([string[]]$Projects, [string[]]$Names) {
    $folders = @{}
    foreach ($p in $Projects) {
        for ($d = [IO.Path]::GetDirectoryName($p); $d -and -not $folders.ContainsKey($d); $d = [IO.Path]::GetDirectoryName($d)) {
            $folders[$d] = $true
            foreach ($name in $Names) {
                $f = [IO.Path]::Combine($d, $name)
                if ([IO.File]::Exists($f)) { $f }
            }
        }
    }
}
