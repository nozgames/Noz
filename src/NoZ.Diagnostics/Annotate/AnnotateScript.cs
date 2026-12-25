//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Driving annotation mode without a person, the same words in every application (the editor's
//  script verb `annotate`, a game's diag command): the events a hand would make are fed to Input
//  frame by frame, so what runs is the path F11, the mouse and the keyboard take.
//
//    open                          F11, and wait until the picture is up
//    stroke x,y x,y ...            the marker along these points (pixels of the picture)
//    circle x,y r [ry]             round a point
//    text <words>                  typed (\n: Shift+Enter)
//    undo                          Ctrl+Z
//    done [click]                  Enter, or the Done button; waits until the note is on disk
//    cancel                        Esc
//    expect open|closed|strokes <n>|text <words>|place <words>|notes <folder>
//    state                         nothing but the answer (Info)
//

using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using NoZ.Platform;

namespace NoZ.Diagnostics;

public static class AnnotateScript
{
    private const int PatienceFrames = 600;

    private static readonly Queue<(IEnumerator<string?> Steps, Action<string?> Done)> _queue = new();

    // Steps fed at the start of every frame (Annotate.Begin) until done is called with the error
    // or null.
    public static void Enqueue(string[] words, Action<string?> done) => _queue.Enqueue((Run(words), done));

    internal static bool IsRunning => _queue.Count > 0;

    internal static void Step()
    {
        if (!_queue.TryPeek(out var run)) return;
        string? error;
        try
        {
            if (run.Steps.MoveNext())
            {
                if (run.Steps.Current == null) return;
                error = run.Steps.Current;
            }
            else
                error = null;
        }
        catch (Exception e)
        {
            error = e.Message;
        }
        _queue.Dequeue();
        run.Done(error);
    }

    public static JsonObject Info()
    {
        var info = new JsonObject
        {
            ["open"] = Annotate.IsOpen,
            ["strokes"] = Annotate.StrokeCount,
            ["text"] = Annotate.Text,
            ["lastNote"] = Annotate.LastNote,
            ["error"] = Annotate.Error,
        };
        if (Annotate.IsOpen)
        {
            var (width, height) = Annotate.PictureSize;
            info["place"] = Annotate.State.Place;
            info["picture"] = new JsonArray(width, height);
        }
        return info;
    }

    // One yield a frame: null to go on, an error to stop. Called after the platform's events and
    // before Annotate reads the input.
    public static IEnumerator<string?> Run(string[] words)
    {
        if (!Annotate.IsAvailable) { yield return "annotation mode is not set up here"; yield break; }
        var verb = words.Length > 0 ? words[0].ToLowerInvariant() : "state";
        if (verb is "stroke" or "circle" or "text" or "undo" or "done" or "cancel" && !Annotate.IsOpen)
        {
            yield return $"{verb}: no note is open";
            yield break;
        }
        switch (verb)
        {
            case "state":
                yield break;
            case "open":
                if (Annotate.IsOpen) { yield return "a note is open already"; yield break; }
                Input.ProcessEvent(PlatformEvent.KeyDown(Annotate.Key));
                yield return null;
                Input.ProcessEvent(PlatformEvent.KeyUp(Annotate.Key));
                for (var i = 0; !Annotate.IsOpen; i++)
                {
                    if (i > PatienceFrames) { yield return "the picture didn't come up"; yield break; }
                    yield return null;
                }
                // Laid out twice: the marker knows where the picture is over the bar's real height.
                yield return null;
                yield return null;
                yield break;
            case "stroke":
            case "circle":
            {
                var points = verb == "stroke" ? words.Skip(1).Select(Point).ToList() : Circle(words);
                if (points.Count == 0) { yield return $"{verb}: no points"; yield break; }
                Move(points[0]);
                yield return null;
                Input.ProcessEvent(PlatformEvent.MouseDown(InputCode.MouseLeft));
                yield return null;
                for (var i = 1; i < points.Count; i++)
                {
                    var steps = Math.Clamp((int)(Vector2.Distance(points[i - 1], points[i]) / 40f), 1, 12);
                    for (var s = 1; s <= steps; s++)
                    {
                        Move(Vector2.Lerp(points[i - 1], points[i], s / (float)steps));
                        yield return null;
                    }
                }
                Input.ProcessEvent(PlatformEvent.MouseUp(InputCode.MouseLeft));
                yield return null;
                yield break;
            }
            case "text":
            {
                var lines = string.Join(' ', words.Skip(1)).Replace("\\n", "\n").Split('\n');
                for (var i = 0; i < lines.Length; i++)
                {
                    if (i > 0)
                    {
                        Input.ProcessEvent(PlatformEvent.KeyDown(InputCode.KeyLeftShift));
                        Input.ProcessEvent(PlatformEvent.KeyDown(InputCode.KeyEnter));
                        yield return null;
                        Input.ProcessEvent(PlatformEvent.KeyUp(InputCode.KeyEnter));
                        Input.ProcessEvent(PlatformEvent.KeyUp(InputCode.KeyLeftShift));
                        yield return null;
                    }
                    if (lines[i].Length == 0) continue;
                    Input.ProcessEvent(PlatformEvent.TextInputEvent(lines[i]));
                    yield return null;
                }
                yield return null;
                yield break;
            }
            case "undo":
                Input.ProcessEvent(PlatformEvent.KeyDown(InputCode.KeyLeftCtrl));
                Input.ProcessEvent(PlatformEvent.KeyDown(InputCode.KeyZ));
                yield return null;
                Input.ProcessEvent(PlatformEvent.KeyUp(InputCode.KeyZ));
                Input.ProcessEvent(PlatformEvent.KeyUp(InputCode.KeyLeftCtrl));
                yield return null;
                yield break;
            case "done":
            case "cancel":
            {
                var click = verb == "done" && words.Length > 1 && words[1].Equals("click", StringComparison.OrdinalIgnoreCase);
                var key = verb == "done" ? InputCode.KeyEnter : InputCode.KeyEscape;
                if (click)
                {
                    Input.ProcessEvent(PlatformEvent.MouseMove(Annotate.DoneButton));
                    yield return null;
                    Input.ProcessEvent(PlatformEvent.MouseDown(InputCode.MouseLeft));
                }
                else
                    Input.ProcessEvent(PlatformEvent.KeyDown(key));
                yield return null;
                Input.ProcessEvent(click ? PlatformEvent.MouseUp(InputCode.MouseLeft) : PlatformEvent.KeyUp(key));
                for (var i = 0; Annotate.IsOpen || Annotate.IsWriting; i++)
                {
                    if (i > PatienceFrames * 10) { yield return $"{verb}: still {(Annotate.IsOpen ? "open" : "writing")}"; yield break; }
                    yield return null;
                }
                if (verb == "done" && Annotate.Error != null) yield return "the note was not written: " + Annotate.Error;
                yield break;
            }
            case "expect":
                if (Expect(words) is { } wrong) yield return wrong;
                yield break;
            default:
                yield return $"annotate: open, stroke, circle, text, undo, done [click], cancel, expect or state, not '{verb}'";
                yield break;
        }
    }

    private static string? Expect(string[] words)
    {
        var rest = string.Join(' ', words.Skip(2)).Replace("\\n", "\n");
        return (words.Length > 1 ? words[1].ToLowerInvariant() : "") switch
        {
            "open" => Annotate.IsOpen ? null : "expected a note to be open",
            "closed" => !Annotate.IsOpen ? null : "expected no note to be open",
            "strokes" => int.TryParse(rest, out var n) && Annotate.StrokeCount == n ? null : $"expected {rest} strokes, there are {Annotate.StrokeCount}",
            "text" => Annotate.Text == rest ? null : $"expected the text '{rest}', it is '{Annotate.Text}'",
            "place" => Annotate.State.Place.Contains(rest, StringComparison.OrdinalIgnoreCase) ? null : $"expected '{rest}' in the place, it is '{Annotate.State.Place}'",
            "notes" => Path.GetFullPath(rest).Equals(Annotate.Notes, StringComparison.OrdinalIgnoreCase) ? null : $"expected the notes to go to '{rest}', they go to '{Annotate.Notes}'",
            _ => "expect open|closed|strokes <n>|text <words>|place <words>|notes <folder>",
        };
    }

    private static void Move(Vector2 picture) => Input.ProcessEvent(PlatformEvent.MouseMove(Annotate.ToWindow(picture)));

    private static Vector2 Point(string word)
    {
        var parts = word.Split(',');
        if (parts.Length != 2) throw new DiagArgException($"'{word}' is not a point x,y");
        return new Vector2(Number(parts[0]), Number(parts[1]));
    }

    private static float Number(string word) =>
        float.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : throw new DiagArgException($"'{word}' is not a number");

    private static List<Vector2> Circle(string[] words)
    {
        if (words.Length < 3) throw new DiagArgException("circle x,y r [ry]");
        var center = Point(words[1]);
        var rx = Number(words[2]);
        var ry = words.Length > 3 ? Number(words[3]) : rx;
        var points = new List<Vector2>();
        for (var i = 0; i <= 24; i++)
        {
            var (sin, cos) = MathF.SinCos(i * MathF.Tau / 24f);
            points.Add(center + new Vector2(cos * rx, sin * ry));
        }
        return points;
    }
}
