@echo off
setlocal
set "DESIGN_ROOT=%~dp0."
call "%~dp0tools\DesignSite\engine\design.cmd" %*
exit /b %errorlevel%
