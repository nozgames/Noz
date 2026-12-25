//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A client's commands: kept for prediction, and sent until the server says it has run them (Quake 3
//  CL_CreateCmd, CL_WritePacket). Commands are numbered from 1.
//

namespace NoZ;

public sealed class CmdRing<TNet, TCmd> where TNet : struct, INetCmd<TCmd> where TCmd : unmanaged
{
    private readonly NetGameConfig _config;
    private readonly TCmd[] _cmds;
    private readonly int[] _madeAt;
    private readonly byte[] _message;
    private readonly int _mask;
    private int _next, _tail;           // of the messages being written

    public int Newest { get; private set; }     // 0: none yet

    public unsafe CmdRing(in NetGameConfig config)
    {
        _config = config;
        _mask = NetGameConfig.PowerOfTwo(config.CmdBackup, nameof(config.CmdBackup)) - 1;
        _cmds = new TCmd[config.CmdBackup];
        _madeAt = new int[config.CmdBackup];
        // The command that no longer fits is written too, and then left out: as large as one can be.
        var largest = 8 + sizeof(TCmd) * 2;
        if (config.MaxCmdBytes < CmdFormat<TNet, TCmd>.HeaderBytes + largest || config.MaxCmdsPerMessage is < 1 or > 255)
            throw new ArgumentException("A message must have room for a command");
        _message = new byte[config.MaxCmdBytes + largest];
    }

    public ref readonly TCmd this[int number] => ref _cmds[number & _mask];
    public int MadeAt(int number) => _madeAt[number & _mask];       // the clock Add was given
    private int TimeOf(int number) => CmdFormat<TNet, TCmd>.Time(_cmds[number & _mask]);

    // Another server. A new level of the same one goes on counting.
    public void Reset() => Newest = _next = _tail = 0;

    // False: there is one of this time already. Times are whole milliseconds, and of two with one time the
    // server would only ever run the first.
    public bool Add(in TCmd cmd, int clockMs)
    {
        if (Newest > 0 && TimeOf(Newest) == CmdFormat<TNet, TCmd>.Time(cmd)) return false;
        Newest++;
        _cmds[Newest & _mask] = cmd;
        _madeAt[Newest & _mask] = clockMs;
        return true;
    }

    // The first the server had not run at this time of its last one: prediction runs from here to Newest.
    // Newest + 1: it has run them all.
    public int FirstAfter(int commandTime)
    {
        var oldest = Math.Max(1, Newest - _cmds.Length + 1);
        var n = Newest + 1;
        while (n > oldest && TimeOf(n - 1) > commandTime) n--;
        return n;
    }

    // How long ago the command of this time was made: the ping, when it is the newest the server has run.
    public bool TryAge(int commandTime, int clockMs, out int ms)
    {
        var n = FirstAfter(commandTime) - 1;
        var found = n > 0 && n > Newest - _cmds.Length && TimeOf(n) == commandTime;
        ms = found ? clockMs - MadeAt(n) : 0;
        return found;
    }

    // ------------------------------------------------------------------ messages

    // The oldest to send: every one the server hasn't run goes out each time, so a run of lost packets loses
    // none. capped: some are left out, older than MaxResendMs.
    public int FirstUnacked(int commandTime, out bool capped)
    {
        capped = false;
        var oldest = Math.Max(1, Newest - _cmds.Length + 2);        // the one before the first is written too
        var limit = Newest > 0 ? TimeOf(Newest) - _config.MaxResendMs : 0;
        var n = Newest;
        while (n > 1)
        {
            var before = TimeOf(n - 1);
            if (before <= commandTime) break;
            if (n <= oldest || before < limit)
            {
                capped = true;
                break;
            }
            n--;
        }
        return n;
    }

    // Begins the messages that carry the commands from first to Newest; NextMessage until it is empty gives them.
    // Hundreds of frames a second on a slow line are more than one message holds. The older ones then go ahead in
    // messages of their own, and the last is filled up from the newest back: whatever a message is the first to
    // carry, the next ones carry too, so one lost message still loses nothing.
    public void BeginMessages(int first)
    {
        _next = Math.Max(1, first);
        _tail = Math.Max(_next, Newest - _config.MaxCmdsPerMessage + 1);
        while (_tail <= Newest)
        {
            Write(_tail, Newest, 0, out var fits);
            if (_tail + fits > Newest) break;
            _tail = Newest - fits + 1;
        }
    }

    // acked: SnapshotClient.NewestMessage. Good until the next call.
    public ReadOnlySpan<byte> NextMessage(uint acked) => NextMessage(acked, out _);

    public ReadOnlySpan<byte> NextMessage(uint acked, out int count)
    {
        count = 0;
        if (_next > Newest) return default;
        var length = Write(_next, _next < _tail ? _tail - 1 : Newest, acked, out count);
        _next += count;
        return _message.AsSpan(0, length);
    }

    // The commands from first on, up to last or as many as fit.
    private int Write(int first, int last, uint acked, out int count)
    {
        var w = new MessageWriter(_message);
        w.WriteByte(NetGameMessage.Cmds);
        w.WriteUInt(acked);
        w.WriteByte(0);
        TCmd before = default;
        TNet.Time(ref before) = first > 1 ? TimeOf(first - 1) : 0;
        w.WriteInt(TNet.Time(ref before));
        count = 0;
        var length = w.Length;
        for (var n = first; n <= last && count < _config.MaxCmdsPerMessage; n++)
        {
            ref var cmd = ref _cmds[n & _mask];
            CmdFormat<TNet, TCmd>.Write(ref w, before, cmd);
            if (w.Length > _config.MaxCmdBytes) break;
            before = cmd;
            count++;
            length = w.Length;
        }
        _message[CmdFormat<TNet, TCmd>.CountAt] = (byte)count;
        return length;
    }
}
