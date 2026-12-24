# The vector sprite format (`.sprite`)

A `.sprite` file is a vector sprite written as text: [KDL 2](https://kdl.dev) read and written by
the engine's own KDL library (`src/NoZ.Engine/Kdl`), in the same style as the native mesh
(`MeshFormat.md`). It is meant to be read and edited by people and agents as easily as by the
editor: one anchor per line, colours as hex, paths and groups by name, a stable order, and errors
with the file, line and column. The editor (`SpriteDocument` and its subclasses, through
`SpriteFile` in `src/NoZ.Editor.Import/Sprites/`) edits it and the import rasterizes it into the atlas
(`artifacts/assets/sprite/<name>` + `artifacts/assets/atlas/...`); the `.sprite.meta` beside it holds the import
settings (`[sprite] constrained_size`, `ppu`, ...) as before.

Conventions: sprite units (one unit = the project's `pixels_per_unit` pixels, or the `.meta`'s
`[sprite] ppu`), **Y down**, (0, 0) is the sprite's pivot.

## Example

```kdl
version 1
edges top=4 left=8 bottom=4 right=8
path hole {
    operation subtract
    fill "#FFFFFF"
    contour {
        a 0.03663446 0.2407227
        a 0.07138899 0.1967324 0.002076747
        a 0.0003825693 0.1061122
    }
}
path fill {
    fill "#FFFFFF"
    contour {
        a -0.3120117 0.4246413
        a -0.3056332 0.4189453
        a -0.2842688 0.4189453 0.001749244
    }
    contour {
        a -0.004882812 -0.1293212 -0.005890762
        a -0.02509455 -0.1690268
        a -0.02666184 -0.1768409
    }
}
group "Layer 1" {
    visible #false
    path {
        translate 0.01 0
        rotate 12.5
        fill "#FF000080"
        stroke "#000000" width=2
        strokejoin miter
        contour open=#true {
            a 0 0
            a 0.25 0
        }
    }
}
```

## Nodes

The top level, in this order (the editor writes them so; a reader takes them in any order):

| Node | Meaning |
|------|---------|
| `version 1` | The format version, first. A file without it is refused (``file(1,1): error: a sprite file starts with `version 1` ``). A newer version than the reader knows is refused (`file(1,1): this file is version 2; this reader knows up to version 1`). |
| `type generated` | A generated (AI image) sprite; left out for a vector sprite. The editor picks the document class from it. |
| `edges top=<t> left=<l> bottom=<b> right=<r>` | Nine-slice edges in pixels; left out when all are 0. |
| `skeleton <name>` | The skeleton the sprite is attached to. |
| `bone <name>` | The bone it is attached to. |
| `sort <name>` | Its sort order (an `editor.cfg` sort order name). |
| `animated` | The sprite is animated: each top-level path or group is a frame. |
| `path [<name>] { ... }` | A filled path (below). |
| `group <name> { ... }` | A group of paths and groups (below). |
| `generate { ... }` | A generated sprite's generation settings (below). |

Paths and groups draw in file order, the last first: a path composites over what comes after
it, and a `subtract` path cuts what is below it (after it in the file).

### `path`

The name is optional (`path { ... }` for none). Children, each left out when it has its default:

| Node | Meaning |
|------|---------|
| `hold <n>` | Frames this frame is held for, after the first (animated sprites). |
| `visible #false` | Hidden: not drawn or exported. |
| `locked #true` | Locked in the editor. |
| `translate x y` | The path's transform: a move, |
| `rotate <degrees>` | a rotation about its bounds' centre, |
| `scale x y` | and a scale about its bounds' centre. |
| `operation subtract\|clip` | `subtract` cuts its shape out of the paths below it; `clip` clips what is below it to its shape. Default `normal`. |
| `fill "#RRGGBB"` / `fill "#RRGGBBAA"` | The fill colour, hex, alpha last (left out = opaque). Always written. |
| `stroke "#RRGGBB[AA]" width=<px>` | An outline: colour and width in pixels (0..255); left out when there is none. |
| `strokejoin miter\|bevel` | The outline's corners; default `round`. |
| `contour [open=#true] { a ... }` | One outline of the path. A path has one or more; every contour of a path fills (the editor unions them, non-zero, each made counter-clockwise), so holes are separate `subtract` paths. `open=#true`: an open curve (a stroke, not a fill). |
| `a x y [curve]` | An anchor of a contour. A segment runs from each anchor to the next (the last back to the first in a closed contour). `curve` bends the segment that starts here into the quadratic whose control point is the chord's midpoint pushed `curve` units along the chord's left normal (-dy, dx)/len; no value (0) is a straight edge. |

### `group`

A name, then children: `hold`, `visible`, `locked`, `bone <name>`, `sort <name>` (as above),
then its paths and groups in order.

### `generate`

| Node | Meaning |
|------|---------|
| `prompt "<text>"` | The prompt. |
| `prompt_neg "<text>"` | The negative prompt. |
| `seed "<seed>"` | The seed, as a string. |
| `style <name>` | The generation style (`.genstyle` asset). |

The image itself is the companion `<name>.png` beside the `.sprite`.

### Numbers

Every number is a plain decimal (never an exponent), written as the shortest text that reads
back to the same float (`0.03663446`, `-2`, `0`): a value read from the file writes back as it
was read, so a file loaded and saved unchanged is the same bytes, and the export doesn't change.
A rotation is the shortest decimal of degrees that turns back into exactly the same radians the
editor holds (`45` stays `45`). Comments (`//`, `/* */`, `/-` to skip a node) are allowed when
hand-editing; the editor doesn't keep them when it saves (yet). Line ends (LF or CRLF) are kept.

## Warnings, not failures

Text that isn't KDL, or doesn't start with `version 1`, loads nothing and is an error at
`file(line,col)`. Anything else the reader
can carry on past is reported with its line and column in the editor log and skipped, and the rest
of the sprite loads: a node or property the format doesn't know (a warning), a value of the wrong
kind (`fill "white"`, an anchor with one number, `a 1 0 "curvy"`), an unknown operation or stroke
join (errors, that item skipped). Saving a file that loaded with errors writes what was read, so
fix the text first.

## Writing sprites from tools

A game's `tools/MeshConvert` (`MeshConvert icon`, `Icon/SpriteWriter.cs`, for
A game's HUD icons) traces a white glyph PNG and writes this format the way the editor does
(floats as the shortest float32 text), so an editor load and save changes nothing;
`MeshConvert sprite-render` reads it to rasterize a preview.
