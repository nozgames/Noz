//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using Xunit;

namespace NoZ.NetGame.Tests;

public class SnapshotTests
{
    private readonly SnapshotServer<Net, Head, Thing> _server = new(Session.Config);
    private readonly SnapshotClient<Net, Head, Thing> _client = new(Session.Config);
    private readonly byte[] _copy = new byte[4096];

    private byte[] Make(uint message, params Thing[] things)
    {
        _server.Begin(0, message, (int)message * 16, 0, new Head { Health = (int)message });
        foreach (var thing in things) Assert.True(_server.Add(thing));
        return _server.End().ToArray();
    }

    private void Send(uint message, params Thing[] things)
    {
        Assert.True(_client.Read(Make(message, things), message));
        _server.Acknowledge(0, _client.NewestMessage, 0);
    }

    [Fact]
    public void ADeltaFromOneThatNeverCameIsNotTaken()
    {
        var a = new Thing { Number = 1, X = 1 };
        Send(1, a);
        var lost = Make(2, a);
        Assert.Equal(1u, _server.Acked(0));
        _server.Acknowledge(0, 2, 0);           // it says it has it
        Assert.Equal(2u, _server.Acked(0));
        var next = Make(3, a);
        Assert.False(_client.Read(next, 3));
        Assert.Equal(1, _client.Refused);
        Assert.Equal(1u, _client.NewestMessage);
        Assert.True(_client.Read(lost, 2));
        Assert.True(_client.Read(next, 3));
        Assert.Equal(2u, _client.DeltaFrom(_client.Newest));
        Assert.False(_client.Read(next, 3));    // twice
        Assert.False(_client.Read(lost, 2));    // late
        Assert.Equal(1, _client.Refused);
    }

    // Longer without a word than both sides keep: a whole one again.
    [Fact]
    public void AnOldAcknowledgeIsNotUsed()
    {
        var a = new Thing { Number = 1, X = 1 };
        Send(1, a);
        for (var i = 2u; i < 40; i++) Make(i, a);
        Send(40, a);
        Assert.Equal(0u, _client.DeltaFrom(_client.Newest));         // whole
        Assert.Equal(1f, _client.Entities(_client.Newest)[0].X);
        Assert.Equal(new Head { Health = 40 }, _client.Head(_client.Newest));
    }

    [Fact]
    public void ADamagedOneTouchesNothing()
    {
        var a = new Thing { Number = 1, X = 1, Kind = 3 };
        Send(1, a);
        var good = Make(2, a with { X = 2 }, new Thing { Number = 5, Y = 0.3f }, new Thing { Number = 9, Y = 0.3f });
        for (var length = 0; length < good.Length - 1; length++)
        {
            Assert.False(_client.Read(good.AsSpan(0, length), 2));
            Assert.Equal(1u, _client.NewestMessage);
            Assert.Equal(a, _client.Entities(_client.Newest)[0]);
        }
        Assert.True(_client.Read(good, 2));
    }

    [Fact]
    public void WhatNoServerSendsIsNotTaken()
    {
        Assert.False(_client.Read(Make(1, new Thing { Number = 1, X = float.NaN }), 1));
        Assert.False(_client.Read(Make(1, new Thing { Number = 1, Y = float.PositiveInfinity }), 1));

        // Numbers that go back would come out twice.
        var w = new MessageWriter(_copy);
        w.WriteByte(1);
        w.WriteInt(16);
        w.WriteUInt(0);
        w.WriteBits(0, 1);
        foreach (var number in new uint[] { 5, 4, 63 })
        {
            w.WriteBits(number, 6);
            if (number != 63) w.WriteBits(0, 2);
        }
        Assert.False(_client.Read(w.Data, 1));
        Assert.Equal(3, _client.Refused);
        Assert.Equal(-1, _client.Newest);
    }

    [Fact]
    public void EntitiesAreAddedInOrder()
    {
        _server.Begin(0, 1, 0, 0, default);
        Assert.True(_server.Add(new Thing { Number = 4 }));
        Assert.Throws<ArgumentException>(() => _server.Add(new Thing { Number = 4 }));
        Assert.True(_server.Add(new Thing { Number = 5 }));
    }

    [Fact]
    public void WhatIsTooMuch()
    {
        var server = new SnapshotServer<Net, Head, Thing>(Session.Config with { MaxSnapshotEntities = 2, MaxSnapshotBytes = 24 });
        server.Begin(0, 1, 0, 0, default);
        Assert.True(server.Add(new Thing { Number = 1 }));
        Assert.True(server.Add(new Thing { Number = 2 }));
        Assert.False(server.Add(new Thing { Number = 3 }));
        Assert.False(server.End().IsEmpty);

        server.Begin(0, 2, 0, 0, default);
        server.Add(new Thing { Number = 1, X = 0.123f, Y = 0.1f, JumpTime = 1 });
        server.Add(new Thing { Number = 2, X = 0.123f, Y = 0.1f, JumpTime = 1 });
        Assert.True(server.End().IsEmpty);
    }

    [Fact]
    public void BaselinesComeWithTheGamestate()
    {
        _server.SetBaseline(3, new Thing { X = 7, Kind = 2 });
        _server.SetBaseline(62, new Thing { X = 9 });
        var w = new MessageWriter(_copy);
        SnapshotFormat<Net, Head, Thing>.WriteBaselines(ref w, _server.Baselines, _server.HasBaseline);
        _client.Baselines[4].X = 5;         // of the level before
        var r = new MessageReader(w.Data);
        SnapshotFormat<Net, Head, Thing>.ReadBaselines(ref r, _client.Baselines);
        Assert.False(r.Overflowed);
        Assert.Equal(_server.Baselines, _client.Baselines);
        Send(1, new Thing { Number = 3, X = 7, Kind = 2 });
        Assert.Equal(7f, _client.Entities(_client.Newest)[0].X);
    }

    // ------------------------------------------------------------------ drawing

    private Thing? Draw(int time, int number = 1)
    {
        Assert.True(_client.Pair(time, out var from, out var to, out var t));
        var at = 0;
        foreach (ref readonly var thing in _client.Entities(from))
        {
            var moves = _client.Later(to, ref at, thing, out var later);
            if (thing.Number == number) return moves ? thing with { X = thing.X + (later.X - thing.X) * t } : thing;
        }
        return null;
    }

    [Fact]
    public void BetweenTwo()
    {
        Assert.False(_client.Pair(0, out _, out _, out _));
        Send(1, new Thing { Number = 1, X = 10 }, new Thing { Number = 2, X = 100 });
        Send(3, new Thing { Number = 1, X = 20 }, new Thing { Number = 2, X = 200 });
        Send(4, new Thing { Number = 2, X = 300 });
        Assert.Equal(10, Draw(0)!.Value.X);             // before all
        Assert.Equal(10, Draw(16)!.Value.X);
        Assert.Equal(15, Draw(32)!.Value.X);
        Assert.Equal(150, Draw(32, 2)!.Value.X);
        Assert.Equal(20, Draw(56)!.Value.X);            // gone in the next: stands until then
        Assert.Equal(250, Draw(56, 2)!.Value.X);
        Assert.Null(Draw(64));
        Assert.Equal(300, Draw(90, 2)!.Value.X);        // after all
    }

    // Two jumps, and the snapshot between them lost: a bit that turns at each jump is as it was, and the player is
    // drawn all the way across. The time of the last one isn't.
    [Fact]
    public void NoLossHidesAJump()
    {
        var a = new Thing { Number = 1, X = 0, JumpTime = 0 };
        Send(1, a);
        Make(2, a with { X = 40, JumpTime = 32 });
        Send(3, a with { X = 80, JumpTime = 48 });
        Send(4, a with { X = 81, JumpTime = 48 });
        Assert.Equal(0, Draw(32)!.Value.X);
        Assert.Equal(80.5f, Draw(56)!.Value.X);
    }

    // A jump before every snapshot and all but the first and the last lost, for longer than either side keeps them: the
    // client still has the first and draws from it. A time tells at any length, a count of six bits up to 63.
    [Fact]
    public void NoGapHidesAJump()
    {
        for (var gap = 1u; gap <= 200; gap++) Assert.False(GlidesOver(gap, bits: 31), $"time, {gap}");
        for (var gap = 1u; gap <= 64; gap++) Assert.False(GlidesOver(gap, bits: 6), $"count, {gap}");     // 64: the first is written over
        Assert.True(GlidesOver(65, bits: 6, stands: 1));        // 64 jumps in 65: it has come round
        Assert.True(GlidesOver(2, bits: 1));                    // Quake 3's bit
    }

    // stands: how many of the snapshots had no jump before them.
    private bool GlidesOver(uint gap, int bits, uint stands = 0)
    {
        _server.Reset();
        _client.Reset();
        Send(1, new Thing { Number = 1 });
        for (var i = 1u; i <= gap; i++)
        {
            var thing = new Thing { Number = 1, X = 80, JumpTime = (int)(Math.Min(i, gap - stands) & (1u << bits) - 1) };
            if (i < gap) Make(1 + i, thing);
            else Send(1 + i, thing);
        }
        return Draw(24)!.Value.X is not (0 or 80);
    }

    [Fact]
    public void EachSnapshotIsReachedOnce()
    {
        Assert.False(_client.NextReached(1000, out _));
        Send(1);
        Send(2);
        Make(3);
        Send(4);
        Send(5);
        var reached = new List<uint>();
        void Go(int time)
        {
            while (_client.NextReached(time, out var snapshot)) reached.Add(_client.Message(snapshot));
        }
        Go(15);
        Assert.Empty(reached);
        Go(40);
        Assert.Equal([1u, 2u], reached);
        Go(64);
        Assert.Equal([1u, 2u, 4u], reached);
        Go(64);
        Go(1000);
        Assert.Equal([1u, 2u, 4u, 5u], reached);
        for (var i = 6u; i < 100; i++) Send(i);         // the window stood still: only those that are still there
        reached.Clear();
        Go(10_000);
        Assert.Equal(Enumerable.Range(68, 32).Select(i => (uint)i), reached);
        _client.Reset();
        Assert.False(_client.NextReached(10_000, out _));
    }

    // The clock stays just behind the newest and never goes back.
    [Fact]
    public void TheServersTime()
    {
        var clock = new ServerClock();
        var random = new NetRandom(5);
        var last = 0;
        var late = 0;
        for (var ms = 8; ms < 8000; ms += 8)
        {
            var isNew = ms % 16 == 0;
            clock.Advance(ms, 50_000 + ms / 16 * 16 - random.Range(0, 1) * 16, isNew);
            Assert.True(clock.Time >= last);
            last = clock.Time;
            if (ms > 2000 && Math.Abs(clock.Time - (50_000 + ms)) > 40) late++;
        }
        Assert.Equal(0, late);
        clock.Advance(8000, 90_000, isNew: true);       // another level's time
        Assert.Equal(90_000, clock.Time);
    }

    // Whatever times a server sends, the clock goes on with the next good one.
    [Fact]
    public void TheServersTime_AtTheEnds()
    {
        var clock = new ServerClock();
        clock.Advance(100, int.MaxValue, isNew: true);
        clock.Advance(101, 0, isNew: true);             // off by as much as there is
        clock.Advance(102, 1, isNew: true);
        Assert.InRange(clock.Time, 0, 2);

        // Late in a long run, with a client's clock that has come round: a step of half the way stays one.
        foreach (var start in new[] { 0, int.MaxValue - 50, -1_000_000_000 })
        {
            clock = new ServerClock();
            clock.Advance(start, 2_000_000_000, isNew: true);
            var last = clock.Time;
            for (var i = 1; i < 20; i++)
            {
                clock.Advance(unchecked(start + i * 16), 2_000_000_200 + i * 16, isNew: true);
                Assert.InRange(clock.Time, last, 2_000_000_600);
                last = clock.Time;
            }
            Assert.InRange(clock.Time, 2_000_000_400, 2_000_000_600);
        }
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(ServerClock.MaxTime, true)]
    [InlineData(ServerClock.MaxTime + 1, false)]
    [InlineData(int.MaxValue, false)]
    public void ASnapshotOfNoTime_IsRefused(int time, bool taken)
    {
        _server.Begin(0, 1, time, 0, default);
        Assert.Equal(taken, _client.Read(_server.End(), 1));
        Assert.Equal(taken ? 0 : 1, _client.Refused);
    }
}
