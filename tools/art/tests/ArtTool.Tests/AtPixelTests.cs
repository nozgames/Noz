//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What is asked for in numbers and not by a further look: what lies under a pixel of a picture, where joints lie; and what a
//  shot can be asked for in one line.
//

using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class AtPixelTests(TestGame game) : IClassFixture<TestGame>
{
    private string Look(params string[] words)
    {
        var answer = game.Call("look", words);
        Assert.False(answer.Failed, answer.Text);
        return answer.Text;
    }

    // The number of the picture a look made.
    private string Picture(params string[] words)
    {
        var answer = game.Call("look", words);
        Assert.False(answer.Failed, answer.Text);
        return Path.GetFileName(answer.Pictures[^1])[..4];
    }

    [PictureFact]
    public void Under_a_pixel_lies_a_face_and_others_behind_it()
    {
        game.Write("assets/under.mesh", TestGame.Rigged());
        var number = Picture("under", "shots=front; back close=bone:Head; bend=Head:90:left front", "size=300");

        // The first cell's middle is the body's front, half a metre behind it lies its back.
        var none = Look(number, "at=0,0");
        Assert.Contains("no mesh is shown there", none);
        var boxes = System.Text.RegularExpressions.Regex.Matches(none, @"(\d+),(\d+) to (\d+),(\d+)").Select(m => Enumerable.Range(1, 4).Select(i => int.Parse(m.Groups[i].Value)).ToArray()).ToArray();
        Assert.Equal(3, boxes.Length);
        string At(int cell, float x, float y) => FormattableString.Invariant($"{(int)(boxes[cell][0] + (boxes[cell][2] - boxes[cell][0]) * x)},{(int)(boxes[cell][1] + (boxes[cell][3] - boxes[cell][1]) * y)}");
        var said = Look(number, $"at={At(0, 0.5f, 0.6f)}; {At(1, 0.5f, 0.5f)}; {At(0, 0.02f, 0.02f)}").Split('\n');
        Assert.Contains("green", said[0]);
        Assert.Contains("faces front", said[0]);
        Assert.Contains("hangs on Hips 1", said[0]);
        Assert.Contains("behind it: face", said[1]);
        Assert.Contains("60.6 cm", said[1]);              // along the line of sight, 8 degrees down through 60 cm
        Assert.Contains("red", said[2]);
        Assert.Contains("faces back", said[2]);
        Assert.Contains("hangs on Head 1", said[2]);
        Assert.Contains("nothing but the ground", said[^1]);

        // In a pose the place is told as it is at rest: left of him nothing of it lies there.
        var bent = Look(number, "at=" + At(2, 0.8f, 0.25f));
        Assert.True(bent.Contains("Head 1") || bent.Contains("nothing but the ground"), bent);

        // What a mesh was when the picture was made, not what it is now.
        Assert.False(game.Call("edit", "under", "do=move all by=0,1,0", "picture=false").Failed);
        Assert.Equal(said[0], Look(number, "at=" + At(0, 0.5f, 0.6f)).Split('\n')[0]);

        File.Copy(Directory.GetFiles(Path.Combine(game.Studio.Game.Work, "pictures"), number + "_*.png")[0], Path.Combine(game.Root, "other.png"));
        Assert.Contains("make the same call once more", game.Call("look", "other.png", "at=5,5").Text);
        Assert.Contains("is no pixel", game.Call("look", number, "at=here").Text);
    }

    // All that was worked out of a mesh went on with its picture: after an hour the program held gigabytes, and let go of all else after every call.
    [PictureFact]
    public void A_picture_keeps_of_its_mesh_the_faces_alone()
    {
        game.Write("assets/kept.mesh", TestGame.Rigged());
        var model = Seen();
        // A few more calls, for what the last one still has in its hands.
        for (var i = 0; i < 3; i++) Look("kept", "shots=left", "size=100");
        game.Studio.Forget(0);
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true);
        Assert.True(AtPixel.Meshes > 0);
        Assert.False(model.TryGetTarget(out _), "the mesh is held by its picture");

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        WeakReference<Model> Seen()
        {
            Look("kept", "shots=front", "size=100");
            return new(game.Studio.Model("kept", game.Root));
        }
    }

    [PictureFact]
    public void A_shot_may_bend_a_bone_and_leave_out_a_part()
    {
        game.Write("assets/bends.mesh", TestGame.Rigged());
        Assert.DoesNotContain("NOT DRAWN", Look("bends", "shots=front; bend=Head:40:left front close=bone:Head", "size=100"));
        Assert.Contains("in one shot", game.Call("look", "bends", "shots=nod:3 bend=Head:40 front").Text);
        // A plane, a colour: no joint of that name.
        var whole = Picture("bends", "shots=front", "size=200");
        var bare = Picture("bends", "shots=front", "without=gradient:red", "size=200");
        Assert.Contains("red", Look(whole, "at=100,40; 60,40; 40,40; 30,30"));
        Assert.DoesNotContain("red", Look(bare, "at=100,40; 60,40; 40,40; 30,30"));
        Assert.Contains("all of it", game.Call("look", "bends", "without=part:figure").Text);
        Assert.True(game.Call("look", "bends", "without=nosuch").Failed);
    }

    [Fact]
    public void Joints_are_told_in_numbers()
    {
        game.Write("assets/jointed.mesh", TestGame.Rigged());
        Assert.Contains("Hips 0,0,0  Head 0,1,0", game.Call("poses", "jointed").Text);
        var one = game.Call("poses", "jointed", "joints=Head").Text;
        Assert.Contains("Head 0,1,0", one);
        Assert.DoesNotContain("Hips 0,0,0", one);
        Assert.Contains("has no `Arm`", game.Call("poses", "jointed", "joints=Arm").Text);
    }
}
