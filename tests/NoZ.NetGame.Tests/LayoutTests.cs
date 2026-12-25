//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The bytes of the messages. Games that are out, and their recordings, are read by them: a change here is a new
//  protocol for every game, and these tests are what says so.
//

using Xunit;

namespace NoZ.NetGame.Tests;

public class LayoutTests
{
    private static readonly byte[] s_expected = new byte[4096];

    private static void Float(ref MessageWriter w, float value)
    {
        w.WriteBits(1, 1);              // changed
        w.WriteBits(1, 1);              // not 0
        w.WriteCompressedFloat(value);
    }

    [Fact]
    public void Commands()
    {
        var ring = new CmdRing<Net, Cmd>(Session.Config);
        ring.Add(new Cmd { Time = 1000, Forward = 5 }, 0);
        ring.Add(new Cmd { Time = 1008, Forward = 5 }, 8);
        ring.Add(new Cmd { Time = 1300, Forward = 5, Buttons = 3 }, 300);

        var w = new MessageWriter(s_expected);
        w.WriteByte(1);                 // type
        w.WriteUInt(77);                // the newest snapshot
        w.WriteByte(2);                 // how many
        w.WriteInt(1000);               // the time before the first
        // 1008: a small step, and everything from an empty command.
        w.WriteBits(1, 1);
        w.WriteBits(8, 8);
        w.WriteBits(1, 1);              // something changed
        w.WriteBits(2, Net.CmdFields.CountBits);        // up to the second field
        w.WriteBits(0, 1);
        w.WriteBits(1, 1);
        w.WriteBits(1, 1);              // not 0
        w.WriteBits(5, 8);
        // 1300: more than 8 bits of step, a delta from 1008.
        w.WriteBits(0, 1);
        w.WriteInt(1300);
        w.WriteBits(1, 1);
        w.WriteBits(3, Net.CmdFields.CountBits);
        w.WriteBits(0, 2);
        w.WriteBits(1, 1);
        w.WriteBits(1, 1);
        w.WriteBits(3, 8);

        ring.BeginMessages(2);
        Assert.Equal(Convert.ToHexString(w.Data), Convert.ToHexString(ring.NextMessage(77)));
        Assert.True(ring.NextMessage(77).IsEmpty);
    }

    [Fact]
    public void Snapshots()
    {
        var server = new SnapshotServer<Net, Head, Thing>(Session.Config);
        server.SetBaseline(3, new Thing { Kind = 2 });
        server.Begin(1, 10, 5000, 0, new Head { Health = 9 });
        server.Add(new Thing { Number = 3, Kind = 2 });
        server.Add(new Thing { Number = 7, X = 1.5f });
        var w = new MessageWriter(s_expected);
        w.WriteByte(1);
        w.WriteInt(5000);
        w.WriteUInt(0);                 // a delta from nothing
        w.WriteBits(1, 1);              // the head
        w.WriteBits(2, 2);
        w.WriteBits(0, 1);
        w.WriteBits(1, 1);
        w.WriteBits(1, 1);
        w.WriteBits(9, 16);
        w.WriteBits(3, 6);              // as its baseline, but there
        w.WriteBits(0, 1);
        w.WriteBits(1, 1);
        w.WriteBits(0, Net.EntityFields.CountBits);
        w.WriteBits(7, 6);
        w.WriteBits(0, 1);
        w.WriteBits(1, 1);
        w.WriteBits(1, Net.EntityFields.CountBits);
        Float(ref w, 1.5f);
        w.WriteBits(63, 6);             // the end
        Assert.Equal(Convert.ToHexString(w.Data), Convert.ToHexString(server.End()));

        // The next: 3 is as it was and isn't in it, 7 is gone, 8 is new.
        server.Acknowledge(1, 10, 30);
        server.Begin(1, 11, 5016, 16, new Head { Health = 9 });
        server.Add(new Thing { Number = 3, Kind = 2 });
        server.Add(new Thing { Number = 8, X = 1.5f });
        w = new MessageWriter(s_expected);
        w.WriteByte(1);
        w.WriteInt(5016);
        w.WriteUInt(10);
        w.WriteBits(0, 1);
        w.WriteBits(7, 6);
        w.WriteBits(1, 1);              // gone
        w.WriteBits(8, 6);
        w.WriteBits(0, 1);
        w.WriteBits(1, 1);
        w.WriteBits(1, Net.EntityFields.CountBits);
        Float(ref w, 1.5f);
        w.WriteBits(63, 6);
        Assert.Equal(Convert.ToHexString(w.Data), Convert.ToHexString(server.End()));
    }

    // Everything a session sends, over lines that lose and mix up packets: nothing arrives wrong, and the bytes are
    // those of the day this was written.
    [Theory]
    [InlineData(1, 0f, 0, 0, 15627714547535332390UL)]
    [InlineData(2, 0.05f, 40, 30, 12447756753940197383UL)]
    [InlineData(3, 0.3f, 100, 60, 1622810790882714638UL)]
    public void ASession(uint seed, float loss, int delay, int jitter, ulong hash)
    {
        var session = new Session(seed, loss, delay, jitter);
        session.Run(5000);
        Assert.Equal(0, session.Wrong);
        Assert.True(session.Client.Taken > session.Snapshots * (loss > 0.1f ? 0.3f : 0.6f), $"{session.Client.Taken} of {session.Snapshots}");
        Assert.True(session.Ran > session.Cmds.Newest - 100, $"{session.Ran} of {session.Cmds.Newest}");
        Assert.Equal(hash, session.Hash);
    }
}
