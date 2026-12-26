# NoZ: for every agent

The engine and editor that several games and tools share. `README.md` says what is where and how to
build it, `docs/Overview.md` describes the systems, and each folder's README its own part.

- **No game's name, asset or rule in here.** What only one game needs is that game's; what differs
  between games is a setting with a default.
- **A change here reaches every game.** Don't rename or remove what a game calls without saying so in
  the commit's message, with what a game does instead.
- A new number for a file format (`.level`, `.mesh`, an asset's version) is taken here, never in a
  game: two games that raise the same one would merge without a conflict and read each other wrong.
- C# written like C. No managed allocation per frame while playing. Metres, right-handed, Y up.
  File-scoped namespaces, `Log.*` and never `Console`.
- Every `.hlsl` has a hand-written `.metal` twin: change both.
- Delete what is dead. A doc that a change makes wrong is changed in the same commit.
- `NoZ.Editor.Import` and `NoZ.Editor.MeshTools` reference no editor, and no engine or game project
  references them (`ProjectReferencesTests`).
- What is pushed builds. The test projects run after that, all of them on `main` as it then stands, and what they find is mended
  before anything new. Before a commit: the build and the tests of what it changes, never whole suites. A fix leaves its check behind.
- Heavy work (test suites, large builds, sweeps) goes through `tools/eng/turn`, one line for the whole PC (`tools/eng/README.md`).
