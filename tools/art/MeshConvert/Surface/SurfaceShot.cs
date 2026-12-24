//
//  `surface --shots`: a place that shows, drawn from its worst look: on the left as the game lights
//  it (a back by its front's normal, nothing culled), on the right with the backs of that model red.
//

using System.Numerics;
using MeshConvert.Arms;
using MeshConvert.AutoRig;
using NoZ.Editor.Graphics3D;
using SixLabors.ImageSharp.PixelFormats;

namespace MeshConvert.Surface;

public static class SurfaceShot
{
    private const int Size = 380, Title = 34, Most = 6;     // pictures a model at most
    private static readonly Vector3 Light = Vector3.Normalize(new(0.4f, 0.8f, 0.45f));

    private sealed class Scene
    {
        public List<Vector3> P = [];
        public List<(int A, int B, int C)> Tris = [];
        public List<Vector3> Normal = [];                   // the face's own, as it is lit
        public List<string> Colour = [];
        public List<int> Face = [];                         // the model's face, -1: another's
    }

    public static int Write(SurfaceCheck check, string folder, int cores)
    {
        Directory.CreateDirectory(folder);
        var jobs = check.Results.SelectMany(r => r.Shows.Where(s => s.Look != null).Take(Most).Select((s, k) => (Result: r, Place: s, Name: $"{r.Mesh.Name}_{k}"))).ToList();
        var palettes = new Dictionary<string, Palette>();
        Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = cores }, job =>
        {
            Draw(check, job.Result, job.Place, PaletteOf(job.Result.Mesh.Path, palettes)).Save(System.IO.Path.Combine(folder, job.Name + ".png"));
        });
        return jobs.Count;
    }

    // Before and after a mend, from the same looks: what is mended drawn as it is now, and by the
    // returned action once the file is written.
    public static Action<string> Before(SurfaceCheck check, SurfaceResult result, IReadOnlyList<int> turned, IReadOnlyList<SurfaceRing> closed)
    {
        var mesh = result.Mesh;
        var palette = PaletteOf(mesh.Path, []);
        var places = result.Sight.Places.Where(p => p.Look != null && p.Pixels > 0 && (p.Turned ? turned.Count > 0 : closed.Any(r => r.Index == p.Ring))).Take(Most).ToList();
        // What nobody sees is looked at by itself, from the side it shows.
        if (turned.Count > 0 && !places.Any(p => p.Turned)) places.Add(Near(turned[0], true, -mesh.Normal[turned[0]]));
        foreach (var ring in closed)
            if (!places.Any(p => p.Ring == ring.Index)) places.Add(Near(ring.Edges[0].Face, false, ring.Edges.Aggregate(Vector3.Zero, (a, e) => a + Vector3.Cross(mesh.At[e.B] - ring.At, mesh.At[e.A] - ring.At)), ring));
        var before = places.Select(p => { var scene = Build(check, mesh, p.Look!); var frame = Frame(mesh, p, scene); return (Place: p, Frame: frame, Picture: Render(scene, p.Look!, frame, palette, new())); }).ToList();
        return folder =>
        {
            Directory.CreateDirectory(folder);
            var sight = new Sight(SurfaceMesh.Read(mesh.Path));
            var after = new SurfaceCheck { Sights = path => string.Equals(System.IO.Path.GetFullPath(path), System.IO.Path.GetFullPath(mesh.Path), StringComparison.OrdinalIgnoreCase) ? sight : check.Sights(path) };
            for (var k = 0; k < before.Count; k++)
            {
                var (place, frame, picture) = before[k];
                var canvas = Sheet($"{mesh.Name}: before, after: {(place.Turned ? "turned" : "closed")} at {SurfaceMesh.P(place.At)}", place.Look!.Text);
                Paste(canvas, 0, picture.Colour);
                Paste(canvas, Size + 4, Render(Build(after, sight.Mesh, place.Look), place.Look, frame, palette, new()).Colour);
                canvas.Save(System.IO.Path.Combine(folder, $"{mesh.Name}_{k}.png"));
            }
        };

        SeenPlace Near(int face, bool isTurned, Vector3 toward, SurfaceRing? ring = null) => new()
        {
            Turned = isTurned, Ring = ring?.Index ?? -1, Faces = [face], LookFace = face, At = ring?.At ?? mesh.Centre[face],
            Look = new SeenFrom("by itself, close") { Kind = SeenFrom.Kinds.Alone, Eye = Vector3.Normalize(toward) },
        };
    }

    private static Palette? PaletteOf(string path, Dictionary<string, Palette> palettes)
    {
        if (SurfaceCheck.AssetsOf(path) is not { } assets) return null;
        lock (palettes)
        {
            if (!palettes.TryGetValue(assets, out var palette)) palettes[assets] = palette = Palette.Load(System.IO.Path.Combine(assets, "texture", "palette.palette"));
            return palette;
        }
    }

    private static Canvas Draw(SurfaceCheck check, SurfaceResult result, SeenPlace place, Palette? palette)
    {
        var look = place.Look!;
        var scene = Build(check, result.Mesh, look);
        var (colour, red) = Render(scene, look, Frame(result.Mesh, place, scene), palette, new());
        var canvas = Sheet(FormattableString.Invariant($"{result.Mesh.Name}: {place.Pixels:0} px, {(place.Turned ? "turned" : place.Sheet ? "sheet" : "hole")} {SurfaceMesh.P(place.At)}"), look.Text);
        Paste(canvas, 0, colour);
        for (var k = 0; k < colour.Length; k++) if (red[k]) colour[k] = Vector3.Lerp(colour[k], new(1, 0.05f, 0.05f), 0.75f);
        Paste(canvas, Size + 4, colour);
        return canvas;
    }

    private static Canvas Sheet(string title, string under)
    {
        var canvas = new Canvas(Size * 2 + 4, Size + Title, new Rgba32(24, 24, 28));
        canvas.Text(4, 4, title, new Rgba32(255, 255, 255), 2);
        canvas.Text(4, 22, under, new Rgba32(190, 190, 200));
        return canvas;
    }

    private static void Paste(Canvas canvas, int left, Vector3[] colour)
    {
        for (var y = 0; y < Size; y++)
            for (var x = 0; x < Size; x++) canvas.Blend(left + x, y + Title, Pixel(colour[y * Size + x]));
    }

    // What is looked at: the face that showed most, and as much round it as the hole is wide.
    private static (Vector3 At, float Reach) Frame(SurfaceMesh mesh, SeenPlace place, Scene scene)
    {
        Vector3 at = default;
        var corners = 0;
        for (var t = 0; t < scene.Tris.Count; t++)
            if (scene.Face[t] == place.LookFace)
            {
                at += scene.P[scene.Tris[t].A] + scene.P[scene.Tris[t].B] + scene.P[scene.Tris[t].C];
                corners += 3;
            }
        at /= Math.Max(corners, 1);
        return (at, MathF.Max(place.Ring >= 0 ? mesh.Rings[place.Ring].Radius * 1.6f : MathF.Sqrt(mesh.Area[place.LookFace]) * 2.5f, 0.05f));
    }

    private static (Vector3[] Colour, bool[] Red) Render(Scene scene, SeenFrom look, (Vector3 At, float Reach) frame, Palette? palette, Dictionary<string, Vector3> colours)
    {
        var (at, reach) = frame;
        var picture = new SurfacePicture();
        var p = new Vector3[scene.P.Count];
        var perspective = look.Kind is SeenFrom.Kinds.Level or SeenFrom.Kinds.Arms;
        var toward = Vector3.Normalize(look.Kind == SeenFrom.Kinds.Level ? look.Eye - at : look.Kind == SeenFrom.Kinds.Arms ? -at : look.Eye);
        var right = Vector3.Normalize(Vector3.Cross(MathF.Abs(toward.Y) < 0.98f ? Vector3.UnitY : -Vector3.UnitZ, toward));
        var up = Vector3.Cross(toward, right);
        var eye = look.Kind == SeenFrom.Kinds.Level ? look.Eye : look.Kind == SeenFrom.Kinds.Arms ? Vector3.Zero : at;
        for (var v = 0; v < p.Length; v++) p[v] = new(Vector3.Dot(scene.P[v] - eye, right), Vector3.Dot(scene.P[v] - eye, up), Vector3.Dot(scene.P[v] - eye, toward));
        var scale = Size / 2f / (perspective ? Math.Clamp(reach / Vector3.Distance(eye, at), 0.03f, 1.2f) : reach);
        picture.Draw(p, scene.Tris, scale, perspective, Size, Size, Size / 2f, Size / 2f, [], t => t);
        var colour = new Vector3[Size * Size];
        var red = new bool[Size * Size];
        for (var y = 0; y < Size; y++)
            for (var x = 0; x < Size; x++)
            {
                var t = picture.Hit(x, Size - 1 - y);
                var pixel = y * Size + x;
                colour[pixel] = new(0.62f, 0.72f, 0.82f);
                if (t < 0) continue;
                if (!colours.TryGetValue(scene.Colour[t], out var own))
                {
                    own = new(0.6f);
                    if (palette != null && palette.Contains(scene.Colour[t]))
                    {
                        var (r, g, b) = Colour.LabToSrgbFit(palette.ColourAt(scene.Colour[t], 0.5));
                        own = new((float)r, (float)g, (float)b);
                    }
                    colours[scene.Colour[t]] = own;
                }
                colour[pixel] = own * (0.5f + 0.6f * MathF.Max(0, Vector3.Dot(scene.Normal[t], Light)));
                red[pixel] = scene.Face[t] >= 0 && picture.Back[t];
            }
        return (colour, red);
    }

    private static Rgba32 Pixel(Vector3 c)
    {
        c = Vector3.Clamp(c, Vector3.Zero, Vector3.One) * 255;
        return new((byte)c.X, (byte)c.Y, (byte)c.Z);
    }

    private static Scene Build(SurfaceCheck check, SurfaceMesh mesh, SeenFrom look)
    {
        var scene = new Scene();
        void Triangle(int a, int b, int c, string colour, int face, bool flip = false)
        {
            var n = Vector3.Cross(scene.P[b] - scene.P[a], scene.P[c] - scene.P[a]);
            if (flip) (n, b, c) = (-n, c, b);
            scene.Tris.Add((a, b, c));
            scene.Normal.Add(n.LengthSquared() > 0 ? Vector3.Normalize(n) : Vector3.UnitY);
            scene.Colour.Add(colour);
            scene.Face.Add(face);
        }
        switch (look.Kind)
        {
            case SeenFrom.Kinds.Alone:
            {
                scene.P.AddRange(mesh.File.Positions);
                var (tris, from) = SurfaceScenes.Triangles(mesh);
                for (var t = 0; t < tris.Count; t++) Triangle(tris[t].A, tris[t].B, tris[t].C, mesh.Gradient[from[t]], from[t]);
                break;
            }
            case SeenFrom.Kinds.Character:
            {
                var (rig, drawn, files, fileOf) = SurfaceScenes.Dressed(look.Scene, check.Sights);
                var (tris, from) = DrawnSurface.Triangles(rig.Mesh, drawn.Faces);
                scene.P.AddRange(look.Clip.Length == 0 ? rig.Mesh.P : ScoreClips.Load(rig, look.Clip)[0].Play.Skin(look.Frame).P);
                for (var t = 0; t < tris.Count; t++)
                    Triangle(tris[t].A, tris[t].B, tris[t].C, drawn.Gradients[from[t]], files[fileOf[from[t]]].Sight.Mesh == mesh ? drawn.Sources[from[t]].Number : -1);
                break;
            }
            case SeenFrom.Kinds.Arms:
            {
                var arms = ArmsScene.Load(look.Scene, ArmsScene.GunOf(look.Clip));
                scene.P.AddRange(arms.Skin(arms.Clip(arms.ClipFile(look.Clip)).World(look.Frame)).P.Select(v => Vector3.Transform(v, arms.View)));
                var start = mesh.Path == System.IO.Path.GetFullPath(look.Scene) ? 0 : arms.Arms.File.Faces.Count;
                foreach (var (a, b, c, face) in arms.Tris)
                    Triangle(a, b, c, arms.FaceGradient[face], face - start is >= 0 and var f && f < mesh.File.Faces.Count ? f : -1);
                break;
            }
            default:
            {
                var paths = Directory.EnumerateFiles(SurfaceCheck.AssetsOf(look.Scene)!, "*.mesh", SearchOption.AllDirectories).ToLookup(System.IO.Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase);
                var pieces = SurfaceLevel.Pieces(LevelFile.Load(look.Scene), a => paths[a].FirstOrDefault() is { } file ? check.Sights(file) : null);
                for (var k = 0; k < pieces.Count; k++)
                {
                    var piece = pieces[k];
                    var start = scene.P.Count;
                    scene.P.AddRange(piece.Sight.Mesh.File.Positions.Select(v => Vector3.Transform(v, piece.ToWorld)));
                    var (tris, from) = SurfaceScenes.Triangles(piece.Sight.Mesh);
                    for (var t = 0; t < tris.Count; t++)
                        Triangle(start + tris[t].A, start + tris[t].B, start + tris[t].C, piece.Sight.Mesh.Gradient[from[t]], k == look.Placed ? from[t] : -1, piece.Mirrored);
                }
                break;
            }
        }
        return scene;
    }
}
