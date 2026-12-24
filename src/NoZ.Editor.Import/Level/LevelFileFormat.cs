//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A .level in the canonical form (LevelFile.Write), and the proof that a rewrite into it changed
//  nothing but the formatting (docs/LevelFormat.md "Writing").
//
//    noz level format <level|folder>... [--check]   (the editor's executable; `editor level format`)
//        for a file a script or a hand wrote: FileFormatCommand says the rest.
//
//  SameContent compares what the reader makes of the two texts, object by object and in order,
//  since that is all an import sees. What the reader leaves out would be lost by the rewrite, so a
//  text with a comment or a diagnostic (an unknown property, a name used twice) is not the same.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public static class LevelFileFormat
{
    public const string Usage =
        "noz level format <level|folder>... [--check]\n" +
        "    every .level named (a folder: every .level under it) rewritten into the form the editor saves (LevelFile.Write),\n" +
        "    each only when its content is proved unchanged; --check writes nothing and exits 1 when one is not canonical";

    // The canonical text of `text`, or null when it is already canonical. Throws what Parse throws.
    public static string? Canonical(string text, string path)
    {
        var back = LevelFile.Parse(text, path).Write();
        return back == text ? null : back;
    }

    public static bool SameContent(string a, string b, string path, out string why)
    {
        if (KdlDocument.Parse(a, path).CommentLine is > 0 and var comment)
        {
            why = $"the comment in line {comment} would be lost";
            return false;
        }
        var x = LevelFile.Parse(a, path);
        var y = LevelFile.Parse(b, path);
        if (x.Diagnostics.Count + y.Diagnostics.Count > 0)
        {
            why = x.Diagnostics.Concat(y.Diagnostics).First().Message;
            return false;
        }
        var p = Lines(x).ToList();
        var q = Lines(y).ToList();
        for (var i = 0; i < Math.Min(p.Count, q.Count); i++)
        {
            if (p[i] == q[i]) continue;
            why = $"`{p[i]}` against `{q[i]}`";
            return false;
        }
        why = p.Count == q.Count ? "" : $"{p.Count} items against {q.Count}";
        return p.Count == q.Count;
    }

    // The level as read, one line an environment key or object, with everything the reader took
    // (-0 is 0: + 0).
    private static IEnumerable<string> Lines(LevelFile level)
    {
        yield return level.Environment == null ? "no environment" : "environment";
        foreach (var key in level.Environment ?? [])
            yield return $"{key.Name} {string.Join(' ', key.Args.Select(Value))}";
        foreach (var line in Lines(level.Objects, "")) yield return line;
    }

    private static IEnumerable<string> Lines(List<LevelObject> objects, string group)
    {
        foreach (var o in objects)
        {
            yield return $"{group}{o.Kind} {o.Name} asset={o.Asset} collide={o.Collide} kind={o.ClipKind} type={o.MarkerType} locked={o.Locked} " +
                FormattableString.Invariant($"position {o.Position + Vector3.Zero} yaw {o.Yaw + 0f} rotation {o.Rotation + Vector3.Zero} scale {o.Scale} size {o.Size} ") +
                FormattableString.Invariant($"color {o.Color} radius {o.Radius} intensity {o.Intensity} flicker {o.Flicker} ") +
                string.Join(' ', o.Props.Select(p => p.Name + "=" + Value(p.Value)));
            foreach (var line in Lines(o.Children ?? [], group + o.Name + "/")) yield return line;
        }
    }

    // A value with its kind: "7" the text is not 7 the number.
    private static string Value(KdlValue value) => $"{value.Kind}:{LevelFile.ValueText(value)}";

    public static int Run(string[] args) => FileFormatCommand.Run("level", LevelFile.Extension, Usage, args, Canonical, SameContent);
}
