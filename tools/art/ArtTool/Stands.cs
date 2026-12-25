//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  stands: whether something stands out where it is, from a running game's own pictures of one still moment
//  (NoZ.Diagnostics, StandOut). The game takes them; what is good enough is the game's to say.
//

using System.Globalization;
using System.Text;
using NoZ.Diagnostics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace NoZ.Art;

public static class Stands
{
    public static readonly Call Call = new("stands",
        "Whether things stand out where they are, from pictures the game took of one still moment (time held, no HUD, all from the same place and of one size): as it is, without the things, and once for each thing with that one painted a plain colour it doesn't have. stand: how well it stands off its ground, its size left out, for everybody's eyes, in lightness alone and to red-green blind eyes; lost: how much of its outline can't be told from the ground; pull: what draws the eye to it. `against` names what must not be louder than the things. Without `bare` only pull and detail are told. The game's own limits stand in art.cfg, `[stands]`.",
        [
            new("with", ParamKind.Text, "the picture as the player sees it", Main: true, Needed: true),
            new("bare", ParamKind.Text, "the same without the things: `stand` and `lost` need it"),
            new("painted", ParamKind.List, "a picture for each thing: the first one with that thing painted", Needed: true),
            new("whole", ParamKind.List, "for each of `painted`, in its order: that thing painted with nothing before it. One of which less than half is seen is not judged; without it each is taken as wholly seen"),
            new("nothing", ParamKind.Text, "what `whole` is held against, if that isn't the first picture: taken as they were, with none of the things"),
            new("against", ParamKind.List, "the same for what must not draw the eye more than the things do: a picture for each kind, all of the kind painted. Its mean pull counts"),
            new("loudest", ParamKind.List, "as `against`, for what is thin or patchy, a rim or a grid: what counts is the pull its loudest part begins at (`part`)"),
            new("part", ParamKind.Number, "the percent of a kind's pixels that are quieter than its loudest part (default 75)"),
            new("colour", ParamKind.Number, "what colour weighs against lightness (default 2; 1 is plain OKLab). Every limit is for one weight"),
            new("fill", ParamKind.Number, "the share of its height squared that a thing fills: 0.32 (the default) a standing figure, 0.785 a ball"),
            new("least", ParamKind.Number, "the game's limit: a `stand` under it fails, everybody's and red-green blind eyes'"),
            new("lost", ParamKind.Number, "the game's limit: more percent of the outline lost than this fails"),
            new("ahead", ParamKind.Number, "the game's limit: the least a thing's `pull` has to be of the strongest of `against`, 1.5 for half as much again"),
            new("picture", ParamKind.Flag, "what draws the eye, from blue over red to yellow, under the picture itself"),
        ], Run);

    private static Answer Run(Studio studio, Args args)
    {
        CapturedFrame Read(string file)
        {
            var path = Path.GetFullPath(file, args.From);
            if (!File.Exists(path)) throw new ArtException($"no picture {path}");
            using var image = Image.Load<Rgba32>(path);
            var pixels = new byte[image.Width * image.Height * 4];
            image.CopyPixelDataTo(pixels);
            return new CapturedFrame(image.Width, image.Height, pixels);
        }
        var with = Read(args.Text("with")!);
        CapturedFrame Same(string file)
        {
            var picture = Read(file);
            return (picture.Width, picture.Height) == (with.Width, with.Height) ? picture
                : throw new ArtException($"{file} is {picture.Width} x {picture.Height}, the first picture {with.Width} x {with.Height}: all have to be of one size, from one place");
        }
        var art = studio.Game.Art;
        float? Number(string name)
        {
            if (args.Number(name) is { } given) return given;
            var said = art.GetFloat("stands", name, float.NaN);
            return float.IsNaN(said) ? null : said;
        }
        var bare = args.Text("bare") is { } without ? Same(without) : null;
        (string Name, bool[] Pixels)[] Of(string param) => [.. args.List(param).Select(f => (Path.GetFileNameWithoutExtension(f), StandOut.Painted(Same(f), with)))];
        if (bare == null && (args.Number("least") ?? args.Number("lost")) != null) throw new ArtException("least and lost are held against the ground without the things: bare=<picture>");
        var whole = args.List("whole");
        var things = Of("painted");
        if (whole.Length > 0 && whole.Length != things.Length) throw new ArtException($"whole: {whole.Length} pictures for {things.Length} things");
        var nothing = args.Text("nothing") is { } empty ? Same(empty) : with;
        var ask = new Ask
        {
            Whole = whole.Length == 0 ? null : [.. whole.Select(f => StandOut.Painted(Same(f), nothing))],
            Against = Of("against"), Loudest = Of("loudest"),
            Fill = Number("fill") ?? 0.32f, Colour = Number("colour") ?? EyePixels.Colour, Part = Number("part") ?? 75f,
            Least = Number("least"), Lost = Number("lost"), Ahead = Number("ahead"),
        };
        var answer = new Answer();
        (answer.Text, answer.Failed) = Tell(with, bare, things, ask);
        if (args.Flag("picture")) answer.Pictures.Add(Draw(studio, with, ask.Colour, Path.GetFileNameWithoutExtension(args.Text("with")!)));
        return answer;
    }

    public sealed class Ask
    {
        public bool[][]? Whole;                                     // of each thing
        public (string Name, bool[] Pixels)[] Against = [], Loudest = [];
        public float Fill = 0.32f, Colour = EyePixels.Colour, Part = 75f;
        public float? Least, Lost, Ahead;
    }

    public static (string Text, bool Failed) Tell(CapturedFrame with, CapturedFrame? bare, (string Name, bool[] Pixels)[] things, Ask ask)
    {
        var (least, lost, ahead) = (ask.Least, ask.Lost, ask.Ahead);
        // A limit that nothing is held to would pass.
        if (bare == null) (least, lost) = (null, null);
        var o = new StringBuilder();
        void Line(FormattableString s) => o.Append(s.ToString(CultureInfo.InvariantCulture)).Append('\n');
        var faults = new List<string>();
        var judged = new List<(string Name, StandOutNumbers N)>();
        Line($"{"",-20}{"stand",7}{"grey",7}{"blind",7}{"lost",7}{"pull",7}{"detail",8}   seen, size, where");
        for (var t = 0; t < things.Length; t++)
        {
            var (name, pixels) = things[t];
            var others = new bool[pixels.Length];
            foreach (var other in things)
                if (other.Pixels != pixels)
                    for (var i = 0; i < others.Length; i++) others[i] |= other.Pixels[i];
            var n = StandOut.Measure(with, bare, new StandOutThing { Pixels = pixels, Others = others, Fill = ask.Fill, Colour = ask.Colour, Whole = ask.Whole?[t] });
            if (n.Skipped != null) { Line($"{name,-20} not judged: {n.Skipped}"); continue; }
            judged.Add((name, n));
            if (bare == null) Line($"{name,-20}{"",28}{n.Pull,7:0.0}{n.Detail,8:0.00}   {n.Seen * 100:0}% seen, {n.Size:0} px high at {n.Box.X + n.Box.Width / 2},{n.Box.Y + n.Box.Height / 2}");
            else Line($"{name,-20}{n.Stand,7:0.00}{n.StandGrey,7:0.00}{n.StandRedGreen,7:0.00}{n.Lost,6:0}%{n.Pull,7:0.0}{n.Detail,8:0.00}   {n.Seen * 100:0}% seen, {n.Size:0} px high at {n.Box.X + n.Box.Width / 2},{n.Box.Y + n.Box.Height / 2}");
            if (n.Stand < least) faults.Add(FormattableString.Invariant($"{name}: stands off its ground by {n.Stand:0.00}, at least {least:0.##} is wanted"));
            if (n.StandRedGreen < least && n.Stand >= least) faults.Add(FormattableString.Invariant($"{name}: to red-green blind eyes only {n.StandRedGreen:0.00}, at least {least:0.##} is wanted"));
            if (n.Lost > lost) faults.Add(FormattableString.Invariant($"{name}: {n.Lost:0}% of its outline is lost, at most {lost:0.##}% may be"));
        }
        var rivals = new List<(string Name, float Pull)>();
        foreach (var ((name, pixels), byPart) in ask.Against.Select(a => (a, false)).Concat(ask.Loudest.Select(a => (a, true))))
        {
            var (pull, detail, loud) = StandOut.Draws(with, pixels, ask.Colour, ask.Part / 100f);
            if (pull <= 0f) { Line($"{name,-20} not in the picture"); continue; }
            rivals.Add((name, byPart ? loud : pull));
            Line($"{name,-20}{"",28}{pull,7:0.0}{detail,8:0.00}   against them{(byPart ? " by" : ";")} its loudest part, from {loud:0.0}");
        }
        if (judged.Count > 0 && rivals.Count > 0)
        {
            var (weakest, rival) = (judged.MinBy(j => j.N.Pull), rivals.MaxBy(r => r.Pull));
            var share = weakest.N.Pull / rival.Pull;
            Line($"the weakest, {weakest.Name}, draws the eye {share:0.00} times as much as {rival.Name}{(share < 1f ? ": that is louder" : "")}");
            if (share < ahead) faults.Add(FormattableString.Invariant($"{weakest.Name}: {share:0.00} times the pull of {rival.Name}, at least {ahead:0.##} is wanted"));
        }
        else if (ahead != null) Line($"ahead: not judged, {(judged.Count == 0 ? "no thing" : "no rival")} to hold");
        if (bare == null) Line($"stand and lost: not judged, they need bare=");
        if (judged.Count == 0) faults.Add("nothing could be judged");
        var limited = least != null || lost != null || ahead != null;
        o.Insert(0, faults.Count > 0 ? "FAIL\n" + string.Concat(faults.Select(f => "  " + f + "\n")) : limited ? "PASS\n" : "no limit given: numbers only\n");
        return (o.ToString().TrimEnd(), faults.Count > 0);
    }

    private static string Draw(Studio studio, CapturedFrame with, float colour, string name)
    {
        float[][] stops = [[24, 28, 48], [60, 50, 130], [190, 50, 80], [250, 150, 40], [255, 245, 170]];
        int w = with.Width, h = with.Height;
        var pull = StandOut.Pull(EyePixels.Lab(with, new RectInt(0, 0, w, h), colour: colour), h / 1080.0).Colour;
        using var image = new Image<Rgba32>(w, 2 * h);
        for (var i = 0; i < w * h; i++)
        {
            var (r, g, b) = (with.Pixels[i * 4], with.Pixels[i * 4 + 1], with.Pixels[i * 4 + 2]);
            image[i % w, i / w] = new Rgba32(r, g, b);
            var k = Math.Clamp(pull[i] / 20f, 0f, 1f) * 3.999f;
            var (s, grey) = ((int)k, (r + g + b) / 3f);
            byte Mix(int c) => (byte)(0.75f * (stops[s][c] + (stops[s + 1][c] - stops[s][c]) * (k - s)) + 0.25f * grey);
            image[i % w, h + i / w] = new Rgba32(Mix(0), Mix(1), Mix(2));
        }
        var folder = Path.Combine(studio.Game.Work, "pictures");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"{name}_pull.png");
        image.SaveAsPng(path);
        return path;
    }
}
