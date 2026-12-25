# A game gets a design site

For the game's own main agent, in one change. TOOL is this folder (`tools/design` of the engine), RELEASE the folder with the newest version (`release.sh`).

1. **The shared part:** make `tools/DesignSite/engine/` with the files of RELEASE (later: `design.cmd update`). Not to be changed there.
2. **The project:** `tools/DesignSite/DesignSite.csproj` is `<Import Project="engine/Design.props" />`, `<TargetFramework>`, and references to the game's own data. No web SDK.
3. **The game's own part:** a class that is a `Game` (`TOOL/src/Design/Game.cs` says what each part is for; `TOOL/sample` is the smallest one) and `return await DesignProgram.Run(args, new MyGame());`.
   - **The areas** are `design/areas.json`: `[{ "id": "tracks", "name": "Tracks", "line": "its line on Home" }]`, in the menu's order. An area's own words are `design/areas/<id>.md`, a page is `design/pages/<id>.md`.
   - **Its numbers** come from its own tables: `Numbers`, `Number`, `MustShow`.
   - **Pages out of the game's tables:** `Things` gives each its id, name, area, kind and parent; `design/pages/<id>.md` is then words without a header. What has a state but no page is `Page: false`. `Tiles` are the numbers at the top of a page; `Body(thing, on)` and `Body(area, on)` give the HTML of the game's own tables and nothing around them: title, state, words, pictures, concepts, todos and For you are the site's. Things are asked for on every request: read the tables again only when their files changed.
   - **Its address:** a `PortBase` that no other game on the PC has.
   - **Its look:** `tools/DesignSite/web/game.css` (and `game.js`), only for what its own tables need. Take the colours and sizes from the variables at the top of `site.css`.
4. **`design.cmd`** at the root: a copy of `TOOL/docs/new-game/design.cmd`.
5. **`.mcp.json`:** `"design": { "type": "stdio", "command": "cmd", "args": ["/d", "/c", ".\\eng\\mcp.cmd", "design", ".\\design.cmd", "mcp"] }`, with the engine's `tools/mcp/mcp.cmd` and `mcp.cs` copied into the game's `eng/`: a session in a worktree just made has the tools too.
6. **`.gitattributes`:** `*.dll` of `tools/DesignSite/engine` as binary; `design/**/*.json text eol=lf`. **`.gitignore`:** `artifacts/`, if it isn't there.
7. **`design.cmd check`** says what is wrong, the game's own checks (`Game.Check`) with it: one command, exit code 1 when there is anything. Look at the pages: `design.cmd shot <address> out.png`.
8. **The guides:** one line in the game's AGENTS.md: use the tools of `design`. They say themselves how.
9. `design.cmd --no-browser` starts it. With the user's word: `--at-login` starts it with the PC, `--lan` puts it on the home network for their phone; whoever is on that network can then answer as they do.

A chat that is open keeps the tools it started with. When it doesn't know a page made since, `design.cmd todo ...` from the shell does.

The answers go to the chat that asked, else to the chat in the main checkout named after the game or its folder.
