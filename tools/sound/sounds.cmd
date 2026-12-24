@echo off
setlocal
set "PYTHONPATH=%~dp0."
rem The environment (README, "Setup") when there is one; search by names needs none.
set "PY=python"
if defined SOUNDS_HOME if exist "%SOUNDS_HOME%\.venv\Scripts\python.exe" set "PY=%SOUNDS_HOME%\.venv\Scripts\python.exe"
if defined SOUNDS_PYTHON set "PY=%SOUNDS_PYTHON%"
"%PY%" -P -m soundsearch %*
