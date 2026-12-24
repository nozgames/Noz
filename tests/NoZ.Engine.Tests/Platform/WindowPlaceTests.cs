//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A window opened where it was (WindowPlace, PlatformConfig.Place): as a line of text and back,
//  wholly on its display, and a real window of the Windows platform, hidden, put there.
//

using NoZ.Platform;
using NoZ.Platform.Windows;
using Xunit;

namespace NoZ.Engine.Tests;

public class WindowPlaceTests
{
    [Fact]
    public void APlaceIsALineAndBack()
    {
        var place = new WindowPlace { Monitor = @"\\.\DISPLAY2", X = -12, Y = 40, Width = 1600, Height = 900, Maximized = true };
        Assert.Equal(@"\\.\DISPLAY2 -12 40 1600 900 1", place.Write());
        Assert.True(WindowPlace.TryRead(place.Write(), out var back));
        Assert.Equal(place, back);

        Assert.True(WindowPlace.TryRead("My Display 1 2 3 4 0", out var spaced));
        Assert.Equal("My Display", spaced.Monitor);

        Assert.False(WindowPlace.TryRead(null, out _));
        Assert.False(WindowPlace.TryRead("", out _));
        Assert.False(WindowPlace.TryRead(@"\\.\DISPLAY1 1 2 3", out _));
        Assert.False(WindowPlace.TryRead(@"\\.\DISPLAY1 1 2 0 900 0", out _));
        Assert.False(WindowPlace.TryRead(@"\\.\DISPLAY1 1 2 800 900 7", out _));
        Assert.False(WindowPlace.TryRead(@"\\.\DISPLAY1 a 2 800 900 0", out _));
    }

    [Fact]
    public void AFrameIsPutWhollyOnItsDisplay()
    {
        var work = new RectInt(1920, 0, 2560, 1400);
        // Inside: as it was.
        Assert.Equal(new RectInt(2000, 100, 1600, 900), WindowPlace.FitInside(new RectInt(2000, 100, 1600, 900), work));
        // Reaching out: moved in by as little as it takes.
        Assert.Equal(new RectInt(2880, 0, 1600, 900), WindowPlace.FitInside(new RectInt(3500, -50, 1600, 900), work));
        Assert.Equal(new RectInt(1920, 500, 1600, 900), WindowPlace.FitInside(new RectInt(100, 600, 1600, 900), work));
        // Larger than the display now: as large as it.
        Assert.Equal(work, WindowPlace.FitInside(new RectInt(1800, -20, 4000, 3000), work));
    }

    // A window of the platform that is made hidden and never shown: opened where a place says, it is
    // there when asked; on a display that isn't there, where it would have opened without one; out
    // of its display or larger than it, inside it.
    [Fact, Trait("Only", "PC"), Trait("Why", "a window of the Windows platform")]
    public void TheWindowOpensWhereItWas()
    {
        if (!OperatingSystem.IsWindows()) return;

        var plain = Open(null);
        Assert.False(string.IsNullOrEmpty(plain.Monitor));
        Assert.Equal(1000, plain.Width);
        Assert.Equal(700, plain.Height);
        Assert.False(plain.Maximized);

        var moved = plain with { X = plain.X + 13, Y = plain.Y + 7, Width = 900, Height = 650 };
        Assert.Equal(moved, Open(moved));

        Assert.Equal(plain, Open(moved with { Monitor = @"\\.\NO-SUCH-DISPLAY" }));

        var outside = Open(plain with { X = -100000, Y = -100000 });
        Assert.Equal(plain.Monitor, outside.Monitor);
        Assert.True(outside.X >= 0 && outside.Y >= 0, $"{outside.X},{outside.Y}");
        Assert.Equal((plain.Width, plain.Height), (outside.Width, outside.Height));

        var huge = Open(plain with { Width = 100000, Height = 100000 });
        Assert.InRange(huge.Width, 1, 99999);
        Assert.InRange(huge.Height, 1, 99999);
    }

    private static WindowPlace Open(WindowPlace? place)
    {
        var platform = new WindowsPlatform();
        platform.Init(new PlatformConfig
        {
            Title = "WindowPlaceTests",
            Width = 1000,
            Height = 700,
            MinWidth = 0,
            MinHeight = 0,
            Hidden = true,
            Gamepads = false,
            Place = place,
        });
        try
        {
            return platform.GetWindowPlace() ?? throw new InvalidOperationException("No place for the window");
        }
        finally
        {
            platform.Shutdown();
        }
    }
}
