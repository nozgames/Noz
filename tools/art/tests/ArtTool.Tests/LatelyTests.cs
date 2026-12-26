//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  check changed=true: what the edits since the last whole check broke or mended, in the words of the whole one, and what it left out.
//

using System.Text.RegularExpressions;
using ArtTool.Speed;
using NoZ.Art;
using Xunit;
using Xunit.Abstractions;

namespace ArtTool.Tests;

public sealed class LatelyTests(ITestOutputHelper output) : IDisposable
{
    private readonly TestGame _game = Walker();

    private static TestGame Walker()
    {
        var game = new TestGame();
        foreach (var (path, text) in SpeedBody.Files(parts: 4, clips: 5)) game.Write(path, text);
        game.Git("add", ".");
        game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "a walker");
        return game;
    }

    public void Dispose() => _game.Dispose();

    private Answer Did(params string[] words)
    {
        var answer = _game.Call(words[0], words[1..]);
        output.WriteLine($"== {string.Join(' ', words)}\n{answer.Text}\n");
        Assert.False(answer.Failed, answer.Text);
        return answer;
    }

    private Answer Quick() => Did("check", SpeedBody.Name, "changed=true");
    private void Edit(string step) => Did("edit", SpeedBody.Name, "do=" + step, "picture=false");
    private static string First(Answer answer) => answer.Text.Split('\n')[0];

    [Fact]
    public void Only_what_an_edit_broke_is_told_and_the_first_line_says_what_was_left_out()
    {
        Did("check", SpeedBody.Name);
        var still = Quick();
        Assert.Contains("nothing in it has changed since its whole check at", First(still));
        Assert.Contains("NOTHING WAS LOOKED AT", First(still));
        Assert.Equal(0, still.Code);

        Edit("delete faces:190-195");
        var broken = Quick();
        Assert.Contains("NOT LOOKED AT: 2 of its 5 clips", First(broken));
        Assert.Contains("since its whole check at", First(broken));
        Assert.Contains("6 gone)", First(broken));
        Assert.Contains("newly broken: a hole", broken.Text);
        Assert.Contains("the step for it, was not looked for: check ", broken.Text);
        Assert.Equal(1, broken.Code);
        // In the whole one's words, the same place and faces.
        var whole = Did("check", SpeedBody.Name, "since=HEAD").Text;
        var hole = Regex.Match(broken.Text, @"a hole[^\n]*?(near:[^ ]+)").Groups[1].Value;
        Assert.NotEmpty(hole);
        Assert.Contains(hole, whole);
        // Not mended, not whole: told again.
        Assert.Equal(broken.Text, Quick().Text);

        Did("edit", SpeedBody.Name, "undo=1", "picture=false");
        Assert.Contains("nothing in it has changed", First(Quick()));
    }

    [Fact]
    public void An_edit_says_what_it_broke_and_mended_in_the_words_of_check()
    {
        Did("check", SpeedBody.Name);
        string Said(params string[] more) => Did(["edit", SpeedBody.Name, .. more, "picture=false", "check=true"]).Text;
        var broke = Said("do=delete faces:190-195");
        var hole = broke.Split('\n').First(l => l.StartsWith("newly broken: a hole", StringComparison.Ordinal));
        Assert.Contains(hole, Quick().Text);
        Assert.Contains("mended: a hole", Said("undo=1"));
        Assert.Contains("nothing newly broken near it, at rest and in ", Said("do=move faces:28-55 by=0.002"));
        // Not asked for, it says what is broken at rest and nothing of the rest.
        var quick = Did("edit", SpeedBody.Name, "do=delete faces:190-195", "picture=false").Text;
        Assert.Contains("newly broken: a hole", quick);
        Assert.DoesNotContain("mended:", quick);
        Assert.DoesNotContain("near it, at rest", quick);
    }

    [Fact]
    public void What_was_broken_at_the_whole_check_is_told_as_mended_and_a_new_program_knows_that_check()
    {
        Edit("delete faces:190-195");
        Did("check", SpeedBody.Name);
        Did("edit", SpeedBody.Name, "undo=1", "picture=false");
        Kept.Clear();
        var studio = new Studio(new Game(_game.Root));
        studio.Game.Use();
        var mended = Calls.Run(studio, "check", Args.FromWords(Calls.Find("check"), [SpeedBody.Name, "changed=true"]), _game.Root);
        output.WriteLine(mended.Text);
        Assert.Contains("nothing newly broken", First(mended));
        Assert.Contains("mended: a hole", mended.Text);
        Assert.Equal(0, mended.Code);
    }

    [Fact]
    public void A_joint_whose_weights_an_edit_ruined_is_told()
    {
        Did("check", SpeedBody.Name);
        Edit("weights points near:0.2,1.2,0,0.05 to=RightLeg");
        var said = Quick();
        Assert.Contains("newly past its limits: ", said.Text);
        Assert.Equal(1, said.Code);
    }

    // The seam at the shoulder, clean at rest, as `check` tells it: in no clip, for it has none.
    [Fact]
    public void A_seam_that_goes_in_teeth_with_the_arm_raised_is_told()
    {
        TrialTests.Sleeve(_game, "seam", 0f, 1.37f, "Spine2", "LeftArm");
        Did("check", "seam");
        TrialTests.Sleeve(_game, "seam", 0.35f, 1.37f, "Spine2", "LeftArm");
        var said = Did("check", "seam", "changed=true");
        Assert.Contains("seams with the arms raised", First(said));
        Assert.Contains("newly broken: the border lower/upper goes in teeth with the arm raised: ", said.Text);
        Assert.Equal(1, said.Code);
    }

    [Fact]
    public void Without_a_whole_check_it_goes_by_git_and_a_part_of_one_is_none()
    {
        Edit("move faces:28-55 by=0.03");
        Assert.Contains("since HEAD (no whole check of it is known)", First(Quick()));
        Did("check", SpeedBody.Name, "clip=move01");
        Did("check", SpeedBody.Name, "since=HEAD");
        Assert.Contains("since HEAD (no whole check of it is known)", First(Quick()));
        Did("check", SpeedBody.Name);
        Assert.Contains("nothing in it has changed since its whole check at", First(Quick()));
    }

    [Fact]
    public void A_clip_that_became_another_one_is_told()
    {
        Did("check", SpeedBody.Name);
        var clip = Path.Combine(_game.Root, "assets", SpeedBody.Name, "move01.anim");
        _game.Write($"assets/{SpeedBody.Name}/move01.anim", File.ReadAllText(clip).Replace("bone LeftLeg", "bone LeftFoot"));
        Assert.Contains("also another one since then, and not looked at: ", Quick().Text);
        Assert.Contains("move01.anim", Quick().Text);
    }

    [Fact]
    public void What_it_does_not_take_is_refused()
    {
        string Refused(params string[] words) => _game.Call("check", words) is { Failed: true } answer ? answer.Text : throw new Xunit.Sdk.XunitException("not refused");
        Assert.Contains("`since` is for a check without it", Refused(SpeedBody.Name, "changed=true", "since=HEAD"));
        Assert.Contains("changed=true is for a mesh as it is now", Refused(SpeedBody.Name + ":move01", "changed=true"));
    }

    // The file of one clip away: that is told, and the rest is looked at.
    [Fact]
    public void A_clip_that_cannot_be_read_stops_no_check()
    {
        Did("check", SpeedBody.Name);
        Edit("delete faces:190-195");
        File.Delete(Path.Combine(_game.Root, "assets", SpeedBody.Name, "move01.anim"));
        var said = Quick();
        Assert.Contains("1 clip can't be read: clip `move01`", said.Text);
        Assert.Contains("a hole", said.Text);
    }
}
