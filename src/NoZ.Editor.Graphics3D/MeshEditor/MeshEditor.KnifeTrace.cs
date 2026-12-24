//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The knife's trace (agents, tests): what the marker did frame by frame while the mouse moved,
//  as drawn (the frame's own camera), to measure how steady it is.
//
//    meshknife trace start              clears and records every drawn frame from now
//    meshknife trace stop [file.csv]    stops; logs the summary (and writes every frame)
//    meshknife trace                    the summary so far
//
//  The summary: frames, frames the cursor moved and its mean step; the marker's move on screen
//  between drawn frames (max, mean, and the frames it moved more than 3x the cursor plus 4 px:
//  jumps); the element it snaps to changing (changes), changing back to the one of two frames
//  before (toggles: flipping between two) and between vertex and edge (kind flips);
//  dropouts (the marker gone for 1 or 2 frames between frames that had it: flicker); frames
//  whose snap was found with another camera than the one drawn (staleCamera); frames whose
//  overlay buffers could not be written (staleBuffers).
//

using System.Globalization;
using System.Numerics;
using System.Text;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor
{
    private readonly record struct KnifeTraceFrame(
        int Frame, Vector2 Cursor, bool HasMarker, string Element, bool OnVertex, Vector2 Marker,
        bool StaleCamera, bool StaleBuffers, string Outcome, int Tests);

    private List<KnifeTraceFrame>? _knifeTrace;

    private void TraceKnifeFrame(bool staleBuffers)
    {
        if (_knifeTrace == null || _knife == null) return;
        var cursor = View.MouseViewPixels;
        var marker = Vector2.Zero;
        var has = _knifeSnap is { } snap && View.Project(snap.Position, out marker);
        var element = _knifeSnap is { } s ? (s.Point.IsVertex ? $"v{s.Point.Vertex}" : $"e{s.Point.A}-{s.Point.B}") : "";
        var staleCamera = _knifeSnap != null && _knifeSnapKey is { } key && key.ViewProjection != View.ViewProjection;
        _knifeTrace.Add(new KnifeTraceFrame(Time.FrameCount, cursor, has, element, _knifeSnap?.OnVertex == true, marker,
            staleCamera, staleBuffers, _snapper?.LastOutcome ?? "", _snapper?.LastTests ?? 0));
    }

    private string KnifeTraceSummary()
    {
        var t = _knifeTrace;
        if (t == null || t.Count == 0) return "no frames";
        int moved = 0, withMarker = 0, pairs = 0, jumps = 0, changes = 0, flips = 0, toggles = 0, dropouts = 0, staleCamera = 0, staleBuffers = 0;
        float cursorSum = 0f, jumpSum = 0f, jumpMax = 0f;
        var jumpMaxFrame = -1;
        for (var i = 0; i < t.Count; i++)
        {
            var f = t[i];
            if (f.HasMarker) withMarker++;
            if (f.StaleCamera) staleCamera++;
            if (f.StaleBuffers) staleBuffers++;
            if (i == 0) continue;
            var p = t[i - 1];
            var step = Vector2.Distance(f.Cursor, p.Cursor);
            if (step > 0f)
            {
                moved++;
                cursorSum += step;
            }
            if (f.HasMarker && p.HasMarker)
            {
                pairs++;
                var jump = Vector2.Distance(f.Marker, p.Marker);
                jumpSum += jump;
                if (jump > jumpMax)
                {
                    jumpMax = jump;
                    jumpMaxFrame = i;
                }
                if (jump > step * 3f + 4f) jumps++;
                if (f.Element != p.Element)
                {
                    changes++;
                    // Back to the element of two frames before: the marker flipping between two.
                    if (i >= 2 && t[i - 2].HasMarker && t[i - 2].Element == f.Element) toggles++;
                }
                if (f.OnVertex != p.OnVertex) flips++;
            }
            // Gone for one or two frames, there before and after: a flicker.
            if (!f.HasMarker && p.HasMarker)
                for (var k = i + 1; k < Math.Min(t.Count, i + 3); k++)
                    if (t[k].HasMarker)
                    {
                        dropouts++;
                        break;
                    }
        }
        return string.Create(CultureInfo.InvariantCulture,
            $"frames {t.Count}, cursor moved {moved} (mean step {(moved > 0 ? cursorSum / moved : 0f):0.##} px), marker on {withMarker}, " +
            $"marker move max {jumpMax:0.#} px (frame {jumpMaxFrame}) mean {(pairs > 0 ? jumpSum / pairs : 0f):0.##} px, jumps {jumps}, " +
            $"changes {changes}, toggles {toggles}, kind flips {flips}, dropouts {dropouts}, staleCamera {staleCamera}, staleBuffers {staleBuffers}");
    }

    private string? RunKnifeTraceVerb(string[] args)
    {
        var what = args.Length > 2 ? args[2].ToLowerInvariant() : "";
        switch (what)
        {
            case "start":
                _knifeTrace = [];
                Log.Info("meshknife trace: started");
                return null;
            case "stop":
            {
                Log.Info("meshknife trace: " + KnifeTraceSummary());
                if (args.Length > 3 && _knifeTrace != null)
                {
                    var path = Path.IsPathRooted(args[3]) ? args[3] : Path.Combine(Project.Path, args[3]);
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                    var csv = new StringBuilder("frame,cursorX,cursorY,marker,element,vertex,markerX,markerY,staleCamera,staleBuffers,outcome,tests\n");
                    foreach (var f in _knifeTrace)
                        csv.Append(string.Create(CultureInfo.InvariantCulture,
                            $"{f.Frame},{f.Cursor.X:0.##},{f.Cursor.Y:0.##},{(f.HasMarker ? 1 : 0)},{f.Element},{(f.OnVertex ? 1 : 0)},{f.Marker.X:0.##},{f.Marker.Y:0.##},{(f.StaleCamera ? 1 : 0)},{(f.StaleBuffers ? 1 : 0)},{f.Outcome},{f.Tests}\n"));
                    File.WriteAllText(path, csv.ToString());
                    Log.Info($"meshknife trace: wrote {path}");
                }
                _knifeTrace = null;
                return null;
            }
            case "":
                Log.Info("meshknife trace: " + KnifeTraceSummary());
                return null;
        }
        return "meshknife trace start | stop [file.csv]";
    }
}
