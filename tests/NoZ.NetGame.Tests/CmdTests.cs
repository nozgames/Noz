//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using Xunit;

namespace NoZ.NetGame.Tests;

public class CmdTests
{
    private static CmdRing<Net, Cmd> Ring(int count, int stepMs, int forward = 5, NetGameConfig? config = null)
    {
        var ring = new CmdRing<Net, Cmd>(config ?? Session.Config);
        for (var i = 1; i <= count; i++) ring.Add(new Cmd { Time = i * stepMs, Yaw = i * 0.7f, Forward = (sbyte)(forward + i % 9) }, i * stepMs);
        return ring;
    }

    // A client that stamps its commands with a time of its own choosing gets no more time than the clock gives.
    [Fact]
    public void ACommandIsHeldToTheClock()
    {
        var config = NetGameConfig.Default;
        Assert.Equal(10_050, config.HoldCmdTime(10_050, 10_000, 9_990));
        Assert.Equal(10_200, config.HoldCmdTime(int.MaxValue, 10_000, 9_990));
        Assert.Equal(8_990, config.HoldCmdTime(int.MinValue, 10_000, 9_990));
        // The host stood still for 300 ms: what was sent meanwhile is newer than its last tick, and good.
        Assert.Equal(10_290, config.HoldCmdTime(10_290, 10_300, 10_000));
        Assert.Equal(10_190, config.HoldCmdTime(10_190, 9_000, 10_000));        // a clock behind its ticks
    }

    [Fact]
    public void OnlyOneCommandAMillisecond()
    {
        var ring = Ring(3, 8);
        Assert.False(ring.Add(new Cmd { Time = 24, Buttons = 1 }, 25));
        Assert.Equal(3, ring.Newest);
        Assert.Equal(0, ring[3].Buttons);
        Assert.True(ring.Add(new Cmd { Time = 25 }, 25));
    }

    [Fact]
    public void WhatTheServerHasNotRun()
    {
        var ring = Ring(10, 8);
        Assert.Equal(1, ring.FirstAfter(0));
        Assert.Equal(6, ring.FirstAfter(40));
        Assert.Equal(6, ring.FirstAfter(41));
        Assert.Equal(11, ring.FirstAfter(80));
        Assert.Equal(1, new CmdRing<Net, Cmd>(Session.Config).FirstAfter(0));

        Assert.True(ring.TryAge(40, 100, out var ms));
        Assert.Equal(60, ms);
        Assert.False(ring.TryAge(41, 100, out _));
        Assert.False(ring.TryAge(0, 100, out _));
    }

    [Fact]
    public void ARingThatIsFullForgetsTheOldest()
    {
        var ring = Ring(100, 8, config: Session.Config with { CmdBackup = 32 });
        Assert.Equal(69, ring.FirstAfter(0));
        Assert.False(ring.TryAge(8 * 60, 1000, out _));
        Assert.Equal(70, ring.FirstUnacked(0, out var capped));
        Assert.True(capped);
        Assert.Equal(81, ring.FirstUnacked(8 * 80, out capped));
        Assert.False(capped);
        Assert.Equal(100, ring.FirstUnacked(8 * 100, out _));       // the newest goes out always
    }

    [Fact]
    public void WhatIsTooOldIsNotSentAgain()
    {
        var ring = Ring(200, 8);
        var first = ring.FirstUnacked(0, out var capped);
        Assert.True(capped);
        Assert.InRange(ring[200].Time - ring[first].Time, 480, 500);
    }

    // More than one message holds: all of them come, once each, and what the first messages carry fits.
    [Theory]
    [InlineData(1, 1)]
    [InlineData(100, 1)]
    [InlineData(300, 2)]
    [InlineData(900, 3)]
    public void ManyCommandsAreSeveralMessages(int count, int atLeast)
    {
        var ring = Ring(count, 1);
        ring.BeginMessages(1);
        var last = 0;
        var messages = 0;
        for (ReadOnlySpan<byte> m; (m = ring.NextMessage(4, out var carried)).Length > 0; messages++)
        {
            Assert.True(m.Length <= Session.Config.MaxCmdBytes);
            var r = new CmdReader<Net, Cmd>(m, Session.Config);
            Assert.True(r.Valid);
            Assert.Equal(4u, r.Acked);
            Assert.Equal(carried, r.Count);
            Assert.Equal(last, r.BaseTime);
            while (r.Next(out var cmd)) Assert.Equal(ring[++last], cmd);
        }
        Assert.Equal(count, last);
        Assert.True(messages >= atLeast, $"{messages}");
    }

    [Fact]
    public void ADamagedMessageEnds()
    {
        var ring = Ring(20, 8);
        ring.BeginMessages(1);
        var message = ring.NextMessage(0).ToArray();
        for (var length = 0; length < message.Length; length++)
        {
            var r = new CmdReader<Net, Cmd>(message.AsSpan(0, length), Session.Config);
            var n = 0;
            while (r.Next(out var cmd)) Assert.Equal(ring[++n], cmd);
            Assert.True(n < 20);
        }
        message[5] = 255;       // more than there may be
        Assert.False(new CmdReader<Net, Cmd>(message, Session.Config).Valid);
        message[5] = 20;
        message[0] = 9;
        Assert.False(new CmdReader<Net, Cmd>(message, Session.Config).Valid);
    }

    [Fact]
    public void SizesThatCannotWork()
    {
        Assert.Throws<ArgumentException>(() => new CmdRing<Net, Cmd>(Session.Config with { CmdBackup = 100 }));
        Assert.Throws<ArgumentException>(() => new CmdRing<Net, Cmd>(Session.Config with { MaxCmdBytes = 20 }));
        Assert.Throws<ArgumentException>(() => new CmdRing<Net, Cmd>(Session.Config with { MaxCmdsPerMessage = 256 }));
        Assert.Throws<ArgumentException>(() => new SnapshotServer<Net, Head, Thing>(Session.Config with { Backup = 33 }));
        Assert.Throws<ArgumentException>(() => new SnapshotClient<Net, Head, Thing>(Session.Config with { Backup = 33 }));
    }
}
