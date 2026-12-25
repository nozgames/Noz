//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A call without an answer is told of, and given up when it stands still (Stalled). Its clock is the test's.
//

using System.Text.Json.Nodes;
using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class StalledTests
{
    private static readonly DateTime Start = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private readonly Stalled _stalled = new();
    private readonly List<string> _said = [];

    private Doing Call(string name, bool begun = true)
    {
        var one = new Doing(name, Start) { Begun = begun ? Start : null, Tell = w => _said.Add($"{name} hears {w}"), GiveUp = w => _said.Add($"{name} given up {w}"), Again = () => _said.Add($"{name} again") };
        _stalled.Begin(one);
        return one;
    }

    // Every second from the start on; busy: cores in use. The second it ended at, or null.
    private int? Run(int seconds, double busy)
    {
        for (var s = 0; s <= seconds; s++) if (_stalled.Look(Start.AddSeconds(s), TimeSpan.FromSeconds(s * busy))) return s;
        return null;
    }

    // Done by a call's own thread, as in the program.
    private static void Waiting(Doing one, string what, bool outside = false)
    {
        var own = new Thread(() => { Doing.Its = one; Doing.For(what, outside); });
        own.Start();
        own.Join();
    }

    [Fact]
    public void After_a_minute_and_each_one_after_it_says_what_it_waits_for()
    {
        var look = Call("look zebra");
        Waiting(look, "a thing");
        Assert.Null(Run(59, 1));
        Assert.Empty(_said);
        Assert.Equal("", _stalled.Others(new Doing("rig", Start), Start.AddSeconds(59)));
        Assert.Null(Run(180, 1));
        Assert.Equal(3, _said.Count);
        Assert.Contains("`look zebra` has no answer for 1 min", _said[0]);
        Assert.Contains("it waits for a thing since", _said[0]);
        Assert.Contains("STANDS: `look zebra`", _stalled.Others(new Doing("rig", Start), Start.AddSeconds(130)));
        Assert.Equal("", _stalled.Others(look, Start.AddSeconds(130)));
        _stalled.End(look);
        Assert.Equal("", _stalled.Others(new Doing("rig", Start), Start.AddSeconds(130)));
    }

    [Fact]
    public void What_stands_still_is_given_up_and_the_others_ask_again()
    {
        var other = Call("rig zebra");
        other.Begun = Start.AddMinutes(4);
        Call("edit zebra", begun: false);
        Call("look zebra");
        Assert.Equal((int)Stalled.Still.TotalSeconds, Run(3600, 0.01));
        Assert.Single(_said, s => s.StartsWith("look zebra given up", StringComparison.Ordinal));
        Assert.Contains("rig zebra again", _said);
        Assert.Contains("edit zebra again", _said);
        Assert.Contains(_said, s => s.StartsWith("edit zebra hears", StringComparison.Ordinal) && s.Contains("has not begun"));
    }

    [Fact]
    public void What_works_has_half_an_hour_and_a_program_it_started_its_own_limit()
    {
        var look = Call("look zebra");
        Assert.Equal((int)Stalled.Most.TotalSeconds, Run(3600, 1));
        _stalled.End(look);
        Waiting(Call("import"), "a program", outside: true);
        Assert.Null(Run(3600, 0));
    }

    [Fact]
    public void A_sleep_of_the_PC_is_no_stalled()
    {
        Call("look zebra");
        Assert.False(_stalled.Look(Start.AddSeconds(1), TimeSpan.Zero));
        Assert.False(_stalled.Look(Start.AddHours(5), TimeSpan.FromSeconds(1)));
        Assert.False(_stalled.Look(Start.AddHours(5).AddSeconds(1), TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void Who_asked_hears_it_before_his_answer()
    {
        var heard = new List<string>();
        using var lines = new StringReader($"{Front.Meanwhile}one\n{Front.Meanwhile}two\n{{\"text\":\"x\"}}\n");
        Assert.Equal("{\"text\":\"x\"}", Front.Heard(lines, heard.Add));
        Assert.Equal(["one", "two"], heard);
        Assert.Null(Mcp.Meanwhile(null, TextWriter.Null));
        var output = new StringWriter();
        var tell = Mcp.Meanwhile(JsonValue.Create("t1"), output)!;
        tell("one");
        tell("two");
        var last = JsonNode.Parse(output.ToString().Trim().Split('\n')[^1])!;
        Assert.Equal("notifications/progress", (string?)last["method"]);
        Assert.Equal("t1", (string?)last["params"]!["progressToken"]);
        Assert.Equal(2, (int)last["params"]!["progress"]!);
        Assert.Equal("two", (string?)last["params"]!["message"]);
    }
}
