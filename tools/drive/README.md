# tools/drive

Drives running games and the editor for agents: build, start, ask, play, look, listen, test. The same tools are an MCP server and a
shell command. A library (`NoZ.Drive`) and a start script; a game that wants it writes a small program of its own on top, and one that
doesn't never builds it. It references nothing of the engine and is in no game's build and not in `NoZ.slnx`: it talks to a game only
over its diagnostics pipe (`src/NoZ.Diagnostics`), so it can build, stop and start the game while it runs itself.

```
dotnet build tools/drive/Drive.slnx
dotnet test tools/drive/Drive.slnx --no-build
```

The tests drive a pretend pipe for a made-up game (`tests/SampleDrive`); nothing is started but `dotnet build` on small made projects
(`UpToDateTests`). No game's name, input or tool goes in here.

## In a game

Three files. The program, `tools/GameDrive/Program.cs` ([`tests/SampleDrive`](tests/SampleDrive/SampleGame.cs) has one of everything):

```csharp
return await Driver.RunAsync(new Game
{
    Name = "Game",
    Project = "src/platform/desktop/Game.Desktop.csproj",
    Solution = "Game.slnx",
    StartArgs = (root, name, a) => name == "host" ? ["--host", $"{root.Port}"] : ["--connect", $"127.0.0.1:{root.Port}"],
    Tools = () => [new ToolDef("hello", "Say hello.", Driver.Schema(Driver.RootProp), [], Hello)],
}, args);
```

Its `.csproj`: an `Exe` with `InvariantGlobalization`, a reference to `src/noz/tools/drive/NoZ.Drive/NoZ.Drive.csproj`, and at its end

```xml
<PropertyGroup><DriveArtifacts>$(MSBuildThisFileDirectory)..\..\artifacts\</DriveArtifacts></PropertyGroup>
<Import Project="..\..\src\noz\tools\drive\NoZ.Drive\NoZ.Drive.targets" />
```

And `drive.cmd` in the game's root, which `.mcp.json` starts through [`tools/mcp`](../mcp/README.md), `cmd /d /c .\eng\mcp.cmd game .\drive.cmd mcp`,
so that a session in a worktree just made has its tools too:

```bat
@echo off
setlocal DisableDelayedExpansion
set "DRIVE_HERE=%~dp0"
set "DRIVE_PROJECT=tools\GameDrive\GameDrive.csproj"
set "GAME_ROOT=%DRIVE_HERE%"
"%DRIVE_HERE%src\noz\tools\drive\run.cmd" %*
```

Everything that differs between games is a property of [`Game`](NoZ.Drive/Game.cs), said there, with a default: the instances beside
`host`, the buttons of `cmd`, how `frame_rate` measures the game, `game_start`'s own options, what is drawn over the picture, the test suites, the docs check's exceptions.
Code of the game's own is called in four places: `StartArgs`, `RefuseInput`, `NoteReplay` and `FrameRate`. The game's tools are its own list of
`ToolDef`; `using static NoZ.Drive.Driver;` gives them what the shared ones use (`Ask`, `Schema`, `Str`, `Num`, `CaptureView`,
`RunEditorSteps`, `Pictures`). Tests of them set `Driver.Game` in a `[ModuleInitializer]`.

The game answers the commands of `src/NoZ.Diagnostics`, and starts with `--diag <pipe>`, `--diag-parent <pid>`, `--diag-idle <s>`, `--diag-fps <n>`, `--name`,
`--log-console`, `--background`, `--mute`, `--latency`, `--jitter` and `--loss`. The picture tools ask its `level` for `name`,
`generation` and `local` with `freecam`, `levelChanges` and a key per overlay, and use its console lines `freecam` and `hud`; the notes
are those its F11 and the editor's write to `artifacts/notes`; `on=mac` runs its `eng/mac/mac.sh play`. A game without one of these has
the tools that need it answer with an error.

## Running copies

`run.cmd` sees to it at each call that the program is of today's code (Release; the last copy looks for itself, `--own-build`, and builds
only when something changed) and runs a copy of what was built,
`artifacts/temp/<program>/run/<stamp>`: a build never overwrites what a running server holds, and the engine's own output is never
held. A build that fails is told and the last good copy runs. Old copies go when nobody runs them. A server that finds a newer copy
says so in its next answer, with the tools it lacks: reconnect. Started through `tools/mcp` it ends itself instead, unless a game or an editor
runs that would end with it, and the next one, built anew, gets the call.

## No build when nothing has changed

`test` and `game_build` leave `dotnet build` out when nothing it reads has changed since its last success, and say `build: up to date`; `run.cmd`
does the same for the program itself. Otherwise the answer says what made it necessary (`because`). `build=on` always builds. They never run
stale code; what can't be told builds (`UpToDate.cs`). Measured on a game of some thousand files: 0.4 s for the whole call, 17 to 22 s with a build:

- A game's own tool that builds a program first calls `UpToDate.BuildAsync(root, project, ["-c", "Release"], false, log, timeout, ct)`, not `dotnet build`:
  in a `turn` that has neither build servers nor many cores, and asking every project whether it changed takes most of the turn.
- During a build a logger (`BuildRecorder.cs`) hears from MSBuild itself which projects, imports, items and properties there were. That makes
  the stamp, `artifacts/temp/drive-build/<target>-<hash>.json`, one for each target and its arguments (the configuration).
- An input is: every project file and import; what is compiled, embedded, copied to the output, an analyzer or a referenced library; `global.json`, `nuget.config`,
  `Directory.*`, response files and `.editorconfig` beside the projects and above, also one that is not there yet; the SDKs installed; the environment's
  variables the projects name; git's HEAD where the SDK writes the commit into the program. A project with a `<Target>` of its own may read
  anything: every file in its folder counts. `bin`, `obj` and the build's own folders never do, nor what the build doesn't read (meshes, texts).
- Each is held against the stamp by path, size, time and content (of files over 64 KB eight pieces spread over them). A new file that a wildcard would take,
  one gone or renamed, and a missing or another build's output count as well.
- The stamp is good only after a build that succeeded, and only if no input changed while it ran.
- MSBuild goes by the time alone. Where that would miss a change (an old time under the same name, an embedded file gone, a build cut off before),
  it is made to compile again.
- Two calls at once on one checkout: the second waits, then looks for itself. A `dotnet build` by hand waits for nobody, but what it leaves is seen.
- A target that runs a program (`Exec`) and names no `Inputs` makes its project build always; `because` names it. Give it `Inputs` and `Outputs`.

`editor_start` builds through `tools/eng/build-if-needed.ps1`, as the game's `editor` does.

## From a shell

`drive help` lists the tools, `drive help <tool>` one's parameters. Words fill them in the order shown; `--key value` or `--key=value`
sets any, a bare `--flag` is true, a list given again appends. Exit code: 0 ok, 1 the tool's error (a `wait` whose condition did not
come), 2 a call it doesn't understand. cmd.exe reads the line first: `|`, `&`, `<` and `>` need quotes; `wait` takes `ge gt le lt eq ne`.
An answer with pictures ends with `look: <png>`: all of them on one sheet, to be read once.

Each worktree has pipes, a UDP port and records of its own. The list of what runs is one for the MCP server and every shell, `%LOCALAPPDATA%\noz\drive\<game>` as
the system names it, whatever `%TEMP%` a shell was given; logs and shots are in `%TEMP%\<game>-mcp`. A game starts muted, in the background, and ends with
the server that started it or after 10 minutes without a question.

**At most 60 frames a second.** A game in the background shares the graphics card with whoever plays on it, so `game_start` holds it to
60, here and on the Mac, whatever the game's own settings say (`--diag-fps`, which `NoZ.Diagnostics` reads, also
without a `--diag` pipe: a script or a test that starts a game by itself gives it `--diag-fps 60`). `game_start --fps 0` takes
the cap off: only for measuring a frame rate (`perf` says `frameCap`). What counts frames, not time, then lasts as long as on a 60 Hz
screen: `cmd --frames 60` a second, and so the `frames` of `sound_take`'s inputs and `query perf --args {"frames":120}`. A film in steps of
its own should not wait: it sets `Graphics.PaceOccluded` off while it runs, as `--moments` does, and the cap doesn't hold it. The kept
editor draws at most 60 between two calls and as before during one.

## Code map

`NoZ.Drive/`: `Cli.cs` the shell and the MCP server; `Game.cs` what a game says; `Driver.cs` the tool list and the game tools;
`Instances.cs` worktrees, records; `DiagClient.cs` the pipe; `Launcher.cs`, `Processes.cs`, `Apps.cs` programs started here;
`UpToDate.cs`, `BuildRecorder.cs` whether a build is needed; `MacGame.cs` a game on the Mac; `RunCopies.cs` old copies; `Pictures.cs` sheets within the size a model is shown.

| Tool | Code | What |
|---|---|---|
| `game_build` | `Driver.cs` | build it unless it is up to date, errors as a list; every asset imported first when there are none, or an import is at work or was cut off |
| `game_start` | `Driver.cs` | start an instance and wait until it answers |
| `game_list` | `Driver.cs` | what runs, of which worktree |
| `game_stop` | `Driver.cs` | ask it to quit, kill it when it doesn't |
| `query` | `Driver.cs` | any command of the game, its JSON back |
| `cmd` | `Driver.cs` | hold player inputs for some frames, a picture right after if asked |
| `exec` | `Driver.cs` | a console line |
| `screenshot` | `Driver.cs` | the drawn frame |
| `wait` | `Driver.cs` | ask until a value in the answer is what it should be |
| `picture` | `Driver.cs` | picture files on one sheet, or a part of one |
| `notes` | `Driver.Notes.cs` | the user's F11 notes: list, read, mark done |
| `note_shot` | `Driver.Notes.cs` | a note's view in the running game |
| `note_review` | `Driver.NoteReview.cs` | all open notes of a level again, before and after, as a page |
| `note_export` | `Driver.NoteExport.cs` | that page to send to somebody |
| `camera_sheet` | `Driver.CameraSheet.cs` | up to 12 stills from cameras, or of a motion |
| `sound_take` | `Driver.SoundTake.cs` | record the mixer while inputs play, check the sounds' order |
| `editor_start` | `Driver.Editor.cs` | the editor, kept running in the background |
| `editor_exec` | `Driver.Editor.cs` | its steps (`src/NoZ.Editor/Automation/EditorAutomation.cs`), answers and shots back |
| `editor_screenshot` | `Driver.Editor.cs` | its window |
| `editor_stop` | `Driver.Editor.cs` | end it, and what changed in the worktree meanwhile |
| `level_check` | `Driver.Editor.cs` | the open level: its checks and pictures of them |
| `level_seams` | `Driver.Editor.cs` | faces in the same place |
| `level_support` | `Driver.Editor.cs` | what stands on nothing |
| `level_shots` | `Driver.Editor.cs` | where a shot stops in the air |
| `level_clearance` | `Driver.Editor.cs` | room between surfaces |
| `frame_rate` | `Driver.FrameRate.cs` | how fast a game draws and what a part of its picture costs, for a game that says how (`Game.FrameRate`: what is run every time, the parts by name) |
| `test` | `Driver.Test.cs` | a suite to its end, built first unless up to date, failures with their place; one cut off tells what it had |
| `docs` | `Driver.Docs.cs`, `Docs.cs` | the docs' links, citations, index and generated parts; what may be stale |
