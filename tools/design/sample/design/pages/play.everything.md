---
name: A page with everything
area: play
order: 9
game: marble
---
What a page can hold, one of each, to look at when the look changes. It links to [the push](/play/push) as a page does.

{{tile marble.TopSpeed "Everyone rolls"}}
{{tile track-seconds}}
{{tile marble.PushMs}}
{{proposal "On ice" "keeps 90 % of its speed"}}

## Words

A push is short, {{marble.PushMs}}, so you give many. **The heavy marble** starts slowly and is hard to stop; the light one is gone at once.

1. **You see it at once.** The first new picture is there within a twentieth of a second.
2. **Nothing waits.** Press again and it rolls again.

- Hit another marble and you both bounce.
- Leave the track and you start over from the last flag.

## Pictures

{{picture play.everything/gutter-before.png "The gutter as it was."}}
{{picture play.everything/gutter-now.png "And as it is now, a third wider."}}

## A table

| | On the track | On ice |
|---|---|---|
| **Heavy** | Starts slowly, holds its line | Hardly turns |
| **Light** | Quick, easily pushed | Slides past every bend |
| **Hollow** | Loud, and bounces high | Spins on the spot |

## Sounds

The bump as it is, {{sound play.everything/bump-now.wav}}, is a little long.

| | Now | New |
|---|---|---|
| **Bump** | {{sound play.everything/bump-now.wav}} | {{sound play.everything/bump-new.wav}} |
| **Roll** | {{sound play.everything/roll-now.wav}} | {{sound play.everything/roll-new.wav "softer"}} |

### Its numbers

{{numbers marble}}

## Steps

{{step "Roll" play.push "One marble, one track, and the push."}}
{{step "Meet" play.bump "A second marble, and what happens when they touch."}}

## Code

```
marble.Push(direction);
```

## Agent notes

- Made up. Keep one of everything here.
