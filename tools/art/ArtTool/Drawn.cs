//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A line drawn over a mesh in a view: places from one end to the other, `x,y,z:x,y,z:x,y,z`, and where one looks from.
//  It goes straight on into the depth, so that it lies on whatever is there: what a step cuts by (Lines.cs), and what
//  `side:` and `inside:` name (Choice.cs).
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed class Drawn
{
    public readonly Vector3[] Places;
    public readonly Vector2[] Points;
    public readonly Vector3 ToEye;
    private readonly Vector3 _right, _up;

    public bool Closed => Places.Length > 3 && Vector3.Distance(Places[0], Places[^1]) < 1e-4f;

    // Of a term or an option, whose view follows an @: `0,1,0.2:0.1,1.1,0.2@front`.
    public static Drawn Parse(string term, string text, string? view = null)
    {
        var at = text.LastIndexOf('@');
        if (at >= 0) (text, view) = (text[..at], text[(at + 1)..]);
        var places = text.Split(':', StringSplitOptions.RemoveEmptyEntries).Select(p => Steps.Three(p) ?? throw new ArtException($"`{term}`: `{p}` is no place, x,y,z")).ToArray();
        if (places.Length < 2) throw new ArtException($"`{term}`: a line needs two places or more, x,y,z:x,y,z");
        var seen = View.Parse((view ?? throw new ArtException($"`{term}`: seen from where? front, left, 40/10")).Replace('/', ','));
        // From the sides on the level, not from a little above as a picture: x or y of a place then says where it is.
        var eye = new Viewpoint(Vector3.Zero, seen.Yaw + Model.Front, seen.Name is "front" or "back" or "left" or "right" ? 0f : seen.Pitch, 1f);
        eye.Axes(out var right, out var up);
        var line = new Drawn(places, eye.ToEye, right, up);
        for (var i = 1; i < places.Length; i++)
            if (Vector2.Distance(line.Points[i - 1], line.Points[i]) < 1e-4f) throw new ArtException($"`{term}`: seen from there its places {i} and {i + 1} are one");
        return line;
    }

    private Drawn(Vector3[] places, Vector3 toEye, Vector3 right, Vector3 up)
    {
        (Places, ToEye, _right, _up) = (places, toEye, right, up);
        Points = [.. places.Select(Of)];
    }

    // The same on the other side of the middle.
    public Drawn Mirrored(float middle)
    {
        var across = new Vector3(-1f, 1f, 1f);
        return new Drawn([.. Places.Select(p => p * across + new Vector3(2f * middle, 0f, 0f))], ToEye * across, _right * across, _up * across);
    }

    public Vector2 Of(Vector3 p) => new(Vector3.Dot(p, _right), Vector3.Dot(p, _up));

    // The place seen there, as deep as that one.
    public Vector3 At(Vector2 p, Vector3 near) => near + _right * (p.X - Of(near).X) + _up * (p.Y - Of(near).Y);

    // How far off it a place lies as it is seen.
    public float Far(Vector3 place) => Far(Points, Of(place));

    public static float Far(IReadOnlyList<Vector2> line, Vector2 p)
    {
        var far = float.MaxValue;
        for (var i = 0; i + 1 < line.Count; i++)
        {
            var along = line[i + 1] - line[i];
            far = MathF.Min(far, Vector2.Distance(p, line[i] + along * Math.Clamp(Vector2.Dot(p - line[i], along) / MathF.Max(along.LengthSquared(), 1e-12f), 0f, 1f)));
        }
        return far;
    }

    // A place along it: whole numbers are its own places.
    public Vector2 Along(float s)
    {
        var i = Math.Clamp((int)s, 0, Points.Length - 2);
        return Vector2.Lerp(Points[i], Points[i + 1], s - i);
    }

    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;

    // Which side of its line `side:` takes, in the words of who looks there, and how to ask for the other one.
    public static string SideOf(string term)
    {
        var line = Parse(term, term[5..]);
        var along = line.Points[^1] - line.Points[0];
        var left = new Vector2(-along.Y, along.X);
        var where = (MathF.Abs(left.Y) > 0.4f * left.Length() ? left.Y > 0f ? "above" : "below" : "", MathF.Abs(left.X) > 0.4f * left.Length() ? left.X > 0f ? "right of" : "left of" : "");
        var (places, view) = (term[5..], "");
        if (places.LastIndexOf('@') is >= 0 and var at) (places, view) = (places[..at], places[at..]);
        return $"`side:` is what lies {string.Join(" and ", new[] { where.Item1, where.Item2 }.Where(w => w.Length > 0))} the line, seen from {view.TrimStart('@')}; the other side: side:{string.Join(':', places.Split(':', StringSplitOptions.RemoveEmptyEntries).Reverse())}{view}";
    }

    // Whether it lies to the left of who walks along the line as it is seen, its ends going on.
    public bool Left(Vector3 place)
    {
        var p = Of(place);
        var (nearest, best, end) = (float.MaxValue, 0, 0);
        for (var i = 0; i + 1 < Points.Length; i++)
        {
            var along = Points[i + 1] - Points[i];
            var t = Vector2.Dot(p - Points[i], along) / along.LengthSquared();
            t = Math.Clamp(t, i == 0 ? float.MinValue : 0f, i + 2 == Points.Length ? float.MaxValue : 1f);
            var far = Vector2.Distance(p, Points[i] + along * t);
            if (far < nearest - 1e-7f) (nearest, best, end) = (far, i, t <= 0f && i > 0 ? -1 : t >= 1f && i + 2 < Points.Length ? 1 : 0);
        }
        bool LeftOf(int i) => Cross(Points[i + 1] - Points[i], p - Points[i]) > 0f;
        if (end == 0) return LeftOf(best);
        // Nearest to a bend: to its left is what is left of both, or of one of them where it turns to the right.
        var (a, b) = end < 0 ? (best - 1, best) : (best, best + 1);
        var turnsLeft = Cross(Points[a + 1] - Points[a], Points[b + 1] - Points[b]) > 0f;
        return turnsLeft ? LeftOf(a) && LeftOf(b) : LeftOf(a) || LeftOf(b);
    }

    public bool Inside(Vector3 place) => Inside(Points, Of(place));

    public static bool Inside(IReadOnlyList<Vector2> round, Vector2 p)
    {
        var inside = false;
        for (var (i, j) = (0, round.Count - 1); i < round.Count; j = i++)
            if (round[i].Y > p.Y != round[j].Y > p.Y && p.X < (round[j].X - round[i].X) * (p.Y - round[i].Y) / (round[j].Y - round[i].Y) + round[i].X) inside = !inside;
        return inside;
    }

    // Where an edge crosses it: how far along the line and along the edge, both ends of each belong to it.
    public IEnumerable<(float S, float T)> Crosses(Vector3 a, Vector3 b)
    {
        const float Over = 1e-5f;
        var (from, way) = (Of(a), Of(b) - Of(a));
        for (var i = 0; i + 1 < Points.Length; i++)
        {
            var along = Points[i + 1] - Points[i];
            var cross = Cross(along, way);
            if (MathF.Abs(cross) < 1e-9f * MathF.Max(along.Length() * way.Length(), 1e-9f) || MathF.Abs(cross) < 1e-14f) continue;
            var s = Cross(from - Points[i], way) / cross;
            var t = Cross(from - Points[i], along) / cross;
            if (s < -Over || s > 1f + Over || t < -Over || t > 1f + Over) continue;
            yield return (i + Math.Clamp(s, 0f, 1f), Math.Clamp(t, 0f, 1f));
        }
    }
}
