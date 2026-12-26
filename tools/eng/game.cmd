@echo off
rem A game, built and started from its working copy (dotnet run), with its root as the working directory whatever folder
rem this is called from. The game's own game.cmd ends with this one, after it has set here=<its root, with the last \>;
rem what is started is PROJECT in its eng\game.env (README.md).
rem -c or --configuration selects Release (the default) or Debug; the first -- ends launcher options.
rem Everything else goes to the game; its exit code is this script's.
setlocal DisableDelayedExpansion
rem shift moves %0 too, so this file's folder is taken before the arguments are read.
set "tools=%~dp0"
set "configuration=Release"
rem What goes on is cut out of %* as it was typed (cut-options.cmd): cmd splits %1 and shift at = , and ; as at a space,
rem so `--x a=6,b=3` would arrive as four words. No quotes round the set: the arguments may have their own.
set typed= %* & rem a space at both ends, for its cuts
set "cuts=0"
set "quoted=0"
set "split="
set "on="
:parse
if "%~1"=="" goto run
if /i "%~1"=="-c" goto configuration
if /i "%~1"=="--configuration" goto configuration
if "%~1"=="--" goto remaining
set "word=.%~1"
rem A -- inside quotes ends nothing: it is counted, for the cut to pass over it.
:dashes
if not "%word: -- =%"=="%word%" set /a quoted+=1 & set "word=.%word:* -- =%" & goto dashes
shift
goto parse
:configuration
if /i "%~2"=="Debug" (
    set "configuration=Debug"
) else if /i "%~2"=="Release" (
    set "configuration=Release"
) else (
    echo Expected Debug or Release after -c or --configuration. 1>&2
    exit /b 2
)
set /a cuts+=1
shift
shift
goto parse
:remaining
set "split=1"
:run
call "%tools%cut-options.cmd"
if not %errorlevel%==0 exit /b 1
set "game_PROJECT="
for /f "usebackq eol=# tokens=1,* delims==" %%a in ("%here%eng\game.env") do set "game_%%a=%%b"
if not defined game_PROJECT (
    echo %here%eng\game.env has no PROJECT=, the program to start. 1>&2
    exit /b 1
)
rem The imported assets (artifacts\assets, not in git) are made once when the folder is missing (a fresh checkout);
rem otherwise the game does not import: run import after changing assets. artifacts\assets.importing is there while an
rem import is at work, and after one that was cut off (ImportLock.cs): this one waits for it and does what is left.
set "imported="
:assets
if not exist "%here%artifacts\assets\" (
    echo artifacts\assets is missing: importing every asset first.
) else if exist "%here%artifacts\assets.importing" (
    echo artifacts\assets is not finished: an import is at work or was cut off. Importing what is left first.
) else goto restore
set "imported=1"
call "%here%import.cmd"
rem (Not `if errorlevel 1`: Windows PowerShell and a crash end below zero.)
if not %errorlevel%==0 (
    if exist "%here%artifacts\assets.importing" (
        echo The import did not finish ^(above^). 1>&2
    ) else echo The import failed ^(above^). Started again, the game runs with the assets it did make. 1>&2
    exit /b 1
)
if not exist "%here%artifacts\assets\" (
    echo The import made no artifacts\assets. 1>&2
    exit /b 1
)
:restore
rem Packages are restored only when needed (a project in the game's references never restored, a changed project file or
rem package version, another configuration: restore-if-needed.ps1); the run never restores.
powershell -NoProfile -ExecutionPolicy Bypass -File "%tools%restore-if-needed.ps1" "%here%%game_PROJECT%" %configuration%
if not %errorlevel%==0 exit /b %errorlevel%
rem It may have waited for the build of an import, which is at work now.
if not defined imported if exist "%here%artifacts\assets.importing" goto assets
rem --no-launch-profile: launchSettings.json is Visual Studio's; pushd gives the working directory.
pushd "%here%"
dotnet run --project "%here%%game_PROJECT%" -c %configuration% --no-restore --no-launch-profile -- %typed%
set "code=%errorlevel%"
popd
exit /b %code%
