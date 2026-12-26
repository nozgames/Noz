@echo off
rem Heavy work takes turns on this PC, whatever project it is from (README.md).
rem   turn [--as <name>] [--max <minutes, 20>] <program> <arguments>
rem   turn --short <program> <arguments>       5 minutes at most, on places of their own
rem   turn status [--json]             who runs and who waits
rem The first call makes turn.exe of turn.cs, with the compiler that is part of Windows.
setlocal DisableDelayedExpansion
for %%f in ("%~dp0turn.cs") do set "stamp=%%~zf-%%~tf"
set "stamp=%stamp:/=%"
set "stamp=%stamp::=%"
set "stamp=%stamp:.=%"
set "stamp=%stamp: =%"
set "bin=%LOCALAPPDATA%\noz\turn\bin"
set "exe=%bin%\turn-%stamp%.exe"
if exist "%exe%" goto run
if not exist "%bin%" mkdir "%bin%"
rem Made under a name of its own: several may be here at once.
set "new=%bin%\new-%RANDOM%%RANDOM%.exe"
"%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /optimize /platform:x64 /r:System.Web.Extensions.dll "/out:%new%" "%~dp0turn.cs" 1>&2 <nul
if not exist "%new%" exit /b 125
move "%new%" "%exe%" >nul 2>&1 <nul
if exist "%new%" del "%new%"
forfiles /p "%bin%" /m *.exe /d -30 /c "cmd /c del @path" >nul 2>&1 <nul
:run
rem (endlocal first: its variables are no business of the program's.)
endlocal & "%exe%" %*
exit /b %errorlevel%
