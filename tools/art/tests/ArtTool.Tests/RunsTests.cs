//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The line that names the one call for several: at the third, once a run, with a call that works; and none where there is no shorter way.
//

using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class RunsTests
{
    private readonly Runs _runs = new();
    private DateTime _at = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private string? Call(string name, params string[] words)
    {
        _at += TimeSpan.FromSeconds(20);
        return _runs.After(name, Args.FromWords(Calls.Find(name), words), _at);
    }

    [Fact]
    public void Versions_of_a_mesh_looked_at_one_by_one_are_one_sheet()
    {
        Assert.Null(Call("look", "zebra", "view=left", "close=bone:Neck"));
        Assert.Null(Call("look", "zebra_b", "view=left", "close=bone:Neck"));
        var said = Call("look", "zebra_c", "close=bone:Neck", "view=left", "out=c.png");
        Assert.Contains("`look zebra,zebra_b,zebra_c close=bone:Neck view=left`", said);
        // However long the run gets, and what is another run has its own.
        Assert.Null(Call("look", "zebra_d", "view=left", "close=bone:Neck"));
        Assert.Null(Call("look", "zebra", "view=front"));
        Assert.Null(Call("look", "lion", "view=front"));
        Assert.Contains("zebra,lion,okapi", Call("look", "okapi", "view=front"));
    }

    [Fact]
    public void One_mesh_from_several_sides_and_frames_is_shots()
    {
        Assert.Null(Call("look", "zebra", "view=front"));
        Assert.Null(Call("look", "zebra", "clip=run", "frame=4", "view=left"));
        var said = Call("look", "zebra", "view=back", "close=near:0.2,1.4,0,0.1");
        Assert.Contains("`look zebra shots=\"front; run:4 left; back close=near:0.2,1.4,0,0.1\"`", said);
        Assert.Null(Call("look", "zebra", "view=right"));
    }

    [Fact]
    public void Edits_of_a_step_each_are_one_edit()
    {
        Assert.Null(Call("edit", "zebra", "do=colour jacket tone=0.5"));
        Assert.Null(Call("edit", "zebra", "do=move lid by=0.01"));
        Assert.Contains("`edit zebra do=\"colour jacket tone=0.5\" do=\"move lid by=0.01\" do=\"flip lid\"`", Call("edit", "zebra", "do=flip lid"));
        Assert.Null(Call("edit", "zebra", "do=flip lid"));
        Assert.Null(Call("edit", "lion", "do=flip lid", "do=flip lid"));
        Assert.Null(Call("edit", "lion", "do=flip lid", "do=flip lid"));
        Assert.Null(Call("edit", "lion", "do=flip lid", "do=flip lid"));
    }

    [Fact]
    public void The_same_view_after_each_value_is_a_try()
    {
        string? said = null;
        foreach (var value in new[] { "4", "7", "15" })
        {
            Assert.Null(said);
            Assert.Null(Call("edit", "zebra", $"do=weights points near:0,1,0,0.1 smooth={value}", "undo=1"));
            said = Call("look", "zebra", "clip=run", "frame=4", "view=left");
        }
        Assert.Contains("`edit zebra do=\"weights points near:0,1,0,0.1 smooth=15\" try=\"smooth=4|7|15\" shots=\"run:4 left\"`", said);
        Assert.Null(Call("edit", "zebra", "do=weights points near:0,1,0,0.1 smooth=20", "undo=1"));
        Assert.Null(Call("look", "zebra", "clip=run", "frame=4", "view=left"));
    }

    [Fact]
    public void Two_or_a_pause_or_a_whole_clip_are_no_run()
    {
        Call("look", "zebra", "view=front");
        Call("look", "lion", "view=front");
        _at += TimeSpan.FromHours(1);
        Assert.Null(Call("look", "okapi", "view=front"));
        Assert.Null(Call("look", "okapi", "clip=run"));
        Assert.Null(Call("look", "okapi", "clip=walk"));
        Assert.Null(Call("look", "okapi", "clip=jump"));
    }

    // What the line names has to be there.
    [Fact]
    public void The_first_line_names_calls_that_are_there()
    {
        foreach (var name in new[] { "look", "edit", "check", "rig", "compare", "guide" }) { Assert.Contains($"`{name}", Runs.First); Calls.Find(name); }
        foreach (var (call, option) in new[] { ("look", "shots"), ("look", "bend"), ("edit", "do"), ("edit", "try"), ("check", "since"), ("rig", "since") }) Assert.Contains(Calls.Find(call).Params, p => p.Name == option);
    }
}
