//
//  `pose check --sheet`: the worst places as pictures, a row each: the body as the clip has it, from
//  the front and from the joint's side, and a close look at the joint; then the same with the joint
//  turned back toward its rest until the rule reads its LOOK limit (PoseCheck.PutBack: the nearest
//  allowed pose along the way back; a pop's joint halfway between its neighbouring frames,
//  SMOOTHED), so the eye sees what is wrong. The skeleton's line is drawn
//  over the skin, the joint ringed red. 6 tiles of 225 px a row (1350 px), 5 rows a sheet.
//

using System.Numerics;
using MeshConvert.Arms;
using MeshConvert.AutoRig;
using MeshConvert.Hands;
using SixLabors.ImageSharp.PixelFormats;

namespace MeshConvert.Joints;

public sealed class PosePlace
{
    public HandRow Row = new();
    public HandClip Clip = new();
    public BodyRig Rig = new();
    public ArmsScene? Scene;
    public Rigged? Body;
}

public static class PoseSheet
{
    private const int Tile = 225, TileH = 300, Rows = 5, Header = 44;
    private static readonly Rgba32 Ink = new(240, 240, 240), Back = new(34, 36, 42), Bad = new(235, 50, 40), Bone = new(255, 210, 60);

    // One per (side, place, rule): the same fault in many clips shown once.
    public static List<PosePlace> Pick(List<PosePlace> places, int top)
    {
        var seen = new HashSet<string>();
        var picked = new List<PosePlace>();
        foreach (var p in places.OrderBy(p => p.Row.Order).ThenByDescending(p => p.Row.Score))
        {
            if (!seen.Add($"{p.Row.Hand} {p.Row.Finger} {p.Row.Rule}")) continue;
            picked.Add(p);
            if (picked.Count >= top) break;
        }
        return picked;
    }

    public static List<string> Write(List<PosePlace> places, string path)
    {
        var files = new List<string>();
        for (var s = 0; s * Rows < places.Count; s++)
        {
            var part = places.Skip(s * Rows).Take(Rows).ToList();
            var sheet = new Canvas(6 * Tile, part.Count * (TileH + Header), Back);
            for (var i = 0; i < part.Count; i++) Row(sheet, part[i], s * Rows + i + 1, i * (TileH + Header));
            var file = places.Count <= Rows ? path : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, $"{Path.GetFileNameWithoutExtension(path)}_{s + 1}{Path.GetExtension(path)}");
            sheet.Save(file);
            files.Add(file);
        }
        return files;
    }

    private sealed class Surface
    {
        public Vector3[] Rest = [];
        public (int Bone, float W)[][] Weights = [];
        public (int A, int B, int C)[] Tris = [];
        public Vector3[] Colour = [];
        public bool[] Held = [];
    }

    private static Surface Of(PosePlace p)
    {
        if (p.Scene is { } scene)
            return new Surface
            {
                Rest = scene.Rest, Weights = scene.Weights, Tris = [.. scene.Tris.Select(t => (t.A, t.B, t.C))],
                Colour = [.. scene.Tris.Select(t => scene.FaceColour[t.Face])], Held = [.. scene.Tris.Select((t, i) => i >= scene.ArmTris)],
            };
        var body = p.Body!;
        var skin = new Vector3(0.80f, 0.62f, 0.50f);
        return new Surface
        {
            Rest = body.Mesh.P, Weights = body.W, Tris = [.. body.Mesh.Tris],
            Colour = [.. body.Mesh.Tris.Select(t => body.Tint is { } tint ? (tint[t.Item1] + tint[t.Item2] + tint[t.Item3]) / 3 : skin)], Held = new bool[body.Mesh.Tris.Length],
        };
    }

    private static Vector3[] Skin(Surface s, IReadOnlyList<Rig.RigBone> bones, Matrix4x4[] world)
    {
        var move = new Matrix4x4[bones.Count];
        for (var j = 0; j < move.Length; j++) move[j] = Matrix4x4.Invert(bones[j].Model, out var inv) ? inv * world[j] : world[j];
        var p = new Vector3[s.Rest.Length];
        for (var v = 0; v < p.Length; v++)
        {
            Vector3 sum = default;
            var total = 0f;
            foreach (var (b, w) in s.Weights[v]) { if (b < move.Length) { sum += Vector3.Transform(s.Rest[v], move[b]) * w; total += w; } }
            p[v] = total > 0 ? sum / total : s.Rest[v];
        }
        return p;
    }

    private static void Row(Canvas sheet, PosePlace p, int rank, int y)
    {
        var r = p.Row;
        var rig = p.Rig;
        var world = p.Clip.World[Math.Clamp(r.Frame, 0, p.Clip.World.Length - 1)];
        var pop = r.Rule == "pop";
        var back = pop ? PoseCheck.Smooth(rig, r, p.Clip, out var bone) : PoseCheck.PutBack(rig, r, world, out bone);
        var put = pop ? "SMOOTHED" : "PUT BACK";
        var surface = Of(p);
        var at = Skin(surface, rig.Bones, world);
        var at2 = back != null ? Skin(surface, rig.Bones, back) : null;

        var head = $"{rank}. {r.Status} {(r.Gun.Length > 0 ? r.Gun + " " : "")}{r.Clip} FRAME {r.Frame}{(r.Last > r.First ? $" ({r.First}-{r.Last}{(r.Held ? " HELD" : "")})" : "")}: {r.Place.ToUpperInvariant()}";
        var limit = float.IsInfinity(r.Fail) ? $"LOOK PAST {r.Look:0}" : $"LOOK {r.Look:0} FAIL {r.Fail:0}";
        sheet.Text(6, y + 4, Cut(head, sheet.W / 12 - 1), Ink, 2);
        sheet.Text(6, y + 24, Cut($"{r.Text.Replace("'", "")} ({limit})", sheet.W / 12 - 1), r.Status == "FAIL" ? new Rgba32(255, 150, 140) : new Rgba32(255, 220, 140), 2);

        // The body's way at that frame: its pelvis's (or chest's) axes.
        var turns = world.Select(m => BodyRig.Turn(m)).ToArray();
        var root = rig.Pelvis >= 0 ? rig.Pelvis : rig.Chest >= 0 ? rig.Chest : 0;
        var up = rig.Carry(turns, root, rig.Up);
        var front = rig.Carry(turns, root, rig.Forward);
        var side = rig.Carry(turns, root, rig.RightAxis) * (r.Hand == "left" ? -1 : 1);
        if (p.Scene != null) front = -front;   // the first-person arms: seen from the camera's side
        var joint = bone >= 0 ? world[bone].Translation : world[root].Translation;

        // The whole figure's size, one scale for its tiles; the close look round the joint.
        // Its box without the farthest 1% each way (a stray vertex), the close look a segment and a
        // half round the joint.
        float Q(Func<Vector3, float> axis, float q) { var v = at.Select(axis).OrderBy(x => x).ToArray(); return v[(int)Math.Clamp(q * (v.Length - 1), 0, v.Length - 1)]; }
        var lo = new Vector3(Q(v => v.X, 0.01f), Q(v => v.Y, 0.01f), Q(v => v.Z, 0.01f));
        var hi = new Vector3(Q(v => v.X, 0.99f), Q(v => v.Y, 0.99f), Q(v => v.Z, 0.99f));
        var centre = (lo + hi) / 2;
        var radius = MathF.Max(hi.X - lo.X, MathF.Max(hi.Y - lo.Y, hi.Z - lo.Z)) * 0.55f;
        var segment = 0.1f;
        if (bone >= 0)
        {
            var child = Enumerable.Range(0, rig.Bones.Count).FirstOrDefault(j => rig.Bones[j].ParentIndex == bone, -1);
            var parent = rig.Bones[bone].ParentIndex;
            segment = child >= 0 ? (world[child].Translation - joint).Length() : parent >= 0 ? (world[parent].Translation - joint).Length() : segment;
        }
        var close = Math.Clamp(segment * 1.6f, 0.06f, radius * 0.5f);
        var views = new List<(string Name, Vector3 From, Vector3[] P, Matrix4x4[] W, Vector3 Centre, float Radius)>
        {
            ("FRONT", front, at, world, centre, radius), ("SIDE", side, at, world, centre, radius), ("CLOSE", Vector3.Normalize(front + side), at, world, joint, close),
        };
        if (at2 != null)
        {
            views.Add(($"{put}: FRONT", front, at2, back!, centre, radius));
            views.Add(($"{put}: SIDE", side, at2, back!, centre, radius));
            views.Add(($"{put}: CLOSE", Vector3.Normalize(front + side), at2, back!, joint, close));
        }
        for (var i = 0; i < views.Count; i++)
        {
            var (name, from, pos, w, c, rad) = views[i];
            var tile = Draw(surface, pos, c, Vector3.Normalize(from), up, rad);
            Marks(tile, rig, w, bone, c, Vector3.Normalize(from), up, rad);
            tile.Text(4, TileH - 12, name, Ink, 1, new Rgba32(0, 0, 0));
            sheet.Blit(tile, i * Tile, y + Header);
        }
        if (at2 == null) sheet.Text(3 * Tile + 8, y + Header + 40, "NO ONE JOINT TO PUT BACK", Ink, 1);
    }

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..(max - 3)] + "...";

    private static Canvas Draw(Surface s, Vector3[] p, Vector3 centre, Vector3 from, Vector3 up, float radius)
    {
        var canvas = new Canvas(Tile, TileH, new Rgba32(52, 55, 62)) { Depth = new float[Tile * TileH] };
        Array.Fill(canvas.Depth, float.MinValue);
        up = Vector3.Normalize(up - from * Vector3.Dot(up, from));
        var right = Vector3.Cross(up, from);
        var scale = (MathF.Min(Tile, TileH) * 0.5f - 6) / radius;
        var light = Vector3.Normalize(from * 0.8f + up * 0.5f + right * 0.3f);
        (float X, float Y, float Z) Project(Vector3 v)
        {
            var d = v - centre;
            return (Tile * 0.5f + Vector3.Dot(d, right) * scale, TileH * 0.5f - Vector3.Dot(d, up) * scale, Vector3.Dot(d, from));
        }
        for (var t = 0; t < s.Tris.Length; t++)
        {
            var (a, b, c) = s.Tris[t];
            var normal = Vector3.Cross(p[b] - p[a], p[c] - p[a]);
            if (normal.LengthSquared() < 1e-20f) continue;
            normal = Vector3.Normalize(normal);
            var shade = 0.35f + 0.65f * MathF.Abs(Vector3.Dot(normal, light));
            var colour = s.Held[t] ? new Vector3(0.45f, 0.55f, 0.70f) : s.Colour[t];
            Fill(canvas, Project(p[a]), Project(p[b]), Project(p[c]), colour * shade);
        }
        return canvas;
    }

    private static void Fill(Canvas canvas, (float X, float Y, float Z) a, (float X, float Y, float Z) b, (float X, float Y, float Z) c, Vector3 colour)
    {
        var area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        if (MathF.Abs(area) < 1e-6f) return;
        int x0 = Math.Max(0, (int)MathF.Min(a.X, MathF.Min(b.X, c.X))), x1 = Math.Min(canvas.W - 1, (int)MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X))));
        int y0 = Math.Max(0, (int)MathF.Min(a.Y, MathF.Min(b.Y, c.Y))), y1 = Math.Min(canvas.H - 1, (int)MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, c.Y))));
        if (x0 > x1 || y0 > y1) return;
        var ink = new Rgba32(Math.Clamp(colour.X, 0, 1), Math.Clamp(colour.Y, 0, 1), Math.Clamp(colour.Z, 0, 1));
        for (var y = y0; y <= y1; y++)
            for (var x = x0; x <= x1; x++)
            {
                float px = x + 0.5f, py = y + 0.5f;
                var u = ((b.X - px) * (c.Y - py) - (b.Y - py) * (c.X - px)) / area;
                var v = ((c.X - px) * (a.Y - py) - (c.Y - py) * (a.X - px)) / area;
                var w = 1 - u - v;
                if (u < 0 || v < 0 || w < 0) continue;
                var z = u * a.Z + v * b.Z + w * c.Z;
                var i = y * canvas.W + x;
                if (z <= canvas.Depth![i]) continue;
                canvas.Depth[i] = z;
                canvas.Pixels[i] = ink;
            }
    }

    // The skeleton's line from the joint's parent to its child, the joint ringed.
    private static void Marks(Canvas canvas, BodyRig rig, Matrix4x4[] world, int bone, Vector3 centre, Vector3 from, Vector3 up, float radius)
    {
        up = Vector3.Normalize(up - from * Vector3.Dot(up, from));
        var right = Vector3.Cross(up, from);
        var scale = (MathF.Min(Tile, TileH) * 0.5f - 6) / radius;
        (float X, float Y, float Z) P(Vector3 v) { var d = v - centre; return (Tile * 0.5f + Vector3.Dot(d, right) * scale, TileH * 0.5f - Vector3.Dot(d, up) * scale, Vector3.Dot(d, from)); }
        if (bone < 0) return;
        var bones = rig.Bones;
        var parent = bones[bone].ParentIndex;
        var children = Enumerable.Range(0, bones.Count).Where(j => bones[j].ParentIndex == bone).ToList();
        var line = new List<Vector3>();
        if (parent >= 0) line.Add(world[parent].Translation);
        line.Add(world[bone].Translation);
        if (children.Count > 0) line.Add(world[children[0]].Translation);
        for (var k = 0; k + 1 < line.Count; k++)
        {
            var (a, b) = (P(line[k]), P(line[k + 1]));
            canvas.Line(a.X, a.Y, b.X, b.Y, 2, Bone, a.Z, b.Z, 0.6f);
        }
        var j0 = P(world[bone].Translation);
        for (var ring = 0; ring < 3; ring++)
        {
            var rr = 7 + ring * 0.7f;
            for (var a = 0; a < 48; a++)
            {
                var t = a / 48f * MathF.Tau;
                canvas.Blend((int)(j0.X + MathF.Cos(t) * rr), (int)(j0.Y + MathF.Sin(t) * rr), Bad);
            }
        }
    }
}
