# art: this game's meshes, seen and checked without an editor

It draws a `.mesh` as the game does, from the file as it is now. Nothing has to be built or imported to see a change. Names are asset
names or files; `name@HEAD~3` is the mesh as git has it there.

## Which call

- what does it look like: `look zebra`: four sides and, with bones, the face
- one place of it: `look zebra close=Head`, `close=jacket`, `close=near:0,1.7,0.1,0.1`
- does it move well: `look zebra clip=run`, `look zebra clip=run frame=12`
- does it belong with the others: `look zebra lion giraffe`: one scale, one ground
- the form without its colours: add `clay=true`
- what did I, or somebody else, change: `compare zebra` (since the last commit), `compare zebra with=HEAD~3`, `with=<hash>`,
  `with=other_mesh`
- is anything broken: `check zebra`, with pictures `picture=true`, only your own doing `since=HEAD`, all of a kind `check horse_*`;
  parts of one thing cover each other: `check cart with=horse,wheel`, and are seen together with `look cart horse together=true`
- a change in motion: `compare zebra clip=run`: both versions in step

`close` and `mark` name faces: a part, a prop, a bone or a gradient by its name, `near:x,y,z,radius`, `box:x,y,z,x,y,z`, `x>0.1`,
`facing:up`, `faces:12,30-41`; several with a space between them have to hold together. Places are the file's: metres, front +Z, its
left +X, up +Y.

## Before you show it to the user

1. `check` it: what is broken in any style, and what is unlike the approved ones of its kind. A place it names goes into `look` as it
   is: `close=near:...`. Unlike is no fault, but know why. What was there before and is accepted: leave it.
2. Look at the picture yourself, whole and close, from the side and from below as well as from the front. What was sent back in this
   work before was seldom broken; it was seen from the front only, at rest, and not beside its neighbours.
3. `look` it beside two or three that are approved.
4. In a clip or two, when it has bones: necks, shoulders and hips open there and not at rest.
5. `compare` it with the version the user last saw. If they liked something there, it must still be so.
