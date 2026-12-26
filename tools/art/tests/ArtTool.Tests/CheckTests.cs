//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  check: faults made on purpose are found and named by their place, a sound mesh has none.
//

using System.Numerics;
using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class CheckTests(TestGame game) : IClassFixture<TestGame>
{
    private string Text(params string[] words)
    {
        var answer = game.Call("check", words);
        Assert.False(answer.Failed, answer.Text);
        return answer.Text;
    }

    // A box without one of its sides.
    private static string Open() => string.Join('\n', TestGame.Box().Split('\n').Where(l => !l.Contains("4 5 1 0") && !l.Contains("1 5 6 2")));

    [Fact]
    public void A_gap_of_a_few_pixels_is_to_be_looked_at_and_not_broken()
    {
        static Finding Of(float pixels, string what = Faults.Hole) => new() { What = what, Fault = true, Share = pixels / 1080f * (pixels / 1080f) };
        Assert.True(Faults.IsGap(Of(8f)));
        Assert.True(Faults.IsGap(Of(8f, Faults.Through)));
        Assert.False(Faults.IsGap(Of(13f)));
        // Never measured on a screen, or no opening at all.
        Assert.False(Faults.IsGap(Of(0f)));
        Assert.False(Faults.IsGap(Of(8f, Faults.BentFace)));
    }

    [Fact]
    public void A_sound_mesh_has_no_fault() => Assert.StartsWith("box: nothing broken", Text("box"));

    [Fact]
    public void A_side_that_is_missing_and_one_wound_backwards_are_told_with_their_place()
    {
        game.Write("assets/open.mesh", Open());
        var open = Text("open");
        Assert.Contains("a hole", open);
        Assert.Contains("(body, ", open);
        game.Write("assets/turned.mesh", TestGame.Box(turned: 0));
        var turned = Text("turned");
        Assert.Contains("wound against each other", turned);
        Assert.Contains("near:0,1,0.5", turned);
        // The place is in the words the other calls take.
        Assert.True(new Choice(game.Studio.Model("turned", game.Root).Source, "near:0,1,0.5,0.05").Faces[0]);
    }

    [Fact]
    public void What_stands_at_the_same_place_covers_a_hole()
    {
        game.Write("assets/open.mesh", Open());
        Assert.StartsWith("open: broken", Text("open"));
        Assert.StartsWith("open: nothing broken", Text("open", "with=box"));
    }

    // At the front, between and at the end of those that are used: each of these keeps its own weights, name and sharp edge.
    [Fact]
    public void Loose_vertices_are_counted_and_taken_away()
    {
        game.Write("assets/crumbs.mesh", "version 2\npalette paint\nbones {\n    bone Low { head 0 0 0; length 0.5 }\n    bone High parent=Low { head 0 0.5 0; length 0.5 }\n}\nvertices {\n"
            + "    v 9 9 9 { w High 1 }\n    v 0 0 0 { w Low 1 }\n    v 1 0 0 { w Low 0.75; w High 0.25 }\n    v 8 8 8\n    v 1 1 0 { w High 1 }\n    v 0 1 0 { w Low 0.5; w High 0.5 }\n    v 7 7 7 { w Low 1 }\n}\n"
            + "faces part=body {\n    f 1 2 4 5 gradient=red tone=0.3 plane=front\n}\nedges {\n    sharp 2 4\n}\n");
        Assert.Contains("3 vertices in no face: edit crumbs do=\"delete loose\"", Text("crumbs"));
        Assert.Contains("3 vertices in no face deleted", game.Call("edit", "crumbs", "picture=0", "do=delete loose").Text);
        var mesh = game.Studio.Model("crumbs", game.Root).Source;
        Assert.Equal([new(0f, 0f, 0f), new(1f, 0f, 0f), new(1f, 1f, 0f), new(0f, 1f, 0f)], mesh.Vertices);
        Assert.Equal(["Low 1", "High 0.25, Low 0.75", "High 1", "High 0.5, Low 0.5"], mesh.Vertices.Select((_, v) => string.Join(", ", mesh.WeightsOf(v)!.OrderBy(w => w.Bone, StringComparer.Ordinal).Select(w => FormattableString.Invariant($"{w.Bone} {w.Weight:0.##}")))));
        var edge = Assert.Single(mesh.SharpEdges);
        Assert.Equal((1, 2), (Math.Min(edge.A, edge.B), Math.Max(edge.A, edge.B)));
        Assert.Equal(("front", "red"), (mesh.Faces.Single().Plane, mesh.Faces.Single().Gradient));
        Assert.DoesNotContain("in no face", Text("crumbs"));
        Assert.Contains("none is loose", game.Call("edit", "crumbs", "picture=0", "do=delete loose").Text);
        Assert.Contains("`delete loose`", game.Call("guide", "loose vertices").Text);
    }

    // Put together from props, with no face of its own: the whole is looked at, a prop's fault told as the prop's.
    [Fact]
    public void A_mesh_of_props_alone_is_looked_at_as_the_whole()
    {
        game.Write("assets/cart/bed.mesh", TestGame.Box());
        game.Write("assets/cart/wheel.mesh", Open());
        game.Write("assets/cart/cart.mesh", TestGame.Cart());
        var text = Text("cart");
        Assert.StartsWith("cart: broken", text);
        Assert.Contains("prop near, wheel.mesh", text);
        Assert.Contains("prop far, wheel.mesh", text);
        Assert.DoesNotContain("prop bed", text);
        // Where it is held, and turned as it is held: the far one's open side is on the other side.
        var model = game.Studio.Model("cart", game.Root);
        var found = Faults.Find(model, [], []).Where(f => f.Fault).ToArray();
        Assert.All(found, f => Assert.InRange(MathF.Abs(f.At.X), 1.4f, 2.6f));
        Assert.InRange(new Choice(model.Whole, "far").Count, 1, 6);
        Assert.Contains("5.00 wide", Look.Describe(model, "cart", true));
        Assert.Contains("14 faces", Look.Describe(model, "cart", true));
    }

    // What was found is kept for as long as the mesh is the same, and nobody's change to his answer is another's.
    [Fact]
    public void Asked_again_a_mesh_has_the_same_faults()
    {
        game.Write("assets/open.mesh", Open());
        var text = Text("open");
        Assert.Equal(text, Text("open"));
        var model = game.Studio.Model("open", game.Root);
        foreach (var f in Faults.Find(model, [], [])) (f.Fault, f.Note) = (false, "changed");
        Assert.Contains(Faults.Find(model, [], []), f => f.Fault && f.Note != "changed");
        Assert.Equal(text, Text("open"));
        game.Write("assets/open.mesh", TestGame.Box());
        Assert.Contains("nothing broken", Text("open"));
    }

    // Worked out side by side, told in their order; one that can't be looked at in its place.
    [Fact]
    public void Many_meshes_are_told_in_their_order()
    {
        var names = Enumerable.Range(0, 15).Select(i => $"m{i:00}").ToArray();
        foreach (var name in names) game.Write($"assets/{name}.mesh", name == "m03" ? "version 1\npalette paint\nbones {\n    bone root { head 0 0 0; length 1 }\n}\n" : Open());
        var lines = Text(names).Split('\n').Where(l => l.StartsWith('m')).Select(l => l[..3]).ToArray();
        Assert.Equal(names, lines);
        Assert.Contains("m03: NOT LOOKED AT", Text(names));
    }

    [Fact]
    public void What_has_no_face_is_an_error_and_never_sound()
    {
        game.Write("assets/bare.mesh", "version 1\npalette paint\nbones {\n    bone root { head 0 0 0; length 1 }\n}\n");
        var bare = game.Call("check", "bare");
        Assert.True(bare.Failed);
        Assert.Contains("nothing was looked at", bare.Text);
        var both = Text("bare", "box");
        Assert.Contains("bare: NOT LOOKED AT", both);
        Assert.Contains("nothing broken: box", both);
        Assert.DoesNotContain("bare", both[both.IndexOf("nothing broken", StringComparison.Ordinal)..]);
    }

    // A prop changed since: the whole of then has the prop of then.
    [Fact]
    public void Since_sees_the_props_as_they_were()
    {
        game.Write("assets/wagon/bed.mesh", TestGame.Box());
        game.Write("assets/wagon/wheel.mesh", TestGame.Box());
        game.Write("assets/wagon/wagon.mesh", TestGame.Cart());
        game.Git("add", "assets/wagon");
        game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "wagon");
        Assert.Contains("no difference", game.Call("compare", "wagon").Text);
        game.Write("assets/wagon/wheel.mesh", Open());
        var text = Text("wagon", "since=HEAD");
        Assert.StartsWith("wagon: broken", text);
        Assert.Contains("prop near, wheel.mesh", text);
        Assert.Contains("props near, far: faces 6 -> 4", game.Call("compare", "wagon", "words=1").Text);
        game.Write("assets/wagon/wagon.mesh", TestGame.Cart().Replace("position 2 0 0", "position 2 0.5 0"));
        Assert.Contains("prop near: held elsewhere: 2,0,2 -> 2,0.5,2", game.Call("compare", "wagon", "words=1").Text);
    }

    // Both as git has them, today's another one still; and one that lay elsewhere then, or nowhere.
    [Fact]
    public void Two_revisions_are_compared_with_each_other()
    {
        void Commit() { game.Git("add", "-A", "assets"); game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "a step"); }
        string Compared(string mesh, string with) => game.Call("compare", mesh, "with=" + with, "words=1").Text;
        game.Write("assets/mill/bed.mesh", TestGame.Box());
        game.Write("assets/mill/wheel.mesh", TestGame.Box());
        game.Write("assets/mill/mill.mesh", TestGame.Cart());
        Commit();
        game.Write("assets/mill/wheel.mesh", Open());
        Commit();
        game.Write("assets/mill/mill.mesh", TestGame.Cart().Replace("position 2 0 0", "position 2 0.5 0"));
        var parts = Compared("mill@HEAD", "HEAD~1");
        Assert.StartsWith("mill@HEAD against HEAD~1 (last changed in ", parts);
        Assert.Contains("props near, far: faces 6 -> 4", parts);
        Assert.DoesNotContain("held elsewhere", parts);
        Assert.Contains("faces 4 -> 6", Compared("mill@HEAD~1", "HEAD"));
        Assert.StartsWith("mill@HEAD: no difference to HEAD", Compared("mill@HEAD", "HEAD"));
        Assert.Contains("held elsewhere: 2,0,2 -> 2,0.5,2", Compared("mill", "HEAD"));
        Assert.Contains("held elsewhere: 2,0.5,2 -> 2,0,2", Compared("mill@HEAD", "file"));

        Commit();
        Directory.Move(Path.Combine(game.Root, "assets", "mill"), Path.Combine(game.Root, "assets", "yard"));
        // Not committed yet, then committed.
        for (var i = 0; i < 2; i++)
        {
            var moved = game.Call("compare", "mill@HEAD~1", $"with=HEAD~{i + 1}");
            Assert.True(moved.Failed);
            Assert.Contains("git has no mill.mesh at `HEAD~1`: it was assets/mill/mill.mesh then", moved.Text);
            if (i == 0) Commit();
        }
        Assert.Contains("at `HEAD~1`: it was assets/mill/mill.mesh then", Compared("mill@HEAD", "HEAD~1"));
        game.Write("assets/late.mesh", TestGame.Box());
        Commit();
        Assert.Contains("git has no late.mesh at `HEAD~1`: it did not exist then", Compared("late@HEAD", "HEAD~1"));
        Assert.Contains("git has no late.mesh at `HEAD~1`: it did not exist then", Compared("late@HEAD~1", "HEAD"));
        Assert.Contains("`nothing` is no revision here", Compared("late@HEAD", "nothing"));
    }

    // ---- states ----

    // A post with a plate before its open front: the plate gone, one sees into it.
    private void Plated(string name)
    {
        var open = string.Join('\n', TestGame.Box().Split('\n').Where(l => !l.Contains("f 0 1 2 3")));
        game.Write($"assets/{name}/post.mesh", open);
        game.Write($"assets/{name}/plate.mesh", TestGame.Box());
        game.Write($"assets/{name}/{name}.mesh", "version 1\npalette paint\nbones {\n    bone root { head 0 0 0; length 1 }\n    bone cover parent=root { head 0 0 0.9; length 1 }\n}\nprops {\n    prop post \"post.mesh\" bone=root\n    prop plate \"plate.mesh\" bone=cover\n}\n");
    }

    [Fact]
    public void A_joint_that_is_gone_shows_the_hole_behind_it()
    {
        Plated("guard");
        Assert.StartsWith("guard: nothing broken", Text("guard"));
        var gone = Text("guard", "without=cover");
        Assert.StartsWith("guard: broken", gone);
        Assert.Contains("prop post, post.mesh, joint root", gone);
        // Another's plate in its stead closes it again.
        game.Write("assets/guard/worn.mesh", File.ReadAllText(Path.Combine(game.Root, "assets/guard/guard.mesh")));
        Assert.StartsWith("guard: nothing broken", Text("guard", "without=cover", "with=worn:cover"));
        // A name that fits nothing is told with those there are.
        var wrong = game.Call("check", "guard", "without=lid");
        Assert.True(wrong.Failed);
        Assert.Contains("cover", wrong.Text);
        Assert.True(game.Call("check", "guard", "with=worn:lid").Failed);
        // With all of it gone nothing was looked at.
        Assert.Contains("nothing was looked at", game.Call("check", "guard", "without=root").Text);
    }

    [Fact]
    public void One_state_on_another_keeps_what_stood_there()
    {
        Plated("gate");
        var (gate, box) = (game.Studio.Model("gate", game.Root), game.Studio.Model("box", game.Root));
        var both = gate.In([], [(box, null)]).In(["cover"], [(box, null)]);
        Assert.Equal(2, both.Whole.Others.Length);
        var drawn = both.Pose().SelectMany(s => s.Faces!).Distinct().Order().ToArray();
        Assert.Equal([.. Enumerable.Range(0, both.Whole.Mesh.FaceCount).Where(f => !both.Whole.IsHidden(f))], drawn);
    }

    // ---- the game's camera ----

    [Fact]
    public void What_the_games_camera_never_sees_is_no_fault()
    {
        // Open to the side: seen from there, not from straight above.
        game.Write("assets/open.mesh", Open());
        Assert.StartsWith("open: broken", Text("open", "camera=any"));
        var above = Text("open", "camera=pitch 90 distance 10 fov 60", "all=1");
        Assert.StartsWith("open: nothing broken", above);
        Assert.Contains("the game's camera never sees it", above);
        Assert.Contains(" px", Text("open", "camera=pitch 10 distance 10 fov 60"));
        // From so far that it is a point.
        Assert.StartsWith("open: nothing broken", Text("open", "camera=pitch 10 distance 5000 fov 60"));
        Assert.True(game.Call("check", "open", "camera=nobody").Failed);
        Assert.True(game.Call("check", "open", "camera=yaw 10 distance 5").Failed);
    }

    [Fact]
    public void The_cameras_are_the_games()
    {
        using var other = new TempGame("[camera]\nmatch = pitch 64 distance 40 fov 34\nfollow = pitch 5..25 distance 7 fov 50\n");
        var call = Calls.Find("check");
        Assert.Equal(["match", "follow"], Cameras.Of(other.Game, new Args(Args.FromWords(call, ["a"]), "")).Select(c => c.Name));
        Assert.Equal(25f, Assert.Single(Cameras.Of(other.Game, new Args(Args.FromWords(call, ["a", "camera=follow"]), ""))).PitchTo);
        Assert.Empty(Cameras.Of(other.Game, new Args(Args.FromWords(call, ["a", "camera=any"]), "")));
    }

    private sealed class TempGame : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("art_cfg_").FullName;
        public readonly Game Game;

        public TempGame(string cfg)
        {
            File.WriteAllText(Path.Combine(_root, "editor.cfg"), "[editor]\noutput_path = ./artifacts/assets\nsave_path = ./assets\n\n[source]\nassets\n");
            File.WriteAllText(Path.Combine(_root, "art.cfg"), cfg);
            Directory.CreateDirectory(Path.Combine(_root, "assets"));
            Game = new Game(_root);
        }

        public void Dispose() => Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void The_front_is_where_the_game_says_it_is()
    {
        var hole = string.Join('\n', TestGame.Box().Split('\n').Where(l => !l.Contains("f 0 1 2 3")));
        game.Write("assets/forward.mesh", hole);
        Assert.Contains("seen from the front", Text("forward"));
        var cfg = game.Write("art.cfg", "[look]\nfront = -z\n");
        try
        {
            Assert.Contains("seen from the back", Text("forward"));
            game.Write("assets/backward.mesh", hole);
            Assert.Contains("seen from the back", Text("backward"));
            Assert.StartsWith("backward: broken", Text("backward", "camera=pitch 5 yaw 170..190 distance 5"));
            Assert.StartsWith("backward: nothing broken", Text("backward", "camera=pitch 5 yaw -10..10 distance 5"));
            var model = game.Studio.Model("backward", game.Root);
            Assert.Equal([true, false, false, false, false], new Choice(model.Whole, "facing:front").Faces);
        }
        finally { File.Delete(cfg); }
        Assert.Contains("seen from the front", Text("forward"));
    }

    // ---- props beside the mesh ----

    [Fact]
    public void A_prop_beside_a_mesh_outside_the_assets_is_found_and_a_missing_one_is_told()
    {
        game.Write("drafts/bed.mesh", TestGame.Box());
        game.Write("drafts/wheel.mesh", Open());
        var cart = game.Write("drafts/cart.mesh", TestGame.Cart());
        Assert.Contains("prop near, wheel.mesh", Text(cart));
        game.Write("drafts/cart.mesh", TestGame.Cart().Replace("wheel.mesh", "spoked_wheel.mesh", StringComparison.Ordinal));
        File.SetLastWriteTimeUtc(cart, DateTime.UtcNow.AddSeconds(2));
        var missing = game.Call("check", cart);
        Assert.True(missing.Failed);
        Assert.Contains("near", missing.Text);
        Assert.Contains("wheel.mesh", missing.Text);
    }

    // ---- in its clips ----

    // A box and close inside it a lining, turned inward, on a bone of its own that a clip moves out for a moment.
    private void Lined(string name, float tone)
    {
        var text = new System.Text.StringBuilder($"version 1\npalette paint\nbones {{\n    bone Hips {{ head 0 0 0; length 1 }}\n    bone Head parent=Hips {{ head 0 1 0; length 1 }}\n}}\nclips {{\n    clip lean \"{name}/lean.anim\"\n    clip rest \"{name}/rest.anim\"\n}}\nvertices {{\n");
        foreach (var (bone, half) in new[] { ("Hips", 0.3f), ("Head", 0.28f) })
            foreach (var z in new[] { half, -half })
                foreach (var (x, y) in new[] { (-half, 0.5f - half), (half, 0.5f - half), (half, 0.5f + half), (-half, 0.5f + half) })
                    text.Append(FormattableString.Invariant($"    v {x} {y} {z} {{ w {bone} 1 }}\n"));
        text.Append("}\nfaces part=figure {\n");
        for (var box = 0; box < 2; box++)
            foreach (var side in TestGame.Sides) text.Append(FormattableString.Invariant($"    f {string.Join(' ', (box == 0 ? side : side.Reverse()).Select(v => v + box * 8))} gradient=green tone={(box == 0 ? 0.7f : tone)}\n"));
        game.Write($"assets/{name}.mesh", text.Append("}\n").ToString());
        game.Write($"assets/{name}/rest.anim", MotionTests.Clip("fps=30 end=60", ("Hips", "t 0 0 0 0")));
        game.Write($"assets/{name}/lean.anim", MotionTests.Clip("fps=30 end=90", ("Head", "t 0 0 0 0; t 72 0 0 0; t 78 0.1 0 0; t 84 0 0 0; t 90 0 0 0")));
    }

    [Fact]
    public void A_lining_that_comes_through_for_a_moment_is_found_without_its_clip_named()
    {
        Lined("lined", 0.2f);
        Assert.StartsWith("lined: no fault in what was looked at", Text("lined", "poses=0"));
        Assert.Contains("\nNOT LOOKED AT: its clips, the twist test", Text("lined", "poses=0"));
        var text = Text("lined");
        Assert.Contains("1. an inner layer comes through", text);
        Assert.Contains("in lean frame 7", text);
        Assert.Contains("those that show most (every clip by itself: `ready lined`)", text);
        // In its own colour nobody sees it.
        Lined("plain", 0.7f);
        Assert.StartsWith("plain: nothing broken", Text("plain"));
    }

    // ---- since ----

    private static Finding Hole(float x, float cm2, bool fault = true, bool hidden = false) =>
        new() { What = "a hole", Area = cm2 * 1e-4f, At = new(x, 0f, 0f), Seen = new(x, 0f, 0f), From = Vector3.UnitZ, Faces = [0], Fault = fault, Hidden = hidden };

    private static int New(Finding[] old, params Finding[] now) => Faults.New([.. old.Select(f => (f, "", new[] { f.At }))], [.. now.Select(f => (f, "", new[] { f.At }))], 1f).Count;

    [Fact]
    public void A_place_that_moved_a_little_is_the_same_and_one_beside_it_is_new()
    {
        Assert.Equal(0, New([Hole(0f, 4f)], Hole(0.02f, 4.5f)));
        Assert.Equal(1, New([Hole(0f, 4f)], Hole(0.2f, 4f)));
        Assert.Equal(1, New([Hole(0f, 4f)], Hole(0f, 40f)));                          // grown
        Assert.Equal(1, New([Hole(0f, 4f)], Hole(0.01f, 4f), Hole(0.02f, 4f)));       // a second one beside it
        Assert.Equal(0, New([Hole(0f, 8f)], Hole(-0.01f, 4f), Hole(0.01f, 4f)));      // one in two pieces
        Assert.Equal(1, New([Hole(0f, 4f, fault: false, hidden: true)], Hole(0f, 4f)));  // come to light
        Assert.Equal(1, Faults.New([(Hole(0f, 4f), "wheel", [])], [(Hole(0f, 4f), "bed", [])], 1f).Count);
        // Another part of the same hole is seen: it has a face of it.
        Assert.Empty(Faults.New([(Hole(0f, 4f), "", [Vector3.One, Vector3.Zero])], [(Hole(0.5f, 4f), "", [Vector3.One])], 1f));
    }

    [Fact]
    public void Since_knows_a_hole_whose_corner_was_moved()
    {
        game.Write("assets/shifted.mesh", Open());
        game.Git("add", "assets/shifted.mesh");
        game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "shifted");
        game.Write("assets/shifted.mesh", Open().Replace("v 0.5 2 0.5", "v 0.53 2.03 0.5"));
        Assert.StartsWith("shifted: nothing broken that wasn't before", Text("shifted", "since=HEAD"));
    }

    [Fact]
    public void Two_colours_in_one_plane_a_double_and_an_empty_face_are_faults()
    {
        var box = TestGame.Box().TrimEnd().TrimEnd('}');
        game.Write("assets/twice.mesh", box + "    f 0 1 2 gradient=green\n    f 1 5 6 2 gradient=green\n    f 0 1 1 gradient=green\n}\n");
        var text = Text("twice", "all=1");
        Assert.Contains("flicker", text);
        Assert.Contains("a face twice at one place", text);
        Assert.Contains("without an area", text);
    }

    [Fact]
    public void Since_tells_only_what_is_new()
    {
        game.Write("assets/old.mesh", Open());
        game.Git("add", "assets/old.mesh");
        game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "open");
        Assert.StartsWith("old: nothing broken that wasn't before", Text("old", "since=HEAD"));
        game.Write("assets/old.mesh", Open().Replace("f 3 2 6 7", "f 7 6 2 3"));
        Assert.Contains("against each other", Text("old", "since=HEAD"));
    }

    [Fact]
    public void One_that_git_has_not_yet_is_held_against_the_mesh_it_began_as()
    {
        game.Write("assets/first.mesh", Open());
        game.Write("assets/second.mesh", Open());
        Assert.StartsWith("second: nothing broken that first doesn't have", Text("second", "since=first"));
        game.Write("assets/second.mesh", Open().Replace("f 3 2 6 7", "f 7 6 2 3"));
        Assert.Contains("against each other", Text("second", "since=first"));
        Assert.Contains("second was not there at HEAD: since=<the mesh", game.Call("check", "second", "since=HEAD").Text);
    }

    // `Head` of a mesh that is one: as on a body.
    [Fact]
    public void A_head_without_bones_is_looked_at_by_the_name_it_has_on_a_body()
    {
        var box = game.Studio.Model("box", game.Root);
        Assert.Equal(box.Source.FaceCount, new Choice(box.Whole, "Head").Count);
        Assert.Throws<ArtException>(() => new Choice(box.Source, "Head"));
        Assert.Throws<ArtException>(() => new Choice(box.Whole, "Hips"));
    }

    [Fact]
    public void It_is_held_against_the_approved_ones_with_both_numbers()
    {
        game.Write("assets/tall.mesh", TestGame.Box(height: 4f));
        var text = Text("tall", "beside=box");
        Assert.Contains("unlike box", text);
        Assert.Contains("height 4.00 m, they 2.00 m", text);
        Assert.DoesNotContain("unlike", Text("box", "beside=box"));
    }

    // A head that is a box without its top, which its body covers: it hangs under it.
    [Fact]
    public void A_head_is_held_against_heads_and_open_only_where_its_body_leaves_it()
    {
        string Head(float height, bool whole = false) => string.Join('\n', TestGame.Box(height).Split('\n').Where(l => whole || !l.Contains("3 2 6 7")));
        string Body(string head, float at = -0.2f) => TestGame.Rigged().Replace("clips {\n    clip nod \"nod.anim\"\n}\n", FormattableString.Invariant($"props {{\n    prop face \"{head}.mesh\" bone=Head {{ position 0 {at - 1f} 0; scale 0.3 }}\n}}\n"));
        game.Write("assets/worn/lion_calm.mesh", Head(1.2f, whole: true));
        game.Write("assets/worn/lion.mesh", Body("lion_calm"));
        game.Write("assets/worn/okapi_calm.mesh", Head(1.2f));
        game.Write("assets/worn/okapi_glad.mesh", Head(1.2f));
        game.Write("assets/worn/okapi_none.mesh", string.Join('\n', TestGame.Box().Split('\n').Where(l => !l.Contains("1 5 6 2"))));
        var cfg = Path.Combine(game.Root, "art.cfg");
        try
        {
            game.Write("art.cfg", "[approved]\ncharacters = lion\n");
            // Its opening lies in the body; nobody wears okapi yet, so it is tried on the lion.
            var text = Text("okapi_calm");
            Assert.StartsWith("okapi_calm: nothing broken", text);
            Assert.Contains("a hole, lion covers it when it is worn", text);
            Assert.DoesNotContain("unlike", text);
            Assert.Equal(0, game.Call("check", "okapi_calm").Code);
            Assert.Contains("unlike lion_calm: ", Text("okapi_none"));
            // Once a body wears the calm one, its moods are tried there.
            game.Write("assets/worn/okapi.mesh", Body("okapi_calm"));
            Assert.Contains("a hole, okapi covers it when it is worn", Text("okapi_glad"));
            // An opening at its side is seen on it, too; so is that of one that floats.
            Assert.StartsWith("okapi_none: broken", Text("okapi_none"));
            game.Write("assets/worn/high.mesh", Body("okapi_calm", at: 4f));
            Assert.StartsWith("okapi_calm: broken", Text("okapi_calm", "on=high"));
            Assert.Contains("it holds nothing", game.Call("check", "okapi_calm", "on=box").Text);
        }
        finally { File.Delete(cfg); }
    }

    [Fact]
    public void Several_are_told_in_a_few_words()
    {
        game.Write("assets/many_a.mesh", TestGame.Box());
        game.Write("assets/many_b.mesh", TestGame.Box(turned: 2));
        var text = Text("many_*");
        Assert.Contains("nothing broken: many_a", text);
        Assert.Contains("many_b: broken", text);
        Assert.True(game.Call("check", "nobody_*").Failed);
    }

    [PictureFact]
    public void A_picture_marks_the_place()
    {
        game.Write("assets/turned.mesh", TestGame.Box(turned: 0));
        using var picture = game.Picture("check", "turned", "picture=1", "size=200");
        Assert.True(picture.Width > 300);
    }

    [Fact]
    public void The_exit_code_says_a_fault_and_what_was_not_looked_at()
    {
        game.Write("assets/open.mesh", Open());
        game.Write("assets/torn.mesh", "version 1\nvertices {\n");
        int Code(params string[] words) => game.Call("check", words).Code;
        Assert.Equal(0, Code("box"));
        Assert.Equal(1, Code("open"));
        Assert.Equal(1, Code("box", "open"));
        Assert.Equal(2, Code("box", "open", "torn"));
        Assert.Equal(2, Code("nobody"));
        Assert.Equal(1, game.Call("look", "nobody").Code);
        var there = Front.Read(System.Text.Json.Nodes.JsonNode.Parse(Front.Write(game.Call("check", "open")).ToJsonString())!);
        Assert.Equal((1, false), (there.Code, there.Failed));
    }

    // What a state lays open, without the holes the whole has as well.
    [Fact]
    public void A_state_is_held_against_the_whole()
    {
        game.Write("assets/state/box.mesh", TestGame.Box());
        game.Write("assets/state/wheel.mesh", Open());
        game.Write("assets/state/state.mesh", TestGame.Cart().Replace("bed.mesh", "box.mesh"));
        Assert.StartsWith("state: broken", Text("state", "without=far"));
        Assert.StartsWith("state: nothing broken that the whole mesh doesn't have (", Text("state", "without=far", "since=whole"));
    }

    [Fact]
    public void Bent_faces_are_named_the_worst_first()
    {
        game.Write("assets/bent.mesh", TestGame.Box().Replace("v 0.5 2 0.5", "v 2 2 0.5"));
        var text = Text("bent");
        Assert.Contains("a bent face, ", text);
        Assert.Contains(" cm off its plane", text);
        Assert.Contains("near:", text[text.IndexOf("a bent face", StringComparison.Ordinal)..]);
        Assert.DoesNotContain("not planar", text);
        Assert.StartsWith("box: nothing broken", Text("box"));
    }

    // Shading is told as the game draws it.
    [Fact]
    public void Smooth_is_what_is_drawn_smooth()
    {
        var mesh = NoZ.Editor.Graphics3D.MeshFile.Parse(TestGame.Box(), "a.mesh");
        var group = mesh.Groups[0];
        try
        {
            NoZ.Editor.Graphics3D.MeshNormals.ForceFlat = true;
            Assert.False(mesh.DrawnSmooth(group, group.Faces[0]));
            var angle = new Difference(mesh, NoZ.Editor.Graphics3D.MeshFile.Parse(TestGame.Box(more: "smooth_angle 180\n"), "a.mesh"));
            Assert.DoesNotContain(angle.Lines, l => l.Contains("take the light otherwise"));
            Assert.Contains("smooth_angle 30 -> 180: not seen, the game draws every face flat", angle.Lines);
            mesh.OwnShading = true;
            Assert.True(mesh.DrawnSmooth(group, group.Faces[0]));
        }
        finally { game.Studio.Game.Use(); }
        Assert.True(mesh.DrawnSmooth(group, group.Faces[0]));
    }
}
