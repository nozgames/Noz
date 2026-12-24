# The native level format (`.level`)

A `.level` file is a level written as text: [KDL 2](https://kdl.dev), read and written by the
engine's own KDL library (`src/NoZ.Engine/Kdl`). It places named things (kit pieces, props,
entities) instead of holding geometry, so people, agents and the native level editor can read,
diff and edit it line by line. It is the editor's only level source: the editor imports it
(`LevelDocument`) into the runtime `Level3D` asset (`artifacts/assets/level/<name>`) through
`LevelBuilder.BuildCollectionRules` (collision kinds, shot mesh, shadow chunks, entities, baked
navmesh).

Conventions: metres, **Y up**, right-handed, world space. `yaw` is degrees counter-clockwise seen
from above, 0 facing -Z (a Blender Z rotation is the same angle); multiples of 90 compose exactly.
Names are unique in the file (groups included).

## Example

```kdl
version 1
environment {
    sky_horizon 0.98 0.68 0.5
    fog_start 22
    tonemap hue
    sun_direction 0.6436 -0.6691 -0.3716
    sun_intensity 1.05
}
group kit {
    mesh arch_1 asset=stone_arch { position -7.5 0 -16 }
    mesh wall_e0 asset=wall_4 { position 10.25 0 8; yaw 90 }
    mesh rubble_1 asset=rubble_a collide=#false { position 14.2 -0.08 14.6; yaw 90 }
}
group collision locked=#true {
    clip clip_ceiling kind=clip { position 0 13.25 0; size 42 0.5 44 }
}
entity barrel_1 asset=barrel { position 3 0 -3; scale 1.5; props fuse_ms=1500 }
marker room type=cube { position 0 5 0; size 20 5 21; props enemies=32 mix=guard:50,digger:12 }
marker spawn_player_1 type=arrows { position -3 0 8; size 0.5 0.5 0.5 }
light lamp_arcade_1 { position -7.5 2.2 -19.5; color 1 0.72 0.42; radius 6; intensity 0.9; flicker 0.1 }
```

## Nodes

Top level: `version 1`, at most one `environment`, then objects and groups in any order.

| Node | Arguments and properties | Children |
|------|--------------------------|----------|
| `group <name>` | `locked=#true` (an editor hint) | objects and groups |
| `mesh <name>` | `asset=<static .mesh>` (required), `collide=#false` | `position`, `yaw` or `rotation`, `scale`, `props` |
| `entity <name>` | `asset=<entity asset>` (required) | `position`, `yaw` or `rotation`, `scale`, `props` |
| `clip <name>` | `kind=solid\|clip\|playerclip\|monsterclip\|slideclip` (required) | `position` (the box's centre), `yaw` or `rotation`, `size x y z` (edge lengths) |
| `marker <name>` | `type=<empty display type>` (default `plain_axes`: `arrows`, `cube`, `sphere`, ...) | `position`, `yaw` or `rotation`, `size x y z` (half extents, default 1), `props` |
| `light <name>` | | `position`, `color r g b` (1 1 1), `radius m` (6), `intensity x` (1), `flicker 0..1` (0) |

- `position x y z`; `yaw deg`; `rotation x y z`: XYZ Euler degrees in engine axes (X first), only
  for a tilted object (a `rotation` beside a `yaw` wins, with a warning); `scale s` or
  `scale x y z`.
- `props k=v ...`: custom properties, numbers, strings or booleans. A mesh's go to every node of
  its piece that doesn't set them (`noshadow`, `noshot`, game tags); an entity's override its asset's `[entity_properties]`; a marker's are its
  `key=value` properties (`LevelMarker.Properties`).

**`mesh`** places a piece: `asset` names a static `.mesh` (docs/MeshFormat.md; kept out of
the export with `export = false` when it is only a piece). The file is one piece (there is no
`piece=` picking one out of a file: an old file's `piece` is an ignored property), its face groups
the piece's nodes named `<part>@<name>`: drawn parts render (with their `noshot`, `noshadow` and
emission), `collision` parts collide by their kind, `both` parts do both, `shot` parts only stop
shots, and its `lights` are the piece's lamps (MeshFormat.md "Parts: collision, shots, emission").
`collide=#false` leaves the piece's collision out (a render-only placement: a prop whose footing
other collision gives). A rigged mesh is no piece (an entity is). The level re-imports when the
`.mesh`, its variant parent or its palette changes. A room's own geometry that is not a kit piece
goes in a mesh of its own beside it (for example: `<room>_local.mesh`, placed once at the origin).

**`entity`** places an entity asset: a mesh asset whose `.meta` has `[entity]` (kind, boxes,
default properties). It is the level's `LevelEntity`. Its boxes are cut out of the navmesh as areas
of their own, unless its properties say `nav=none`.

**`clip`** is a box of collision of its kind: the importer makes its 12 triangles.
A `slideclip` lies on a top nobody is to stay on (a pile of logs, a roof: the game's tests
"Nobody stays out of reach"). It stops players alone, like a `playerclip`, and is never ground to them:
who lands on it is pushed off it (`PlayerMove.SlideOff`), without a jump, a second double jump or the
dash back. Lay thin boxes just over the top, tilted a little (10 to 20 degrees), high in the middle and
down to both sides, or down to one side where the other is a wall: the tilt under the body's middle says
which way it goes. A steep box needs no more tilt than the thing's own side has. Make sure the way off
is clear for a body's width (0.94 m), or it is held between two things.

**`environment`** holds `LevelEnvironmentKeys`' keys, one per line: colours as `r g b` (or one
gray number), numbers, `tonemap hue|channel`. The sun is `sun_direction x y z` (engine space, the way the light travels;
without it there is no sun), `sun_color`, `sun_intensity` (1), `sun_size` (1.5). No
`environment`: the engine's default look.
`grid` (0 = none, up to 1) darkens lines at every whole metre of the world, for a grey box. `grid_major <m>`
beside it (0 = off) makes that a grid to build by: a stronger line every `<m>` metres, on the level alone and
not on what moves, one set of lines across a slanted face, never thinner than a pixel, and gone where a set's lines run
together far away. It needs no UVs and takes no notice of the pieces, so lines run on across them and up the
walls (`lit3d`; a part with `emission=1` shows none).
A night's sky: `sky_deep` (0 = a day's, with a pale band between horizon and zenith; 1 = straight from `sky_horizon` to `sky_zenith`,
`sky_curve` says how fast), `sky_low r g b` the last light over the horizon on one side (none unless given),
`sky_low_yaw` which side, `sky_low_high` how high it reaches (the sine of the angle) and `sky_low_share` how much of it falls on what faces it above `Shapes3D.LevelUpper`'s height.
`bake_sky`, `bake_bounce`, `bake_bounce_saturation`, `bake_lamps` and `bake_min` say how the level's
baked light (`<level>.lighting`) is put together ([BakedLight.md](BakedLight.md) "Settings").
Atmosphere, none unless asked for: `sun_shafts` (0 = none; 1 to 2 shows) is the light that comes off the
air where the sun gets past a wall or through a gap, `sun_shaft_distance` how far from the camera (40 m),
`sun_shaft_focus` how much of it gathers toward the sun (4; smaller = more of it to the side). They need the
sun and the fixed shadow map (graphics3d README "Sun shafts"). `glow` (0 = none; 1 is plain to see,
never loud) is the light round what gives light: flames, lamps, portals, bright effects (README "Glow").

`grid` (0 = none, 1 = plain) draws the world's metres on every lit surface, for a grey box: a thin line each metre, a
strong one each 4 m, and each 3 m in height (a game built to another cell and storey sets `Environment3D.GridAcross` and
`GridUp`, and `editor.cfg` `[look] grid_across`, `grid_up`, so that its editor draws the same). It is worked out from the world position, so it lines up across pieces and
doesn't stretch with a scaled one; far off it fades instead of shimmering. In the editor, in Material shading.

**`marker`** is a named point the game reads. A project can describe the kinds of marker it uses,
so the editor offers them by name, shows each at a glance and lets their properties be chosen from a
list; the file holds nothing new for it, a described marker is a plain `marker` with `props`
("Marker kinds" below).

## Import

`LevelDocument` reads the file, finds each `mesh` asset among the project's `.mesh`
documents and each `entity` asset among its documents with `[entity]`, reads each placed `.mesh`
once (`ScenePieceLibrary`, cached by file and write time), places everything (`LevelAssembly`) and
builds the asset. The level `.meta`'s `[navigation]` overrides `editor.cfg`'s. It re-imports when
the `.level`, a placed `.mesh` (its variant parent and palette included), an entity's `.meta`
or the code that makes a level (`LevelImportCode`: a hash of its files, taken by the build) changes. Two level sources with one name write the same asset: the import warns.

The level editor plays automatic mesh effects in Material Preview using the project's exported
particle assets. Hiding a piece stops its effects. Opening it in context leaves its own effects to
the mesh editor. Use `level effects` to see the level's active counts and missing assets, or
`level effects expect 9` to check the count and dependencies after the pieces finish loading.
`level effects expect ok` checks for unresolved assets or dropped plays without requiring a
particular number of active effects. The game can count an effect as playing even if its
particle mesh is missing.
After an external import, `level effects reload` restarts the automatic previews from disk.
This also clears old drop counters and missing references. The document stays open.

For a saved room already open in the editor, `drive level_check --effects 9` checks the
document, pieces, live effects and lighting in one call. `level expect canonical` reports
the first line that would change on save. `level expect pieces` waits for piece imports
and names a broken reference. Use `--skipBake true` on rooms that use dynamic lighting only.
The check switches to Material Preview and leaves the camera and selection in place.

A placed `mesh` that carries effects (`MeshFormat.md`, "Effects") gives the level one placed
effect per effect and placement, named `<effect>@<placement>` (`fire@dress_cresset`), its
transform the effect's frame times the placement's; the import's summary counts them ("N
effects"). They are stored in the Level3D asset (`Level3D.Effects`: name, Vfx3D asset name,
transform; at most `Level3D.MaxEffects`) in version 8, written only when there are effects: a
level without them exports byte for byte as before (version 6 or 7). An `entity`'s mesh is not
placed by the level, so its effects are the runtime's (the game plays them where it draws the
entity). Changing a placed mesh's `effects` re-imports the level, and a running game's live
reload restarts the level's effects.

Problems an import can carry on past (an unknown node, property or environment key, a name used
twice, a missing piece or entity asset, an unknown clip kind) are warnings with the file, line and
column, and the item is left out. A file that is not KDL, or an object without its name, asset or
clip kind, or a value with the wrong count of numbers, fails with its line and column.

## Marker kinds (`editor.cfg` `[markers]`)

The engine knows no marker by name. A project says what its are in its `editor.cfg`, a line a kind, in
the order the editor offers them (`LevelMarkerKinds`):

```ini
[markers]
high_ground = place kind=high_ground shape uparrow size 0.7 1.8 0.7 color #36d9f0 navmesh 0.5
cover = place kind=cover shape wall size 1.3 1.3 0.4 color #b57bff navmesh 0.5 ahead 1.5
```

`<id> = <marker> [<key>=<value> ...] [shape <s>] [size <w> <h> <d>] [color <#rrggbb>] [navmesh <m>] [ahead <m>]`

| Part | Meaning |
|------|---------|
| `<id>` | The kind's name: `high_ground` reads "High ground" in the editor |
| `<marker>` | What a new one is named (`place`, then `place_2`). A marker belongs to it by the start of its name, the end or a non-letter after it, in any case: `place_07` does, `placeholder` doesn't |
| `key=value` | Its properties. Lines with the same `<marker>` are the kinds of one thing: a key's choices are all their values, and choosing another makes one kind into the other. `key=a|b|c` lists a key's choices on one line, the first a new one's |
| `shape` | `uparrow`: an arrow standing over a ring (no facing, so no Yaw in the inspector); `wall`: the spot to stand on and a curved panel on the side it faces; `box`; `axes` (the default): drawn by the marker's own `type` and size |
| `size`, `color` | The shape's width, height and depth in m, its colour. The marker's own `size` is left alone and not shown |
| `navmesh <m>` | Something has to be able to stand there: a warning when no navigation mesh is within `<m>` m, or only a piece cut off from the rest |
| `ahead <m>` | Something solid has to be within `<m>` m the way it faces, looked for at half the shape's height across half its width: a warning when nothing is. A new one turns to what is nearest |

The import checks the levels it exports and warns with the level and the marker, a `kind` no line has
included (`small_room: place_07 has kind=hiding, which isn't one (high_ground, cover)`); it never fails
for one. A line that doesn't read is left out and said so. A change to `[markers]` alone exports no
level again (`import --clean` checks them all). Without the section every marker is a plain one, and
nothing here does anything.

## Review views (`qa_*` markers)

One of the two names the engine reads (the other is the picture camera's, below; a project with other names sets
`LevelReviewCamera.Prefix` and `PictureName`, and `editor.cfg` `[review] views` and `picture`): a marker named `qa_*` is a view of the level for review, its position
the feet of somebody standing there, its yaw where they look, with `pitch` (up is positive, default 0)
and the vertical `fov` (default 62) in its `props`, in degrees (`LevelReviewCamera`). The editor's
`level shots marker` measures through them. The eye's height above the feet is the project's, `editor.cfg` `[review]
eye_height`, in metres.

## Levels the tests walk (`editor.cfg` `[level_checks]`)

The engine's own tests, run inside a game, look at the levels the game names, from everywhere one can stand
(`LevelShotCheck`); none named, none looked at:

```
[level_checks]
shots = hall, bridge
walls = hall
```

In `shots` a shot stops on the drawn floors and walls, not past them and not in the air before them. In `walls`
nobody sees out of the room through its walls.

## The picture camera (`camera_portal`)

A level's picture is taken from the marker named `camera_portal`, one a level:

```
marker camera_portal type=single_arrow { position 0 2.22 -5.85; yaw 180; props fov=64 pitch=2.74 }
```

`position` is the eye itself (a review view's is the feet), `yaw` where it looks (0 is -Z, left is
positive), `pitch` (up is positive, default 0) and the vertical `fov` (default 62) are in its `props`,
in degrees; the picture is square. `LevelReviewCamera.Picture` reads it, with the review views' code. Where a level has `qa_*` markers it sits with them in their
group. It changes nothing in play.

In the level editor it is moved and turned as any marker, draws the pyramid it sees, shows its picture
in the corner while it is selected, and can be looked through (numpad 0, or the inspector's Look
through) and put where the view is (Place here; Add here in a level without one).
`src/NoZ.Editor.Graphics3D/README.md` "Native level editor" has it.

## Writing

`LevelFile.Write` is the canonical form: `version 1`, the environment's keys one per line, every
object on one line with its children inline, groups as blocks, numbers as the shortest text that
reads back to the same float. A file read and written again is the same bytes. Comments are not
kept yet.

A script that writes a `.level` puts it in this form before the commit (the editor's executable;
`editor level format` in a game, `LevelFileFormat`), or the next save in the editor changes lines
nobody touched, and `LevelFileTests.ProjectLevels` fails:

```
noz level format <level|folder>... [--check]
```

It rewrites each `.level` named (a folder: every one under it) that is not in the form, and only
when both texts read as the same level, object by object. One it would take something from (a
comment, a property the reader ignores) is refused and left as it is. `--check` writes nothing and
exits 1 when a file is not in the form.

## The editor

Opening a `.level` in the NoZ editor (`LevelEditor`) shows it in the shared 3D view as
Blender's object mode, with an outliner and an inspector; the keys and the script verb are in
`src/NoZ.Editor.Graphics3D/README.md`, "Native level editor". The editor edits the parsed level
(`LevelFile`) and writes it with `LevelFile.Write` on Ctrl+S, so a save changes only the lines
of what was edited: positions rounded to 0.1 mm, angles to 0.001 degree and normalized to
(-180, 180], a turn about Y kept as `yaw` and any other turn written as `rotation x y z`. New
names are unique in the file (`tower` -> `tower_2`, `lamp_2` -> `lamp_3`). The selection is not
saved. A file another program writes while it is edited here is put together with the edits, objects
by name and value by value (`LevelMerge`): keep the names of what you don't mean to replace. `locked=#true` on a group keeps its objects from being picked in the view (the outliner's
lock). The background import then rewrites `artifacts/assets/level/<name>`, and a running game reloads it
in place.

Ctrl+C puts the selection on the clipboard as this text (the objects' lines, groups with what
they hold), so a selection pastes into another level, or from a text editor, as it is.
