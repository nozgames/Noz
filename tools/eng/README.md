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
| `game.cmd` | `game [-c Debug] <the game's arguments>`: imports if there are no finished assets, restores if needed, `dotnet run` |
| `editor.cmd` | `editor [-c Debug] <the editor's>`: builds if needed and starts it on the project; `bake <level> --on mac` is the game's `eng/mac/mac.sh` |
| `import.cmd` | `editor import` |
| `cut-options.cmd` | what the two above take out of what was typed: `-c`, `--configuration`, `--on mac` and the first `--`. Behind that one nothing is theirs: `game -c Debug -- --a -c Release -- --b` hands on `--a -c Release -- --b` |
| `restore-if-needed.ps1` | `<host.csproj> <configuration>`: restores when a project file, a package's version, the configuration or another build made it necessary |
| `build-if-needed.ps1` | the same arguments: restores, then builds when anything the program is made of is newer; the program's path is in the stamp it leaves |
| `build-paths.ps1` | to be dot-sourced by a game's own scripts: `Get-GameRoot`, `Get-GameEnv`, `Get-BuildDir`, `Get-References`, `Wait-BuildTurn` |
| `clean.ps1` | deletes the build output and nothing else of `artifacts/` |
| `turn`, `turn.cmd`, `turn.cs` | `<program> <arguments>`: heavy work of everybody on the PC, one after the other (below) |
| `editor-startup-check.ps1` | the editor's window never stays unanswered over a second while it starts (`docs/EditorStartup.md`) |

An import that fails stops the start and says so; started again, the game runs with the assets it did make.

**Two at once** in one working copy (a server that starts by itself, the worktree's setup, a person) need nothing from the game:

- One import at a time: the importer holds `artifacts/assets.lock` itself (`docs/EditorStartup.md`, "The command-line import"). The second says whom it
  waits for and does what is left. A lock of the game's own round its `import.cmd` still works and is no longer needed.
- `artifacts/assets.importing` is there while an import is at work and after one that was cut off. `game.cmd` and `editor.cmd` then import first,
  which waits or finishes it. A game's own script that looks for `artifacts/assets` looks for this file too.
- One restore or build at a time: `restore-if-needed.ps1` and `build-if-needed.ps1` hold `artifacts/build-turn.lock`. Not in it: a plain `dotnet build`, the
  drive tool's builds, and the build in `game.cmd`'s `dotnet run`, which waits for one that is at work but is not waited for.

`dotnet test tools/eng/tests/NoZ.Eng.Tests` runs the scripts as they are in a made-up game's folder, with a `dotnet` that only writes
down what it was asked (Windows only).

## Heavy work takes turns: `turn`

One line for the whole PC, whatever project the work is from. What an agent has to know:

1. `turn <program> <arguments>` for whatever is heavy: test suites, builds of several projects, sweeps, films. `src/noz/tools/eng/turn` in Git
   Bash, `turn.cmd` in cmd and PowerShell. It waits, first come first served, and its exit code is the program's.
2. What takes under five minutes, a build of one project: `turn --short <program> <arguments>`. It has places of its own and never stands
   behind a suite; after five minutes it is ended. Where only the project itself has changed since its last build, `dotnet build <project>
   --no-restore --no-dependencies` skips the look at all it stands on, and the others in that line come sooner.
3. A turn ends after 20 minutes, with all it started: exit code 124 and a sentence (`--max <minutes>`). Longer work: several turns, one after the other.
4. What the program leaves running ends with it (servers, a game). What must stay is started outside.
5. `turn status` says who runs and who waits, the next one first: a folder's second job stands behind every other
   folder's first, its third behind their second, and one that is ended while it waits costs its folder nothing; `--as <name>`, or `TURN_AS` in the environment, says who you are.
   It also says whether somebody is at the PC, the free memory, and how long the jobs begun in the last hour waited: the middle one and the longest.
   Killing the turn, its shell or its program is safe at any time: nothing stays, and the line goes on. A turn inside a turn runs straight through.

The arguments arrive as they were typed; only from PowerShell a quote inside a word is written `\"`, as for every `.cmd`. Other exit codes: 127 there
is no such program, 2 wrong use, 125 it could not run or whoever asked is gone. A build in a turn does without the compiler's and MSBuild's servers.

**How much of the PC:** half while somebody is there, all but two cores once nobody has touched key or mouse for ten minutes. Every turn looks once a
second, also at `turn.env`: when somebody comes, what runs has fewer cores and a lower priority at once and none is ended, and no job starts
until fewer run than half the PC has places for; when they leave, what runs may take more. (A program that counted the cores as it began keeps as many
threads.) A game played with a controller only is neither key nor mouse: then `AWAY=100000`. A session without a screen (a service, ssh) counts as somebody there.

**Memory:** while less than 8 GB are free no job starts beside another; the turn says so and waits. When none runs, one starts all the same: else
the line would stand for as long as something else fills the memory.

`%LOCALAPPDATA%\noz\turn.env` is the PC's own, every line of it optional. The numbers are those of a PC with 24 cores; fewer cores, fewer places.

| | somebody there | nobody | |
|---|---|---|---|
| `PLACES=` | 2 | 3 | for what is not short |
| `CORES=` | 4 | 5 | a place |
| `SHORTPLACES=` | 2 | 3 | |
| `SHORTCORES=` | 4 | 7 | of all short places together, which share them |
| `PRIORITY=` | `BelowNormal` | `Normal` | or `Idle` |

A line written there holds for both; `AWAYPLACES=`, `AWAYCORES=` and so on hold while nobody is there and go before it. Also: `AWAY=` minutes until nobody
is there (10; 0: always so), `SPARE=` cores that stay free then (2, under 12 cores 1), `MEMORY=` GB (8, or an eighth of the PC's where that is less; 0: never
waits), `MAX=` and `SHORTMAX=` minutes (20, 5), and for one line with a script that has the same kind of mutexes `NAME=` (theirs without the 0
and 1) and `INSIDE=` (the variable it sets in a turn). Such a script goes before the turns that wait. `NAME`, `INSIDE` and the minutes are read once, as a turn begins.

`%LOCALAPPDATA%\noz\turn\jobs.txt` has a line for each job that had a place, for a week, with tabs between: when it began, project, `short` or nothing, place,
seconds it waited, seconds it ran, exit code. One whose turn was killed has none.

**A game with an older `turn.cs`** stands in the same line: same order, same rounds, same places `0`, `1` and `short`. What it does not do: it reads
`turn.env` once, as it comes, and has half of the PC whoever is there, and keeps those cores and that priority to its end; it knows no second short place, looks at no
memory, starts beyond the half when a place is free, and leaves no line in `jobs.txt`. A newer turn behind it takes a place the older one does not know rather than wait
for it. `turn status` marks it.

For a program that shows the line: `turn status --json`, or the files in `%LOCALAPPDATA%\noz\turn\`, one a job, `<ticket>.waiting.json` or
`.running.json` (both for a moment as its turn begins: the running one counts). Each is whole when it appears, never changes (`round` is the one it came with, `status --json` has the one it is in now), and the system deletes
it when its process ends. So whoever reads one has to share it for deletion (.NET: `FileShare.ReadWrite | FileShare.Delete`; Node does; Python's
`open` can't: `turn status --json`). After a power cut one may stand there whose process, `pid` and `born`, is gone; the next turn deletes it. `rounds.txt` and `waits.txt` are the turns' own. A place is `0`, `1` and on, or `short`, `short1` and on.

`turn.cmd` compiles `turn.cs` once, with the compiler that is part of Windows, into `%LOCALAPPDATA%\noz\turn\bin`: nothing to build or install.

## A Mac, over ssh

`mac/` is for a game that builds and tests on a Mac from a PC (Git Bash here, macOS' own bash there). The game keeps its
`eng/mac/mac.sh` with the words it wants, its publishing among them, and takes from here:

```
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
source "$ROOT/src/noz/tools/eng/mac/common.sh"
case "$1" in
test) source "$MAC_TOOLS/test.sh" ;;               # test <suite|all> [--filter <f>] | test stop | test clean
play) shift; source "$MAC_TOOLS/play.sh" ;;        # play build [Debug|Release] | play clean
```

and in `eng/game.env`:

```
# The Mac: <NAME>_MAC in the environment goes before it
MAC=user@address
# The game's drive program (tools/drive), whose `test` runs the suites there
DRIVE=tools/SampleDrive/SampleDrive.csproj
# Variables that hold there too, beside all <NAME>_* ones
MAC_PASSES=SAMPLE_CORES
```

Everything there is under `~/<name>-work`: a folder for each worktree and kind of work (`test-<worktree>`, `play-<worktree>`), a .NET in
`dotnet`, packages in `nuget`. The game's own `import.sh` in its root makes the assets there.

| | |
|---|---|
| `common.sh` | what the others need of the game and the Mac: `M`, `SSH`, `remote`, `quote`, `beat`, `worktree_there` |
| `lock.sh` | one heavy job at a time, in the order they came: `take_lock "<what>"`, `drop_lock`, `watch_caller` |
| `lock-check.sh` | its check: jobs of made-up projects queue in a temp folder, no Mac, half a minute. The tests run it |
| `send.sh` | `send_tree`: the worktree there, only what changed; `there`: a script that knows that folder; `stop_run` |
| `test.sh`, `test-there.sh` | the suites there at HEAD, or a script of the game's (`script <path> [words]`) |
| `play.sh`, `play-there.sh` | the game of the worktree as it is, built there for `game_start on=mac` |
| `env.sh` | what is started there writes under the work folder only |

**The line:** a job at work holds `~/<name>-work/build.lock`. Every game with this `lock.sh` is in one line, whatever its work folder: a
waiting job has a ticket in its `build.queue`, and all of them are read. A project with a lock but no tickets comes in when it finds the
Mac free. Other projects' locks and processes are only read. `play` takes no turn: a game is no heavy job. A waiting job, and a test
run at work, ends when the call that started it does.
