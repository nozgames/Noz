//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The example of docs/NetGame.md, a client: snapshots in, a command out, the own player ahead of the server and
//  everybody else a little behind it.
//

using System.Text;

namespace NoZ.NetGame.Tests.TinyGame;

public struct TinyInput
{
    public sbyte Right, Forward;
    public ushort Yaw;
    public bool Throw;                  // pressed in this frame
}

public sealed class TinyClient
{
    private readonly NetClient _net;
    private readonly SnapshotClient<TinyNet, TinyHead, TinyEntity> _snapshots = new(TinyRules.Net);
    private readonly CmdRing<TinyNet, TinyCmd> _cmds = new(TinyRules.Net);
    private readonly int[] _seen = new int[SnapshotFormat<TinyNet, TinyHead, TinyEntity>.MaxEntities];     // each one's newest event
    private readonly bool[] _here = new bool[SnapshotFormat<TinyNet, TinyHead, TinyEntity>.MaxEntities];
    private TinyButtons _pressed;

    public readonly NetStrings Names = new(2, 16);
    public TinyHead Player;                                 // predicted: every command of ours has been run
    public float EyeX, EyeZ;                                // where it is drawn from: Player, a wrong guess drawn away softly
    private TinyHead _head;                                 // the server's word Player was last made from
    private float _offX, _offZ;                             // how far the guess was off, as of _offAt
    private int _offAt;
    public readonly TinyEntity[] Drawn = new TinyEntity[32];        // the others, at _snapshots.Clock.Time
    public int DrawnCount;
    public Action<int, TinyEvent, int>? Told;               // sounds, effects, the HUD: whose, what, its parm

    public int Slot => _net.Slot;
    public bool IsPlaying => _snapshots.Newest >= 0;
    public int SnapshotsRefused => _snapshots.Refused;

    public TinyClient(INetTransport transport, NetAddress server, string name, int nowMs, uint seed = 0)
    {
        _net = new NetClient(NetClientConfig.Default with { Protocol = TinyRules.Protocol, MaxClients = TinyRules.Net.MaxClients }, seed);
        _net.Connect(transport, server, Encoding.UTF8.GetBytes(name), nowMs);
        Array.Fill(_seen, NetEvents.NeverSeen);
    }

    public void Frame(int nowMs, in TinyInput input)
    {
        _net.Poll(nowMs);
        while (_net.TryGetEvent(out var e))
        {
            var data = _net.GetPayload(e);
            switch (e.Type)
            {
                case NetEventType.Gamestate:
                    var r = new MessageReader(data);
                    Names.Read(ref r);
                    _snapshots.Reset();
                    SnapshotFormat<TinyNet, TinyHead, TinyEntity>.ReadBaselines(ref r, _snapshots.Baselines);
                    Array.Fill(_seen, NetEvents.NeverSeen);
                    break;
                case NetEventType.Reliable:
                    Names.ReadCommand(data, out _);
                    break;
                case NetEventType.Message:
                    _snapshots.Read(data, e.Sequence);
                    break;
            }
        }
        _snapshots.AdvanceTime(nowMs);
        if (!IsPlaying) return;

        SendCommands(nowMs, input);
        Predict(nowMs);
        TellEvents();
        Draw();
    }

    private void SendCommands(int nowMs, in TinyInput input)
    {
        // Two frames in one millisecond are one command. A key pressed in the second goes with the next.
        if (input.Throw) _pressed |= TinyButtons.Throw;
        var cmd = new TinyCmd { Time = _snapshots.Clock.Time, Yaw = input.Yaw, Right = input.Right, Forward = input.Forward, Buttons = _pressed };
        if (_cmds.Add(cmd, nowMs)) _pressed = 0;

        _cmds.BeginMessages(_cmds.FirstUnacked(_snapshots.Head(_snapshots.Newest).CommandTime, out _));
        for (ReadOnlySpan<byte> m; (m = _cmds.NextMessage(_snapshots.NewestMessage)).Length > 0;)
            _net.Send(m, nowMs);
    }

    // The newest the server said of us, and on top of it what it hasn't run yet. Anew each frame: a guess that was
    // wrong is gone with the next snapshot, and the eye follows within SoftMs. Not when the server has put us somewhere
    // else: the two heads say so, as two entities do.
    private void Predict(int nowMs)
    {
        var guess = Player;
        var jumped = TinyNet.Jumped(_head.Me, _snapshots.Head(_snapshots.Newest).Me);
        Player = _head = _snapshots.Head(_snapshots.Newest);
        var n = _cmds.FirstAfter(Player.CommandTime);
        for (; n <= _cmds.Newest && _cmds[n].Time <= guess.CommandTime; n++) TinyRules.Run(ref Player, _cmds[n]);

        var left = Math.Max(0f, 1f - (nowMs - _offAt) / (float)TinyRules.SoftMs);
        var (wrongX, wrongZ) = (guess.Me.X - Player.Me.X, guess.Me.Z - Player.Me.Z);     // at the same command
        if (jumped) _offX = _offZ = left = 0f;
        else if (wrongX != 0f || wrongZ != 0f)
        {
            (_offX, _offZ, _offAt) = (_offX * left + wrongX, _offZ * left + wrongZ, nowMs);
            left = 1f;
        }

        for (; n <= _cmds.Newest; n++) TinyRules.Run(ref Player, _cmds[n]);
        (EyeX, EyeZ) = (Player.Me.X + _offX * left, Player.Me.Z + _offZ * left);
    }

    private void Draw()
    {
        DrawnCount = 0;
        if (!_snapshots.Pair(_snapshots.Clock.Time, out var from, out var to, out var t)) return;
        var at = 0;
        foreach (ref readonly var entity in _snapshots.Entities(from))
        {
            ref var drawn = ref Drawn[DrawnCount++];
            drawn = entity;
            if (!_snapshots.Later(to, ref at, entity, out var later)) continue;
            drawn.X += (later.X - entity.X) * t;
            drawn.Z += (later.Z - entity.Z) * t;
        }
    }

    // Each snapshot once, when what is drawn has come to it.
    private void TellEvents()
    {
        while (_snapshots.NextReached(_snapshots.Clock.Time, out var snapshot))
        {
            Array.Clear(_here);
            TellEvents(_snapshots.Head(snapshot).Me with { Number = Slot });
            foreach (ref readonly var entity in _snapshots.Entities(snapshot)) TellEvents(entity);
            for (var i = 0; i < _seen.Length; i++)
                if (!_here[i]) _seen[i] = NetEvents.NeverSeen;
        }
    }

    private void TellEvents(in TinyEntity entity)
    {
        const int kept = 2;             // Event and EventBefore
        _here[entity.Number] = true;
        ref var seen = ref _seen[entity.Number];
        var news = NetEvents.Since(seen, entity.Event, kept);
        seen = entity.Event;
        if (news > 1) Tell(entity.Number, NetEvents.Unpacked(entity.EventBefore));
        if (news > 0) Tell(entity.Number, (entity.Event & NetEvents.EventMask, entity.EventParm));
    }

    private void Tell(int number, (int Event, int Parm) what)
    {
        if (what.Event != 0) Told?.Invoke(number, (TinyEvent)what.Event, what.Parm);        // 0: over
    }
}
