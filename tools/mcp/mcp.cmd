@echo off
rem What a game's .mcp.json starts for each of its servers (src\noz\tools\mcp\README.md):
rem   mcp <name> <program> <arguments>       mcp art src\noz\tools\art\art.cmd mcp
rem The first call makes mcp.exe of the mcp.cs beside this, with the compiler that is part of Windows: nothing has to be
rem built or checked out for it. One for each version of that file, whatever worktree or game it lies in.
setlocal DisableDelayedExpansion
set "stamp="
for /f "skip=1 delims=" %%h in ('certutil -hashfile "%~dp0mcp.cs" MD5 ^<nul') do if not defined stamp set "stamp=%%h"
set "stamp=%stamp: =%"
set "bin=%LOCALAPPDATA%\noz\mcp\bin"
set "exe=%bin%\mcp-%stamp%.exe"
if exist "%exe%" goto run
if not exist "%bin%" mkdir "%bin%"
rem Made in a folder of its own: a session starts all its servers at once, and those of one second draw the same numbers.
:draw
set "own=%bin%\new-%RANDOM%%RANDOM%"
mkdir "%own%" 2>nul || goto draw
set "new=%own%\mcp.exe"
"%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /optimize /platform:x64 "/out:%new%" "%~dp0mcp.cs" 1>&2 <nul
if not exist "%new%" exit /b 125
move "%new%" "%exe%" >nul 2>&1 <nul
rd /s /q "%own%" 2>nul
forfiles /p "%bin%" /m *.exe /d -60 /c "cmd /c del @path" >nul 2>&1 <nul
:run
rem (endlocal first: its variables are no business of the program's.)
endlocal & "%exe%" %*
exit /b %errorlevel%
