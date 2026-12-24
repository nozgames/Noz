@echo off
rem The design site and its tools. Copied beside a game's design.cmd, which calls it with its folder.
rem   design                   build, start in place of the old one without a window, open the browser
rem   design --no-browser      the same without the browser: agents, after a merge
rem   design --stop            stop it
rem   design --at-login        also start it whenever the user logs in; --not-at-login: no longer
rem   design --lan             also on the home network, for the user's phone, until --no-lan; their word first
rem   design update            take the newest version of the shared part from where this one came from; put back when it does not fit
rem   design mcp               the tools as an MCP server (.mcp.json starts this)
rem DESIGN_SITE: the design site's own folder, when it is not in the game's repository; DESIGN_ROOT is the game's then.
rem   design help              the tools; design <tool> --name value: one of them; also check, shot
setlocal DisableDelayedExpansion
set "option="
if "%~1"=="" set "option=-Browser"
if "%~1"=="--no-browser" set "option=-NoBrowser"
if "%~1"=="--stop" set "option=-Stop"
if "%~1"=="--at-login" set "option=-AtLogin -NoBrowser"
if "%~1"=="--not-at-login" set "option=-NotAtLogin"
if "%~1"=="--lan" set "option=-Lan -NoBrowser"
if "%~1"=="--no-lan" set "option=-NoLan -NoBrowser"
if "%~1"=="update" set "option=-Update"
rem In brackets it is read whole before it runs: an update replaces this file.
if defined option (
  powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0design.ps1" -Root "%DESIGN_ROOT%" -Site "%DESIGN_SITE%" %option%
  exit /b
)
rem The program is a copy, so that no build ever meets a locked file. Its stdin is the caller's (MCP), not PowerShell's.
rem What looks at the game as it is now is built first: check, shot, convert.
set "fresh="
if "%~1"=="check" set "fresh=-Fresh"
if "%~1"=="shot" set "fresh=-Fresh"
if "%~1"=="convert" set "fresh=-Fresh"
set "program="
for /f "usebackq delims=" %%p in (`powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0design.ps1" -Root "%DESIGN_ROOT%" -Site "%DESIGN_SITE%" -Program %fresh% ^<nul`) do set "program=%%p"
if not defined program exit /b 1
"%program%" %*
exit /b %errorlevel%
