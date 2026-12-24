//
//  Pictures of the first-person arms without the game: flat faces in plain colours, from the
//  player's own camera (perspective, the mesh's camera) or from beside, for judging a pose and a
//  film strip of a clip in a second. What the game adds (light, sway, the aim) is not here: the
//  last look is `viewmodel_film`'s.
//

using System.Numerics;
using MeshConvert.AutoRig;
using SixLabors.ImageSharp.PixelFormats;

namespace MeshConvert.Arms;

public static class ArmsView
{
    // The named places to look from: the matrix from model to view, and its field of view.
    public static (Matrix4x4 View, float FovY) Of(ArmsScene scene, string name, ArmsPose pose)
    {
        if (name is "eye" or "") return (scene.View, scene.FovY);
        if (name == "aimed") return ArmsThrough.Aimed(scene, pose.World) ?? throw new ArgumentException($"{scene.Gun}: no sight to look down");
        Matrix4x4.Invert(scene.View, out var toModel);
        Vector3 right = Dir(Vector3.UnitX), up = Dir(Vector3.UnitY), back = Dir(Vector3.UnitZ);
        Vector3 Dir(Vector3 v) => Vector3.Normalize(Vector3.TransformNormal(v, toModel));
        Vector3 At(int bone) => pose.World[bone].Translation;
        // <where>[:left|right|gun][:<metres off>]
        var words = name.Split(':');
        var on = words.Length > 1 ? words[1] : "gun";
        var off = words.Length > 2 ? float.Parse(words[2], System.Globalization.CultureInfo.InvariantCulture) : on == "gun" ? 0.95f : 0.42f;
        var limb = on == "left" ? scene.Left : scene.Right;
        var centre = on == "gun" ? (At(scene.Left.Hand) + At(scene.Right.Hand)) / 2 : (At(limb.Hand) * 2 + At(limb.Fingers[2][0]) * 2 + At(limb.Fore)) / 5;
        var from = words[0] switch
        {
            "left" => -right, "right" => right, "top" => up, "under" => -up, "front" => -back, "back" => back,
            "left34" => Vector3.Normalize(-right + up * 0.5f - back * 0.6f), "right34" => Vector3.Normalize(right + up * 0.5f - back * 0.6f),
            "leftback" => Vector3.Normalize(-right + up * 0.4f + back * 0.7f), "rightback" => Vector3.Normalize(right + up * 0.4f + back * 0.7f),
            "leftunder" => Vector3.Normalize(-right - up * 0.8f), "rightunder" => Vector3.Normalize(right - up * 0.8f),
            _ => throw new ArgumentException($"no view {name}: eye, aimed, left, right, top, under, front, back, left34, right34, leftback, rightback, leftunder, rightunder, each :gun|left|right[:<metres off>]"),
        };
        var head = MathF.Abs(Vector3.Dot(from, up)) > 0.9f ? -back : up;
        return (Matrix4x4.CreateLookAt(centre + from * off, centre, head), 40);
    }

    // One picture. `hide`: draw without the gun, or without an arm ("gun", "left", "right").
    public static Canvas Shot(ArmsScene scene, ArmsPose pose, string view, int width, int height, string caption = "", string hide = "", List<(Vector3 At, Rgba32 Ink)>? dots = null, bool inside = false, (Matrix4x4 View, float FovY)? camera = null)
    {
        const int super = 2;
        int w = width * super, h = height * super;
        var (matrix, fov) = camera ?? Of(scene, view, pose);
        var eye = view is "eye" or "" or "aimed";
        var sky = eye ? new Vector3(0.62f, 0.66f, 0.70f) : new Vector3(0.20f, 0.21f, 0.24f);
        var pixels = new Vector3[w * h];
        var depth = new float[w * h];
        Array.Fill(pixels, sky);
        var focal = h * 0.5f / MathF.Tan(fov * MathF.PI / 360f);
        var p = new Vector3[pose.P.Length];
        Parallel.For(0, p.Length, new ParallelOptions { MaxDegreeOfParallelism = 8 }, v => p[v] = Vector3.Transform(pose.P[v], matrix));
        var light = Vector3.Normalize(new Vector3(-0.35f, 0.85f, 0.45f));
        const float near = 0.02f;
        var clip = new Vector3[5];
        for (var t = 0; t < scene.Tris.Count; t++)
        {
            if (hide == "gun" && t >= scene.ArmTris) break;
            if (hide.Length > 0 && hide != "gun" && t < scene.ArmTris && SideOf(scene, scene.Tris[t].A) == (hide == "left" ? 1 : 2)) continue;
            var (ia, ib, ic, face) = scene.Tris[t];
            Vector3 a = p[ia], b = p[ib], c = p[ic];
            if (a.Z > -near && b.Z > -near && c.Z > -near) continue;
            var normal = Vector3.Cross(b - a, c - a);
            if (normal.LengthSquared() < 1e-18f) continue;
            normal = Vector3.Normalize(normal);
            var back = Vector3.Dot(normal, -a) < 0;          // the inside of a face: the game does not draw it; shown red
            var shade = 0.42f + 0.58f * MathF.Max(0, Vector3.Dot(back ? -normal : normal, light));
            var ink = scene.FaceColour[face] * shade;
            if (back && inside && t < scene.ArmTris) ink = Within;
            else if (back) { if (eye) continue; ink = new Vector3(0.75f, 0.12f, 0.12f) * shade; }
            // Clip at the near plane.
            var n = 0;
            Span<Vector3> source = [a, b, c];
            for (var k = 0; k < 3; k++)
            {
                Vector3 u = source[k], v = source[(k + 1) % 3];
                bool inU = u.Z <= -near, inV = v.Z <= -near;
                if (inU) clip[n++] = u;
                if (inU != inV) clip[n++] = Vector3.Lerp(u, v, (-near - u.Z) / (v.Z - u.Z));
            }
            for (var k = 1; k + 1 < n; k++) Fill(clip[0], clip[k], clip[k + 1], ink);
        }
        var canvas = new Canvas(width, height, new Rgba32(0, 0, 0));
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var sum = Vector3.Zero;
                for (var j = 0; j < super; j++) for (var i = 0; i < super; i++) sum += pixels[(y * super + j) * w + x * super + i];
                sum /= super * super;
                canvas.Pixels[y * width + x] = new Rgba32(Math.Clamp(sum.X, 0, 1), Math.Clamp(sum.Y, 0, 1), Math.Clamp(sum.Z, 0, 1));
            }
        foreach (var (at, tint) in dots ?? [])
        {
            var q = Vector3.Transform(at, matrix);
            if (q.Z > -near) continue;
            canvas.Disc((w * 0.5f + q.X / -q.Z * focal) / super, (h * 0.5f - q.Y / -q.Z * focal) / super, 3, tint);
        }
        if (caption.Length > 0) canvas.Text(5, 5, caption, new Rgba32(255, 255, 255), 1, new Rgba32(0, 0, 0));
        return canvas;

        void Fill(Vector3 a, Vector3 b, Vector3 c, Vector3 ink)
        {
            float ax = w * 0.5f + a.X / -a.Z * focal, ay = h * 0.5f - a.Y / -a.Z * focal, az = 1 / -a.Z;
            float bx = w * 0.5f + b.X / -b.Z * focal, by = h * 0.5f - b.Y / -b.Z * focal, bz = 1 / -b.Z;
            float cx = w * 0.5f + c.X / -c.Z * focal, cy = h * 0.5f - c.Y / -c.Z * focal, cz = 1 / -c.Z;
            var area = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
            if (MathF.Abs(area) < 1e-6f) return;
            int x0 = Math.Max(0, (int)MathF.Min(ax, MathF.Min(bx, cx))), x1 = Math.Min(w - 1, (int)MathF.Ceiling(MathF.Max(ax, MathF.Max(bx, cx))));
            int y0 = Math.Max(0, (int)MathF.Min(ay, MathF.Min(by, cy))), y1 = Math.Min(h - 1, (int)MathF.Ceiling(MathF.Max(ay, MathF.Max(by, cy))));
            for (var y = y0; y <= y1; y++)
                for (var x = x0; x <= x1; x++)
                {
                    float px = x + 0.5f, py = y + 0.5f;
                    var u = ((bx - px) * (cy - py) - (by - py) * (cx - px)) / area;
                    var v = ((cx - px) * (ay - py) - (cy - py) * (ax - px)) / area;
                    var s = 1 - u - v;
                    if (u < 0 || v < 0 || s < 0) continue;
                    var z = u * az + v * bz + s * cz;
                    var at = y * w + x;
                    if (z <= depth[at]) continue;
                    depth[at] = z;
                    pixels[at] = ink;
                }
        }
    }

    // The hole the player looks through: the pixels of 320x180 where the nearest of the arms' skin is the inside of a
    // face, which the game leaves out (a web or a cuff folded over).
    private static readonly Vector3 Within = new(1, 0, 1);

    public static int Inside(ArmsScene scene, ArmsPose pose) => Shot(scene, pose, "eye", 320, 180, inside: true).Pixels.Count(p => p.R > 200 && p.G < 60 && p.B > 200);

    // Which arm a vertex is on: 1 left, 2 right, 0 neither.
    public static int SideOf(ArmsScene scene, int vertex)
    {
        if (vertex >= scene.ArmVertices || scene.Weights[vertex].Length == 0) return 0;
        var bone = scene.Weights[vertex].MaxBy(x => x.W).Bone;
        for (; bone >= 0; bone = scene.Bones[bone].ParentIndex)
        {
            if (bone == scene.Left.Shoulder) return 1;
            if (bone == scene.Right.Shoulder) return 2;
        }
        return 0;
    }
}
