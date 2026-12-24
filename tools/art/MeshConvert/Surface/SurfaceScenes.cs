//
//  Where a model is looked at from (Sight counts what shows):
//
//    Alone       by itself, from all round: props, weapons, pickups, a piece no level places
//    Character   a body dressed as its kit draws it, over its clips as the game plays them
//    Arms        the first-person arms and a gun, through the player's own camera, over the gun's clips
//    (levels: SurfaceLevel.cs)
//
//  A thing stands at the distance a player has it large: ViewDistance, a small one nearer.
//

using System.Numerics;
using MeshConvert.Arms;
using MeshConvert.AutoRig;
using MeshConvert.Garment;
using MeshConvert.Rig;

namespace MeshConvert.Surface;

public static class SurfaceScenes
{
    public const float ViewDistance = 2.5f, Nearest = 0.6f;
    public const int ClipFrames = 40;                       // a character's, over all its clips
    public const int GunFrames = 48;                        // a gun's
    private const float Standing = 0.05f;                   // a model whose base is this near y = 0 stands on it
    private static readonly float[] Pitches = [-55, -25, -8, 8, 25, 50, 80];

    // The camera's axes for a direction (towards the camera): camera = rotation * p.
    private static (Vector3 Right, Vector3 Up, Vector3 Toward) Axes(float azimuth, float pitch)
    {
        float a = azimuth * MathF.PI / 180, e = pitch * MathF.PI / 180;
        var d = new Vector3(MathF.Sin(a) * MathF.Cos(e), MathF.Sin(e), MathF.Cos(a) * MathF.Cos(e));
        var r = new Vector3(MathF.Cos(a), 0, -MathF.Sin(a));
        return (r, Vector3.Cross(d, r), d);
    }

    // Front is +Z: azimuth 0 looks at it.
    private static string Side(float azimuth, float pitch)
    {
        string[] sides = ["the front", "the front left", "its left", "the back left", "the back", "the back right", "its right", "the front right"];
        var side = sides[(int)MathF.Round(((azimuth % 360) + 360) % 360 / 45) % 8];
        return pitch > 65 ? "above" : pitch > 15 ? $"{side}, above" : pitch < -15 ? $"{side}, below" : side;
    }

    private static void Ortho(SurfacePicture picture, Vector3[] p, IReadOnlyList<(int, int, int)> tris, float scale, (Vector3 Right, Vector3 Up, Vector3 Toward) axes,
        Dictionary<int, (float, float)> into, Func<int, int> face)
    {
        var camera = new Vector3[p.Length];
        Vector2 lo = new(float.MaxValue), hi = new(float.MinValue);
        for (var v = 0; v < p.Length; v++)
        {
            camera[v] = new(Vector3.Dot(p[v], axes.Right), Vector3.Dot(p[v], axes.Up), Vector3.Dot(p[v], axes.Toward));
            lo = Vector2.Min(lo, new(camera[v].X, camera[v].Y));
            hi = Vector2.Max(hi, new(camera[v].X, camera[v].Y));
        }
        var size = (hi - lo) * scale;
        picture.Draw(camera, tris, scale, false, (int)size.X + 3, (int)size.Y + 3, 1 - lo.X * scale, 1 - lo.Y * scale, into, face);
    }

    // The importer's triangles of a mesh's drawn faces, over its vertices, each one's face beside it.
    public static (List<(int A, int B, int C)> Tris, List<int> Face) Triangles(SurfaceMesh mesh)
    {
        var tris = new List<(int, int, int)>();
        var from = new List<int>();
        var cut = new List<(int, int, int)>();
        for (var f = 0; f < mesh.Good.Length; f++)
        {
            if (!mesh.Good[f]) continue;
            var face = mesh.File.Faces[f];
            cut.Clear();
            Geometry.Triangulate(Array.ConvertAll(face, v => mesh.File.Positions[v]), mesh.Normal[f], cut);
            foreach (var (i, j, k) in cut)
            {
                tris.Add((face[i], face[j], face[k]));
                from.Add(f);
            }
        }
        return (tris, from);
    }

    public static bool Stands(SurfaceMesh mesh) => MathF.Abs(mesh.Min.Y) < Standing;

    public static void Alone(Sight sight, bool stands, ParallelOptions options, string context = "")
    {
        var mesh = sight.Mesh;
        if (mesh.DrawnFaces == mesh.Flat.Count) return;
        var (tris, from) = Triangles(mesh);
        var p = mesh.File.Positions.ToArray();
        var size = (mesh.Max - mesh.Min).Length();
        var scale = Sight.Focal / Math.Clamp(size * 1.5f, Nearest, ViewDistance);
        // A house is not drawn a thousand pixels a side to find its holes.
        var drawn = MathF.Min(scale, 700 / size);
        var weight = scale / drawn * (scale / drawn);
        Parallel.For(0, Pitches.Length * 16, options, () => new SurfacePicture(), (k, _, picture) =>
        {
            float pitch = Pitches[k / 16], azimuth = k % 16 * 22.5f + k / 16 * 7;
            var axes = Axes(azimuth, pitch);
            var look = new Look { From = new(context + "from " + Side(azimuth, pitch), stands && pitch < 0) { Eye = axes.Toward }, Line = f => (mesh.Centre[f] + axes.Toward * 10, mesh.Centre[f]) };
            Ortho(picture, p, tris, drawn, axes, look.Faces, t => from[t]);
            sight.Add(Weigh(mesh, look, weight));
            return picture;
        }, _ => { });
    }

    // Backs of a closed shell are never outside: a pixel of one is the edge's rounding.
    private static Look Weigh(SurfaceMesh mesh, Look look, float weight)
    {
        foreach (var f in look.Faces.Keys.ToList())
        {
            var (front, back) = look.Faces[f];
            look.Faces[f] = (front * weight, mesh.ShowsBack(f) ? back * weight : 0);
        }
        return look;
    }

    // A body, or a kit as it is drawn: the sights are those of the files its faces come from.
    public static void Character(string path, Func<string, Sight> sights, ParallelOptions options)
    {
        var name = System.IO.Path.GetFileNameWithoutExtension(path);
        var (rig, drawn, files, fileOf) = Dressed(path, sights);
        var (tris, triFace) = DrawnSurface.Triangles(rig.Mesh, drawn.Faces);
        var clips = ScoreClips.Load(rig);
        var total = clips.Sum(c => c.Play.Frames);
        var frames = new List<(ScoreClip? Clip, int Frame)> { (null, 0) };
        for (var k = 0; k < Math.Min(ClipFrames, total); k++)
        {
            var at = (int)((k + 0.5) * total / Math.Min(ClipFrames, total));
            foreach (var clip in clips)
            {
                if (at < clip.Play.Frames) { frames.Add((clip, at)); break; }
                at -= clip.Play.Frames;
            }
        }
        Parallel.For(0, frames.Count, options, () => new SurfacePicture(), (n, _, picture) =>
        {
            var (clip, frame) = frames[n];
            var p = clip == null ? rig.Mesh.P : clip.Play.Skin(frame).P;
            var stance = clip == null ? "at rest" : $"in {clip.Name}@{frame}";
            foreach (var pitch in (float[])[-12, 12, 45])
                for (var k = 0; k < 8; k++)
                {
                    var azimuth = k * 45 + n * 11 + pitch;
                    var axes = Axes(azimuth, pitch);
                    var faces = new Dictionary<int, (float Front, float Back)>();
                    Ortho(picture, p, tris, Sight.Focal / ViewDistance, axes, faces, t => triFace[t]);
                    var from = new SeenFrom($"{name} {stance}, from {Side(azimuth, pitch)}") { Kind = SeenFrom.Kinds.Character, Scene = path, Clip = clip?.Name ?? "", Frame = frame, Eye = axes.Toward };
                    foreach (var file in faces.GroupBy(x => fileOf[x.Key]))
                    {
                        var (sight, cut) = files[file.Key];
                        var look = new Look { From = from };
                        // The way to the eye turned back into the rest pose: by the face's own frame there and here.
                        var toward = new Dictionary<int, Vector3>();
                        foreach (var (f, seen) in file)
                        {
                            var number = drawn.Sources[f].Number;
                            look.Faces[number] = (seen.Front, cut || sight.Mesh.ShowsBack(number) ? seen.Back : 0);
                            if (seen.Back > 0) toward[number] = ToRest(drawn.Faces[f].Select(v => rig.Mesh.Weld[v]).ToArray(), rig.Mesh.P, p, axes.Toward);
                        }
                        look.Line = f => (sight.Mesh.Centre[f] + toward.GetValueOrDefault(f, axes.Toward), sight.Mesh.Centre[f]);
                        sight.Add(look);
                    }
                }
            return picture;
        }, _ => { });
    }

    // What a body or a kit draws, and which file each face is of (Cut: some of its faces lie under the items and are left out).
    public static (Rigged Rig, DrawnSurface Drawn, List<(Sight Sight, bool Cut)> Files, List<int> FileOf) Dressed(string path, Func<string, Sight> sights)
    {
        var worn = Worn.Read(path);
        Rigged rig;
        DrawnSurface drawn;
        var files = new List<(Sight Sight, bool Cut)>();
        var fileOf = new List<int>();
        if (worn is { IsKit: true })
        {
            var kit = worn.Compose();
            rig = kit.Kit;
            drawn = DrawnSurface.Kit(kit);
            files.Add((sights(worn.BodyPath), kit.HiddenCount > 0));
            files.AddRange(worn.Items.Select(i => (sights(i), false)));
            var names = files.Select(f => System.IO.Path.GetFileName(f.Sight.Mesh.Path)).ToList();
            foreach (var source in drawn.Sources) fileOf.Add(names.IndexOf(source.File));
        }
        else
        {
            rig = Rigged.Load(path);
            drawn = DrawnSurface.Read(path);
            files.Add((sights(path), false));
            foreach (var _ in drawn.Sources) fileOf.Add(0);
        }
        return (rig, drawn, files, fileOf);
    }

    private static Vector3 ToRest(int[] face, Vector3[] rest, Vector3[] posed, Vector3 direction)
    {
        static (Vector3 X, Vector3 Y, Vector3 Z) Frame(Vector3 a, Vector3 b, Vector3 c)
        {
            var x = Vector3.Normalize(b - a);
            var z = Vector3.Normalize(Vector3.Cross(b - a, c - a));
            return (x, Vector3.Cross(z, x), z);
        }
        var from = Frame(posed[face[0]], posed[face[1]], posed[face[2]]);
        var to = Frame(rest[face[0]], rest[face[1]], rest[face[2]]);
        var turned = to.X * Vector3.Dot(direction, from.X) + to.Y * Vector3.Dot(direction, from.Y) + to.Z * Vector3.Dot(direction, from.Z);
        return float.IsFinite(turned.X + turned.Y + turned.Z) ? turned : direction;
    }


    public static void Arms(string path, string gun, Func<string, Sight> sights, ParallelOptions options)
    {
        var scene = ArmsScene.Load(path, gun);
        var arms = sights(path);
        var held = sights(ArmsScene.GunFile(path, gun));
        int armFaces = arms.Mesh.File.Faces.Count, gunFaces = held.Mesh.File.Faces.Count;
        var clips = scene.Clips().Where(c => File.Exists(scene.ClipFile(c))).Select(c => (Name: c, Clip: scene.Clip(scene.ClipFile(c)))).Select(c => (c.Name, c.Clip, Frames: (int)MathF.Round(c.Clip.Anim.End ?? 0) + 1)).ToList();
        var total = clips.Sum(c => c.Frames);
        var wanted = Math.Min(GunFrames, total);
        var frames = new List<(string Name, int Frame, Matrix4x4[] World)>();
        for (var k = 0; k < wanted; k++)
        {
            var at = (int)((k + 0.5) * total / wanted);
            foreach (var (name, clip, count) in clips)
            {
                if (at < count) { frames.Add((name, at, clip.World(at))); break; }
                at -= count;
            }
        }
        const int h = 720, w = 1280;
        var focal = h / 2 / MathF.Tan(scene.FovY * MathF.PI / 360);
        var tris = scene.Tris.Select(t => (t.A, t.B, t.C)).ToList();
        Parallel.For(0, frames.Count, options, () => new SurfacePicture(), (n, _, picture) =>
        {
            var (name, frame, world) = frames[n];
            var p = Array.ConvertAll(scene.Skin(world).P, v => Vector3.Transform(v, scene.View));
            var faces = new Dictionary<int, (float Front, float Back)>();
            picture.Draw(p, tris, focal, true, w, h, w / 2f, h / 2f, faces, t => scene.Tris[t].Face, Sight.ScreenHeight / h * (Sight.ScreenHeight / h));
            var from = new SeenFrom($"in the player's view, {name}@{frame}") { Kind = SeenFrom.Kinds.Arms, Scene = path, Clip = name, Frame = frame };
            var firstCorner = new Dictionary<int, (int, int, int)>();
            foreach (var t in scene.Tris) firstCorner.TryAdd(t.Face, (t.A, t.B, t.C));
            foreach (var (sight, start, count) in new[] { (arms, 0, armFaces), (held, armFaces, gunFaces) })
            {
                var look = new Look { From = from };
                var toward = new Dictionary<int, Vector3>();
                Matrix4x4.Invert(scene.View, out var toModel);
                foreach (var (f, seen) in faces)
                {
                    var number = f - start;
                    if (number < 0 || number >= count) continue;
                    look.Faces[number] = (seen.Front, sight.Mesh.ShowsBack(number) ? seen.Back : 0);
                    if (seen.Back <= 0) continue;
                    var (a, b, c) = firstCorner[f];
                    var eye = Vector3.TransformNormal(-p[a], toModel);
                    var rest = new[] { a, b, c }.Select(v => scene.Rest[v]).ToArray();
                    toward[number] = ToRest([0, 1, 2], rest, [.. new[] { a, b, c }.Select(v => Vector3.Transform(p[v], toModel))], eye);
                }
                look.Line = f => (sight.Mesh.Centre[f] + toward.GetValueOrDefault(f), sight.Mesh.Centre[f]);
                sight.Add(look);
            }
            return picture;
        }, _ => { });
    }
}
