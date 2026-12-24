@echo off
rem The sample's design site: see src\launch\design.cmd for what it can do.
setlocal
set "DESIGN_ROOT=%~dp0."
call "%~dp0..\src\launch\design.cmd" %*
exit /b %errorlevel%
