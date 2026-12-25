@echo off
rem The art tool on the game in whose folder it is started: art guide says what it does.
rem Built the first time into <engine>\.noz\art\app\<n>, which git ignores; from then on it builds
rem itself again when its source is newer (ArtTool\Upkeep.cs), each time into a folder of its own, so
rem that one still running holds nothing up.
setlocal
set "app=%~dp0..\..\.noz\art\app"
set "n="
if exist "%app%\app.txt" set /p n=<"%app%\app.txt"
if defined n if exist "%app%\%n%\art.exe" goto run
set "n=1"
set /a half=NUMBER_OF_PROCESSORS/2
if not exist "%app%\1" mkdir "%app%\1"
echo built from the source as it was when this was written> "%app%\1\built.txt"
rem An MCP client waits half a minute for its first answer, less than this build takes. Where tools\mcp starts this, that answers.
if "%~1"=="mcp" if not defined NOZ_MCP powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0greet.ps1"
echo building the art tool, once 1>&2
set "NOZ_BUILD=art"
dotnet build "%~dp0ArtTool\ArtTool.csproj" -c Release -v q -nologo -clp:NoSummary -m:%half% -o "%app%\1" 1>&2 <nul || exit /b 1
>"%app%\app.txt" echo 1
:run
"%app%\%n%\art.exe" %*
exit /b %errorlevel%
