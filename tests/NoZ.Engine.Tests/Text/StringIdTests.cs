//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The table of names (StringId): it grows, also while others read it, and says so once.
//

using Xunit;

namespace NoZ.Tests;

[Collection("Alone")]
public sealed class StringIdTests
{
    [Fact]
    public void ManyNamesAreEachFoundAgainByValueAndByText()
    {
        const int Count = 5000, Threads = 4;
        var before = Log.Listener;
        var said = 0;
        var names = Enumerable.Range(0, Count).Select(i => $"string id test {i}").ToArray();
        var ids = new StringId[Threads][];
        try
        {
            Log.Listener = (_, text) => { if (text.Contains("StringId")) Interlocked.Increment(ref said); };
            // All ask for all of them at once, each from another place, and read what is there while it grows.
            var threads = Enumerable.Range(0, Threads).Select(t => new Thread(() =>
            {
                var mine = new StringId[Count];
                for (var i = 0; i < Count; i++)
                {
                    var n = (i + t * 700) % Count;
                    mine[n] = StringId.Get(names[n]);
                    var earlier = (n - i / 2 + Count) % Count;
                    if (mine[n].ToString() != names[n] || (!mine[earlier].IsNone && mine[earlier].ToString() != names[earlier])) return;
                }
                ids[t] = mine;
            })).ToArray();
            foreach (var thread in threads) thread.Start();
            foreach (var thread in threads) thread.Join();
        }
        finally
        {
            Log.Listener = before;
        }

        Assert.All(ids, Assert.NotNull);
        Assert.Equal(1, said);
        Assert.Equal(Count, ids[0].Select(id => id.Value).Distinct().Count());
        foreach (var each in ids) Assert.Equal(ids[0], each);
        for (var i = 0; i < Count; i++)
        {
            Assert.Equal(names[i], ids[0][i].ToString());
            Assert.True(ids[0][i].AsReadOnlySpan().SequenceEqual(names[i]));
            Assert.Equal(ids[0][i], StringId.Get(new string(names[i].AsSpan())));
        }

        // One that is known costs no memory.
        var bytes = GC.GetAllocatedBytesForCurrentThread();
        foreach (var name in names) StringId.Get(name);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - bytes);
        Assert.True(StringId.Get("").IsNone && StringId.None.ToString() == "");
    }
}
