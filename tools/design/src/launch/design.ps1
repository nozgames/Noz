# The design site, kept running with no window, and the program its tools run from (design.cmd).
# A build that fails leaves the old site running, or starts the last good copy when there is none.
# Root: the game's checkout. Site: the site's own folder, when it is not in that.
param([string]$Root, [string]$Site, [switch]$Browser, [switch]$NoBrowser, [switch]$Stop, [switch]$AtLogin, [switch]$NotAtLogin, [switch]$Lan, [switch]$NoLan, [switch]$Program, [switch]$Fresh, [switch]$Update, [string]$From)
$ErrorActionPreference = 'Stop'
$Root = [IO.Path]::GetFullPath($Root.TrimEnd('\', '/', '.'))
$Site = if ($Site) { [IO.Path]::GetFullPath($Site.TrimEnd('\', '/')) } else { '' }
$project = if ($Site) { Join-Path $Site 'src' } else { Join-Path $Root 'tools\DesignSite' }
# For the build (Design.props) and the program.
$env:DESIGN_ROOT = $Root
$env:DESIGN_SITE = $Site
$siteToo = if ($Site) { " -Site `"$Site`"" }
# What is started through Windows does not get these.
$where = if ($Site) { " --root `"$Root`" --site `"$Site`"" }
$temp = Join-Path $Root 'artifacts\temp\designsite'
$runs = Join-Path $temp 'run'
$shortcut = Join-Path ([Environment]::GetFolderPath('Startup')) "Design site $(Split-Path -Leaf $Root).lnk"

function Say($text) { [Console]::Error.WriteLine($text) }

# Only the sites this script started, of this checkout; never the tools' servers, which run from the same copies.
function Get-RunningSite { @(Get-CimInstance Win32_Process -Filter "Name='DesignSite.exe'" | Where-Object { $_.ExecutablePath -and $_.ExecutablePath.StartsWith("$runs\", 'OrdinalIgnoreCase') -and $_.CommandLine -like '*--stay*' }) }
function Stop-RunningSite {
    foreach ($site in Get-RunningSite) {
        Stop-Process -Id $site.ProcessId -Force -ErrorAction SilentlyContinue
        Wait-Process -Id $site.ProcessId -Timeout 10 -ErrorAction SilentlyContinue
    }
}

# What a program says, its errors too; whether it went well is its exit code's to say ($LASTEXITCODE). With 'Stop',
# Windows PowerShell takes the first line of a program's errors, a mere warning, for the end.
function Get-Said([scriptblock]$run) { $ErrorActionPreference = 'Continue'; & $run 2>&1 | ForEach-Object { "$_" } }

function Get-LastCopy { Get-ChildItem -Directory $runs -ErrorAction SilentlyContinue | Where-Object { Test-Path (Join-Path $_.FullName 'made') } | Sort-Object Name | Select-Object -Last 1 -ExpandProperty FullName }

# Builds, one at a time, and copies what came out when it is new. $null when it does not build.
function Build-Copy {
    $name = 'Global\design-' + ($project.ToLowerInvariant() -replace '[^a-z0-9]', '-')
    $one = [Threading.Mutex]::new($false, $name)
    try { $null = $one.WaitOne([TimeSpan]::FromMinutes(5)) } catch [Threading.AbandonedMutexException] { }
    try {
        $build = Join-Path $temp 'build'
        $began = Get-Date
        $said = Get-Said { dotnet build (Join-Path $project 'DesignSite.csproj') -c Release -o $build -nologo -v q -m:2 }
        if ($LASTEXITCODE -ne 0) { $said | Select-Object -Last 15 | ForEach-Object { Say $_ }; return $null }
        # What came out, by its programs' times and sizes: the same build makes no new copy.
        $what = (Get-ChildItem -File $build -Filter *.dll | Sort-Object Name | ForEach-Object { "$($_.Name) $($_.Length) $($_.LastWriteTimeUtc.Ticks)" }) -join "`n"
        $last = Get-LastCopy
        if ($last -and (Get-Content -Raw (Join-Path $last 'made')) -eq $what) {
            (Get-Item (Join-Path $last 'made')).LastWriteTime = $began
            return $last
        }
        $copy = Join-Path $runs (Get-Date -Format 'yyyyMMdd-HHmmss-fff')
        New-Item -ItemType Directory -Force $runs | Out-Null
        Copy-Item -Recurse $build $copy
        [IO.File]::WriteAllText((Join-Path $copy 'made'), $what)
        # The older ones go, but for those something runs from: a folder in use can't be renamed.
        Get-ChildItem -Directory $runs | Where-Object { $_.FullName -ne $copy -and $_.CreationTime -lt (Get-Date).AddMinutes(-1) } | ForEach-Object {
            $old = "$($_.FullName).old"
            try { if ($_.Name -notlike '*.old') { Rename-Item $_.FullName $old -ErrorAction Stop } else { $old = $_.FullName }; Remove-Item -Recurse -Force $old -ErrorAction Stop } catch { }
        }
        return $copy
    } finally { $one.ReleaseMutex(); $one.Dispose() }
}

if ($Stop) { Stop-RunningSite; 'The design site is stopped.'; exit 0 }
if ($NotAtLogin) { if (Test-Path $shortcut) { Remove-Item $shortcut }; 'The design site no longer starts at login.'; exit 0 }

if ($Update) {
    $engine = Join-Path $project 'engine'
    # Where the versions are is written in each one (release.sh): from.txt.
    if (-not $From -and (Test-Path (Join-Path $engine 'from.txt'))) { $From = Get-Content (Join-Path $engine 'from.txt') -TotalCount 1 }
    if (-not $From) { Say "$engine\from.txt does not say where the versions are."; exit 1 }
    if (-not (Test-Path (Join-Path $From 'version.txt'))) { Say "No version in $From."; exit 1 }
    $new = (Get-Content (Join-Path $From 'version.txt') -TotalCount 1)
    $had = if (Test-Path (Join-Path $engine 'version.txt')) { Get-Content (Join-Path $engine 'version.txt') -TotalCount 1 }
    if ($new -eq $had) { "The design tools are at $had, the newest."; exit 0 }
    # What check finds before and after: only what is new is the version's.
    function Get-Faults($copy) { @(Get-Said { & (Join-Path $copy 'DesignSite.exe') check } | Where-Object { $_ -like '  *' }) }
    $before = if ($had) { $old = Build-Copy; if ($old) { Get-Faults $old } }
    $kept = "$temp\engine-before"
    if (Test-Path $kept) { Remove-Item -Recurse -Force $kept }
    New-Item -ItemType Directory -Force $temp | Out-Null
    if (Test-Path $engine) { Copy-Item -Recurse $engine $kept; Get-ChildItem $engine | Remove-Item -Recurse -Force } else { New-Item -ItemType Directory $engine | Out-Null }
    Copy-Item (Join-Path $From '*') $engine
    $why = @()
    $copy = Build-Copy
    if (-not $copy) { $why = @('It does not build (above).') }
    elseif ($had) { $why = @(Get-Faults $copy | Where-Object { $before -notcontains $_ }) }
    if ($why.Count -gt 0) {
        Get-ChildItem $engine | Remove-Item -Recurse -Force
        if (Test-Path $kept) { Copy-Item "$kept\*" $engine }
        $null = Build-Copy
        Say "Not updated to ${new}, $(if ($had) { "$had is back" } else { 'nothing was there before' }):"
        $why | Select-Object -First 20 | ForEach-Object { Say $_ }
        exit 1
    }
    "The design tools are at $new now$(if ($had) { ", from $had" }). What is new: $engine\versions.md. $(if (-not $Site) { 'Commit tools/DesignSite/engine; ' })design.cmd --no-browser puts the site at it."
    exit 0
}

if ($Program) {
    if ($Fresh) {
        $copy = Build-Copy
        if (-not $copy) { Say 'It does not build: nothing was looked at.'; exit 1 }
        Join-Path $copy 'DesignSite.exe'
        exit 0
    }
    # The last copy as it is, unless the site's own code is newer. The game's numbers are not looked at here (-Fresh is for that).
    $copy = Get-LastCopy
    if ($copy) {
        $made = (Get-Item (Join-Path $copy 'made')).LastWriteTime
        $newer = Get-ChildItem -Recurse -File $project | Where-Object { $_.LastWriteTime -gt $made -and $_.FullName -notmatch '\\(bin|obj)\\' } | Select-Object -First 1
        if ($newer) { $new = Build-Copy; if ($new) { $copy = $new } else { Say 'The design tools do not build: these are the last that did.' } }
    } else { $copy = Build-Copy }
    if (-not $copy) { Say 'The design tools do not build, and there is no earlier copy.'; exit 1 }
    Join-Path $copy 'DesignSite.exe'
    exit 0
}

# Kept beside the items by the program; the site reads it when it starts, so it starts again below.
if ($Lan -or $NoLan) {
    $copy = Build-Copy
    if (-not $copy) { Say 'It does not build: nothing changed.'; exit 1 }
    & (Join-Path $copy 'DesignSite.exe') lan $(if ($Lan) { 'on' } else { 'off' })
    if ($LASTEXITCODE -ne 0) { exit 1 }
}

if ($AtLogin) {
    # conhost --headless: a console program without a window, not even for a moment.
    $link = (New-Object -ComObject WScript.Shell).CreateShortcut($shortcut)
    $link.TargetPath = "$env:SystemRoot\System32\conhost.exe"
    $link.Arguments = "--headless powershell -NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -Root `"$Root`"$siteToo -NoBrowser"
    $link.WorkingDirectory = $Root
    $link.Save()
    "The design site starts at login: $shortcut"
}

$run = Build-Copy
$built = $null -ne $run
if ($built) { Stop-RunningSite }
else {
    if (Get-RunningSite) { Say 'The design site does not build: the one that runs stays, with the numbers it was built with.'; exit 1 }
    $run = Get-LastCopy
    if (-not $run) { Say 'The design site does not build, and there is no earlier copy to start.'; exit 1 }
    Say 'The design site does not build: starting the last copy that did.'
}

$log = Join-Path $run 'site.log'
if (Test-Path $log) { Remove-Item $log }
# Through WMI and detached: it has no console, and is no child of the terminal or agent that asked,
# so neither can take it along when it closes.
$startup = New-CimInstance -ClassName Win32_ProcessStartup -ClientOnly -Property @{ CreateFlags = [uint32]8 }
$made = Invoke-CimMethod -ClassName Win32_Process -MethodName Create -Arguments @{ CommandLine = "`"$run\DesignSite.exe`" --stay$where"; CurrentDirectory = $Root; ProcessStartupInformation = $startup }
if ($made.ReturnValue -ne 0) { Say "The design site could not be started (Win32_Process.Create: $($made.ReturnValue))."; exit 1 }

# It writes its address when it answers.
$url = $null
foreach ($i in 1..80) {
    Start-Sleep -Milliseconds 250
    $url = if (Test-Path $log) { Select-String -Path $log -Pattern '^Design site: (\S+)' | ForEach-Object { $_.Matches[0].Groups[1].Value } | Select-Object -Last 1 }
    if ($url -or -not (Get-Process -Id $made.ProcessId -ErrorAction SilentlyContinue)) { break }
}
if (-not $url) { Say "The design site did not start. $(if (Test-Path $log) { Get-Content -Raw $log })"; exit 1 }
"Design site: $url (no window; it runs until 'design --stop')"
Select-String -Path $log -Pattern '^On the phone: |^Port \d+ belongs to ' | ForEach-Object { $_.Line }
if (-not $NoBrowser) { Start-Process $url }
exit $(if ($built) { 0 } else { 1 })
