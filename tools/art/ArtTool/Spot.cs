//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What is asked for and isn't there, in a look: the rest is drawn, and this one named. A place where no face lies is a place
//  all the same: near:0.2,1.4,0,0.1 is shown as large as it says, with what is seen there.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class Spot
{
    // The place that is meant, when `close` is nothing but one: near:x,y,z[,r].
    public static (Vector3 At, float Reach)? Of(string? close)
    {
        if (close?.Trim() is not { Length: > 0 } text || text.Contains(' ')) return null;
        text = Choice.Spelt(text);
        if (!text.StartsWith("near:", StringComparison.OrdinalIgnoreCase)) return null;
        var parts = text[5..].Split(',');
        var numbers = new float[parts.Length];
        for (var i = 0; i < parts.Length; i++) if (!Text.Number(parts[i], out numbers[i])) return null;
        return numbers.Length is 3 or 4 ? (new Vector3(numbers[0], numbers[1], numbers[2]), numbers.Length == 4 && numbers[3] > 0f ? numbers[3] : 0.05f) : null;
    }

    // The faces `close` names; null: it names a place, and none lies there.
    public static Choice? Faces(MeshWhole whole, string close)
    {
        try { return new Choice(whole, close); }
        catch (ArtException) when (Of(close) != null) { return null; }
    }

    public static Vector3[] Corners(string close)
    {
        var (at, reach) = Of(close)!.Value;
        return [.. Enumerable.Range(0, 8).Select(i => at + new Vector3((i & 1) == 0 ? -reach : reach, (i & 2) == 0 ? -reach : reach, (i & 4) == 0 ? -reach : reach))];
    }

    // The shots whose place lies behind something else, by its points: `right close=bone:LeftHand` shows the hip.
    public static string Hidden(Ask[] asks, IReadOnlyList<Ask.Row> rows, Args args)
    {
        if (args.Flag("alone")) return "";
        var told = new List<string>();
        foreach (var ask in asks.Where(a => a.Close.Length > 0 && a.Far <= 0f))
            foreach (var row in rows)
            {
                var moment = row.At(ask);
                if (moment.Points.Length == 0) continue;
                var toEye = new Stage { Lanes = [new Lane(row.Name, row.Yaw, [moment])], Views = [ask.View] }.From(ask.View).From[0].ToEye;
                var (corners, order, faces) = (new List<Vector3>(), new List<int>(), new List<int>());
                foreach (var (face, a, b, c) in Surface.Triangles(moment.Surfaces))
                {
                    foreach (var p in new[] { a.Position, b.Position, c.Position }) { order.Add(corners.Count); corners.Add(p); }
                    faces.Add(face);
                }
                var tree = new MeshRayTree(corners, order, faces);
                var middle = moment.Points.Aggregate(Vector3.Zero, (s, p) => s + p) / moment.Points.Length;
                var reach = moment.Points.Max(p => (p - middle).Length());
                var (behind, asked) = (0, 0);
                // From where the way to the eye leaves the place itself: what it hides of its own is no fault of the view.
                for (var i = 0; i < moment.Points.Length; i += Math.Max(1, moment.Points.Length / 60), asked++)
                {
                    var off = moment.Points[i] - middle;
                    var along = Vector3.Dot(off, toEye);
                    var out_ = -along + MathF.Sqrt(MathF.Max(along * along - off.LengthSquared() + reach * reach, 0f)) + 1e-3f;
                    if (tree.Raycast(moment.Points[i] + toEye * out_, toEye, 100f, out _, out _)) behind++;
                }
                if (behind > asked * 0.7f) told.Add($"\"{$"{row.Name} {ask.Label}".Trim()}\"");
            }
        return told.Count > 0 ? $"\nHIDDEN, something else stands before it: {string.Join(", ", told)}; from another side, or `alone=true` draws nothing else" : "";
    }

    // The pictures of `shots` that can be taken of every row. note: those that can't, and why. None: the first one's reason is the answer.
    public static Ask[] There(Ask[] asks, IReadOnlyList<Ask.Row> rows, out string note)
    {
        var (kept, why) = (new List<Ask>(), new List<string>());
        ArtException? first = null;
        foreach (var ask in asks)
            try
            {
                foreach (var row in rows) row.At(ask);
                kept.Add(ask);
            }
            catch (ArtException e)
            {
                first ??= e;
                why.Add($"\"{ask.Label}\"{(why.Any(w => w.EndsWith(e.Message, StringComparison.Ordinal)) ? "" : ": " + e.Message)}");
            }
        note = why.Count > 0 ? $"\nNOT DRAWN, {why.Count} of {asks.Length}: {string.Join("; ", why)}" : "";
        return kept.Count > 0 ? [.. kept] : throw first!;
    }
}
