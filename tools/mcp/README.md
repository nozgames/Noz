# tools/mcp

What a game's `.mcp.json` starts for each of its servers. A session often begins in a worktree that was made a second ago: the engine is a
submodule the setup is still checking out, and `art`, `design` and the game's `drive` can't start without it. A client that is refused then doesn't
try again, and the session never has the tools. `mcp` needs nothing but Windows: it answers the client at once, starts the server when it can be
started, and passes everything through.

## In a game

1. Copy `mcp.cmd` and `mcp.cs` into the game's own `eng/`, as they are: the same two files for every game. A newer version of the engine's:
   copy them again.
2. In `.mcp.json`, before what stood there, `.\\eng\\mcp.cmd` and the server's name:

```json
{
  "mcpServers": {
    "game": { "type": "stdio", "command": "cmd", "args": ["/d", "/c", ".\\eng\\mcp.cmd", "game", ".\\drive.cmd", "mcp"] },
    "design": { "type": "stdio", "command": "cmd", "args": ["/d", "/c", ".\\eng\\mcp.cmd", "design", ".\\design.cmd", "mcp"] },
    "art": { "type": "stdio", "command": "cmd", "args": ["/d", "/c", ".\\eng\\mcp.cmd", "art", "src\\noz\\tools\\art\\art.cmd", "mcp"] }
  }
}
```

`*.cmd text eol=crlf` has to be in the game's `.gitattributes`.

A test of the game's `.mcp.json` makes a call before it compares the list of tools: the first list may be another worktree's, or hold only
`wait_for_tools`. `design`'s own server has been tried through it in a game and works, like `art` and `drive`.

## What it does

- **It answers at once**: `initialize` and the lists, as the server said them the last time it ran on this PC
  (`%LOCALAPPDATA%\noz\mcp\<name>-*.txt`): in this worktree, else in any of this game, else, for a server that lies in the engine, in any game.
- **The list stays right by itself.** Nobody writes it down. Whenever a server starts, its real list is held against what the client was told and is
  kept for the next time; is it another one, the client gets `notifications/tools/list_changed` and asks again. On a PC where the server never
  ran, the client waits 15 s for the list, then has one tool, `wait_for_tools`, until the others are there.
- **A call that comes too early waits**, and says what for: with `notifications/progress` meanwhile where the client asked for them, and in a line
  before the answer. It is refused with the reason when nobody checks the submodule out for 90 s, when the server failed to start three
  times, or after 10 minutes.
- **It waits for every submodule** of `.gitmodules`: there, and git not at work in it (its `index` is there, no `index.lock`). So it doesn't start a
  server from half an engine when that is moved to another commit either.
- **A server that ends is started again.** What it had not answered goes to the next one when it only reads (`readOnlyHint`); else the caller is told
  that nobody knows how far it came.

## For a server

One started from here finds `NOZ_MCP=1` in its environment. When its own source has become newer, or another build of it lies there, it ends itself
before a call with the **exit code 75**: that says it has begun nothing of what it did not answer. The next one builds itself, gets the call,
and the session goes on with the new tools. `art` does so (`Upkeep.Outdated`), and `drive` when no game or editor runs that would end with it
(`BuildNote.Outdated`).

## Here

`mcp.cs` is compiled by `mcp.cmd` once a version, with the C# 5 compiler that is part of Windows, into `%LOCALAPPDATA%\noz\mcp\bin`.

```
dotnet build tools/mcp/Mcp.slnx
dotnet test tools/mcp/Mcp.slnx --no-build
```

A client that goes while the server is still being built or started ends that, with all it began.

The tests run it as it is, in a made-up game whose engine comes later, before a server that ends when it is told to.
