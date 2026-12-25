# NoZ.NetGame

Commands and snapshots of a game laid out as Quake 3's: a server that runs the clients' commands, sends each client
what it sees, and clients that predict their own player and draw the rest between two snapshots. An assembly of its own:
nothing in the engine references it, it starts nothing by itself, and no class of a game's inherits from it. It knows
no entities, no level and no rules.

**A new game starts from [docs/NetGame.md](../../docs/NetGame.md)** and the small game that goes with it.

A game writes its three structs (a command, a head: what a snapshot has once, an entity) and one empty struct that says
how they go over the wire, `INetCmd<TCmd>` and `INetSnapshot<THead, TEntity>`. Their members are static: the compiler
makes a version of everything here for the game, native builds too, with no virtual call. Nothing is allocated after the
start.

| | |
|---|---|
| `NetGameConfig` | sizes and times, and `HoldCmdTime`: a command's time held to the server's clock |
| `CmdRing`, `CmdReader`, `CmdFormat` | a client's commands, kept for prediction and sent until the server has run them; the server's side of the message |
| `SnapshotServer` | each client's history, and the next snapshot as a delta from the newest it acknowledged |
| `SnapshotClient`, `ServerClock` | reads them; what time it is on the server; which two to draw between; each one once for its events |
| `SnapshotFormat` | the message itself, for recordings too, and the baselines in the gamestate |
| `NetEvents` | how an entity tells what happened to it, each thing once and in its order |
| `NetStrings` | short texts every client must know: names, what the host chose |
| `EntitySlots` | which entity numbers are taken, for a game that has no table yet |

The transport is `NoZ.Engine`'s (`NetServer`, `NetClient`, `NetSim` for a bad line). Who is sent what, prediction,
joining, a pause and how often a client sends are the game's.

## The bytes

They are written at the top of `CmdFormat.cs` and `SnapshotFormat.cs`, and `tests/NoZ.NetGame.Tests/LayoutTests.cs` holds
them. A change is a new protocol for every game, and makes its recordings unreadable.

## Commands

- Every command goes out again until the server has run it. More than one message holds are several messages; none is
  left out but those older than `MaxResendMs`.
- One command a millisecond: `CmdRing.Add` refuses a second of the same time, which the server would never run. Its keys
  belong in the next one: a game keeps what was pressed until `Add` has taken it.
- The server runs a command at `NetGameConfig.HoldCmdTime`, never at the time the client wrote into it.

## A jump: `Jumped`

What is put somewhere else (a teleport, a respawn) must not be drawn on its way there. The client compares two states, and
those between them may be lost, so each carries a mark that differs after any number of jumps.

**The mark belongs in both states: the entity's and the own player's, in the head.** The library compares entities only
(`SnapshotClient.Later`). The own player is the game's: where it draws a wrong guess away, or a recording between two
heads, it compares the marks of the two heads (the last it used and the newest, never the predicted one) and goes there at
once when they are unlike. Without it the own eye flies across the level.

**The server's time of the last jump**, for a game without recordings, or with a field to spare in both states:

- It tells whatever was lost. It costs up to 34 bits at a jump until the client has acknowledged it, and nothing else.
- No jump has the time of the one before: `Math.Max(time, last + 1)`. Commands run between ticks, so a snapshot may have
  gone out between two jumps of the same tick.

**A count of the jumps**, for a game whose recordings would need a second field table for a new field. It goes into unused
bits of a field that both states have (flags), if the table sends those bits already: a wider field is another layout too.

- More values than snapshots are kept (`Backup`): six bits, 64, for 32.
- It goes up by one at most from a snapshot to the next, however many jumps there were.
- The server counts by slot, outside what a respawn clears. The count goes on over a respawn, a new round, another level
  and somebody new in the slot, who is a jump too: the others may have lost every snapshot without either.
- Both are compared as unlike, never as greater: it comes round.
- Old recordings have no count: `Jumped` still looks at what they have.

A client keeps its old snapshots through a gap longer than `Backup`, and draws from the last one to the first after it. The
time is right there too. The count is right up to 63 snapshots; in a longer gap 64 jumps, or a multiple, look like none.

A bit that turns at each jump (Quake 3's `EF_TELEPORT_BIT`) is a count of two values: two jumps with the snapshot between
them lost, and the entity is drawn all the way across.
