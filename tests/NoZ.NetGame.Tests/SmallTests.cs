//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Text;
using Xunit;

namespace NoZ.NetGame.Tests;

public class SmallTests
{
    // ------------------------------------------------------------------ NetEvents

    [Fact]
    public void EventsAreCounted()
    {
        const int kept = 4;
        var ev = 0;
        var before = ev;
        ev = NetEvents.Next(ev, 7);
        Assert.Equal(7, ev & NetEvents.EventMask);
        Assert.Equal(1, NetEvents.Since(before, ev, kept));
        Assert.Equal(0, NetEvents.Since(ev, ev, kept));
        ev = NetEvents.Next(ev, 7);                     // the same one again is another
        Assert.Equal(2, NetEvents.Since(before, ev, kept));
        before = ev;
        ev = NetEvents.Next(NetEvents.Over(ev), 8);     // over, and the count goes on
        Assert.Equal(1, NetEvents.Since(before, ev, kept));
        Assert.Equal(kept, NetEvents.Since(NetEvents.NeverSeen, ev, kept));
        Assert.True(ev < 1 << NetEvents.Bits);
        Assert.Equal((8, -5), NetEvents.Unpacked(NetEvents.Packed(ev, -5)));
    }

    // From any count on, four at once are four, and more are as many as there are fields.
    [Fact]
    public void FourEventsAtOnce()
    {
        var before = 0;
        for (var start = 0; start < 10; start++)
        {
            var ev = before;
            for (var n = 1; n <= 7; n++)
            {
                ev = NetEvents.Next(ev, 5);
                Assert.Equal(Math.Min(n, 4), NetEvents.Since(before, ev, kept: 4));
                Assert.True(ev < 1 << NetEvents.Bits);
            }
            before = NetEvents.Next(before, 9);
        }
    }

    // ------------------------------------------------------------------ NetStrings

    [Fact]
    public void StringsGoAsACommandAndInTheGamestate()
    {
        var server = new NetStrings(20, 16);
        var client = new NetStrings(20, 16);
        Assert.True(server.Set(3, "Ada Ü 1"));
        Assert.False(server.Set(3, "Ada Ü 1"));
        Assert.False(server.Set(20, "x"));
        Assert.True(server.Set(4, "longer than there is room"));
        Assert.Equal("longer than ther", server[4].ToString());

        var bytes = new byte[256];
        var length = server.WriteCommand(3, bytes);
        Assert.Equal("cs 3 Ada Ü 1", Encoding.UTF8.GetString(bytes, 0, length));
        Assert.True(client.ReadCommand(bytes.AsSpan(0, length), out var number));
        Assert.Equal(3, number);
        Assert.Equal("Ada Ü 1", client[3].ToString());

        client.Set(9, "of another server");
        var w = new MessageWriter(bytes);
        server.Write(ref w);
        var r = new MessageReader(w.Data);
        Assert.True(client.Read(ref r));
        for (var i = 0; i < 20; i++) Assert.Equal(server[i].ToString(), client[i].ToString());
    }

    [Theory]
    [InlineData("say 3 x")]
    [InlineData("cs x y")]
    [InlineData("cs 3x y")]
    [InlineData("cs -1 y")]
    [InlineData("cs 99999999999 y")]
    [InlineData("cs 20 y")]
    [InlineData("cs 3 more than sixteen of them")]
    public void ACommandThatIsNone(string command)
    {
        var strings = new NetStrings(20, 16);
        Assert.False(strings.ReadCommand(Encoding.UTF8.GetBytes(command), out _));
        Assert.Equal(0, strings.Changes);
    }

    [Fact]
    public void ATextIsTakenAway()
    {
        var strings = new NetStrings(20, 16);
        strings.Set(3, "x");
        Assert.True(strings.ReadCommand("cs 3 "u8, out _));
        Assert.True(strings[3].IsEmpty);
    }

    // ------------------------------------------------------------------ EntitySlots

    [Fact]
    public void ANumberRestsBeforeItIsGivenAgain()
    {
        var slots = new EntitySlots(count: 4, reserved: 2, restMs: 1000);
        Assert.Equal(2, slots.End);
        slots.TakeReserved(1);
        Assert.True(slots.Has(1));
        Assert.Equal(2, slots.Take(0));
        Assert.Equal(3, slots.Take(0));
        Assert.Equal(-1, slots.Take(0));
        Assert.Equal(4, slots.End);
        slots.GiveBack(2, 500);
        Assert.False(slots.Has(2));
        Assert.Equal(-1, slots.Take(1499));
        Assert.Equal(2, slots.Take(1500));
        slots.Reset();
        Assert.False(slots.Has(3));
        Assert.Equal(2, slots.End);
        Assert.Equal(2, slots.Take(0));
    }

    // ------------------------------------------------------------------ no allocation

    [Fact]
    public void ASessionAllocatesNothing()
    {
        var session = new Session(7, 0.1f, 40, 20);
        session.Run(500);
        var before = GC.GetAllocatedBytesForCurrentThread();
        session.Run(3000);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(0, session.Wrong);
    }
}
