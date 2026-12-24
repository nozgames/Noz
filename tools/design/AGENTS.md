# Design: for every agent

`README.md` says what this is and where things are.

- **A game's own agent keeps its site:** its pages, answers, numbers and what only that game has. It asks for changes to
  the shared part and never edits its copy (`engine/`).
- **Nothing of a game in here,** not in tests or comments either: no name, number, picture or answer. This is public.
  `sample/` and the tests are made up.
- **Painless for agents:** a regular task is one call that needs no reading beforehand, says everything wrong with it at
  once, changes nothing when it fails, and answers in few words. Several of a kind go in one call.
- **Painless for the user:** they read, type an answer or click, and that is all.
- **The user's word is theirs:** no tool can answer a question or a review; only their page does.
- **A game's content is plain files.** The tools work without the site running.
- **A game's numbers come from its own code**, never typed.
- **No hub:** each game keeps its own site and address. They run without a window.
- A change must not break a game: it is tested, and each game takes a new version when its agent chooses to.
- The simplest thing that works. No Python in what ships. Delete what is dead.
- Site text: plain, short, no names from code.
- What a page uses to show what is one table, `src/Design/Style.cs` (the tool `style`, the page `/style`): change it
  together with `src/Design/web/site.css`.
- After a change in `src/` run `sample\design.cmd check` first: it builds; the other tools run the last build. Look at
  what you changed: `sample\design.cmd shot /for-you out.png [--width 520]`.
