//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A command, a head and an entity of no game, with every kind of field, and a session of them over a bad line.
//

using System.Runtime.InteropServices;

namespace NoZ.NetGame.Tests;

[StructLayout(LayoutKind.Sequential)]
public struct Cmd
{
    public int Time;
    public float Yaw;
    public sbyte Forward;
    public byte Buttons;
    public ushort Aim;
}

[StructLayout(LayoutKind.Sequential)]
public struct Head
{
    public int CommandTime;
    public int Health;
    public float X;
}

[StructLayout(LayoutKind.Sequential)]
public struct Thing
{
    public int Number;
    public int Kind;
    public float X, Y;
    public float Yaw;
    public int JumpTime;        // the server's time when it was last put somewhere else
    public int Event;
}

public struct Net : INetCmd<Cmd>, INetSnapshot<Head, Thing>
{
    public const int EventBits = 10;        // its own, not NetEvents.Bits: the hashes in LayoutTests are of the messages

    public static NetFieldTable CmdFields { get; } = MakeCmd();
    public static NetFieldTable EntityFields { get; } = MakeThing();
    private static readonly NetFieldTable s_head = MakeHead();

    private static NetFieldTable MakeCmd()
    {
        Cmd c = default;
        return NetFieldTable.Create<Cmd>(
            NetField.Of(ref c, ref c.Yaw, NetFieldKind.Float, 32),
            NetField.Of(ref c, ref c.Forward, NetFieldKind.Int, 8),
            NetField.Of(ref c, ref c.Buttons, NetFieldKind.UInt, 8),
            NetField.Of(ref c, ref c.Aim, NetFieldKind.UInt, 16));
    }

    private static NetFieldTable MakeHead()
    {
        Head h = default;
        return NetFieldTable.Create<Head>(
            NetField.Of(ref h, ref h.CommandTime, NetFieldKind.Int, 32),
            NetField.Of(ref h, ref h.Health, NetFieldKind.Int, 16),
            NetField.Of(ref h, ref h.X, NetFieldKind.Float, 32));
    }

    private static NetFieldTable MakeThing()
    {
        Thing t = default;
        return NetFieldTable.Create<Thing>(
            NetField.Of(ref t, ref t.X, NetFieldKind.Float, 32),
            NetField.Of(ref t, ref t.Y, NetFieldKind.FloatFull, 32),
            NetField.Of(ref t, ref t.Yaw, NetFieldKind.Angle, 16),
            NetField.Of(ref t, ref t.Kind, NetFieldKind.UInt, 4),
            NetField.Of(ref t, ref t.JumpTime, NetFieldKind.Int, 32),
            NetField.Of(ref t, ref t.Event, NetFieldKind.UInt, EventBits));
    }

    public static ref int Time(ref Cmd cmd) => ref cmd.Time;

    public static int EntityNumBits => 6;
    public static ref int Number(ref Thing thing) => ref thing.Number;
    public static bool Jumped(in Thing from, in Thing to) => from.JumpTime != to.JumpTime;
    public static void WriteHead(ref MessageWriter w, in Head from, in Head to) => NetDelta.Write(ref w, s_head, from, to);
    public static void ReadHead(ref MessageReader r, in Head from, out Head to) => NetDelta.Read(ref r, s_head, from, out to);
    public static bool IsSane(in Head head) => float.IsFinite(head.X);
    public static bool IsSane(in Thing thing) => float.IsFinite(thing.X + thing.Y);
}

// One client and one server. Packets are lost and overtake each other; everything comes from the seed.
public sealed class Session
{
    private const int Queue = 64, FrameMs = 8, TickMs = 16;

    private struct Packet
    {
        public int At, Length;          // At 0: empty
        public uint Sequence;
    }

    private sealed class Line
    {
        private readonly Packet[] _packets = new Packet[Queue];
        private readonly byte[] _data = new byte[Queue * 4096];

        public void Send(ReadOnlySpan<byte> data, uint sequence, int at)
        {
            for (var i = 0; i < Queue; i++)
            {
                if (_packets[i].At != 0) continue;
                _packets[i] = new Packet { At = at, Length = data.Length, Sequence = sequence };
                data.CopyTo(_data.AsSpan(i * 4096, 4096));
                return;
            }
            throw new InvalidOperationException("The line is full");
        }

        public ReadOnlySpan<byte> Receive(int now, out uint sequence)
        {
            var first = -1;
            for (var i = 0; i < Queue; i++)
                if (_packets[i].At != 0 && _packets[i].At <= now && (first < 0 || _packets[i].At < _packets[first].At)) first = i;
            sequence = first < 0 ? 0 : _packets[first].Sequence;
            if (first < 0) return default;
            _packets[first].At = 0;
            return _data.AsSpan(first * 4096, _packets[first].Length);
        }
    }

    public static NetGameConfig Config => NetGameConfig.Default with { MaxClients = 2, MaxSnapshotEntities = 64, MaxSnapshotBytes = 4096 };

    public readonly SnapshotServer<Net, Head, Thing> Server = new(Config);
    public readonly SnapshotClient<Net, Head, Thing> Client = new(Config);
    public readonly CmdRing<Net, Cmd> Cmds = new(Config);
    public readonly Thing[] Things = new Thing[60];
    public readonly bool[] There = new bool[60];
    public int Now = 1000, Wrong, Ran, Snapshots;
    public long Bytes;
    public ulong Hash = 14695981039346656037;

    private readonly Line _up = new(), _down = new();
    private readonly float _loss;
    private readonly int _delay, _jitter;
    private readonly Thing[] _sent;             // what each snapshot was, to compare
    private readonly int[] _sentCount = new int[Config.Backup];
    private readonly Head[] _sentHead = new Head[Config.Backup];
    private NetRandom _random;
    private Head _head;
    private uint _message;
    private uint _packet;
    private int _lastRun;

    public Session(uint seed, float loss, int delay, int jitter)
    {
        _random = new NetRandom(seed);
        _loss = loss;
        _delay = delay;
        _jitter = jitter;
        _sent = new Thing[Config.Backup * 64];
        for (var i = 0; i < 8; i++)
        {
            Move(i, first: true);
            Server.SetBaseline(i, Things[i]);
        }
        Server.Baselines.CopyTo(Client.Baselines, 0);
    }

    public void Run(int frames)
    {
        for (var i = 0; i < frames; i++)
        {
            Now += FrameMs;
            ClientFrame();
            ReadCmds();
            if (Now % TickMs == 0) Tick();
        }
    }

    private void ClientFrame()
    {
        for (ReadOnlySpan<byte> data; (data = _down.Receive(Now, out var sequence)).Length > 0;)
            if (Client.Read(data, sequence)) Compare(sequence);
        Client.AdvanceTime(Now);
        if (Client.Newest < 0) return;
        Cmds.Add(new Cmd { Time = Client.Clock.Time, Yaw = _random.Range(0, 5) * 0.37f, Forward = (sbyte)_random.Range(-127, 127), Buttons = (byte)_random.Range(0, 3), Aim = (ushort)Now }, Now);
        Up(Client.NewestMessage);
    }

    private void Up(uint acked)
    {
        Cmds.BeginMessages(Cmds.FirstUnacked(Client.Head(Client.Newest).CommandTime, out _));
        for (ReadOnlySpan<byte> m; (m = Cmds.NextMessage(acked)).Length > 0;) Send(_up, m, ++_packet);
    }

    private void ReadCmds()
    {
        for (ReadOnlySpan<byte> data; (data = _up.Receive(Now, out _)).Length > 0;)
        {
            var r = new CmdReader<Net, Cmd>(data, Config);
            if (!r.Valid) Wrong++;
            Server.Acknowledge(0, r.Acked, Now);
            while (r.Next(out var cmd))
            {
                if (cmd.Time <= _lastRun) continue;
                _lastRun = cmd.Time;
                Ran++;
                _head.CommandTime = cmd.Time;
                _head.X += cmd.Forward * 0.001f;
                var number = 0;
                while (number <= Cmds.Newest && Cmds[Math.Max(1, Cmds.Newest - number)].Time != cmd.Time) number++;
                if (!Same(Cmds[Math.Max(1, Cmds.Newest - number)], cmd)) Wrong++;
            }
        }
    }

    private void Move(int i, bool first)
    {
        ref var t = ref Things[i];
        if (first) t = new Thing { Number = i, Kind = i % 7 };
        There[i] = true;
        t.X += _random.Range(-8, 8) * 0.25f;
        t.Y += 0.01f;
        t.Yaw = _random.Range(0, 31) * 11.25f;        // one that 16 bits hold
        if (_random.Range(0, 40) == 0) t.JumpTime = Now;
        if (_random.Range(0, 10) == 0) t.Event = NetEvents.Next(t.Event, 3) & (1 << Net.EventBits) - 1;
    }

    private void Tick()
    {
        for (var i = 0; i < Things.Length; i++)
        {
            if (!There[i] && _random.Range(0, 200) == 0) Move(i, first: true);
            else if (There[i] && _random.Range(0, 300) == 0) There[i] = false;
            else if (There[i] && _random.Range(0, 2) != 0) Move(i, first: false);
        }
        _head.Health = _random.Range(-20, 100);
        Snapshots++;
        _message++;
        var frame = (int)(_message % (uint)Config.Backup);
        Server.Begin(0, _message, Now, Now, _head);
        _sentHead[frame] = _head;
        _sentCount[frame] = 0;
        for (var i = 0; i < Things.Length; i++)
        {
            if (!There[i]) continue;
            Server.Add(Things[i]);
            _sent[frame * 64 + _sentCount[frame]++] = Things[i];
        }
        Send(_down, Server.End(), _message);
    }

    private void Send(Line line, ReadOnlySpan<byte> data, uint sequence)
    {
        Bytes += data.Length;
        foreach (var b in data) Hash = (Hash ^ b) * 1099511628211;
        if (_random.NextFloat() < _loss) return;
        line.Send(data, sequence, Now + _delay + _random.Range(0, _jitter));
    }

    // What was taken is what was sent, whichever snapshot it was a delta from.
    private void Compare(uint sequence)
    {
        var frame = (int)(sequence % (uint)Config.Backup);
        var got = Client.Entities(Client.Newest);
        if (!MemoryMarshal.AsBytes(got).SequenceEqual(MemoryMarshal.AsBytes(_sent.AsSpan(frame * 64, _sentCount[frame])))) Wrong++;
        if (!Same(Client.Head(Client.Newest), _sentHead[frame])) Wrong++;
    }

    private static bool Same<T>(in T a, in T b) where T : unmanaged =>
        MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in a)).SequenceEqual(MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in b)));
}
