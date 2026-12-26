# Vfx3D: authored 3D particle effects

A `.vfx3d` file is a 3D particle effect written as text, in Unity's Particle System vocabulary:
the same modules, the same setting names (Unity's inspector labels in camelCase), the same
defaults. If you know Unity's Particle System you know this format; if you don't, every word is
in the tables below. Agents and people write these files by hand or in the editor (see
[The editor](#the-editor)), which imports them into a `Vfx3D` asset that `VfxSystem3D` plays.

```
// sparks.vfx3d: a one-shot burst of hot streaks, falling under gravity
version 1
previewRadius 1.5

emitter "sparks" {
    duration 1
    looping #false
    simulationSpace world
    startLifetime 0.35 .. 0.8
    startSpeed 3 .. 8
    startSize 0.04 .. 0.07
    startColor 2.4 1.6 0.7 .. 2 0.9 0.3
    gravityModifier 1.2

    emission {
        rateOverTime 0
        burst { time 0; count 28 .. 40 }
    }
    shape { shapeType cone; angle 55; radius 0.04 }
    colorOverLifetime {
        color gradient {
            key 0 "#FFFFFF"
            key 1 "#FF3010"
            alpha { key 0 1; key 0.7 1; key 1 0 }
        }
    }
    renderer { renderMode stretchedBillboard; velocityScale 0.05; blend additive }
}
```

Samples, in `tests/NoZ.Editor.Graphics3D.Tests/fixtures/effects/` (read them; they are commented; their textures aren't
here): `sparks.vfx3d` (stretched billboards,
gravity, two bursts, a flash), `smoke_puff.vfx3d` (a 4x4 flipbook, noise, size and color over
life, lit, camera fade), `ribbon_trail.vfx3d` (a ribbon through orbiting particles, and
per-particle trails), `ember_aura.vfx3d` (a looping, prewarmed aura in local space: embers,
a ground glow, orbiting motes with trails), `impact_puff.vfx3d` (a dust puff made in the
editor from New > Vfx3D: a burst from a small sphere, size and color over life).

Code: `src/NoZ.Graphics3D/Vfx/` (runtime: `Vfx3D` asset, `VfxWorld3D` simulation and
drawing, `VfxSystem3D` static facade, `vfx3d.hlsl`), `src/NoZ.Editor.Import/Vfx/` (text
reader/writer `Vfx3DText`, `Vfx3DValues`, the one vocabulary table `Vfx3DVocabulary`, the
source model and baker `Vfx3DSource`, the surgical text edits `Vfx3DTextEdit`, the
inspector's value model `Vfx3DFields`, the document), `src/NoZ.Editor.Graphics3D/Vfx/` (the editor). Tests:
`tests/NoZ.Editor.Graphics3D.Tests/Vfx/Vfx3D*Tests.cs`.

## I want ... -> this

| I want it ... | Then |
| --- | --- |
| smaller near the eye, so that it never covers a player's view | `renderer { cameraFade near far }`: a silhouette shrinks from `far` metres down to nothing at `near`, anything else (a trail too) fades |
| never before what one must follow (a player, a ball) | `renderer { yields #true }`, and the game says every frame what to keep clear: `VfxSystem3D.KeepClear(spheres)` |
| a trail that never covers what it follows, for who looks along it | `renderer { yields #true; yieldLeast 0; yieldAge 0 0 }`, of meshes also `yieldCorners #true` |
| larger for one play (for the one it happened to, say) | `VfxSystem3D.Play(effect, transform, tint, sizeScale)`; with the scale in the transform too, the whole effect |
| soft for a soft hit and hard for a hard one, from one file | `Play(..., strength: s)` or `Burst(held, transform, tint, s)`, 0 to 1, and in the file for each value what it is at 0 and at 1: `hollow byStrength 0.9 .. 0.6`, `count byStrength 4 .. 12` ([Values](#values)) |
| a field that goes one after the other, from the outside in | `startAlong distance; particleDelay curve { key 0 0.4; key 1 0 }`: 0 is the middle of the shape, 1 its edge. From end to end `startAlong x`, one by one `startAlong order` |
| of meshes that never fill the picture | `renderer { maxMeshSize 0.2 }`: a fifth of its height at most, from however near; `maxParticleSize` has no say of meshes |
| in a colour given when it plays | `tint` of `Play` or `Burst`; an emitter with `renderer { tinted #false }` keeps its own |
| on a body that moves | `VfxSystem3D.SetTransform(handle, ...)` every frame; `simulationSpace local` for what goes along with it |
| in a wall's plane | `VfxSystem3D.PlayFacing(effect, point, normal)`, and the emitter `rotation 90 0 0` with `renderer { renderAlignment local }`: +Y is the normal, the shape lies across it |
| with its few pieces evenly round it, not clumped | `shape { arcMode burstSpread; arcJitter 0.3; arcStart 0 .. 360 }` in the one emitter |
| a round ring, evenly cut | `renderer { silhouette round; sides 24; hollow ... }`; an `octagon` is uneven on purpose |
| many times a second | `VfxSystem3D.Hold` once, then `Burst` at each place |
| judged from pictures and numbers | [Moments](#moments) |

## The file

- A file is lines. A line is a **word**, then **values**, then optionally a `{ ... }` block of
  more lines. A line ends at a newline, a `;` or a `}`, so `shape { shapeType sphere; radius 2 }`
  is one line holding two.
- Values: numbers (`2`, `-0.5`, `1e-3`; written short as the editor does, `0.24` and never `0.240`, by a script too: `Vfx3DTextEditTests`), `"strings"`, booleans `#true` / `#false`, words
  (`world`, `additive`), and `..` between two values for a random range. Some lines take
  `name=value` properties (curve keys' tangents).
- `//` comments to the end of the line, `/* ... */` anywhere.
- Words are case-insensitive when read; they are written in the case shown here.
- Top level: `version 1` (optional; the format's version), `previewRadius <m>` (the editor's
  preview camera distance, unsaid 2), and one or more `emitter "name" { ... }` (up to 32).

Every error names its line and column and says what was expected, for example
`line 12, column 5: unknown setting `startSped` in an emitter: did you mean `startSpeed`?`,
`` `rateOverTime` ... it belongs in `emission { }` ``, `` `triggers` (Unity's) is not supported
yet ``. The import fails with all of them; the editor's preview keeps playing the last version
without errors and lists them in the inspector.

## An emitter

```
emitter "name" {
    <the emitter's own lines>       // duration, looping, startSpeed, ... (Unity's main module)
    <module> { <its lines> }        // emission, shape, noise, renderer, ... in any order
}
```

- **Modules are in use by being written.** `noise { }` turns Noise on with Unity's defaults.
  Emission, Shape and the Renderer are on even when not written, as in Unity; any module can
  say `enabled #false` (`shape { enabled #false }` emits from the emitter's point, straight up).
- **Unsaid settings are Unity's defaults** (the "Unsaid" column). So a new emitter with nothing
  in it is Unity's new Particle System: a cone of white particles, 10 a second, 5 m/s, living
  5 s, size 1, looping every 5 s.
- Emitters of a file all play together when the effect plays, each from its own `position` and
  `rotation` in the effect (like child Particle Systems in Unity), except those named as another
  emitter's sub-emitter: they play only from their parent's particles.

## Conventions (where we differ from Unity)

- **Y is up, meters, seconds, degrees** (orbital velocity: radians per second, as in Unity).
- **Shapes point along +Y** (Unity's point along +Z). A cone sprays up; a circle, rectangle and
  donut lie flat in the XZ plane around +Y; `edge` lies along X. Play an effect with its +Y
  along a surface normal (`VfxSystem3D.PlayFacing(effect, point, normal)`).
- `gravityModifier` pulls along world -Y at 9.81 m/s² whatever the effect's rotation.
- **Vector shapes** (`renderer { silhouette diamond|octagon|chip|cross|round }`) are the engine's own: the shader
  works the outline out, so there is no texture, the edge is one pixel wide at any size and the whole
  shape is the particle's one colour. It works in every billboard mode; `startSize3D` with
  `renderAlignment velocity` and `pivot 0 0.5 0` makes a ray or a flame that stands on its root.
  An octagon is uneven on purpose: each of its sides lies up to a sixth nearer the middle, cut otherwise for
  every particle, and so is a ring made of it. `round` is even: `sides` of them (3 to 64, unsaid 16), one flat
  at the top, the corners on the circle of the particle's size, the same for every particle; `sides 8` is an even
  octagon, from 32 on it is a circle to the eye.
  `hollow` opens the shape from the middle: a round of fire that goes out as a ring, a shock ring that
  thins. Inside a ribbon or a trail `flat #true` is the same: one colour to a hard edge.
- `renderer { yields #true }` (the engine's own), for smoke: a particle that stands between the eye and a
  sphere the game keeps clear (`VfxSystem3D.KeepClear`, every frame: its players, say) is drawn no larger
  than what leaves the sphere free, at least a fifth of its size, and grows again as it drifts off. It
  begins at 0.05 s of its age and is whole at 0.13 s, so a burst shows its first pictures as they are.
  Nothing is simulated otherwise; without `KeepClear` it changes nothing. Three words set it otherwise, for a
  trail that must never stand before what it follows: `yieldLeast 0` (nothing right in front, unsaid a fifth),
  `yieldAge 0 0` (gives way from its birth; unsaid `0.05 0.13`, from and to) and, for `renderMode mesh`,
  `yieldCorners #true`: room for the whole mesh up to the corners of its own bounds, as it is turned, stretched and
  set off by its pivot. Unsaid it is reckoned by half its size, so that a cube's corners reach in. With all
  three no part of a mesh is before any part of a sphere kept clear, from any eye. `yieldCorners` is a word of its own because
  meshes that yield would be drawn smaller with it than they were.
- **`arcMode burstSpread`** (Unity's Burst Spread) puts the particles of a burst at even places instead of anywhere:
  round the arc for `cone`, `coneVolume`, `circle` and `donut`; ours also spreads them evenly over a `sphere` or
  `hemisphere` and along an `edge` (Unity's `radiusMode` there). A box and a rectangle have no way round and take no
  notice. Nine at a whole circle go every 40 degrees, the first at 0 (+X, toward +Z); on a part of one each stands in the
  middle of its equal share. So that it doesn't look machined: `arcJitter` (ours) moves each off its place, at 1 to
  anywhere in its own share, never into its neighbour's (0.3 is a good start), and `arcStart` (ours) is where
  a burst begins, `30` always there, `0 .. 360` every burst another way (over a sphere it turns it about +Y).
  Each burst is spread by itself; particles born of a rate have no burst and are born anywhere. Unity's `arcSpread` is something
  else (steps the angles snap to) and not supported.
- **`byStrength`** (ours) is a value between two that the game picks and not chance: the strength it plays the effect with, 0 to 1
  (unsaid 1; what is beyond is held to that). The file says for each value what a play of none and of all of it has, so one number of the game's can open a ring wider,
  add shards and pale the colour, and what a strength means is changed in the file. A particle keeps the strength it was born with,
  its sub-emitters take it over, and each `Burst` of a held effect has its own. An effect of a mesh's `effects` and one laid in a level play at 1.
- **`particleDelay`** (ours) is a wait of each particle's own before it is born, in seconds of its emitter's time: the burst gives it
  its place, and from then on nothing of it is there, until it begins its whole life, with its trail and its birth
  sub-emitters. **`startAlong`** (ours) says what the curves and gradients of `particleDelay` and of all start values
  run along instead of the cycle: `distance` from the shape's middle (its `position`), 1 at its farthest point; `x`, `y` or `z`, an
  axis of the shape as it lies before its `rotation`, 0 at its lower end (a hemisphere's and a cone volume's y begins at its base); `order`
  in the burst, 0 the first and 1 the last, with `arcMode burstSpread` round the arc. So a field also shrinks, slows or changes colour toward its
  edge. Particles of a rate have no order: theirs is the moment of the cycle. A waiting particle counts toward `maxParticles`, in
  the world simulation it stays where the burst was, and `Stop` takes it away unborn.
- `maxMeshSize` (ours) holds a mesh particle, from corner to corner of its bounds as it is drawn, to a share of the screen's
  height, as `maxParticleSize` does a billboard. It is a word of its own because that one never had a say of meshes, and files of meshes that
  say it would be drawn smaller than they were.
- Untextured particles draw a soft round dot (Unity's Default-Particle); untextured trails are
  soft across their width.
- Our additions: `renderer { lit #true }` (lit by the level's sun, ambient and point lights;
  unsaid: on for `renderMode mesh`, off otherwise) and `renderer { cameraFade near far }`
  (gone nearer than `near` meters, whole beyond `far`; between them a silhouette is drawn smaller, never half seen,
  and everything else fades).
- Soft particles: Unity turns them on in the project's quality settings and sets the fade on
  the material; ours is one renderer line per emitter, `softParticles near far` (meters: fully
  faded where the particle is `near` or less in front of what is behind it, solid from `far`).
- Collision planes are not Transforms: `plane { position x y z; rotation x y z }` lines in the
  effect's space, the plane's normal its +Y (unsaid: the effect's ground). `type world` collides
  with whatever the host gives (`VfxWorld3D.CollisionRaycast`: the level in a game, the stand's
  floor and wall in the editor), with no layers (`collidesWith`) or forces on colliders.
- `shape { ground <above> <below> }` has no counterpart in Unity: each particle is born on the
  ground straight under or over the point the shape gave it, by the same raycast. It is looked
  for from `above` meters over the effect's own origin to `below` under it, whatever the
  effect's scale, and the particle keeps its height over the origin as its height over the
  ground. Where there is none (past an edge, steeper than 60 degrees, inside a wall) it isn't
  born. A fire laid out on a circle so climbs the stairs it lands on. One ray a particle, at
  birth, out of the frame's `CollisionRayBudget`; a particle born with the budget spent is lost
  (counted in `LastCollisionDeferred`). With no raycast set it changes nothing.
- In a level with `glow` (LevelFormat.md), additive unlit particles and unlit alpha particles
  whose `startColor` goes above 1 contribute to the glow. The composite uses the second
  downsampled image to reduce glow inside bright shapes. This softens the transition at the
  edge of small silhouettes, where the low-resolution source and the scene cover different pixels.
- Colors may go above 1 (`startColor 2.4 1.6 0.7`): with `blend additive` that adds more
  light, but the game's scene is 8-bit, so every channel of the sum stops at 1. Over a sunlit
  floor (about 0.5 already) a hot colour's strong channels saturate first and it reads pale
  yellow-white, not orange. Keep a hue near or under 1 where the hue matters.
- `limitVelocityOverLifetime { }` limits speed to Unity's default of 1 m/s as soon as it is
  written: to use only its `drag`, also write `speed 100`.

## Values

Settings of kind **curve** (Unity's MinMaxCurve) take any of:

| Form | Unity | Example |
|---|---|---|
| a number | Constant | `startSpeed 5` |
| `a .. b` | Random Between Two Constants | `startSpeed 3 .. 8` |
| `curve { ... }` | Curve | `size curve { key 0 0.5 outTangent=3; key 1 1.7 }` |
| `randomBetween { curve { ... } curve { ... } }` | Random Between Two Curves | |
| `byStrength a .. b`, `byStrength { curve { ... } curve { ... } }` | (ours) | between the two by the strength of the play, 0 the first and 1 the second: `hollow byStrength 0.9 .. 0.6` |

A curve's lines are `key <time 0..1> <value>` (in time order) and `multiplier <n>` (unsaid 1,
scales every value). Keys are smooth unless they say otherwise (Unity's Clamped Auto: a
two-key curve is a straight line, a peak is flat); `tangent=s` sets both slopes of a key (Free
Smooth), `tangent=auto` is Unity's Auto, and `inTangent=` / `outTangent=` set one side apart
(Broken): a slope (value per unit time), `linear` (straight to the next key) or `constant` (a
step). Slopes stay with a key when its value changes (Unity's rule). The editor's presets fill
the graph's range (0..1, or wider when the keys go past it), slopes scaled with it. Before the first key and after the last the value holds. Time runs over the particle's life for over-lifetime settings, over
the emitter's cycle for start values (or what `startAlong` says) and emission rates (Unity's rules); by speed it runs over
the module's `speedRange`.

Settings of kind **color** (Unity's MinMaxGradient) take any of:

| Form | Unity | Example |
|---|---|---|
| `"#RRGGBB"`, `"#RRGGBBAA"` or `r g b [a]` | Color | `startColor "#FFC080"`, `startColor 2 1 0.5` |
| `<color> .. <color>` | Random Between Two Colors | `startColor "#FFC080" .. "#FF6020"` |
| `gradient { ... }` | Gradient | see below |
| `randomBetween { gradient { ... } gradient { ... } }` | Random Between Two Gradients | |
| `byStrength <color> .. <color>`, `byStrength { gradient { ... } gradient { ... } }` | (ours) | between the two by the strength of the play |
| `randomColor { ... }` | Random Color | a color picked along the gradient |

A gradient's lines are `key <time> <color>` and an optional `alpha { key <time> <alpha> }`
block (without it, alpha comes from the color keys), and `fixed #true` (stepped, Unity's Fixed
mode). Over-lifetime colors multiply the start color.

Other kinds: **number** (one number; ranges say so), **whole** (a whole number), `#true` /
`#false`, one **word** of a list, **x y z** / **a b** (numbers), and **texture** / **mesh**
(an asset name in quotes: a texture asset, e.g. a `.png` with `document_type = Texture` in its
`.meta`, or a Mesh asset).

## Every setting

The "Word" is what the file says, "Unity label" what Unity's inspector calls it, "Unsaid" what
it is when the file does not say it (Unity's default). This table is generated from
`Vfx3DVocabulary` (`TheDocsNameEveryWord` checks every word is here).

### The emitter's own lines (Unity's main module)

Written directly inside `emitter "name" { }`.

| Word | Unity label | Value | Unsaid | Notes |
|---|---|---|---|---|
| `duration` | Duration | number ≥ 0.001 | `5` | seconds of one emission cycle |
| `looping` | Looping | #true, #false | `#true` | start the cycle again at its end (until stopped) |
| `prewarm` | Prewarm | #true, #false | `#false` | looping only: start as if one cycle had already run |
| `startDelay` | Start Delay | curve | `0` | seconds before it starts emitting (constants only) |
| `simulationSpace` | Simulation Space | `local` or `world` | `local` | local: particles move with the effect; world: they stay where they were born |
| `scalingMode` | Scaling Mode | `shape` or `hierarchy` | `shape` | what the effect's scale does: shape, spreads its particles; hierarchy, sizes them too (a fire held at `scale 0.53` is that fire at 0.53) |
| `simulationSpeed` | Simulation Speed | number ≥ 0 | `1` | time scale of this emitter |
| `maxParticles` | Max Particles | whole 0 .. 100000 | `1000` | alive at once per emitter run; births beyond are dropped |
| `position` | Position | x y z | `0 0 0` | where the emitter sits in the effect (Unity: its transform) |
| `rotation` | Rotation | x y z (degrees) | `0 0 0` | degrees x y z (Unity's order: z, x, y); shapes point along its +Y |
| `startAlong` | Start Along | `cycle` or `order` or `distance` or `x` or `y` or `z` | `cycle` | what the curves and gradients of the start values and of particleDelay run along, 0 to 1: the emitter's cycle; a particle's order in its burst; its distance from the shape's middle, 1 the farthest; an axis of the shape from end to end (NoZ's) |
| `particleDelay` | Particle Delay | curve ≥ 0 | `0` | seconds each particle waits, where it will be, before it is born (NoZ's) |
| `startLifetime` | Start Lifetime | curve | `5` | seconds a particle lives; curves run over the emitter's cycle (or `startAlong`) |
| `startSpeed` | Start Speed | curve | `5` | m/s along the shape's direction |
| `startSize3D` | 3D Start Size | #true, #false | `#false` | separate startSize (x), startSizeY, startSizeZ |
| `startSize` | Start Size | curve | `1` | meters (x with startSize3D) |
| `startSizeY` | Start Size Y | curve | `1` |  |
| `startSizeZ` | Start Size Z | curve | `1` |  |
| `startRotation3D` | 3D Start Rotation | #true, #false | `#false` | separate startRotationX, startRotationY, startRotation (z; mesh particles) |
| `startRotationX` | Start Rotation X | curve | `0` | degrees |
| `startRotationY` | Start Rotation Y | curve | `0` | degrees |
| `startRotation` | Start Rotation | curve | `0` | degrees: a billboard's roll (z) |
| `flipRotation` | Flip Rotation | number 0 .. 1 | `0` | share of particles whose rotation and spin go the other way |
| `startColor` | Start Color | color | `"#FFFFFF"` | rgba; values above 1 glow |
| `gravityModifier` | Gravity Modifier | curve | `0` | times 9.81 m/s² down (world -Y) |

### `emission` — Emission (on unless `enabled #false`)

| Word | Unity label | Value | Unsaid | Notes |
|---|---|---|---|---|
| `rateOverTime` | Rate over Time | curve | `10` | particles per second; curves run over the cycle |
| `rateOverDistance` | Rate over Distance | curve | `0` | particles per meter the emitter moves |

Also: any number (up to 8) of `burst { time t; count n | a .. b | byStrength a .. b; cycles n | infinite; interval s; probability p }` lines. Unsaid: `count 30`, `cycles 1`, `interval 0.01`, `probability 1`. `time` is seconds into the cycle; `cycles infinite` repeats every `interval` while the emitter runs. A `time 0` burst of an emitter without a `startDelay` is born at age 0 on the run's first frame, however long that frame is: a flash shorter than a slow frame (a 54 ms muzzle flash in a 60 ms frame) is still seen once, at its first frame, rather than born already dead; a later burst (a `time` past 0, or the second cycle) is aged by how far into the frame it fell.

### `shape` — Shape (on unless `enabled #false`)

| Word | Unity label | Value | Unsaid | Notes |
|---|---|---|---|---|
| `shapeType` | Shape | `sphere` or `hemisphere` or `cone` or `coneVolume` or `box` or `boxShell` or `boxEdge` or `circle` or `edge` or `rectangle` or `donut` | `cone` | the volume, surface or line particles are born on |
| `angle` | Angle | number 0 .. 90 | `25` | cone: degrees its sides open from +Y |
| `radius` | Radius | number ≥ 0 | `1` | sphere, hemisphere, cone base, circle, donut ring; edge: half its length |
| `radiusThickness` | Radius Thickness | number 0 .. 1 | `1` | 0: from the surface only, 1: the whole volume |
| `arc` | Arc | number 0 .. 360 | `360` | degrees of the circle used (cone, circle, donut) |
| `arcMode` | Arc Mode | `random` or `burstSpread` | `random` | burstSpread: a burst's particles at even angles round the arc (cone, circle, donut), evenly over a sphere or hemisphere, along an edge; those of a rate are born anywhere |
| `arcJitter` | Arc Jitter | number 0 .. 1 | `0` | burstSpread: how far off its even place each may be, 1 anywhere in its own share (NoZ's) |
| `arcStart` | Arc Start | curve | `0` | burstSpread: degrees where a burst begins; `0 .. 360` turns every burst another way (NoZ's) |
| `length` | Length | number ≥ 0 | `5` | coneVolume: how far up the cone |
| `donutRadius` | Donut Radius | number ≥ 0 | `0.2` | donut: the tube's radius |
| `position` | Position | x y z | `0 0 0` | offset of the shape |
| `rotation` | Rotation | x y z (degrees) | `0 0 0` | degrees x y z |
| `scale` | Scale | x y z | `1 1 1` | box, rectangle: its size (m); scales every shape |
| `randomizeDirection` | Randomize Direction | number 0 .. 1 | `0` | blend toward a random direction |
| `spherizeDirection` | Spherize Direction | number 0 .. 1 | `0` | blend toward outward from the center |
| `randomizePosition` | Randomize Position | number ≥ 0 | `0` | meters of random offset |
| `ground` | Ground | above below | `0 0` | each particle is born on the ground under or over it, looked for from above to below (m) the effect's own height; none there: not born; `0 0` off (NoZ's; "Conventions" above) |

### `velocityOverLifetime` — Velocity over Lifetime

| Word | Unity label | Value | Unsaid | Notes |
|---|---|---|---|---|
| `linearX` | Linear X | curve | `0` | m/s |
| `linearY` | Linear Y | curve | `0` | m/s |
| `linearZ` | Linear Z | curve | `0` | m/s |
| `space` | Space | `local` or `world` | `local` | axes of linear velocity |
| `orbitalX` | Orbital X | curve | `0` | radians per second about the emitter's x axis |
| `orbitalY` | Orbital Y | curve | `0` | radians per second about y |
| `orbitalZ` | Orbital Z | curve | `0` | radians per second about z |
| `offsetX` | Offset X | curve | `0` | orbit center offset (m) |
| `offsetY` | Offset Y | curve | `0` |  |
| `offsetZ` | Offset Z | curve | `0` |  |
| `radial` | Radial | curve | `0` | m/s away from the orbit center |
| `speedModifier` | Speed Modifier | curve | `1` | multiplies the whole velocity |

### `limitVelocityOverLifetime` — Limit Velocity over Lifetime

| Word | Unity label | Value | Unsaid | Notes |
|---|---|---|---|---|
| `separateAxes` | Separate Axes | #true, #false | `#false` | limit each axis (limitX/Y/Z) instead of speed |
| `speed` | Speed | curve | `1` | m/s |
| `limitX` | Speed X | curve | `1` |  |
| `limitY` | Speed Y | curve | `1` |  |
| `limitZ` | Speed Z | curve | `1` |  |
| `space` | Space | `local` or `world` | `local` | axes of separate limits |
| `dampen` | Dampen | number 0 .. 1 | `1` | share of the excess speed removed each 1/30 s |
| `drag` | Drag | curve | `0` | linear drag (1/s) |
| `multiplyBySize` | Multiply by Size | #true, #false | `#false` | drag times size² |
| `multiplyByVelocity` | Multiply by Velocity | #true, #false | `#false` | drag times speed (quadratic drag) |

### `inheritVelocity` — Inherit Velocity

| Word | Unity label | Value | Unsaid | Notes |
|---|---|---|---|---|
| `mode` | Mode | `initial` or `current` | `initial` | initial: at birth; current: every frame (world space) |
| `multiplier` | Multiplier | curve | `1` |  |

### `forceOverLifetime` — Force over Lifetime

| Word | Unity label | Value | Unsaid | Notes |
|---|---|---|---|---|
| `x` | X | curve | `0` | m/s² |
| `y` | Y | curve | `0` | m/s² |
| `z` | Z | curve | `0` | m/s² |
| `space` | Space | `local` or `world` | `local` |  |
| `randomize` | Randomize | #true, #false | `#false` | two-value forces pick anew every frame |

### `colorOverLifetime` — Color over Lifetime

| Word | Unity label | Value | Unsaid | Notes |
|---|---|---|---|---|
| `color` | Color | color | `"#FFFFFF"` | times the start color |

### `colorBySpeed` — Color by Speed

| Word | Unity label | Value | Unsaid | Notes |
|---|---|---|---|---|
| `color` | Color | color | `"#FFFFFF"` | over the speed range |
| `speedRange` | Speed Range | a b | `0 1` | m/s mapped to 0..1 |

### `sizeOverLifetime` — Size over Lifetime

| Word | Unity label | Value | Unsaid | Notes |
|---|---|---|---|---|
| `separateAxes` | Separate Axes | #true, #false | `#false` |  |
| `size` | Size | curve | `1` | times the start size (x with separateAxes) |
| `y` | Size Y | curve | `1` |  |
| `z` | Size Z | curve | `1` |  |

### `sizeBySpeed` — Size by Speed

| Word | Unity label | Value | Unsaid | Notes |
|---|---|---|---|---|
| `separateAxes` | Separate Axes | #true, #false | `#false` |  |
| `size` | Size | curve | `1` |  |
| `y` | Size Y | curve | `1` |  |
| `z` | Size Z | curve | `1` |  |
| `speedRange` | Speed Range | a b | `0 1` | m/s mapped to 0..1 |

### `rotationOverLifetime` — Rotation over Lifetime

| Word | Unity label | Value | Unsaid | Notes |
|---|---|---|---|---|
| `separateAxes` | Separate Axes | #true, #false | `#false` |  |
| `x` | Angular Velocity X | curve | `0` | degrees per second |
| `y` | Angular Velocity Y | curve | `0` | degrees per second |
| `angularVelocity` | Angular Velocity | curve | `45` | degrees per second (z: a billboard's roll) |

### `noise` — Noise

| Word | Unity label | Value | Unsaid | Notes |
|---|---|---|---|---|
| `separateAxes` | Separate Axes | #true, #false | `#false` |  |
| `strength` | Strength | curve | `1` | m/s of displacement over the particle's life (x with separateAxes) |
| `strengthY` | Strength Y | curve | `1` |  |
| `strengthZ` | Strength Z | curve | `1` |  |
| `frequency` | Frequency | number ≥ 0.0001 | `0.5` | cells per meter: higher is finer |
| `scrollSpeed` | Scroll Speed | curve | `0` | how fast the field changes |
| `damping` | Damping | #true, #false | `#true` | strength divided by frequency |
| `octaves` | Octaves | whole 1 .. 4 | `1` |  |
| `octaveMultiplier` | Octave Multiplier | number 0 .. 1 | `0.5` |  |
| `octaveScale` | Octave Scale | number 1 .. 4 | `2` |  |
| `positionAmount` | Position Amount | curve | `1` |  |
| `rotationAmount` | Rotation Amount | curve | `0` | noise on the roll (x 90 degrees per second) |
| `sizeAmount` | Size Amount | curve | `0` | noise on the size |

### `collision` — Collision

| Word | Unity label | Value | Unsaid | Notes |
|---|---|---|---|---|
| `type` | Type | `planes` or `world` | `planes` | planes: the `plane` lines; world: the host's raycast (the level) |
| `dampen` | Dampen | curve ≥ 0 | `0` | share of the speed lost at each collision (0..1) |
| `bounce` | Bounce | curve ≥ 0 | `1` | share of the speed into the surface given back away from it |
| `lifetimeLoss` | Lifetime Loss | curve ≥ 0 | `0` | share of its lifetime a particle loses at each collision (1: dies) |
| `minKillSpeed` | Min Kill Speed | number | `0` | dies after a collision leaves it slower (m/s) |
| `maxKillSpeed` | Max Kill Speed | number | `10000` | dies after a collision leaves it faster |
| `radiusScale` | Radius Scale | number | `1` | the particle's collision radius: half its size times this |
| `collisionQuality` | Collision Quality | `high` or `medium` or `low` | `high` | type world: high looks every step, medium every 1/30 s, low every 0.1 s ahead along the path |

Planes (type planes): up to 6 lines `plane { position x y z; rotation x y z }` in the effect's
space (they move and turn with it), the plane's normal its rotated +Y; `plane { }` is the
effect's own ground (y 0, normal +Y). A particle that crosses a plane from its front stops its
radius in front of it and bounces; one born behind a plane (deeper than its radius) passes
through. Adding the module in the editor writes one `plane { }`. Type World keeps the planes as
data (Unity keeps the list; World doesn't read them): switching to World in the editor takes out
only planes that say nothing (`plane { }`) and keeps the others; back to Planes with none left,
`plane { }` comes back.

A collision moves the particle back to the surface, turns the part of its velocity into the
surface around (times `bounce`), takes `dampen` of the whole, ages it by `lifetimeLoss`, and
kills it outside min/max kill speed: a death, so death sub-emitters play (a spark that dies on
the floor can leave dust). Type world: each particle looks ahead along its path (gravity
included) and keeps what it found until its next look, so a found floor costs nothing more; a
frame casts at most `VfxWorld3D.CollisionRayBudget` rays (1024), later looks wait a frame
(counted). Not supported: `mode2D`, `collidesWith`, `maxCollisionShapes`, `enableDynamicColliders`,
`voxelSize`, `colliderForce` and its multipliers, `sendCollisionMessages`, `enableInteriorCollisions`.

### `textureSheetAnimation` — Texture Sheet Animation

| Word | Unity label | Value | Unsaid | Notes |
|---|---|---|---|---|
| `mode` | Mode | `grid` | `grid` | grid (sprites mode is not supported) |
| `numTilesX` | Tiles X | whole 1 .. 64 | `1` | columns |
| `numTilesY` | Tiles Y | whole 1 .. 64 | `1` | rows |
| `animation` | Animation | `wholeSheet` or `singleRow` | `wholeSheet` |  |
| `rowMode` | Row Mode | `custom` or `random` | `custom` | singleRow: `row`, or a random row per particle |
| `row` | Row | whole 0 .. 63 | `0` |  |
| `timeMode` | Time Mode | `lifetime` or `speed` or `fps` | `lifetime` |  |
| `frameOverTime` | Frame over Time | curve | `curve { key 0 0; key 1 1 }` | 0..1 across the frames, over the life (or speed range) |
| `speedRange` | Speed Range | a b | `0 1` | timeMode speed: m/s mapped to 0..1 |
| `fps` | FPS | number ≥ 0 | `30` | timeMode fps: frames per second |
| `startFrame` | Start Frame | curve | `0` | frames added (a random range picks a frame per particle) |
| `cycles` | Cycles | number ≥ 0 | `1` | times through the frames over a life |

### `trails` — Trails

| Word | Unity label | Value | Unsaid | Notes |
|---|---|---|---|---|
| `mode` | Mode | `particles` or `ribbon` | `particles` | particles: a trail behind each; ribbon: one ribbon through the particles, youngest first |
| `ratio` | Ratio | number 0 .. 1 | `1` | share of particles with a trail |
| `lifetime` | Lifetime | curve | `1` | a point lives this share of its particle's lifetime |
| `minimumVertexDistance` | Minimum Vertex Distance | number ≥ 0.001 | `0.2` | meters between points (at most 32 points a trail) |
| `worldSpace` | World Space | #true, #false | `#false` | local simulation: points stay in the world |
| `dieWithParticles` | Die With Particles | #true, #false | `#true` | #false: a trail fades out after its particle dies |
| `textureMode` | Texture Mode | `stretch` or `tile` | `stretch` | stretch: the texture once along the trail; tile: once per meter |
| `sizeAffectsWidth` | Size affects Width | #true, #false | `#true` |  |
| `sizeAffectsLifetime` | Size affects Lifetime | #true, #false | `#false` |  |
| `inheritParticleColor` | Inherit Particle Color | #true, #false | `#true` |  |
| `colorOverLifetime` | Color over Lifetime | color | `"#FFFFFF"` | over the trail (0 at the particle, 1 the oldest point) |
| `widthOverTrail` | Width over Trail | curve | `1` | meters (times size), 0 at the particle, 1 at the tail |
| `colorOverTrail` | Color over Trail | color | `"#FFFFFF"` | 0 at the particle, 1 at the tail |
| `texture` | Texture | "texture" | `none` | a texture asset; unsaid: soft across the width, or `flat` |
| `flat` | Flat | #true, #false | `#false` | without a texture: one colour to a hard edge (NoZ's) |
| `blend` | Blend | `alpha` or `additive` or `premultiply` | `alpha` |  |

### `subEmitters` — Sub Emitters

No settings of its own: up to 4 lines `birth "emitter" { ... }` or `death "emitter" { ... }` naming another emitter of the same file. Inside: `inherit color size rotation lifetime` (any of them, or `everything` / `nothing`; unsaid: nothing) and `emitProbability p` (0..1, unsaid 1). A `birth` sub-emitter runs for the particle's whole life and follows it (a smoke trail behind a rocket); a `death` one plays once where it died. An emitter named as a sub-emitter does not play by itself. Sub-emitters nest up to 3 deep.

### `renderer` — Renderer (on unless `enabled #false`)

| Word | Unity label | Value | Unsaid | Notes |
|---|---|---|---|---|
| `renderMode` | Render Mode | `billboard` or `stretchedBillboard` or `horizontalBillboard` or `verticalBillboard` or `mesh` or `none` | `billboard` | none: only trails |
| `velocityScale` | Velocity Scale | number | `0` | stretched: extra length per m/s |
| `lengthScale` | Length Scale | number | `2` | stretched: length in sizes |
| `mesh` | Mesh | "mesh" | `none` | renderMode mesh: a Mesh asset |
| `sortMode` | Sort Mode | `none` or `distance` or `oldestInFront` or `youngestInFront` | `none` | none: in birth order (newest on top) |
| `sortingFudge` | Sorting Fudge | number | `0` | lower draws later (on top of other emitters) |
| `minParticleSize` | Min Particle Size | number ≥ 0 | `0` | share of the screen height |
| `maxParticleSize` | Max Particle Size | number ≥ 0 | `0.5` | share of the screen height |
| `maxMeshSize` | Max Mesh Size | number ≥ 0 | `0` | renderMode mesh, which maxParticleSize leaves alone: its largest size, corner to corner, as a share of the screen height; 0: any (NoZ's) |
| `renderAlignment` | Render Alignment | `view` or `world` or `local` or `facing` or `velocity` | `view` | billboards: face the view plane, world axes, the emitter's axes, the camera position, or along velocity |
| `pivot` | Pivot | x y z | `0 0 0` | offset in particle sizes |
| `texture` | Texture | "texture" | `none` | a texture asset; unsaid: Unity's soft round particle, or the `silhouette` |
| `silhouette` | Silhouette | `soft` or `diamond` or `octagon` or `chip` or `cross` or `round` | `soft` | without a texture: a vector shape in the particle's one colour, its edge a pixel wide at any size; an octagon and a chip (a rough bit) are cut differently for each, a round one is even, with `sides` (NoZ's) |
| `sides` | Sides | whole 3 .. 64 | `16` | silhouette round: how many, all alike, one flat at the top; 8 an even octagon, 32 and more a circle to the eye (NoZ's) |
| `hollow` | Hollow | curve | `0` | share of the silhouette gone from its middle, over the life: 0 whole, 0.8 a ring, 1 nothing (NoZ's) |
| `blend` | Blend | `alpha` or `additive` or `premultiply` | `alpha` |  |
| `lit` | Lit | #true, #false | `mesh: #true, else #false` | lit by the level's sun, ambient and point lights (NoZ's, not Unity's); with baked light by its probes, and by the sun only outside its shadows |
| `tinted` | Tinted | #true, #false | `#true` | #false: keeps its own colours whatever tint the effect is played in (NoZ's) |
| `yields` | Yields | #true, #false | `#false` | smoke: a particle in front of what the game keeps clear shrinks out of its way (NoZ's) |
| `yieldLeast` | Yield Least | number 0 .. 1 | `0.2` | yields: the least share of its size a particle keeps; 0 for a trail that must never cover what it follows (NoZ's) |
| `yieldAge` | Yield Age | x y | `0.05 0.13` | yields: from to, seconds of its age: whole until from, giving way fully by to; 0 0: at once (NoZ's) |
| `yieldCorners` | Yield Corners | #true, #false | `#false` | yields, renderMode mesh: makes room up to the corners of the mesh's bounds, as it is turned and scaled; #false: half its size (NoZ's) |
| `cameraFade` | Camera Fade | a b | `0 0` | near far: invisible nearer than near (m), solid beyond far; a silhouette shrinks there and is never half seen (NoZ's) |
| `softParticles` | Soft Particles | a b | `0 0` | near far: fades where the particle is within near..far (m) in front of the scene behind it; `0 0` off |

Soft particles: a particle drawn into the floor or a wall is cut along a hard line where it
meets it; with `softParticles 0 0.2` it fades out over the last 20 cm instead (a ground fire's
flames rooted under the floor, smoke against a wall, a glow on the ground). The draw copies the
scene's depth once a frame, only when an emitter on screen asks for it (`Graphics.CopyPassDepth`,
the nearest MSAA sample), and each such particle reads it per pixel. The gap is measured along
the pixel's view ray (the distance from the particle to the scene point behind it), so it is the
same in a perspective view and an orthographic one (the editor's numpad views), at the centre
and the edges of the frame. Trails don't fade.

## Not supported yet

These Unity words are known and give a clear "not supported yet" error: the
Triggers, Lights, Custom Data, External Forces, Rotation by Speed and Lifetime by Emitter Speed
modules; `scalingMode local`, `playOnAwake`, `emitterVelocityMode`, random seeds, `stopAction`,
`cullingMode`, `ringBufferMode`, custom simulation spaces; shape modes (`radiusMode`,
`arcMode loop` and `pingPong`, spreads/speeds), mesh/sprite/skinned shapes, `alignToDirection`; noise
`quality` and remapping; sprite-mode texture sheets, `affectedUVChannels`, `flipU/V`; ribbon
counts and `textureScale`, `generateLightingData`, `shadowBias`; renderer `freeformStretching`,
`rotateWithStretch`, multiple meshes, normals, masking, custom vertex streams, shadows,
sorting layers and material settings; collision's `collidesWith`, colliders' forces, messages,
2D and voxel words. `collision`/`trigger`/`manual` sub-emitters.

## Runtime

```csharp
VfxSystem3D.Init(GameAssets.Shaders.Vfx3d);                       // once, after the assets load
var h = VfxSystem3D.Play(effect, position, rotation);             // or PlayFacing(effect, point, normal)
VfxSystem3D.SetTransform(h, position, rotation);                  // attached: move it every frame
var s = VfxSystem3D.Play(effect, Matrix4x4.CreateScale(k) * at, tint, sizeScale: k);   // the whole effect at k
VfxSystem3D.Play(effect, at, tint, strength: 0.3f);               // a soft hit, where the file says `byStrength`; 0 to 1, unsaid 1
VfxSystem3D.Stop(h);                                              // stop emitting; what's alive plays out, held particles end
VfxSystem3D.Kill(h);                                              // gone now
var held = VfxSystem3D.Hold(effect);                              // one play for many small bursts: emits only what Burst asks for
VfxSystem3D.Burst(held, transform, tint, strength);               // its root emitters' bursts once, there; the strength may be left out
VfxSystem3D.KeepClear(spheres);                                   // what `yields` makes room for, every frame
VfxSystem3D.Update(dt);                                           // once a frame
VfxSystem3D.Draw(VfxView3D.From(view, projection));               // after opaque geometry
VfxSystem3D.Shutdown();                                           // before graphics shutdown
```

- `Stop` takes the particles that still wait to be born (`particleDelay`) and lets what is alive play out, except the *held* particles: those of a looping emitter
  that only bursts (no `rateOverTime` or `rateOverDistance`) and that live the whole loop or
  longer (`startLifetime` at least `duration`). Such a particle is a glow kept on while the effect
  plays (`wolf_eye_glow`'s halo and core, `break_tell`, `stunned`), so it ends with the stop;
  left alone it would hang where the effect stopped for its whole lifetime (30 s of a wolf's
  eyes in mid-air). `Kill` ends everything at once.
- `Hold` and `Burst` (Unity's `ParticleSystem.Emit`) are for what goes off many times a second (dust under
  tracks, sparks off a grinder): one play, one run an emitter, for all of it. The held play emits
  nothing by itself and lives until `Stop` or `Kill`. Only emitters that simulate in the world burst.
  All bursts of an emitter share its run, so what a particle asks of the emitter's place later on (orbits,
  radial speed, speeds and forces in local space, collision planes) is the last burst's; an emitter with
  sub-emitters has a run for each burst while its particles live, and what they start has the place and the
  tint of the burst they came from. The way a particle is turned by `renderAlignment local` stays its own
  burst's, so one held play serves marks on many walls.
- A scale in the play's transform spreads the shapes, the emitters' positions and the speeds,
  not the particles (Unity's Shape scaling mode, the default): an effect played at 0.3 is a
  wider or narrower spray of the same particles. An emitter with `scalingMode hierarchy` sizes
  its particles by that scale too, so a fire bound to a mesh or placed at `scale 0.53` is that
  fire at 0.53. A local mesh particle is
  drawn at the transform's scale in either mode. `Play(effect, transform, tint, sizeScale)`
  scales every particle's start size by a number of its own, on top of that (a size inherited
  by a sub-emitter is scaled once); use it for effects in the Shape mode. Sizes are fixed at a
  particle's birth.
- `VfxSystem3D` is one `VfxWorld3D` with fixed pools, made at `Init` (unsaid: 16384
  particles, 1024 emitter runs, 256 playing effects, 1024 trails of 32 points; the frame's trail
  vertices are sized from the trail pool, every trail at its full 32 points: 71680 for 1024).
  Nothing allocates after the first frame: a play or birth beyond a pool is dropped and counted
  (`DroppedPlays`, `DroppedParticles`). A new trail with the trail pool full takes the slot of
  the oldest trail already fading out (its particle dead, `dieWithParticles #false`), counted in
  `RecycledTrails`; with none fading, the particle lives on without a trail (`DroppedTrails`).
  A trail that doesn't fit the frame's vertices isn't drawn that frame (`DroppedTrailStrips`;
  can't happen at the sizes above). The editor's preview shows each drop count only when it
  isn't 0. An editor or a test can own more `VfxWorld3D`s.
- Collision type world asks `VfxWorld3D.CollisionRaycast` (a `delegate*` the host sets: a
  sphere swept from start to end, world space; a game's traces the level's solid triangles),
  at most `CollisionRayBudget` rays a frame; `LastCollisionRays`, `LastCollisionDeferred`,
  `Collisions` count them. Without one set, type world collides with nothing.
- Soft particles: `SoftParticlesEnabled` (on) turns them off for the whole world (every emitter
  drawn hard); `LastDrawSoft` says whether the last draw copied the depth.
- `VfxView3D.From(view, projection)` takes a perspective or an orthographic projection (the
  editor's numpad views; `Orthographic`, `OrthographicHeight`). Orthographic, every ray runs
  along the view's forward: billboards that face the camera (`facing`, stretched, vertical,
  velocity) and trails face back along it rather than toward the eye point, and Min / Max
  Particle Size are shares of the view's height at any depth. `ViewProjection` must be the
  matrix the scene's depth was drawn with (soft particles invert it); an editor that composes
  the projection into its workspace sets it after `From`.
- A handle is an index and a version: a stale handle (the effect ended, was killed or the slot
  reused) does nothing. A one-shot effect ends by itself when its emitters are done and its
  particles dead; a looping one plays until `Stop` or `Kill`.
- The world steps in sub-steps of at most 0.1 s (and at most 0.25 s a frame). Per-particle
  randomness is hashed from a seed per particle, so curves "between two" pick one value for
  the particle's whole life, as in Unity.
- Local simulation: particles live in the emitter's space and move with the effect. World:
  they stay where they were born. Trails follow the same rule unless `trails { worldSpace #true }`.
- Drawing: emitters sort back to front by their origin (plus `sortingFudge`), each draws its
  trails then its particles in its `sortMode` order, one instanced draw per emitter
  (`vfx3d.hlsl`: unlit, or lit with `lighting3d.hlsli`; fog and grade for all, additive
  particles fade into fog). Particles draw on the 3D scene's depth (tested, not written).
- An effect reloaded from the editor stops its playing instances (its layout may have changed).
- `SetHiddenEmitters(handle, mask)` / `GetHiddenEmitters(handle)`: emitters of one play left out
  of `Draw` (bit i: the effect's emitter i). They simulate as ever (particles live, collide and
  start their sub-emitters on time, which keep their own bits); only their particles and trails
  aren't drawn. Particles that wait to be born are in no count of a play's (`CountParticles`, `CountDrawnParticles`, `CopyParticles`), only in the
  pool's (`ParticleCount`). `Play` starts with none hidden; `CountDrawnParticles(handle)` counts what would
  be drawn. The editor's eye uses it; the game never sets it (one AND per emitter run a frame).

## Moments

A game says once, by name, what its effects are there to show: a goal, a shot, a landing. The engine then films each
one (`src/NoZ.Diagnostics.Graphics3D`; a development build references it, a shipping build doesn't), always
the same way: steps of a 60th of a second from a fixed seed, at most hidden behind other windows (`--background`).

```csharp
MomentFilm.Init(args, new MomentStage          // at the start, once; nothing without --moments
{
    Ready = () => Game.Playing,
    Step = seconds => Game.FrameSeconds = seconds,      // the next frame is so long; 0: drawn, and nothing moves
    Reset = seed => Game.ClearStage(seed),              // nothing left of the moment before
    Moments = () =>
    [
        new Moment("landing")
        {
            SetUp = () => Game.Place(player: 3, new Vector3(0f, 4f, 0f)),
            Play = () => Game.Drop(player: 3),
            Cue = () => Game.Grounded(player: 3),       // the times count from here; without it from Play
            Owner = () => 3,
            Views = [new("own", Game.OwnEyes), new("12m", () => Game.LookFrom(new Vector3(12f, 1.7f, 0f)))],
            Pictures = [0.05f, 0.2f, 0.4f],
        },
        new Moment("sparks") { Parts = [new(sparks, Matrix4x4.Identity)], Views = [new("near", Game.Near)] },
    ],
});
```

- A moment is a name (it names files), `Play` once or `During` before each step (or `Parts`: effects by themselves, moved,
  delayed or burst), and at least one view. The rest has defaults: `src/NoZ.Diagnostics.Graphics3D/Moment.cs`. Name the
  views by who sees it and from how far.
- A clock in whole milliseconds takes `MomentFilm.StepMs` in `Step`. A game with worlds of effects of its own names them
  in `Worlds`.
- **What the game draws in code** is marked, or it counts as the scene:
  - `using (Shapes3D.Effect()) DrawShockRing();` an effect: gone from the pictures without effects.
  - `using (Shapes3D.Aid()) DrawBallRing();` inside such a scope, an aid to see: it stays as long as something is true
    and is no effect, so it is in every picture and in no number. Outside one it needs no mark.
  - `using (Shapes3D.Owner(number)) DrawPlayer(number);` whose the effect is, by the number the moment's `Owner` gives.
  The scopes nest, allocate nothing, and are empty in a shipping build.

`--moments <folder>` films all of them and quits; `--moments-of landing,hit_*` some; `--moments-fast` measures the kept
pictures alone, for a look while an effect is made; `--moments-sound` takes [the sound](#the-sound) too. A smaller `--window` is quicker still: the numbers are shares.
For each picture: `<moment>-<view>-<ms>.png`, `-bare.png` without the effects, `-owner.png` with the owner painted
magenta (and without effects). `facts.json`, a view of a moment:

| Number | What it is |
| --- | --- |
| `largest`, `largest_at` | the most of the picture the effect changes (0 to 1), and when (s) |
| `stands` | seconds at 70% of that or more |
| `sum`, `seen_until` | its size over time (share x seconds); the last time it is seen |
| `owner`, `times_owner`, `hides` | the owner's share; the effect's largest in owners; seconds that it covers half of them or more |
| `white`, `middle` | of the effect, what is burnt to white; of the picture's middle ninth, what the effect covers |
| `course` | each step that was measured: its time (s), the share it changes, the share of the owner it covers |
| `before` | what changes though nothing plays: above 0, the game doesn't stand still or the scene has effects of its own |

A moment also has its particles (`peak`, `peak_at`, `gone`, `dropped`, each effect's plays), and `notes` says what makes
a number worthless: a cue that never came, an owner that isn't in the picture, pools that were full. Judging is
the game's: the engine has no limits. The art tool (`tools/art`) starts the film itself, lays it out and compares two: `look moment:landing`;
a view called `own`, or `12m` with its distance in metres, is held to the guide's limits from there.

### The sound

`--moments-sound` takes each moment's sound with its pictures: `<moment>.wav`, 16-bit stereo, from `Play` to the moment's end. The mixer goes
on by exactly one step a step and stands while a picture is taken, the speakers stay silent, and `--mute` changes nothing. In
`facts.json` the moment has `sound`: its `file`, `first` (when its first sample is, on the pictures' clock: 0, or less than 0 where a `Cue`
starts that clock) and its `seconds`. So the picture `at` is heard at `at - first` in the file. What still rings from the moment before
is the game's to stop, in `Reset`.

### Takes

A clip can be sound and slide in the game: the blends, the turning, the speed, a controller and springs are not in it. So a moment
keeps how its `Owner` moved, as he was drawn: each skinned mesh inside `Shapes3D.Owner(number)` is written beside the
pictures as an ordinary clip on its own bones, a key a step, `<moment>-<mesh>.anim`, and named in `facts.json` under `takes`, with what
it lacks as its `note`. The game does nothing for it but name the Owner, and draw him from the moment's first view.

```csharp
new Moment("ways")          // he runs, turns to the side and back, and stops
{
    Motion = true, Seconds = 4f,
    SetUp = () => Game.Place(player: 3, Vector3.Zero),
    During = seconds => Game.Hold(player: 3, seconds < 1f ? Key.Ahead : seconds < 2f ? Key.Right : seconds < 3f ? Key.Back : Key.None),
    Owner = () => 3, Views = [new("12m", () => Game.LookFrom(new Vector3(12f, 1.7f, 0f)))],
},
new Moment("reload") { Motion = true, Play = Game.Reload, Owner = () => Game.MyArms, Carrier = () => Game.Eye, Views = [new("own", Game.OwnEyes)] },
```

- `Motion`: the moment is there for how he moves. Nothing is measured of effects, so a long one is quick to film.
- He goes over the ground in the clip as he did in the game (`travels=#true`), from where he stood just before `Play`; the marker `cue` is
  the step the moment's times count from.
- `Carrier`: the take is told against this instead of the world, and doesn't travel: the eye, for arms in one's own view with their kick
  and aim; a lift.
- Two things drawn with the same mesh, a gun in each hand, have a take each (`-2`). A mesh that is changed on the way (a distance's) has a
  take for each stretch.
- *He goes over the ground in jerks*, says `check`: a server that ticks on its own clock had no tick in one step of the film and two in the
  next. The step's milliseconds have to begin where the server's do, a tick a step; else neither his feet nor the pictures are the game's.
- How high the ground is, isn't in it: `check` takes it to be level and as high as his feet stand still (up to 2.5 cm off his origin; a step
  or a slope it sees and leaves the sinking out). Numbers of the game's own compare with it only when they are of the same film: a simulation
  without the game, or three points of a sole instead of its skin, say something else.
- What isn't in it: what a clip has no word for, a joint pulled longer in one direction (the note says how far off it is), and what is
  drawn without a skinned mesh.

The art tool takes one wherever it takes a clip: `check zebra:moment:ways`, `look zebra clip=moment:ways`, `compare`, `rig`.
A moment that is the same for many meshes need not be named for each: with `{mesh}` in `art.cfg`'s `[moments] run` the game is started with the
mesh that is asked for, reads it from its own arguments and draws the Owner with it.

## The editor

Open a `.vfx3d` in the NoZ editor (double-click it, or New > Vfx3D). It works like Unity's
Particle System inspector, and **the text stays the only state**: every change rewrites only
the lines it is about, so comments, blank lines, the order of lines and lines the editor can't
read stay as they were, and a hand-written file stays hand-written. A file another program writes
while it is edited here is put together with the edits, setting by setting (`Vfx3DMerge`).

- **Stack** (left): the effect, then each emitter followed by Main and the modules it uses, in
  Unity's order; sub-emitters sit under their parent with their trigger (Birth, Death). The
  tick on a module turns it off (`enabled #false`). Emitters open **folded** (only the effect
  and the emitter rows show), and the first emitter's own row is chosen. A click anywhere on an
  emitter's row (sub-emitters too) chooses it and opens or folds it; its arrow does the same
  fold without choosing, and its eye only hides or shows it (a right-click opens its menu, a
  click on the row being renamed stays in the rename, and a click on another row while renaming
  commits the name first). An emitter also opens when one of its rows is chosen (Main, a module, Add Module) or when `+` or
  Duplicate makes it, and folding it moves the choice to its row. The **eye** at an emitter
  row's right end (sub-emitters too) hides that emitter in the preview: its particles and
  trails aren't drawn, its row is dim, and the effect keeps playing as before (no restart, the
  same timing, its sub-emitters still fire and keep their own eye). Fold and eye are the
  editor's view only: not in the file, not an edit (the document stays unmodified), not undone,
  not in the imported asset; they follow a renamed emitter, go with a removed one and reset when
  the file is opened again. Right-click an emitter for Add Module (by
  category: Spawn, Motion, Size, Color, Rotation, Look), Rename, Duplicate, Remove; a module
  for Remove. `+` adds an emitter and opens its name; Delete removes the chosen row, F2
  renames, Ctrl+D duplicates. A new file goes to `assets/vfx/`, its first emitter `emitter`.
  A module is added as Unity starts it: Size over Lifetime / by Speed a rising curve (0 to 1),
  Color over Lifetime / by Speed a white gradient; one written and turned off keeps its values.
- **Inspector** (right): the chosen row's settings with Unity's labels. A setting at its default
  is dim and has no line in the file; editing it writes the line, its reset arrow removes the
  line. Numbers scrub (drag the arrows) or type; curve settings have Unity's mode menu
  (Constant, Curve, Random Between Two Constants, Random Between Two Curves), colors theirs
  (Color, Gradient, Random Between Two Colors/Gradients, Random Color), both also ours: two by Strength (`byStrength`), and an HDR picker (hex,
  channels, Intensity as a slider and a number: the colour times 2^intensity; Escape cancels,
  a click outside keeps). Emission lists its bursts (Count with Unity's Constant / Random
  Between Two Constants arrow, and ours by Strength), Sub Emitters its lines, each with its own fields; Sub Emitters
  `+` names an unused emitter, else makes one (a one-shot burst of 5, named first). Texture
  and mesh fields open the asset browser (type to search, thumbnails); the chosen texture shows
  beside the field. Choosing a flipbook does not set Texture Sheet Animation's tiles (Unity
  doesn't either).
- **Curve editor** (click a curve's thumbnail): drag keys (they keep their tangents), double-click
  to add one; the chosen key shows its tangent handles (drag them: the key becomes Free Smooth,
  or one side with Broken). Right-click a key for Unity's key menu: Delete Key (two stay),
  Clamped Auto, Auto, Free Smooth, Flat, Broken, Left / Right / Both Tangents > Free, Linear,
  Constant. Type the chosen key's Time and Value; the multiplier; presets (Linear Up/Down,
  Ease In/Out, Bell), which fill the graph's range as Unity's do (a curve keyed 0.6..1.8 gets
  Linear Down from 1.8 to 0).
- **Gradient editor** (click a gradient): colour keys below the bar, alpha keys above (always
  shown, kept apart as Unity keeps them); drag, double-click to add, right-click to remove; the
  chosen key's Location and Color (colour only) or Alpha.
- **Layout**: the stack and the inspector are the workspace's side panels, the same widths as
  in the workspace and every other editor (docs/Workspace.md "Side panels"); in a small
  window the middle keeps 40% of the width and they give up width first (names and labels end
  in an ellipsis; `Workspace.FitPanels`), and the widths you dragged come back when the window
  grows. The text pane shares the middle with the preview, half each.
- **The view** (middle) is the mesh editor's view with the effect in it: the shared 3D view
  (`View3D`) over the whole middle, the same background, grid, camera, controls, toolbar,
  shading and `view3d` script verb as the mesh editors, the effect at its stand's origin (only
  the effect shows in the workspace while it is open). Left drag orbits (and the navigation
  scheme's drags: Unreal's Alt + left orbit, right look and fly, middle pan; Blender's middle
  orbit), the wheel zooms, F or Home frames (as the mesh editor frames a mesh; with the text pane open, in
  the part of the view beside it), numpad 1/3/7 and 5 for views and orthographic. Its playback
  toolbar (floating at the bottom of the view; with the text pane open under the view's half,
  or under the whole middle column where it doesn't fit there, never over the panels) has
  play/pause (Space), restart (Shift+R; R is Rotate), loop (a one-shot plays again after a beat), speed (0.1x to
  2x) and the text pane. The view's header strip has the ground grid (a toggle), the stand menu
  and the **Scene World** toggle beside the shading modes; where the strip is too narrow they
  fold into its overflow menu (the stand menu a submenu), then the shading modes do. The
  views, frames and projection are the keys and the navigation gizmo in the view's top right
  (the shared `View3D`'s). The shading (Wireframe / Solid / Material
  Preview, Shift+Z, `view3d shading ...`) is the stand's props': Material Preview in the preview
  material lit by the view's world, Solid grey under studio lights, Wireframe their edges (On
  the Floor there are none: the grid is the floor); the particles always draw as they are. The
  choice is the vfx editor's own, apart from the mesh views', and Material Preview until one is
  made. The effect's PREVIEW section has
  **Playback Time** (Unity's): type or scrub it and the preview pauses at that moment of the
  play; **Strength**, of a file that says `byStrength`: what the preview plays it with, 0 to 1 (the view's, not the file's);
  and the counts of this play (particles, peak, emitters, and what was dropped). Every
  edit restarts it at the age it had.
- **In context** (NestedEditors.md): opened from a mesh (the mesh editor's EFFECTS Open,
  `mesheffects open`), the effect plays where the mesh binds it, on the mesh's pose (a clip
  playing moves it), with no stand: the mesh is the backdrop, without its own copy of the
  effect (gone the frame the nested editor opens, particles and trails too; it plays fresh on
  the way back); the camera is the mesh's. The breadcrumb's eye shows it on its stand again (the
  camera fits it), Tab or the mesh's crumb goes back (nothing saved: the mesh plays the edited
  effect). Opened from the workspace it is as above.
- **Move / Rotate / Scale** (G / R / S over the view, Blender's keys; the mesh editor's modal
  transform, `View3D.Transform.cs`): with an emitter chosen in the stack (its row, Main or a
  module), G moves it (its `position`), R turns it (its `rotation`) and S scales its shape (the
  shape's `scale`; the emitter has none), as Blender moves an object. The pivot is the emitter
  where the preview plays it (the stand's origin and rotation applied to its position; a
  sub-emitter runs at its parent's particles, so its pivot is its offset from the stand's
  origin). During one: X / Y / Z lock to that axis (the engine's: Y up; the same key frees
  it), digits type a value (metres, degrees, a factor), Ctrl snaps (the grid step, 5 degrees, 0.1), the left button,
  Enter or Space confirm, the right button or Escape cancel; the header shows the transform's
  text, the locked axis is drawn through the pivot and Rotate and Scale a dashed line to the
  cursor. The text follows the transform as it does an inspector drag (the effect plays again
  from it); confirming is one undo step, cancelling puts the text back byte for byte. A turn
  acts in the view's (world) axes and is written back in the format's Euler order, the angles
  nearest the ones written (a turn about one axis changes one number; past 180 they keep
  counting, as Blender's do); an axis-locked scale scales the shape's own axis nearest to it.
  Lines are written only when their rounded value changes: metres and factors to 3 decimals,
  degrees to 0.1 (`position 0 0.3 0`, never `0.30000001`); a line written stays where it is, a
  new one goes in Unity's order (`Vfx3DEmitterTransform`). Script: `vfx xform g|r|s <value>
  [axis x|y|z]` (the modal's own path, the value typed, then confirmed), `vfx xform begin
  g|r|s` (left running from the mouse), `cancel`, `confirm`, `info` (state, header, the last
  transform, the chosen emitter's pivot, position, rotation and shape scale), `expect
  position|rotation|scale <x> <y> <z> [tolerance]`, `expect running|idle|modified|unmodified`.
- **Worlds** (Blender's Material Preview world, `View3DWorld`): by default Material Preview
  shows **Studio**, the mesh editor's look: the particles as they are over the dark background,
  the props in the preview material's own light. **Scene World** (the header's toggle, `vfx
  world 1`; off by default, remembered for the vfx editor) shows the game's look instead: the
  sky behind, props lit by the sun and ambient, fog and grade on props and particles alike, from
  the level named by `editor.cfg` `[vfx3d] preview_level = <level>` (the scene world;
  without one, the engine's default environment). Solid and Wireframe ignore worlds, as
  Blender's do. Either way the view is an 8-bit target as the game's scene (every blend stops
  at 1 per channel, alpha too). The stand menu (the view's header; it opens below its button):
  **On the Floor** (on the grid; there is no floor mesh), **On a Wall** (+Y out of the wall:
  impacts) and **At a Muzzle** (+Y along a rifle's barrel). With no floor mesh, nothing hides
  what sinks below y 0 in the editor (in the game the ground cuts it: lift it a few centimetres,
  `position 0 0.03 0`, or give it `softParticles`); soft particles fade only against the wall
  and the rifle. Collision type world collides with the stand: the grid's plane (y 0), and On a
  Wall the wall too.
- **Collision** (Motion): its settings, then (type planes) the **Planes** list: `+` adds one
  (at most 6), each with Position and Rotation (Unity's planes are Transforms; ours are lines
  in the effect's space) and a delete button. Collision Quality shows for type world only. The
  PREVIEW section counts collisions once there are some.
- **Colour picker and additive blending**: with Intensity above 0 on an emitter (or trail) that
  blends additively, the picker shows a second swatch beside the HDR one: the colour as the
  8-bit scene can show it (each channel stopped at 1), so a hot orange that will read as
  yellow-white says so before you save.
- **Text** (Ctrl+T, the pencil): the file itself in the left half, lines numbered, lines with
  errors marked and the errors counted in its header. Typing re-reads the file as you go
  (fields, stack and preview follow); a burst of typing is one undo step with the inspector's
  edits, and undo gives back the text byte for byte. The view frames the effect beside it.
- **Undo** (Ctrl+Z) is one step per edit, a drag is one step, and undo gives back the text byte
  for byte. Ctrl+S saves, in a field or the text too (the file as written, line endings and BOM kept); the import follows.
- **Errors**: a file that doesn't read keeps its text; the inspector lists each error with its
  line and message (Ctrl+T shows them in the file), the preview plays the last version without
  errors (nothing, for a file opened broken), and fields still edit what they can read.

Automated runs (agents, tests): the editor takes `--background` (no focus), `--window <w>x<h>`,
`--open <asset>`, `--screenshot <png> [--screenshot-after <s>]` with `--quit-after <s>`, and
`--script <file>`: one step a line (`wait`, `frames`, `open`, `shot`, `move`, `click`, `rclick`,
`dclick`, `down`, `up` (`left`, `right` or `middle`), `moveby`, `drag`, `clicktext`/`rclicktext`/`hovertext <text> [n]` (n
counts the drawn widgets with that text in reading order; -1 is the last drawn, which is the
menu item over a row with the same words), `key ctrl+s`, `keydown` / `keyup <name>[+...]` (hold
a key or modifier across steps, e.g. Ctrl through a snapped drag), `text`, `pickerhex`,
`pickerintensity`, `widgets`, `save`, `log`, `quit`, `window <w> <h>` (resize: a layout at
another size), `annotate ...` (an F11 note driven by words: `docs/Annotate.md`),
`select <asset>`, `collection <name>` and `arrange <name>` (show, or tidy, a
workspace collection: `docs/Workspace.md`), and the editor's `vfx ...` verbs:
`vfx new`, `vfx choose`, `vfx graph`, `vfx hoverfield`, `vfx hovermode`, `vfx hoverbutton`
(`addburst`, `addsub`, `addemitter`, presets, key fields, the playback toolbar's `play`,
`restart`, `repeat`, `speed`, `texttoggle`, the view header's `grid`, `stand` and `world`, which fail as
not drawn while folded into its overflow menu), `vfx hoverkey`,
`vfx hoverhandle`, `vfx hovercolor`/`hoveralpha`, `vfx hovertrack`, `vfx at <s> [seed [metres duration]]`
(Playback Time), `vfx strength <0..1>`, `vfx frame <yaw> <pitch> <distance> <lift> [referenceRadius]`, `vfx world [0|1]` (Scene World),
`vfx stand floor|wall|muzzle`, `vfx text`,
`vfx hoverline`, `vfx xform`, `vfx hide|show <emitter>` (its eye), `vfx fold|unfold <emitter>`,
`vfx hovereye <emitter>` / `vfx hoverfold <emitter>` / `vfx hoverrow <emitter>` (its eye / its foldout arrow / its row's name, then `click`; `vfx choose` and `fold|unfold` never toggle the fold by themselves, only a real click on the row does), `vfx expect hidden|visible|folded|open <emitter>`,
`vfx expect chosen <emitter>|- [main|<module>]`, `vfx info` (logs the chosen row and each
emitter: open or folded, visible or hidden, particles alive and drawn, the play's hidden mask),
...; a texture field: `vfx hoverfield Texture`, `click`, `text <name>`,
`clicktext <name> -1` (the browser's search, then its row); see `src/NoZ.Editor/Automation/EditorAutomation.cs` and
`src/NoZ.Editor.Graphics3D/Vfx/Vfx3DEditor.Script.cs`). A submenu opens after a hover delay:
`wait 0.5` before clicking into one. An automated run saves only on its `save` step (or a
scripted Ctrl+S); quitting never saves. **A failed step ends the script**: a widget, field or
button that isn't there, an unknown step or key, a number that isn't one. The error is logged
with its line (`script: line 4: vfx hoverfield "No Such Field": no field ...; the rest of the
script is skipped`) and written to stderr even without `--log-console`; the steps after it
don't run (not the click or typing that would land on whatever the mouse was left over, not a
`save`); with `--quit-after` or a `quit` still to come the editor quits at once, and the run
exits with code 1 (`EditorAutomation.Failed`, `FailedLine`, `Failure`). `vfx new <name>` writes the new file at once (beside the other effects in the workspace, in
their collection), so a test run leaves it behind.

For a repeatable still, `vfx at 0.17 123` resets the random stream, simulation clock and counters,
then plays to 170 ms and pauses. On a stand, `vfx at 0.17 123 2.8 0.2` also moves the source
from −1.4 to +1.4 m along X over 200 ms, then holds it at the end for later frames.
`vfx frame 15 10 4.6 0` sets yaw and pitch in degrees, camera distance and vertical target
offset in preview radii. Supply the previous preview radius in metres as a fifth argument
to keep the same camera scale after changing `previewRadius`. In a nested mesh the camera
centres on the binding. The `state` reply
includes preview bounds in pixels, errors, unresolved assets, particle counts, trails and collisions.
A game's tool can combine these steps into a sheet, with a camera and timing kept for each effect.

For a fire close-up check the fuel line, the silhouette as pieces lift away and the gaps between sparks. The editor
shows the uncomposited particles: how they glow is seen in a level with `glow`.

Reimporting an effect invalidates its active handles. The world retires those plays before
the next play, update or draw, including when paused. This lets you change the emitter count
while checking a held frame. Replay a diagnostic one-shot to see the new data.

```
dotnet run --project src/Hosts/NoZ.Editor.Desktop/NoZ.Editor.Desktop.csproj -- --project <root> \
    --background --window 1600x900 --open sparks --screenshot artifacts/shots/sparks.png --quit-after 4
```

## Writing effects (for agents)

- Start from the closest sample; change one module at a time; import
  (`dotnet run --project src/Hosts/NoZ.Editor.Desktop/NoZ.Editor.Desktop.csproj -- import --project <root>`)
  and look (the editor's `vfx at` and `shot`, below "Automated runs"; in a game, its own command that plays one).
- One-shots: `looping #false`, `emission { rateOverTime 0; burst { ... } }`, a short `duration`.
  Loops: `looping #true`, a rate, and `prewarm #true` if it should already be going.
- Sparks and impacts look right in `simulationSpace world`; auras and attached effects in local.
- What a game's effects look like (textured, or flat shapes in one colour each: `silhouette`, `lit #false`), their
  palette and their budgets are that game's; read its style page first.
- A ray rooted at the event: `startSize3D #true`, `startSizeY` its length, `renderAlignment
  velocity`, `pivot 0 0.5 0`, a small `startSpeed`. Its emitter's `rotation` aims it.
- A shape larger than half the screen's height needs `maxParticleSize 4` (the default stops it at 0.5).
- A silhouette is never half seen: the alpha of a play's tint makes it smaller instead.
- Keep counts honest: a burst of 30 is plenty for an impact; `maxParticles` bounds an emitter.
- `blend additive` washes out on a sunlit floor: the scene is 8-bit and the floor is at about
  0.5 already (see Conventions). An effect's light on its surroundings is a point light's.
- For a fire in flat shapes, draw billboards with `silhouette diamond` in three
  layers of one flat colour each, `lit #false`, `blend alpha`: the darkest tallest and behind
  (`sortingFudge` above 0), the palest low and in front. Grow and pinch them out with
  `sizeOverLifetime`, never with alpha, and sink the foot: a `pivot` y of about 0.15 to 0.3
  hides the diamond's lower point in the ground or the fuel.
- Debris and sparks that should skip off the ground: `collision { type world; bounce 0.3 .. 0.5;
  dampen 0.2; minKillSpeed 0.5; collisionQuality medium }`. `softParticles` is for a textured
  card that cuts the floor; a flat shape keeps its hard edge there.
- `sample_impact_sparks` (with the samples) has sparks that bounce off the level (collision type world).
