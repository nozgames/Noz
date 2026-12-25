//
//  A clip as the game plays it (ClipPlayback: the .anim on disk, its keys and the bones' rests, skinned onto the
//  mesh), and one put on from elsewhere held against its source: how far the bones are off the source's directions,
//  and a strip of both (the art tool's `clip ... source=true`: the source's skeleton on top, the character below, the
//  same frames). What is broken in a clip the art tool's `check` says.
//

using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using MeshConvert.Rig;
using SixLabors.ImageSharp.PixelFormats;

namespace MeshConvert.AutoRig;

// A clip's file as the importer reads it: its .anim, and for a variant's layer (over=) the
// layer's own file of edits on top. Under: for an additive clip, the mesh's own clip of the name it
// is played over (a kit's layered idle, not the bare file of that name). Converts from and to its path.
public sealed record ClipFile(string Path, string? Layer = null, MeshClip? Under = null)
{
    public static implicit operator ClipFile(string path) => new(path);
    public static implicit operator string(ClipFile clip) => clip.Path;
    public override string ToString() => Path;
}

public sealed class ClipPlayback
{
    public Rigged Rig = new();
    public string Path = "";
    public RigMath.AnimFile Anim = new(24, 0, 0, null, []);
    public List<(string Name, double Frame)> Markers = [];
    public Matrix4x4[][] World = [];        // [frame][bone]
    public Vector3[][] Heads = [];
    public int Frames => World.Length;
    private Posed?[] _posed = [];

    public GameClip? Game;                  // the clip as the game plays it (its edits applied)

    // A clip by its name (a clip the mesh lists, resolved as the importer does: a variant's or a
    // kit's own clip, a layer: its parent clip's file with the layer's on top (MeshClip); else the
    // .anim under the mesh's own folder, a worn item's or a kit's: its body's) or its file.
    public static ClipFile Resolve(string meshPath, string clip)
    {
        if (File.Exists(clip) && clip.EndsWith(".anim", StringComparison.OrdinalIgnoreCase)) return clip;
        if (File.Exists(meshPath))
        {
            List<MeshClip> listed;
            try { listed = MeshClip.Of(meshPath); }
            catch (Exception e) when (e is InvalidDataException or NoZ.KdlException or IOException) { listed = []; }
            if (listed.Find(c => c.Name == clip) is { } found && File.Exists(found.Path)) return found.Played(listed);
        }
        return ClipPose.AnimPathFor(Garment.Worn.Read(meshPath)?.BodyPath ?? meshPath, clip);
    }

    // The clip posed on the rig at each whole frame, as the game plays it: its keys and its
    // edits (a layer's on its parent clip's), through the importer's sampler (Rig/GameClip.cs).
    public static ClipPlayback Load(Rigged rig, ClipFile clip)
    {
        var animPath = clip.Path;
        if (!File.Exists(animPath)) throw new ArgumentException($"no {animPath}");
        var anim = RigMath.ReadAnim(animPath);
        var game = new GameClip(rig.Bones, animPath, clip.Layer, under: clip.Under);
        var play = new ClipPlayback { Rig = rig, Path = animPath, Anim = anim, Markers = ClipSource.ReadMarkers(animPath), Game = game };
        play.World = new Matrix4x4[anim.End + 1][];
        play.Heads = new Vector3[anim.End + 1][];
        play._posed = new Posed?[anim.End + 1];
        for (var f = 0; f <= anim.End; f++)
        {
            var world = game.World(f);
            play.World[f] = world;
            play.Heads[f] = world.Select(m => m.Translation).ToArray();
        }
        return play;
    }

    public Posed Skin(int frame)
    {
        if (_posed[frame] is { } done) return done;
        var count = Rig.Bones.Count;
        var move = new Matrix4x4[count];
        for (var j = 0; j < count; j++)
            move[j] = Matrix4x4.Invert(Rig.Bones[j].Model, out var inverse) ? inverse * World[frame][j] : Matrix4x4.Identity;
        return _posed[frame] = PoseTest.Skin(Rig, move, false);
    }
}

public static class ClipCheck
{
    private static float Angle(Vector3 a, Vector3 b) =>
        a.LengthSquared() < 1e-12f || b.LengthSquared() < 1e-12f ? 0 : MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(b)), -1f, 1f)) * 180 / MathF.PI;

    // How far the bones that follow the source are off its directions (0 by construction: a check of the rule), and in
    // words also the legs, solved onto their feet, and the bones that keep their own rest: the character's posture.
    public static (float Worst, string Words) Directions(ClipPlayback play, ClipRun run)
    {
        var (rig, frames) = (play.Rig, play.Frames);
        if (run.Frames.Length != frames) throw new ArgumentException($"{Path.GetFileName(play.Path)} has {frames} frames, its source {run.Frames.Length}: it is not that clip any more");
        var worst = (Degrees: 0f, Bone: "", Frame: 0);
        var solved = (Degrees: 0f, Bone: "", Frame: 0);
        var kept = new List<string>();
        for (var j = 0; j < rig.Bones.Count; j++)
        {
            var c = run.AimChild[j];
            if (c < 0 || run.Source[j] < 0 || run.Source[c] < 0) continue;
            double sum = 0;
            for (var f = 0; f < frames; f++)
            {
                var angle = Angle(play.Heads[f][c] - play.Heads[f][j], run.SourcePos[f][run.Source[c]] - run.SourcePos[f][run.Source[j]]);
                sum += angle;
                if (run.Solved[j]) { if (angle > solved.Degrees) solved = (angle, rig.Short[j], f); }
                else if (run.Mode[j] == "aim" && angle > worst.Degrees) worst = (angle, rig.Short[j], f);
            }
            if (run.Mode[j] == "keep" && sum / frames >= 5) kept.Add($"{rig.Short[j]} {sum / frames:0}");
        }
        return (worst.Degrees, $"swung bones follow the source to {worst.Degrees:0.0} deg (worst {worst.Bone}, frame {worst.Frame})" +
            (solved.Bone.Length > 0 ? $"; legs solved onto their feet stand off it by at most {solved.Degrees:0} deg ({solved.Bone}, frame {solved.Frame})" : "") +
            (kept.Count > 0 ? $"; bones keeping their own rest stand off the source's by (deg): {string.Join(", ", kept)}" : ""));
    }

    // ---- the strip ----

    public static Canvas Strip(ClipPlayback play, ClipRun? run, int count, string viewName, string title, bool bones = false, int first = 0, int last = -1, int tileWidth = 300, int tileHeight = 360,
        Func<int, (ClipPlayback Play, Vector3[]? Colours)>? drawn = null)
    {
        // Several views (`front,left`): a row each.
        if (viewName.Contains(','))
            return RigRender.Sheet(title, [.. viewName.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(v => Strip(play, run, count, v, v, bones, first, last, tileWidth, tileHeight, drawn))], 1);
        var rig = play.Rig;
        var h = rig.Mesh.H;
        var frames = play.Frames;
        if (run != null && run.Frames.Length != frames) run = null;
        first = Math.Clamp(first, 0, frames - 1);
        last = last < 0 ? frames - 1 : Math.Clamp(last, first, frames - 1);
        count = Math.Clamp(count, 1, last - first + 1);
        var picks = Enumerable.Range(0, count).Select(k => count == 1 ? first : first + (int)Math.Round(k * (last - first) / (double)(count - 1))).Distinct().ToList();
        var back = viewName switch
        {
            "front" => Vector3.UnitZ, "left" => Vector3.UnitX, "right" => -Vector3.UnitX, "back" => -Vector3.UnitZ,
            "threequarter" => Vector3.Normalize(new Vector3(0.6f, 0.18f, 0.8f)),
            _ => throw new ArgumentException($"--view {viewName}: front, left, right, back or threequarter"),
        };
        var root = rig.Bones.FindIndex(b => b.ParentIndex < 0);
        var ground = rig.Mesh.Min.Y;
        var radius = 0.6f * h;
        var tiles = new List<Canvas>();
        if (run != null)
        {
            var sourceRoot = run.Source[root] >= 0 ? run.Source[root] : 0;
            float top = run.SourceRest.Max(p => p.Y), bottom = run.SourceRest.Min(p => p.Y);
            var size = (rig.Head.Max(p => p.Y) - ground) / MathF.Max(1e-5f, top - bottom);
            foreach (var f in picks)
            {
                var canvas = new Canvas(tileWidth, tileHeight, RigRender.Background) { Depth = null };
                var joints = run.SourcePos[f];
                var centre = new Vector3(joints[sourceRoot].X, bottom + 0.5f * h / size, joints[sourceRoot].Z);
                var right = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, back));
                var up = Vector3.Cross(back, right);
                var scale = MathF.Min(tileWidth, tileHeight) * 0.5f / radius * size;
                Vector2 Project(Vector3 p) => new(tileWidth * 0.5f + Vector3.Dot(p - centre, right) * scale, tileHeight * 0.5f - Vector3.Dot(p - centre, up) * scale);
                var floor = Project(new Vector3(centre.X, bottom, centre.Z));
                canvas.Line(0, floor.Y, tileWidth, floor.Y, 1, new Rgba32(70, 74, 84));
                for (var i = 0; i < joints.Length; i++)
                {
                    var p = run.Clip.Parents[i];
                    if (p < 0 || (run.Clip.Parents[p] < 0 && !run.Source.Contains(p))) continue;      // not the line from a scene root to the hips
                    Vector2 a = Project(joints[p]), b = Project(joints[i]);
                    var name = ClipNames.Canonical(run.Clip.Names[i]);
                    var tint = name.StartsWith("left", StringComparison.Ordinal) ? new Rgba32(255, 150, 90) : name.StartsWith("right", StringComparison.Ordinal) ? new Rgba32(110, 190, 255) : new Rgba32(240, 240, 240);
                    canvas.Line(a.X, a.Y, b.X, b.Y, 2f, tint);
                }
                canvas.Text(6, 6, $"SOURCE F{f}", new Rgba32(255, 255, 255), 1, new Rgba32(0, 0, 0));
                tiles.Add(canvas);
            }
        }
        foreach (var f in picks)
        {
            var (figure, colours) = drawn?.Invoke(f) ?? (play, null);
            var posed = figure.Skin(f);
            var view = new View { Name = viewName, Back = back, Centre = new Vector3(play.Heads[f][root].X, ground + 0.5f * h, play.Heads[f][root].Z), Radius = radius };
            var marks = string.Join(" ", play.Markers.Where(m => (int)m.Frame == f).Select(m => m.Name.ToUpperInvariant()));
            var canvas = RigRender.Shot(figure.Rig, view, new ShotOptions { Width = tileWidth, Height = tileHeight, TriColour = colours, Positions = posed.P, Heads = posed.Heads, Tails = posed.Tails, Labels = "none", Bones = bones });
            var right = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, back));
            var up = Vector3.Cross(back, right);
            var floorY = tileHeight * 0.5f - Vector3.Dot(new Vector3(0, ground, 0) - new Vector3(0, view.Centre.Value.Y, 0), up) * (MathF.Min(tileWidth, tileHeight) * 0.5f / radius);
            canvas.Line(0, floorY, tileWidth, floorY, 1, new Rgba32(70, 74, 84));
            canvas.Text(6, 6, $"F{f}{(marks.Length > 0 ? " " + marks : "")}", new Rgba32(255, 255, 255), 1, new Rgba32(0, 0, 0));
            tiles.Add(canvas);
        }
        return RigRender.Sheet(title, tiles, picks.Count);
    }
}
