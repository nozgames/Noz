//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A weapon in the hand for the calls about a clip, with no mesh file made for it: for one call and kept in
//  art.cfg, seen by `clip`'s poses and by `check`. A sword of 1.2 m, its grip at its origin, on the doll of boxes.
//

using System.Numerics;
using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class HeldTests : IDisposable
{
    private const string Sword = "sword on RightHand at 0 -0.05 0 turn 90 0 0";
    private readonly TestGame _game = new();

    public HeldTests()
    {
        _game.Write("assets/things/sword.mesh", TestGame.Box(1.2f).Replace("-0.5 ", "-0.015 ", StringComparison.Ordinal).Replace(" 0.5 ", " 0.015 ", StringComparison.Ordinal).Replace(" 0.5\n", " 0.015\n", StringComparison.Ordinal).Replace(" -0.5\n", " -0.015\n", StringComparison.Ordinal));
        _game.Write("assets/doll.mesh", MotionTests.Figure("    clip guard \"doll/guard.anim\"\n    clip nod \"doll/nod.anim\"\n"));
        _game.Write("assets/doll/guard.anim", MotionTests.Clip("fps=30 end=30", ("RightArm", "r 0 -20 0 0; r 15 -45 0 0; r 30 -20 0 0")));
        _game.Write("assets/doll/nod.anim", MotionTests.Clip("fps=30 end=30", ("Head", "r 0 0 0 0; r 15 15 0 0; r 30 0 0 0")));
    }

    public void Dispose() => _game.Dispose();

    private Motion Motion(string clip) => NoZ.Art.Motion.Of(_game.Studio, _game.Studio.Model("doll", _game.Root), clip, new Args([], _game.Root));
    private Answer Done(string call, params string[] words) { var answer = _game.Call(call, words); Assert.False(answer.Failed, answer.Text); return answer; }

    [Fact]
    public void For_one_call_and_no_file_knows_of_it()
    {
        var before = File.ReadAllText(Path.Combine(_game.Root, "assets/doll.mesh"));
        var text = Done("clip", "doll:guard", "do=pose at 0.5s | hand_l on sword 0.3 ahead", "held=" + Sword, "picture=false").Text;
        Assert.Contains("he holds sword on RightHand", text);
        Assert.Equal(before, File.ReadAllText(Path.Combine(_game.Root, "assets/doll.mesh")));
        Assert.Empty(_game.Studio.Model("doll", _game.Root).Props);
        // Nor does the clip: it is played without.
        Assert.DoesNotContain("sword", File.ReadAllText(_game.Studio.Drafts.Of(Path.Combine(_game.Root, "assets/doll/guard.anim")).Path));
        Assert.True(_game.Call("clip", "doll:guard", "do=pose at 0.5s | hand_l on sword 0.3 ahead", "picture=false").Failed);
        Assert.Contains("no bone and no socket `Tail`", _game.Call("check", "doll:guard", "held=sword on Tail").Text);
    }

    [Fact]
    public void Art_cfg_says_it_for_good_by_mesh_and_clip()
    {
        _game.Write("art.cfg", $"[held]\ndoll:guard = {Sword}\n");
        Assert.Equal(["sword"], Motion("guard").Model.Props);
        Assert.Empty(Motion("nod").Model.Props);
        // Both in one check, each with its own; and the sword that is swung into the ground is told.
        Assert.DoesNotContain("not known: whether a limb goes through another", Done("check", "doll:guard,nod", "through=true").Text);
        _game.Write("art.cfg", "[held]\ndoll:guard = sword on RightHand at 0 -0.05 0 turn 180 0 0\n");
        Assert.Contains("sword goes", _game.Call("check", "doll:guard", "through=true").Text);
        Assert.DoesNotContain("sword goes", _game.Call("check", "doll:guard", "through=true", "held=none").Text);
    }
}
