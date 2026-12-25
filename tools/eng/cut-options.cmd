@echo off
rem For game.cmd and editor.cmd: takes their own options out of what was typed and leaves the rest as it was, quotes,
rem spaces and all. It is called without arguments, for a call would read them a second time; it reads and sets variables:
rem   typed    what was typed, a space at both ends; afterwards what goes on
rem   split    defined: the first -- ends the options. It goes, and what is behind it is not touched
rem   quoted   how many -- stand inside quotes before that one
rem   cuts     how often -c Debug|Release was given
rem   on       mac: --on mac was given
setlocal EnableDelayedExpansion
set "tail="
if not defined split goto options
rem (A dot at its end, so that it is never empty.)
set "tail=!typed!."
for /l %%i in (0,1,%quoted%) do set "tail=!tail:* -- =!"
rem "--" in quotes is no -- to find: everything goes on as it is.
if "!tail!"=="!typed!." (
    set "tail="
    goto options
)
rem How long it is: what is before it, with the space, is the head. The two dashes and a space go, the dot is not in typed.
set "rest=!tail!"
set "length=3"
for %%n in (4096 2048 1024 512 256 128 64 32 16 8 4 2 1) do if not "!rest:~%%n,1!"=="" (
    set /a length+=%%n
    set "rest=!rest:~%%n!"
)
set "typed=!typed:~0,-%length%!"
set "tail=!tail:~0,-1!"
:options
rem Once for each: two in a row share a space, and one pass takes only the first.
for /l %%i in (1,1,%cuts%) do for %%c in ("--configuration Debug" "--configuration Release" "-c Debug" "-c Release") do set "typed=!typed: %%~c = !"
if defined on set "typed=!typed: --on mac = !"
rem Out of the setlocal, which would read a ! in it.
for /f "delims=" %%a in ("!typed!!tail!") do endlocal & set "typed=%%a"
exit /b 0
