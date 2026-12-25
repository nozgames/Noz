//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  look zebra dress=own,blue: the same mesh in the colours of another team, as the game changes them: art.cfg's
//
//      [dress blue]
//      red_* = blue_*              each gradient of the palette that begins so is drawn as the other of its name
//      gold = silver
//
//  and a named set of what a call asks for, so that everybody looks at the same pictures by one word, shots=card:
//
//      [shots card]
//      shots = front; left; back; front34 close=Head; front 12m
//      dress = own, blue           any other entry of `look`; what the call says itself goes first
//

using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class Dress
{
    public static readonly Param Param = new("dress", ParamKind.List, "in the colours of another team or season, one after the other: names of art.cfg [dress <name>], `own` as it is: `dress=own,blue`");

    // Which gradient is drawn as which; null: as it is.
    public static Func<string, string>? Of(Game game, string name)
    {
        if (name == "own") return null;
        var section = "dress " + name;
        var rules = game.Art.GetGroups().Contains(section) ? game.Art.GetKeys(section).Select(k => (From: k.Trim(), To: game.Art.GetString(section, k, "").Trim())).ToArray() : [];
        if (rules.Length == 0) throw new ArtException($"dress: art.cfg has no [dress {name}], a line a gradient: `red_* = blue_*`; it has {(Names(game, "dress ") is { Length: > 0 } has ? has : "none")}");
        return gradient =>
        {
            foreach (var (from, to) in rules)
                if (from == gradient) return to;
                else if (from.EndsWith('*') && gradient.StartsWith(from[..^1], StringComparison.Ordinal)) return to.TrimEnd('*') + (to.EndsWith('*') ? gradient[(from.Length - 1)..] : "");
            return gradient;
        };
    }

    public static string Names(Game game, string kind) => string.Join(", ", game.Art.GetGroups().Where(g => g.StartsWith(kind, StringComparison.Ordinal)).Select(g => g[kind.Length..]));

    // The surfaces with their palette's other gradients: where a vertex has its colour from is moved, nothing else.
    public static List<Surface> In(List<Surface> surfaces, Func<string, string> to, Func<string, MeshPalette?> palette) => [.. surfaces.Select(s =>
    {
        if (s.Texture.Length == 0 || palette(Path.GetFileNameWithoutExtension(s.Texture)) is not { } its) return s;
        var vertices = (MeshVertex3D[])s.Vertices.Clone();
        for (var i = 0; i < vertices.Length; i++)
        {
            var v = vertices[i];
            if (!its.TryGetGradient(v.TexCoord0, out var gradient, out var tone) || to(gradient) is not { } other || other == gradient) continue;
            if (!its.TryGetUv(other, tone, out var uv)) throw new ArtException($"dress: the palette has no `{other}` for `{gradient}`");
            vertices[i] = new MeshVertex3D(v.Position, v.Normal, v.Tangent, uv, v.Color0, v.TexCoord1, v.TexCoord2, v.EmissionStrength);
        }
        return s with { Vertices = vertices };
    })];

    // A named set's entries under the call's own.
    public static Args Named(Game game, Call call, Args args)
    {
        if (args.Text("shots") is not { Length: > 0 } name) return args;
        var section = "shots " + name.Trim();
        if (!game.Art.GetGroups().Contains(section)) return args;
        foreach (var key in game.Art.GetKeys(section))
        {
            if (!call.Params.Any(p => p.Name == key)) throw new ArtException($"art.cfg [{section}]: {call.Name} has no `{key}`");
            if (key == "shots" || !args.Has(key)) args = args.With(key, game.Art.GetString(section, key, ""));
        }
        return args.Text("shots") == name ? throw new ArtException($"art.cfg [{section}] has no `shots`") : args;
    }
}
