//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  `mesh holes`: the places of a .mesh where one sees the back of a face (MeshBacks), named by
//  part and gradient, with a picture of each. A variant or a kit is looked at whole, as it is
//  drawn, and a mesh with all it holds (MeshWhole); parts never drawn (collision, shot) are left out.
//  What a game draws together at one place (a body and its face) is looked at together: --with. A mesh
//  with nothing to look at is said to be that, never to be sound.
//

using System.Numerics;
using System.Text;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace NoZ.Editor.Graphics3D;

public static class MeshHoles
{
    public const string Usage =
        "noz mesh holes <mesh|folder>... [--least <cm2>] [--with <mesh>]... [--pictures <folder>] [--sheets]\n" +
        "    the places where one sees the back of a face: a hole, faces wound backwards. --least: smaller ones are left\n" +
        "    out (default 1); --with: a mesh drawn at the same place, such as a head's face; --pictures: one PNG a mesh, the\n" +
        "    faults in red; --sheets: tell single layers (cloth, leaves) too.\n" +
        "    What a mesh holds (its props) is looked at where it holds it.\n" +
        "    Exits 1 when it found a fault, 2 when a file can't be read or no mesh had a face to look at. A single layer, and what is seen from below only,\n" +
        "    is told and is no fault by itself";

    private const int PictureSize = 480;

    // File: where its first face is written, Line there; "" for the first mesh's own file (a kit's
    // faces are its items' and its parent's).
    public sealed record Place(MeshBackPlace Back, string Part, string Gradients, int Mesh, string File, int Line, string Prop = "");

    // The meshes are drawn together, each in the same space. A place's Mesh: which of them its first face is.
    public static List<Place> Find(params MeshFile[] meshes) => Find(meshes, 1f, 0, out _, out _);
    public static List<Place> Find(MeshFile mesh, float leastCm2) => Find([mesh], leastCm2, 0, out _, out _);

    // against: the edges whose two faces are wound against each other, one of them the first mesh's.
    private static List<Place> Find(MeshFile[] meshes, float leastCm2, int threads, out MeshBacks backs, out List<(Vector3 At, string File, int Line)> against)
    {
        var (positions, corners, faces, named) = (new List<Vector3>(), new List<int>(), new List<int>(), new List<(int Mesh, string Prop, MeshFaceGroup Group, MeshFace Face)>());
        for (var m = 0; m < meshes.Length; m++)
        {
            var whole = new MeshWhole(meshes[m]);
            Add(whole, m, positions.Count);
            positions.AddRange(whole.Mesh.Vertices);
        }
        backs = new MeshBacks([.. positions], [.. corners], [.. faces]);
        against = [.. backs.Against().Where(e => named[e.A].Mesh == 0 || named[e.B].Mesh == 0).Select(e => (e.At, FileOf(e.A), named[e.A].Face.Line))];
        return [.. backs.Find(leastCm2 * 1e-4f, threads).Select(back => new Place(back,
            string.Join(", ", back.Faces.Select(f => named[f].Group.Part).Where(p => !string.IsNullOrEmpty(p)).Distinct().Take(3)),
            string.Join(", ", back.Faces.GroupBy(f => named[f].Face.Gradient).OrderByDescending(g => g.Count()).Select(g => g.Key).Take(3)),
            named[back.Faces[0]].Mesh, FileOf(back.Faces[0]), named[back.Faces[0]].Face.Line, named[back.Faces[0]].Prop))];

        string FileOf(int f) => named[f].Face.File ?? (named[f].Mesh > 0 ? meshes[named[f].Mesh].File : "");

        void Add(MeshWhole whole, int number, int first)
        {
            var mesh = whole.Mesh;
            var at = 0;
            foreach (var group in mesh.Groups)
            {
                var prop = whole.PropOf(at)?.Name ?? "";
                at += group.Faces.Count;
                if (group.Role is MeshRole.Collision or MeshRole.Shot) continue;
                foreach (var face in group.Faces)
                {
                    if (!MeshFile.IsFaceUsable(face, mesh.Vertices.Count)) continue;
                    var normal = Vector3.Zero;
                    for (var i = 1; i + 1 < face.Vertices.Length; i++)
                        normal += Vector3.Cross(mesh.Vertices[face.Vertices[i]] - mesh.Vertices[face.Vertices[0]], mesh.Vertices[face.Vertices[i + 1]] - mesh.Vertices[face.Vertices[0]]);
                    if (normal.LengthSquared() < 1e-20f) continue;
                    foreach (var (a, b, c) in MeshImporter.Triangulate(mesh.Vertices, face.Vertices, Vector3.Normalize(normal)))
                    {
                        corners.Add(first + face.Vertices[a]);
                        corners.Add(first + face.Vertices[b]);
                        corners.Add(first + face.Vertices[c]);
                        faces.Add(named.Count);
                    }
                    named.Add((number, prop, group, face));
                }
            }
        }
    }

    public static string Describe(Place place)
    {
        var b = place.Back;
        var what = b.Kind switch
        {
            MeshBackKind.Turned => "wound backwards",
            MeshBackKind.Sheet => "a single layer, seen from behind",
            _ => "a hole",
        };
        var from = MathF.Abs(b.From.Y) > 0.99f ? b.From.Y > 0 ? "above" : "below"
            : (b.From.Y > 0.5f ? "above, " : b.From.Y < -0.5f ? "below, " : "") + (MathF.Abs(b.From.Z) >= MathF.Abs(b.From.X) ? b.From.Z > 0 ? "front" : "back" : b.From.X > 0 ? "+X" : "-X");
        return FormattableString.Invariant($"{what}: {b.Area * 1e4f:0.#} cm2 at ({b.At.X:0.###} {b.At.Y:0.###} {b.At.Z:0.###}), best seen from {from}, in {b.Views} of {MeshBacks.Views.Length} views{(b.OnlyFromBelow ? ", from below only" : "")}; {b.Faces.Count} faces, {(place.Prop.Length > 0 ? $"prop {place.Prop}, " : "")}{(place.Part.Length > 0 ? place.Part + ", " : "")}{place.Gradients}, first at {Where(place.File, place.Line)}");
    }

    private static string Where(string file, int line) => file.Length > 0 ? $"line {line} of {Path.GetFileName(file)}" : $"line {line}";

    public static int Run(string[] args)
    {
        var (least, pictures, sheets) = (1f, "", false);
        var (files, withs) = (new List<string>(), new List<string>());
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--least" && i + 1 < args.Length && float.TryParse(args[i + 1], System.Globalization.CultureInfo.InvariantCulture, out least)) i++;
            else if (args[i] == "--pictures" && i + 1 < args.Length) pictures = args[++i];
            else if (args[i] == "--with" && i + 1 < args.Length)
            {
                if (!File.Exists(args[++i])) { Log.Error($"mesh holes: --with: no file {args[i]}"); return 2; }
                withs.Add(args[i]);
            }
            else if (args[i] == "--sheets") sheets = true;
            else if (args[i] == "--project" && i + 1 < args.Length) i++;         // editor.cmd adds it to every command
            else if (Directory.Exists(args[i])) files.AddRange(Directory.GetFiles(args[i], "*" + MeshFile.Extension, SearchOption.AllDirectories).Order(StringComparer.Ordinal));
            else if (File.Exists(args[i])) files.Add(args[i]);
            else { Log.Error($"mesh holes: no file, folder or option {args[i]}\n{Usage}"); return 2; }
        }
        if (files.Count == 0) { Log.Error(Usage); return 2; }

        var (faulty, failed, empty) = (0, 0, 0);
        var pngs = pictures.Length > 0 ? PictureNames(files) : null;
        // Several meshes at a time, told in their order; half the processors in all.
        var atOnce = Math.Min(files.Count, Math.Clamp(Environment.ProcessorCount / 4, 1, 6));
        var threads = Math.Max(1, Environment.ProcessorCount / 2 / atOnce);
        foreach (var (text, isFaulty, error, nothing) in files.Select((file, i) => (File: file, Png: pngs != null ? Path.Combine(pictures, pngs[i]) : "")).ToList()
            .AsParallel().AsOrdered().WithDegreeOfParallelism(atOnce).WithMergeOptions(ParallelMergeOptions.NotBuffered)
            .Select(f => Check(f.File, [.. withs], least, f.Png, sheets, threads, always: files.Count == 1)))
        {
            if (isFaulty) faulty++;
            if (error) failed++;
            if (nothing) empty++;
            if (error) Log.Error(text);
            else if (text.Length > 0) Log.Info(text);
        }
        Log.Info($"mesh holes: {files.Count} meshes, {faulty} with faults{(empty > 0 ? $", {empty} with nothing to look at" : "")}{(failed > 0 ? $", {failed} not read" : "")}");
        return failed > 0 || empty == files.Count ? 2 : faulty > 0 ? 1 : 0;
    }

    // A picture's name is its mesh's; of meshes of one name (in several folders) the second is -2.
    internal static List<string> PictureNames(List<string> files)
    {
        var taken = new HashSet<string>(files.Select(f => Path.GetFileNameWithoutExtension(f)), StringComparer.OrdinalIgnoreCase);
        var first = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return [.. files.Select(file =>
        {
            var name = Path.GetFileNameWithoutExtension(file);
            if (!first.Add(name))
            {
                var n = 2;
                while (!taken.Add($"{name}-{n}")) n++;
                name = $"{name}-{n}";
            }
            return name + ".holes.png";
        })];
    }

    private static (string Text, bool Faulty, bool Error, bool Nothing) Check(string file, string[] withs, float least, string png, bool sheets, int threads, bool always)
    {
        try
        {
            var mesh = MeshFile.LoadResolved(file);
            if (new MeshWhole(mesh).Drawn == 0) return ($"{file}: nothing looked at: it has no face, and holds nothing that has one", false, false, true);
            var all = Find([mesh, .. withs.Select(MeshFile.LoadResolved)], least, threads, out var backs, out var against);
            var places = all.Where(p => sheets || p.Back.Kind != MeshBackKind.Sheet).ToList();
            var left = all.Count - places.Count;
            var faulty = against.Count > 0 || places.Exists(p => p.Back.Kind != MeshBackKind.Sheet && !p.Back.OnlyFromBelow);
            if (all.Count == 0 && against.Count == 0) return (always ? $"{file}: none" : "", false, false, false);
            var text = new StringBuilder(places.Count == 0 ? $"{file}: none" : $"{file}: {places.Count}");
            if (left > 0) text.Append($" (and {left} single layers: --sheets)");
            if (against.Count > 0)
                text.Append(FormattableString.Invariant($"\n  neighbours wound against each other: {against.Count} edges, the first at ({against[0].At.X:0.###} {against[0].At.Y:0.###} {against[0].At.Z:0.###}), {Where(against[0].File, against[0].Line)}"));
            foreach (var place in places) text.Append("\n  ").Append(Describe(place));
            if (png.Length > 0 && places.Count > 0)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(png))!);
                WritePicture(png, backs, places);
                text.Append($"\n  {png}");
            }
            return (text.ToString(), faulty, false, false);
        }
        catch (Exception e) when (e is KdlException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return ($"{file}: {e.Message}", false, true, false);
        }
    }

    // The first eight places, a row of two each: the whole mesh from the view that shows it best, and the
    // place close. A diagram (grey by its slope, the place red, other backs orange), not how it looks
    // in the game.
    private static void WritePicture(string path, MeshBacks backs, List<Place> places)
    {
        const int tile = PictureSize + 16, gap = 12;
        var shown = places.Take(8).ToList();
        var columns = shown.Count > 1 ? 2 : 1;
        using var image = new Image<Rgb24>(columns * (tile * 2 + gap), (shown.Count + columns - 1) / columns * (tile + gap), new Rgb24(245, 245, 245));
        for (var n = 0; n < shown.Count; n++)
        {
            var back = shown[n].Back;
            var (left, top) = (n % columns * (tile * 2 + gap), n / columns * (tile + gap));
            var its = back.Faces.ToHashSet();
            if (backs.Draw(back.From, PictureSize) is not { } whole) continue;
            // A big place's too shows less than the whole.
            var reach = MathF.Min(MathF.Max(MathF.Sqrt(back.Area) * 2.5f, 0.03f), whole.Pixel * PictureSize * 0.25f);
            Paint(image, whole, its, left, top, reach, back.At);
            if (backs.Draw(back.From, PictureSize, back.At, reach) is { } close) Paint(image, close, its, left + tile, top, 0f, back.At);
        }
        image.SaveAsPng(path);
    }

    // framed: a frame this far round the place (0: none).
    private static void Paint(Image<Rgb24> image, MeshBacks.Picture p, HashSet<int> its, int left, int top, float framed, Vector3 at)
    {
        for (var y = 0; y < p.Height; y++)
            for (var x = 0; x < p.Width; x++)
            {
                var i = y * p.Width + x;
                if (p.Face[i] < 0) continue;
                var slope = x > 0 && y > 0 && p.Face[i - 1] >= 0 && p.Face[i - p.Width] >= 0
                    ? Vector3.Normalize(new Vector3(p.Depth[i - 1] - p.Depth[i], p.Depth[i - p.Width] - p.Depth[i], p.Pixel)) : Vector3.UnitZ;
                var light = 0.45f + 0.5f * MathF.Max(0f, Vector3.Dot(slope, Vector3.Normalize(new Vector3(-0.4f, 0.6f, 0.7f))));
                Set(x, y, !p.Back[i] ? Shade(200, 205, 215) : its.Contains(p.Face[i]) ? Shade(255, 40, 40) : Shade(255, 170, 60));

                Rgb24 Shade(int r, int g, int b) => new((byte)(r * light), (byte)(g * light), (byte)(b * light));
            }
        if (framed <= 0f) return;
        var (cx, cy, half) = ((int)((Vector3.Dot(at, p.Right) - p.Left) / p.Pixel), (int)((Vector3.Dot(at, p.Up) - p.Bottom) / p.Pixel), (int)(framed / p.Pixel));
        for (var d = -half; d <= half; d++)
        {
            var red = new Rgb24(220, 0, 0);
            Set(cx + d, cy - half, red);
            Set(cx + d, cy + half, red);
            Set(cx - half, cy + d, red);
            Set(cx + half, cy + d, red);
        }

        void Set(int x, int y, Rgb24 colour)
        {
            var (px, py) = (left + x, top + p.Height - 1 - y);
            if (x >= 0 && y >= 0 && x < p.Width && y < p.Height && px < image.Width && py < image.Height) image[px, py] = colour;
        }
    }
}
