//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Effects: a burst made here, before a box, seen as a game's camera sees it.
//

using NoZ;
using NoZ.Art;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace ArtTool.Tests;

public sealed class EffectTests : IClassFixture<TestGame>
{
    private readonly TestGame _game;

    public EffectTests(TestGame game)
    {
        _game = game;
        game.Write("art.cfg", """
            [look]
            level = field
            front = -z

            [vfx]
            seen = 10, 30/40
            fov = 60
            ground = #406040
            owner = box

            [vfx pop*]
            at = 0,1,1.5
            """);
        game.Write("assets/field.level", "version 1\nenvironment {\n    glow 1\n    sun_intensity 0.5\n}\n");
    }

    // One flat diamond that stands and shrinks at last.
    private static string Pop(float size, float life) => FormattableString.Invariant($$"""
        version 1
        emitter "pop" { looping #false; duration 0.1; startLifetime {{life}}; startSpeed 0; startSize {{size}}; startColor "#FFC040"
          emission { rateOverTime 0; burst { time 0; count 1 } } shape { enabled #false }
          sizeOverLifetime { size curve { key 0 1; key 0.8 1; key 1 0 } } renderer { silhouette octagon } }
        """);

    private Answer Call(string name, params string[] words) => _game.Call(name, words);

    private static int Gone(string line) => int.Parse(System.Text.RegularExpressions.Regex.Match(line, "gone after (\\d+) ms").Groups[1].Value);

    [PictureFact]
    public void An_effect_is_seen_from_each_place_and_measured_against_its_owner()
    {
        _game.Write("assets/pop.vfx3d", Pop(1f, 0.5f));
        var answer = Call("look", "pop");
        Assert.False(answer.Failed, answer.Text);
        var lines = answer.Text.Split('\n');
        Assert.StartsWith("10 m: largest 0.", lines[0]);
        Assert.StartsWith("30 m: largest 0.", lines[1]);
        Assert.Contains("x its owner", lines[0]);
        Assert.InRange(Gone(lines[0]), 420, 520);
        using var sheet = Image.Load<Rgba32>(Assert.Single(answer.Pictures));
        Assert.InRange(sheet.Width, 1000, 1570);
        var (yellow, ground) = (0, 0);
        for (var y = 0; y < sheet.Height; y++)
            for (var x = 0; x < sheet.Width; x++)
            {
                var p = sheet[x, y];
                if (p.R > 200 && p.G > 140 && p.B < 150) yellow++;
                if (p.G > p.R + 15 && p.G > p.B + 15) ground++;
            }
        Assert.True(yellow > 5000 && ground > 50000, $"{yellow} of the effect, {ground} of the ground");
        // Every time the same picture.
        Assert.Equal(File.ReadAllBytes(answer.Pictures[0]), File.ReadAllBytes(Call("look", "pop").Pictures[0]));
    }

    // An even shape has the area of as many sides, whatever the seed: the shader has the number.
    [PictureFact]
    public void A_round_shape_is_as_round_as_its_sides()
    {
        float Covers(string name, string renderer)
        {
            _game.Write($"assets/{name}.vfx3d", Pop(1.6f, 0.5f).Replace("silhouette octagon", renderer));
            var text = Call("look", name, "seen=10").Text;
            return float.Parse(System.Text.RegularExpressions.Regex.Match(text, @"\(([\d.]+) % of the picture\)").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        }
        var circle = Covers("pop_circle", "silhouette round; sides 64");
        Assert.InRange(circle / Covers("pop_eight", "silhouette round; sides 8"), 1.07f, 1.15f);        // 3.14 to 2.83
        Assert.InRange(circle / Covers("pop_four", "silhouette round; sides 4"), 1.45f, 1.7f);          // 3.14 to 2
        Assert.InRange(Covers("pop_ring", "silhouette round; sides 64; hollow 0.5") / circle, 0.68f, 0.82f);
    }

    [PictureFact]
    public void Smaller_and_shorter_is_clearly_weaker_and_the_other_way_stronger()
    {
        _game.Write("assets/pop_shot.vfx3d", Pop(1f, 0.6f));
        _game.Git("add", ".");
        _game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "a shot");
        Assert.Contains("no difference to HEAD", Call("compare", "pop_shot").Text);
        _game.Write("assets/pop_shot.vfx3d", Pop(0.6f, 0.2f));
        var weaker = Call("compare", "pop_shot");
        Assert.True(weaker.Text.Split("clearly weaker").Length == 3, weaker.Text);
        Assert.Single(weaker.Pictures);
        Assert.Contains("clearly stronger", Call("compare", "pop_shot@HEAD", "with=pop_shot@file", "seen=10", "words=1").Text);
        _game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-am", "a weaker shot");
        Assert.Contains("clearly weaker", Call("compare", "pop_shot@HEAD", "with=HEAD~1", "seen=10", "words=1").Text);
        Assert.Contains("git has no pop_shot.vfx3d at `HEAD~2`: it did not exist then", Call("compare", "pop_shot@HEAD", "with=HEAD~2").Text);
        _game.Write("assets/pop_shot.vfx3d", Pop(1f, 0.6f));
        _game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-am", "the shot again");
        _game.Write("assets/pop_shot.vfx3d", Pop(1.05f, 0.6f));
        Assert.Contains("about as strong", Call("compare", "pop_shot", "seen=10", "words=1").Text);
        _game.Write("assets/pop_shot.vfx3d", Pop(0.6f, 2f));
        Assert.Contains("more in one, less in another", Call("compare", "pop_shot", "seen=10", "words=1").Text);
    }

    [PictureFact]
    public void What_is_born_by_its_way_needs_one()
    {
        _game.Write("assets/trail.vfx3d", """
            version 1
            emitter "puff" { looping #true; duration 1; startLifetime 0.3; startSpeed 0; simulationSpace world; startSize 0.5
              emission { rateOverTime 0; rateOverDistance 3 } shape { enabled #false } renderer { silhouette octagon } }
            """);
        var still = Call("look", "trail", "seen=10");
        Assert.Contains("nothing of it is seen", still.Text);
        Assert.Contains("travel=", still.Text);
        var moving = Call("look", "trail", "seen=10", "travel=8,0.4", "up=1,0,0", "at=-2,1,1").Text;
        Assert.InRange(Gone(moving), 580, 740);

        // Its owner goes along, over a ground in stripes: what is measured is the effect, not the ground that goes by.
        var stripes = new System.Text.StringBuilder("version 1\npalette paint\nvertices {\n");
        for (var i = 0; i <= 40; i++) stripes.Append(FormattableString.Invariant($"    v -20 0 {i - 20}\n    v 20 0 {i - 20}\n"));
        stripes.Append("}\nfaces part=ground {\n");
        for (var i = 0; i < 40; i++) stripes.Append($"    f {2 * i} {2 * i + 2} {2 * i + 3} {2 * i + 1} gradient={(i % 2 == 0 ? "green" : "red")}\n");
        _game.Write("assets/stripes.mesh", stripes.Append("}\n").ToString());
        var along = Call("look", "trail", "seen=10/20/-80", "owner=box", "at=0,0.5,-1", "travel=0,0,8,0.4,owner", "ground=stripes").Text;
        Assert.InRange(Gone(along), 580, 740);
        var plain = Call("look", "trail", "seen=10/20/-80", "owner=box", "at=0,0.5,-1", "travel=0,0,8,0.4,owner").Text;
        static float Largest(string text) => float.Parse(System.Text.RegularExpressions.Regex.Match(text, @"largest ([\d.]+) x its owner").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        Assert.True(Largest(along) / Largest(plain) is > 0.8f and < 1.25f, along + "\n" + plain);
    }

    // One file soft and hard: a row for each strength, each measured by itself.
    [PictureFact]
    public void An_effect_is_seen_at_the_strength_it_is_played_with()
    {
        static float Largest(string line) => float.Parse(System.Text.RegularExpressions.Regex.Match(line, @"largest ([\d.]+) x its owner").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        _game.Write("assets/pop_by.vfx3d", Pop(1f, 0.5f).Replace("startSize 1", "startSize byStrength 0.4 .. 1.2"));
        var both = Call("look", "pop_by", "strength=0,1", "seen=10");
        Assert.False(both.Failed, both.Text);
        var lines = both.Text.Split('\n');
        Assert.StartsWith("pop_by at strength 0, 10 m: ", lines[0]);
        Assert.StartsWith("pop_by at strength 1, 10 m: ", lines[1]);
        Assert.InRange(Largest(lines[1]) / Largest(lines[0]), 7.5f, 9.5f);       // an area: three times as wide
        var unsaid = Call("look", "pop_by", "seen=10").Text;
        Assert.Equal(Largest(lines[1]), Largest(unsaid));
        Assert.Contains("strength=0,1 shows both ends", unsaid);
        Assert.InRange(Largest(Call("look", "pop_by", "strength=0.5", "seen=10").Text), Largest(lines[0]) * 1.5f, Largest(lines[1]) * 0.8f);
        _game.Write("assets/pop.vfx3d", Pop(1f, 0.5f));
        Assert.Contains("nothing in it goes by the strength", Call("look", "pop", "strength=0.5", "seen=10").Text);
        Assert.Contains("is not 0 to 1", Call("look", "pop_by", "strength=2").Text);
    }

    [PictureFact]
    public void What_is_wrong_is_said()
    {
        _game.Write("assets/bad.vfx3d", "version 1\nemitter \"x\" { looping 3 }\n");
        Assert.Contains("line 2", Call("look", "bad").Text);
        Assert.True(Call("look", "pop", "box").Failed);
        _game.Write("assets/pop.vfx3d", Pop(1f, 0.5f));
        _game.Write("assets/dark.level", "version 1\ngroup empty {\n}\n");
        Assert.Contains("dark.level has no `environment`", Call("look", "pop", "seen=10", "light=dark").Text);
        _game.Write("assets/inside.vfx3d", Pop(0.3f, 0.2f));
        Assert.Contains("hides it", Call("look", "inside").Text);
        Assert.Contains("own view: largest", Call("look", "pop", "seen=own").Text);
    }

    // `at` and `up` count from its owner's front, wherever the game's things look.
    [PictureFact]
    public void The_owner_stands_with_its_front_ahead()
    {
        _game.Write("assets/long_tail.mesh", TestGame.Box().Replace(" 0.5\n", " 2\n"));
        _game.Write("assets/pop.vfx3d", Pop(1f, 0.5f));
        var owner = _game.Studio.Effect("pop", new Args(new() { ["owner"] = "long_tail" }, _game.Root)).Setting.Owner;
        var z = Stage.PointsOf(owner).Select(p => p.Z).ToArray();
        Assert.Equal((-2f, 0.5f), (MathF.Round(z.Min(), 3), MathF.Round(z.Max(), 3)));
    }

    // An effect that its owner carries plays where the mesh has it, turned and sized; the call goes before that, art.cfg after.
    [Fact]
    public void An_effect_is_where_its_owner_has_it()
    {
        _game.Write("assets/pop.vfx3d", Pop(1f, 0.5f));
        _game.Write("assets/other.vfx3d", Pop(1f, 0.5f));
        _game.Write("assets/lamp.mesh", TestGame.Box() + "effects {\n    effect hum \"other.vfx3d\"\n    effect glow \"pop.vfx3d\" { position 0.2 1.5 -0.4; rotation 90 0 0; scale 0.5 }\n}\n");
        _game.Write("assets/figure.mesh", TestGame.Rigged().Replace("clips {", "effects {\n    effect breath \"pop.vfx3d\" bone=Head auto=#false { position 0 0.25 0 }\n}\nclips {"));
        Setting Of(string effect, params (string Key, string Value)[] said)
        {
            var args = new System.Text.Json.Nodes.JsonObject();
            foreach (var (key, value) in said) args[key] = value;
            return _game.Studio.Effect(effect, new Args(args, _game.Root)).Setting;
        }
        static void Near(System.Numerics.Vector3 expected, System.Numerics.Vector3 found) => Assert.True(System.Numerics.Vector3.Distance(expected, found) < 1e-4f, $"{found}, not {expected}");

        // This game's things look along -Z: what is at -0.4 in the file is ahead.
        var lamp = Of("pop", ("owner", "lamp"));
        Assert.True(lamp.Placed);
        Assert.Contains(lamp.Notes, n => n.Contains("`glow`") && n.Contains("size 0.5"));
        var place = lamp.Place(0f);
        Near(new(-0.2f, 1.5f, 0.4f), place.Translation);
        Near(new(0f, 0f, -0.5f), new(place.M21, place.M22, place.M23));
        Near(new(-0.5f, 0f, 0f), new(place.M11, place.M12, place.M13));

        var moved = Of("pop", ("owner", "lamp"), ("at", "1,2,3")).Place(0f);
        Near(new(1f, 2f, 3f), moved.Translation);
        Near(new(0f, 0f, -0.5f), new(moved.M21, moved.M22, moved.M23));
        Near(new(0f, 0.5f, 0f), Of("pop", ("owner", "lamp"), ("up", "0,1,0")).Place(0f) is var up ? new(up.M21, up.M22, up.M23) : default);
        var round = Of("pop", ("owner", "lamp"), ("turn", "180")).Place(0f);
        Near(new(0.5f, 0f, 0f), new(round.M11, round.M12, round.M13));

        // On a bone, the head's 1 m up. One the owner doesn't have: as art.cfg says.
        Near(new(0f, 1.25f, 0f), Of("pop", ("owner", "figure")).Place(0f).Translation);
        Near(new(0f, 1f, 1.5f), Of("pop").Place(0f).Translation);
    }

    // A part of the picture is that part of the whole one: every pixel of it, its glow too.
    [PictureFact]
    public void A_part_is_as_it_is_in_the_whole()
    {
        _game.Write("assets/pop.vfx3d", Pop(1f, 0.5f).Replace("startColor \"#FFC040\"", "startColor 3 2 1"));
        var effect = _game.Studio.Effect("pop", new Args([], _game.Root));
        var view = effect.Setting.ViewOf(effect.Setting.From[0]);
        var moment = effect.At(0.1f, "");
        var crop = new RectInt(800, 400, 400, 300);
        Shot Of(GameView v) => new() { Surfaces = moment.Surfaces, Game = v, Width = v.Crop.Width, Height = v.Crop.Height, Effect = moment.Effect };
        var (whole, part) = (Of(view), Of(view.Of(crop, 1f)));
        whole.Raw = true;
        new Photographer(_game.Studio.Host, _game.Studio.Game).Take([whole, part]);
        var (apart, lit) = (0, 0);
        for (var y = 0; y < crop.Height; y++)
            for (var x = 0; x < crop.Width; x++)
            {
                var i = ((y + crop.Y) * view.Width + x + crop.X) * 4;
                var p = part.Image![x, y];
                if (Math.Abs(p.R - whole.Pixels[i]) + Math.Abs(p.G - whole.Pixels[i + 1]) + Math.Abs(p.B - whole.Pixels[i + 2]) > 24) apart++;
                if (p.R > 200 && p.G > 200) lit++;
            }
        Assert.True(lit > 1000, $"{lit} lit");
        Assert.True(apart < crop.Width * crop.Height / 50, $"{apart} pixels differ");
    }

    [Fact]
    public void A_place_has_its_own_lens_and_an_effect_its_way_and_turn()
    {
        _game.Write("assets/pop.vfx3d", Pop(1f, 0.5f));
        Setting Of(params (string Key, string Value)[] said)
        {
            var args = new System.Text.Json.Nodes.JsonObject();
            foreach (var (key, value) in said) args[key] = value;
            return _game.Studio.Effect("pop", new Args(args, _game.Root)).Setting;
        }
        var seen = Of(("seen", "own fov 46, 66/64 fov 34, 12"));
        Assert.Equal([46f, 34f, 60f], seen.From.Select(seen.FovOf));
        Assert.Equal((66f, 64f), (seen.From[1].Distance, seen.From[1].Pitch));
        Assert.Throws<ArtException>(() => Of(("seen", "12 fov wide")));

        var up = Of(("at", "0,1,0"), ("travel", "8,0.5"));
        Assert.Equal(new System.Numerics.Vector3(0f, 3f, 0f), up.Place(0.25f).Translation);
        Assert.Equal(new System.Numerics.Vector3(0f, 5f, 0f), up.Place(9f).Translation);
        // Sideways to where its spray goes.
        var side = Of(("at", "0,1,0"), ("up", "0,0,-1"), ("travel", "4,0,0,0.5"));
        Assert.Equal(new System.Numerics.Vector3(2f, 1f, 0f), side.Place(1f).Translation);
        Assert.Equal(-1f, side.Place(0f).M23, 5);
        Assert.Throws<ArtException>(() => Of(("travel", "1,2,3,4,5")));

        // Alone, or its owner and the camera with it, so far and no further.
        Assert.Equal(side.ViewOf(side.From[0]).Eye, side.ViewOf(side.From[0], 1f).Eye);
        var both = Of(("owner", "box"), ("seen", "own, 12"), ("travel", "0,0,4,0.5,owner"));
        Assert.Equal(new System.Numerics.Vector3(0f, 0f, 2f), both.Place(1f).Translation - both.Place(0f).Translation);
        foreach (var from in both.From) Assert.Equal(2f, both.ViewOf(from, 1f).Eye.Z - both.ViewOf(from).Eye.Z, 4);
        Assert.Equal(both.Owner[0].Vertices[0].Position.Z + 1f, both.OwnerAt(0.25f)[0].Vertices[0].Position.Z, 4);
        Assert.Throws<ArtException>(() => Of(("travel", "owner")));

        // One made with its front at -Z, on an owner whose front is +Z.
        var made = System.Numerics.Vector3.TransformNormal(-System.Numerics.Vector3.UnitZ, Of(("turn", "180")).Place(0f));
        Assert.Equal(1f, made.Z, 5);
        Assert.Equal(1f, System.Numerics.Vector3.TransformNormal(System.Numerics.Vector3.UnitZ, Of().Place(0f)).Z, 5);
        // To its left, as a thing turns: 90 is +X.
        Assert.Equal(1f, System.Numerics.Vector3.TransformNormal(System.Numerics.Vector3.UnitZ, Of(("turn", "90")).Place(0f)).X, 5);
    }
}
