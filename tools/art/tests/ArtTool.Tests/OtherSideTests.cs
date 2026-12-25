//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  `both=on`: what is no twin stays as it is, what has none is named.
//

using System.Text;
using NoZ.Art;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace ArtTool.Tests;

public sealed class OtherSideTests(TestGame game) : IClassFixture<TestGame>
{
    // Two sheets of 6 by 4 squares, left and right of the middle: sleeve and sleeve_R, green, a red band over one row on the right.
    private static string Sleeves(int extra = 0)
    {
        var (text, faces) = (new StringBuilder("version 2\npalette paint\nvertices {\n"), new StringBuilder());
        for (var s = 0; s < 2; s++)
            for (var y = 0; y <= 4 + (s == 0 ? extra : 0); y++)
                for (var x = 0; x <= 6; x++) text.Append(FormattableString.Invariant($"    v {(s == 0 ? 1f : -1f) * (0.1f + x * 0.1f):0.##} {y * 0.1f:0.##} 0\n"));
        for (var s = 0; s < 2; s++)
            for (var y = 0; y < 4 + (s == 0 ? extra : 0); y++)
                for (var x = 0; x < 6; x++)
                {
                    var v = (s == 0 ? 0 : 7 * (5 + extra)) + y * 7 + x;
                    var band = s == 1 && y == 2;
                    faces.Append($"    f {(s == 0 ? $"{v} {v + 1} {v + 8} {v + 7}" : $"{v} {v + 7} {v + 8} {v + 1}")} gradient={(band ? "red" : "green")} plane={(band ? "band" : s == 0 ? "sleeve" : "sleeve_R")}\n");
                }
        return $"{text}}}\nfaces part=body {{\n{faces}}}\n";
    }

    [Fact]
    public void A_band_over_the_other_sleeve_is_no_twin()
    {
        game.Write("assets/sleeves.mesh", Sleeves());
        var said = game.Call("edit", "sleeves", "picture=0", "do=plane faces:6-23 to=cuff tone=0.8 both=on").Text;
        Assert.Contains("6 faces on the other side are of another plane or colour and stay: faces:36-41 (band, red)", said);
        var faces = game.Studio.Model("sleeves", game.Root).Source.Faces.ToArray();
        Assert.Equal(30, faces.Count(f => f.Plane == "cuff"));
        Assert.Equal(6, faces.Count(f => f.Plane == "band" && f.Gradient == "red"));
        said = game.Call("edit", "sleeves", "picture=0", "undo=1", "do=colour faces:12-17 gradient=red both=on").Text;
        Assert.Contains("6 faces on the other side", said);
        // What changes the form takes them along.
        said = game.Call("edit", "sleeves", "picture=0", "undo=1", "do=delete faces:12-17 both=on").Text;
        Assert.Contains("12 faces deleted", said);
    }

    // Crossed over itself: bent it is, and no line over it leaves both halves the right way round.
    [Fact]
    public void A_face_folded_too_far_is_not_called_flat()
    {
        game.Write("assets/folded.mesh", "version 2\npalette paint\nvertices {\n    v 0 0 0\n    v 1 1 0\n    v 1 0 0\n    v 0 0.9 0.2\n}\nfaces part=body {\n    f 0 1 2 3 gradient=red\n}\n");
        var said = game.Call("edit", "folded", "picture=0", "do=split all").Text;
        Assert.Contains("faces:0 is folded so far", said);
        Assert.DoesNotContain("none of these is bent", said);
    }

    [Fact]
    public void A_list_is_whole_when_asked_for()
    {
        game.Write("assets/listed.mesh", Sleeves());
        const string Step = "do=plane faces:0,2,4,7,9,11,12,14,16 to=dots";
        Assert.Contains("... 9 in all", game.Call("edit", "listed", "picture=0", Step).Text);
        var said = game.Call("edit", "listed", "picture=0", "full=true", "undo=1", Step).Text;
        Assert.Contains("last is faces:0,2,4,7,9,11-12,14,16\n", said);
        Assert.Contains("... 9 in all", game.Call("edit", "listed", "picture=0", "undo=1", Step).Text);
    }

    [Fact]
    public void A_point_left_between_moved_ones_is_named()
    {
        game.Write("assets/left.mesh", Sleeves());
        // Three of the upper row, and not the one between the first two.
        var said = game.Call("edit", "left", "picture=0", "do=move vertices:28,30 by=0,0.02,0").Text;
        Assert.Contains("1 point left behind on an edge between moved ones: vertices:29 20 mm off it", said);
        said = game.Call("edit", "left", "picture=0", "undo=1", "do=move vertices:28,29,30 by=0,0.02,0").Text;
        Assert.DoesNotContain("left behind", said);
        // On the other side too, where both=on moved them.
        said = game.Call("edit", "left", "picture=0", "undo=1", "do=move vertices:28,30 by=0,0.02,0 both=on").Text;
        Assert.Contains("2 points left behind", said);
    }

    [Fact]
    public void What_has_no_twin_is_named_with_its_place()
    {
        game.Write("assets/longer.mesh", Sleeves(1));
        var said = game.Call("edit", "longer", "picture=0", "do=plane faces:0-11,24-29 to=cuff both=on").Text;
        Assert.Contains("6 faces without a twin on the other side, done on this one alone: faces:24-29, near:0.", said);
    }
}
