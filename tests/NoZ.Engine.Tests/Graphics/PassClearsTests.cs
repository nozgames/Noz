//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Several passes to one target in a frame: what each does with what the target holds.
//

using Xunit;

namespace NoZ.Engine.Tests;

public class PassClearsTests
{
    private const nuint A = 7, B = 8;
    private static readonly Color Red = new(1f, 0f, 0f, 1f), Blue = new(0f, 0f, 1f, 1f);

    // What the driver is told: "number:colour" for a clear, "number:-" for going on, "end n" for one cleared at the end.
    private static string Run((nuint, Color, bool)[] passes, params int[] drawn)
    {
        var clears = new PassClears(passes, stackalloc bool[passes.Length]);
        var said = new List<string>();
        foreach (var number in drawn)
            said.Add(clears.Begin(passes[number - 1].Item1, number, out var c) ? $"{number}:{(c == Red ? "red" : c == Blue ? "blue" : "?")}" : $"{number}:-");
        for (var i = 0; i < passes.Length; i++)
            if (clears.IsOwed(i)) said.Add($"end {i + 1}");
        return string.Join(' ', said);
    }

    [Fact]
    public void EachPassToATargetClearsItOnceAndNoneAfterItsDraws()
    {
        Assert.Equal("1:red 2:red 3:blue", Run([(A, Red, false), (B, Red, false), (A, Blue, false)], 1, 2, 3));
        Assert.Equal("1:red 2:blue", Run([(A, Red, false), (A, Blue, false)], 1, 2));
        Assert.Equal("2:blue", Run([(A, Red, false), (A, Blue, false)], 2));
    }

    [Fact]
    public void AResumedPassKeepsWhatIsThereOrOwesTheClear()
    {
        Assert.Equal("1:red 2:blue 3:-", Run([(A, Red, false), (B, Blue, false), (A, default, true)], 1, 2, 3));
        Assert.Equal("2:blue 3:red", Run([(A, Red, false), (B, Blue, false), (A, default, true)], 2, 3));
        Assert.Equal("1:-", Run([(A, default, true)], 1));
        Assert.Equal("", Run([(A, default, true)]));
    }

    [Fact]
    public void APassWithoutADrawIsClearedAtTheEnd() =>
        Assert.Equal("1:red end 2", Run([(A, Red, false), (B, Blue, false)], 1));
}
