//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Commands in a message: u8 type, u32 the newest snapshot the client has (0: none), u8 count, i32 the time of
//  the command before the first (0: none), then the commands, oldest first, each a delta from the one before it.
//

using System.Runtime.CompilerServices;

namespace NoZ;

public static class CmdFormat<TNet, TCmd> where TNet : struct, INetCmd<TCmd> where TCmd : unmanaged
{
    internal const int CountAt = 5;
    internal const int HeaderBytes = 10;

    public static int Time(in TCmd cmd) => TNet.Time(ref Unsafe.AsRef(in cmd));

    // The time: a bit and 8 bits of step, or a bit and 32 bits. Then the fields that changed.
    public static void Write(ref MessageWriter w, in TCmd from, in TCmd to)
    {
        var step = Time(to) - Time(from);
        if (step is >= 0 and < 256)
        {
            w.WriteBits(1, 1);
            w.WriteBits((uint)step, 8);
        }
        else
        {
            w.WriteBits(0, 1);
            w.WriteInt(Time(to));
        }
        NetDelta.Write(ref w, TNet.CmdFields, from, to);
    }

    public static void Read(ref MessageReader r, in TCmd from, out TCmd to)
    {
        var time = r.ReadBits(1) != 0 ? Time(from) + (int)r.ReadBits(8) : r.ReadInt();
        NetDelta.Read(ref r, TNet.CmdFields, from, out to);
        TNet.Time(ref to) = time;
    }
}

// The server's side of a message. The client sends every command until it is acknowledged, so most of them
// come more than once: the game runs those newer than the last one it ran, at NetGameConfig.HoldCmdTime.
public ref struct CmdReader<TNet, TCmd> where TNet : struct, INetCmd<TCmd> where TCmd : unmanaged
{
    private MessageReader _r;
    private TCmd _last;
    private int _left;

    public readonly bool Valid;
    public readonly uint Acked;         // for SnapshotServer.Acknowledge
    public readonly int Count;
    public readonly int BaseTime;       // of the command before the first; newer than the last one run: some never came

    public CmdReader(ReadOnlySpan<byte> message, in NetGameConfig config)
    {
        _r = new MessageReader(message);
        var type = _r.ReadByte();
        Acked = _r.ReadUInt();
        Count = _r.ReadByte();
        BaseTime = _r.ReadInt();
        _last = default;
        TNet.Time(ref _last) = BaseTime;
        Valid = type == NetGameMessage.Cmds && Count <= config.MaxCmdsPerMessage && !_r.Overflowed;
        _left = Valid ? Count : 0;
    }

    // Oldest first. False: no more, or the message is damaged from here on.
    public bool Next(out TCmd cmd)
    {
        cmd = default;
        if (_left == 0) return false;
        _left--;
        CmdFormat<TNet, TCmd>.Read(ref _r, _last, out cmd);
        if (_r.Overflowed) _left = 0;
        _last = cmd;
        return !_r.Overflowed;
    }
}
