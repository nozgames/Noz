# Design

A living design site for a game, and the tools with which its agents keep it: C# on .NET 11, on Windows. The game's
pages, questions and numbers are the game's; this is the part that every game shares. It has nothing to do with the
engine's code: it is in no solution, and neither the engine nor a game builds it. A game takes a version of it, built.

- **For you** is the page of the person whose game it is: the questions and reviews that wait for them, one line each.
  They answer there, and the answer comes to the chat of the agent that asked. No tool can answer for them.
- **For agents** is the agents' inbox: feedback (the notes left in the game with F11, [Annotate.md](../../docs/Annotate.md)) and todos.
- **The pages** are words in Markdown, with the game's numbers in them from the game's own code, pictures, sounds, concepts,
  and how far each thing is.
- **The tools** are an MCP server, and the same from a shell: `ask`, `review`, `todo`, `link`, `state`, `finish`,
  `remove`, `find`, `style`. `design.cmd help` lists them.

## Where things are

- `src/Design/` the library `NoZ.Design.dll`: the site, the tools, the checks; `web/` its stylesheet and scripts
- `src/launch/` what starts it in a game, without a window: `design.cmd` says what it can do
- `sample/` a made-up game to try things on
- `tests/` `sh tests/run.sh` runs all; with `--drive` also the page, in a hidden browser (Node, and Chrome or Edge)
- `release.sh` makes a version for the games; `docs/versions.md` says what is new in each
- `docs/new-game.md` how a game gets a design site; `docs/own-folder.md` one that lies outside the game's repository

## How an answer reaches the agent

1. A tool that asks notes the caller's chat in Orca, the program the agents run in (`ORCA_AGENT_SESSION_ID`).
2. The answer is kept at once. It goes out 20 seconds after the last one, so that several come as one message.
3. The site runs `orca agent send`. An idle agent starts on it; a busy one gets it after its turn.
4. A chat that is closed: it goes to the one of the game's main checkout. Without Orca, or without such a chat, it is kept,
   and comes with the next call of any agent.

## Versions

`sh release.sh <folder>` tests, builds, tries the version in a made-up game, and puts it in that folder; `--untested`
before the folder leaves out the tests, never the try. To leave the
folder out: `git config design.release <folder>`, once. Without either it is `release/` here. The version says where it
came from (`from.txt`), and `design.cmd update` in a game takes the next one from there.
