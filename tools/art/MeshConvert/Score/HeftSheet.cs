using System.Numerics;
using SixLabors.ImageSharp.PixelFormats;

namespace MeshConvert.AutoRig;

// rig heft --sheet: per clip, a strip of it from the side with the centre of mass (a red disc),
// its path over the clip (a red line), the feet down (green on the floor line), and under it the
// push from the ground over the clip (1 = his weight, 0 = falling); one column a mesh (the one
// against first), the same frames and cameras.
public static class HeftSheet
{
    private const int TileW = 170, TileH = 230, Tiles = 6, CurveH = 110, LabelH = 22;
    private static readonly Rgba32 Red = new(255, 70, 60), Green = new(90, 220, 110), Grey = new(90, 96, 108), White = new(235, 235, 235), Blue = new(120, 190, 255);

    public static Canvas Of(List<(string Label, ThroughScan.Scene Scene, HeftReport Report, float Scale)> sides, string[]? clips)
    {
        // The clips shown: those named, else the walk, the run and the clip with the fastest swing, as all sides have them.
        var common = sides.Select(s => s.Report.Clips.Select(c => c.Clip).ToHashSet()).Aggregate((a, b) => { a.IntersectWith(b); return a; });
        var shown = clips?.Where(common.Contains).ToList() ?? [.. new[] { "walk", "run", "slam" }.Where(common.Contains)];
        if (shown.Count == 0) shown = [.. common.Take(3)];
        var columnW = Tiles * TileW;
        var rowH = LabelH + TileH + CurveH;
        var sheet = new Canvas(columnW * sides.Count + 10 * (sides.Count - 1), 30 + rowH * shown.Count, RigRender.Background);
        sheet.Text(8, 8, "rig heft: the centre of mass (red) and its path, the feet down (green), the push from the ground under it (1 = his weight)", White, 1);
        for (var s = 0; s < sides.Count; s++)
            for (var r = 0; r < shown.Count; r++)
            {
                var (label, scene, report, scale) = sides[s];
                var clip = report.Clips.First(c => c.Clip == shown[r]);
                var row = Row(scene, ScoreClips.Load(scene.Rig, clip.Clip).Single(), clip, scale, $"{label}: {clip.Clip}");
                sheet.Blit(row, s * (columnW + 10), 30 + r * rowH);
            }
        return sheet;
    }

    private static Canvas Row(ThroughScan.Scene scene, ScoreClip clip, HeftClip heft, float scale, string title)
    {
        var rig = scene.Rig;
        var play = clip.Play;
        var n = play.Frames;
        var h = rig.Mesh.H;
        var ground = rig.Mesh.Min.Y;
        var row = new Canvas(Tiles * TileW, LabelH + TileH + CurveH, RigRender.Background);
        row.Text(4, 4, title, White, 1);
        var picks = Enumerable.Range(0, Tiles).Select(k => (int)Math.Round(k * (n - 1) / (double)(Tiles - 1))).ToList();
        var back = Vector3.UnitX;           // from his left: forward (-Z) runs across
        var right = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, back));
        var up = Vector3.Cross(back, right);
        var radius = 0.62f * h;
        var root = rig.Bones.FindIndex(b => b.ParentIndex < 0);
        for (var t = 0; t < picks.Count; t++)
        {
            var f = picks[t];
            var posed = play.Skin(f);
            var centre = new Vector3(play.Heads[f][root].X, ground + 0.5f * h, play.Heads[f][root].Z);
            var view = new View { Name = "left", Back = back, Centre = centre, Radius = radius };
            var tile = RigRender.Shot(rig, view, new ShotOptions { Width = TileW, Height = TileH, Positions = posed.P, Heads = posed.Heads, Tails = posed.Tails, Labels = "none", Bones = false });
            var k = MathF.Min(TileW, TileH) * 0.5f / radius;
            Vector2 Project(Vector3 p) => new(TileW * 0.5f + Vector3.Dot(p - centre, right) * k, TileH * 0.5f - Vector3.Dot(p - centre, up) * k);
            var floor = Project(new Vector3(centre.X, ground, centre.Z)).Y;
            tile.Line(0, floor, TileW, floor, 1, Grey);
            // The path of the centre over the whole clip, as seen from this frame's camera.
            for (var g = 1; g < n; g++)
            {
                var a = Project(heft.Com[g - 1] / scale);
                var b = Project(heft.Com[g] / scale);
                tile.Line(a.X, a.Y, b.X, b.Y, 1, Red, float.MaxValue, float.MaxValue, 0);
            }
            // The feet down: their soles on the floor line.
            var soles = FootScan.Soles(rig);
            for (var side = 0; side < 2; side++)
                if (heft.Down[f][side] && soles.TryGetValue(side == 0 ? "left" : "right", out var sole))
                {
                    var xs = sole.Select(v => Project(posed.P[v]).X).ToList();
                    tile.Line(xs.Min(), floor, xs.Max(), floor, 4, Green);
                }
            var c = Project(heft.Com[f] / scale);
            var foot = Project(new Vector3(heft.Com[f].X / scale, ground, heft.Com[f].Z / scale));
            tile.Line(c.X, c.Y, foot.X, foot.Y, 1, Red, float.MaxValue, float.MaxValue, 0);
            tile.Disc(c.X, c.Y, 5, Red);
            var marks = string.Join(" ", play.Markers.Where(m => (int)m.Frame == f).Select(m => m.Name.ToUpperInvariant()));
            tile.Text(4, 4, $"F{f}{(marks.Length > 0 ? " " + marks : "")}", White, 1, new Rgba32(0, 0, 0));
            row.Blit(tile, t * TileW, LabelH);
        }
        // The push over the clip: -0.5 .. 2.5 of his weight.
        var top = LabelH + TileH;
        var w = Tiles * TileW;
        float X(int f) => 8 + (w - 16) * f / (float)Math.Max(1, n - 1);
        float Y(float p) => top + CurveH - 14 - (Math.Clamp(p, -0.5f, 2.5f) + 0.5f) / 3f * (CurveH - 24);
        row.Line(8, Y(0), w - 8, Y(0), 1, Grey);
        row.Line(8, Y(1), w - 8, Y(1), 1, new Rgba32(140, 140, 150));
        row.Text(10, (int)Y(1) - 10, "1", White, 1);
        row.Text(10, (int)Y(0) - 10, "0", White, 1);
        for (var f = 0; f < n; f++)
            for (var side = 0; side < 2; side++)
                if (heft.Down[f][side])
                    row.Rect((int)X(f), top + CurveH - 10 + side * 4, Math.Max(2, (int)(X(1) - X(0)) + 1), 3, Green);
        for (var f = 1; f < n; f++)
            row.Line(X(f - 1), Y(heft.Push[f - 1]), X(f), Y(heft.Push[f]), 2, Blue);
        foreach (var f in picks)
            row.Line(X(f), top + 4, X(f), top + 10, 1, White);
        row.Text(w - 230, top + 4, $"push {heft.Push.Min():0.00} .. {heft.Push.Max():0.00} of his weight", White, 1);
        return row;
    }
}
