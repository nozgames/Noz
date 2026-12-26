//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Poses in words, as `clip`'s step `pose` takes them from a file or from the call:
//
//      over 0.2s                                 how long it takes to come in
//      follow 1                                  frames (or 0.03s) from one joint of a chain to the next; 0: all at once
//      at 0.3s
//        hand_r to Head 0.25 0.1 0.1, palm ahead, fingers up
//        chest turn left 15, lean back 5
//      at 0.9s hold                              as the moment before
//      at 1.2s off                               back at the clip
//      at 0.5s hit                               the arm (or leg) it names is fastest as it gets there; then hit stop (at a
//                                                wall, the default), hit through (on past it and back), hit back (off it again)
//
//  Parts of him that go at times of their own, over each other, each in a `track` with its own moments. A later one is
//  laid on the earlier ones, so the body stands first and the arm it carries after it; what stands before the first is for all:
//
//      track body
//      at 0.2s
//        chest turn right 30
//      at 0.6s off
//      track arm
//      at 0.35s
//        hand_r to Head -0.2 0.1 0.1
//
//  What a moment does not name stays as the moment before had it, and what none names is the clip's. In a
//  call `|` stands for a new line. Directions are his own: left, right, ahead, back, up, down, and for what
//  there are two of also out and in. PoseBody does them.
//

using System.Numerics;

namespace NoZ.Art;

public sealed record PoseLine(string Part, bool FromRest, bool Off, string[][] Clauses, string Text);
public sealed record PoseMoment(string At, string? Over, bool Off, string Hit, PoseLine[] Lines);

// left, up and ahead of him, in degrees or metres; out and in are turned into left and right by the side.
public static class PoseWords
{
    public static readonly string[] Ways = ["left", "right", "up", "down", "ahead", "back", "out", "in"];

    public static Vector3? Way(string word, int side) => word switch
    {
        "left" => Vector3.UnitX, "right" => -Vector3.UnitX, "up" => Vector3.UnitY, "down" => -Vector3.UnitY, "ahead" => Vector3.UnitZ, "back" => -Vector3.UnitZ,
        "out" when side != 0 => new Vector3(side, 0f, 0f), "in" when side != 0 => new Vector3(-side, 0f, 0f), _ => null,
    };

    // `out down`: between the two; `down 40 ahead`: from down 40 degrees towards ahead.
    public static Vector3 Direction(IReadOnlyList<string> words, int side, string line)
    {
        if (words.Count == 0) throw new ArtException($"`{line}`: which way? {string.Join(", ", Ways)}, two of them, or `down 40 ahead`: from down 40 degrees towards ahead");
        var way = Vector3.Zero;
        for (var i = 0; i < words.Count; i++)
        {
            var turned = Text.Number(words[i], out var degrees);
            if (turned && (i == 0 || ++i == words.Count)) throw new ArtException($"`{line}`: degrees stand between two directions: down 40 ahead");
            var to = Way(words[i], side) ?? throw new ArtException($"`{line}`: `{words[i]}` is no direction: {string.Join(", ", side == 0 ? Ways.Take(6) : Ways)}");
            if (!turned) { way += to; continue; }
            way = Vector3.Normalize(way);
            var axis = Vector3.Cross(way, to);
            if (axis.Length() < 0.01f) throw new ArtException($"`{line}`: from one direction towards the same or its opposite is no way");
            way = Vector3.Transform(way, Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), degrees * MathF.PI / 180f));
        }
        return way.Length() > 0.01f ? Vector3.Normalize(way) : throw new ArtException($"`{line}`: these directions leave none");
    }

    // turn left 15, lean ahead 5: about his own axes (left, up, ahead).
    public static Quaternion Turn(string[] clause, int side, string line)
    {
        var fits = clause.Length == 3 && Text.Number(clause[2], out _);
        if (!fits) throw new ArtException($"`{line}`: `{string.Join(' ', clause)}`: turn left 15, lean ahead 5");
        Text.Number(clause[2], out var degrees);
        var to = Way(clause[1], side);
        var axis = clause[0] switch
        {
            // His front goes that way.
            "turn" when to is { X: not 0f } way => Vector3.Cross(Vector3.UnitZ, way),
            // His top goes that way.
            "lean" when to is { Y: 0f } way => Vector3.Cross(Vector3.UnitY, way),
            // The toes, the chin: the front of it.
            "tip" when to is { Y: not 0f } way => Vector3.Cross(Vector3.UnitZ, way),
            "turn" => throw new ArtException($"`{line}`: turn left, right{(side == 0 ? "" : ", out or in")}"),
            "tip" => throw new ArtException($"`{line}`: tip up or down"),
            _ => throw new ArtException($"`{line}`: lean ahead, back, left or right"),
        };
        return Quaternion.CreateFromAxisAngle(axis, degrees * MathF.PI / 180f);
    }
}

public sealed class PoseText
{
    public string Name = "pose";                        // what it laid before under this name gives way to it
    public string? Over, Follow;
    public readonly List<PoseMoment> Moments = [];

    public const string Example = "at 0.3s | hand_r to Head 0.25 0.1 0.1, palm ahead | at 0.9s hold | at 1.2s off";

    // One for each track, in their order; without a `track` it is one. The first keeps the name, the others are `<name>/<track>`.
    public static List<PoseText> Read(string text, string name)
    {
        var pose = new PoseText { Name = name };
        var all = new List<PoseText> { pose };
        (string At, string? Over, bool Off, string Hit, List<PoseLine> Lines)? now = null;
        void Close()
        {
            if (now is var (at, over, off, hit, lines)) pose.Moments.Add(new PoseMoment(at, over, off, hit, [.. lines]));
            now = null;
        }
        foreach (var raw in text.Split(['\n', '|']))
        {
            var line = raw.Split('#')[0].Trim();
            if (line.Length == 0) continue;
            var words = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (words[0] == "track")
            {
                if (words.Length != 2 || !words[1].All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-') || words[1] == "was") throw new ArtException($"`{line}`: `track arm`: one word names what goes at times of its own");
                Close();
                var track = $"{name}/{words[1]}";
                if (all.Exists(p => p.Name == track)) throw new ArtException($"`{line}`: there are two of that name: all moments of a track stand together");
                pose = new PoseText { Name = track, Over = all[0].Over, Follow = all[0].Follow };
                all.Add(pose);
                continue;
            }
            if (words[0] == "over")
            {
                if (words.Length != 2 || now != null) throw new ArtException($"`{line}`: `over 0.2s` stands before the first moment; one moment's own is `at 0.9s over 0.1s`");
                pose.Over = words[1];
                continue;
            }
            if (words[0] == "follow")
            {
                if (words.Length != 2 || now != null || pose.Moments.Count > 0) throw new ArtException($"`{line}`: `follow 1` stands before the first moment: frames from one joint of a chain to the next, 0 for all at once");
                pose.Follow = words[1];
                continue;
            }
            if (words[0] == "at")
            {
                Close();
                if (words.Length < 2) throw new ArtException("`at` which moment? at 0.3s, at 12 (a frame), at release (a marker)");
                var (over, off, hit, rest) = ((string?)null, false, "", words.Skip(2).ToList());
                while (rest.Count > 0)
                    if (rest[0] == "over" && rest.Count > 1) { over = rest[1]; rest.RemoveRange(0, 2); }
                    else if (rest[0] is "hold" or "off") { off |= rest[0] == "off"; rest.RemoveAt(0); }
                    else if (rest[0] == "hit")
                    {
                        hit = rest.Count > 1 && rest[1] is "stop" or "through" or "back" ? rest[1] : "stop";
                        rest.RemoveRange(0, rest.Count > 1 && rest[1] == hit ? 2 : 1);
                    }
                    else throw new ArtException($"`{line}`: after the moment come `over 0.1s`, `hold`, `off` or `hit` (hit stop, hit through, hit back); what he does stands on the next line, in a call after `|`");
                if (hit.Length > 0 && off) throw new ArtException($"`{line}`: what hits has a place to hit, `off` is none");
                now = (words[1], over, off, hit, []);
                continue;
            }
            if (now is not var (_, _, gone, _, its)) throw new ArtException($"`{line}`: a moment comes first: {Example}");
            if (gone) throw new ArtException($"`{line}`: this moment is `off`, back at the clip; for one part of it: at 0.9s | hand_r off");
            var clauses = line[words[0].Length..].Split(',').Select(c => c.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToArray();
            var absolute = clauses[0] is ["=", ..];
            if (absolute) clauses[0] = clauses[0][1..];
            if (clauses.Any(c => c.Length == 0)) throw new ArtException($"`{line}`: what does `{words[0]}` do? {Example}");
            its.Add(new PoseLine(words[0], absolute, clauses is [["off"]], clauses, line));
        }
        Close();
        if (all.Count > 1 && all[0].Moments.Count == 0) all.RemoveAt(0);
        return all.Find(p => p.Moments.Count == 0) is not { } none ? all : throw new ArtException($"{(none.Name.Contains('/') ? $"track {none.Name[(name.Length + 1)..]}" : "a pose")} names a moment and what he does there: {Example}");
    }
}
