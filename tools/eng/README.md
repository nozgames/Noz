# The start scripts of a game

What a game's `game`, `editor` and `import` do on Windows: build and restore only when something changed, import the assets of a
fresh checkout, hand on what was typed. In here once; a game says in one file what is its own.

## What a game has

`eng/game.env`, a line a word, `#` before a comment, no quotes:

```
# The name in the build's stamps: the driver's Game.Short, in any case
NAME=Sample
# What `game` starts
PROJECT=src/platform/desktop/Sample.Desktop.csproj
# Only if its programs have files inside that no project folder holds
BUILT_IN=artifacts/assets
```

In its root are three scripts, `game.cmd`, `editor.cmd` and `import.cmd`,
each with its own usage as a comment and then:

```
@echo off
setlocal DisableDelayedExpansion
set "here=%~dp0"
"%here%src\noz\tools\eng\game.cmd" %*
```

Without `call`, which would read the arguments a second time; it does not come back, and its exit code is the script's. They need CRLF
(`*.cmd text eol=crlf` in `.gitattributes`). A game that wants a script otherwise keeps its own, and its root `.cmd` calls that. The
build output goes where the game's `Directory.Build.props` puts it: `artifacts/<src|tests|tools|other>/<project>/bin|obj`.

## What is here

| | |
|---|---|
| `game.cmd` | `game [-c Debug] <the game's arguments>`: imports if there are no assets, restores if needed, `dotnet run` |
| `editor.cmd` | `editor [-c Debug] <the editor's>`: builds if needed and starts it on the project; `bake <level> --on mac` is the game's `eng/mac/mac.sh` |
| `import.cmd` | `editor import` |
| `restore-if-needed.ps1` | `<host.csproj> <configuration>`: restores when a project file, a package's version, the configuration or another build made it necessary |
| `build-if-needed.ps1` | the same arguments: restores, then builds when anything the program is made of is newer; the program's path is in the stamp it leaves |
| `build-paths.ps1` | to be dot-sourced by a game's own scripts: `Get-GameRoot`, `Get-GameEnv`, `Get-BuildDir`, `Get-References` |
| `clean.ps1` | deletes the build output and nothing else of `artifacts/` |
| `editor-startup-check.ps1` | the editor's window never stays unanswered over a second while it starts (`docs/EditorStartup.md`) |

An import that fails stops the start and says so; started again, the game runs with the assets it did make.

`dotnet test tools/eng/tests/NoZ.Eng.Tests` runs the scripts as they are in a made-up game's folder, with a `dotnet` that only writes
down what it was asked (Windows only).
