@echo off
rem Runs a game's drive program from a copy of its build. A game's drive.cmd ends with this one, after it has set
rem   DRIVE_HERE      the game's root, with its last backslash
rem   DRIVE_PROJECT   the program's .csproj, from there: tools\GameDrive\GameDrive.csproj
rem and <NAME>_ROOT, the working copy the tools act on (README.md).
rem Every call sees to it that the program is built of today's code (Release, quiet; its csproj imports NoZ.Drive.targets)
rem and runs the copy that leaves in artifacts\temp\<program>\run\<stamp>, so a build never overwrites files a running MCP
rem server holds. The last copy looks for itself (--own-build, UpToDate.cs: nothing is built when nothing has changed);
rem where there is none, or it can't, it is built here. A build that fails is told on stderr (stdin and stdout are MCP's)
rem and the last good copy runs.
setlocal DisableDelayedExpansion
for %%F in ("%DRIVE_HERE%%DRIVE_PROJECT%") do set "name=%%~nF"
set "temp_=%DRIVE_HERE%artifacts\temp"
set "run=%temp_%\%name%\run"
if not exist "%temp_%" mkdir "%temp_%"
set "cur="
if exist "%run%\current" set /p cur=<"%run%\current"
if not defined cur goto build
dotnet "%run%\%cur%\%name%.dll" --own-build "%DRIVE_HERE%%DRIVE_PROJECT%" <nul >nul 2>&1
if "%errorlevel%"=="0" goto run
:build
set "buildlog=%temp_%\drive-build-%RANDOM%%RANDOM%.log"
dotnet build "%DRIVE_HERE%%DRIVE_PROJECT%" -c Release -nologo -v:q <nul >"%buildlog%" 2>&1
if errorlevel 1 (
    type "%buildlog%" 1>&2
    del "%buildlog%" >nul 2>&1
    if not exist "%run%\current" (
        echo drive: building %DRIVE_PROJECT% failed. 1>&2
        exit /b 1
    )
    echo drive: building %DRIVE_PROJECT% failed; running the previous build. 1>&2
) else (
    del "%buildlog%" >nul 2>&1
)
:run
set "cur="
if exist "%run%\current" set /p cur=<"%run%\current"
if not defined cur (
    echo drive: no build of %DRIVE_PROJECT% in %run% 1>&2
    exit /b 1
)
dotnet "%run%\%cur%\%name%.dll" %*
exit /b %errorlevel%
