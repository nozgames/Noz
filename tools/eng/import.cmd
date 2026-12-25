@echo off
rem Imports a game's assets into its artifacts\assets (not in git). It is editor.cmd's "import" command: -c or
rem --configuration selects Release (the default) or Debug, -- ends launcher options, everything else goes to the
rem importer. The game's own import.cmd ends with this one, after it has set here=<its root, with the last \>.
setlocal DisableDelayedExpansion
"%~dp0editor.cmd" import %*
