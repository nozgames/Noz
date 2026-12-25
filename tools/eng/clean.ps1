# Deletes the game's build output (artifacts\src, tests, tools and other: every project's bin and obj) and nothing
# else. Never delete artifacts\ whole: it also holds the imported assets, the shipping builds, scratch art,
# screenshots and the user's notes.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File src\noz\tools\eng\clean.ps1
$ErrorActionPreference = "Stop"
. "$PSScriptRoot\build-paths.ps1"
$artifacts = "$(Get-GameRoot)\artifacts"
foreach ($name in "src", "tests", "tools", "other") {
    $dir = Join-Path $artifacts $name
    if (Test-Path $dir) {
        Remove-Item -Recurse -Force $dir
        Write-Host "removed $dir"
    }
}
