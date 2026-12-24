//
//  Review renders (glb's sheet and --sheet) on a small software rasterizer (z-buffer, 2x supersampled, a view-space studio-like
//  light, smooth normals by angle).
//
//    MeshConvert render <in.glb|in.fbx|in.mesh> <out_prefix> [--size 512] [--modes textured,clay,wire] [--views a,b,c,d,t] [--palette p]
//    MeshConvert render <model> [<model> ...] --sheet <png> [--labels a,b] [--tiles <prefix>] [--modes ...] [--views ...] [--size 320]
//
//  Writes <out_prefix>_<mode>_{a,b,c,d,t}.png: a = front three-quarter, b = back three-quarter,
//  c = side (the right, seen from -X), d = front, t = straight down and orthographic (the back up the picture). "textured" is
//  the GLB's or FBX's base colour texture or the .mesh's gradients (each face its gradient's colour
//  at its tone), "clay" one colour darkened in creases, "wire" the clay with the faces' own edges
//  drawn over it (a quad's four, not the diagonal it is drawn with; a .mesh's sharp edges blue):
//  the topology someone will clean up by hand. A polygon is drawn as the triangles the editor's
//  importer cuts it into (Geometry.Triangulate). Prints "STATS {json}" (objects, verts, tris, size
//  in Z-up order (x, depth, height); with polygons also faces, quads, ngons).
//  --sheet puts the tiles of one or more models into one picture, a row a model and mode, a column
//  a view, each tile labelled (model, mode, view), and prints "RESULT {json}" (the sheet's path,
//  its rows, the tiles written with --tiles, each model's stats).
//

using System.Numerics;
using System.Text.Json.Nodes;
using NoZ.Editor.Graphics3D;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace MeshConvert;

public static class Render
{
    public static readonly (string Name, double? Azimuth, double Elevation)[] Views =
        [("a", -35, 20), ("b", 145, 20), ("c", -90, 5), ("d", 0, 5), ("t", null, 90), ("e", 180, 5), ("f", 90, 5)];

    // The views' names in words (--views takes either): e the back (from -Z), f the left side (from +X).
    public static readonly Dictionary<string, string> ViewWords = new()
    {
        ["front"] = "d", ["right"] = "c", ["back"] = "e", ["left"] = "f", ["front34"] = "a", ["back34"] = "b", ["top"] = "t",
    };

    public static string ViewName(string word) => ViewWords.TryGetValue(word, out var v) ? v : word;

    // The default views (`--views` left out): the five there were before e and f.
    public static readonly string[] DefaultViews = ["a", "b", "c", "d", "t"];

    public const string ViewsText = "a, b front and back three-quarter, c the right side (from -X), d the front, t from above, e the back, f the left side (from +X)";

    // A close-up row of a sheet: the box it frames, its own views, its name in the labels.
    public sealed record Close(Vector3 Lo, Vector3 Hi, IReadOnlyList<string> Views, string Name);

    private static readonly Vector3 Background = new(0.82f, 0.82f, 0.84f);
    private static readonly Vector3 Clay = new(0.75f, 0.72f, 0.68f);

    private static readonly Vector3 Wire = new(0.10f, 0.10f, 0.11f);
    private static readonly Vector3 WireSharp = new(0.05f, 0.35f, 0.85f);

    // A flat face needs only one lookup. For painted corners interpolate the tone
    // before sampling the palette, as the importer does with the gradient UVs.
    private readonly record struct Paint(Vector3 Flat, Vector3[]? Ramp = null, Vector3 Tones = default)
    {
        // MeshPaletteDocument uses a 256-pixel gradient, inset by four texels at both ends.
        public const int Width = 256;
        public const int Inset = 4;

        public Vector3 Sample(float b0, float b1, float b2)
        {
            if (Ramp == null) return Flat;
            var u = Inset - 0.5f + (b0 * Tones.X + b1 * Tones.Y + b2 * Tones.Z) * (Width - 2 * Inset);
            var i = (int)u;
            return Vector3.Lerp(Ramp[i], Ramp[i + 1], u - i);
        }
    }

    private sealed class Model
    {
        public PolyMesh Mesh = new();                // triangles
        public Paint[] FaceColour = [];              // a .mesh: per triangle
        public List<ModelMaterial>? Materials;       // a GLB or an FBX: textured per pixel
        public Vector3[] CornerNormals = [];
        public double[] Cavity = [];
        public int Vertices;
        // The faces as the file has them (polygons), and their edges for the wire.
        public int Faces, Quads, Ngons;
        public List<(int A, int B, bool Sharp)> Edges = [];
        // `island_normals`: each triangle's island, and how far its corners turn to the island's normal (null: off).
        public int[]? Island;
        public float IslandStrength;
        public List<int> TriangleFace = [];          // a .mesh: the face each triangle is cut from
    }

    // How a call's models are drawn: given along with the call, so nothing of it is left for the next one.
    public sealed record Options
    {
        // A close-up: the camera framed on this box, and only what comes near it drawn (null: the whole model).
        public (Vector3 Lo, Vector3 Hi)? Box;
        // The side an .fbx's or .glb's front is on (+x, -x, +z, -z): turned to face +z, as `fbx --front` does, so it shares views with its .mesh.
        public string? Front;
        // --pose <name> | --clip <name>@<frame> (with --poses <file>): a rigged .mesh, a worn item or a
        // kit drawn posed (each .mesh model of the call that has bones). A kit is drawn as composed: the
        // body without the faces under its items, then each item.
        public string? Pose, Clip, PosesFile;
        // --props 0: a kit without what it holds and carries (Held.cs; drawn by default, a thrown one gone from its hand where the clip throws it).
        public bool Bare;
        // --islands <strength>: a .mesh drawn as if it said `island_normals <strength>` (null: what it says).
        public float? Islands;
    }

    public static JsonObject Run(string input, string prefix, int size, IReadOnlyList<string> modes, string palettePath, IReadOnlyList<string>? views = null, Options? options = null)
    {
        options ??= new();
        var (model, stats) = Load(input, palettePath, options);
        var (lo, hi) = options.Box ?? model.Mesh.Bounds();
        var dir = Path.GetDirectoryName(Path.GetFullPath(prefix));
        if (dir != null) Directory.CreateDirectory(dir);
        foreach (var mode in modes)
            foreach (var view in Views.Where(v => views == null ? DefaultViews.Contains(v.Name) : views.Contains(v.Name)))
                Draw(model, mode, view, size, lo, hi, options.Box).SaveAsPng($"{prefix}_{mode}_{view.Name}.png");
        return stats;
    }

    public static readonly string[] ViewNames = [.. Views.Select(v => v.Name)];

    // One picture of several models: a row a model and mode (one model: a row a mode), a column a
    // view, each tile labelled with the row's name, the mode and the view. `labels` names the rows'
    // models (default: the file names). With `tilesPrefix`, each tile is written too, as
    // <prefix>_<label>_<mode>_<view>.png. Returns the sheet's path, its rows, the tiles written
    // and each model's stats.
    public static JsonObject Sheet(IReadOnlyList<string> inputs, IReadOnlyList<string> labels, string sheet, int size, IReadOnlyList<string> modes,
        IReadOnlyList<string> views, string palettePath, string? tilesPrefix = null, IReadOnlyList<Close>? closes = null, Options? options = null)
    {
        options ??= new();
        const int gap = 4, top = 30;
        List<(string Name, double? Azimuth, double Elevation)> Pick(IReadOnlyList<string> names) => Views.Where(v => names.Contains(v.Name)).OrderBy(v => names.ToList().IndexOf(v.Name)).ToList();
        var picked = Pick(views);
        closes ??= [];
        var rows = inputs.Count * modes.Count * (1 + closes.Count);
        var columns = Math.Max(picked.Count, closes.Count == 0 ? 0 : closes.Max(c => Pick(c.Views).Count));
        var canvas = new AutoRig.Canvas(columns * (size + gap) + gap, top + rows * (size + gap), new Rgba32(18, 18, 22));
        var extra = picked.Any(v => v.Name is "e" or "f") || closes.Any(c => c.Views.Any(v => v is "e" or "f"));
        var title = inputs.Count == 1 ? $"{labels[0]}: {string.Join(", ", modes)}; views {string.Join(" ", picked.Select(v => v.Name))} " +
            (extra ? $"({ViewsText})" : "(a, b front and back three-quarter, c the right side (from -X), d the front, t from above)") :
            $"{inputs.Count} models: a row a model and mode; views {string.Join(" ", picked.Select(v => v.Name))} " +
            (extra ? "(a, b three-quarters, c right side, d front, t above, e back, f left side)" : "(a, b three-quarters, c right side, d front, t above)");
        if (closes.Count > 0) title += $"; then {closes.Count} close-up row{(closes.Count == 1 ? "" : "s")} a model and mode";
        canvas.Text(8, 8, title, new Rgba32(255, 255, 255), 2);
        var stats = new JsonObject();
        var rowList = new JsonArray();
        var tiles = new JsonArray();
        var row = 0;
        for (var i = 0; i < inputs.Count; i++)
        {
            var (model, s) = Load(inputs[i], palettePath, options);
            stats[labels[i]] = s;
            var (lo, hi) = options.Box ?? model.Mesh.Bounds();
            var passes = new List<(string Label, (Vector3 Lo, Vector3 Hi)? Near, Vector3 Lo, Vector3 Hi, List<(string Name, double? Azimuth, double Elevation)> Views)>
                { (labels[i], options.Box, lo, hi, picked) };
            foreach (var close in closes) passes.Add(($"{labels[i]} {close.Name}", (close.Lo, close.Hi), close.Lo, close.Hi, Pick(close.Views)));
            foreach (var pass in passes)
                foreach (var mode in modes)
                {
                    var entry = new JsonObject { ["row"] = row, ["model"] = Path.GetFullPath(inputs[i]), ["label"] = pass.Label, ["mode"] = mode };
                    if (pass.Near is { } near && !ReferenceEquals(pass.Views, picked)) entry["box"] = new JsonArray(J(near.Lo), J(near.Hi));
                    rowList.Add(entry);
                    for (var c = 0; c < pass.Views.Count; c++)
                    {
                        using var image = Draw(model, mode, pass.Views[c], size, pass.Lo, pass.Hi, pass.Near);
                        if (tilesPrefix != null)
                        {
                            var tile = Path.GetFullPath($"{tilesPrefix}_{string.Join("_", pass.Label.Split(Path.GetInvalidFileNameChars().Append('/').ToArray()))}_{mode}_{pass.Views[c].Name}.png");
                            Directory.CreateDirectory(Path.GetDirectoryName(tile)!);
                            image.SaveAsPng(tile);
                            tiles.Add(tile);
                        }
                        int x0 = gap + c * (size + gap), y0 = top + row * (size + gap);
                        for (var y = 0; y < size; y++)
                            for (var x = 0; x < size; x++)
                            {
                                var px = image[x, y];
                                canvas.Pixels[(y0 + y) * canvas.W + x0 + x] = new Rgba32(px.R, px.G, px.B);
                            }
                        canvas.Text(x0 + 4, y0 + 4, $"{pass.Label} {mode} {pass.Views[c].Name}", new Rgba32(255, 255, 255), size >= 384 ? 2 : 1, new Rgba32(0, 0, 0));
                    }
                    row++;
                }
        }
        canvas.Save(sheet);
        var result = new JsonObject
        {
            ["sheet"] = Path.GetFullPath(sheet), ["width"] = canvas.W, ["height"] = canvas.H, ["size"] = size,
            ["views"] = new JsonArray(picked.Select(v => (JsonNode?)v.Name).ToArray()), ["rows"] = rowList, ["stats"] = stats,
        };
        if (tilesPrefix != null) result["tiles"] = tiles;
        return result;
    }

    // A range sheet: the models as a player sees them in the game at each distance, a row a distance
    // and a column a model and view. A figure is drawn at its true size on a `screen` px tall screen
    // with a vertical field of view of `fov` degrees, from the eye at `eye` m above the floor, `d` m
    // away (the floor under the model at y 0), and drawn straight onto the ground colour: nothing is
    // cut from a backdrop, so a dark hood stays whole on dark ground. Each row's figures stand on one
    // line. Returns the sheet and each figure's height in px.
    public static JsonObject Range(IReadOnlyList<string> inputs, IReadOnlyList<string> labels, string sheet, IReadOnlyList<float> distances, IReadOnlyList<string> views,
        string mode, string palettePath, float fov, int screen, float eye, Vector3 ground, Options? options = null)
    {
        options ??= new();
        const int ss = 4, pad = 8, top = 30, left = 96, bottom = 34;
        var focal = 0.5f * screen / MathF.Tan(fov * MathF.PI / 360);
        var picked = views.Select(v => Views.First(x => x.Name == v)).ToList();
        if (picked.Any(v => v.Azimuth == null)) throw new ArgumentException("--range: views seen from the side (not t, from above)");
        var models = inputs.Select(i => Load(i, palettePath, options).Model).ToList();
        var columns = new List<(int Model, (string Name, double? Azimuth, double Elevation) View)>();
        for (var m = 0; m < models.Count; m++) foreach (var v in picked) columns.Add((m, v));
        // Per column and distance: the camera and the projected bounds (px from the screen's centre).
        (Vector3 Eye, Vector3 Right, Vector3 Up, Vector3 Forward) Camera(int m, double azimuth, float d)
        {
            var (lo, hi) = models[m].Mesh.Bounds();
            var centre = (lo + hi) * 0.5f;
            var a = azimuth * Math.PI / 180;
            var dir = new Vector3((float)Math.Sin(a), 0, (float)Math.Cos(a));
            var at = new Vector3(centre.X, eye, centre.Z) + dir * d;
            var forward = -dir;
            var right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
            return (at, right, Vector3.UnitY, forward);
        }
        var bounds = new (float X0, float Y0, float X1, float Y1)[distances.Count, columns.Count];
        for (var r = 0; r < distances.Count; r++)
            for (var c = 0; c < columns.Count; c++)
            {
                var (m, v) = columns[c];
                var cam = Camera(m, v.Azimuth!.Value, distances[r]);
                float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
                foreach (var q in models[m].Mesh.Positions)
                {
                    var p = q - cam.Eye;
                    var z = Vector3.Dot(p, cam.Forward);
                    if (z <= 1e-3f) continue;
                    var sx = Vector3.Dot(p, cam.Right) * focal / z;
                    var sy = -Vector3.Dot(p, cam.Up) * focal / z;
                    x0 = MathF.Min(x0, sx); x1 = MathF.Max(x1, sx); y0 = MathF.Min(y0, sy); y1 = MathF.Max(y1, sy);
                }
                // The floor under the model (y 0) at its distance: every figure of a row stands on it.
                y1 = MathF.Max(y1, eye * focal / distances[r]);
                bounds[r, c] = (x0, y0, x1, y1);
            }
        var colW = new int[columns.Count];
        for (var c = 0; c < columns.Count; c++)
        {
            var w = 0f;
            for (var r = 0; r < distances.Count; r++) w = MathF.Max(w, 2 * MathF.Max(MathF.Abs(bounds[r, c].X0), MathF.Abs(bounds[r, c].X1)));
            colW[c] = Math.Max(120, (int)MathF.Ceiling(w) + 2 * pad);
        }
        var rowTop = new float[distances.Count];
        var rowH = new int[distances.Count];
        for (var r = 0; r < distances.Count; r++)
        {
            float y0 = float.MaxValue, y1 = float.MinValue;
            for (var c = 0; c < columns.Count; c++) { y0 = MathF.Min(y0, bounds[r, c].Y0); y1 = MathF.Max(y1, bounds[r, c].Y1); }
            rowTop[r] = y0;
            rowH[r] = Math.Max(24, (int)MathF.Ceiling(y1 - y0) + 2 * pad);
        }
        var g = new Rgba32((byte)(ground.X * 255 + 0.5f), (byte)(ground.Y * 255 + 0.5f), (byte)(ground.Z * 255 + 0.5f));
        var title = $"at {string.Join(", ", distances.Select(d => $"{d:0.#}"))} m: a {screen} px tall screen, {fov:0.#} deg field of view, eye {eye:0.##} m; {mode}";
        var canvas = new AutoRig.Canvas(Math.Max(left + colW.Sum(), AutoRig.Canvas.TextWidth(title) + 16), top + rowH.Sum() + bottom, g);
        var white = new Rgba32(255, 255, 255);
        var black = new Rgba32(0, 0, 0);
        canvas.Rect(0, 0, canvas.W, top, white);
        canvas.Text(8, 8, title, black, AutoRig.Canvas.TextWidth(title, 2) <= canvas.W - 16 ? 2 : 1);
        canvas.Rect(0, canvas.H - bottom, canvas.W, bottom, white);
        var rows = new JsonArray();
        var y = top;
        for (var r = 0; r < distances.Count; r++)
        {
            var heights = new JsonObject();
            var x = left;
            for (var c = 0; c < columns.Count; c++)
            {
                var (m, v) = columns[c];
                var cam = Camera(m, v.Azimuth!.Value, distances[r]);
                int w = colW[c], h = rowH[r];
                // The screen's centre put at the cell's middle (x) and so that the row's top is `pad` down.
                float ox = 0.5f * w, oy = pad - rowTop[r];
                var colour = Raster(models[m], mode, cam.Eye, cam.Right, cam.Up, cam.Forward, false, w * ss, h * ss, ground, null, 1f,
                    (px, py, pz) => new Vector3((ox + px * focal / pz) * ss, (oy - py * focal / pz) * ss, pz), out var covered);
                for (var yy = 0; yy < h; yy++)
                    for (var xx = 0; xx < w; xx++)
                    {
                        var sum = Vector3.Zero;
                        for (var dy = 0; dy < ss; dy++)
                            for (var dx = 0; dx < ss; dx++) sum += colour[(yy * ss + dy) * w * ss + xx * ss + dx];
                        var cc = sum / (ss * ss) * 255f + new Vector3(0.5f);
                        canvas.Pixels[(y + yy) * canvas.W + x + xx] = new Rgba32((byte)cc.X, (byte)cc.Y, (byte)cc.Z);
                    }
                var (lo, hi) = models[m].Mesh.Bounds();
                heights[$"{labels[m]} {v.Name}"] = Math.Round(focal * (hi.Y - lo.Y) / distances[r], 1);
                x += w;
            }
            var first = heights.First().Value!.GetValue<double>();
            canvas.Text(8, y + rowH[r] / 2 - 12, $"{distances[r]:0.#} m", black, 2);
            canvas.Text(8, y + rowH[r] / 2 + 6, $"{first:0} px", black, 2);
            rows.Add(new JsonObject { ["distance"] = distances[r], ["figurePx"] = heights });
            y += rowH[r];
        }
        var lx = left;
        for (var c = 0; c < columns.Count; c++)
        {
            // The model's name, then the view, each on its own line (cut to the column).
            string Fit(string t) => t.Length * 6 > colW[c] - 8 ? t[..Math.Max(1, (colW[c] - 8) / 6)] : t;
            canvas.Text(lx + 4, canvas.H - bottom + 6, Fit(labels[columns[c].Model]), black);
            canvas.Text(lx + 4, canvas.H - bottom + 20, Fit(ViewWords.FirstOrDefault(k => k.Value == columns[c].View.Name).Key ?? columns[c].View.Name), black);
            lx += colW[c];
        }
        var dir2 = Path.GetDirectoryName(Path.GetFullPath(sheet));
        if (dir2 != null) Directory.CreateDirectory(dir2);
        canvas.Save(sheet);
        return new JsonObject
        {
            ["sheet"] = Path.GetFullPath(sheet), ["width"] = canvas.W, ["height"] = canvas.H, ["screen"] = screen, ["fov"] = fov, ["eye"] = eye,
            ["focalPx"] = Math.Round(focal, 1), ["rows"] = rows,
        };
    }

    // The model (a .mesh, .fbx or .glb) as drawn, and its stats.
    // `input`: one model, or several placed together as one scene ("a.mesh@x,y,z|b.mesh@x,y,z"; each
    // model's own origin moved to that place).
    private static (Model Model, JsonObject Stats) Load(string input, string palettePath, Options options)
    {
        var model = input.Contains('|') || Placed(input).At != null ? Scene(input, palettePath, options) : One(input, palettePath, options);
        var mesh = model.Mesh;
        if (mesh.FaceCount == 0) throw new ArgumentException($"No visible faces to render in {input}.");
        model.CornerNormals = CornerNormals(mesh, 30);
        if (model.Island is { } island)
        {
            var areas = Enumerable.Range(0, mesh.FaceCount).Select(f => Vector3.Cross(mesh.Positions[mesh.V(f, 1)] - mesh.Positions[mesh.V(f, 0)], mesh.Positions[mesh.V(f, 2)] - mesh.Positions[mesh.V(f, 0)])).ToArray();
            var normals = Array.ConvertAll(MeshIslands.Sums(island, island.Max() + 1, areas), MeshIslands.Normal);
            for (var f = 0; f < mesh.FaceCount; f++)
                if (island[f] >= 0)
                    for (var k = 0; k < 3; k++) model.CornerNormals[3 * f + k] = MeshIslands.Blend(model.CornerNormals[3 * f + k], normals[island[f]], model.IslandStrength);
        }
        model.Cavity = Converter.Cavity(mesh, Geometry.Edges(mesh));
        var (lo, hi) = mesh.Bounds();
        var stats = new JsonObject
        {
            ["objects"] = 1, ["verts"] = model.Vertices, ["tris"] = mesh.FaceCount,
            ["size"] = new JsonArray(Math.Round(hi.X - lo.X, 3), Math.Round(hi.Z - lo.Z, 3), Math.Round(hi.Y - lo.Y, 3)),
        };
        if (model.Quads + model.Ngons > 0)
        {
            stats["faces"] = model.Faces;
            stats["quads"] = model.Quads;
            stats["ngons"] = model.Ngons;
        }
        return (model, stats);
    }

    // "<model>@x,y,z[,yaw]" or "<model>@<box.json>" (Placement.cs).
    public static (string Path, Placement? At) Placed(string spec) => Placement.Split(spec);

    private static Model One(string input, string palettePath, Options options)
    {
        if (input.EndsWith(".mesh", StringComparison.OrdinalIgnoreCase))
            return options.Pose != null || options.Clip != null || Garment.Worn.Read(input) is { IsKit: true } ? FromRigged(input, palettePath, options) : FromMesh(input, palettePath, options.Islands);
        var model = FromSource(input.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase) ? Fbx.FbxModel.Load(input) : SourceModel.FromGlb(MeshConvert.Glb.Load(input)));
        if (options.Front is { } front && front != "+z")
        {
            // The named side turned to +z about y.
            var degrees = front switch { "+x" => -90f, "-x" => 90f, "-z" => 180f, _ => throw new ArgumentException("--front +x | -x | +z | -z") };
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, degrees * MathF.PI / 180);
            for (var i = 0; i < model.Mesh.Positions.Count; i++) model.Mesh.Positions[i] = Vector3.Transform(model.Mesh.Positions[i], turn);
        }
        return model;
    }

    // Several models as one: positions moved to their places, faces, colours and materials appended.
    private static Model Scene(string input, string palettePath, Options options)
    {
        var scene = new Model();
        var colours = new List<Paint>();
        foreach (var spec in input.Split('|'))
        {
            var (path, at) = Placed(spec);
            var m = One(path, palettePath, options);
            var start = scene.Mesh.Positions.Count;
            scene.Mesh.Positions.AddRange(m.Mesh.Positions.Select(p => at?.Apply(p) ?? p));
            scene.Mesh.Corners.AddRange(m.Mesh.Corners.Select(c => c + start));
            scene.Mesh.CornerUvs.AddRange(m.Mesh.CornerUvs.Count == m.Mesh.Corners.Count ? m.Mesh.CornerUvs : Enumerable.Repeat(Vector2.Zero, m.Mesh.Corners.Count));
            var materialStart = scene.Materials?.Count ?? 0;
            if (m.Materials != null) (scene.Materials ??= []).AddRange(m.Materials);
            foreach (var f in Enumerable.Range(0, m.Mesh.FaceCount))
            {
                var material = f < m.Mesh.FaceMaterial.Count ? m.Mesh.FaceMaterial[f] : -1;
                scene.Mesh.FaceMaterial.Add(material >= 0 ? material + materialStart : -1);
                colours.Add(m.FaceColour.Length > f ? m.FaceColour[f] : new Paint(Clay));
            }
            scene.Edges.AddRange(m.Edges.Select(e => (e.A + start, e.B + start, e.Sharp)));
            scene.Vertices += m.Vertices;
            scene.Faces += m.Faces;
            scene.Quads += m.Quads;
            scene.Ngons += m.Ngons;
        }
        scene.FaceColour = [.. colours];
        return scene;
    }

    // A GLB's triangles as they are; an FBX's polygons cut into the triangles they draw as.
    private static Model FromSource(SourceModel source)
    {
        var model = new Model { Materials = source.Materials };
        var polygons = source.Mesh;
        model.Mesh = polygons.Triangles ? polygons : polygons.Triangulated().Mesh;
        model.Vertices = polygons.Positions.Count;
        if (!polygons.Triangles) (_, model.Quads, model.Ngons) = polygons.FaceSizes();
        model.Faces = polygons.FaceCount;
        foreach (var (a, b, _) in Geometry.Edges(polygons)) model.Edges.Add((a, b, false));
        return model;
    }

    private static Model FromMesh(string path, string palettePath, float? islands)
    {
        var text = MeshText.Read(path, drawnOnly: true);
        var faces = text.Groups.SelectMany(g => g.Faces);
        var model = FromFaces(text.Vertices, faces, text.SharpEdges.Select(e => e.A < e.B ? (e.A, e.B) : (e.B, e.A)).ToHashSet(), palettePath);
        if ((islands ?? text.IslandNormals) is > 0f and { } strength)
        {
            var set = IslandMap.Of(text);
            model.Island = [.. model.TriangleFace.Select(f => set.Face[f])];
            model.IslandStrength = strength;
        }
        return model;
    }

    // A rigged .mesh, a worn item or a kit (composed), at rest or posed (Pose, Clip).
    private static Model FromRigged(string path, string palettePath, Options options)
    {
        var m = MeasureMesh.Load(path, options.Pose, options.Clip, options.PosesFile, props: !options.Bare);
        if (m.Rig == null) throw new ArgumentException($"{Path.GetFileName(path)} has no bones: --pose and --clip need a rigged mesh, a worn item or a kit");
        var file = m.File;
        var at = file.Vertices.Select((_, v) => m.P[m.Mesh.Weld[v]]).ToList();
        return FromFaces(at, file.Faces.Select((f, k) => new MeshFace { Vertices = f, Gradient = file.FaceGradients[k], Tone = k < file.FaceTones.Count && !float.IsNaN(file.FaceTones[k]) ? file.FaceTones[k] : MeshText.DefaultTone }), [], palettePath);
    }

    // A rigged surface's palette colour per triangle of its Mesh (one tone a face), for RigRender's pictures.
    public static Vector3[] TriangleColours(AutoRig.Rigged rig, string palettePath)
    {
        var palette = Palette.Load(palettePath);
        var seen = new Dictionary<(string, float), Vector3>();
        return [.. rig.Mesh.TriFace.Select(f =>
        {
            var k = rig.Mesh.FaceSource[f];
            var gradient = k < rig.File.FaceGradients.Count ? rig.File.FaceGradients[k] : "";
            if (gradient.Length == 0) return Clay;
            var tone = k < rig.File.FaceTones.Count && !float.IsNaN(rig.File.FaceTones[k]) ? rig.File.FaceTones[k] : MeshText.DefaultTone;
            if (seen.TryGetValue((gradient, tone), out var colour)) return colour;
            var (r, g, b) = Colour.LabToSrgbFit(palette.ColourAt(gradient, tone));
            return seen[(gradient, tone)] = new Vector3((float)r, (float)g, (float)b);
        })];
    }

    private static Model FromFaces(List<Vector3> vertices, IEnumerable<MeshFace> faces, HashSet<(int, int)> sharp, string palettePath)
    {
        var palette = Palette.Load(palettePath);
        var ramps = new Dictionary<string, Vector3[]>();
        Vector3 Sample(string gradient, double tone)
        {
            var (r, g, b) = Colour.LabToSrgbFit(palette.ColourAt(gradient, tone));
            return new Vector3((float)r, (float)g, (float)b);
        }

        Vector3[] Ramp(string gradient)
        {
            if (ramps.TryGetValue(gradient, out var row)) return row;
            row = new Vector3[Paint.Width];
            for (var i = 0; i < row.Length; i++)
                row[i] = Sample(gradient, (i + 0.5 - Paint.Inset) / (Paint.Width - 2 * Paint.Inset));
            return ramps[gradient] = row;
        }

        var model = new Model();
        model.Mesh.Positions.AddRange(vertices);
        model.Vertices = vertices.Count;
        var colours = new List<Paint>();
        var cut = new List<(int, int, int)>();
        var corners = new List<Vector3>();
        var edges = new HashSet<(int, int)>();
        foreach (var face in faces)
            {
                var paint = face.CornerTones == null
                    ? new Paint(Sample(face.Gradient, face.Tone))
                    : new Paint(default, Ramp(face.Gradient));
                var v = face.Vertices;
                model.Faces++;
                if (v.Length == 4) model.Quads++;
                else if (v.Length > 4) model.Ngons++;
                for (var k = 0; k < v.Length; k++)
                {
                    int p = v[k], q = v[(k + 1) % v.Length];
                    var edge = p < q ? (p, q) : (q, p);
                    if (edges.Add(edge)) model.Edges.Add((edge.Item1, edge.Item2, sharp.Contains(edge)));
                }
                // The triangles the importer cuts the polygon into (a convex one: the fan from
                // its first corner).
                cut.Clear();
                if (v.Length == 3) cut.Add((0, 1, 2));
                else
                {
                    corners.Clear();
                    foreach (var i in v) corners.Add(vertices[i]);
                    var normal = Vector3.Zero;
                    for (var k = 1; k + 1 < v.Length; k++) normal += Vector3.Cross(corners[k] - corners[0], corners[k + 1] - corners[0]);
                    Geometry.Triangulate(corners, normal.LengthSquared() > 0 ? Vector3.Normalize(normal) : Vector3.UnitY, cut);
                }
                foreach (var (k0, k1, k2) in cut)
                {
                    model.Mesh.Corners.AddRange([v[k0], v[k1], v[k2]]);
                    model.TriangleFace.Add(model.Faces - 1);
                    model.Mesh.CornerUvs.AddRange([Vector2.Zero, Vector2.Zero, Vector2.Zero]);
                    model.Mesh.FaceMaterial.Add(-1);
                    colours.Add(face.CornerTones is { } t
                        ? paint with { Tones = Vector3.Clamp(new Vector3(t[k0], t[k1], t[k2]), Vector3.Zero, Vector3.One) }
                        : paint);
                }
            }
        model.FaceColour = [.. colours];
        return model;
    }

    // Per corner: the angle-weighted normals of the faces around its vertex within `angle` degrees
    // of its own face (smooth by angle, as the sharp edges were made).
    private static Vector3[] CornerNormals(PolyMesh mesh, double angle)
    {
        var cos = (float)Math.Cos(angle * Math.PI / 180);
        var faceNormal = new Vector3[mesh.FaceCount];
        var around = new List<(int Face, float Weight)>[mesh.Positions.Count];
        for (var f = 0; f < mesh.FaceCount; f++)
        {
            faceNormal[f] = mesh.FaceNormal(f);
            for (var k = 0; k < 3; k++)
            {
                var p = mesh.Positions[mesh.V(f, k)];
                var e1 = mesh.Positions[mesh.V(f, (k + 1) % 3)] - p;
                var e2 = mesh.Positions[mesh.V(f, (k + 2) % 3)] - p;
                var l = e1.Length() * e2.Length();
                var w = l > 0 ? MathF.Acos(Math.Clamp(Vector3.Dot(e1, e2) / l, -1f, 1f)) : 0f;
                (around[mesh.V(f, k)] ??= []).Add((f, w));
            }
        }
        var result = new Vector3[mesh.Corners.Count];
        for (var f = 0; f < mesh.FaceCount; f++)
            for (var k = 0; k < 3; k++)
            {
                var n = Vector3.Zero;
                foreach (var (g, w) in around[mesh.V(f, k)])
                    if (Vector3.Dot(faceNormal[g], faceNormal[f]) >= cos) n += faceNormal[g] * w;
                result[f * 3 + k] = n.LengthSquared() > 0 ? Vector3.Normalize(n) : faceNormal[f];
            }
        return result;
    }

    private static JsonArray J(Vector3 v) => new(Math.Round(v.X, 4), Math.Round(v.Y, 4), Math.Round(v.Z, 4));

    // `close`: a close-up's box (only what comes near it drawn), or null.
    private static Image<Rgb24> Draw(Model model, string mode, (string Name, double? Azimuth, double Elevation) view, int size, Vector3 lo, Vector3 hi, (Vector3 Lo, Vector3 Hi)? close)
    {
        var ss = size * 2;
        var mesh = model.Mesh;
        var centre = (lo + hi) * 0.5f;
        var extent = (hi - lo).Length();
        Vector3 eye, forward, up;
        bool ortho;
        float scale;
        if (view.Azimuth is not { } az)
        {
            ortho = true;
            eye = new Vector3(centre.X, hi.Y + extent, centre.Z);
            forward = -Vector3.UnitY;
            up = -Vector3.UnitZ;          // the back up the picture
            scale = Math.Max(hi.X - lo.X, hi.Z - lo.Z) * 1.15f;
        }
        else
        {
            ortho = false;
            double a = az * Math.PI / 180, e = view.Elevation * Math.PI / 180;
            var d = new Vector3((float)(Math.Sin(a) * Math.Cos(e)), (float)Math.Sin(e), (float)(Math.Cos(a) * Math.Cos(e)));
            eye = centre + d * extent * 1.5f;
            forward = -d;
            up = Vector3.UnitY;
            scale = (float)(2 * Math.Atan(18.0 / 50.0));   // 50 mm lens on a 36 mm sensor: the field of view
        }
        var right = Vector3.Normalize(Vector3.Cross(forward, up));
        up = Vector3.Cross(right, forward);
        var focal = ortho ? 0f : 1f / MathF.Tan(scale * 0.5f);
        var colour = Raster(model, mode, eye, right, up, forward, ortho, ss, ss, Background, close, extent, (x, y, z) =>
            ortho ? new Vector3((x / scale + 0.5f) * ss, (0.5f - y / scale) * ss, z)
                  : new Vector3((x * focal / z * 0.5f + 0.5f) * ss, (0.5f - y * focal / z * 0.5f) * ss, z), out _);

        var image = new Image<Rgb24>(ss, ss);
        image.ProcessPixelRows(rows =>
        {
            for (var y = 0; y < ss; y++)
            {
                var row = rows.GetRowSpan(y);
                for (var x = 0; x < ss; x++)
                {
                    var c = colour[y * ss + x] * 255f + new Vector3(0.5f);
                    row[x] = new Rgb24((byte)c.X, (byte)c.Y, (byte)c.Z);
                }
            }
        });
        image.Mutate(c => c.Resize(size, size, KnownResamplers.Box));
        return image;
    }

    // The model drawn into a w x h picture from `eye` along `forward` (right, up: the picture's
    // axes), each corner put on the picture by `project(x, y, z)` (camera space: x right, y up, z
    // along forward; returns pixel x, y and the depth): per pixel its colour (`background` where no
    // face is) and whether a face covers it.
    private static Vector3[] Raster(Model model, string mode, Vector3 eye, Vector3 right, Vector3 up, Vector3 forward, bool ortho, int w, int h, Vector3 background,
        (Vector3 Lo, Vector3 Hi)? close, float extent, Func<float, float, float, Vector3> project, out bool[] covered)
    {
        var mesh = model.Mesh;
        var light = Vector3.Normalize(-right * 0.45f + up * 0.6f - forward * 0.75f);
        var fill = Vector3.Normalize(right * 0.6f + up * 0.1f - forward * 0.5f);

        // Projected corners: screen x, y and the depth (or 1/w for perspective interpolation).
        var screen = new Vector3[mesh.Positions.Count];
        for (var i = 0; i < screen.Length; i++)
        {
            var p = mesh.Positions[i] - eye;
            screen[i] = project(Vector3.Dot(p, right), Vector3.Dot(p, up), Vector3.Dot(p, forward));
        }

        var depth = new float[w * h];
        Array.Fill(depth, float.MaxValue);
        var colour = new Vector3[w * h];
        Array.Fill(colour, background);
        var images = new Dictionary<int, (Image<Rgba32> Image, int W, int H)>();
        if (model.Materials != null)
            for (var m = 0; m < model.Materials.Count; m++)
                if (model.Materials[m].BaseColor is { } img) images[m] = (img, img.Width, img.Height);

        // A close-up draws only what comes near its box (what is in front of it would hide it).
        var near = close is { } box ? (Lo: box.Lo - 0.5f * (box.Hi - box.Lo), Hi: box.Hi + 0.5f * (box.Hi - box.Lo)) : ((Vector3 Lo, Vector3 Hi)?)null;
        bool Inside(Vector3 q) => q.X >= near!.Value.Item1.X && q.Y >= near.Value.Item1.Y && q.Z >= near.Value.Item1.Z && q.X <= near.Value.Item2.X && q.Y <= near.Value.Item2.Y && q.Z <= near.Value.Item2.Z;
        for (var f = 0; f < mesh.FaceCount; f++)
        {
            var i0 = mesh.V(f, 0);
            var i1 = mesh.V(f, 1);
            var i2 = mesh.V(f, 2);
            if (near != null && !Inside(mesh.Positions[i0]) && !Inside(mesh.Positions[i1]) && !Inside(mesh.Positions[i2])) continue;
            Vector3 s0 = screen[i0], s1 = screen[i1], s2 = screen[i2];
            if (s0.Z <= 1e-4f || s1.Z <= 1e-4f || s2.Z <= 1e-4f) continue;
            var areaTotal = Edge(s0, s1, s2.X, s2.Y);
            if (MathF.Abs(areaTotal) < 1e-9f) continue;
            var minX = Math.Max(0, (int)MathF.Floor(MathF.Min(s0.X, MathF.Min(s1.X, s2.X))));
            var maxX = Math.Min(w - 1, (int)MathF.Ceiling(MathF.Max(s0.X, MathF.Max(s1.X, s2.X))));
            var minY = Math.Max(0, (int)MathF.Floor(MathF.Min(s0.Y, MathF.Min(s1.Y, s2.Y))));
            var maxY = Math.Min(h - 1, (int)MathF.Ceiling(MathF.Max(s0.Y, MathF.Max(s1.Y, s2.Y))));
            var faceNormal = mesh.FaceNormal(f);
            // Both sides drawn; the side facing away from the camera lit with the flipped normal.
            var flip = Vector3.Dot(faceNormal, forward) > 0 ? -1f : 1f;
            var material = mesh.FaceMaterial[f];
            for (var y = minY; y <= maxY; y++)
                for (var x = minX; x <= maxX; x++)
                {
                    float px = x + 0.5f, py = y + 0.5f;
                    var w0 = Edge(s1, s2, px, py) / areaTotal;
                    var w1 = Edge(s2, s0, px, py) / areaTotal;
                    var w2 = 1 - w0 - w1;
                    if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                    // Perspective-correct weights.
                    float b0 = w0, b1 = w1, b2 = w2;
                    if (!ortho)
                    {
                        b0 = w0 / s0.Z; b1 = w1 / s1.Z; b2 = w2 / s2.Z;
                        var sum = b0 + b1 + b2;
                        b0 /= sum; b1 /= sum; b2 /= sum;
                    }
                    var z = b0 * s0.Z + b1 * s1.Z + b2 * s2.Z;
                    var at = y * w + x;
                    if (z >= depth[at]) continue;
                    depth[at] = z;
                    var n = Vector3.Normalize(model.CornerNormals[f * 3] * b0 + model.CornerNormals[f * 3 + 1] * b1 + model.CornerNormals[f * 3 + 2] * b2) * flip;
                    var shade = 0.32f + 0.62f * MathF.Max(0, Vector3.Dot(n, light)) + 0.18f * MathF.Max(0, Vector3.Dot(n, fill));
                    Vector3 baseColour;
                    if (mode is "clay" or "wire")
                    {
                        var cav = (float)(b0 * model.Cavity[i0] + b1 * model.Cavity[i1] + b2 * model.Cavity[i2]);
                        baseColour = Clay * (1f - 0.35f * MathF.Max(cav, 0f) + 0.12f * MathF.Max(-cav, 0f));
                    }
                    else if (mode == "islands") baseColour = model.Island is { } island ? IslandColour(island[f]) : Clay;
                    else if (model.Materials != null && material >= 0)
                    {
                        if (images.TryGetValue(material, out var tex))
                        {
                            var uv = mesh.CornerUvs[f * 3] * b0 + mesh.CornerUvs[f * 3 + 1] * b1 + mesh.CornerUvs[f * 3 + 2] * b2;
                            var tx = Math.Clamp((int)(PaletteMatch.PyMod(uv.X, 1) * tex.W), 0, tex.W - 1);
                            var ty = Math.Clamp((int)(PaletteMatch.PyMod(uv.Y, 1) * tex.H), 0, tex.H - 1);
                            var c = tex.Image[tx, ty];
                            baseColour = new Vector3(c.R, c.G, c.B) / 255f;
                        }
                        else
                        {
                            var bc = model.Materials[material].BaseColorFactor;
                            baseColour = new Vector3(bc.X, bc.Y, bc.Z);
                        }
                    }
                    else baseColour = f < model.FaceColour.Length ? model.FaceColour[f].Sample(b0, b1, b2) : Clay;
                    colour[at] = Vector3.Clamp(baseColour * shade, Vector3.Zero, Vector3.One);
                }
        }

        // The faces' edges over the surface, where the surface doesn't hide them: 3 pixels wide
        // before the picture is halved.
        if (mode == "wire")
        {
            var bias = extent * 0.004f;
            foreach (var (a, b, sharp) in model.Edges)
            {
                Vector3 sa = screen[a], sb = screen[b];
                if (sa.Z <= 1e-4f || sb.Z <= 1e-4f) continue;
                if (near != null && !Inside(mesh.Positions[a]) && !Inside(mesh.Positions[b])) continue;
                var steps = (int)MathF.Ceiling(MathF.Max(MathF.Abs(sb.X - sa.X), MathF.Abs(sb.Y - sa.Y)));
                for (var i = 0; i <= steps; i++)
                {
                    var t = steps == 0 ? 0f : i / (float)steps;
                    var x = (int)MathF.Round(sa.X + (sb.X - sa.X) * t);
                    var y = (int)MathF.Round(sa.Y + (sb.Y - sa.Y) * t);
                    var z = ortho ? sa.Z + (sb.Z - sa.Z) * t : 1f / (1f / sa.Z + (1f / sb.Z - 1f / sa.Z) * t);
                    for (var dy = -1; dy <= 1; dy++)
                        for (var dx = -1; dx <= 1; dx++)
                        {
                            int px = x + dx, py = y + dy;
                            if (px < 0 || py < 0 || px >= w || py >= h) continue;
                            if (z > depth[py * w + px] + bias) continue;
                            colour[py * w + px] = sharp ? WireSharp : Wire;
                        }
                }
            }
        }
        covered = depth.Select(d => d < float.MaxValue).ToArray();
        return colour;
    }

    // A colour an island: hues far apart for numbers side by side.
    private static Vector3 IslandColour(int island)
    {
        var hue = island * 0.618034f % 1f * 6f;
        Vector3 Ramp(float shift) => new(Math.Clamp(MathF.Abs((hue + shift) % 6f - 3f) - 1f, 0f, 1f));
        return Vector3.Lerp(new Vector3(Ramp(0).X, Ramp(4).X, Ramp(2).X), Vector3.One, 0.15f + 0.3f * (island % 3) / 2f);
    }

    private static float Edge(Vector3 a, Vector3 b, float x, float y) => (b.X - a.X) * (y - a.Y) - (b.Y - a.Y) * (x - a.X);
}
