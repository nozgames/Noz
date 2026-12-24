# sounds

Search over a sound library on this PC, for people and AI agents: find a sound by words, by how it sounds (an audio model has listened to
them), by another sound it is like, and by measured facts; judge it without hearing it; export it into a game with its credits row.

A tool beside the engine, in Python: no game builds it and nothing in `src/` uses it. It holds no sounds, no index and no model. Those, your own
rules and what you said of sounds are in a data folder of yours, outside this repository. The library is only ever read, but for `add`, which puts new packs beside what is there.

`GUIDE.md` (`sounds guide`) is how an agent in any project finds a sound and puts it into its game.

## Setup

Windows. Search by names needs Python 3.12 and nothing else; the rest needs the environment (step 2), and hearing new sounds an NVIDIA card
with 12 GB of its memory free. On a Mac, `sounds.sh` is untested: no `play`, no search by sound.

1. Make a data folder and name it in `SOUNDS_HOME`. A `sounds.cmd` in it saves setting the variable:

```
@echo off
setlocal
set "SOUNDS_HOME=%~dp0."
"<the engine>\tools\sound\sounds.cmd" %*
```

2. The environment and the model, in the data folder (15 GB; nothing is fetched later):

```
uv venv .venv --python 3.12
uv pip install --python .venv\Scripts\python.exe --only-binary :all: --index https://download.pytorch.org/whl/cu126 torch==2.14.1+cu126 torchvision
uv pip install --python .venv\Scripts\python.exe --only-binary :all: transformers==5.27.1 soundfile==0.14.0 soxr==1.2.0
set HF_HOME=%CD%\data\hf
.venv\Scripts\hf download facebook/pe-av-large --revision 0d24878d4107d64bef49e53602fc34ce6f94f6d8 --include "*.json" --include model.safetensors
```

3. `sounds index --root <the library>`, then `measure`, `traits` and `listen`. Each can be stopped at any time and goes on when run again.
   New packs after that: `sounds add <zip or folder>` for a FLAC library (below); into any other, unzip them yourself and run the four again
   (without `--root`).

### The data folder

| | |
|---|---|
| `data/sounds.db` | The index: one SQLite file. `--db` / `SOUNDS_DB` name another (one index holds one library) |
| `data/adding/` | Packs `add` has not finished, unzipped. Empty but for its lock otherwise |
| `data/hf/` | The model (`HF_HOME` names another place) |
| `.venv/` | The environment (`SOUNDS_PYTHON` names another Python) |
| `verdicts.jsonl`, `verdicts-prints.jsonl` | What you said of sounds. They can't be made again: keep them in a git of your own (`SOUNDS_VERDICTS` names another folder) |
| `rules/vocabulary.txt` | Other words for a searched word, added to the tool's |
| `rules/roles.txt` | Groups to rank in; a role of the same name takes the place of the tool's, new ones come first |
| `rules/pairs.txt` | What `check` asks the model of a role; looked at before the tool's |
| `rules/kinds.txt` | Kinds of packs whose names don't say: `<part of the path, lower case, /> = <kind>`, or `<part> >30 = <kind>` for sounds of 30 s and more. The first line that fits wins. Then `index` |
| `rules/layout.txt` | Where each pack goes in a FLAC library (below) |
| `queries/named.tsv` | For `queries.compare` (below) |
| `guide-local.md` | Printed after the guide: what only holds on this PC, as its command |

All of `rules/` is optional. The tool's own `rules/` hold what is true of anybody's sounds. What you learn from your library, its packs' names or
your verdicts goes into the data folder, never here: this repository is public.

## Use

Every sound is an id, a path or a file name.

| Command | |
|---|---|
| `search <words>` | The best 10 (`--limit`). `--kind sfx\|voice\|speech\|vocal\|music\|ambience` (voice = speech + vocal: grunts, screams, creatures), `--pack` / `--publisher <part of its name>`, `--min` / `--max` seconds, `--variations <n>` named per result, `--tag boomy --tag -roomy`, `--json`, `--words-only` (no model) |
| `like <sound>` | The sounds that sound most like this one, whatever they are called; the same options. Not for music |
| `info <sound>` | Everything about one: format, kind and why, publisher, embedded text, measures, tags, verdicts, the same sound in other packs, variations, license files |
| `export <sound> --to <file.wav\|folder>` | Writes it as a game-ready WAV and prints its Markdown credits row |
| `look <sound> ... [--against <sound> ...] [--out <png>]` | One picture of up to 8 sounds on the same scales |
| `check <sound> ... --role <role> [--against ...]` | Tags within their role, warnings with evidence and what to do, earlier verdicts. `--variations`, `--loop`, `--listen`, `--json` |
| `verdict <sound> ... "<the user's words>"` | Keeps what the user said: `--for <use>`, `--good\|--bad`, `--note`. `verdicts [text]` lists them |
| `play <sound> ...` | Plays them aloud, one after another (`--gap`, `--variations`), for a person to hear a shortlist |
| `guide` | Prints `GUIDE.md` |
| `packs [name]`, `publishers [name]`, `stats [--dropped]` | What the library has |
| `add <zip or folder> ... [--plan]` | Brings newly bought packs into a FLAC library, then does the next line's four for them. `--kind`, `--publisher`, `--name` |
| `index`, `measure`, `traits`, `listen` | Read new and changed files; measure them; measure what the tags are made of; hear them with the model |
| `flac`, `verify`, `relocate` | Make a FLAC library, check it, follow it when it moves (below) |

```
[1234] Oak Door Slam  (sfx, 1.83 s, 4 variations, 94% match, found by words and sound; Castle Doors)
    X:\library\SFX\Oak Works\Castle Doors\Big Hall\Oak Door Slam A.flac
    + Oak Door Slam B.flac | ...
```

One result is one set of variations: the path is the first, the names after `+` are in the same folder. A sound held in several formats, or copied
in another pack, is listed once, with its best file. `94% match`: the result's text lacks some of the words, or has only a related one; under about
60% the library probably has no such sound under that name. `like` says how alike two sounds are, after what all sounds have in common: 75% and
more is close kin, under 40% little. The first search in a while takes about ten seconds (the model loads), the next ones about one.

`export`, in this order: `--start`/`--end` cut; mono, left and right averaged (`--stereo` keeps two); `--rate` (default 44100); `--trim` cuts
the ends under `--trim-db` (default -60) below the sound's own peak; `--fade-in`, `--fade`, raised cosine; `--peak <x>|off` (default 0.95);
`--bits 16|24`, with TPDF dither unless the samples already sit on the output's steps. The same export twice is the same file. It is written
whole or not at all, never over a file without `--replace`.

## Judging without hearing

`look`, `check` and `verdict` also take ids as `1234-1238`, any sound file (`shot_*.wav`), and layers with their gains: `a.wav@0.54+b.wav@0.27`.

**Look** (`look.py`). Each row starts at the sound's first moment, at its own peak, without what is under 40 Hz. Right of the name: seconds it
is heard, `rings` (the level 50 to 150 ms after the start against the first 50 ms), the middle of its spectrum, its lows against the rest, the
share of steady notes, what is under 30 Hz.

**Tags** (`tags.py`). `traits.py` stores raw measures; a tag is the mean rank of one to three of them within a group, worked out when asked, so a
tag can change without measuring again. Each is printed with how far to trust it: good = bright (dark), boomy, thin, roomy (dry), tonal
(chime-like); fair = subtle, metallic; unproven = punchy, snappy, soft, warm, harsh.

**Roles** (`rules/roles.txt`) are the groups: narrow ones, as among "all gunshots" a tag says only which kind of gunshot it is. `--role` also takes
words to search for or ids; a group needs 30 sounds with traits. `search --tag` ranks the results among each other instead, and keeps the upper
third (`-tag` the lower).

**Warnings** (`check.py`; the limits stand at its top). "Rings like a room" is judged only against a role whose sounds stop dead; a role with
`notes = yes` is never chime-like. The `hint only` line ranks the model's leaning between two sentences (`rules/pairs.txt`); files from outside
the library need `--listen` (GPU).

**Verdicts** (`verdicts.py`). A fingerprint (`prints.py`) knows a recording again after cutting, fading, levelling, resampling, mono and some
filtering, not after a change of pitch or speed, nor one under about 0.1 s. Only the user's own words go in, word for word.

**What none of it can tell**: taste, whether a sound fits its thing, whether it tires after 200 plays, how it sits in the mix.

## How it works

1. `index.py` walks the library and `read.py` reads each file's header and embedded text (bext, INFO, iXML, XMP, ID3, Vorbis comments; no
   decoding), `catalogue.py` the csv and xlsx lists some packs ship. Sounds of equal length and format are compared by their data.
2. `arrange.py` builds what is searched out of that: packs, versions of one sound, variations, kinds, cleaned text. It opens no sound, so
   its rules (`words.py`, `rules/kinds.txt`) are cheap to change: they take effect at the next `index`. Ids stay while a file stays where it is.
3. `search.py` looks each word up (FTS5, bm25: name over folder over keywords over description), adds related words at a lower weight, and
   ranks by how many of the words a set has.
4. `measure.py` measures the best file of every sound. Its numbers are shown, not searched.
5. `listen.py` reads a sound for the model (`models.py`), `embed.py` keeps one vector a sound (1 KB) and finds the nearest; `search.py` adds the two
   scores up: a set whose name has all the words beats any found by sound alone, and that beats one with half the words.

The model puts sounds and words in one space, so words find sounds nobody named. It hears one file of every distinct sound except music; of one
over 30 s, six pieces of 10 s spread over it. At a search only its text half is needed, on the CPU: the first search starts a helper (`ear.py`)
that keeps it loaded, listens on 127.0.0.1 only, takes about 1.8 GB of memory, and ends after ten idle minutes.

## A FLAC library

`sounds flac` makes a new library from an old one, which it only reads: `<Kind>\<Publisher>\<Pack>\<the pack's own folders>\<name>.flac`, one
file a sound in each pack, each checked against its source. Kind is SFX, Ambience, Voice or Music; `Unsorted\<name>` holds what is no pack,
`Projects\<name>` DAW projects, copied byte for byte.

1. `flac --plan --target <new>` writes what becomes of every file (`data/flac-plan.txt`) and changes nothing. A pack with no line in
   `rules/layout.txt` (`FX/castledoors = SFX/Oak Works/Castle Doors`) stops it, with a line to add. `--packs <part of a name>` tries a few.
2. `flac --run --target <new>` carries it out in the background. Integer WAVs stay as they are, sample for sample, with their chunks;
   32-bit float becomes 24-bit, scaled down when over full scale (`SCALED`); an mp3, ogg or ADPCM with no lossless form in its pack is decoded and
   marked `LOSSY_SOURCE`; what FLAC can't hold is copied and listed in `data/flac.log`. Licenses, readmes and pictures are copied beside.
3. `flac --repoint --target <new>` backs the index up and moves it to the new library: ids, vectors and measures stay, and `info` finds a sound by
   its old path.
4. `verify`, before the old library is deleted: every file of it is accounted for with a reader of its own, and `data/verify-report.txt`'s
   problems must all be 0. `--fix` makes safety copies of what it doubts.
5. `relocate <old root> <new root>` after the library was moved or renamed: nothing is read again.

### New packs

`sounds add` (`add.py`) takes each zip or folder for one pack and only reads it. It makes an index of the pack alone, and plans and converts it with
the code of `flac` above. What it can't tell of kind, publisher and name it asks for. The files are made in `<library>\.adding`, which `index`
does not look at, and the whole pack is moved to its place by one rename that never goes over another: stopped anywhere, the library has all of
a pack or nothing, and the same command goes on. It needs room for the unzipped pack beside the index, and for the FLAC files on the library's disk.

"Had before" compares samples with the library's sounds of the same length: it finds other bit depths and levels of a recording, not one cut
or resampled. A pack all of whose sounds are there is not added; of any other every sound is, as `index` lists the same take once.

## Changing it

`python -m unittest` from this folder, with the environment's Python (without it most are skipped); they make their own sounds. With
`SOUNDS_HOME` set, `python -m queries` prints the top 5 of every line of `queries/queries.txt` from your index, `python -m queries <words>` of
one query: look at them after changing a rule. `python -m queries.compare 3000` tests audio models on plainly named sounds of your own
(`queries/named.tsv`; it also needs `open_clip_torch==4.3.0` and the weights of CLAP2-L, `Clap2` in `models.py`).

Gaps: a sound named by its maker's number is found by its sound or folder only; one event deep in a long recording can fall between the pieces that
are heard; music is not heard; kinds are rough (`info` says why); `.xls` lists are not read; a float WAV's or an mp3's own chunks are not in its
FLAC, only their text.

## What it uses

Nothing of others is in this folder; the commands above fetch it. The models set no limits of use beyond their license:

| | License |
|---|---|
| PE-AV large, Meta (`facebook/pe-av-large`) | Apache 2.0 |
| CLAP2-L, LAION (`laion/clap2-large-audioxl-s1B`), only for `queries.compare` | Apache 2.0 |
| PyTorch, torchvision | BSD 3-Clause, with parts under others (their LICENSE; the CUDA build has NVIDIA's libraries, under NVIDIA's terms) |
| transformers, huggingface_hub, safetensors | Apache 2.0 |
| NumPy; Pillow; open_clip_torch | BSD 3-Clause; MIT-CMU; MIT |
| soundfile (with libsndfile) | BSD 3-Clause (LGPL 2.1 or later) |
| soxr (with libsoxr) | LGPL 2.1 or later |
