# How an effect is made: what holds in every game

The palette, the limits and what each effect must tell stand in the game's own guide. Where the two disagree, the game's holds.

**One shape, one colour.** Every particle is a plain silhouette in one flat colour: a diamond (rays, flames, sparks, streaks), an octagon
(bursts, smoke, dust, rings; each cut a little unevenly), a chip (what broke off), a cross where a game gives it a meaning. Rings may be
eight-sided or round: `silhouette round; sides 16` is evenly cut, 8 an even octagon.
No mesh, no texture, no soft edge, no light on it, no gradient inside it. When it looks poor, change number, size, stretch, timing and
movement; don't add a shape. Depth is one shape inside another: two or three close tones of one family, the deep one largest and
behind, the pale one smallest and in front.

**Colour.** One family and at most one accent; greys and the matter that broke count for neither. Each family says what the game's palette
keeps it for. Tones close and calm; smoke a neutral grey; what the ground gives off has the ground's own colour, paler. Shapes are painted
over the picture, not added to it, with little or no glow. What the game colours as it plays (a team) is white in the file.

**Time.** Nothing fades: a shape is whole, then shrinks to nothing, opens from its middle into a ring, or thins to a point. It is never cut
off at size. An event has most of its size in its first picture and all of it a few pictures later; a slow swell reads as smoke. How long it
stands decides whether it is seen: one that goes off many times a second is over before the next, one that goes off seldom and matters
stands at full size for several pictures. What drifts afterwards leaves fast, brakes hard, shrinks, and is gone before it can happen again.

**Place.** It lies along its event: out of the barrel, back off the wall, behind the runner, rooted where it happened. Few and large beats
many and small; what is too small to see at the distance of play is left out. No filler, no stamp repeated, no wash over the picture. The
edge of a danger is drawn where the danger ends.

**Strength.** Too little is as wrong as too much. Judge it from where it is really seen, beside the thing it belongs to, in a still and at
normal speed. A few rays from one place go at even angles, no two clumped and no side empty: one emitter with `shape { arcMode burstSpread;
arcJitter 0.3 }`, not one for each part of the circle; `arcStart 0 .. 360` turns every burst another way. Size counts against its owner, in
one's own view as a share of the picture; strength is size and time together. The middle of one's own view stays clear, and so does whom one
must follow: where the game keeps that clear, smoke says `yields #true` in its `renderer`; a trail behind a thing, seen along its way,
says `yieldLeast 0; yieldAge 0 0` beside it, and `yieldCorners #true` if it is made of meshes: then none of it is ever before the thing.
Soft and hard of one event are one file: `byStrength` says of each number what it is at strength 0 and at 1 (`hollow byStrength 0.9 .. 0.6`), and
the game plays it with how hard it was; look at both ends. Many of a kind over a field go one after the other: `startAlong distance` with a
`particleDelay`, not several emitters. Meshes that may be born near the eye have a `maxMeshSize`.
One event can need two effects, one's own view and the others'.

Before starting, decide: what the player must learn from it, in which direction it goes, how long until it can happen again, which approved
effect it should be as strong as. Start from that one's file. An aid to see (a mark that stays as long as something is true) is no effect.
