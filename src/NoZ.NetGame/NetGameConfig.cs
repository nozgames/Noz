//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;

namespace NoZ;

// Sizes and times, the same on both sides. What lies in a message (fields, bits) is the game's
// INetCmd and INetSnapshot.
public struct NetGameConfig
{
    public int MaxClients;
    public int Backup;                  // snapshots both sides keep for the deltas; a power of two
    public int MaxSnapshotEntities;     // in one snapshot
    public int MaxSnapshotBytes;        // NetChannel splits what is more than a packet

    // A client makes a command a frame, one a millisecond at most, and prediction runs all of them the
    // server hasn't: a ring that is too short loses the oldest, and every frame is then put right.
    public int CmdBackup;               // a power of two
    public int MaxCmdsPerMessage;       // 255 at most: a byte in the message
    public int MaxCmdBytes;             // of a message; leaves room in a packet for the channel and reliable commands
    public int MaxResendMs;             // unacknowledged commands are sent again until they are older than the newest by this

    public int CmdsAheadMs;             // the server holds a command's time to its clock and this...
    public int CmdsBehindMs;            // ...and to its last tick less this

    public static NetGameConfig Default => new()
    {
        MaxClients = 16,
        Backup = 32,
        MaxSnapshotEntities = 256,
        MaxSnapshotBytes = 16000,
        CmdBackup = 2048,
        MaxCmdsPerMessage = 128,
        MaxCmdBytes = 900,
        MaxResendMs = 500,
        CmdsAheadMs = 200,
        CmdsBehindMs = 1000,
    };

    // The time a command runs at. clock: the server's time as of this frame; tick: its last tick's. Ahead is
    // counted from the clock: messages are read before the frame's ticks run, so after a long frame of the
    // host good commands are newer than the last tick by as much.
    public readonly int HoldCmdTime(int time, int clock, int tick) =>
        Math.Clamp(time, tick - CmdsBehindMs, Math.Max(clock, tick) + CmdsAheadMs);

    internal static int PowerOfTwo(int size, string what) =>
        BitOperations.IsPow2(size) ? size : throw new ArgumentException($"{what} must be a power of two, not {size}");
}

// How a game's command goes over the wire. The game writes one empty struct that implements this and
// INetSnapshot; the compiler makes a version of everything here for it, with no virtual call.
public interface INetCmd<TCmd> where TCmd : unmanaged
{
    static abstract NetFieldTable CmdFields { get; }        // without the time, which is sent before them
    static abstract ref int Time(ref TCmd cmd);             // server time, ms
}

// THead: what a snapshot has once, for the client it goes to (its player, a match). TEntity: what it has many of.
public interface INetSnapshot<THead, TEntity> where THead : unmanaged where TEntity : unmanaged
{
    static abstract int EntityNumBits { get; }              // the highest number they can write means "no more"
    static abstract NetFieldTable EntityFields { get; }     // without the number, which is sent before them
    static abstract ref int Number(ref TEntity entity);

    // It is somewhere else at once: nothing is drawn between the two. README.md says what to look at. Asked of entities
    // only: what a game compares of two heads (its own player) it asks itself.
    static abstract bool Jumped(in TEntity from, in TEntity to);

    static abstract void WriteHead(ref MessageWriter w, in THead from, in THead to);
    static abstract void ReadHead(ref MessageReader r, in THead from, out THead to);

    // False: no server sends that, and the snapshot is not taken.
    static virtual bool IsSane(in THead head) => true;
    static virtual bool IsSane(in TEntity entity) => true;
}

// The first byte of a message. A game's other messages take other numbers.
public static class NetGameMessage
{
    public const byte Snapshot = 1;     // from the server
    public const byte Cmds = 1;         // from a client
}
