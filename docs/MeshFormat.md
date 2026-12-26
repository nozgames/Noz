# The native mesh format (`.mesh`)

A `.mesh` file is a low-poly mesh written as text: [KDL 2](https://kdl.dev) read and written by
the engine's own KDL library (`src/NoZ.Engine/Kdl`). It is meant to be read and edited by people
and agents as easily as by tools: one vertex per line, one face per line, gradient names instead
of colours or indices, a stable order, and errors with the file, line and column. The editor
imports it (`MeshDocument`, `MeshImporter`) into the runtime `Mesh` asset
(`artifacts/assets/mesh/<name>`); a rigged one into a `SkinnedMesh` (below, "Rig"). It is the editor's
only mesh source: a model made elsewhere (a GLB, an FBX) is converted to `.mesh` outside the
editor (for example: `tools/art/MeshConvert`).

Conventions: metres, **Y up**, right-handed, model space (the origin is the mesh's pivot; a prop
usually stands on y = 0). Faces are counter-clockwise seen from outside.

## Example

```kdl
version 1
palette palette
vertices {
    v -0.5 0 -0.5
    v 0.5 0 -0.5
    v 0.5 0 0.5
    v -0.5 0 0.5
    v 0 1 0
}
faces {
    f 0 1 2 3 gradient=stone_grey tone=0.3
    f 0 4 1 gradient=wood_brown
    f 1 4 2 gradient=wood_brown { tone 0.2 0.9 0.2 }
    f 2 4 3 gradient=wood_brown smooth=#false
    f 3 4 0 gradient=wood_brown
}
edges {
    sharp 0 4
}
sockets {
    socket tip { position 0 1 0 }
    socket side { position 0.25 0.5 0; rotation 0 0 -63.43 }
}
```

## Nodes

| Node | Meaning |
|------|---------|
| `version 1` | The format version, first; `version 2` in a file with planes (`plane=` on a face, 2026-12-24), and only there; `version 3` in one with named corners (`name=` on a vertex, 2026-12-24); `version 4` in one with a `swing` (2026-12-25). A file whose version is newer than the reader's is refused (`file(1,1): this file is version 5; this reader knows up to version 4`); an older one is read as it was written. |
| `parent "<path>"` | Only in a variant: the mesh it shares its rig with (below, "Variants"). |
| `items [cover=#false] [margin=<metres>] { item "<path>" ... }` | Only in a variant, in place of a surface: the `.mesh` items it wears over its parent's surface, put together at import (below, "Kits"). |
| `palette <name>` | The palette texture asset the faces' gradients belong to (a `.palette` source in the project, found by name). |
| `smooth_angle <deg>` | The angle edges are sharp by at import, 0 to 180 (Blender's Smooth by Angle): an edge between two smooth faces whose normals are more than this apart is sharp, as if marked. Not written: 30 on faces with no `smooth` flag and none on faces written `smooth=#true` (or a variant's parent's, for both); written, it applies to the mesh's `smooth=#true` faces too; `180` smooths across every edge that isn't marked. A kit's is ignored (a warning): its body and items each shade by their own file's. Below, "What the importer does". |
| `shading own` | The mesh shades by its own smooth flags, `smooth_angle` and sharp edges even in a project that turns every mesh flat (`editor.cfg` `flat_normals`; below, "What the importer does"). It covers the surface written in this file: a variant doesn't take it from its parent, a kit's body and items each say it for themselves (in the kit's own file it is ignored, a warning). Without that switch it changes nothing. |
| `island_normals <strength>` | Lights every island, the faces joined through edges that aren't sharp, by one normal: their average, weighted by area. 0 to 1, how much of it goes into each corner's normal; not written: 0, off. Each mesh says it for itself: a variant with a surface doesn't take it from its parent. In a kit the body and each item keep their own, unless the kit writes one, which then holds for all: below, "Island normals". |
| `vertices { v x y z [name=<name>] ... }` | The vertex positions; a vertex's index is its place in this list, from 0. `name` is a corner of the form that somebody named: below, "Corners". |
| `faces [part=<name>] [smooth=#false] [role=...] [kind=...] [noshot=#true] [noshadow=#true] [emission=<s>] { f ... }` | A group of faces. Several groups may follow one another. A group with a `part` becomes its own primitive of that name (otherwise the mesh's name). Faces are smooth by default (Blender's Shade Smooth, with sharp edges by the mesh's angle and by mark); `smooth=#false` makes them flat; `smooth=#true` makes them smooth up to the marked sharp edges with no angle (as every smooth face was written before 2026-12-20, when flat was the default: an authored smooth surface keeps its look), unless the mesh writes its own `smooth_angle`. `role`, `kind`, `noshot`, `noshadow` and `emission` say what the part is for in a level and how it glows: below, "Parts: collision, shots, emission". |
| `f a b c ... [gradient=<name>] [tone=<t>] [smooth=#true\|#false] [plane=<name>] [{ tone t0 t1 ... }]` | A face: 3 or more vertex indices in order (a polygon, triangulated at import, concave ones too), the palette gradient it is coloured with, and where along the gradient: one `tone` for the whole face (0 dark .. 1 light, default 0.5) or one per corner in a child `tone` node. `smooth` overrides the group's (none, `#true` and `#false` as for the group). `plane` is the named plane it belongs to: below, "Planes". |
| `edges { sharp a b ... }` | Edges (pairs of vertex indices) that keep smooth faces apart (Blender's Mark Sharp): a smooth face doesn't blend its normal across a sharp edge, whatever the smooth angle; and they part islands ("Island normals"). |
| `sockets { socket <name> [bone=<bone>] { position x y z; rotation x y z } }` | Named points for attaching things (a fuse spark, a muzzle): a position and a rotation in degrees (about X, then Y, then Z, Blender's XYZ Euler; left out when zero). `bone=` only in a rigged mesh: below, "Sockets on bones". |
| `cameras { camera <name> fov=<deg> [near=<m>] [far=<m>] [bone=<bone>] { position x y z; rotation x y z } }` | Named views of the mesh (a first-person view model's eye): each looks along its local -Z with +Y up, fov vertical in degrees: below, "Cameras". |
| `props { prop <name> "<path>" bone=<bone>\|socket=<socket> [clip=<clip>] [{ position x y z; rotation x y z; scale s }] }` | Only in a rigged mesh, a variant or a kit: other `.mesh` files it holds (a gun in the hands, a magazine in the gun, a keg on a back), each on one of its bones or sockets (a variant's: its parent's), optionally offset from it, uniformly scaled and running one of its own clips while held: below, "Props". |
| `lights { light <name> { position x y z; color r g b; radius m; intensity x; flicker f } }` | Point lights a level gets where it places the mesh (a cresset's fire): below, "Lights". |
| `effects { effect <name> "<path>.vfx3d" [socket=<socket>\|bone=<bone>] [auto=#false] [{ position x y z; rotation x y z; scale s }] }` | `.vfx3d` particle effects the mesh carries, playing wherever it is drawn (a staff's wisp, a keg's fuse, a cresset's fire), or, `auto=#false`, named for something else to start (a muzzle flash): below, "Effects". |
| `swing { body ...; bone ... }` | Only in a rigged mesh, a variant or a kit: what swings on it by itself, by which numbers, and what it stays out of: below, "Swing". |

Every number is a plain decimal; the editor writes the shortest text that reads back to the same
value (positions in practice to 0.1 mm, tones to 0.001). Comments (`//`, `/* */`, `/-` to skip a
node) are allowed when hand-editing; the editor doesn't keep them when it saves (yet).

## The canonical form

A file read and written again by the editor (`MeshFile.Write`) is the same bytes: that text is the
canonical form, and every `.mesh` in a project is kept in it (a game's `MeshFileTests.ProjectMeshes`
fails on one that isn't, and names all that is wrong with every file at once: `MeshFileCheck`, which the art tool's `check` and `ready` ask too). It is what the editor's save and every MeshConvert command write. Its rules:

- the nodes in one order: `parent`, `palette`, `smooth_angle`, `shading`, `island_normals`, a rig's `bones`, `clips`, `props`, `cameras` (and a
  rigged mesh's `effects`), `ragdoll`, `swing`, then `vertices`, the `faces` groups as they come, `edges`,
  `sockets`, `lights`, a static mesh's `effects`; a list with nothing in it is not written;
- numbers in plain decimal, the shortest text that reads back to the same float: `4`, not `4.0`;
  `-0.00008`, not `-8e-05`; a weight `0.99`, not `0.9900`; `0`, never `-0`;
- a group's flags in the order `part`, `smooth`, `role`, `kind`, `noshot`, `noshadow`, `emission`;
  a face's in the order `gradient`, `tone`, `smooth`, `plane`; each once;
- no default written: no `tone=0.5` on a face, no face `smooth` that is its group's flag as
  written (a face's `smooth=#false` in a `smooth=#false` group is the group's and goes, as does
  a face's `smooth=#true` in a `smooth=#true` group), no `role=render`, `kind=solid`, no light
  `color 1 1 1` or `intensity 1`. A group's `smooth` is never a default: none (smooth by the
  angle), `#true` (smooth to the marked edges) and `#false` (flat) are three meanings, so each
  is written as it is (`MeshFileFormat.SameContent` keeps them apart).

A script that writes a `.mesh` by hand (an art pass's own Python) writes it in whatever form it
likes; `noz mesh format` puts it right (the editor's executable; `editor mesh format` in a game,
`MeshFileFormat`):

```
noz mesh format <mesh|folder>... [--check]
```

rewrites each `.mesh` named (a folder: every one under it) that is not in the canonical form, and
only after proving the two texts the same mesh (`MeshFileFormat.SameContent`: both read as KDL,
every node's arguments and properties compared as the floats the reader takes, properties in any
order and a repeated one as its last, the defaults above taken out); one that would change is never
written. `--check` writes nothing and exits 1 when a file is not canonical. An import warns on each
`.mesh` it exports or a level reads as a piece that is not in the form, with the first line that
differs and the command.

## What the importer does

- **Triangulation:** a convex polygon is a fan from its first corner; anything else is ear-clipped
  in the face's plane.
- **Normals:** smooth by default, Blender's Shade Smooth with Smooth by Angle (4.1+): a smooth
  face's corner takes the corner-angle-weighted normal of the faces around the vertex that it
  reaches through smooth faces and edges that are neither sharp nor shared by more than two
  faces (Blender's rule). An edge is sharp when it is marked (`edges { sharp a b }`) or when its
  two faces' normals are more than the mesh's smooth angle apart (`smooth_angle`, 30 degrees
  unless the mesh says, or a variant's parent does): so a box, a wall or a crate with no flags
  and no marks stays crisp, and a cylinder's sides or a garment's folds shade round while its
  caps and hard creases stay hard. That angle is for faces with no `smooth` flag; a face written
  `smooth=#true` (its own flag or its group's) has none, only its marked edges are sharp,
  unless the mesh writes its own `smooth_angle`, which then applies to it too. A flat face (`smooth=#false`) has the face's normal (Newell's
  normal of the polygon) at every corner. Each face goes by its own file's angle (a kit's body
  and items may differ); an edge between faces of two angles is sharp (so where a
  `smooth=#true` face meets one with no flag, which was flat before, the edge stays hard and the
  `smooth=#true` face shades exactly as it did). A rigged mesh's
  sharp edges by angle are found at rest, so a pose bends the normals within the same fans
  (the editor's surface too, and while a drag moves vertices; the next rebuild finds them again).
  Vertices are shared wherever position, normal and UV agree. A project can turn every face flat
  whatever its file says: `editor.cfg` `[mesh] flat_normals = true` (a style test; off by
  default) gives every corner its face's normal, the smooth flags, angles and sharp edges
  unread (the import, the editor's surface and a level's baked light alike;
  `src/NoZ.Editor.Graphics3D/README.md` "Flat normals: a project switch").
  A mesh that says `shading own` ("Nodes" above) keeps its own marks in all of these.
- **Colour:** the palette's layout (`size`, gradient slots of `gradient_size` (256 x 8; the width a
  power of two from 32 to 1024), slot = row * columns + column)
  gives each corner the UV of its gradient at its tone: u = (column * width + 4 + tone * (width - 8)) / size,
  v = (row * 8 + 4) / size. The mesh samples the palette texture asset (the material and the texture
  of every primitive are the palette's name).
- **Gloss:** a gradient in the `.palette` may say how much of the light its paint mirrors, `gloss <0..1>` after
  its `role` (left out: 0, matt; Gloss in the palette's inspector). About 0.6 is satin paint, 0.75 bare
  metal, 0.1 rubber. It is kept in the texture's alpha as 1 - gloss, and drawn only in a game that sets
  `Shapes3D.Gloss` (src/NoZ.Graphics3D README, "Gloss"); the mesh views draw it for a palette that has any.
- **Sockets:** each socket is a primitive of its own, named after it, holding one degenerate
  triangle at its position (normal = the socket's up, +Y rotated; tangent = its +X rotated), the
  the form the runtime looks sockets up by (`mesh.Primitives`).
- **Bounds** are those of every vertex written, sockets included.
- The `.meta` beside the file works as for any mesh: `[mesh]` import options (`yaw`, `height`,
  `origin`, ...) and `[entity]` (the entity panel).

### Island normals

For a form that should read as a few planes of one tone each. An island is every face you reach without crossing
a sharp edge (marked, or by the smooth angle); a flat face is an island alone. With `island_normals 1`
all its corners get one normal, so it is lit as if it were flat, whatever its shape. That is right for a plane that
bends a little and wrong for a limb: an arm in one island is lit from one side all round. So **every island has to
face one way**, and is closed by sharp edges all round: a line of them that stops half way parts nothing.

Nothing of this is stored: the import and the mesh editor work the normals out from the shape and the marks. In the
editor they follow a drag as it goes, and a mark made or cleared at once. The marks are yours: no tool moves them.

- `MeshConvert islands <mesh>` lists the islands that turn more than 40 degrees from their normal and seams down the middle, proposes the
  sharp edges and draws a colour an island (tools/art/MeshConvert/README.md "Islands").
- `art look <mesh> leaks=true` shows where a plane is not one even tone, `art check` lists it with the step that mends it (tools/art/ArtTool/GUIDE.md "Planes").
- The islands are found at rest. In the game a corner's normal follows its own weights, so an island across a joint
  shades a little apart when the joint bends; the editor's surface averages them again in each pose. Unless the project turns
  its planes as one:

```ini
[mesh]
island_weights = mean
```

in `editor.cfg` (off by default) has a rigged mesh's islands keep **one tone in every pose**. The import works out one more set of weights
for each island, the mean of its corners' (each face's by its area at rest; the four largest bones, 255 parts together), and every corner's normal is
turned by that set in place of its own; where a corner lies stays its own weights'. The same in the game, the editor and the art tool, and after
`ArmTurns3D` has shared an arm's twist out, since it is the same bones that turn it.

- It asks more of the planes. One that folds over a joint can't face two ways: in place of a smear it is one wrong tone. So there is **a border at each
  fold** (`edit <mesh> do="border a/b to=<joint>"`), and on either side a plane that goes with its bone.
- An island that faces no way (a ring round a limb) is lit round and keeps its corners' own weights. A strength between 0 and 1 mixes the two sets as it mixes the normals.
- Two islands never share a vertex then, even in one plane, so a mesh may get a few vertices more. No vertex is larger.
- Only rigged meshes with `island_normals` change, and only they are imported again when the setting changes. In the imported mesh the sets are the optional chunk
  `NRMW`, with a number of its own at its start; a mesh without them has the bytes it always had (the layout: the head of `src/NoZ.Graphics3D/Meshes/SkinnedMesh.cs`).

Code: `src/NoZ.Editor.Graphics3D.Kernel/MeshIslands.cs`, `MeshNormals.Islands`, `ApplyIslands`; `src/NoZ.Editor.Import/Rig/IslandWeights.cs`.

### Planes

One thinks of such a form as "these faces are the thigh, those the shin", not as edges. So faces have a plane's name,
`f 1 2 3 gradient=skin tone=0.6 plane=thigh`, and naming them does the rest in one step: every edge to another plane, or
to a face of none, is marked sharp; what was marked inside is cleared (and the faces made `smooth=#true` where the
angle parted them); the plane has the one tone and gradient given with it, and a face that joins it later takes them.

A plane is not a part: a part is drawn, hidden and collides by itself, a plane is only a name on the faces of
one. Its marks and tones are ordinary ones: the import, the normals and a game know nothing of planes. The two halves of
a body may share a name. Every operator keeps the names; after one that moved a border, name the plane again
(or `edit <mesh> do="plane all"`): that closes the borders anew.

- In the mesh editor: the outliner's PLANES, there when the mesh has some or has `island_normals`. The header's eye shows each in a colour
  of its own; a click in the view then takes a whole plane, a second one the single face. P makes the selected faces a new
  plane, Shift+P puts them into the active face's; a row's double click renames it, its menu takes the selected faces in.
- In the art tool: `edit <mesh> do="plane <faces> to=thigh tone=0.6"`, and `look <mesh> planes=true`
  (tools/art/ArtTool/GUIDE.md "Planes").

Code: `src/NoZ.Editor.MeshTools/Mesh/MeshPlanes.cs`, `MeshEditor.Planes.cs`.

### Corners

A vertex may have a name: `v 0.02 1.78 0.11 name=brow_in.L`. Whoever shapes a head then says "the brow's inner end",
which stays that corner after every cut, and not vertex 214. One off the middle ends in `.L` or `.R` (its left and
right), its twin on the other side has the other one; one on the middle has neither. Letters, digits, `_` and `-`, a letter
first. Only corners that somebody named have one, some tens in a mesh; the import and a game know nothing of them.

- **Every operator keeps them.** A new vertex on a cut has none; one that is merged into another gives it its name if that has none.
- **A merge of two edits** (below, "Two at one mesh") pairs vertices of one name first, however far they were moved. A corner that both
  named is mine and is said; so is one name that both gave to different corners.
- In the mesh editor: with one vertex selected the inspector's CORNER shows its name, and it is given, changed or taken away there.
- In the art tool: `edit <mesh> do="corners ..." do="planes ..."` makes a form of them, `do="move corner:brow_in by=..."` moves one
  (tools/art/ArtTool/GUIDE.md "A form out of corners").

Code: `src/NoZ.Editor.MeshTools/Mesh/MeshCorners.cs`, `MeshForm.cs`, `MeshEditor.Corners.cs`.

### Warnings, not failures

Text that isn't a mesh (bad KDL, a vertex without three numbers, a face with fewer than three
indices, a newer version) is an error at `file(line,col)` and nothing is imported. Anything the
importer can carry on past is a warning with its line and column, listed in the workspace
inspector's STATISTICS (the first three), the mesh editor's outliner and the log, and the rest of the mesh imports:

- a face using an index outside the vertex list, or one vertex twice: the face is skipped;
- a face with no area (its corners on a line or a point): skipped;
- a face more than 10% of its size off its plane: imported (triangulated as it is), but likely a
  wrong index (a slight twist is normal in modelled meshes and passes);
- a gradient the palette doesn't have, or a face without one: drawn with the palette's first slot;
- a sharp edge that is no face's edge, a palette that isn't in the project, a node or property
  the format doesn't know: reported, ignored.

## Parts: collision, shots, emission

A static mesh placed in a level as a piece (docs/LevelFormat.md, `mesh`) is more than what
it draws: a wall has a simpler collision hull, a rug is drawn but stops no bullet, a statue stops
shots with a cheap stand-in, a brazier's flame glows. A `.mesh` says so per face group:

```kdl
faces part=kit_wall_4_stone {
    f 0 1 2 3 gradient=stone_grey
}
faces part=kit_wall_4_decor noshot=#true noshadow=#true {
    f 4 5 6 gradient=plant_moss_green
}
faces part=kit_wall_4_col_1 role=collision {
    f 7 8 9 10
}
faces part=kit_wall_4_monsters role=collision kind=monsterclip {
    f 11 12 13 14
}
faces part=kit_cresset_fire emission=1.6 {
    f 15 16 17 18 gradient=glow_kit_fire
}
lights {
    light lamp { position 0 2.1 0; color 1 0.66 0.36; radius 10; intensity 0.9; flicker 0.25 }
}
```

| Property | Values | Meaning |
|----------|--------|---------|
| `role` | `render` (default), `collision`, `both`, `shot` | `render`: drawn (and in a level stops shots). `collision`: what players and monsters walk on and bump into, never drawn, no gradient needed. `both`: drawn and colliding with the same triangles (a greybox wall). `shot`: never drawn, never collides, only stops shots (a stand-in for drawn parts marked `noshot`) |
| `kind` | `solid` (default), `clip`, `playerclip`, `monsterclip`, `slideclip` | A colliding part's kind, as a level's `clip`: solid blocks everything; clip players and monsters; playerclip players only; monsterclip monsters only; slideclip players only, and nobody stands on it: a player on it slides off, down its tilt. Clips never stop shots |
| `noshot=#true` | | A drawn part that stops no shot (grass, cloth, ivy, decor) |
| `noshadow=#true` | | A drawn part that casts no sun shadow |
| `emission=<s>` | 0 or more | The part glows: its vertices' emission strength (1 = unlit, more glows into the bloom). The colour stays the palette's: glow gradients (`glow_*`) are the hues |

A hanging banner can use `faces part=wind_cloth noshot=#true`. Place the cloth and its emblem in one render group with matching horizontal subdivisions and outward normals. The level importer pins the highest local Y in the group and stores the drop in metres in the palette UV after sampling its colour. The game and editor material preview reserve UV row -65536 for this motion. Keep the pole in a separate group. The cloth casts a sun shadow that moves with it: a live caster, drawn into the shadow map every frame while the rest of the level is in the fixed one (`src/NoZ.Graphics3D/README.md` "Shadows3D"), and it bakes no ambient occlusion onto its surroundings. `noshadow=#true` still means no shadow.

Defaults are left out when written. `kind` on a part that doesn't collide, and `noshot`,
`noshadow` or `emission` on one never drawn, are warnings (ignored), a role or kind the format
doesn't know is an error.

**The Mesh asset** keeps the drawn parts only (`render`, `both`): collision and shot parts are
not primitives and take no part in smooth normals. Emission
is per vertex (`MeshVertex3D.EmissionStrength`), so a prop's flame glows wherever the mesh is
drawn (a brazier entity: a game finds the parts that go dark by
name).

**A level** takes every part (`ScenePieceLibrary.FromMesh`, the collection rules of
src/NoZ.Editor.Graphics3D README "Levels (`.level`)"): one piece named after the file; a drawn part is a
render node coloured by the palette's texel at each corner with its
emission; `noshot` and `noshadow` become the node's properties; a `collision` part a collision node
of its kind; a `both` part a render node and a collision node (`collision_<part>`); a `shot` part
a shot-only node. The mesh's lights become the piece's point lights, moved with the placement.

### Lights

`lights` holds point lights in the mesh's model space, with a `.level` light's fields and
defaults (`color 1 1 1`, `radius 6`, `intensity 1`, `flicker 0`; radius above 0, intensity 0 or
more, flicker 0..1). The Mesh asset has no chunk for them: they light a level that places the mesh
(each placement adds its own). A rigged mesh or a variant has
none (a warning).

### Effects

`effects` names the `.vfx3d` effects the mesh carries. Each is bound like a prop: to a socket
(`socket=`), to a bone (`bone=`, a rigged mesh's) or to neither (the mesh's model space), with an
optional placement in that frame (`position`, `rotation` in degrees X then Y then Z, uniform
`scale`; the effect's +Y is the bind's +Y). The path is relative to the `.mesh`.

```kdl
effects {
    effect wisp "../vfx/mage_staff_wisp.vfx3d" socket=effect
    effect smoke "../vfx/smoke_puff.vfx3d" bone=staff { position 0 1 0; scale 0.5 }
    effect fire "../vfx/brazier_fire.vfx3d" { position 0 0.9 0 }
}
```

- **Manual effects** (`auto=#false`, written only then; the default `auto=#true` plays by
  itself): a place and an asset the mesh names for an effect something else starts (a muzzle
  flash the game plays per shot), or only for authoring it in context. Nothing plays one by
  itself: not the runtime's player, not a level that places the mesh (left out of its effects),
  not the mesh editor's preview (the inspector's Play fires it). The same on a static mesh, a
  rigged one, a variant or a kit, and through a holder as `<prop>/<effect>`. Game code that
  wants one looks it up by name (`Mesh.FindEffect` / `SkinnedMesh.FindEffect`, a prop's as
  `suppressor/muzzle_flash`), takes its frame (`MeshEffect.FrameIn(model)`, or
  `FrameIn(skinned, model, jointWorld, out frame)` on the posed joints: what the player would
  give it, no allocation) and plays the resolved effect (`MeshEffect.Resolve()`) there itself.
- **Variants and kits** have effects of their own, after their parent's, bound to the bones and
  sockets they inherit; a name the parent uses is refused.
- **Holders take their props' effects**, named `<prop>/<effect>` (the mage kit's `staff/wisp`),
  bound through the prop: its bone, its own clip, its scale. They carry the prop's index, so a
  runtime that doesn't draw a holder's props leaves their effects off.
- **A level** placing a static mesh gets its effects as placed effects, named
  `<effect>@<placement>` (`fire@dress_cresset`): `LevelFormat.md`, "Import".
- **Errors** (at the effect's node, file(line,col)): the file missing or not a `.vfx3d`, `bone=`
  and `socket=` both, an unknown bone or socket, a bone on a mesh without bones, a name given twice
  or with a `/`, `scale` not above 0. Anything else in the block is a warning.
- **Export:** an optional chunk (`EFCT`) last in the Mesh and SkinnedMesh assets, left out when
  there are no effects, so a mesh without them exports byte for byte as before. It holds each
  effect's name, its Vfx3D asset's name (the file's name), its joint, its frame relative to that
  joint, its prop and whether it is manual. The export reads only the effect file's name, never its content: changing a
  `.vfx3d` doesn't re-export the meshes that carry it, and the runtime finds the effect by name.

**Runtime** (`MeshEffect`, `MeshEffectPlayer3D`, the graphics3d README "3D VFX"): `Mesh.Effects`
and `SkinnedMesh.Effects`. A host keeps them alive by calling
`MeshEffectPlayer3D.Update(key, mesh, model[, jointWorld, drawnProps])` wherever it draws the
mesh, then `EndFrame` once a frame. Looping effects follow the instance and stop (play out) when it
is no longer drawn; a one-shot plays once each time the instance appears; a manual effect is
never started (and takes no slot). A host for which "not drawn" means hidden (an editor's eye)
calls `EndFrame(kill: true)`: those are gone at once, particles and trails too; `Kill(key, mesh,
index)` ends one that way. Either forgets it, so the next `Update` plays it fresh.

**Editor:** the mesh editor plays the effects in the viewport (View, Animate, the rest preview,
Ragdoll's Play), following the pose. The outliner's EFFECTS section lists them (inherited ones
tagged `inherited`, a prop's tagged `prop`, a manual one `manual`, each with an eye to hide it;
an effect hidden, on a hidden prop, left out for a nested editor or removed is gone at once, not
left to play out, and starts fresh when shown again),
"+" adds one from the project's effects. A manual effect doesn't play by itself; the inspector's
Play fires it once at its bind (a looping one until Stop), its Auto toggle switches it. The EFFECT inspector shows the asset (Open), the bind, offset, rotation and
scale, and Remove; an inherited or a prop's effect is read-only. G / R / S move, turn and scale the
selected effect as they do a prop: in View, where the pose draws it (its row's click selects it
there and shows its origin as a triad; graphics3d README "Placing in View"), or at the Bind Pose. A save rewrites the `effects` block alone. A
change to an effect's `.vfx3d` (an open Vfx3D document too) plays the new version at once. Open
edits the `.vfx3d` nested in the mesh, playing at its bind (NestedEditors.md). Script:
`mesheffects` (the editor README, "Mesh effects").

## Editing a mesh as an agent

The text is the interface. The loop:

1. **Edit the text.** Add vertices at the end of `vertices` (existing indices stay valid), add or
   change faces, pick gradients by name (list them from the project's `.palette`). Keep faces
   counter-clockwise from outside; a face that looks dark from outside is wound backwards.
2. **Import:** `editor import` (or a running editor re-imports the saved file by itself). Read the
   warnings: each names `file(line,col)`; a file not in the canonical form gets one too, and
   `editor mesh format <file>` rewrites it (above, "The canonical form").
3. **Look:** take screenshots in the editor without a window in front:
   ```
   editor --background --window 1280x720 --script shots.txt --quit-after 60
   ```
   with a script such as
   ```
   wait 3
   select keg              # show its collection, select and frame it in the workspace
   key tab                 # open the mesh editor
   meshview front          # (or view3d) back, right, left, top, bottom, iso, persp, ortho, frame
   shot artifacts/shots/front.png
   meshview yaw 30 pitch 20 distance 2.5
   shot artifacts/shots/three_quarter.png
   meshview shading wireframe   # or solid (the default), material: Blender's viewport shading
   shot artifacts/shots/wire.png
   meshview info           # logs the view, its shading and how many edges and vertices show
   quit
   ```
   `meshview yaw <deg> pitch <deg> [distance <radii>]` gives repeatable angles (yaw 0 looks at the
   front, from +Z; pitch 90 from above; distance in the mesh's bounding radii). Mouse steps work too:
   `drag x0 y0 x1 y1 20 alt` orbits, `... middle` pans, `... right alt` zooms, `down right` /
   `moveby dx dy` / `up right` looks (with `view3d navigation blender`: `... middle` orbits,
   `... middle shift` pans, `... middle ctrl` zooms),
   `wheel <dy> x y` zooms, `key numpad3`, `key ctrl+numpad1` and the other view keys as below.
4. **Look for holes** (below): `noz mesh holes <file> --pictures <folder>`. It needs no import.
5. Repeat.

### Holes and faces wound backwards

The engine draws both sides of a face, so a hole or a face wound backwards is never missing in a
picture, only lit wrong. `mesh holes` finds them:

```
noz mesh holes <mesh|folder>... [--least <cm2>] [--with <mesh>[:<joints>]]... [--without <joints>]
               [--camera <which>]... [--since <revision>|whole] [--pictures <folder>] [--sheets]
```

From PowerShell, `noz mesh holes <file> | Out-Host` or `cmd /c noz mesh holes <file>`: `noz.exe` is a program with
windows, and PowerShell waits for one, shows its text and sets `$LASTEXITCODE` only in a pipe or through `cmd`.
Called plainly, it comes back at once with neither. That goes for every `noz` command.

It looks at the mesh, at rest, from the cameras the game names in its `art.cfg` (`[camera]`, as the art tool's `check` does), or
from 62 sides where it names none, and tells every place where the nearest surface shows its
back: how much of it one sees, where, from which side, its joint, part, gradients and line (a kit's: of which
file). Exits 1 when it found a fault, 2 when a file can't be read or no mesh had a face to look at. `--pictures` draws each mesh's first
eight places, whole and close, in red (other backs orange): a diagram, not how the game looks.

- **a hole**: a back seen through an opening. An open end inside another piece is none: nobody sees it.
- **wound backwards**: its back is seen and its front hardly ever. **Neighbours wound against each other** are told
  too, seen or not.
- **from below only**: told last, and no fault by itself (a piece that stands on the ground).
- A single layer (cloth, a leaf) shows its back by its nature: only counted, listed with `--sheets`, and
  no fault either way.
- What the mesh holds (`props`) is looked at with it, each where its bone or socket puts it, nested ones too: a
  thing put together from props alone is checked as the whole it is. A place says of which prop and file it is.
- A mesh without a face, that holds none either, is told as `nothing looked at`, never as sound.
- `--with`: a mesh the game draws at the same place, in the same space (a head's face that is a mesh of
  its own). Without it the opening it covers is a hole. `--with worn.mesh:torn_deck+torn_back` takes only what goes
  with these joints of it.
- `--without deck,back`: joints or props that are not there, with what hangs on them. With `--with` a state as the
  game shows it: a plate shot off, a torn one in its stead. What the plate covered is seen only then.
- `--camera "pitch 5..40 distance 6 fov 60"`: only what is seen from there, all round the mesh, the largest on the
  screen first, with its size in pixels. By a name (`--camera match`) it is one of `art.cfg`'s; several can be given; without it, it is all of
  `art.cfg`'s, and `any` is from every side. `pitch`: degrees it looks down (needed); `yaw -60..60`: only from that side
  (0: from +Z); `distance` in metres and `fov`, top to bottom, say how large it is; without a distance it fills the
  picture. What is under 3 pixels there is told and is no fault. From every side the largest place comes first.
- `--since HEAD`: only what wasn't there at that git revision. `--since whole`: only what this state (`--with`, `--without`) has and the
  whole mesh hasn't. A place is known again by its kind, its piece, about its size and about where it is, though a swapped plate shows another part of it.

What it can't know: that a kit piece's open end or back meets the next piece, that a sleeve is meant to
be open, or that a room is only seen from inside. Look at a garment on its body (the kit, not the item)
and read the pictures. It doesn't see a gap under two pixels (6 mm on a 2 m mesh, 2 cm and more on a big
one) or a place under ten (1 cm2; 10 cm2 and more), a gap that shows no back, or one that only opens in a
clip.

Converting from other formats: a project brings its own converter, outside the editor
(`tools/art/MeshConvert glb` turns a generated or rigged GLB into this format on the palette).

## Two at one mesh

A person in the mesh editor and an agent writing the file can work on one mesh at the same time
(`MeshMerge.cs`, `MeshDocument.Outside.cs`). When another program writes a `.mesh` that is open:

- **Nothing unsaved in the editor:** the file is taken as it is.
- **Unsaved edits:** the two are put together and stay unsaved. What only one side changed is that
  side's. What both changed (one vertex moved by both, one face painted by both or put in two planes) is the editor's,
  and it is named. The selection stays on its vertices.
- **Faces that one side only joined** (triangles to quads, a dissolve) are apart again where the other
  painted, cut, moved or marked them, and that is named; everywhere else they stay joined (`MeshMergeJoins.cs`).
- **They don't fit** (both cut up one face, or the file took away what was moved or painted in the
  editor), or the file doesn't read: the editor's stays as it is and the inspector's Status says so.
  A save then writes the editor's and keeps the other version beside it as `<name>.mesh.theirs`.
- **During a drag or a stroke** the file waits until it ends.
- **Undo** takes back what was done in the editor, never what the other program wrote.
- **A save** first takes in a change of the file the editor hasn't seen yet.

`MeshMerge.Carry` is the same with a mesh that was made out of another (a second face of one head): what is
done to the first is done to it, on top of its own. A vertex moved in both is moved by both, a new one goes
with those it is joined to, and the pieces of a face cut there keep the paint they have here.

The clips' `.anim` files, which the mesh's document writes, go the same way (`AnimMerge.cs`,
`MeshDocument.Clips.cs`), each by itself:

- A key is known by its bone, its channel and its frame, so keys on different frames or bones both
  stay, and a key one side took away goes. What the editor sets of the header (`loop`, `root_speed`,
  `direction`) is put together by name; the rest of the file (the clip's own keys, markers, `fps`,
  `end`) is the file's as it is now, byte for byte.
- A key both changed is the editor's, and is named with both values. A key one side changed
  and the other took away is what the editor did with it, and is named too.
- A clip's file that doesn't read is kept as `<clip>.anim.theirs` when a save writes the editor's
  edits over it. One that was deleted is written again if it has unsaved edits.
- `AnimMerge.Merge` puts any three texts of a clip together, its own keys, markers and header too.

The `.meta`'s `[entity]` and `[entity_properties]` stay as the file has them when they weren't edited
in the editor; else a save puts the two together key by key.

The editor says all of this in a line along the bottom of its window; the log has every clash.

So an agent edits the file as it is now, changes only the lines it means to, and writes it whole at
once. Vertices have no names: they are matched by place and order, so an agent that adds some puts
them at the end and leaves the others in their order.

## The mesh editor

Tab on a `.mesh` in the workspace opens `MeshEditor` in **View mode**: the model as it
is, with no edit overlay (no vertex dots, edges, face tint or selection; faces hidden with H are
drawn), in Material Preview until another shading is chosen there; View's shading is its own,
apart from the edit modes'. ` (grave / tilde, left of 1) goes to the edit mode View came from
(selecting the first time) and from an edit mode back to View; 1 to 5 leave View for their own
mode. In View the camera, the outliner and the clip transport work; selecting, G / R / S,
the operators, the knife and paint do nothing (undo, redo and Ctrl+S still work). Each mesh
remembers for the editor session (in memory, nothing saved) its mode, camera, shading, X-ray,
bones and the clip and frame shown, so Tab out and back, or another asset and back, lands where
it was. In an edit mode, the imported mesh in the view's
shading (the toolbar's buttons at the top right, Blender's: Solid by default, a light grey under
studio lights; Material Preview, the preview material as thumbnails show it; Wireframe, every
polygon edge, not the triangulation's, as a see-through line, sharp ones cyan, every vertex
shown; the choice is shared by the mesh views and kept), and over it the polygons as
the text has them, Blender's edit mode style: every edge a line (sharp edges cyan), every vertex a
dot, at a constant size in pixels, drawn in the view's 3D pass and depth-tested against the shaded
mesh, so those behind the surface are hidden (`MeshEditOverlay`: one GPU instance per edge and per
vertex, a selection's colour one instance rewritten). It selects as Blender's edit mode: vertex,
edge and face select modes (1 / 2 / 3, Shift adds one; the toolbar's three buttons), click
(Shift toggles and makes active), box (left drag; Shift adds, Ctrl subtracts), A / Alt+A /
Ctrl+I, Ctrl+A select linked (first the faces joined to the selection in its colour, again every island it touches), Shift+L the loop or the row of quads on from the selection, Alt+L the ring across, Frame Selected (F or numpad .); selected elements orange, the active one white,
selected faces tinted, face dots in face mode. Picking sees what the view shows: in Solid and
Material Preview only what isn't hidden behind the surface, in Wireframe (X-ray) everything.
Selection is editor state, undoable but never written to the file (details, the controls table
and the `meshselect` script verb: src/NoZ.Editor.Graphics3D README, "Mesh edit-mode
selection"). It moves vertices with Blender's modal Grab / Rotate / Scale (G / R / S: axis and
plane constraints, typed values, Ctrl snapping (on G: onto the vertex under the cursor), one
undo step each, moved vertices that land within 0.01 mm of another, in effect on it, welded into
it (Auto Merge, the toolbar's button, on by default; pairs already that close before the move are left
alone, and so are two vertices without a bone in common); the moved positions are
written to 0.1 mm; W turns on Blender's proportional editing: the unselected vertices within its
size of a selected one follow, less with distance; src/NoZ.Editor.Graphics3D README, "Mesh
transform: G / R / S"), edits
the topology with one key per job: X / Delete deletes, Shift+X dissolves, Alt+J makes quads in rows
of triangles where nobody sees it (the selected faces', or all), Shift+J takes rows out of the
selected faces where neither the shape nor any frame of its clips needs them (Ctrl+J: out of open edges too), M / Shift+M merge
vertices at their centre / the first selected, Alt+M joins the selected ones that lie on one spot, Ctrl+E rotates an edge, Shift+F makes a face, Shift+E
marks the selected edges sharp (or clears them when all are; `edges { sharp ... }`), K cuts
with the knife (points on vertices and edges, each cut across a face; one undo step each; faces
keep gradient, tones, per-corner tones and smooth; a rigged mesh's vertices keep their weights,
merged vertices average theirs and a knife's new vertex interpolates its edge's ends' (the 4
strongest, renormalised); indices are renumbered in
order on save; src/NoZ.Editor.Graphics3D README, "Mesh operators"; the format has no loose
edges, so the editor never makes one), and paints the faces' gradients and tones in UV paint
mode (4; src/NoZ.Editor.Graphics3D README, "Mesh UV paint"). A rigged mesh paints its weights in
weight paint mode (5; a heat map of the active bone's weights, Draw / Smooth brushes normalised as
they paint, at rest or posed with the pose re-skinned live; a stroke writes only the touched
vertices' `w` children; src/NoZ.Editor.Graphics3D README, "Mesh weight paint"). Neither paint mode
shows the selection or masks by it: the brushes paint every face that shows, wherever the brush is on it
(inside a big face too, not only at its vertices), faces hidden with H
are neither drawn nor painted, and the selection is kept for 1 / 2 / 3 (and UV paint's Fill). It shows its bones
(Cascadeur-style lines and joint dots, In Front; the outliner's SKELETON eye) and plays its clips from the
outliner's ANIMATIONS (the inspector's CLIP section is the transport): a clip poses the mesh on the CPU as the game would (pose view:
Space plays and pauses, Escape rests; the clip shown is kept across the modes, the select modes
and Ragdoll show rest while they edit and the others show the clip; src/NoZ.Editor.Graphics3D
README, "Mesh rig and animation preview"). A rigged mesh edits its `ragdoll` block in Ragdoll
mode (7; below, "Editing the ragdoll"). Parts that are never drawn (`role=collision` or `shot`)
are hidden until the outliner's PARTS eye (the Collision view) shows them
see-through over the mesh in their kind's colour (shot parts red): the editor never selects,
paints or cuts them while hidden. A part's row in PARTS selects the part (as a click on it in View;
its eye hides it, Tab or a double click edits it alone); the inspector's PART
section sets its Role (click cycles render, collision, both, shot), Kind, No shot, No shadow and
Emission, one undo step each (script verb `meshpart list | collision on|off | select <part> |
set <part> role|kind|noshot|noshadow|emission <value> | expect ...`). A variant (below, "Variants") shows its parent's rig,
clips and ragdoll, and edits its own surface and ragdoll overrides. An `[entity]` mesh shows its boxes. The view is the shared `View3D`
(src/NoZ.Editor.Graphics3D README): Blender's floor grid in place of the workspace's 2D grid (in
an orthographic front, side or top view, the grid in the view plane), hidden behind the mesh; only
the edited document shows while the editor is open, and Tab restores the workspace.

Controls are actions (`View3DControls`, shared by every 3D editor), not keys: the editor never
reads a key itself. Navigation is one of two schemes, the saved setting `view_3d navigation
unreal|blender` (the commands Navigation: Unreal / Navigation: Blender, `view3d navigation`):
`View3DControls.ApplyUnreal()` (the default, Unreal Editor's viewport navigation) or
`ApplyBlender()`. Only navigation differs; every other key below is Blender's in both:

| Navigation | Unreal (default) | Blender |
|--------|-----------------|-----------------|
| Look and fly | hold right: the mouse turns the camera about the eye; W S A D along and across, E / Q up and down, Shift faster, the wheel the speed; a right click (no move) is still a click (cancels the knife) | (fly: hold middle, the same keys, the mouse orbiting) |
| Orbit | Alt + left drag | middle drag (Alt + left drag: Blender's "Emulate 3 Button Mouse") |
| Pan | middle drag, Alt + middle drag | Shift + middle drag (Alt + Shift + left) |
| Zoom | wheel (forward and back, on through the orbit point), Alt + right drag | wheel, Ctrl + middle drag (Ctrl + Alt + left) |

| Action | Binding |
|--------|-----------------|
| Frame all | Home |
| Frame selected (all without a selection) | F, numeric pad . |
| Delete / dissolve (by the select mode) | X or Delete / Shift + X or Ctrl + X |
| Triangles to quads, of the selected faces or all | Alt + J |
| Rows out of the selected faces, their border kept / too | Shift + J / Ctrl + J |
| Merge at centre / at first selected / by distance (twins on one spot) | M / Shift + M / Alt + M |
| Rotate edge (clockwise) / make face | Ctrl + E / Shift + F |
| The selected faces a new plane / into the active face's plane | P / Shift + P |
| Proportional editing on / off (G / R / S also move what is near the selection); its size during a transform | W / the wheel, [ / ], Page Up / Page Down |
| Knife | K; then left click a point, Enter or Space cuts, Escape or right click cancels, Backspace or Ctrl + Z takes the last point back |
| Select / toggle (Shift) | left click / Shift + left click |
| Box select: new / add / subtract | left drag / Shift + left drag / Ctrl + left drag |
| Select all / none / invert | A / Alt + A / Ctrl + I |
| Select linked: the selection's colour, again the island | Ctrl + A, Ctrl + A |
| Select loop, or the row of quads / the ring, or the row across | Shift + L / Alt + L |
| Vertex / edge / face select mode | 1 / 2 / 3 (Shift: add or remove that mode) |
| UV paint mode (1 / 2 / 3 go back to selecting) | 4 |
| Weight paint mode, a rigged mesh (1 / 2 / 3 / 4 leave it) | 5 |
| Weight paint: Draw toward Weight / Smooth / pick a bone and sample | left drag / Shift + left drag / Ctrl + left click (weight paint) |
| Animate mode, a rigged mesh: edits on top of a clip; at the Bind Pose, the rig itself (1 to 5 leave it) | 6 |
| Animate at the Bind Pose: select a bone, socket or prop / move it / turn it / remove the prop | left click (view or outliner) / G / R / X or Delete (Animate at the Bind Pose) |
| View: select an effect, prop, socket, camera or part / move, turn, scale it where it is drawn / put its offset back | left click (view or outliner) / G / R / S / Alt + G, Alt + R (View) |
| Animate: select a bone / rotate it / move it | left click (view or inspector list) / R / G (Animate) |
| Animate: "no change" rotation / translation key | Alt + R / Alt + G (Animate) |
| Animate: step a frame / next, previous edit / play, pause | Right, Left / Up, Down / Space (Animate) |
| Animate: delete the selected edit / compare without the edits | X or Delete / C (Animate) |
| Animate: copy the selected bone's edits (none selected: every bone's) / paste them onto the same bones of the clip shown | Ctrl+C / Ctrl+V (Animate) |
| Ragdoll mode, a rigged mesh: its bodies (1 to 6 leave it) | 7 |
| Ragdoll: select a body / add one on the selected bone / delete it | left click (capsule, bone, handle or inspector list) / Shift + A / X or Delete (Ragdoll) |
| Ragdoll: drag a handle (radius, end radius, length, cone edge, arc end) / scale the radius | left drag / S, typed values (Ragdoll) |
| Paint: Raise / Lower / Smooth / sample | left drag / Ctrl + left drag / Shift + left drag / S (paint mode) |
| Fill the selected faces (every shown face without a selection) | Shift + K (paint mode) |
| Brush radius: a tenth smaller / larger | [ / ] (UV or weight paint) |
| Brush radius / strength with the mouse | B / Shift+B (UV or weight paint) |
| Front / back | numpad 1 / Ctrl + numpad 1 |
| Right / left | numpad 3 / Ctrl + numpad 3 |
| Top / bottom | numpad 7 / Ctrl + numpad 7 |
| Orthographic / perspective | numpad 5 (by hand: stays until pressed again) |
| Wireframe shading, and back | Shift + Z |
| Play / pause, rest (pose view, a rigged mesh) | Space / Escape |
| View mode (no edit overlay), and back to the edit mode before | ` (grave / tilde) |
| Leave the editor | Tab |

The editor opens in perspective (the projection is not saved). Blender's Auto Perspective is on
(`View3DControls.AutoPerspective`, set by both schemes): a numpad view turns the view
orthographic, and orbiting (or looking) away from it turns it perspective again.

Another scheme is another `Apply...` method (or `Clear` and `Bind` calls); key actions become the
editor's commands with those shortcuts. The left button (without Alt) is selection's, or in
paint mode the brush's; in View mode only the navigation drags move the view.

## Rig: bones, weights and clips

A mesh with a top-level `bones` node is a rigged (skinned) mesh: the editor exports it as the
runtime `SkinnedMesh` asset (`artifacts/assets/skinnedmesh/<name>`, `SkinnedMeshDocument`,
`RigImporter`). A mesh without `bones` is the static mesh above.

```kdl
version 1
palette palette
bones {
    bone mixamorig:Hips { head -0.01375 0.59766 -0.01647; rot 90 0 0; length 0.0766 }
    bone mixamorig:Spine parent=mixamorig:Hips { head -0.01375 0.67426 -0.01647; rot 89.1 0 0.2; length 0.09 }
    bone mixamorig:HeadTop_End parent=mixamorig:Head deform=#false { head 0 1.3 0; rot 90 0 0; length 0.1 }
}
clips {
    clip idle figure/idle.anim
    clip swing_2h figure/swing_2h.anim
}
vertices {
    v 0.0614 0.5648 -0.0186 { w mixamorig:LeftUpLeg 0.734; w mixamorig:Hips 0.266 }
    v 0.0906 0.3352 -0.0071 { w mixamorig:LeftLeg 1 }
}
```

| Node | Meaning |
|------|---------|
| `bones { bone <name> [parent=<name>] [deform=#false] { head x y z; rot x y z; length l } }` | The skeleton, one bone a line, in any order (the importer puts parents first). `head` is where the bone starts, in model space (metres, Y up); `rot` is the bone's rest orientation in model space as XYZ Euler degrees (about X, then Y, then Z, as Blender's), left out when zero; `length` how far the tail is along the bone's own Y axis (for drawing). These are Blender's bone frames: the bone's Y axis runs along it and its X/Z axes are where Blender's roll put them, so a joint's local rotation is the same number as in a glTF export of the same armature. `deform=#false` marks a bone that moves no vertex (a helper or `_End` leaf). |
| `clips { clip <name> "<path>.anim" }` | The animation clips the mesh plays, each a `.anim` file (below), its path relative to the `.mesh`. The clip's name is the name a game finds it by. A variant's (a kit's) are its own, `over=<parent clip>` making one a layer of edits on the parent's ("Variants", "A variant's own clips"). |
| `v x y z { w <bone> <weight> ... }` | A vertex's skin weights (optional children of `v`): the bones by name and how much each moves it. Written as 0..1 to 0.001, summing to 1. |

What the importer does with a rig:

- **Skeleton:** a bone's model-space rest matrix is its `rot` then its `head`; a joint's local rest
  pose is that relative to its parent's, its inverse bind
  the inverse of the model-space matrix. The `[mesh]` options of the `.meta` (`yaw`, `height`,
  `origin`) go into the skeleton's root transform; `animation_rate` (default 30) is the rate
  clips are baked at. Clips come only from the `clips` node's `.anim` files. `clips = false` leaves them
  out of the asset: for a variant whose game plays its parent's clips on the same skeleton.
- **Weights:** per vertex the 4 strongest weights on deform bones are kept and renormalised (the
  GPU takes 4); weights on a bone that isn't there or has `deform=#false` are dropped; a vertex left
  with none follows the first root bone. Each case is one warning with its count.
- **Geometry** is the static mesh's (triangulation, normals, palette UVs), except that two corners
  share a GPU vertex only when they are the same source vertex: coincident vertices with different
  weights stay apart. Sockets are on bones (below, "Sockets on bones"), not geometry.
- **Errors** (nothing imports, `file(line,col)`): a bone whose parent isn't a bone, parents that
  make a cycle, more than 128 bones (`SkinnedMesh.MaxJoints`, the GPU joint palette's width).
  A bone named twice is a warning; the second is ignored.

For an editor showing or posing a mesh without exporting it, `RigImporter.BuildRig(mesh,
diagnostics)` gives a `Rig`: joints parents first (`BoneNames`, `Parents`), each joint's
model-space rest matrix (`RestModel`, `Head`, `Tail`), local rest poses and inverse binds, and per
source vertex 4 joints and weights (`VertexJoints`, `VertexWeights`; `UpdateVertex` re-reads one
vertex after an edit, from the mesh or from weights given; `SameSkeleton` tells a rig built again
for new weights only). `MeshFile.WithWeights` and `MeshFile.WithWeight` (auto-normalise: at
most 4, summing to 1, the painted bone kept) are what weight paint writes. `RigImporter.BakeClips` gives the clips as `AnimationClip3D`, and
`SkinnedMesh.ComputeSkin` / `SkinPosition` (static, any skeleton) pose it on the CPU.

### Sockets on bones

In a rigged mesh a socket may name the bone it is on:

```kdl
sockets {
    socket muzzle bone=weapon { position 0 0.62 0.03; rotation -90 0 0 }
    socket ground { position 0 0 0 }
}
```

- **On a bone** (`bone=<name>`): `position` and `rotation` are relative to the bone's **rest
  frame** (its `head` and `rot`: Y along the bone, X/Z where the roll put them), in the same Euler
  notation as everywhere (degrees, X then Y then Z). The socket's frame is its rotation, then its
  position, then the bone's frame, so it follows the bone however a clip poses it, and stays
  where it was on the bone when the rest pose changes.
- **On no bone** (no `bone=`): in model space at rest, bound to no joint (not to the root bone):
  it doesn't move with the clips, only with the asset's root transform (the `.meta`'s yaw, height,
  origin). Bind it to the root bone with `bone=<root>` to follow root motion.
- **Static meshes** are as they were: model-space sockets as degenerate-triangle primitives. A
  `bone=` in a mesh without bones is a warning (the socket is in model space), and a name given
  twice is a warning there.
- **Errors** (rigged; nothing imports, `file(line,col)`): a socket on a bone the mesh doesn't have,
  a socket name given twice. A variant inherits its parent's sockets (an error in one names the
  parent's file); it can't have its own `sockets`.

**Import:** a rigged mesh's sockets are no geometry: they go into the SkinnedMesh's optional
`SCKT` chunk (after `RGDL`; an asset without one, as every older file, loads with no sockets, and
an older reader stops before it): per socket its name, joint index (-1: none) and its local
matrix (the frame relative to the joint's rest frame; the bone's rest frame is the joint's model
rest matrix, so the local matrix is exactly the file's rotation and position).

**Runtime** (`src/NoZ.Graphics3D/Meshes/SkinnedMesh.Attach.cs`): `SkinnedMesh.Sockets`
(`SkinnedMeshSocket`: `Name`, `Joint`, `Local`), `FindSocket(name)` (an index, or -1: call it at
load and keep the index), `SocketMatrix(index, world)` (the socket's model-space frame from a
pose's joint matrices, `ComputeWorld`'s, root transform included: `Local * world[Joint]`, or
`Local * RootTransform` for joint -1), `SocketRestMatrix(index)` and the static
`SocketMatrix(socket, world, root)` for any skeleton. Nothing allocates per frame.

**Editor:** the sockets show with the bones (a dot and its three short axes, a held prop's as a
small grey dot without axes) where the pose shown puts
them, in View, Animate and the pose preview; Animate at the Bind Pose moves and turns them (below,
"Editing the rig at rest"). Script:
`meshrig sockets`, `meshrig expect socket <name> x y z [tol]`.

### Props

A rigged mesh can hold other meshes, each bound to one of its bones or sockets:

```kdl
props {
    prop rifle "../weapon/rifle/rifle.mesh" bone=weapon
    prop shotgun "../weapon/shotgun/shotgun.mesh" bone=weapon
    prop scope "scope.mesh" socket=rail_rear { position 0 0.01 0.02 }
}
```

The path is relative to the file that names the prop. A prop binds to the holder's own bones and
sockets (not to another prop's); a variant's or a kit's own props bind to the bones and sockets
it inherits (below, "A variant's own props").

**Placement offset.** A child `position x y z; rotation x y z` places the prop relative to its
bind, in the bind's frame (metres; XYZ Euler degrees as a socket's, each left out when zero, the
whole block left out when both are). It is how a prop is moved without moving the bone or socket
it is on: two optics on one rail, a magazine nudged into its well. The editor writes it (below,
"Editing the rig at rest").

**Scale.** A child `scale s` (one number above 0, the same on every axis; left out when 1) draws
the prop at that size about its own origin: a keg made at its real size carried smaller on a
figure's back. It goes with `position` and `rotation` in the block and is allowed on any holder.
`position`, `rotation` and `scale` are the block's only children.

**Its own clip.** `clip=<name>` on the `prop` node (a property, like `bone=`; left out: none)
names one of the prop's own clips (its file's `clips`) to run while it is held, on the prop's own
clock, whatever the holder plays: the skull on the mage's staff bobbing under every figure clip.

```kdl
prop staff "../prop/mage_staff.mesh" bone=RightHand clip=bob
```

A holder clip that keys the prop's bones itself (`bone "staff/skull" { ... }`, or edits on one)
wins for that prop: under it the prop's clip doesn't run. Errors at the `prop` node: a clip the
prop doesn't have (the message lists its clips), `clip=` on a static prop (no bones, no clips); an
empty `clip=` is a parse error. Allowed on any holder (a variant's or a kit's own props too).

A prop keeps its own asset: its geometry is never merged into
the holder's, and the game draws it from its own `SkinnedMesh` (a prop with bones) or `Mesh` (a
static one). What the holder takes from it:

- **Its bones**, as non-deform bones of the holder named `<prop>/<bone>` (`rifle/mag`), under the
  bind bone (a prop's root bones are children of it; for `socket=`, of the socket's bone). The
  holder's clips and their edits key them like any bone (`bone "rifle/mag" { t ... }`; `s` too),
  so one clip moves the hands and the magazine. A clip that doesn't key them leaves them at rest
  relative to the bind, so several props can share a bone (the rifle and the shotgun on
  `weapon`; a shotgun clip leaves `rifle/mag` where it is on the gun). Weight paint can't paint
  them (no vertex of the holder is theirs), and the ragdoll's automatic bodies skip them; a body
  that names one is kept (with the usual warning that it moves no deform bone). Under the
  ragdoll they follow the body their bind bone follows.
- **Its sockets**, as `<prop>/<socket>`: one on a prop bone is on the matching holder bone, one in
  the prop's model space is on the bind (the bind's frame composed in).
- **Nesting:** a prop's own props come along under its name: the rifle holding `magazine` on its
  `mag` bone makes the holder's prop `rifle/magazine`, its bones `rifle/magazine/<bone>`, its
  sockets `rifle/magazine/<socket>`.

**Rest frames.** The prop's model space is placed on the **bind frame**: the bind bone's rest
frame (its `head` and `rot`), or for `socket=` the socket's frame on its bone (or, for a socket
on no bone, in the holder's model space). A prop bone's rest frame in the holder is its rest
frame in its own file's model space times the bind frame:

    holder rest(prop/b) = rest(b in the prop's file) * offset * bind
    bind = bone rest frame                      (bone=)
         = socket local * socket's bone rest    (socket=)
    offset = R(rotation) * T(position)          (identity without one)

and with a `scale s` (S = a uniform scale by s) the prop bones stay rigid frames with their heads
where the scaled prop has them, `S⁻¹ * rest(b) * S * offset * bind`; a vertex `v` is at
`v * S * offset * bind`, and its sockets and nested props are in the scale too (a nested prop's
size is its own scale times its holder prop's). Clips key the holder's (rigid) prop bones as
ever, so a translation key moves a part as far as on the unscaled prop.

so the prop's origin sits at the bind bone's head with the prop's +Y along the bone (Blender's
bone axis), and a prop vertex `v` at rest is at `v * bind` in the holder. A prop's own `.meta`
import options (`yaw`, `height`, `origin`) don't apply to it as a prop (a warning names them):
author the prop in the frame it is held in. A static prop is carried rigidly by its bind.

**Errors** (`file(line,col)` at the `prop` node; one inside a prop file quotes that file's
position too): the file missing or not reading, a cycle (a prop holding its holder, directly or
through others), an unknown bone or socket, a name that clashes with a bone or socket the holder
already has (a prop named twice is a parse error), more than 128 bones in all, props in a
mesh without bones, and a `clip=` the prop doesn't have or on a static prop; at the `scale` node a scale that is not one number above 0. A name can't
contain `/`.

**A variant's own props.** A variant (or a kit) inherits its parent's props and may hold props of
its own in its `props` node: the scout's spear on the figure, a keg on the digger's back.
They bind to the parent's bones and sockets (not to an inherited prop's), their paths are
relative to the variant's file, and the resolved mesh has the parent's props first, then the
variant's own (their bones `<prop>/<bone>` and sockets `<prop>/<socket>` after the parent's; the
128-bone limit is on the total). A name the variant inherits (a prop, bone or socket of the
parent) is an error at the `prop` node, `file(line,col)`, naming the parent; so is a bone or
socket the parent doesn't have. The inherited props are not the variant's to change (the editor
names the parent's file for them). The parent's clips play the own props' bones as any prop's
(unkeyed, they stay at rest on their bind); a variant's own clips may key them ("Variants", "A
variant's own clips").

```kdl
version 1
parent "figure.mesh"
palette palette
items {
    item "figure/items/figure_tunic.mesh"
}
props {
    prop keg "../prop/kit_keg.mesh" bone=Spine2 { position 0 0.1 -0.2; scale 0.62 }
}
```

**Import:** the holder's `SkinnedMesh` gets the props' bones in its skeleton (joints, by depth
then file order as ever; a variant's or a kit's joints start with its parent's, in the parent's
order at the parent's indices, and its own props' bones come after them, by depth then file order
among themselves, so its surface names the same joint indices as the parent's and a game can pose
the body and draw the kit with that palette: `SkinnedMesh.SkinJointCount`, one past the highest
joint a vertex names, is what `Shapes3D.SkinnedMesh` needs of the palette span it is given) and the optional `PROP` chunk after `SCKT`: per prop (nested ones after
the prop they are in) its name, its asset's name (the file's name), whether it is skinned, the
joint and socket it is bound by, its `Local` (its model frame relative to that joint: identity
for `bone=`, the socket's frame for `socket=`, the placement offset composed in first:
`offset * socket local`, with a scale `S * offset * socket local`; a nested prop's offset composes
through its holder prop's), the prop it
is nested in, and its **joint map**
(per joint of the prop's own skeleton, the holder joint that drives it). An asset without the
chunk loads with no props.

A prop's own clip is baked onto the holder's skeleton after the holder's own clips, as a clip
named `<prop>/<clip>` (`staff/bob`; a nested prop's `<holder prop>/<prop>/<clip>`) with its own
length and frames at the holder's sample rate, keying only the prop's bones (each key renamed to
the holder bone driving it, a scaled prop's translations in its size). The optional `PCLP` chunk,
last and written only when some prop has a clip (so a mesh without one is byte for byte as
before), gives per prop its clip's index in `Clips` (-1: none) and, with one, its loop flag (its
`.anim`'s `loop`), the holder joints it keys, and the holder clips that key the prop's bones
themselves (decided here, once). A file without the chunk loads with no prop clips. The prop's
`.anim` is a source dependency of the holder: changing it re-exports the holder.

**Runtime** (`src/NoZ.Graphics3D/Meshes/SkinnedMesh.Attach.cs`), all allocation-free per frame,
the indices found once at load:

| Member | |
|--------|-|
| `SkinnedMesh.Props` (`SkinnedMeshProp`: `Name`, `Asset`, `Skinned`, `Joint`, `Socket`, `Local`, `Parent`, `JointMap`, `Scale` and `Scaled`, read from `Local`'s row length: 1 exactly for a rigid frame) | the props |
| `FindProp(name)` | an index, or -1 (load time) |
| `ComputePropSkin(prop, world, propMesh, skin)` / `(prop, world, propInverseBind, skin)` | a skinned prop's palette from the holder's pose: `skin[k] = propIB[k] * world[JointMap[k]]`, scaled `propIB[k] * S * world[JointMap[k]]` (keyed scale comes through) |
| `ComputePropWorld(prop, world, propWorld)` | the prop's joints in the holder's model space (to pose the prop's own sockets): `world[JointMap[k]]`, scaled `S * world[JointMap[k]]` |
| `SkinnedMeshProp.Clip`, `ClipLoops`, `ClipJoints`, `KeyedBy` / `IsKeyedBy(holderClip)`, `HasClip` | the prop's own clip (an index into `Clips`, -1: none), as the `PCLP` chunk gives it |
| `SamplePropClip(prop, holderClip, propTime, local)` | after the holder's clip (`holderClip`, an index: `FindClipIndex`; -1: none) was sampled into the local poses, before `ComputeWorld`: the joints the prop's clip keys, at `propTime` on the prop's own clock (wrapped when it loops); nothing when the holder's clip keys the prop itself; true when it wrote |
| `PropMatrix(prop, world)` | the prop's model frame: `Local * world[Joint]`, the scale in `Local` (a static prop is drawn there) |

`world` is the holder's `ComputeWorld` output (its root transform included), so a prop is drawn
with the holder's world transform. Loadout attachments that come and go (an optic, a laser) can
be props too (rifle.mesh holds every attachment on the socket it mounts on, to place them in the
editor): a game that shows one at a time draws only the chosen ones, each at its `PropMatrix`
(the offset is in `Local`); one that mounts a separate asset on the socket itself
(`SocketMatrix`) doesn't see the offset.

**Editor:** the props are drawn on the holder where the pose puts them (each prop's own file and
palette, CPU-skinned by the holder's joints), in View, Animate, the pose preview and Ragdoll's
Play. A prop with its own clip runs it in the pose preview over whatever holder clip is shown,
on its own clock (it keeps going while the holder clip is paused; the holder clip wins when it
keys the prop); at the Bind Pose everything is at rest. Prop bones show in the bone lists under `prop <name>`; Animate selects and keys them. The
mesh editor's outliner lists the props (PROPS; a variant's or a kit's inherited ones tagged
`parent`, its own after them); the BIND POSE inspector's Open (the prop selected) or
a row's right-click menu opens the prop's document (an inherited one's menu also opens the file
that holds it); the
workspace inspector's STATISTICS counts them. A change to a prop
file (or a nested one) re-exports the holder and takes it into an open holder at once; so does a
change to a variant's own prop file, or to its `props`. Script:
`meshrig props`, `meshrig expect prop <name> <vertex> x y z [tol]`.

**In the game** a held prop can be drawn as its own instance (`SkinnedMesh.ComputeHeldPropWorld(prop, holderWorld, propMesh, propLocal, propWorld, out root)`): the prop's own mesh and pose at `PropMatrix` on the holder's bone, equal to the baked `<prop>/<bone>` joints at rest; `HolderPoseToProp` turns a holder clip's key on a prop bone into the prop's own pose. It plays the prop's clips by name (`Animator3D`, `src/NoZ.Graphics3D/Animation/Animator3D.cs`): `clip=` is the default from the holder's spawn; a prop clip named as a holder clip starts when the holder starts it, once (`loop` off: back to the default after, 0.18 s blend) or looping. The `.anim`'s `loop=#true` is baked as the SKMS chunk `CLOP` (a byte per clip, last, only when one loops; `AnimationClip3D.Loop`); a default without `loop` plays once and holds its last frame, and the import says so. The baked joints stay in the holder's file for the editor and the first-person weapon.

### Editing the rig at rest

Animate mode (6) with **Bind Pose** shown edits the rig itself instead of a clip's keys: the bones'
rest frames, the sockets and the props' placement and scale; on a variant or a kit, its own props
only. A mesh without clips (a gun holding its
parts) enters 6 at the Bind Pose; one with clips enters on the clip shown (a mesh just opened: its
first), and at the Bind Pose when the Bind Pose is what was chosen (its row in View, Escape) and
still shown. In Animate the outliner's Bind Pose row (ANIMATIONS) goes to rest editing (a clip row
goes back to the clip). The strip along the bottom (the timeline's place) and the inspector's BIND
POSE section say "Bind Pose: editing the rig".

**Straight from View.** In View with the Bind Pose shown, a bone picked in the outliner and G / R
pressed over the view enters Animate at the Bind Pose with it selected and starts the transform at
once. A socket, prop, effect or camera is moved in View itself, where the clip shown draws it,
and the move is kept as the same offset on its bind (graphics3d README "Placing in View"). Entering
the Bind Pose any way takes what was picked before as the selection, and its row shows selected.

- **Selecting:** one bone, socket or prop. A click in the view picks the bone under the cursor
  (while the bones show), else a socket's dot (while the sockets show), else a shown prop's
  surface; nothing clears (Escape too). The outliner's rows pick too, and a second click on a row
  keeps it selected (bone, socket, prop, effect and camera rows alike); outside Animate a PROPS,
  SOCKETS, EFFECTS or CAMERAS row selects it in View instead. The selected prop shows its axes at
  its origin.
- **G / R** (the shared transform: X / Y / Z lock, on the selection's own axes with Local (L), typed values, Ctrl snaps, Escape or right click
  cancels; one undo step each): a **bone** moves or turns its rest frame, its
  child bones, its sockets and the props on it with it; the mesh doesn't move (the inverse binds
  are made from the new rest, Blender's armature edit mode). A **socket** moves in its bone's
  frame (its props follow). A **prop** changes its placement offset. **S** scales a selected prop
  (its `scale`, typed values as G / R; on a bone or socket it does nothing). The inspector shows
  the same numbers as fields: a bone's `head` and `rot`, a socket's bone, position and rotation,
  a prop's asset (with Open), bind, offset and scale, and a skinned prop's **Clip** (a choice of
  the prop's own clips, or none).
- **Alt+G / Alt+R** put the selected prop, socket or own effect back on its bind: Alt+G sets its
  offset `position` to `0 0 0`, Alt+R its `rotation`, the other kept, one undo step each (the
  same edit as `0 0 0` typed in its field: a prop with neither writes its line without the
  `{ }` block). Wherever the mouse is. In View they clear the selected socket, prop, effect or
  camera there; in Animate on a clip the keys stay the "no change" edit key of the
  selected bone ("Edits").
- **Props:** PROPS' "+" (a rigged mesh, a variant or a kit: the prop goes in this file) picks a `.mesh` from the asset browser: a new
  prop on the selected socket, else the selected bone, else the first root bone, named after the
  file without the holder's name (`rifle_scope` on rifle.mesh is `scope`), unique. The inspector's
  Bind button lists the mesh's own sockets and bones (a variant's: its parent's) to bind the
  selected prop to (its offset and scale are
  kept, relative to the new bind). X / Delete at the Bind Pose or in View, a row's menu (right click) or the
  inspector's button removes it; Tab with it selected opens it. A prop's eye hides it for the editor session (not saved).
- **Read-only:** a held prop's own bones and sockets (`rifle/mag` in arms.mesh) and a nested
  prop's placement belong to the prop's file: G / R are refused and the inspector names the file
  to edit. A variant's rig and its inherited props are its parent's: every other rest edit on a
  variant or a kit is refused naming the parent's file (an inherited prop's menu and inspector
  open it). Ctrl+S on a variant or a kit writes its `props` block only (parent, items, surface
  and `.meta` as they were).
- **Said, not silent:** G / R / S that move nothing say why in a note in the view (two lines, above
  the strip, a few seconds; also logged): nothing selected, a read-only selection and the file to
  edit, S on a bone, socket or camera, the mouse not over the view (the keys act on the view under
  the mouse, as everywhere), and on a clip a socket, effect or camera selected ("moved in View"),
  no bone, S, or clips that take no keys (a variant's, a take, LIVE). In View the same note answers
  a picked thing that can't move (read-only, a kit's item or body, S where nothing scales, a bone
  on a clip), and View stays. A refused rig edit from a field or a verb is a note too. So is an
  Alt+G / Alt+R that clears nothing: already `0 0 0` ("Prop staff has no offset"), read-only, a
  bone, a camera or nothing selected, and on a clip no bone selected.
- Positions are kept to 0.01 mm and angles to 0.0001 degrees; a move without a turn keeps the
  angles as written. Ctrl+S writes the `.mesh`.

Script verbs (`meshbind` is the same verb; `rest` still works for `bind`): `meshrest bind | select bone|socket|prop <name> | select none | move <m> [axis x|y|z]
| rotate <deg> [axis x|y|z] | scale <factor> (a prop) | set bone|socket <name> x y z [rx ry rz] | info | remember`, with
`meshrest expect bind on|off | selected bone|socket|prop <name>|none | bone <name> x y z [tol] |
socket <name> x y z [tol] | refused <text> | note <text>|none | vertices same | prop <name> moved x y z [tol]`
(`note`: the note the view shows now); and
`meshprops list | add <name>|- <path> bone=<b>|socket=<s> | remove <name> | bind <name>
bone=<b>|socket=<s> | offset <name> x y z [rx ry rz] | scale <name> <s> | clip <name> <clip>|none |
cliptime <s>|off | browse` (on a variant or a kit, its own props; an inherited one is refused with
the file that holds it; `cliptime` pins the props' clock for shots, `off` lets it run), with
`meshprops expect prop <name> bound <bone|socket> [offset x y z [rx ry rz] [tol]] [scale s] [clip <c>|none] |
count <n> | none <name> | own <name> | inherited <name> | joint <joint> above <joint> <dy> [tol]` (the
last, posed: one joint's head that far above another's, logged either way). `meshkit info` lists
each prop's clip. The axis letters
are the engine's (Y up), as every transform's.

### Cameras

A mesh can say where it is seen from: a first-person view model's eye, a turntable's angle.

```kdl
cameras {
    camera eye fov=54 { position -0.02149 0.02091 0.0069; rotation -3.3975 -176.4741 0 }
}
```

- **Frame:** `position` and `rotation` in the mesh's file space (socket notation: degrees, X then
  Y then Z, left out when zero), or on a bone's rest frame with `bone=` (it follows the bone as a
  socket does). The camera looks along its local **-Z** with **+Y** up.
- **Lens:** `fov` is the vertical field of view in degrees (1..170, always written); `near` and
  `far` default to 0.01 and 10 m and are written only when they differ.
- The local frame is Blender's and glTF's camera frame (-Z forward, +Y up); `fov` is always
  vertical (Blender's sensor fit may make its angle horizontal).
- Names are unique (a name given twice is a warning in the text, an error at a rigged import, as
  an unknown bone is). A mesh without bones has cameras too (parsed, written, edited and shown in
  the editor; the static Mesh asset has no chunk for them). A variant inherits its parent's.

**Import:** a rigged mesh's cameras go into the SkinnedMesh's optional `CMRA` chunk (after
`PROP`; older files have none, older readers stop before it): name, joint (-1: none), local matrix
(relative to the joint's rest frame, or the bind space), fov, near, far.

**Runtime** (`src/NoZ.Graphics3D/Meshes/SkinnedMesh.Cameras.cs`): `SkinnedMesh.Cameras`
(`SkinnedMeshCamera`: `Name`, `Joint`, `Local`, `FovY` degrees, `FovYRadians`, `Near`, `Far`),
`FindCamera(name)` (an index or -1; at load), `CameraMatrix(index, world)` (posed, root transform
included), `CameraRestMatrix(index)`, `CameraView(frame)` (its inverse: model to eye) and
`Projection(camera, aspect)` (reversed-Z, `Graphics3D.Perspective`). A view model drawn as its
camera sees it: `model = Invert(CameraRestMatrix(i)) * motion * cameraToWorld`, projected with
`Projection(Cameras[i], aspect)`. Nothing allocates per frame.

**First-person arms** put their camera where the game's eye is, so that the editor shows them as the player sees them. A
game that places its arms by a transform of its own writes that transform's inverse here: in file space the rotation
(-pitch, -yaw - 180, 0) for a mesh turned 180 degrees at import, the position its translation with X and Z negated
(`MeshCameraTests` checks one).

**Editor** (`MeshEditor.Cameras.cs`, `View3D.Lens.cs`):

- The outliner's **CAMERAS** section (a mesh with cameras): a row per camera with its fov, the
  look-through toggle (radio: one active camera, or none) and its eye (shows or hides its
  frustum: the pyramid to the 16:9 frame and a triangle over its top for up; editor session).
  A click selects it (orange; the active one is blue): the inspector's CAMERA fields (fov, near,
  far, position, rotation; one undo step each), F frames it. "+" adds one at the origin looking
  -Z, fov 54 (`camera`, `camera2`...); a mesh without cameras has the "+" on its MESH header.
  X / Delete (View and Bind Pose), the row's menu or the inspector's button removes the selected one.
- **Inset:** while a camera is active, the view's bottom right corner (30 % of its width, 16:9)
  shows what it sees: the shown meshes and props in the current pose, Material Preview whatever
  the view's shading (Studio light, or the scene world when on), no grid, bones or overlays,
  under a thin frame and its name. It renders offscreen (a UI Scene: the workspace's render
  texture machinery) only when the view draws, nothing while no camera is active; it takes no
  clicks. The toolbar's camera button (a mesh with cameras) turns it on for the last active
  camera (the first one at first), or off.
- **Numpad 0** looks through the active camera (none: the first becomes active) and back:
  the camera's field of view fills a 16:9 frame in the view, outside it darkened (Blender's
  passepartout) and outlined, its name over it. Selecting and G / R still work; orbit, pan,
  zoom, fly, a named view or frame leave it from where the camera is (Blender's). A camera's
  roll isn't shown.
- **Crosshair:** the camera view and the inset both show a small crosshair at the frame's
  centre, the camera's optical axis (where the game aims): a plus with a centre gap, off-white
  over a thin dark outline, drawn on top; the inset's is smaller with a smaller inset.
- **At the Bind Pose** (Animate at the Bind Pose) a camera is one more thing to select (its row, or a click on its
  eye in the view): G / R move and turn it as a socket (on its bone's frame), its fields are in
  the BIND POSE section.

Script verbs: `meshcamera list | info | add <name> [fov] | remove <name> | select <name>|none |
active <name>|none | view on|off | inset on|off | eye <name> on|off | set <name> fov <f>|near
<n>|far <f>|pos x y z|rot x y z`, with `meshcamera expect active <name>|none | view on|off |
selected <name>|none | camera <name> pos|rot x y z [tol] | count <n> | refused <text> | inset
rendered | crosshair centred` (drawn this frame, on the camera's axis); at the Bind Pose `meshrest select camera <name>` and `meshrest expect selected camera <name>`.
The editor's screenshot includes the inset.

### Team colours

One mesh and one palette can be worn in several colours. A draw's `shift` (`Shapes3D.Mesh`,
`Shapes3D.SkinnedMesh`) is added to the texture's v, so the same faces take their colours from other rows of
the palette. That is all the engine does: it knows no teams and keeps no rows free, and the editor always
shows a mesh in the colours its file names.

A game that wants it:

- gives each scheme whole rows of the palette's gradients, every scheme with the same columns in the same
  order (`gradient <slot> <name>`): what is the team's differs between them, skin and shoes are the same;
- colours the mesh with the gradients of **one** scheme only: a face on any other moves off its colour too;
- draws it with `shift` = the rows between that scheme and the wearer's, over the palette's rows.

A colour that one scheme gets, every scheme needs in the same column. The import checks none of this: a test
of the game's own can.

## Ragdoll

A rigged mesh may say how it falls: a `ragdoll` node lists physical bodies on some of its bones,
each a capsule with a mass, and how each is jointed to the body above it. It is plain physical
data for any solver (rigid bodies, or points and constraints): the engine only carries it to the
game (`SkinnedMesh.Ragdoll`, a `RagdollData`; null when the mesh has none, and a game falls back
to its own default).

```kdl
ragdoll {
    body mixamorig:Hips { radius 0.08; length 0.1828; mass 7 }
    body mixamorig:Spine1 { radius 0.08 0.0467; length 0.1573; offset 0 0.0564 0; mass 8; ball swing=25 min=-45 max=37 }
    body mixamorig:Neck { radius 0.0467 0.0667; length 0.2912; mass 3; ball -0.571 0.769 0.287 swing=50 min=0 max=0 }
    body mixamorig:LeftArm { radius 0.05 0.04; mass 1.5; ball }
    body mixamorig:LeftForeArm { radius 0.04 0.0333; mass 1.2; hinge 0.231 0 -0.973 min=-20.7 max=101.5 }
}
```

| Node | Meaning |
|------|---------|
| `ragdoll { body ... }` | The bodies, one a line, in any order (the importer puts them in skeleton order, parents first). It comes after `clips`. |
| `body <bone> { ... }` | A body on a bone, by name; one body per bone. A bone without a body moves with the body on its nearest ancestor bone (the hand with the forearm, the head with the neck); a body's **parent body** is that same nearest body above it. A body with no body above it is a root (usually the hips). |
| `radius r [end]` | The capsule's radius at its start and, when a second value is given, at its end (a tapered capsule); one value is both. Required, above 0. |
| `length l` | How far the capsule runs along the bone's Y axis (the bone's direction). Default: the bone's `length`. A capsule is a segment from its start to that far along, its radius around it. |
| `offset x y z` | Where the capsule starts, in the bone's rest frame. Default `0 0 0`: the bone's head. |
| `mass m` | The body's own mass in kg, above 0. Required. Not a share and not per point: the whole body (its capsule and every bone that follows it, the hand with the forearm) weighs `m`, and a solver spreads it over that body's own particles or gives it to its rigid body. The ragdoll weighs the sum (figure: 33 kg, the game's built-in humanoid table: pelvis 7, chest 8, head 3, upper arm 1.5, forearm 1.2, thigh 2.6, shin 1.6, foot 0.6). |
| `ball [x y z] [swing=s] [min=a] [max=b]` | The body's joint to its parent body is a ball: the body's bone Y axis stays within `swing` degrees (0..180, default 180) of the cone axis `x y z` (in the bone's rest frame, carried by the parent body; default `0 1 0`: the bone's rest direction), and its twist about its own Y axis stays within `min`..`max` degrees (default -180..180). |
| `hinge x y z [min=a] [max=b]` | The joint is a hinge about the axis `x y z` (the bone's rest frame; need not be unit, must not be zero): the body turns `min`..`max` degrees about it (right-handed; default -180..180). For knees and elbows. |

Units and frames:

- **Lengths** (radius, length, offset) are the `.mesh`'s model units, the bones' (metres). At
  runtime they are the skin's bind space, the space `InverseBindMatrices` map from: the `[mesh]`
  import options (yaw, height, origin) act through the skeleton's `RootTransform`, so a game scales
  them by its scale as it does the bones.
- **Angles** are degrees in the file, radians in `RagdollData`, and every one is measured from the
  rest pose: 0 is the pose the bones are written in. A joint's pivot is the body's bone head.
- **Twist** is the turn about the body's bone Y axis left once the swing (the bone's Y moving away
  from the cone axis) is taken out, 0 at rest; positive is right-handed about the bone's Y.
- **Axes** are in the body's bone frame at rest (the `rot` frame: Y along the bone, X/Z where the
  roll put them). A hinge axis is fixed in both bodies; a cone axis turns with the parent body.
- **No joint** (a non-root body with neither `ball` nor `hinge`): a free ball (swing 180, twist
  -180..180). A joint on a root body is ignored (a warning).

Errors (nothing imports; every one is listed with its `file(line,col)`): a body on a bone the mesh
doesn't have, two bodies on one bone, a radius or mass not above 0, a negative length, `min` above
`max`, a swing outside 0..180 or an angle outside -180..180, a zero axis. A body without `radius`
or `mass`, or a hinge without its axis, doesn't parse. Warnings: a body that moves no deform bone
(neither its bone nor any bone that follows it deforms the mesh), a joint on a root body, a second
joint on a body, unknown nodes and properties.

The asset: the importer (`RigImporter.BuildRagdoll`) resolves the bones to joint indices and
writes the ragdoll as the SkinnedMesh's optional `RGDL` chunk, after the clips (and after `MRKS`).
An asset without one, as every older file, loads as before
with `Ragdoll` null; a reader stops at a chunk it doesn't know, so older readers ignore it.
`RagdollData` (`src/NoZ.Graphics3D/Ragdoll/RagdollData.cs`, built at load, read without allocating):
`Bodies` (`RagdollBody`: `Bone`, `Parent` body, `Radius`, `EndRadius`, `Length`, `Offset`, `Mass`,
and the rest capsule `RestStart` / `RestEnd`), `Joints` (one per body, `RagdollJoint`: `Type`
None for a root, Ball or Hinge, unit `Axis`, `SwingAngle`, `MinAngle`, `MaxAngle` in radians, the
rest `RestPivot` and `RestAxis`), `BoneBody` (per skeleton joint, the body it follows, -1 for a
bone above every body), `FindBody(bone)` and `TotalMass`.

### Editing the ragdoll

The mesh editor's **Ragdoll mode** (7, or the toolbar button after Animate; a rigged mesh only;
` and 1 to 6 leave it as in the other modes) edits the block. The mesh in its rest pose with its
bones, every body a translucent tapered capsule drawn depth-aware over the skin (what the skin
hides fainter), the selected one orange with its joint's limits: a ball its cone (gold, on its
axis, at `swing`) and its twist arc (light blue, `min`..`max`), a hinge its axis and its
`min`..`max` arc. One body is selected at a time: click a capsule or a bone, or a bone in the
outliner (bones with a body are marked; its RAGDOLL section lists the bodies). Shift+A adds a body on the
selected bone, fitted to the skin around it (Auto-generate's rules for one body); X deletes it.
Handles drag the start radius, the end radius, the length, the cone's edge (swing) and the arc
ends (min, max); S scales the radius through the shared G / R / S transform (typed values work).
The inspector has a field for every value, the total mass (typing one rescales every body's mass
in proportion), Symmetry, Auto-generate and Copy from.

- **Symmetry** (on by default): an edit to a body edits its partner too: the bone whose name has
  the other side (`Left`/`Right`, `.L`/`.R`, `_l`/`_r`, any case, the side as a prefix, suffix or
  inside a Mixamo name, or a last `L`/`R` as in `HemL`: the engine's `BoneSides`), mirrored across X = 0: offsets and cone axes by the mirror, a hinge axis
  by minus the mirror (its `min`/`max` kept), a ball's twist range `min..max` to `-max..-min`;
  only the fields the edit changed are copied (radius stays the partner's own when the mass
  changes). A partner without a body gets one. `meshragdoll unpaired` lists bones with a side and
  no partner.
- **Auto-generate** replaces the ragdoll (one undo step): bodies on the major bones (by name,
  else by the hierarchy's shape), radii from the 40th percentile of the skin's distances from the
  bone, masses by part from the game's built-in humanoid table (not scaled by height), and the
  built-in's joints (knees hinges 0..130, the rest balls). The rules are at the top of
  `MeshRagdollAuto.cs`.
- **Copy from** another rigged `.mesh` copies its ragdoll by bone name (one undo step); bodies
  whose bone this mesh doesn't have are logged and left out.

Every change is one undo step and undoes exactly; Ctrl+S rewrites only the `ragdoll` block's lines
when nothing else changed (comments and spacing elsewhere kept). The script verb `meshragdoll`
does the same from a script (src/NoZ.Editor.Graphics3D README, "Mesh ragdoll").

A prop with no ragdoll of its own drops with one derived at load (`RagdollRig.ForProp`: one capsule along its longest extent, radii the widest in each end's fifth, 1.2 kg/m within 0.2–20 kg). The Ragdoll mode (7) is offered on a rigged prop: Shift+A on its bone fits that one body; Auto-generate is for humanoids (on a staff it would put a "hips" body on the last bone).

## Swing

What swings on a rigged mesh by itself (hair, a tail, a coat's hem, a loose jaw) hangs on bones of its own that no clip moves; the
engine turns them last (`Swing3D`, `src/NoZ.Graphics3D/Animation/Swing3D.cs`). Its numbers may stand in the mesh, once for all who
read it: a game takes them from the asset, and the art tool's `check`, `ready`, `look` and films swing by the same ones.

```kdl
swing {
    body thigh_l LeftUpLeg radius=0.085 { from 0 -0.05 0; to 0 -0.38 0 }
    body thigh_r RightUpLeg radius=0.085 { from 0 -0.05 0; to 0 -0.38 0 }
    body arm_l LeftArm radius=0.05 pushes=#true { to 0.24 0 0 }
    bone Swing_Tail_1 rate=1.2 damp=0.4 weight=0.7 follows=0.28 most=40 thick=0.03 past="thigh_l thigh_r" firm=#true
    bone Swing_Tail* rate=1.6 damp=0.4 weight=0.7 follows=0.28 most=70 thick=0.03 past="thigh_l thigh_r" firm=#true
    bone Jaw rate=4 damp=0.7 most=20 { hinge 1 0 0 }
}
```

| Node | Meaning |
|------|---------|
| `body <name> <bone> radius=<m> [pushes=#true] [{ from x y z; to x y z }]` | A capsule on a bone that what swings stays out of: from and to in metres from the bone's head, **along the mesh's axes at rest** (not the bone's own). `from` left out is the head, `to` left out makes a ball. `pushes`: a limb that comes to where a bone rests, an arm beside the head: the bone gives way to it wholly. At most 16. |
| `bone <name> rate=<r> damp=<d> most=<degrees> ...` | How a bone swings, by its name, or by how names begin and a `*` at the end. **The first row that fits a bone is the bone's**, so one for a single bone stands above the one for all. At most 12 bones swing. |
| `rate`, `damp`, `most` | Swings to and fro a second; 0 swings on for ever, 1 comes back without passing its rest; the degrees it turns off its rest at the most. Required. |
| `weight` (0), `follows` (1), `thick` (0) | How much of it hangs down when the body tips, 0 to 1; how much of the body's movement it feels, 1 all, under 0 it goes ahead of the body, a jaw that shuts in a leap, down to -1; its own radius for the bodies, in metres. |
| `past="<body> <body>"` | The bodies it stays out of, with all its length: down to the next bone of its chain, or to the tip of what hangs on it. For what lies in one near its joint the end is not swung further out than clear of it, and what isn't `firm` may lie 1 cm deeper than at rest, but not with its end. A body pushes it out on the side where they met, at 5 m/s at the most on top of its own swing: a quicker limb is in it for a frame or two, and it doesn't jump. |
| `firm=#true` | It is kept as far from them as it was modelled also where a pose takes its rest into one: a cloak that a leg takes along. |
| `hinge x y z` | It turns about this axis only (the mesh's, at rest), one way from its rest: a jaw, a lid. |
| `drawn x y z` | Degrees its rest turns when the game draws it (`Step`'s `drawn`): X up in front, Y in before the body, Z up and in over it, Y and Z to its own side. In the game's axes. |

What is the default isn't written. A mesh with a `swing` is `version 4`, so that an editor from before it refuses the file: it would
pass the block over and lose it at the next save. Every other mesh keeps its version and its bytes.

**A variant or a kit** has its parent's. Its own rows come before them, one with the same name in place of the parent's, and so do its
bodies: one with a parent's body's name is that body with other numbers, for every row that names it.

**Errors** (`file(line,col)`), none of them passed over, since a misspelt body is a cloth that goes through a leg: at the row when the
file is read, a word it doesn't know, a missing or impossible number, a name twice; at import a body on a bone the mesh doesn't
have, a row that fits no bone or only such as a row above it has already, a name in `past` that is no body, a bone that hangs on
nothing, too many. A warning: a swinging bone on which nothing hangs.

The asset: `RigImporter.BuildSwing` writes it as the SkinnedMesh's optional `SWNG` chunk, the last one, so a game from before it reads
everything else. `SkinnedMesh.Swing` (`SwingData`) has it, null without one. The mesh is modelled at its size: the import option
`height` does not scale it (a warning).

**In a game:**

```csharp
var rig = SwingRig.Authored(mesh);          // once a mesh; null: it says nothing
Swing3D.Step(rig, ref state, pose, place, turn, dt, still, drawn);      // a frame, for each body
```

`rig.Set(i, row)` still changes a bone's numbers while playing, and when it is still or drawn stays the game's. A game that has its
numbers in a table of its own goes on as before, and moves a mesh over by writing its rows into the `.mesh` and taking `Authored`
where it isn't null; until then the art tool can't know them.

## Variants

A `.mesh` may name a parent mesh and share everything with it but its own surface: a figure
with other clothes or body detail on the same skeleton, clips and ragdoll (it may adjust clips or
have clips of its own: "A variant's own clips").

```kdl
version 1
parent "figure.mesh"
palette palette
ragdoll {
    body mixamorig:LeftUpLeg { radius 0.09 0.064; mass 2.6; ball 0 1 0.35 swing=72 min=-40 max=40 }
}
vertices {
    v 0.0614 0.5648 -0.0186 { w mixamorig:LeftUpLeg 0.734; w mixamorig:Hips 0.266 }
    ...
}
faces {
    f 0 1 2 gradient=figure_skin
    ...
}
```

| Node | Meaning |
|------|---------|
| `parent "<path>"` | The parent `.mesh`, its path relative to this one (the editor writes it in quotes). Top level, before the rest. |

- **The variant owns** its geometry (vertices, faces, gradients and tones, smooth faces, sharp
  edges: everything the surface has) and its skin weights, which name the parent's bones and its own. Its
  `smooth_angle` is the parent's unless it writes its own (and a parent's written one applies to
  the variant's `smooth=#true` faces as to the parent's).
- **Its own bones** (a `bones` node): bones on top of the parent's, each `parent=` a bone of the
  parent's or another of its own: hair that swings, a loose hem. Its joints start with the parent's
  at the same indices, its own come after them, and the parent's clips leave those at rest. A kit
  has none.
- **It inherits** the parent's skeleton (bone names, hierarchy and rest pose; a variant can't
  change it: other proportions are another mesh), its clips with their edits (it may layer
  edits over one or have clips of its own: "A variant's own clips"), its ragdoll and its
  sockets, and its props (it may add props of its own: "Props", "A variant's own props"). The
  format has no hitboxes or other rig-level data beyond these (an `[entity]` and
  `[mesh]` import options live in each file's own `.meta`).
- **Ragdoll overrides**: a body in the variant's `ragdoll` block replaces the parent's body on
  that bone entirely (every value: radius, length, offset, mass, joint). Bodies the block doesn't
  list are the parent's. A variant can't add or remove bodies.
- **What swings**: its own `swing` rows and bodies before its parent's ("Swing").
- **One level**: the parent is a rigged mesh that is not a variant itself. Only rigged meshes
  have variants (a static mesh has nothing to share but its surface).

Errors (nothing imports; `file(line,col)`): a `sockets` or `cameras` node in a variant
(at the node, when the file is read); its own clips' errors (below); an own bone the parent has already,
given twice, or without a parent (at the `bone`); and when the parent is resolved, at the `parent` node: a
parent that is missing, doesn't read, is itself a variant, names this mesh (a cycle) or has no
rig that builds (no bones, a bad bone parent); at the weight: a weight on a bone the parent
doesn't have (one error per bone, with its count); at the body: an override on a bone without a
parent body (or that isn't a bone of the parent), two overrides on one bone. An error in an
inherited body is the parent's, and names the parent's file.

**Import**: the importer resolves the parent (`MeshFile.Resolve`), so the asset is one complete
`SkinnedMesh` per variant: the variant's own vertices and weights on the parent's joints, the
parent's clips baked with their edits (and its own clips, below), the ragdoll with the overrides in place
(`artifacts/assets/skinnedmesh/<variant>`). The runtime knows nothing of variants. The variant's `.meta`
is its own (`[mesh]` yaw / height / origin apply to it as to any mesh; "New variant" copies the
parent's).

**Dependencies**: a variant's source dependencies are the parent `.mesh`, the parent's `.anim`
files, its own clips' `.anim` files (a layer's and the parent clip under it), every prop file (the parent's and its own, nested ones too) and its own palette: a change to one makes the variant's export stale, so a converter
run or a save of the parent (or of a clip's edits) re-exports every variant of it.

**Editing** (src/NoZ.Editor.Graphics3D README, "Mesh variants"): a variant opens showing the
whole result; its surface, UV paint and weights edit as on any mesh; the bones are read-only
there (at the Bind Pose its own props are placed, scaled, bound and removed); in Animate an
edit of a parent's clip goes into the variant's layer over it (below); in Ragdoll mode editing an inherited
body makes an override for its bone, and "Revert to parent" removes it. "New variant" in the
mesh editor's DETAILS of a rigged mesh makes one.

### A variant's own clips

A variant (or a kit) may have a `clips` node of its own, in two forms: a **layer** of edits over
one of its parent's clips, or a **clip of its own**. The mage keeps the figure's idle, run and
walk with the arm that holds the staff adjusted, and adds a cast.

```kdl
version 1
parent "figure.mesh"
palette palette
items {
    item "figure/items/figure_tunic.mesh"
}
clips {
    clip idle "figure_mage/idle.anim" over=idle
    clip mage_idle "figure_mage/mage_idle.anim" over=idle
    clip cast "figure_mage/cast.anim"
}
props {
    prop staff "../prop/mage_staff.mesh" bone=RightHand
}
```

| Node | Meaning |
|------|---------|
| `clip <name> "<path>" over=<parent clip>` | A layer: its `.anim` (path relative to the variant's file) holds only an `edits` section ("The animation format", "Edits"). The clip is the parent's clip named by `over=` (its keys, its own edits, length, markers, root speed and loop flag) with the layer's edits on top, so it follows the parent's clip as that changes. |
| `clip <name> "<path>"` | A clip of its own: a complete `.anim`, as a body's clip. |

- **Order**: a clip of either form with a name of the parent's clips replaces that clip in its
  place; a new name (`mage_idle over=idle`) comes after the parent's clips, in the file's
  order. A held prop's own clips (`staff/bob`) are baked after all of them, as ever.
- A layer's or own clip's edits may key the variant's own props' bones (`staff/skull`).
- A layer's file has no keys and no loop line: it loops as the clip under it (the loop flag is
  the parent clip's header); a layer's `fps` other than the parent clip's is a warning (its
  edits' frames are the parent clip's).
- The editor writes the node after a kit's `items` (a variant's `ragdoll`), before `props`,
  `effects` and the surface.
- **A kit's items**' clips are not the kit's: an item with a `clips` node is a warning at its
  `item` line (ignored there), as its props are.

Errors (nothing imports; `file(line,col)`): at the `clip` line, a name given twice, `over=` naming
a clip the parent doesn't have (the parent's clips listed), an empty name, path or `over=`; at
its first `bone` a layer whose file has keys of its own; at the `clip` line of a body, `over=`
(a body has no parent clip to sit on). A layer's edit keys past the parent clip's last frame are
dropped with a warning (as a paste drops them); a missing file leaves the clip out with a warning
as any missing clip (a missing layer file: the parent's clip is played as it is). A variant without a
`clips` node imports exactly as before.

**Import**: the layer is baked from the parent clip's keys, then the parent clip's edits, then
the layer's (`MeshFile.LoadClip`, `AnimFile.Layered`); a clip of its own as any clip. The
runtime sees clips like any other: the variant's `SkinnedMesh` has them by name. The game plays a
kit's layer or same-name clip in place of the body's for an enemy wearing it
(`ClientModels.MatchOutfitClips`); a new name isn't played yet.

**Editing** (src/NoZ.Editor.Graphics3D README, "Mesh variants"): in Animate an edit of one of
the parent's clips (G / R confirmed, Alt+G / Alt+R, a paste, a retime, a delete) makes the
variant's layer over it at `<variant name>/<clip>.anim` beside the variant (the `clip` line and
the file written at save, only the `clips` block of the `.mesh` changed), and the view says once
that the clip is now adjusted for this variant only. The outliner tags each clip `parent`,
`adjusted` or `own`; Remove adjustments on an adjusted clip's row takes the line away at save
(the layer's file stays on disk: delete it by hand if it is not wanted).

## Kits

A character the game draws is a bare body plus what it wears. Each worn item is its own `.mesh`
(a tunic, a helmet): a plain variant of the body that holds only the garment's surface and its
skin weights. A **kit** is a variant that lists items instead of having a surface. The importer
puts the body and the items together into one mesh, so no file holds a copy of another's
surface: painting an item's weights and saving it exports every kit that wears it again.

```kdl
version 1
parent "figure.mesh"
palette palette
items {
    item "figure/items/tunic.mesh"
    item "figure/items/helmet.mesh"
}
```

| Node | Meaning |
|------|---------|
| `items [cover=#false] [margin=<metres>] { item ... }` | The items worn, in order. Top level, once (a second one is ignored with a warning); the editor writes it after `ragdoll`, where a mesh has `vertices`. `cover=#false` keeps every face of the body (default: faces hidden under the items are left out, below). `margin`: how far from a face that shows a hidden face is still kept, in metres, 0 or more (default: `SurfaceCover.MarginShare`, 1.25 %, of the parent's height). `items {}` with no item is the whole body. |
| `item "<path>"` | One item: a `.mesh`, its path relative to the kit's file (in quotes). |

- **A kit owns** `parent`, `palette`, `items`, its ragdoll overrides (a `ragdoll` block, as in
  any variant), its own clips (a `clips` node after `items`: "A variant's own clips") and its
  own props (a `props` node after them), and nothing else: `vertices`, `faces` or `edges` in a kit is an error at that
  node, and `items` in a mesh without `parent` is an error at `items`. Saving a kit writes these
  and never the surface it shows (`MeshFile.Write`; a kit read, resolved and saved is the
  same bytes).
- **It inherits** what a variant inherits from the parent: skeleton, clips with their edits
  (its own layers and clips in their places, "A variant's own clips"), ragdoll, sockets,
  cameras, props; its own props come after the inherited ones.
- **An item** is a variant of the same parent (the same file once both paths are resolved; a
  path is relative to the file it is written in, so an item in `figure/items/` names
  `parent "../../figure.mesh"`), with a surface of its own and no `items`. A kit takes its
  surface and its weights only: an item's ragdoll overrides, its clips, its props, its `palette` and its `.meta` are
  not the kit's. An item is a mesh like any other and opens, edits and saves as one; one that
  is not a game asset by itself has `[editor] export = false` in its `.meta`.
- **Colours**: every face is drawn on the kit's `palette`. An item or a parent that names
  another palette is a warning at its node (`its faces are drawn on the kit's`).

**The surface** a kit resolves to (what the importer exports and the editor shows), in this
order:

1. the parent's vertices with their weights, in the parent's order, without those no remaining
   face uses (so the vertex count and the bounds are those of what is drawn);
2. the parent's face groups in order (part, smooth default, role and flags kept), each with the
   faces that remain (gradient, tones and smooth flag as written), shaded by the parent's smooth
   angles (its unflagged faces' and its `smooth=#true` faces');
3. the parent's sharp edges that are still an edge of a remaining face;
4. then each item in the kit's order: all its vertices with their weights exactly as its file
   has them, its face groups as groups of their own (shaded by the item's smooth angles: its own
   `smooth_angle` for both kinds of smooth face when it writes one, else the parent's) and its
   sharp edges, every index offset by the vertices before it.

A face with fewer than three corners, a corner that is no vertex or one vertex twice is not
carried (the importer skips it, `MeshFile.IsFaceUsable`).

**Hidden faces**: a face of the parent that lies under the items is left out, so skin can't come
through cloth in motion and isn't drawn twice. The rule is `SurfaceCover.HiddenFaces`
(src/NoZ.Engine/Physics3D/SurfaceCover.cs), given the parent's positions, its faces as polygons,
the items' positions and triangles together, and the margin. In words: from the centre of a face
and from each corner pulled toward it, rays go out within a cone around the face's normal
(`ConeDegrees`, 60); only the items' triangles stop a ray, and only within `ReachShare` (3 %) of
the parent's height above the face's plane (cloth standing farther off the skin than that is not
on it); a face shows when any ray gets away, and a hidden face with a corner within the margin
of a face that shows (along the body's edges) is kept too, since a pose slides skin at an
opening out from under the cloth. The items' polygons are triangulated for this as the importer
triangulates them (`MeshImporter.Triangulate`); only their drawn parts cover, and only the
parent's drawn parts are ever left out (a collision or shot part stays whole).

**Errors** (nothing imports; `file(line,col)` at the `item` node, every bad item in one go): an
item listed twice, the kit itself, missing, one that doesn't read (with the item's own error),
one that is itself a kit, one that is not a variant, a variant of another parent (both files
named), one that doesn't fit the parent (a weight on a bone the parent doesn't have: the item's
own error, with the item's file and line). Warnings: an item without faces (it adds nothing),
the palettes above, a kit that names no palette (its faces have no colour). What an import says
of a face (not planar, a gradient the palette doesn't have, no area), of a sharp edge that is no
edge of a face, or of weights (vertices without any, with more than four, on a bone that deforms
nothing: once for each file, at the first such vertex) names the file and line it is written in,
the parent's or the item's, never the kit's.

**Import**: one complete `SkinnedMesh` per kit (`artifacts/assets/skinnedmesh/<kit>`): the composed
surface on the parent's joints and everything else as for any mesh, the parent's clips
baked with the kit's own layered on them or in their places, the ragdoll with the kit's overrides. The runtime knows nothing of kits. The kit's
`.meta` is its own (`[mesh]` yaw / height / origin).

**Dependencies**: a kit's source dependencies are the parent `.mesh`, the parent's `.anim` files,
its own clips' `.anim` files, every item `.mesh`, every prop file (the parent's and its own) and its palette. A change to any of them exports the kit again, and an
open kit takes the change in place. This doesn't depend on the item being exported itself: an
item with `[editor] export = false` exports its kits when it is saved.

**Reading a kit from code**: `MeshFile.LoadResolved(path)` gives the composed surface in
`Vertices`, `Weights` (`WeightsOf(v)`), `Groups` / `Faces` and `SharpEdges`, and in `Kit`
(`MeshKit`) what it was made from: `HiddenParentFaces` (one flag per parent face, in the
parent's `Faces` order), `ParentVertices` and `ParentFaces` (where each of the parent's went, -1
when left out), `ItemFirstVertex`, `ItemFirstFace`, `ItemFaceCounts`, `ItemFiles`, `Items`,
`Margin`. The rule alone: `MeshFile.HiddenUnder(body, covers, margin)`; the cover's triangles:
`MeshFile.CoverOf`.

**Editing** (src/NoZ.Editor.Graphics3D README, "Mesh kits"): a kit opens showing the composed
result with the parent's bones, clips and ragdoll; it has no surface of its own: its edit modes
(1 to 5) edit the body in the kit, saved to the body's file (or the active item, opened nested),
never the kit's; Animate edits its clips as a variant's (its layers and its own clips). An item's document can draw the body under it (README, "Mesh variants":
Body).

## The animation format (`.anim`)

One clip per file, KDL 2 like the mesh, naming the bones of the mesh that lists it:

```kdl
version 1
anim fps=24 end=22 root_speed=0.65
markers {
    marker windup_start 0
    marker contact 12
}
bone mixamorig:Hips {
    r 0 -2.5 0.4 1.25
    r 12 3 0.4 1.25
    t 0 0 0.012 0
    t 22 0 0.018 0
}
bone mixamorig:RightArm {
    r 0 12 -40 5
    r 8 30 -70 10
    s 0 1
}
```

| Node | Meaning |
|------|---------|
| `anim fps=<f> [end=<frame>] [root_speed=<m/s>] [loop=#true\|#false] [travels=#true] [direction=forward\|back\|left\|right]` | The clip runs from frame 0 to `end` (default: the last key) at `fps` frames a second. `root_speed` is the speed the clip travels at played in place at its own rate (a game scales playback to ground speed with it), as its planted feet measure it (the mesh editor's Ground row and its Measure, `ClipGround`); 0 when left out. `direction` is the way it travels (the character's forward, back, left or right), set by hand and never measured: the speed is measured along it, and the editor's grid runs that way; left out, forward. `travels` says that it isn't played in place: he goes over the ground in it as he did in the game (a take, `docs/Vfx3D.md` "Takes"), so what moves there while it stands, slides. `loop` says whether the clip loops (frame `end` is frame 0 again); left out, it isn't known and is taken as not looping. The edits' curves read it (they wrap round a loop) and so does the mesh editor's playback (its loop button sets it; on a variant or a kit, the parent's clip, on the parent's document); the baked clip carries no flag, so the game decides itself how it plays a clip, except a prop's own clip ("Props", "Its own clip"), which takes it into the baked holder. |
| `markers { marker <name> <frame> }` | Named moments (a swing's `contact`), in frames; the asset has them in seconds. |
| `bone <name> { r ...; t ...; s ... }` | A bone's keys, one a line, frame first (fractional frames allowed). `r <frame> x y z`: the rotation from the bone's rest, XYZ Euler degrees in the bone's own frame (Blender's pose-panel values). `t <frame> x y z`: the offset from the rest position, metres in the bone's frame. `s <frame> k`: a uniform scale. |
| `edits { bone <name> { r ...; t ... } }` | Additive edits a person made on top of the keys above (the generated clip, which stays as it is): below, "Edits". Last in the file, but for `posed`. |
| `posed <name> { bone <name> { r ...; t ... } }` | What the art tool's `clip` step `pose` laid into the `edits` under that name, as it laid it (`<name>/was`: the edits that lay there before). Only a memory: nothing plays it. The step run again knows its own keys by it from those a person has changed since. |

Between keys a rotation turns the short way (the Euler angles are only notation: each key is a
rotation, and rotations are interpolated, never the angles), offsets and scales are linear; before
the first key and after the last one the value holds. A bone or channel with no keys stays at
rest, so a clip lists only what moves. Keys out of order or given twice are a warning (sorted, the
later kept); a bone the mesh doesn't have is a warning, its keys ignored.

At export each clip is baked into the runtime `AnimationClip3D` at the `.meta`'s `animation_rate`:
`round(end / fps * rate) + 1` frames, each the rest pose with every keyed
bone at rest * (rotation, offset, scale), then the edits applied (`AnimSampler`, the same
code the mesh editor's pose preview runs, so a baked frame and the preview at its time are the
same pose bit for bit). A clip without edits bakes exactly as it did before edits existed.
A looping clip that isn't a whole number of those frames long is baked at the nearest rate that ends
on its last frame (24 frames at 32 fps: 22 at 29.33 Hz, not 22 of 22.5 at 30), so its seam stays closed.
Between two frames `Sample` blends every joint alone. A joint keyed to stand still while the chain it hangs
on moves (a gun, its hand off at the bolt) shakes there; after `AnimationClip3D.Steady(joint, parents)` at
load, `Sample` blends where that joint is wherever it moves on its parent, and changes nothing else.

Converting from other formats happens outside the editor. `tools/art/MeshConvert` writes a
rigged GLB as a `.mesh` with its bones and weights and one `.anim` per animation (`glb --kind
character`); the art tool's `clip` (`tools/art/ArtTool/GUIDE.md`) puts any humanoid clip (FBX or
GLB) or another mesh's onto an existing character: keys reduced until no joint moves more than 0.5 mm. Writing over an existing
`.anim`, it keeps that file's `edits` section and its `loop`; a
clip it writes with no flag to keep gets `loop=#true` when it is a closed cycle (its last frame
within 1% of the height or 1.5 ordinary frame steps of its first, and moving through that seam
at least half an ordinary step on both sides; a hit, a swing or a reload that comes back to its
start eases in and out and stays unflagged), and no flag otherwise. `clip
<mesh>:*` of the art tool lists that measurement for every clip; `do="loop on"` sets the flag.

### Edits

The mesh editor's Animate mode (`6`; README "Mesh animate") never changes a generated clip's keys.
What a person adjusts is stored as sparse edit keys in the clip's `edits` section, and the final
clip is the base plus the edits:

```kdl
edits {
    bone mixamorig:LeftArm {
        r 10 0 0 0
        r 20 -12.5 4 61.25
        r 30 0 0 0
        t 20 0 0.012 0
    }
}
```

`r <frame> x y z` is an offset rotation (XYZ Euler degrees, the same notation as the base keys),
`t <frame> x y z` an offset translation (metres). Edits sit on whole frames (a fractional frame is
a warning, rounded). There is no `s`: edits don't scale (a warning, ignored). `r 20 0 0 0` is a
"no change" key: it pins the offset to nothing at that frame (Alt+R / Alt+G in the editor), so an
edit on either side fades out by there.

**The offset maths.** For a bone with base local pose (rotation `B.r`, translation `B.t`, scale
`B.s`: the rest combined with the base keys, relative to the parent) and offset (`E.r`, `E.t`) at
a frame, the final local pose is

```
final.r = B.r * E.r                  (post-multiplied: E.r turns the bone in its own, posed frame)
final.t = B.t + B.r (B.s * E.t)      (E.t moves the bone along its own, posed axes)
final.s = B.s
```

with quaternions composed as `System.Numerics` does (`a * b` applies `b` first, so `E.r` acts in
the bone's frame). It is the same composition a base key has on the rest. Children follow through
the hierarchy as usual. The editor solves the other way round (`AnimSampler.LocalFor`, then
`OffsetFor`): to put a bone at model-space rotation `R` and head `H` at frame `f`, with `P` the
parent's model pose there (the final, edited one),

```
L.r = P.r⁻¹ R,   L.t = P.r⁻¹ (H − P.t) / P.s          the local pose wanted
E.r = B.r⁻¹ L.r, E.t = B.r⁻¹ (L.t − B.t) / B.s        the offset that gives it
```

so posing a bone to `(R, H)` at frame `f` gives `(R, H)` at `f`, whatever the base does there. It
is exact to float precision before the key is written, and to the written precision after (keys
are rounded as the converter's: 0.001° and 0.00001 m, a few hundred-thousandths of a radian).
An offset that is exactly nothing (identity, zero) is skipped, so zero keys change no bit of the
base.

**Between keys** each channel of a bone follows one smooth curve, with no per-key options: a
monotone cubic Hermite (Fritsch–Butland, as PCHIP) per component. For rotation the components are
the offset's rotation vector (the log of its quaternion: axis × angle), unwrapped key to key so a
turn past 180° keeps going the same way. For translation they are the offset itself. The curve goes
through every key and is smooth through it (C1). It never overshoots: on each span every component
stays between that span's two keys, and a key that is a component's turning point is flat there, as
Blender's auto-clamped handles are. Large rotations are as smooth as small ones. On a key frame the
rotation is the key's own, exactly. Before a bone's first key and after its last the offset holds.
On a looping clip (`anim loop=#true`) the curve wraps instead: from the last key round through
frame `end` (= frame 0) to the first key, each a period (`end` frames) away, so a loop has no
seam.

Why a loop flag in the header: a clip file didn't say whether it loops (the game decides when it
plays it), but a wrapped curve and a held one differ before the first key and after the last. The
header is the clip's own description, it costs nothing when left out (held, as before), and the
converter can say it (`loop on`).

**Saving.** The editor rewrites only the `edits` section: its lines are replaced (or appended at
the end of a file without one, or removed when the last edit goes). Every other byte of the file,
the base keys included, stays as it was (`AnimFile.WithEdits`). The loop button changes only the
header line: an existing `loop=` takes the new value, else ` loop=#true` goes at the line's end,
where the converter writes it (`AnimFile.WithLoop`; the header must be on one line, as the
converter and `Write` give it). The converter keeps an existing
`edits` section, and an existing `loop`, when it writes a clip again, so a re-converted clip keeps
its edits on the new base.
