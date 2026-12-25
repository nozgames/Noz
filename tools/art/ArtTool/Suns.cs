//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  look suns=8: the same picture with the sun from so many sides, all round it, in the light and the shadows
//  of the level. A shadow that is wrong on a face shows only from some of them. It is the thing that is turned
//  in its place, its camera with it: the sun stays as high as the level has it.
//

namespace NoZ.Art;

public static class Suns
{
    public static readonly Param Param = new("suns", ParamKind.Number, "with the sun from so many sides in turn, 8: from ahead, then all round, with the level's shadows: head and body from ahead, or what `close`, `view`, `shots` or `clip=run:4` ask for");

    private const int Most = 20;
    private static readonly string[] Sides = ["front", "front left", "left", "back left", "back", "back right", "right", "front right"];

    public const string Words = "suns: named by the side of the mesh the sun is on, its own left and right";

    // Degrees as a view's: 0 ahead of it, 90 on its left.
    public static string Called(float side) => "sun " + (side % 45f == 0f ? Sides[(int)(side / 45f) % 8] : FormattableString.Invariant($"{side:0.#}"));

    // Each of these from every side; none asked for: its head, where it has one, and all of it.
    public static Ask[] Of(Args args, Ask[] asks, string head)
    {
        if (args.Number(Param.Name) is not { } wanted) return asks;
        if (wanted is < 1f or > Most || wanted != MathF.Round(wanted)) throw new ArtException($"suns: how many sides, 1 to {Most}");
        foreach (var other in new[] { "leaks", "sheet", "bend", "film", "each", "neighbour" }) if (args.Has(other)) throw new ArtException($"`{other}` does not go with `suns`");
        if (args.Text("light") == Places.Studio) throw new ArtException("`suns` shows shadows, and light=plain has none: a level's name, or none for the usual one");
        if (asks.Length == 0)
        {
            if (args.List("clip").Length > 0) throw new ArtException("`suns` is of single moments: the clip with its frame, clip=run:4");
            if (args.Has("frame")) throw new ArtException("`frame` needs a `clip`");
            string[] close = args.Text("close") is { Length: > 0 } one ? [one] : head.Length > 0 ? [head, ""] : [""];
            asks = [.. close.SelectMany(c => Stage.ViewsOf(args, "front").Select(v => new Ask(v, "", 0f, c)))];
        }
        return [.. asks.SelectMany(a => Enumerable.Range(0, (int)wanted).Select(i => a with { Sun = i * 360f / wanted }))];
    }
}
