# How a network game is laid out

A server that owns the game, clients that send what their player wants and draw what the server says: Quake 3's model,
for a few players and fast movement. `NoZ.NetGame` has the commands and the snapshots of it
([its README](../src/NoZ.NetGame/README.md) says what each class does), `NoZ.Engine/Network` the connection. The rest is the game's.

**Start from the example**: [tests/NoZ.NetGame.Tests/TinyGame](../tests/NoZ.NetGame.Tests/TinyGame), a whole game of two
players and one ball in three files, played over a bad line by its tests. Copy the three, change the structs, go on from
there. A game's project references `NoZ.NetGame.csproj` itself; the engine doesn't bring it.

| File | What is in it |
|---|---|
| `TinyShared.cs` | the command, the entity, the head; `TinyNet`, how they go over the wire; `TinyRules.Run`, what a command does to a player; sizes and times |
| `TinyServer.cs` | commands in, ticks, snapshots out |
| `TinyClient.cs` | snapshots in, a command out; prediction, a wrong guess drawn away over 100 ms, drawing, events |
| `TinyGameTests.cs` | both in one process, over `LoopbackNetwork` and `NetSim` |

## A frame

**Server**: `NetServer.Poll`; each command that is new runs at `HoldCmdTime`; as many ticks as the clock has passed move
everything that isn't a player; every second or third tick each client gets a snapshot.

**Client**: `NetClient.Poll`; `AdvanceTime`; make a command, send all the server hasn't run; predict; tell the events; draw.

Three times are on the screen at once. The own player is *ahead* of the server by the way there: the newest snapshot's, and
every command since run on top of it. Everybody else is *behind* by the way back, and between two snapshots.

## Rules

1. **What a command does to its player is one function, in the shared file.** It reads the head and the command and nothing
   else. What it needs besides (a stun, a slow field) goes into the head. Both sides run it: when they disagree, the player
   is put right at every snapshot.
2. **The server believes no time and no place a client sends.** `HoldCmdTime` holds the time; a command has keys and
   angles, never a position.
3. **One command a millisecond.** `CmdRing.Add` refuses a second one of the same time, as the server would never run it.
   What was pressed stays with the game until `Add` returns true, or a click is lost.
4. **All that isn't acknowledged is sent again**, in several messages when one can't hold it. None is left out to make
   room, only what is older than `MaxResendMs`. A game may send less often than it draws; the commands wait in the ring.
5. **What happened goes into the entity** (`NetEvents`), not into a message of its own: it then comes with the snapshot
   that shows it, and a lost one takes nothing with it. The example has two fields for it, the newest and the one before;
   where more happens at once have four, as `NetEvents` counts them. Keep it there for 300 ms or so, then all of them are over at once. Only what must arrive however late
   (a name, the end of the match) is a reliable command.
6. **A jump leaves a mark, in both states.** Who is put somewhere else carries the server's time of the last jump, in the
   entity (`Jumped` compares it) and in the own player's state in the head (the game compares it before it draws a wrong
   guess away, or the own eye flies across the level). A game with recordings and no field to spare counts the jumps in
   unused bits of its flags instead. A bit that turns is not enough: after two jumps it is as it was.
   [The rules of each](../src/NoZ.NetGame/README.md#a-jump-jumped).
7. **An entity's number rests before it is given again** (`EntitySlots`). Players have the numbers of their client slots.
8. **Structs without padding.** Snapshots compare bytes; a hole with something in it is a change that is no change. Fields
   that change most stand first in the table. A field that isn't in the table isn't sent.
9. **Every change to a table is another protocol number.** Old clients are refused then, instead of reading nonsense.

## Settings

`NetGameConfig`, the same on both sides; its `MaxClients` goes into `NetServerConfig` and `NetClientConfig` too, so that no
server gives a client a slot its arrays don't have. `MaxSnapshotEntities` × `Backup` × `MaxClients` entities are kept on the server:
set it to what one client can see, not to what the level has. `MaxSnapshotBytes` must hold a snapshot from nothing. What is
more than a packet goes in pieces, and one lost piece loses the snapshot, so stay under about 1,200 bytes in a usual frame.
`CmdBackup` 2048 is a second of commands and more at any frame rate. `CmdsAheadMs` and `CmdsBehindMs` are how far a client
may be from the server's clock before its commands are moved.
The server's time is 0 to `ServerClock.MaxTime`, 24 days: a snapshot of any other is refused. It begins with the server, not with the PC.

## What the example leaves out

- **Who is sent what.** It sends everything. A larger level adds only what the client could see; the order stays by number.
- **What is heard at once.** The own throw is told when the server says so. A game plays it when the key is pressed, and
  skips the event of its own player.
- **Hits where the shooter saw them.** The server has everybody ahead of where the thrower draws them. For a fast shot it
  keeps where players were for a few hundred ms and looks at the time in the command.
- **Another level**: `SnapshotServer.Reset`, new baselines, `NetServer.SetGamestate`; the client reads it as the first one.
- **A pause**: the server's time stands, and the client's `AdvanceTime` isn't called.
- **Recordings**: `SnapshotFormat` writes into any `MessageWriter`. A file keeps the protocol number.
- **The own computer as host**: the server and a client in one process over `LoopbackNetwork`, as in the tests.

## Test it on a bad line

`NetSim` around any transport delays, loses, repeats and reorders. Play with 100 ms and 5 % loss from the first day, and
keep the tests the example has: both sides see the same game in the end, every event is told once, nobody is drawn through
the field, and playing allocates nothing.
