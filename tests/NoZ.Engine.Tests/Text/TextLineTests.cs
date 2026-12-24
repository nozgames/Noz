//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Globalization;
using Xunit;

namespace NoZ.Tests;

public class TextLineTests
{
    [Fact]
    public void WhatIsAddedStandsInARow()
    {
        var line = new TextLine(stackalloc char[64]);
        Assert.True(line.Text.IsEmpty);
        line.Add("ping ");
        line.Add(-42);
        line.Add(" ms, ");
        line.Add(5_000_000_000L);
        line.Add(" B, ");
        line.Add(1.5f, "F2", CultureInfo.InvariantCulture);
        Assert.Equal("ping -42 ms, 5000000000 B, 1.50", line.Text.ToString());
    }

    // Text is cut at the buffer's end; a number that doesn't fit is left out whole, never cut to another one.
    [Fact]
    public void WhatDoesNotFitIsDropped()
    {
        var line = new TextLine(stackalloc char[6]);
        line.Add("abc");
        line.Add(12345);
        Assert.Equal("abc", line.Text.ToString());
        line.Add("defghi");
        Assert.Equal("abcdef", line.Text.ToString());
        line.Add("x");
        line.Add(1);
        line.Add(1f);
        Assert.Equal("abcdef", line.Text.ToString());
    }

    [Fact]
    public void ALineAllocatesNothing()
    {
        Write(100);         // first calls may
        var before = GC.GetAllocatedBytesForCurrentThread();
        Write(1000);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, bytes);

        static void Write(int times)
        {
            Span<char> buffer = stackalloc char[64];
            for (var i = 0; i < times; i++)
            {
                var line = new TextLine(buffer);
                line.Add("frame ");
                line.Add(i);
                line.Add(i * 0.37f, "F2");
            }
        }
    }
}
