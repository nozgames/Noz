@echo off
rem The NoZ editor on a game's project (--project <its root>, so its editor.cfg, not the engine's), built and started
rem from the game's working copy, whatever folder this is called from. The game's own editor.cmd ends with this one,
rem after it has set here=<its root, with the last \> (README.md).
rem -c or --configuration selects Release (the default) or Debug; the first -- ends launcher options.
rem `bake <level> --on mac` goes to the game's eng\mac\mac.sh, if it has one that bakes.
rem Everything else goes to the editor; its exit code is this script's.
setlocal DisableDelayedExpansion
rem shift moves %0 too, so this file's folder is taken before the arguments are read.
set "tools=%~dp0"
rem Without the trailing \ , which would escape the closing quote in the editor's argument.
set "root=%here:~0,-1%"
set "configuration=Release"
rem What goes on is cut out of %* as it was typed (cut-options.cmd): game.cmd says why.
set typed= %* & rem a space at both ends, for its cuts
set "cuts=0"
set "quoted=0"
set "split="
rem The editor's own command (import, bake): the first word that is no option of the launcher's.
set "command="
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
if /i "%command%"=="bake" if /i "%~1"=="--on" goto on
if not defined command set "command=%~1"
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
:on
if /i not "%~2"=="mac" (
    echo Expected mac after --on. 1>&2
    exit /b 2
)
set "on=mac"
shift
shift
goto parse
:remaining
set "split=1"
if not defined command set "command=%~2"
:run
call "%tools%cut-options.cmd"
if not %errorlevel%==0 exit /b 1
if defined on goto mac
set "game_NAME="
for /f "usebackq eol=# tokens=1,* delims==" %%a in ("%here%eng\game.env") do set "game_%%a=%%b"
if not defined game_NAME (
    echo %here%eng\game.env has no NAME=. 1>&2
    exit /b 1
)
rem Built only when its code changed, then started directly (build-if-needed.ps1: `dotnet run` would spend a second on
rem MSBuild's own check every launch). The build records the executable's path in its stamp.
powershell -NoProfile -ExecutionPolicy Bypass -File "%tools%build-if-needed.ps1" "%tools%..\..\src\Hosts\NoZ.Editor.Desktop\NoZ.Editor.Desktop.csproj" %configuration%
rem (Not `if errorlevel 1`: Windows PowerShell and a crash end below zero.)
if not %errorlevel%==0 exit /b %errorlevel%
set "exe="
set /p exe=<"%here%artifacts\src\NoZ.Editor.Desktop\obj\%game_NAME%.build.%configuration%"
if not defined exe (
    echo The editor build recorded no executable. 1>&2
    exit /b 1
)
rem --project goes last: the editor's first word may be a command (import, host, init).
pushd "%here%"
rem The game's imported assets (artifacts\assets, not in git) are made once when the folder is missing (a fresh
rem checkout), before the editor opens the project. The editor's own assets (artifacts\editor\assets) it imports itself
rem when they are missing. artifacts\assets.importing is there while an import is at work, and after one that was cut off
rem (ImportLock.cs): this one waits for it and does what is left.
for %%c in (import host vmc init mesh level) do if /i "%command%"=="%%c" goto launch
if not exist "%here%artifacts\assets\" (
    echo artifacts\assets is missing: importing every asset first.
) else if exist "%here%artifacts\assets.importing" (
    echo artifacts\assets is not finished: an import is at work or was cut off. Importing what is left first.
) else goto launch
"%exe%" import --project "%root%"
if not %errorlevel%==0 (
    if exist "%here%artifacts\assets.importing" (
        echo The import did not finish ^(above^). 1>&2
    ) else echo The import failed ^(above^). Started again, this opens with the assets it did make. 1>&2
    popd
    exit /b 1
)
if not exist "%here%artifacts\assets\" (
    echo The import made no artifacts\assets. 1>&2
    popd
    exit /b 1
)
:launch
"%exe%" %typed% --project "%root%"
set "code=%errorlevel%"
popd
exit /b %code%

rem The bake on the Mac: mac.sh takes the same words. Git Bash, found beside git (never Windows' own bash).
:mac
if not exist "%here%eng\mac\mac.sh" (
    echo --on mac needs the game's eng\mac\mac.sh, and there is none. 1>&2
    exit /b 1
)
set "bash="
for /f "delims=" %%g in ('where git 2^>nul') do if not defined bash if exist "%%~dpg..\bin\bash.exe" set "bash=%%~dpg..\bin\bash.exe"
if not defined bash if exist "%ProgramFiles%\Git\bin\bash.exe" set "bash=%ProgramFiles%\Git\bin\bash.exe"
if not defined bash (
    echo --on mac needs Git Bash, and no git with a bin\bash.exe beside it is on the PATH. 1>&2
    exit /b 1
)
pushd "%here%"
"%bash%" eng/mac/mac.sh%typed%
set "code=%errorlevel%"
popd
exit /b %code%
