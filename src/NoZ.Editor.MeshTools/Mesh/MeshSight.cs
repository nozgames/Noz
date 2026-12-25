//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Where a game looks at its things from, in words, and the directions that makes:
//
//      pitch 64 distance 40 fov 34             64 degrees down, all round it, from 40 m
//      pitch 5..40 distance 6 fov 60           any height between the two
//      pitch 0..30 yaw -60..60                 only from ahead: 0 is its front, 90 its left
//
//  pitch: degrees the camera looks down (below 0: from under it), needed. yaw: the side of the thing it
//  sees, all round it when not said (things turn). distance in metres and fov, the picture's from top to
//  bottom in degrees (60): how large a thing is in the picture; without a distance it fills it.
//
//  A game's own stand in its art.cfg, a line a camera, `[camera] match = pitch 64 distance 40 fov 34`, and where its
//  things look at rest, `[look] front = -z`. The art tool's `check` and `mesh holes` go by the same.
//

using System.Globalization;
using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed record MeshSight(string Name, float PitchFrom, float PitchTo, float YawFrom, float YawTo, float Distance, float Fov)
{
    public const float LeastPixels = 3f;                    // a fault smaller than this by this, on a screen 1080 high, is none

    private const float Step = 25f;                         // degrees between two pitches, at most
    private const float Around = 24f;                       // directions all round

    // Those asked for, by their names in art.cfg or in words; none asked for: all of art.cfg's. `any`, and a game that
    // names none: empty, from every side. Throws ArgumentException, its message what is wrong.
    public static MeshSight[] Of(PropertySet? art, IReadOnlyList<string> asked)
    {
        if (asked is ["any"]) return [];
        var keys = art?.GetKeys("camera").ToArray() ?? [];
        return [.. (asked.Count == 0 ? keys : asked).Select(n =>
        {
            var key = keys.FirstOrDefault(k => k.Equals(n, StringComparison.OrdinalIgnoreCase));
            if (key == null && !n.Contains(' ')) throw new ArgumentException($"no camera `{n}`: {(keys.Length > 0 ? string.Join(", ", keys) : "art.cfg [camera] names none")}, `any`, or one as `pitch 40..64 distance 30 fov 34`");
            return Parse(key ?? "", key == null ? n : art!.GetString("camera", key, ""));
        })];
    }

    // Where a game's things look at rest, in degrees from +Z: art.cfg `[look] front`, +z, -z, +x or -x.
    public static float FrontOf(PropertySet? art) => (art?.GetString("look", "front", "+z") ?? "+z").Trim().ToLowerInvariant() switch
    {
        "+z" or "z" => 0f, "-z" => 180f, "+x" or "x" => 90f, "-x" => -90f,
        var other => throw new ArgumentException($"art.cfg [look] front: `{other}` is not +z, -z, +x or -x"),
    };

    // Throws ArgumentException, its message what is wrong.
    public static MeshSight Parse(string name, string text)
    {
        var words = text.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        (float From, float To)? pitch = null;
        var (yaw, distance, fov) = ((From: -180f, To: 180f), 0f, 60f);
        for (var i = 0; i < words.Length; i += 2)
        {
            if (i + 1 >= words.Length) throw new ArgumentException($"camera {name}: `{words[i]}` needs a number");
            var ends = words[i + 1].Split("..");
            var (from, to) = (Number(ends[0]), Number(ends[^1]));
            if (ends.Length > 2 || to < from) throw new ArgumentException($"camera {name}: `{words[i + 1]}` is not a number or two as 5..40");
            switch (words[i].ToLowerInvariant())
            {
                case "pitch": pitch = (Math.Clamp(from, -90f, 90f), Math.Clamp(to, -90f, 90f)); break;
                case "yaw": yaw = (from, to); break;
                case "distance" when from > 0f: distance = from; break;     // the nearest is where most is seen
                case "fov" when from is > 0f and < 179f: fov = from; break;
                default: throw new ArgumentException($"camera {name}: `{words[i]} {words[i + 1]}`: it takes pitch, yaw, distance and fov");
            }
        }
        if (pitch is not { } p) throw new ArgumentException($"camera {name}: `{text}` says no pitch, as in `pitch 5..40 distance 6 fov 60`");
        return new MeshSight(name, p.From, p.To, yaw.From, yaw.To, distance, fov);

        float Number(string word) => float.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && float.IsFinite(n) ? n : throw new ArgumentException($"camera {name}: `{word}` is not a number");
    }

    // Its directions, towards the eye. front: degrees the thing's front is turned from +Z. size: the thing's,
    // from corner to corner, for a camera that says no distance.
    public IEnumerable<MeshBacks.Sight> Of(float front, float size)
    {
        var height = Distance > 0f ? 2f * Distance * MathF.Tan(Fov * MathF.PI / 360f) : size;
        var pitches = (int)MathF.Ceiling((PitchTo - PitchFrom) / Step) + 1;
        var round = MathF.Min(YawTo - YawFrom, 360f);
        var whole = round >= 359.9f;
        var turns = Math.Max(1, (int)MathF.Ceiling(round / 360f * Around) + (whole ? 0 : 1));
        for (var p = 0; p < pitches; p++)
        {
            var up = (pitches == 1 ? PitchFrom : PitchFrom + (PitchTo - PitchFrom) * p / (pitches - 1)) * (MathF.PI / 180f);
            for (var t = 0; t < turns; t++)
            {
                // Off the axes when it is seen from all round: a view along a wall sees neither side of it.
                var turn = (front + YawFrom + (whole ? 7f + round * t / turns : turns == 1 ? 0f : round * t / (turns - 1))) * (MathF.PI / 180f);
                yield return new MeshBacks.Sight(new Vector3(MathF.Sin(turn) * MathF.Cos(up), MathF.Sin(up), MathF.Cos(turn) * MathF.Cos(up)), 1f / height);
                if (MathF.Abs(MathF.Cos(up)) < 0.02f) break;    // straight above, every turn is one
            }
        }
    }
}
