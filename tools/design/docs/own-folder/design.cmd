@echo off
rem The design site is in a folder of its own, out of this repository: all its checkouts share it.
setlocal
set "DESIGN_ROOT=%~dp0."
set "DESIGN_SITE=FOLDER"
call "%DESIGN_SITE%\src\engine\design.cmd" %*
exit /b %errorlevel%
