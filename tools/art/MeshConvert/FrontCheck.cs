//
//  Which side of a model its pictures show: the --front (and --view) to convert it with.
//
//    MeshConvert front-check <model.fbx|.glb|.mesh> [<view>=]<picture.png> ... [--png check.png] [--threshold 40]
//
//  <view> is the side of the character the picture shows (front, left, back, right; front when
//  not given). A model made from one picture takes that picture as its front, but where the file
//  puts it differs: many generators' multi-view models face the file's +x, and one made from a single
//  picture may stand turned some degrees between two axes.
//
//  For each picture and every SweepStep degrees, the model is turned as the converter turns it
//  (--front <angle>: the side that many degrees from +z toward +x to +Z) and its silhouette seen
//  from +Z (the picture's right +X) laid over the picture's mask (PictureBox.Mask), scaled to the
//  mask's height and centred on it; the overlap is the share of the two that coincide
//  (intersection over union). The pictures' overlaps are averaged at the angle each view says is
//  the character's front (a left view's side is 90 degrees on from the front). The answer is the
//  named front (+z, +x, -x, -z) nearest the best angle, or the angle itself when it fits clearly
//  better (AngleGain). Notes: an outline that fits as well from the opposite side (a helmet seen
//  from the front: give a side view too), a weak fit (Weak: the service re-posed the item).
//  With one picture of another view the answer is also given as --front <side> --view <view>:
//  the same turn. Prints "RESULT {json}"; --png draws the overlays, a row a picture (white: both,
//  red: the picture only, blue: the model only).
//

using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace MeshConvert;

public static class FrontCheck
{
    public static readonly string[] Fronts = ["+z", "+x", "-x", "-z"];
    // The grid the two outlines are compared on: this many cells along the longer side of the
    // picture's box.
    public const int Cells = 320;
    public const int SweepStep = 5;
    // An angle off the four fronts is the answer when it fits this much better than the nearest
    // (the wrist wrap's 65 degrees: 0.31 better); a smaller gain is only noted (a re-posed band
    // foreshortened by a turn fits a little better too: the foot wrap's 0.06).
    public const double AngleGain = 0.1, AngleNote = 0.03;
    // The opposite side fits within this: the outline is the same mirrored.
    public const double MirrorTie = 0.02;
    public const double Weak = 0.8;

    public static PolyMesh LoadMesh(string path)
    {
        if (path.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase)) return Fbx.FbxModel.Load(path).Mesh;
        if (path.EndsWith(".glb", StringComparison.OrdinalIgnoreCase)) return SourceModel.FromGlb(Glb.Load(path)).Mesh;
        var text = MeshText.Read(path);
        var mesh = new PolyMesh();
        mesh.Positions.AddRange(text.Vertices);
        foreach (var group in text.Groups)
            foreach (var face in group.Faces)
                mesh.AddFace(face.Vertices, new Vector2[face.Vertices.Length], -1);
        return mesh;
    }

    // A front as an angle from +z toward +x; a view's side, degrees on from the character's front.
    public static double FrontAngle(string front) => front switch { "+x" => 90, "-z" => 180, "-x" => 270, _ => 0 };
    public static double ViewAngle(string view) => view switch { "left" => 90, "back" => 180, "right" => 270, _ => 0 };

    // a - b, -180..180.
    private static double Delta(double a, double b) => ((a - b) % 360 + 540) % 360 - 180;

    private static string Angle(double a)
    {
        a = ((a % 360) + 360) % 360;
        var named = Fronts.FirstOrDefault(f => Math.Abs(Delta(a, FrontAngle(f))) < 0.01);
        return named ?? a.ToString("0.#", CultureInfo.InvariantCulture);
    }

    private sealed class Picture
    {
        public string View = "", Path = "";
        public PictureMask Mask = new();
        public int W, H;                    // the grid
        public double X0, Y0, Step;
        public bool[] Grid = [];
        public double[] Sweep = [];         // the overlap with the file's side at i * SweepStep facing the viewer
    }

    public static JsonObject Run(string modelPath, IReadOnlyList<(string View, string Path)> inputs, double threshold, string? png, Action<string> info)
    {
        if (inputs.Count == 0) throw new ArgumentException("front-check: a picture");
        var (mesh, _) = LoadMesh(modelPath).Triangulated();
        var pictures = new List<Picture>();
        foreach (var (view, path) in inputs)
        {
            if (!PictureBox.Views.Contains(view)) throw new ArgumentException($"front-check: view {view}: {string.Join(", ", PictureBox.Views)}");
            using var image = Image.Load<Rgb24>(path);
            var mask = PictureBox.Mask(image, threshold);
            if (mask.Empty) throw new ArgumentException($"front-check: nothing but background in {path}");
            int pw = mask.Right - mask.Left, ph = mask.Bottom - mask.Top;
            // The grid: the picture's box with a margin, Cells along its longer side.
            var step = Math.Max(pw, ph) / (double)Cells;
            var margin = Cells / 4;
            var pic = new Picture
            {
                View = view, Path = System.IO.Path.GetFullPath(path), Mask = mask, Step = step,
                W = (int)Math.Ceiling(pw / step) + 2 * margin, H = (int)Math.Ceiling(ph / step) + 2 * margin,
                X0 = mask.Left - margin * step, Y0 = mask.Top - margin * step,
            };
            pic.Grid = new bool[pic.W * pic.H];
            for (var j = 0; j < pic.H; j++)
                for (var i = 0; i < pic.W; i++)
                {
                    int x = (int)(pic.X0 + (i + 0.5) * step), y = (int)(pic.Y0 + (j + 0.5) * step);
                    pic.Grid[j * pic.W + i] = (uint)x < (uint)mask.W && (uint)y < (uint)mask.H && mask.Mask[y * mask.W + x];
                }
            pic.Sweep = Enumerable.Range(0, 360 / SweepStep).Select(k => Overlap(mesh, pic, k * (double)SweepStep).Score).ToArray();
            pictures.Add(pic);
        }
        // The character's front at angle a: each picture's side at a + its view's angle.
        double Score(double front) => pictures.Average(p => p.Sweep[(int)Math.Round(((front + ViewAngle(p.View)) % 360 + 360) % 360 / SweepStep) % p.Sweep.Length]);
        var sweep = Enumerable.Range(0, 360 / SweepStep).Select(k => (Angle: k * (double)SweepStep, Score: Score(k * (double)SweepStep))).ToList();
        var scores = new JsonArray();
        foreach (var front in Fronts)
        {
            var per = string.Join(", ", pictures.Select(p => $"{p.View} {p.Sweep[(int)(((FrontAngle(front) + ViewAngle(p.View)) % 360) / SweepStep)]:0.000}"));
            scores.Add(new JsonObject { ["front"] = front, ["overlap"] = Math.Round(Score(FrontAngle(front)), 3) });
            info($"--front {front}: overlap {Score(FrontAngle(front)):0.000}" + (pictures.Count > 1 ? $" ({per})" : ""));
        }
        var peak = sweep.MaxBy(s => s.Score);
        var nearest = Fronts.MinBy(f => Math.Abs(Delta(peak.Angle, FrontAngle(f))))!;
        var nearestScore = Score(FrontAngle(nearest));
        var turned = peak.Score - nearestScore > AngleGain;
        var answer = turned ? peak.Angle : FrontAngle(nearest);
        var answerScore = Score(answer);
        var opposite = Score(peak.Angle + 180);
        var mirror = peak.Score - opposite < MirrorTie;
        info($"turned every {SweepStep} degrees: the best overlap is {peak.Score:0.000} with the character's front on the file's side {peak.Angle:0} degrees " +
             $"from +z toward +x (+x is 90, -z 180, -x 270), {Math.Abs(Delta(peak.Angle, FrontAngle(nearest))):0} off {nearest} ({nearestScore:0.000})");
        var notes = new List<string>();
        if (!turned && peak.Score - nearestScore > AngleNote)
            notes.Add($"turned {Delta(peak.Angle, FrontAngle(nearest)):0} degrees from {nearest} it fits a little better ({peak.Score:0.000} against {nearestScore:0.000}): " +
                      $"a part re-posed (a turn foreshortens it) or the whole item turned; --front {Angle(peak.Angle)} if the overlays say so");
        if (turned) notes.Add($"the model stands turned {Delta(peak.Angle, FrontAngle(nearest)):0} degrees about the vertical from its {nearest} side (or leans into the depth): --front {Angle(answer)} turns it by the angle");
        if (mirror) notes.Add($"from the opposite side ({Angle(peak.Angle + 180)}) the outline is the mirror image and fits as well ({opposite:0.000}): an outline cannot tell this item's front from its back; " +
                              (pictures.All(p => p.View is "front" or "back") ? "give a side view too (left=<picture>)" : "look at the textured render"));
        if (answerScore < Weak) notes.Add($"an overlap of {answerScore:0.00} only: the service re-posed the item (a band or tube at another angle), or a picture is not the one it was made from; look at the overlays (--png)");
        var command = $"--front {Angle(answer)}";
        var single = pictures.Count == 1 && pictures[0].View != "front" ? $"--front {Angle(answer + ViewAngle(pictures[0].View))} --view {pictures[0].View}" : null;
        info($"convert with {command}" + (single != null ? $", the same turn as {single} (the {pictures[0].View} picture shows the file's {Angle(answer + ViewAngle(pictures[0].View))} side)" : ""));
        foreach (var note in notes) info("note: " + note);
        var result = new JsonObject
        {
            ["model"] = System.IO.Path.GetFullPath(modelPath), ["front"] = Angle(answer), ["overlap"] = Math.Round(answerScore, 3),
            ["nearest"] = nearest, ["bestAngle"] = peak.Angle, ["bestAngleOverlap"] = Math.Round(peak.Score, 3), ["offAngle"] = Delta(peak.Angle, FrontAngle(nearest)),
            ["mirrorAmbiguous"] = mirror, ["scores"] = scores, ["sweepStep"] = SweepStep,
            ["sweep"] = new JsonArray(sweep.Select(s => (JsonNode?)Math.Round(s.Score, 3)).ToArray()),
            ["pictures"] = new JsonArray(pictures.Select(p => (JsonNode?)new JsonObject
            {
                ["view"] = p.View, ["picture"] = p.Path,
                ["pixels"] = new JsonObject { ["left"] = p.Mask.Left, ["top"] = p.Mask.Top, ["width"] = p.Mask.Right - p.Mask.Left, ["height"] = p.Mask.Bottom - p.Mask.Top },
                ["overlap"] = Math.Round(p.Sweep[(int)Math.Round(((answer + ViewAngle(p.View)) % 360) / SweepStep) % p.Sweep.Length], 3),
                ["side"] = Angle(answer + ViewAngle(p.View)),
            }).ToArray()),
            ["notes"] = new JsonArray(notes.Select(n => (JsonNode?)n).ToArray()),
        };
        if (single != null) result["withView"] = single;
        if (png != null)
        {
            Draw(mesh, pictures, turned ? [.. Fronts.Select(FrontAngle), answer] : [.. Fronts.Select(FrontAngle)], png, modelPath);
            result["png"] = System.IO.Path.GetFullPath(png);
        }
        return result;
    }

    // The model's outline turned so the file's side `angle` degrees from +z toward +x faces the
    // viewer, over the picture's grid, and their overlap.
    private static (double Score, bool[] Model) Overlap(PolyMesh mesh, Picture pic, double angle)
    {
        // Turned as the converter turns it (--front <angle>), seen from +Z: x right, y up.
        var points = mesh.Positions.Select(p => Converter.TurnAngle(p, angle)).ToList();
        float lo = points.Min(p => p.Y), hi = points.Max(p => p.Y), left = points.Min(p => p.X), right = points.Max(p => p.X);
        var mask = pic.Mask;
        var k = (mask.Bottom - mask.Top) / (double)(hi - lo);      // picture pixels a metre, by height
        var cx = (mask.Left + mask.Right) * 0.5;
        var mid = (left + right) * 0.5;
        Vector2 Grid(Vector3 p) => new((float)((cx + (p.X - mid) * k - pic.X0) / pic.Step), (float)((mask.Bottom - (p.Y - lo) * k - pic.Y0) / pic.Step));
        var model = new bool[pic.W * pic.H];
        for (var f = 0; f < mesh.FaceCount; f++)
            Fill(model, pic.W, pic.H, Grid(points[mesh.V(f, 0)]), Grid(points[mesh.V(f, 1)]), Grid(points[mesh.V(f, 2)]));
        int both = 0, either = 0;
        for (var i = 0; i < model.Length; i++)
        {
            if (pic.Grid[i] && model[i]) both++;
            if (pic.Grid[i] || model[i]) either++;
        }
        return (either > 0 ? both / (double)either : 0, model);
    }

    // A row a picture, a column a front (the character's), the outlines over each other.
    private static void Draw(PolyMesh mesh, List<Picture> pictures, double[] fronts, string png, string modelPath)
    {
        const int gap = 6, top = 30;
        int w = pictures.Max(p => p.W), h = pictures.Max(p => p.H);
        var sheet = new Canvas(fronts.Length * (w + gap) + gap, top + pictures.Count * (h + gap), new Rgba32(18, 18, 22));
        sheet.Text(8, 8, $"front-check: {System.IO.Path.GetFileName(modelPath)}, a row a picture, a column a --front (white both, red picture only, blue model only)", new Rgba32(255, 255, 255), 2);
        for (var r = 0; r < pictures.Count; r++)
        {
            var pic = pictures[r];
            for (var c = 0; c < fronts.Length; c++)
            {
                var (score, model) = Overlap(mesh, pic, fronts[c] + ViewAngle(pic.View));
                var tile = new Canvas(pic.W, pic.H, new Rgba32(60, 60, 64));
                for (var i = 0; i < model.Length; i++)
                    tile.Pixels[i] = (pic.Grid[i], model[i]) switch
                    {
                        (true, true) => new Rgba32(235, 235, 235), (true, false) => new Rgba32(230, 60, 50), (false, true) => new Rgba32(60, 120, 255), _ => tile.Pixels[i],
                    };
                tile.Text(4, 4, $"{pic.View}, --front {Angle(fronts[c])}: {score:0.000}", new Rgba32(255, 255, 255), 2, new Rgba32(0, 0, 0));
                sheet.Blit(tile, gap + c * (w + gap), top + r * (h + gap));
            }
        }
        sheet.Save(png);
    }

    // A triangle filled into a grid of cells (a cell whose centre is inside).
    private static void Fill(bool[] grid, int w, int h, Vector2 a, Vector2 b, Vector2 c)
    {
        var area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        if (MathF.Abs(area) < 1e-9f) return;
        int x0 = Math.Max(0, (int)MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X)))), x1 = Math.Min(w - 1, (int)MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X))));
        int y0 = Math.Max(0, (int)MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, c.Y)))), y1 = Math.Min(h - 1, (int)MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, c.Y))));
        for (var y = y0; y <= y1; y++)
            for (var x = x0; x <= x1; x++)
            {
                float px = x + 0.5f, py = y + 0.5f;
                var w0 = ((c.X - b.X) * (py - b.Y) - (c.Y - b.Y) * (px - b.X)) / area;
                var w1 = ((a.X - c.X) * (py - c.Y) - (a.Y - c.Y) * (px - c.X)) / area;
                if (w0 < 0 || w1 < 0 || w0 + w1 > 1) continue;
                grid[y * w + x] = true;
            }
    }
}
