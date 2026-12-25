//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The example of docs/NetGame.md: two players on a field, one ball to throw. This file is what both sides have:
//  the three structs, how they go over the wire, and what a command does to a player.
//

using System.Runtime.InteropServices;

namespace NoZ.NetGame.Tests.TinyGame;

[Flags]
public enum TinyButtons : byte { Throw = 1 }
public enum TinyKind { None, Player, Ball, Post }
public enum TinyEvent { None, Throw, Hit }

// What a player wants, once a frame. Whole numbers: both sides then run exactly the same.
[StructLayout(LayoutKind.Sequential)]
public struct TinyCmd
{
    public int Time;                // server time, ms
    public ushort Yaw;              // 65536 a turn, 0: +Z
    public sbyte Right, Forward;    // along X and Z, -127 to 127
    public TinyButtons Buttons;
}

// Whatever there is to see. No padding: snapshots compare the bytes.
[StructLayout(LayoutKind.Sequential)]
public struct TinyEntity
{
    public int Number;              // players: their client slot
    public TinyKind Kind;
    public float X, Z;              // metres
    public int JumpTime;            // server time it was last put somewhere else; the own player's is in the head, with Me
    public int Event, EventParm;    // the newest (NetEvents) ...
    public int EventBefore;         // ... and the one before it
}

// What a snapshot has once: the player it goes to, as the server has them. Prediction goes on from here.
[StructLayout(LayoutKind.Sequential)]
public struct TinyHead
{
    public int CommandTime;         // of the last command run
    public int Score;
    public TinyEntity Me;
}

public struct TinyNet : INetCmd<TinyCmd>, INetSnapshot<TinyHead, TinyEntity>
{
    public static NetFieldTable CmdFields { get; } = MakeCmd();
    public static NetFieldTable EntityFields { get; } = MakeEntity();
    private static readonly NetFieldTable s_head = MakeHead();

    private static NetFieldTable MakeCmd()
    {
        TinyCmd c = default;
        return NetFieldTable.Create<TinyCmd>(
            NetField.Of(ref c, ref c.Yaw, NetFieldKind.UInt, 16),
            NetField.Of(ref c, ref c.Right, NetFieldKind.Int, 8),
            NetField.Of(ref c, ref c.Forward, NetFieldKind.Int, 8),
            NetField.Of(ref c, ref c.Buttons, NetFieldKind.UInt, 8));
    }

    // Those that change most first: what lies behind the last changed one costs nothing.
    private static NetFieldTable MakeEntity()
    {
        TinyEntity e = default;
        return NetFieldTable.Create<TinyEntity>(
            NetField.Of(ref e, ref e.X, NetFieldKind.Float, 32),
            NetField.Of(ref e, ref e.Z, NetFieldKind.Float, 32),
            NetField.Of(ref e, ref e.Event, NetFieldKind.UInt, NetEvents.Bits),
            NetField.Of(ref e, ref e.EventParm, NetFieldKind.Int, 16),
            NetField.Of(ref e, ref e.EventBefore, NetFieldKind.Int, 32),
            NetField.Of(ref e, ref e.JumpTime, NetFieldKind.Int, 32),
            NetField.Of(ref e, ref e.Kind, NetFieldKind.UInt, 2));
    }

    private static NetFieldTable MakeHead()
    {
        TinyHead h = default;
        return NetFieldTable.Create<TinyHead>(
            NetField.Of(ref h, ref h.CommandTime, NetFieldKind.Int, 32),
            NetField.Of(ref h, ref h.Score, NetFieldKind.UInt, 16));
    }

    public static ref int Time(ref TinyCmd cmd) => ref cmd.Time;

    public static int EntityNumBits => 5;           // 0 to 30; 31 says "no more"
    public static ref int Number(ref TinyEntity entity) => ref entity.Number;
    public static bool Jumped(in TinyEntity from, in TinyEntity to) => from.JumpTime != to.JumpTime || from.Kind != to.Kind;

    public static void WriteHead(ref MessageWriter w, in TinyHead from, in TinyHead to)
    {
        NetDelta.Write(ref w, s_head, from, to);
        NetDelta.Write(ref w, EntityFields, from.Me, to.Me);
    }

    public static void ReadHead(ref MessageReader r, in TinyHead from, out TinyHead to)
    {
        NetDelta.Read(ref r, s_head, from, out to);
        NetDelta.Read(ref r, EntityFields, from.Me, out to.Me);
    }

    public static bool IsSane(in TinyHead head) => IsSane(head.Me);
    public static bool IsSane(in TinyEntity entity) => float.IsFinite(entity.X) && float.IsFinite(entity.Z);
}

public static class TinyRules
{
    public const uint Protocol = 1;                 // another one for every change to what is sent
    public const int TickMs = 16;
    public const int TicksPerSnapshot = 2;
    public const int EventMs = 300;                 // fresh, and in every snapshot, for this long
    public const int SoftMs = 100;                  // a wrong guess of the own player is drawn away in this time
    public const float Field = 10f;                 // metres from the middle to each side
    public const float RunSpeed = 6f, BallSpeed = 18f, HitRange = 0.7f;

    public static NetGameConfig Net => NetGameConfig.Default with
    {
        MaxClients = 2,
        MaxSnapshotEntities = 31,
        MaxSnapshotBytes = 1200,
    };

    // The one place where a command moves a player: the server's word, and the client's guess of it. It uses nothing
    // but what the snapshot's head and the command have. A command run already does nothing.
    public static void Run(ref TinyHead player, in TinyCmd cmd)
    {
        var ms = cmd.Time - player.CommandTime;
        if (ms <= 0) return;
        player.CommandTime = cmd.Time;
        var step = Math.Min(ms, 100) * 0.001f * RunSpeed / 127f;
        player.Me.X = Math.Clamp(player.Me.X + cmd.Right * step, -Field, Field);
        player.Me.Z = Math.Clamp(player.Me.Z + cmd.Forward * step, -Field, Field);
    }
}
