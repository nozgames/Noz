//
//  A weapon .mesh to a HUD icon: its silhouette, flat white on transparent, from the side with the
//  muzzle to the right, framed tight on the icon canvas, then traced (IconTrace) into a NoZ vector
//  .sprite.
//
//    MeshConvert weapon-icon <weapon.mesh> <name|out.sprite> [--view side|left|top]
//        [--props all|name,name] [--attach part.mesh@mount,...] [--hide-bones name,...]
//        [--pixels 512x238] [--margin 8]
//        [--png out.png] [--dir <folder>] [the icon command's trace options]
//
//  The mesh at rest in its model space (a rigged gun's vertices are where its bones' rest puts
//  them), with:
//    --props    the mesh's own props (`props { prop <name> "<file>" bone=|socket= }`), by name or
//               all, each where its bind and offset put it (docs/MeshFormat.md "Props"; a
//               prop's own props stay out). Optics that share one rail: name one.
//    --attach   other meshes on one of its bones or sockets, the way a game fits loadout parts
//               (origin at the mount, the gun's axes): `sleeve.mesh@pump`,
//               the path relative to the weapon's folder.
//    --hide-bones   omit a reload accessory, including its children, in the bind pose.
//  Views (Y up, the gun along -Z): side = from +X (the gun's right side; muzzle right, as the HUD
//  icons are), left = from -X (muzzle left), top = from above (muzzle right, the left side up).
//  The canvas (--pixels, default the HUD weapon card's 512x238) keeps --margin px around the
//  silhouette on its tighter axis, centred on the other. The silhouette is rasterized at twice
//  the canvas (4x supersampled), so the tracer gets a 1024 px source and no upscale.
//

using System.Numerics;
using NoZ;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace MeshConvert.Icon;

public sealed class WeaponIconOptions
{
    public string View = "side";
    public int Width = 512;
    public int Height = 238;
    public double Margin = 8;
    public List<string> Props = [];
    public List<string> Attach = [];
    public List<string> HideBones = [];
}

public static class WeaponIcon
{
    public const int Supersample = 4;
    public static readonly string[] Views = ["side", "left", "top"];

    private sealed class Rig
    {
        public readonly Dictionary<string, Matrix4x4> Bones = new(StringComparer.Ordinal);
        public readonly Dictionary<string, Matrix4x4> Sockets = new(StringComparer.Ordinal);
        public readonly HashSet<string> HiddenBones = new(StringComparer.Ordinal);
        public readonly HashSet<string> HiddenSockets = new(StringComparer.Ordinal);
        public readonly List<(string Name, string File, Matrix4x4 Frame, KdlNode Node)> Props = [];
    }

    // XYZ Euler degrees (about X, then Y, then Z, Blender's), as a row-vector rotation.
    public static Matrix4x4 Euler(Vector3 degrees)
    {
        var r = degrees * (MathF.PI / 180f);
        return Matrix4x4.CreateRotationX(r.X) * Matrix4x4.CreateRotationY(r.Y) * Matrix4x4.CreateRotationZ(r.Z);
    }

    private static Vector3 Vec(KdlNode? node) => node == null ? Vector3.Zero : new Vector3(node.GetFloat(0), node.GetFloat(1), node.GetFloat(2));

    // A frame from a node's `position` and `rotation` children (the rotation, then the position).
    private static Matrix4x4 Frame(KdlNode node, string position) =>
        Euler(Vec(node.Child("rotation") ?? node.Child("rot"))) * Matrix4x4.CreateTranslation(Vec(node.Child(position)));

    private static Rig ReadRig(KdlDocument document, string path, IReadOnlyList<string>? hideBones)
    {
        var rig = new Rig();
        var bones = document.Node("bones")?.ChildrenNamed("bone") ?? [];
        foreach (var bone in bones)
            rig.Bones[bone.GetString(0)] = Frame(bone, "head");
        if (hideBones is { Count: > 0 })
        {
            foreach (var name in hideBones)
                if (!rig.Bones.ContainsKey(name))
                    throw new ArgumentException($"--hide-bones: {Path.GetFileName(path)} has no bone `{name}` (bones: {string.Join(", ", rig.Bones.Keys)})");
            var children = bones.ToLookup(b => b.Prop("parent")?.AsString(), b => b.GetString(0));
            var pending = new Stack<string>(hideBones);
            while (pending.TryPop(out var name))
                if (rig.HiddenBones.Add(name))
                    foreach (var child in children[name])
                        pending.Push(child);
        }
        foreach (var socket in document.Node("sockets")?.ChildrenNamed("socket") ?? [])
        {
            var frame = Frame(socket, "position");
            if (socket.Prop("bone")?.AsString() is { } bone)
            {
                frame *= rig.Bones.TryGetValue(bone, out var rest) ? rest : throw socket.Error($"socket `{socket.GetString(0)}` is on no bone `{bone}`");
                if (rig.HiddenBones.Contains(bone)) rig.HiddenSockets.Add(socket.GetString(0));
            }
            rig.Sockets[socket.GetString(0)] = frame;
        }
        foreach (var prop in document.Node("props")?.ChildrenNamed("prop") ?? [])
        {
            var name = prop.GetString(0);
            Matrix4x4 bind;
            if (prop.Prop("bone")?.AsString() is { } bone)
                bind = rig.Bones.TryGetValue(bone, out var rest) ? rest : throw prop.Error($"prop `{name}`: no bone `{bone}`");
            else if (prop.Prop("socket")?.AsString() is { } socket)
                bind = rig.Sockets.TryGetValue(socket, out var frame) ? frame : throw prop.Error($"prop `{name}`: no socket `{socket}`");
            else throw prop.Error($"prop `{name}` needs bone= or socket=");
            var file = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, prop.GetString(1)));
            rig.Props.Add((name, file, Frame(prop, "position") * bind, prop));
        }
        return rig;
    }

    // Keep unweighted surfaces and seams shared with any visible bone.
    private static bool Hidden(KdlNode vertex, HashSet<string> hiddenBones)
    {
        var weighted = false;
        foreach (var w in vertex.ChildrenNamed("w"))
        {
            if (w.GetFloat(1) <= 0) continue;
            if (!hiddenBones.Contains(w.GetString(0))) return false;
            weighted = true;
        }
        return weighted;
    }

    // Every visible face of a .mesh as triangles (a polygon as a fan), each corner through frame.
    private static void AddFaces(KdlDocument document, Matrix4x4 frame, List<Vector3> triangles, HashSet<string>? hiddenBones = null)
    {
        var vertices = new List<Vector3>();
        var hidden = new HashSet<int>();
        foreach (var v in document.Node("vertices")?.ChildrenNamed("v") ?? [])
        {
            if (hiddenBones is { Count: > 0 } && Hidden(v, hiddenBones)) hidden.Add(vertices.Count);
            vertices.Add(Vector3.Transform(new Vector3(v.GetFloat(0), v.GetFloat(1), v.GetFloat(2)), frame));
        }
        foreach (var faces in document.NodesNamed("faces"))
            foreach (var f in faces.ChildrenNamed("f"))
            {
                if (hidden.Count > 0 && f.Args.All(i => hidden.Contains(i.AsInt()))) continue;
                for (var k = 1; k + 1 < f.ArgCount; k++)
                {
                    triangles.Add(vertices[f.GetInt(0)]);
                    triangles.Add(vertices[f.GetInt(k)]);
                    triangles.Add(vertices[f.GetInt(k + 1)]);
                }
            }
    }

    private static KdlDocument Load(string path) =>
        File.Exists(path) ? KdlDocument.Parse(File.ReadAllText(path), path) : throw new ArgumentException($"no {path}");

    // The weapon's triangles (3 corners each) at rest in its model space, the props and
    // attachments asked for placed on it; notes say what went in.
    public static List<Vector3> Triangles(string meshPath, IReadOnlyList<string> props, IReadOnlyList<string> attach, List<string> notes,
        IReadOnlyList<string>? hideBones = null)
    {
        var document = Load(meshPath);
        var rig = ReadRig(document, meshPath, hideBones);
        var triangles = new List<Vector3>();
        AddFaces(document, Matrix4x4.Identity, triangles, rig.HiddenBones);
        notes.Add($"{Path.GetFileName(meshPath)}: {triangles.Count / 3} triangles");
        if (rig.HiddenBones.Count > 0)
            notes.Add($"hidden bones: {string.Join(", ", rig.HiddenBones.Order(StringComparer.Ordinal))}");

        var all = props.Any(p => p.Equals("all", StringComparison.OrdinalIgnoreCase));
        foreach (var wanted in props.Where(p => !p.Equals("all", StringComparison.OrdinalIgnoreCase)))
            if (!rig.Props.Any(p => p.Name == wanted))
                throw new ArgumentException($"{meshPath}: no prop `{wanted}` (props: {(rig.Props.Count == 0 ? "none" : string.Join(", ", rig.Props.Select(p => p.Name)))})");
        foreach (var prop in rig.Props.Where(p => all || props.Contains(p.Name)))
        {
            if (prop.Node.Prop("bone")?.AsString() is { } bone && rig.HiddenBones.Contains(bone) ||
                prop.Node.Prop("socket")?.AsString() is { } socket && rig.HiddenSockets.Contains(socket))
                continue;
            var part = Load(prop.File);
            var before = triangles.Count;
            AddFaces(part, prop.Frame, triangles);
            notes.Add($"prop {prop.Name} ({Path.GetFileName(prop.File)}): {(triangles.Count - before) / 3} triangles" +
                      (part.Node("props") != null ? " (its own props left out)" : ""));
        }

        foreach (var item in attach)
        {
            var at = item.LastIndexOf('@');
            if (at <= 0 || at == item.Length - 1) throw new ArgumentException($"--attach {item}: <part.mesh>@<bone|socket>");
            var (file, mount) = (item[..at], item[(at + 1)..]);
            if (rig.Sockets.ContainsKey(mount) ? rig.HiddenSockets.Contains(mount) : rig.HiddenBones.Contains(mount)) continue;
            var frame = rig.Sockets.TryGetValue(mount, out var socket) ? socket
                : rig.Bones.TryGetValue(mount, out var bone) ? bone
                : throw new ArgumentException($"--attach {item}: {Path.GetFileName(meshPath)} has no socket or bone `{mount}`");
            var path = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(meshPath))!, file));
            var before = triangles.Count;
            AddFaces(Load(path), frame, triangles);
            notes.Add($"attach {Path.GetFileName(path)} on {mount}: {(triangles.Count - before) / 3} triangles");
        }
        return triangles;
    }

    // The picture's right and up in model space.
    public static (Vector3 Right, Vector3 Up) ViewAxes(string view) => view switch
    {
        "side" => (-Vector3.UnitZ, Vector3.UnitY),
        "left" => (Vector3.UnitZ, Vector3.UnitY),
        "top" => (-Vector3.UnitZ, -Vector3.UnitX),
        _ => throw new ArgumentException($"--view {view}: {string.Join(", ", Views)}"),
    };

    // The silhouette, white with its coverage as alpha, at scale times the canvas: framed tight
    // (margin canvas px on the tighter axis), centred.
    public static Image<Rgba32> Silhouette(IReadOnlyList<Vector3> triangles, WeaponIconOptions o, int scale)
    {
        if (triangles.Count < 3) throw new InvalidDataException("nothing to draw (no faces)");
        var (right, up) = ViewAxes(o.View);
        var points = new Vector2[triangles.Count];
        var lo = new Vector2(float.MaxValue);
        var hi = new Vector2(float.MinValue);
        for (var i = 0; i < triangles.Count; i++)
        {
            points[i] = new Vector2(Vector3.Dot(triangles[i], right), Vector3.Dot(triangles[i], up));
            lo = Vector2.Min(lo, points[i]);
            hi = Vector2.Max(hi, points[i]);
        }
        int w = o.Width * scale, h = o.Height * scale;
        int sw = w * Supersample, sh = h * Supersample;
        var margin = (float)(o.Margin * scale * Supersample);
        var size = Vector2.Max(hi - lo, new Vector2(1e-6f));
        var fit = MathF.Min((sw - 2 * margin) / size.X, (sh - 2 * margin) / size.Y);
        if (fit <= 0) throw new ArgumentException($"--margin {o.Margin}: leaves no room on a {o.Width}x{o.Height} canvas");
        var centre = (lo + hi) * 0.5f;
        // Model (x right, y up) to supersampled pixels (y down).
        Vector2 Pixel(Vector2 p) => new(sw * 0.5f + (p.X - centre.X) * fit, sh * 0.5f - (p.Y - centre.Y) * fit);

        var covered = new bool[sw * sh];
        for (var t = 0; t + 2 < points.Length; t += 3)
            Fill(covered, sw, sh, Pixel(points[t]), Pixel(points[t + 1]), Pixel(points[t + 2]));

        var image = new Image<Rgba32>(w, h);
        const int samples = Supersample * Supersample;
        image.ProcessPixelRows(rows =>
        {
            for (var y = 0; y < h; y++)
            {
                var row = rows.GetRowSpan(y);
                for (var x = 0; x < w; x++)
                {
                    var count = 0;
                    for (var sy = 0; sy < Supersample; sy++)
                        for (var sx = 0; sx < Supersample; sx++)
                            if (covered[(y * Supersample + sy) * sw + x * Supersample + sx]) count++;
                    row[x] = new Rgba32(255, 255, 255, (byte)((count * 255 + samples / 2) / samples));
                }
            }
        });
        return image;
    }

    // Pixel centres inside the triangle (either winding).
    private static void Fill(bool[] covered, int w, int h, Vector2 a, Vector2 b, Vector2 c)
    {
        var area = Edge(a, b, c);
        if (MathF.Abs(area) < 1e-9f) return;
        if (area < 0) (b, c) = (c, b);
        var minX = Math.Max(0, (int)MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X))));
        var maxX = Math.Min(w - 1, (int)MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X))));
        var minY = Math.Max(0, (int)MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, c.Y))));
        var maxY = Math.Min(h - 1, (int)MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, c.Y))));
        for (var y = minY; y <= maxY; y++)
            for (var x = minX; x <= maxX; x++)
            {
                var p = new Vector2(x + 0.5f, y + 0.5f);
                if (Edge(b, c, p) >= 0 && Edge(c, a, p) >= 0 && Edge(a, b, p) >= 0)
                    covered[y * w + x] = true;
            }
    }

    private static float Edge(Vector2 a, Vector2 b, Vector2 p) => (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);

    // The silhouette PNG (png, or a temporary file) traced into sprite (+ .meta).
    public static (SpriteStats Stats, int Points, int Triangles, List<string> Notes) Run(string mesh, string sprite, string? png, WeaponIconOptions o, IconOptions trace)
    {
        var notes = new List<string>();
        var triangles = Triangles(mesh, o.Props, o.Attach, notes, o.HideBones);
        var scale = Math.Max(1, (int)Math.Ceiling(IconTrace.TraceSize / (double)Math.Max(o.Width, o.Height)));
        var keep = png != null;
        png ??= Path.Combine(Path.GetTempPath(), $"weapon_icon_{Guid.NewGuid():N}.png");
        try
        {
            if (Path.GetDirectoryName(Path.GetFullPath(png)) is { } dir) Directory.CreateDirectory(dir);
            using (var image = Silhouette(triangles, o, scale))
                image.SaveAsPng(png);
            trace.Pixels = $"{o.Width}x{o.Height}";
            if (Path.GetDirectoryName(Path.GetFullPath(sprite)) is { } spriteDir) Directory.CreateDirectory(spriteDir);
            var (stats, points, _, _) = IconTrace.Run(png, sprite, trace);
            return (stats, points, triangles.Count / 3, notes);
        }
        finally
        {
            if (!keep && File.Exists(png)) File.Delete(png);
        }
    }
}
