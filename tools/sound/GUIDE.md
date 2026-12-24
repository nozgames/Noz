# Sounds for a game: the guide for agents

For any agent (Claude, Codex, ...) in any project. Use it when the game needs a sound effect, an ambience, a voice or music: this PC has a
library of sounds, indexed and searchable. You can't hear them; the user can.

`sounds` below is the command that printed this, from any folder and shell; `sounds <command> --help` has the rest. The ids are made up.

## 1. Find

Ask for the thing and what it does, then try how it sounds. Two or three wordings before deciding there is nothing.

```
sounds search "wooden door slam"
sounds search "goblin death" --kind voice --max 2
sounds search "dull wet thud" --kind sfx --min 0.2 --max 1.5 --json
sounds search sword --pack castle                # --publisher <name> too; `sounds packs`, `sounds publishers` list them
sounds info 1234                                 # everything about one: text, measures, variations, license files
sounds like 1234 --kind sfx                      # sounds that sound like a result that is nearly right
```

- `--kind sfx|voice|speech|vocal|music|ambience` (voice = speech + vocal: grunts, screams, creatures), `--min`/`--max` seconds,
  `--json` for you to read.
- A result is one set of variations (`Door Slam A..F`): the id is its first take. `info` lists the others with their ids.
- `--tag boomy --tag -roomy` keeps what is clearly so among the results. Good tags: bright / dark, boomy, thin, roomy / dry, tonal; fair: subtle,
  metallic; unproven: punchy, snappy, soft, warm, harsh.
- `found by words` rests on a name, `found by sound` on a model's ear, often wrong on clicks and short hits. A `match` under about 60%
  usually means the library has no such sound under that name.

## 2. Choose without hearing

- `info` first: name, folder, description, length, its tags among its role, and what the user said of it before. Prefer a pack with a license
  file (`licenses`), a lossless file (no `lossy_source`), and for what is heard again and again a set with several takes (`--all-variations`).
- Then look at the candidates beside one the user liked, and check them in their role:

```
sounds look 1234 1240 --against 2001             # one PNG; read it as an image. Layers: a.wav@0.54+b.wav@0.27
sounds check 1234 --variations --role door       # tags as ranks in the role, warnings with evidence; --role "any words" or ids too
```

- In the picture a smear to the right of the hit, and a level that falls slowly, is a room or a tail; steady horizontal lines are notes (it will
  chime); an empty bottom is thin, an empty top dull. All rows share their scales: compare them.
- Look where `check` warns; no warning does not mean it is good, and `hint only` is the model's guess. Neither can judge taste, whether a sound
  fits this thing, whether it tires after 200 plays, or the mix: only the user can.
- For anything prominent (a weapon, a boss, a theme, a UI sound heard all the time), give the user a shortlist of 3 to 5 to hear, with the
  command to run; run it yourself only when they ask:

```
sounds play 1234 1240 2001                       # one after another, 1 s apart; prints each one's number, id and name
sounds play 1234 --variations --gap 0.5          # every take of a set
```

  Use `play` only for this, when the user asks to listen or you offer a shortlist: it plays aloud on their speakers. Ctrl+C stops it.
- When the user says what they think of a sound, keep it: `sounds verdict 1234 "<their words>" --for "dungeon door" --bad` (`--good`, or neither
  when mixed). Only words they really said, word for word: never yours, never a summary, nothing for a sound they passed over; what you know
  besides goes in `--note`. `check` and `info` then show it, for the exported file too.

## 3. Export

`export` writes a game-ready WAV from the library's file (never edit the library, never copy its files):

```
sounds export 1234 --to assets/sound/door_slam.wav --trim --fade 0.25 --fade-in 0.002
sounds export 1234 --to assets/sound/door_slam.wav --all-variations --trim --fade 0.25    # door_slam_01.wav, _02, ...
sounds export 1234 --to assets/sound/ --start 0.05 --end 0.9 --json
```

- Defaults: 44.1 kHz, 16-bit, mono (left and right averaged), peak normalized to 0.95, TPDF dither.
  `--rate <hz>`, `--stereo`, `--bits 24`, `--peak <x>|off`.
- `--start`/`--end <s>` cut, in the source's seconds. `--trim` cuts the silence at both ends (under `--trim-db`, default -60, below
  the sound's peak). `--fade <s>` a raised-cosine fade out, `--fade-in <s>` one in. Short hits: a fade of a third to half the length.
- `--to` ending in `.wav` is the file; anything else is a folder, the name made from the sound's. Takes are numbered `_01`, `_02`, ...
  in the order `info` lists them.
- It never writes over a file without `--replace`.
- Then check what you wrote, all takes at once (and the mix, if the game layers it): clicks, clipping, silence, rumble, uneven takes.
  `sounds check assets/sound/door_slam_*.wav --role door --against 1234`; `--loop` for a loop's seam.
- It prints each file with its length and peak, the pack, its publisher and license file, and a Markdown credits row:

```
| `door_slam.wav` | `SFX\Oak Works\Castle Doors\Big Hall\Oak Door Slam B.flac` | 5–1687 ms (trimmed), mono (channels averaged), fade in 2 ms, fade out 250 ms (raised cosine), peak 0.95 |
```

## 4. Credit it

- Paste the row into the project's credits file, under its pack's heading: add the heading (publisher, pack, its license file) the first
  time. The source path is relative to the library's root, so it stays true when the library moves.
- **Licenses.** Many packs have no license file. Say so in the credits ("no license file in the pack: license not verified") and to the
  user. Never claim a license you haven't read; a license file is only where the terms are.
- `LOSSY_SOURCE` in a row: the library's file was decoded from an mp3 or ogg. Keep the note.

## 5. Adding sounds

When the user has bought a pack and says where it is (a zip, or its unzipped folder; one pack each):

```
sounds add "C:/Downloads/castle_doors.zip" --plan          # what it is taken for, where it would go; changes nothing
sounds add "C:/Downloads/castle_doors.zip" --kind sfx --publisher "Oak Works" --name "Castle Doors"
```

- Read the plan: kind, publisher, pack, and how many of its sounds the library had before. What it can't tell, or has wrong, you give:
  `--kind sfx|ambience|voice|music` (what most of it is), `--publisher` (`sounds publishers` lists the known ones; the shop's page or the license
  says who made it; ask the user, or `Other`), `--name`. Then run the same line without `--plan`.
- It converts, checks, indexes, measures and hears the pack, and ends with a search to try. A big pack takes long: run it in the background.
  Stopped, the same line goes on. The zip stays as it is; nothing in the library is overwritten or removed.
- `left to do: sounds listen`: no graphics memory was free (12 GB). The pack can be found by its names; run that command later.
- A pack in several zips: unzip them into one folder and give that. A rar or 7z: unpack it first. Never copy files into the library yourself.
- Tell the user what came in, whether it has a license file, and what was left out or could not be read.

## 6. Rules

- Never generate a sound in code, not even as a layer: no synthesized tones, noise, pops, reflections or reverb. Every layer is a
  recording. Editing recordings is fine: cut, fade, layer, pitch, filter, loop.
- Put only the sounds the game uses into a project, as exported WAVs: never a whole pack, never the library's own files, never its license or
  readme files. A library is often bought, and its terms allow its sounds in a game, not the files passed on.
- Where sounds go in the project, how they are named, the metadata they need and how they are hooked up and imported: the project's own
  instructions (its `AGENTS.md` / `CLAUDE.md`) decide. Follow them over anything here.
- Report what you chose and why, the credits rows, and whether each pack has a license file. The user may want to hear them: give the
  `sounds play` line.
