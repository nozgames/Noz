//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The other two forms, a tube and a cloth, and `new`, the start of a mesh.
//

using System.Numerics;
using NoZ.Art;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace ArtTool.Tests;

public sealed class ShapeTests(TestGame game) : IClassFixture<TestGame>
{
    private static int _next;

    private string Empty()
    {
        var name = $"shape_{_next++}";
        var answer = game.Call("new", name);
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("palette paint", answer.Text);
        return name;
    }

    [Fact]
    public void An_empty_one_is_lit_as_the_approved_ones_or_as_the_one_it_is_like()
    {
        var cfg = Path.Combine(game.Root, "art.cfg");
        game.Write("assets/lit/lit_a.mesh", TestGame.Box(more: "island_normals 1\nsmooth_angle 180\n"));
        game.Write("assets/lit/figure.mesh", TestGame.Rigged().Replace("version 1\n", "version 1\nisland_normals 0.5\n"));
        game.Write("assets/lit/nod.anim", MotionTests.Clip("fps=30 end=10", ("Head", "r 0 0 0 0; r 10 20 0 0")));
        try
        {
            game.Write("art.cfg", "[approved]\nheads = lit_a\n");
            var said = game.Call("new", "lit_b", "in=assets/lit").Text;
            Assert.Contains("island_normals=1, smooth_angle=180 as lit_a", said);
            var mesh = game.Studio.Model("lit_b", game.Root).Source;
            Assert.Equal((1f, 180f, 0), (mesh.IslandNormals, mesh.SmoothAngle, mesh.FaceCount));
        }
        finally { File.Delete(cfg); }

        Assert.Contains("empty, with the palette paint of lit_a, island_normals=1, smooth_angle=180", game.Call("new", "lit_c", "from=lit_a", "without=body").Text);
        Assert.Contains("empty, with the palette paint of lit_a", game.Call("new", "lit_e", "from=lit_a", "without=lit_a").Text);     // by its own name, as the guide has it
        Assert.Contains("1 plane made", game.Call("edit", "lit_c", "picture=0", "do=corners new a=0,0,0 b=1,0,0 c=0,1,0", "do=planes part=head p=a,b,c:red/0.5").Text);
        // On the bones of a body.
        Assert.Contains("its bones and clips", game.Call("new", "lit_d", "from=figure", "without=figure").Text);
        var answer = game.Call("edit", "lit_d", "picture=0", "do=tube along=Hips,Head rows=0.3,0.3 to=trunk gradient=green");
        Assert.False(answer.Failed, answer.Text);
        var body = game.Studio.Model("lit_d", game.Root).Source;
        Assert.Equal((2, 1, 0.5f), (body.Bones.Count, body.Clips.Count, body.IslandNormals));
    }

    // Beside a mesh outside of the game's folders: the usual answer, and each name it gives finds the mesh.
    [Fact]
    public void One_beside_a_file_outside_the_game_is_told_as_any_other()
    {
        var folder = Directory.CreateTempSubdirectory("art_out_").FullName;
        try
        {
            var from = Path.Combine(folder, "crate.mesh");
            File.WriteAllText(from, TestGame.Box());
            var answer = game.Call("new", "crate_red", $"from={from}", "only=red", "picture=0");
            Assert.False(answer.Failed, answer.Text);
            Assert.Contains("left out 5 faces of 6", answer.Text);
            Assert.Contains("open edges now", answer.Text);
            var made = Path.Combine(folder, "crate_red.mesh").Replace('\\', '/');
            Assert.Contains($"{made}: new", answer.Text);
            // What is there is never written over.
            answer = game.Call("new", "crate_red", $"from={from}", "picture=0");
            Assert.True(answer.Failed);
            Assert.Contains("there is a crate_red already", answer.Text);
            Assert.Contains($"save {made}", game.Call("edit", made, "do=colour all tone=+0.1", "picture=0").Text);
            Assert.Contains("saved to", game.Call("save", made).Text);
            Assert.Contains("crate:", game.Call("edit", $"{folder}/crate*", "do=colour all tone=+0.1", "picture=0").Text);
            if (TestGame.HasGpu) Assert.Single(game.Call("new", "crate_top", $"from={from}", "only=red").Pictures);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    private Answer Edit(string mesh, params string[] steps) => game.Call("edit", [mesh, "picture=0", .. steps.Select(s => "do=" + s)]);
    private (MeshFile Mesh, string Said) Done(string mesh, params string[] steps)
    {
        var answer = Edit(mesh, steps);
        Assert.False(answer.Failed, answer.Text);
        return (game.Studio.Model(mesh, game.Root).Source, answer.Text);
    }

    // Two long bones up, the second on the first, and a skin of four sides on them.
    private string Limb(string plane = "plane=front")
    {
        var name = $"limb_{_next++}";
        game.Write($"assets/{name}.mesh", $$"""
            version 1
            palette paint
            bones {
                bone LeftArm { head 0.2 0 0; length 1 }
                bone LeftForeArm parent=LeftArm { head 0.2 1 0; length 1 }
            }
            vertices {
                v 0.1 0 0.1 { w LeftArm 1 }
                v 0.3 0 0.1 { w LeftArm 1 }
                v 0.3 2 0.1 { w LeftForeArm 1 }
                v 0.1 2 0.1 { w LeftForeArm 1 }
            }
            faces part=skin {
                f 0 1 2 3 gradient=green {{plane}}
            }

            """);
        return name;
    }

    private static void FacesOutward(MeshFile mesh, IEnumerable<MeshFace> faces, Vector3 from) =>
        Assert.All(faces, f => Assert.True(Vector3.Dot(Choice.Normal(mesh, f), Choice.Middle(mesh, f) - from) > 0f, f.Plane));

    [Fact]
    public void A_box_is_a_tube_of_four_sides()
    {
        var (mesh, said) = Done(Empty(), "tube along=0,0,0:0,1,0 rows=0.4x0.2,0.4x0.2 sides=4 ends=closed to=box gradient=red tone=0.7");
        Assert.Equal(6, mesh.FaceCount);
        Assert.Equal(8, mesh.Vertices.Count);
        Assert.All(mesh.Faces, f => Assert.Equal(4, f.Vertices.Length));
        Assert.Equal(["box_back", "box_end", "box_front", "box_left", "box_right", "box_start"], mesh.Faces.Select(f => f.Plane).Order(StringComparer.Ordinal));
        FacesOutward(mesh, mesh.Faces, new Vector3(0, 0.5f, 0));
        Assert.Equal(new Vector3(0.2f, 1f, 0.1f), new Vector3(mesh.Vertices.Max(v => v.X), mesh.Vertices.Max(v => v.Y), mesh.Vertices.Max(v => v.Z)));
        Assert.True(Choice.Normal(mesh, mesh.Faces.Single(f => f.Plane == "box_left")).X > 0.99f);
        Assert.Contains("a tube of 2 rows and 4 sides", said);
    }

    [Fact]
    public void A_lock_ends_in_a_point_and_has_only_the_rows_it_was_given()
    {
        var name = Empty();
        var (mesh, _) = Done(name, "tube along=0.1,1,0:0.12,0.9,0.02:0.2,0.8,0.02 rows=0.06x0.03,0.05x0.03,0 sides=5 ends=start to=lock gradient=red tone=0.5 both=on");
        Assert.Equal(2 * (5 + 5 + 5 + 1), mesh.Vertices.Count + 2 * 5);
        Assert.Equal(2 * (5 + 5 + 1), mesh.FaceCount);
        Assert.Equal(new Vector3(-0.2f, 0.8f, 0.02f), mesh.Vertices.MinBy(v => v.X));
        // Both sides look outward, each round its own line.
        FacesOutward(mesh, mesh.Faces.Where(f => f.Vertices.Length == 4 && Choice.Middle(mesh, f).X > 0f && Choice.Middle(mesh, f).Y > 0.95f), new Vector3(0.11f, 0.95f, 0.01f));
        FacesOutward(mesh, mesh.Faces.Where(f => f.Vertices.Length == 4 && Choice.Middle(mesh, f).X < 0f && Choice.Middle(mesh, f).Y > 0.95f), new Vector3(-0.11f, 0.95f, 0.01f));
        // The name of the whole means all its sides.
        Assert.Contains("22 faces coloured", Done(name, "colour plane:lock tone=0.2").Said);
    }

    [Fact]
    public void A_sleeve_follows_the_bones_it_is_drawn_along()
    {
        var (mesh, _) = Done(Limb(), "tube along=LeftArm,LeftForeArm rows=0:0.4,0.45:0.4,0.5:0.4,0.55:0.4,1:0.3 sides=6 to=sleeve gradient=red part=sleeve");
        var sleeve = mesh.Groups.Single(g => g.Part == "sleeve").Faces;
        Assert.Equal(24, sleeve.Count);
        string Weights(float y) => string.Join(" ", mesh.WeightsOf(Enumerable.Range(4, mesh.Vertices.Count - 4).First(v => MathF.Abs(mesh.Vertices[v].Y - y) < 1e-3f))!.OrderBy(w => w.Bone, StringComparer.Ordinal).Select(w => FormattableString.Invariant($"{w.Bone} {w.Weight:0.##}")));
        Assert.Equal("LeftArm 1", Weights(0f));
        Assert.Equal("LeftArm 0.5 LeftForeArm 0.5", Weights(1f));
        Assert.Equal("LeftArm 0.7 LeftForeArm 0.3", Weights(0.9f));
        Assert.Equal("LeftForeArm 1", Weights(2f));
    }

    [Fact]
    public void Several_names_with_commas_are_any_of_them()
    {
        var name = Limb();
        Assert.Contains("7 faces coloured", Done(name, "tube along=LeftArm rows=0.4,0.4 sides=6 to=sleeve gradient=red part=sleeve", "colour plane:front,sleeve tone=0.2").Said);
        Assert.Contains("6 faces coloured", Done(name, "colour all not:plane:front tone=0.3").Said);
        Assert.Contains("1 face coloured", Done(name, "tube along=LeftArm rows=0.3,0.3 sides=6 to=inner gradient=red", "colour part:skin,sleeve not:last not:sleeve tone=0.4").Said);
        Assert.Contains("nothing called `scarf`", Edit(name, "colour part:skin,scarf tone=0.2").Text);
    }

    [Fact]
    public void A_cloth_lies_off_the_skin_with_its_weights_an_edge_and_a_lining()
    {
        var (mesh, said) = Done(Limb(), "cloth plane:front off=0.02 edge=0.01 to=shirt gradient=red tone=0.6 lining=green/0.1 part=shirt");
        var shirt = mesh.Groups.Single(g => g.Part == "shirt").Faces;
        Assert.Equal(1 + 1 + 4, shirt.Count);
        Assert.Contains("a cloth of 1 face 2 cm off, 1 cm thick", said);
        var outer = shirt.Single(f => f.Plane == "shirt_front");
        Assert.All(outer.Vertices, v => Assert.Equal(0.12f, mesh.Vertices[v].Z, 4));
        Assert.True(Choice.Normal(mesh, outer).Z > 0.99f);
        var lining = shirt.Where(f => f.Plane == "shirt_lining").ToArray();
        Assert.Contains(lining, f => Choice.Normal(mesh, f).Z < -0.99f && f.Vertices.All(v => MathF.Abs(mesh.Vertices[v].Z - 0.11f) < 1e-4f));
        // Closed: every edge of it is in two faces.
        Assert.All(Choice.Edges([.. shirt]).Values, sides => Assert.Equal(2, sides.Count));
        FacesOutward(mesh, shirt, new Vector3(0.2f, 1f, 0.115f));
        Assert.Equal("LeftForeArm", Assert.Single(mesh.WeightsOf(outer.Vertices.First(v => mesh.Vertices[v].Y > 1f))!).Bone);
    }

    [Fact]
    public void A_lock_gets_a_bone_and_fades_onto_it()
    {
        var name = Limb();
        var (mesh, said) = Done(name, "tube along=0.2,1.5,0.2:0.2,1,0.2 rows=0:0.1,0.5:0.1,1:0.1 sides=4 to=lock gradient=red on=LeftForeArm",
            "bone Lock on=LeftForeArm at=0.2,1.5,0.2 to=0.2,1,0.2", "weights plane:lock fade=LeftForeArm,Lock over=0.5");
        var bone = mesh.Bones.Single(b => b.Name == "Lock");
        Assert.Equal(("LeftForeArm", 0.5f), (bone.Parent, bone.Length));
        Assert.True(Vector3.Distance(Vector3.Transform(Vector3.UnitY, MeshFile.BoneRestRotation(bone)), -Vector3.UnitY) < 1e-3f);
        float On(float y) => mesh.WeightsOf(Enumerable.Range(4, mesh.Vertices.Count - 4).First(v => MathF.Abs(mesh.Vertices[v].Y - y) < 1e-3f))!.Where(w => w.Bone == "Lock").Sum(w => w.Weight);
        Assert.Equal((0f, 0.5f, 1f), (On(1.5f), On(1.25f), On(1f)));
        Assert.Contains("4 wholly on the first, 4 between, 4 on the second", said);
        // Again moves it: by its beginning alone it keeps its way.
        bone = Done(name, "bone Lock at=0.2,1.6,0.2").Mesh.Bones.Single(b => b.Name == "Lock");
        Assert.Equal((new Vector3(0.2f, 1.6f, 0.2f), 0.5f), (bone.Head, bone.Length));
        Assert.Contains("none of them lies along", Edit(name, "weights points plane:front y>1.7 fade=LeftForeArm,Lock").Text);
        Assert.Contains("hangs on Lock itself", Edit(name, "bone Lock on=Lock").Text);
        Assert.Contains("needs on=", Edit(name, "bone Other at=0,0,0").Text);
    }

    // What nothing hangs on goes; else all that holds it is told, and nothing is done.
    [Fact]
    public void A_bone_nothing_needs_is_taken_away_and_one_in_use_is_not()
    {
        var name = Limb();
        const string Two = "bone Swing_A on=LeftArm at=0.2,0.5,0.2 to=0.2,0.2,0.2", Tip = "bone Swing_B on=Swing_A at=0.2,0.2,0.2 to=0.2,0,0.2";
        Done(name, Two, Tip, "bone Last on=LeftForeArm at=0.2,1.5,0.2 to=0.2,1,0.2", "weights points y>1 to=Last");
        Assert.Contains("the bone Swing_B hangs from it", Edit(name, "delete bone Swing_A").Text);
        var held = Edit(name, "delete bone Swing_*,Last");
        Assert.True(held.Failed);
        Assert.Contains("Last: 2 vertices hang on it", held.Text);
        Assert.Contains("`weights vertices:2,3 to=LeftForeArm` first", held.Text);
        Assert.Contains("no bone `Tail`: LeftArm, LeftForeArm, Swing_A, Swing_B, Last", Edit(name, "delete bone Tail").Text);
        // Those before and after it keep what they have, by name.
        var (mesh, said) = Done(name, "delete bone Swing_*");
        Assert.Contains("bones Swing_A, Swing_B gone", said);
        Assert.Equal(["LeftArm", "LeftForeArm", "Last"], mesh.Bones.Select(b => b.Name));
        Assert.Equal("Last", Assert.Single(mesh.WeightsOf(2)!).Bone);
        Assert.Equal(["LeftArm", "LeftForeArm"], Done(name, "weights vertices:2,3 to=LeftForeArm", "delete bone Last").Mesh.Bones.Select(b => b.Name));
        Assert.Contains("no bone left", Edit(name, "delete bone Left*").Text);
    }

    [Fact]
    public void A_bone_that_something_names_stays_and_who_names_it_is_told()
    {
        var name = $"named_{_next++}";
        game.Write($"assets/{name}_sway.anim", "version 1\nanim fps=30 end=30\nbone Swing_A {\n    r 0 0 0 0; r 30 20 0 0\n}\n");
        var text = File.ReadAllText(Path.Combine(game.Root, $"assets/{Limb()}.mesh")).ReplaceLineEndings("\n").Replace("}\nvertices {", $$"""
                bone Swing_A parent=LeftArm { head 0.2 0.5 0.2; length 0.3 }
                bone Swing_B parent=LeftArm { head 0.2 0.5 0; length 0.3 }
            }
            clips {
                clip sway "{{name}}_sway.anim"
            }
            sockets {
                socket tip bone=Swing_B { position 0 0 0 }
            }
            vertices {
            """.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        game.Write($"assets/{name}.mesh", text);
        game.Write($"assets/{name}_child.mesh", $"version 1\nparent \"{name}.mesh\"\npalette paint\nvertices {{\n    v 0 0 0 {{ w Swing_B 1 }}\n    v 1 0 0 {{ w Swing_B 1 }}\n    v 1 1 0 {{ w Swing_B 1 }}\n}}\nfaces {{\n    f 0 1 2 gradient=green\n}}\n");
        game.Write("art.cfg", $"[needs {name}*]\nbones = Swing_*, LeftArm\n\n[needs other]\nbones = Swing_B\n");
        try
        {
            var one = Edit(name, "delete bone Swing_A").Text;
            Assert.Contains("Swing_A: the clip sway turns it", one);
            Assert.DoesNotContain("art.cfg", one);
            var both = Edit(name, "delete bone Swing_A,Swing_B").Text;
            Assert.Contains($"art.cfg [needs {name}*] bones asks for `Swing_*`", both);
            Assert.Contains("the socket tip is bound to it", both);
            Assert.Contains($"{name}_child, whose parent this is, names it", both);
            Assert.DoesNotContain("[needs other]", both);
            // Of a parent's bone only that file has the say.
            Assert.Contains("only that file can change it", Edit($"{name}_child", "delete bone Swing_A").Text);
        }
        finally { File.Delete(Path.Combine(game.Root, "art.cfg")); }
    }

    [Fact]
    public void A_mesh_with_a_parent_has_the_bone_as_its_own()
    {
        var (from, name) = (Limb(), $"worn_{_next++}");
        game.Write($"assets/{name}.mesh", $$"""
            version 1
            parent "{{from}}.mesh"
            palette paint
            vertices {
                v 0.1 0 0.1 { w LeftArm 1 }
                v 0.3 0 0.1 { w LeftArm 1 }
                v 0.3 1 0.1 { w LeftArm 1 }
            }
            faces part=hem {
                f 0 1 2 gradient=green
            }

            """);
        var answer = Edit(name, "bone Hem on=LeftArm at=0.2,1,0.1 to=0.2,0,0.1", "weights hem fade=LeftArm,Hem over=1");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("new bone Hem", answer.Text);
        var model = game.Studio.Model(name, game.Root);
        Assert.Equal(["LeftArm", "LeftForeArm", "Hem"], model.Source.Bones.Select(b => b.Name));
        Assert.Equal("Hem", Assert.Single(model.Source.WeightsOf(0)!).Bone);
        Assert.Contains("only that file can change it", Edit(name, "bone LeftArm at=0,0,0").Text);
    }

    [Fact]
    public void Every_island_becomes_a_plane_of_one_tone_and_can_be_listed()
    {
        var name = Empty();
        Done(name, "tube along=0,0,0:0,1,0 rows=0.4,0.4 sides=4 ends=closed to=box gradient=red tone=0.7", "plane all to=none", "colour y>0.9 tone=0.3");
        var list = game.Call("look", name, "islands=true").Text;
        Assert.Contains("6 islands of light", list);
        Assert.Contains("faces:5  red 0.3, 1600 cm2", list);
        Assert.Matches(@"faces left, twin \d", list);
        var (mesh, said) = Done(name, "plane all by=island tone=mean");
        Assert.Contains("planes made of the islands of 6 faces", said);
        Assert.All(mesh.Faces, f => Assert.NotEqual("", f.Plane));
        // The two sides share one, the other four are each their own.
        Assert.Equal(5, mesh.Faces.Select(f => f.Plane).Distinct().Count());
        Assert.Contains("in planes already", Edit(name, "plane all by=island").Text);
    }

    [Fact]
    public void An_island_that_cancels_out_is_named_and_split_by_direction()
    {
        var name = Empty();
        Done(name, "tube along=0,0,0:0,1,0 rows=0.4,0.4 sides=4 ends=closed to=box gradient=red tone=0.7", "tube along=2,0,0:2,1,0 rows=0.4,0.4 sides=4 ends=closed to=post gradient=red tone=0.7", "plane all to=none", "soften x>1", "shade x>1 smooth=on");
        Assert.Contains("7 islands of light (`plane all by=island` names them all), 1 whose faces cancel out", game.Call("look", name, "islands=true").Text);
        Assert.Contains("a large surface without borders", Edit(name, "plane all by=direction to=rim").Text);
        var (mesh, said) = Done(name, "plane island:2.2,0.5,0 by=direction to=rim");
        Assert.Matches("1 islands? whose faces cancelled out", said);
        Assert.Equal(["rim_back", "rim_down", "rim_front", "rim_left", "rim_right", "rim_up"], mesh.Faces.Select(f => f.Plane).Where(p => p.Length > 0).Order(StringComparer.Ordinal));
        Assert.DoesNotContain("cancel out", game.Call("look", name, "islands=true").Text);
        Assert.Contains("cancels out", Edit(name, "plane all by=direction to=rim").Text);
    }

    [Fact]
    public void Another_colour_can_be_as_bright_as_the_one_before()
    {
        var name = Empty();
        var before = Done(name, "tube along=0,0,0:0,1,0 rows=0.4,0.4 sides=4 to=box gradient=red tone=0.7,0.4,0.6,0.5").Mesh.Faces.Select(f => f.Tone).ToArray();
        var after = Done(name, "colour all gradient=green tone=match").Mesh.Faces.ToArray();
        Assert.All(after, f => Assert.Equal("green", f.Gradient));
        // Back again it is as it was: brightness is what was kept.
        var back = Done(name, "colour all gradient=red tone=match").Mesh.Faces.Select(f => f.Tone).ToArray();
        for (var f = 0; f < before.Length; f++) Assert.Equal(before[f], back[f], 0.03f);
        Assert.Contains("needs gradient=", Edit(name, "colour all tone=match").Text);
    }

    [Theory]
    [InlineData(6)]
    [InlineData(17)]
    public void Two_open_ends_of_other_corners_are_bridged_by_a_band(int sides)
    {
        var name = Empty();
        Done(name, "tube along=0,0,0:0,1,0 rows=0.2,0.2 sides=6 ends=start to=neck gradient=red", $"tube along=0,1.1,0:0,2,0 rows=0.5,0.5 sides={sides} ends=end to=head gradient=green");
        var (mesh, said) = Done(name, "bridge plane:head to plane:neck name=under");
        var band = mesh.Faces.Where(f => f.Plane == "under").ToArray();
        Assert.Equal(sides == 6 ? 6 : 6 + sides, band.Length);
        Assert.All(band, f => Assert.Equal("green", f.Gradient));
        Assert.Contains($"between an edge of {sides} corners and one of 6", said);
        // Closed now, every edge the one way in one face and the other way in the other, and it faces down.
        var ways = mesh.Faces.SelectMany(f => f.Vertices.Select((v, k) => (v, f.Vertices[(k + 1) % f.Vertices.Length]))).ToArray();
        Assert.Equal(ways.Length, ways.Distinct().Count());
        Assert.All(ways, w => Assert.Contains((w.Item2, w.v), ways));
        Assert.All(band, f => Assert.True(Choice.Normal(mesh, f).Y < 0f));
        Assert.Contains("no open edge", Edit(name, "bridge plane:head to plane:neck").Text);
    }

    [Fact]
    public void An_open_edge_is_named_by_a_place_near_it()
    {
        string[] tubes = ["tube along=0,0,0:0,1,0 rows=0.2,0.2 sides=6 ends=open to=neck gradient=red", "tube along=0,1.1,0:0,2,0 rows=0.5,0.5 sides=8 ends=open to=head gradient=green"];
        var name = Empty();
        Done(name, tubes);
        var (mesh, said) = Done(name, "bridge edge:0,1.2,0.4 to plane:neck edge:0,0.9,0 name=under");
        Assert.Contains("between an edge of 8 corners and one of 6", said);
        Assert.Contains("is the edge of 6 corners round 0,1,0", said);
        Assert.All(mesh.Faces.Where(f => f.Plane == "under").SelectMany(f => f.Vertices), v => Assert.InRange(mesh.Vertices[v].Y, 0.99f, 1.11f));
        Assert.Contains("edge:x,y,z", Edit(name, "bridge edge:0,2 to plane:neck").Text);
        Assert.Contains("both name the same open edge", Edit(name, "bridge edge:0,2,0 to edge:0,2,0.1").Text);
    }

    [Fact]
    public void A_mesh_that_begins_as_another_holds_its_own()
    {
        var (held, from) = (Empty(), Limb());
        var file = System.IO.Path.Combine(game.Root, "assets", $"{from}.mesh");
        System.IO.File.WriteAllText(file, System.IO.File.ReadAllText(file).Replace("vertices {", $"props {{\n    prop face \"{held}.mesh\" bone=LeftArm\n}}\nvertices {{"));
        Done(held, "tube along=0,0,0:0,0.1,0 rows=0.1,0.1 sides=4 to=face gradient=red", "part all to=face");
        game.Call("save", held);
        Assert.Contains($"holds what {from} does: face ({held})", game.Call("new", $"{from}_c", $"from={from}", "picture=0").Text);
        game.Call("new", $"{held}_glad", $"from={held}", "picture=0");
        var answer = game.Call("new", $"{from}_d", $"from={from}", $"hold=face:{held}_glad", "without=plane:none_such*");
        Assert.True(answer.Failed);
        answer = game.Call("new", $"{from}_d", $"from={from}", $"hold=face:{held}_glad", "only=skin");
        Assert.False(answer.Failed, answer.Text);
        Assert.Equal($"{held}_glad.mesh", Assert.Single(MeshFile.Parse(System.IO.File.ReadAllText(System.IO.Path.Combine(game.Root, "assets", $"{from}_d.mesh")), file).Props).Path);
        Assert.Contains("holds face", game.Call("new", $"{from}_e", $"from={from}", "hold=hat:x").Text);
    }

    // The closed row of edges round a limb, named by its bone and how far along it.
    [Fact]
    public void A_row_round_a_limb_is_named_by_its_bone()
    {
        var name = Limb();
        // Of five rows on two bones a metre long each; the second has the third row where it begins. A sleeve lies over the first.
        var (before, _) = Done(name, "tube along=LeftArm,LeftForeArm rows=0.2,0.2,0.2,0.2,0.2 sides=8 to=skin2 gradient=red",
            "tube along=0.2,0.2,0:0.2,0.5,0:0.2,0.8,0 on=LeftArm rows=0.3,0.3,0.3 sides=6 to=sleeve gradient=red");
        var (mesh, said) = Done(name, "scale ring:LeftArm by=1.5");
        int[] moved = [.. Enumerable.Range(0, mesh.Vertices.Count).Where(v => mesh.Vertices[v] != before.Vertices[v])];
        Assert.Equal(8 + 6, moved.Length);
        Assert.Contains("14 vertices scaled", said);
        Assert.All(moved, v => Assert.Equal(0.5f, mesh.Vertices[v].Y, 4));
        float Off(MeshFile of, int v) => Vector2.Distance(new Vector2(of.Vertices[v].X, of.Vertices[v].Z), new Vector2(0.2f, 0f));
        Assert.All(moved, v => Assert.Equal(Off(before, v) * 1.5f, Off(mesh, v), 3));
        Done(name, "scale ring:LeftArm by=0.66667");

        // At a height, and two at once, each about its own middle; what lies between goes along with soft=.
        (mesh, _) = Done(name, "scale ring:LeftForeArm@1.5m by=0.5");
        Assert.Equal(8, mesh.Vertices.Count(v => MathF.Abs(v.Y - 1.5f) < 1e-3f && Vector3.Distance(v, new Vector3(0.2f, 1.5f, 0)) < 0.06f));
        (mesh, _) = Done(name, "scale ring:LeftArm@0,LeftForeArm@1 by=2");
        Assert.Equal(0f, mesh.Vertices.Min(v => v.Y), 4);
        Assert.Equal(2f, mesh.Vertices.Max(v => v.Y), 4);
        var narrow = Off(mesh, moved[0]);
        (mesh, _) = Done(name, "scale ring:LeftArm@0 by=2 soft=0.7");
        Assert.InRange(Off(mesh, moved[0]), narrow * 1.01f, narrow * 1.9f);

        Assert.Contains("0 is where LeftArm begins", Edit(name, "scale ring:LeftArm@1.4 by=2").Text);
        Assert.Contains("LeftForeArm goes from 1 m to 2 m", Edit(name, "scale ring:LeftForeArm@0.5m by=2").Text);
        Assert.Contains("no bone `Tail`", Edit(name, "scale ring:Tail by=2").Text);
        Assert.Contains("no closed row of edges goes round LeftArm", Edit(Limb(), "scale ring:LeftArm by=2").Text);
        Assert.Contains("takes faces, not points", Edit(name, "colour ring:LeftArm tone=0.2").Text);
    }

    // The border of two planes round a limb: laid on a row by the joint or the share, on one side or both, whatever ran there.
    [Fact]
    public void A_border_goes_to_a_row_of_the_limb()
    {
        const string name = "bordered";
        game.Write($"assets/{name}.mesh", RigTests.Tubes(clips: ""));
        MeshFile Now(string how) { var (mesh, _) = Done(name, how); return mesh; }
        string[] Of(MeshFile mesh, bool left, float from, float to) => [.. mesh.Faces.Where(f => f.Plane.Length > 0).Where(f => Choice.Middle(mesh, f) is var m && (m.X > 0f) == left && m.Y > from && m.Y < to).Select(f => f.Plane).Distinct().Order()];
        // Named by hand, the border above the joint, and one strip of the front reaches farther down.
        Now("plane bone:LeftArm,RightArm z>0 y>1.3 to=upper_front");
        Now("plane bone:LeftArm,RightArm z<0 y>1.3 to=upper_back");
        Now("plane bone:LeftArm,RightArm z>0 y<1.3 to=low_front");
        Now("plane bone:LeftArm,RightArm z<0 y<1.3 to=low_back");
        Now("plane bone:LeftArm x>0.2 x<0.22 z>0 y>1.1 y<1.3 to=upper_front");
        var joint = MotionTests.Bones.First(b => b.Name == "LeftForeArm").Head.Y;
        var (mesh, said) = Done(name, "border upper_*/low_* to=LeftForeArm");
        var row = mesh.Vertices.Where(v => v.X > 0.12f && v.Y > 0.6f).Select(v => v.Y).MinBy(y => MathF.Abs(y - joint));
        Assert.Equal(["upper_back", "upper_front"], Of(mesh, true, row, 9f));
        Assert.Equal(["low_back", "low_front"], Of(mesh, true, 0f, row));
        Assert.Contains("from low_front to upper_front", said);
        // The other side was not asked for; with both=on it is as this one.
        Assert.Contains("low_front", Of(mesh, false, row, 1.29f));
        mesh = Now("border upper_*/low_* to=LeftForeArm@1 both=on");
        foreach (var left in new[] { true, false })
        {
            var ends = Enumerable.Range(0, 400).Select(i => 0.9f + i * 0.0013f).First(y => Of(mesh, left, y, 9f).All(p => p.StartsWith("upper", StringComparison.Ordinal)));
            Assert.Equal(["low_back", "low_front"], Of(mesh, left, 0f, ends - 0.002f));
        }
        foreach (var plane in new[] { "upper_front", "low_back" }) Assert.Equal(mesh.Faces.Count(f => f.Plane == plane && Choice.Middle(mesh, f).X > 0f), mesh.Faces.Count(f => f.Plane == plane && Choice.Middle(mesh, f).X < 0f));

        Assert.Contains("lies on that row already", Edit(name, "border upper_*/low_* to=LeftForeArm@1 both=on").Text);
        Assert.Contains("nothing would be left of", Edit(name, "border upper_front/low_front to=LeftArm@0 both=on").Text);
        Assert.Contains("no plane `cuff`", Edit(name, "border upper_front/cuff to=LeftForeArm").Text);
        Assert.Contains("is not two planes", Edit(name, "border upper_front to=LeftForeArm").Text);
        Assert.Contains("goes through none of", Edit(name, "border upper_front/low_front to=LeftUpLeg@0.5").Text);
        Assert.Contains("to= is the joint", Edit(name, "border upper_front/low_front").Text);
    }

    // A part that is not the same on both sides on a head that is: placed and turned as a whole, and back again to be shaped.
    [Fact]
    public void A_cap_sits_askew_on_a_head_that_goes_on_on_both_sides()
    {
        var name = Empty();
        var (upright, _) = Done(name, "tube along=0,0,0:0,0.2,0 rows=0.2,0.2 sides=4 ends=closed to=head part=head gradient=red",
            "corners both=on cap_top=0,0.3,0 cap_front=0,0.21,0.12 cap_back=0,0.21,-0.12 cap_side=0.12,0.21,0",
            "planes both=on part=cap cap_f=cap_top,cap_front,cap_side:red/0.6 cap_b=cap_top,cap_side,cap_back:red/0.4");
        Assert.Contains("turned about 0,0.2,0", Done(name, "rotate part:cap by=10,20,14 about=0,0.2,0").Said);
        var (mesh, said) = Done(name, "colour part:cap both=on tone=0.9");
        Assert.Contains("4 faces coloured", said);
        Assert.All(mesh.Groups.Single(g => g.Part == "head").Faces, f => Assert.Equal(0.5f, f.Tone));
        (mesh, _) = Done(name, "rotate part:cap by=10,20,14 about=0,0.2,0 back=on", "corners both=on cap_side=0.13,0.21,0");
        for (var v = 0; v < mesh.Vertices.Count; v++)
            Assert.True(mesh.NameOf(v).StartsWith("cap_side", StringComparison.Ordinal) || Vector3.Distance(upright.Vertices[v], mesh.Vertices[v]) < 3e-4f, mesh.NameOf(v));
        Assert.Equal(new Vector3(-0.13f, 0.21f, 0), mesh.Vertices[MeshCorners.Find(mesh, "cap_side.R")]);
        // `last` after points: the faces at them, not all there are.
        Assert.Contains("2 faces coloured", Done(name, "move corner:cap_side.R by=-0.01,0,0", "colour last tone=0.1").Said);
    }

    // Triangles, and rows that lie aslant: once round and closed all the same.
    [Fact]
    public void A_row_goes_round_among_triangles_too()
    {
        const int Sides = 10, Rows = 7;
        var mesh = new MeshFile { Bones = [new MeshBone { Name = "Leg", Head = Vector3.Zero, Length = 1f }] };
        for (var r = 0; r < Rows; r++)
            for (var s = 0; s < Sides; s++)
            {
                var turn = s * MathF.Tau / Sides;
                mesh.Vertices.Add(new Vector3(0.1f * MathF.Cos(turn), r / (Rows - 1f) + 0.03f * MathF.Cos(turn), 0.1f * MathF.Sin(turn)));
                mesh.Weights.Add([new MeshWeight("Leg", 1f)]);
            }
        var group = new MeshFaceGroup();
        for (var r = 0; r + 1 < Rows; r++)
            for (var s = 0; s < Sides; s++)
            {
                var (a, b, c, d) = (r * Sides + s, r * Sides + (s + 1) % Sides, (r + 1) * Sides + (s + 1) % Sides, (r + 1) * Sides + s);
                group.Faces.Add(new MeshFace { Vertices = [a, c, b], Gradient = "red" });
                group.Faces.Add(new MeshFace { Vertices = [a, d, c], Gradient = "red" });
            }
        mesh.Groups.Add(group);
        var row = Assert.Single(LimbRow.Of(mesh, "ring:Leg@0.5"));
        Assert.Equal(Enumerable.Range(3 * Sides, Sides), row.Vertices.Order());
    }

    // What the one head has changed the others get, and keep their looks.
    [Fact]
    public void A_changed_head_is_carried_to_its_other_faces()
    {
        var calm = Empty();
        Done(calm, "corners both=on top=0,1,0 brow=0.2,0.8,0.1 jaw=0.1,0.2,0.1 chin=0,0,0.1", "planes both=on brow=top,brow.L,brow.R:red/0.7 face=brow.L,jaw.L,chin,jaw.R,brow.R:red/0.5");
        game.Call("save", calm);
        Assert.False(game.Call("new", $"{calm}_glad,{calm}_sad", $"from={calm}", "picture=0").Failed);
        Done($"{calm}_glad", "move corner:chin by=0,-0.05,0", "colour plane:brow tone=0.2");
        var answer = game.Call("edit", calm, $"also={calm}_*", "picture=0", "do=move corner:chin by=0,0,0.02", "do=move corner:top by=0,0.1,0", "do=colour plane:face tone=0.9", "do=cut plane:face across=x at=0");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains($"{calm}_glad: carried over", answer.Text);
        MeshFile Of(string name) => game.Studio.Model(name, game.Root).Source;
        Vector3 At(MeshFile mesh, string corner) => mesh.Vertices[MeshCorners.Find(mesh, corner)];
        var (own, glad, sad) = (Of(calm), Of($"{calm}_glad"), Of($"{calm}_sad"));
        Assert.Equal(new Vector3(0, -0.05f, 0.12f), At(glad, "chin"));
        Assert.Equal(new Vector3(0, 0, 0.12f), At(sad, "chin"));
        Assert.Equal(new Vector3(0, 1.1f, 0), At(glad, "top"));
        Assert.Equal((own.FaceCount, own.Vertices.Count), (glad.FaceCount, glad.Vertices.Count));
        Assert.All(glad.Faces.Where(f => f.Plane == "brow"), f => Assert.Equal(0.2f, f.Tone));
        Assert.All(glad.Faces.Where(f => f.Plane == "face"), f => Assert.Equal(0.9f, f.Tone));
        // Taken back and done otherwise in one call, with a cut and a move wider than the corners are apart.
        answer = game.Call("edit", calm, $"also={calm}_*", "picture=0", "undo=1", "do=cut plane:face across=x at=0", "do=move all by=0,3,0");
        Assert.False(answer.Failed, answer.Text);
        Assert.Equal(new Vector3(0, 2.95f, 0.1f), At(Of($"{calm}_glad"), "chin"));
        // Taken back on all of them, and refused for all when one step is wrong.
        Assert.Contains("taken back", game.Call("edit", calm, $"also={calm}_*", "picture=0", "undo=1").Text);
        Assert.Equal(new Vector3(0, -0.05f, 0.1f), At(Of($"{calm}_glad"), "chin"));
        Assert.True(game.Call("edit", calm, $"also={calm}_sad", "picture=0", "do=move corner:nose by=0,1,0").Failed);
        Assert.Equal(new Vector3(0, 0, 0.1f), At(Of($"{calm}_sad"), "chin"));
    }

    // A corner new to the calm face goes as far as the mouth it lies on was moved by the smile.
    [Fact]
    public void What_is_new_goes_with_what_it_hangs_on()
    {
        const string Before = "version 1\nvertices {\n    v 0 0 0\n    v 1 0 0\n    v 1 1 0\n    v 0 1 0\n}\nfaces {\n    f 0 1 2 3 gradient=red\n}\n";
        var glad = Before.Replace("v 0 0 0", "v 0 -0.2 0").Replace("v 1 0 0", "v 1 -0.4 0");
        var after = Before.Replace("    v 0 1 0\n", "    v 0 1 0\n    v 0.5 0 0\n    v 0.5 1 0\n").Replace("f 0 1 2 3 gradient=red", "f 0 4 5 3 gradient=red\n    f 4 1 2 5 gradient=red");
        var made = MeshMerge.Carry(Before, glad, after, "face.mesh");
        Assert.Equal("", made.Why);
        var mesh = MeshFile.Parse(made.Text!, "face.mesh");
        Assert.Contains(mesh.Vertices, v => Vector3.Distance(v, new Vector3(0.5f, -0.3f, 0)) < 1e-3f);
        Assert.Contains(new Vector3(0.5f, 1f, 0), mesh.Vertices);
    }

    // And the other way round: a corner only the smile has goes with the calm face it lies in, a piece that hangs on nothing with the nearest.
    [Fact]
    public void What_only_the_other_face_has_goes_with_the_head()
    {
        const string Before = "version 1\nvertices {\n    v 0 0 0\n    v 1 0 0\n    v 1 1 0\n    v 0 1 0\n}\nfaces {\n    f 0 1 2 3 gradient=red\n}\n";
        var glad = Before.Replace("    v 0 1 0\n", "    v 0 1 0\n    v 0.5 0 0\n    v 0.5 1 0\n    v 0.4 0.5 0.2\n    v 0.6 0.5 0.2\n    v 0.5 0.6 0.2\n")
            .Replace("f 0 1 2 3 gradient=red", "f 0 4 5 3 gradient=red\n    f 4 1 2 5 gradient=red\n    f 6 7 8 gradient=red");
        var after = Before.Replace(" 0\n    v", " 0.5\n    v").Replace("v 0 1 0\n", "v 0 1 0.5\n");
        var made = MeshMerge.Carry(Before, glad, after, "face.mesh");
        Assert.Equal("", made.Why);
        Assert.Empty(made.Clashes);
        var mesh = MeshFile.Parse(made.Text!, "face.mesh");
        Assert.Equal(9, mesh.Vertices.Count);
        Assert.Equal([0.5f, 0.7f], mesh.Vertices.Select(v => v.Z).Distinct().Order());
    }

    [Fact]
    public void What_the_game_needs_of_a_mesh_and_it_lacks_is_said()
    {
        var name = Limb();
        var cfg = game.Write("art.cfg", $"""
            [needs {name}*]
            bones = LeftArm, Swing_*
            parts = skin, hat
            gradients = red*
            meshes = {"{name}"}_glad
            triangles = 10..20

            [needs {name}_glad]
            bones = LeftArm

            """);
        try
        {
            var answer = game.Call("check", name);
            Assert.Contains("(art.cfg [needs]): part hat; bone Swing_*; gradient red*; mesh " + name + "_glad; triangles 2 is not 10..20", answer.Text);
            Assert.NotEqual(0, answer.Code);
            game.Call("new", $"{name}_glad", $"from={name}", "picture=0");
            Assert.DoesNotContain("[needs]", game.Call("check", $"{name}_glad").Text);
            Assert.DoesNotContain("_glad", game.Call("check", name).Text);
            game.Write("art.cfg", $"[needs {name}]\nhats = 1\n");
            Assert.Contains("`hats` is none of parts, bones", game.Call("check", name).Text);
        }
        finally { System.IO.File.Delete(cfg); }
    }

    [Fact]
    public void One_face_without_a_twin_doesnt_stop_a_step_for_both_sides()
    {
        var name = Empty();
        Done(name, "tube along=0.5,0,0:0.5,1,0 rows=0.2,0.2 sides=6 to=post gradient=red both=on");
        Done(name, "delete faces:7");
        var (mesh, said) = Done(name, "extrude x>0 by=0.01 both=on");
        Assert.Contains("1 face without a twin on the other side, done on this one alone: faces:", said);
        Assert.True(mesh.FaceCount > 11);
    }

    [Fact]
    public void To_take_back_everything_where_there_is_nothing_stops_no_step()
    {
        var name = Limb();
        var answer = game.Call("edit", name, "undo=all", "picture=0", "do=colour all tone=0.2");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("1 face coloured", answer.Text);
        Done(name, "colour all tone=0.3");
        Assert.False(game.Call("edit", name, "undo=all", "picture=0").Failed);
        Assert.Contains("nothing to undo", game.Call("edit", name, "undo=all", "picture=0").Text);
    }

    // On a skin without planes it is no plane of its own, that would be lit as one flat thing.
    [Fact]
    public void A_cloth_on_a_skin_without_planes_is_shaded_as_the_skin_is()
    {
        var (mesh, _) = Done(Limb(""), "cloth all off=0.02 to=shirt gradient=red");
        Assert.Equal(["", ""], mesh.Faces.Select(f => f.Plane));
        Assert.Equal("shirt", mesh.Groups.Last(g => g.Faces.Count > 0).Part);
    }

    [Fact]
    public void What_a_shape_is_told_wrongly_is_answered_with_what_it_takes()
    {
        var name = Empty();
        Assert.Contains("0.1x0.08", Edit(name, "tube along=0,0,0:0,1,0 rows=0.1,fat to=x gradient=red").Text);
        Assert.Contains("only the first and the last row", Edit(name, "tube along=0,0,0:0,1,0 rows=0.1,0,0.1 to=x gradient=red").Text);
        Assert.Contains("no gradient", Edit(name, "tube along=0,0,0:0,1,0 rows=0.1,0.1 to=x gradient=rde").Text);
        Assert.Contains("less than off", Edit(Limb(), "cloth all off=0.01 edge=0.02 to=x").Text);
    }

    [Fact]
    public void A_mesh_begins_as_another_without_some_of_it()
    {
        var from = Limb();
        Done(from, "tube along=LeftArm,LeftForeArm rows=0.4,0.4,0.4 sides=6 to=sleeve gradient=red part=sleeve");
        game.Write($"assets/{from}.mesh.meta", "[mesh]\nyaw = 180\n\n[editor]\nposition = (1,2)\ncollection = meshes\n");
        var answer = game.Call("new", $"{from}_a,{from}_b", $"from={from}", "without=skin", "picture=0");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("left out 1 face of 13", answer.Text);
        var made = MeshFile.Load(System.IO.Path.Combine(game.Root, "assets", $"{from}_b.mesh"));
        Assert.Equal((12, 2, 18), (made.FaceCount, made.Bones.Count, made.Vertices.Count));
        var meta = System.IO.File.ReadAllText(System.IO.Path.Combine(game.Root, "assets", $"{from}_a.mesh.meta"));
        Assert.Contains("yaw = 180", meta);
        Assert.DoesNotContain("position", meta);
        Assert.Contains("already", game.Call("new", $"{from}_a", $"from={from}").Text);
        var wrong = game.Call("new", "none_such", $"from={from}", "without=hat,scarf");
        Assert.True(wrong.Failed);
        Assert.Contains("hat", wrong.Text);
        Assert.Contains("scarf", wrong.Text);
        Assert.Contains("open edges now", game.Call("new", $"{from}_c", $"from={from}", "without=plane:sleeve_1", "picture=0").Text);
    }
}
