//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The example of docs/NetGame.md, the server: commands in, ticks, snapshots out.
//

using System.Text;

namespace NoZ.NetGame.Tests.TinyGame;

public sealed class TinyServer
{
    private const int MaxClients = 2, MaxEntities = 31;

    private readonly NetServer _net;
    private readonly SnapshotServer<TinyNet, TinyHead, TinyEntity> _snapshots = new(TinyRules.Net);
    private readonly NetStrings _names = new(MaxClients, 16);
    private readonly EntitySlots _slots = new(MaxEntities, reserved: MaxClients);
    private readonly byte[] _gamestate = new byte[2048];

    // The game. A player is in Players only, everything else in Entities only.
    public readonly TinyHead[] Players = new TinyHead[MaxClients];
    public readonly TinyEntity[] Entities = new TinyEntity[MaxEntities];
    private readonly int[] _eventAt = new int[MaxClients];
    private int _ball = -1, _thrower;           // one ball at a time
    private float _ballX, _ballZ;               // metres a second
    private int _ticks;

    public int Time { get; private set; }       // of the last tick
    private int _clock;                         // of this frame

    public bool IsPlaying(int slot) => _net.GetState(slot) == NetSlotState.Active;
    public int Ping(int slot) => _snapshots.Ping(slot);

    public TinyServer(INetTransport transport, int nowMs, uint seed = 0)
    {
        _net = new NetServer(NetServerConfig.Default with { MaxClients = MaxClients, Protocol = TinyRules.Protocol }, seed);
        _net.AddTransport(transport);
        Time = _clock = nowMs;

        // What is there from the start is a baseline: it is sent whole once, in the gamestate.
        var post = _slots.Take(Time);
        Entities[post] = new TinyEntity { Number = post, Kind = TinyKind.Post, X = 4f };
        _snapshots.SetBaseline(post, Entities[post]);
        _net.SetGamestate(MakeGamestate(), nowMs);
    }

    // What a client must know before its first snapshot.
    private ReadOnlySpan<byte> MakeGamestate()
    {
        var w = new MessageWriter(_gamestate);
        _names.Write(ref w);
        SnapshotFormat<TinyNet, TinyHead, TinyEntity>.WriteBaselines(ref w, _snapshots.Baselines, _snapshots.HasBaseline);
        return w.Data;
    }

    public void Frame(int nowMs)
    {
        _clock = nowMs;
        _net.Poll(nowMs);
        Span<char> name = stackalloc char[64];
        while (_net.TryGetEvent(out var e))
        {
            switch (e.Type)
            {
                case NetEventType.ClientConnected:
                    var info = _net.GetPayload(e);
                    SetName(e.Slot, info.Length <= name.Length ? name[..Encoding.UTF8.GetChars(info, name)] : default);
                    break;
                case NetEventType.ClientActive:
                    _snapshots.Reset(e.Slot);
                    Players[e.Slot] = new TinyHead { CommandTime = Time, Me = { JumpTime = Players[e.Slot].Me.JumpTime } };
                    Place(e.Slot);
                    break;
                case NetEventType.ClientDisconnected:
                    SetName(e.Slot, default);
                    break;
                case NetEventType.Message:
                    RunCommands(e.Slot, _net.GetPayload(e));
                    break;
            }
        }
        while (Time + TinyRules.TickMs <= nowMs)
        {
            Time += TinyRules.TickMs;
            Tick();
            if (++_ticks % TinyRules.TicksPerSnapshot == 0) SendSnapshots();
        }
    }

    // Who is here hears of it by a command, who is on the way or comes later by the gamestate.
    private void SetName(int slot, ReadOnlySpan<char> name)
    {
        if (!_names.Set(slot, name)) return;
        Span<byte> command = stackalloc byte[80];
        command = command[.._names.WriteCommand(slot, command)];
        for (var i = 0; i < MaxClients; i++) _net.QueueReliable(i, command);
        _net.UpdateGamestate(MakeGamestate());
    }

    // ------------------------------------------------------------------ the game

    // A player is moved by their commands, as they come; the ticks move the rest.
    private void RunCommands(int slot, ReadOnlySpan<byte> message)
    {
        if (!IsPlaying(slot)) return;
        var r = new CmdReader<TinyNet, TinyCmd>(message, TinyRules.Net);
        if (!r.Valid) return;
        _snapshots.Acknowledge(slot, r.Acked, _clock);
        ref var player = ref Players[slot];
        while (r.Next(out var cmd))
        {
            cmd.Time = TinyRules.Net.HoldCmdTime(cmd.Time, _clock, Time);
            if (cmd.Time <= player.CommandTime) continue;       // run already: each comes until it is acknowledged
            TinyRules.Run(ref player, cmd);
            if ((cmd.Buttons & TinyButtons.Throw) != 0) Throw(slot, cmd.Yaw);
        }
    }

    private void Throw(int slot, ushort yaw)
    {
        if (_ball >= 0) return;
        var number = _slots.Take(Time);
        if (number < 0) return;
        ref var me = ref Players[slot].Me;
        Entities[number] = new TinyEntity { Number = number, Kind = TinyKind.Ball, X = me.X, Z = me.Z, JumpTime = Time };
        var (sin, cos) = MathF.SinCos(yaw * (MathF.Tau / 65536f));
        (_ball, _thrower, _ballX, _ballZ) = (number, slot, sin * TinyRules.BallSpeed, cos * TinyRules.BallSpeed);
        Tell(slot, TinyEvent.Throw, number);
    }

    private void Tick()
    {
        for (var i = 0; i < MaxClients; i++)
        {
            ref var me = ref Players[i].Me;
            if (Time - _eventAt[i] >= TinyRules.EventMs) (me.Event, me.EventParm, me.EventBefore) = (NetEvents.Over(me.Event), 0, 0);
        }

        if (_ball < 0) return;
        ref var ball = ref Entities[_ball];
        ball.X += _ballX * TinyRules.TickMs * 0.001f;
        ball.Z += _ballZ * TinyRules.TickMs * 0.001f;
        var other = 1 - _thrower;
        ref var target = ref Players[other].Me;
        var hit = IsPlaying(other) && MathF.Abs(ball.X - target.X) < TinyRules.HitRange && MathF.Abs(ball.Z - target.Z) < TinyRules.HitRange;
        if (hit)
        {
            Players[_thrower].Score++;
            Tell(other, TinyEvent.Hit, _thrower);
            Place(other);
        }
        if (!hit && MathF.Abs(ball.X) < TinyRules.Field && MathF.Abs(ball.Z) < TinyRules.Field) return;
        Entities[_ball] = default;
        _slots.GiveBack(_ball, Time);
        _ball = -1;
    }

    // Somewhere else at once: nobody may draw them on the way there. Never the time of the jump before: a snapshot may
    // have gone out between two of the same tick.
    public void Place(int slot)
    {
        ref var me = ref Players[slot].Me;
        me.Number = slot;
        me.Kind = TinyKind.Player;
        me.X = 0f;
        me.Z = slot == 0 ? -8f : 8f;
        me.JumpTime = Math.Max(Time, me.JumpTime + 1);
    }

    private void Tell(int slot, TinyEvent ev, int parm)
    {
        ref var me = ref Players[slot].Me;
        me.EventBefore = NetEvents.Packed(me.Event, me.EventParm);
        me.Event = NetEvents.Next(me.Event, (int)ev);
        me.EventParm = parm;
        _eventAt[slot] = Time;
    }

    // ------------------------------------------------------------------ who is sent what: here everything

    private void SendSnapshots()
    {
        for (var slot = 0; slot < MaxClients; slot++)
        {
            if (!IsPlaying(slot)) continue;
            _snapshots.Begin(slot, _net.GetChannel(slot).OutgoingSequence, Time, _clock, Players[slot]);
            for (var i = 0; i < _slots.End; i++)
            {
                if (i < MaxClients)
                {
                    if (i != slot && IsPlaying(i)) _snapshots.Add(Players[i].Me);       // the own one is the head
                }
                else if (_slots.Has(i)) _snapshots.Add(Entities[i]);
            }
            var message = _snapshots.End();
            if (message.Length > 0) _net.Send(slot, message, _clock);
        }
    }
}
