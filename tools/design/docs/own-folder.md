# A design site in a folder of its own

Out of the game's repository, one for all its checkouts, when the user wants the site for themselves alone and the game's repository small. Its history is a git of its own, on their PC only. FOLDER is where it lies, TOOL this folder (`tools/design` of the engine). In the game stay `design.cmd`, the line in `.mcp.json`, and a sentence in AGENTS.md that says where the site is.

```
FOLDER\
  src\        the site's program: the game's part, engine\, the shared part (design.cmd update), and appsettings.json, its settings
  tests\      its tests
  content\    what is read: areas.json, areas\, pages\, items\, state.json, concepts.json, the game's own lists
  wwwroot\    what is served as it is: images\<id>\, concepts\<topic>\, items\<id>\ (pictures of questions and reviews), game.css, game.js
  artifacts\  what is built, in no git; nothing is built into src or tests
  art\        only where a game has them: originals that the site can't show and the game does not build from (models\, store\)
```

These and nothing else, beside the git files and `Directory.Build.props`: no old or safety folders left behind.

| In the game's repository | In FOLDER |
|---|---|
| `tools/DesignSite/` | `src/` |
| `tools/DesignSite/web/game.css`, `game.js` | `wwwroot/` |
| `tests/DesignSite.Tests/` | `tests/` |
| `design/images/`, `design/concepts/` | `wwwroot/images/`, `wwwroot/concepts/` |
| everything else in `design/` | `content/` |
| `art/concepts/` | `wwwroot/concepts/` |
| `art/models/` | `art/models/`, with what says which model became what |
| `artifacts/design/items/` | `wwwroot/items/` |
| `artifacts/design/lan` | nothing: `design.cmd --lan` sets it in `src/appsettings.json` |

A thing's `concepts.json` stays beside its pictures (`wwwroot/images/<id>/`), that of `/concepts` is `content/concepts.json`. Addresses are the same: `/images/...`, `/concepts/...`, `/items/...`.

## Moving there

For the game's own main agent, in the main checkout, at a moment that suits its workers.

1. `design.cmd update`, `design.cmd check` clean, everything committed. Pages, pictures and site code on **unmerged branches** come in first, from every worktree, uncommitted ones too: there is no waiting place in the new folder. Tell the workers before and after. Then `design.cmd --stop`.
2. **Copy, don't move,** by the table (without `bin`, `obj`). No Git LFS pointers: `git lfs pull --include="design/**" --exclude=""` first, also where `.lfsconfig` leaves some out; `git lfs ls-files` marks what is still a pointer with `-`. The rules in `.gitattributes` go last, after the comparison. The `taken.json` among the items' pictures come along: they say which answers the agents have had.
3. **The site's code:** `Path.Combine(root, "design", ...)` is wrong there: `paths.Images`, `paths.Design`, `DesignData.Load(paths)`; `Picture` and `About` can take the `SitePaths` for it. `paths.Called(file)` gives a file's name as the site says it. Texts that say `design/pages/...` follow.
   **The project's references** go through the game's folder: `<ProjectReference Include="$(GameFolder)\src\data\MyGame.Data.csproj" />`. The launcher sets it to the checkout that calls. Tests of the site's code: the same, run with `DESIGN_ROOT` and `DESIGN_SITE` set, and a `TargetFramework` of their own if they had the game's.
4. **Its git:** `TOOL/docs/own-folder/gitignore` as FOLDER's `.gitignore`, a `.gitattributes` with `* text=auto eol=lf`, `*.cmd text eol=crlf` and `*.dll binary`, and `TOOL/docs/own-folder/Directory.Build.props` as it is; `git init -b main`, add, commit. No remote. From then on every tool's change and every `check` commits what changed, pages written by hand too; `commit=true` is not needed.
5. **The game's `design.cmd`:** `TOOL/docs/own-folder/design.cmd`, with FOLDER in it.
6. `design.cmd convert` once, before the site starts: it puts what the `taken.json` say with the answers, and they are gone. Then `design.cmd check`, `design.cmd --no-browser`, `design.cmd --lan` if it was on the phone, `design.cmd --at-login` if it did (the shortcut still names the old place). The address and the port stay. Look at it on the phone too.
7. **Compare** every file with its copy, byte by byte, but for what 3 and 6 changed. Only then remove them from the repository, in a commit of their own. `artifacts/design` is in no git: it goes last.

8. **The rest of the game:** tools, scripts, tests and the solution that name the old places (`git grep -E "design/|DesignSite"`), old paths inside pages, `.gitignore`, `.gitattributes`, `.lfsconfig`. One section in AGENTS.md: where the site is, what each folder holds, that agents write there directly, from worktrees too.
9. Merge `main` into the open worktrees. Each open chat reconnects its `design` tools (`/mcp`): the user does that, so tell them which.

**The game's git history stays as it is.** Taking the pictures out of it rewrites it and needs a force push: only with the user's word for that very game. It frees nothing of what is in Git LFS: GitHub keeps those files until the repository is deleted and made anew.

## What is different then

- **A call looks at the game of its checkout.** From a worktree the pages are the same ones, the numbers are the worktree's. So a page may name what the main checkout has not yet: the user sees "can't be shown" at that place, `check` names it and does not count it.
- **A page is seen by the user as soon as it is written.** What is not decided stays in the agents' notes, as before.
- **Two agents on one page:** read it just before you change it; `git log -p` in FOLDER has what was there.
- **Pictures, films, sounds and models have no history, and are on this PC only:** give a new one a new name, and keep the old file when you write over one. A sound to be compared with the one before it needs both files.
- `design.cmd update` changes FOLDER, so all checkouts at once.
