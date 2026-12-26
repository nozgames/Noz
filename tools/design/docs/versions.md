# Versions of the shared part

What is new, and what a game has to do. Newest first. `design.cmd update` in a game takes the newest.

## 0.10.0

- A sound plays among a page's words and in a table's cell: `{{sound <file>}}`, or `{{sound <file> "words"}}` with words
  beside it. The file, a `.wav` or `.ogg`, lies where a page's pictures do. For the sounds as they are and as they would be, a table:

  ```
  | | Now | New |
  |---|---|---|
  | Bump | {{sound play.bump/bump-now.wav}} | {{sound play.bump/bump-new.wav}} |
  ```

  One plays at a time, from its start, as loud as its file is. With the keyboard, left and right go to the one beside it
  and play it. No file is read before it is played. `check` names a file that isn't there or is no sound.
- A sound that starts stops the one before it in reviews too.
- A film on a page starts silent, as before; the loudspeaker in its controls lets it be heard.

To do: nothing. A game that makes a block called `sound` of its own (`Game.Blocks`) keeps it for a line of its own; among words it is
this one now. A site in a folder of its own that uses `.ogg` files adds `*.ogg` to its `.gitignore`, beside `*.wav`.

## 0.9.1

- Two checkouts whose paths gave the same port: the second showed the first one's site and said it was running. Now it
  takes the next free port and says so. The main checkout's port is left to it.

To do: nothing.

## 0.9.0

- The tool's source is in the engine's repository now, `tools/design`. This list begins here.
- `design.cmd update` takes the next version from where this one came from, which `engine/from.txt` says.
- The light bulb of an idea is drawn a little differently.

To do: nothing.
