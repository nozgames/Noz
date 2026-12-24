//
//  `hand check --sheet`: the worst places as pictures, a row each. The hand alone and close
//  (orthographic, fitted to the hand), from the palm side, the back and the thumb's side; with
//  what it holds when it holds something (the first-person guns); and beside them the same hand
//  with the bad joint put to the nearest comfortable angle (its LOOK limits), so the eye sees
//  at once what is wrong. The finger's joints are drawn over the skin, the bad joint ringed red.
//  At most 7 tiles of 210 px a row (under 1600 px), 6 rows a sheet, the words at twice the size.
//

using System.Numerics;
using MeshConvert.Arms;
using MeshConvert.AutoRig;
using SixLabors.ImageSharp.PixelFormats;

namespace MeshConvert.Hands;

public sealed class HandPlace
{
    public HandRow Row = new();
    public HandClip Clip = new();
    public HandRig Rig = new();
    public ArmsScene? Scene;
    public Rigged? Body;
}

public static class HandSheet
{
    private const int Tile = 225, TileH = 260, Rows = 5, Header = 44;
    private static readonly Rgba32 Ink = new(240, 240, 240), Back = new(34, 36, 42), Bad = new(235, 50, 40), Joint = new(255, 210, 60);

    // The worst places, one per (clip, hand, finger, joint): the same fault in many clips is shown once.
    public static List<HandPlace> Pick(List<HandPlace> places, int top)
    {
        var seen = new HashSet<string>();
        var picked = new List<HandPlace>();
        foreach (var p in places.OrderBy(p => p.Row.Order).ThenByDescending(p => p.Row.Score))
        {
            if (!seen.Add($"{p.Row.Hand} {p.Row.Finger} {p.Row.Joint} {p.Row.Rule}")) continue;
            picked.Add(p);
            if (picked.Count >= top) break;
        }
        return picked;
    }

    public static List<string> Write(List<HandPlace> places, string path)
    {
        var files = new List<string>();
        for (var s = 0; s * Rows < places.Count; s++)
        {
            var part = places.Skip(s * Rows).Take(Rows).ToList();
            var tiles = part.Max(p => p.Scene != null ? 7 : 6);
            tiles = Math.Min(tiles, 7);
            var sheet = new Canvas(tiles * Tile, part.Count * (TileH + Header), Back);
            for (var i = 0; i < part.Count; i++) Row(sheet, part[i], s * Rows + i + 1, i * (TileH + Header));
            var file = places.Count <= Rows ? path : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, $"{Path.GetFileNameWithoutExtension(path)}_{s + 1}{Path.GetExtension(path)}");
            sheet.Save(file);
            files.Add(file);
        }
        return files;
    }

    // What to draw: the skinned surface, which vertices are the hand's, which triangles are held.
    private sealed class Surface
    {
        public Vector3[] Rest = [];
        public (int Bone, float W)[][] Weights = [];
        public (int A, int B, int C)[] Tris = [];
        public Vector3[] Colour = [];           // per triangle
        public bool[] Held = [];                // per triangle: what the hand holds
        public int[] Face = [];                 // per triangle: its polygon (a diagonal is no edge)
    }

    private static Surface Of(HandPlace p)
    {
        if (p.Scene is { } scene)
            return new Surface
            {
                Rest = scene.Rest, Weights = scene.Weights, Tris = [.. scene.Tris.Select(t => (t.A, t.B, t.C))],
                Colour = [.. scene.Tris.Select(t => scene.FaceColour[t.Face])], Held = [.. scene.Tris.Select((t, i) => i >= scene.ArmTris)],
                Face = [.. scene.Tris.Select(t => t.Face)],
            };
        var body = p.Body!;
        var skin = new Vector3(0.80f, 0.62f, 0.50f);
        return new Surface
        {
            Rest = body.Mesh.P, Weights = body.W, Tris = [.. body.Mesh.Tris],
            Colour = [.. body.Mesh.Tris.Select(t => body.Tint is { } tint ? (tint[t.Item1] + tint[t.Item2] + tint[t.Item3]) / 3 : skin)], Held = new bool[body.Mesh.Tris.Length],
            Face = body.Mesh.TriFace,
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
            foreach (var (b, w) in s.Weights[v]) { sum += Vector3.Transform(s.Rest[v], move[b]) * w; total += w; }
            p[v] = total > 0 ? sum / total : s.Rest[v];
        }
        return p;
    }

    private static void Row(Canvas sheet, HandPlace p, int rank, int y)
    {
        var r = p.Row;
        var hand = p.Rig.Hands.First(h => h.Side == r.Hand);
        var world = p.Clip.World[Math.Clamp(r.Frame, 0, p.Clip.World.Length - 1)];
        var fi = hand.Fingers.FindIndex(f => f.Name == r.Finger.Split('+')[0]);
        var jk = fi >= 0 ? Enumerable.Range(0, hand.Fingers[fi].Bones.Length).FirstOrDefault(k => hand.Fingers[fi].Joint(k) == r.Joint, -1) : -1;
        var fixedWorld = Fixed(p, hand, fi, jk, world, out var fixedWords);

        var surface = Of(p);
        var bones = p.Rig.Bones;
        var handBones = new HashSet<int>(hand.Fingers.SelectMany(f => f.Tip >= 0 ? f.Bones.Append(f.Tip) : f.Bones)) { hand.Bone };
        var isHand = surface.Weights.Select(w => w.Sum(x => handBones.Contains(x.Bone) ? x.W : 0) > 0.5f).ToArray();
        // The finger at fault drawn lighter, so its skin reads against the joint line.
        var fingerBones = fi >= 0 ? new HashSet<int>(hand.Fingers[fi].Tip >= 0 ? hand.Fingers[fi].Bones.Append(hand.Fingers[fi].Tip) : hand.Fingers[fi].Bones) : [];
        var lit = surface.Weights.Select(w => w.Sum(x => fingerBones.Contains(x.Bone) ? x.W : 0) > 0.5f).ToArray();
        surface.Colour = [.. surface.Tris.Select((t, i) => lit[t.A] && lit[t.B] && lit[t.C] && !surface.Held[i] ? new Vector3(0.85f, 0.72f, 0.45f) : surface.Colour[i])];
        var at = Skin(surface, bones, world);
        var at2 = fixedWorld != null ? Skin(surface, bones, fixedWorld) : null;
        var read = HandMeasure.Read(p.Rig, hand, world);

        var head = $"{rank}. {r.Status} {(r.Gun.Length > 0 ? r.Gun + " " : "")}{r.Clip} FRAME {r.Frame}{(r.Last > r.First ? $" ({r.First}-{r.Last}{(r.Held ? " HELD" : "")})" : "")}: {r.Place}";
        var limit = float.IsInfinity(r.Fail) ? $"LOOK PAST {r.Look:0}" : $"LOOK {r.Look:0} FAIL {r.Fail:0}";
        sheet.Text(6, y + 4, Clip(head, sheet.W / 12 - 1), Ink, 2);
        sheet.Text(6, y + 24, Clip($"{r.Text.Replace("'", "")} ({limit})", sheet.W / 12 - 1), r.Status == "FAIL" ? new Rgba32(255, 150, 140) : new Rgba32(255, 220, 140), 2);

        var views = new List<(string Name, Vector3 From, Vector3[] P, Matrix4x4[] W, bool Held)>
        {
            ("PALM", read.Volar, at, world, false), ("BACK", -read.Volar, at, world, false), ("THUMB SIDE", read.Radial, at, world, false),
        };
        if (p.Scene != null) views.Add(("+ WHAT IT HOLDS", Vector3.Normalize(read.Radial + read.Volar * 0.6f), at, world, true));
        if (at2 != null)
        {
            views.Add(("PUT BACK: PALM", read.Volar, at2, fixedWorld!, false));
            views.Add(("PUT BACK: BACK", -read.Volar, at2, fixedWorld!, false));
            views.Add(("PUT BACK: THUMB", read.Radial, at2, fixedWorld!, false));
        }
        if (r.Rule.StartsWith("skin.", StringComparison.Ordinal) && fi >= 0 && jk >= 0 && p.Clip.Skin is { } skin)
        {
            Close(sheet, p, surface, hand, fi, jk, skin, world, at, isHand, y);
            return;
        }
        // One scale for every tile of the row: the hand as it is.
        var centre = Vector3.Zero;
        var n = 0;
        for (var v = 0; v < at.Length; v++) if (isHand[v]) { centre += at[v]; n++; }
        centre = n > 0 ? centre / n : world[hand.Bone].Translation;
        var radius = 0.02f;
        for (var v = 0; v < at.Length; v++) if (isHand[v]) radius = MathF.Max(radius, (at[v] - centre).Length());
        radius *= 1.08f;
        for (var i = 0; i < views.Count; i++)
        {
            var (name, from, pos, w, held) = views[i];
            var tile = Draw(surface, pos, isHand, held, centre, Vector3.Normalize(from), read.Along, radius);
            Marks(tile, p.Rig, hand, w, fi, jk, centre, Vector3.Normalize(from), read.Along, radius);
            tile.Text(4, TileH - 12, name, Ink, 1, new Rgba32(0, 0, 0));
            sheet.Blit(tile, i * Tile, y + Header);
        }
        if (at2 == null) sheet.Text(views.Count * Tile + 8, y + Header + 40, fixedWords.Length > 0 ? Clip(fixedWords, 22) : "", Ink, 1);
    }

    // A skin row: the joint close, posed and at rest, its faces' edges drawn, only its finger and the
    // hand round it: from the side (across the hinge), the palm side and the back; then the hand.
    private static void Close(Canvas sheet, HandPlace p, Surface surface, Hand hand, int fi, int jk, HandSkin skin, Matrix4x4[] world, Vector3[] at, bool[] isHand, int y)
    {
        var joint = skin.JointsOf(hand).FirstOrDefault(x => x.Finger == fi && x.K == jk).J;
        var d = joint?.D ?? hand.Width;
        var f = hand.Fingers[fi];
        var mine = new HashSet<int>(f.Tip >= 0 ? f.Bones.Append(f.Tip) : f.Bones) { hand.Bone };
        var onFinger = surface.Weights.Select(w => w.Sum(x => mine.Contains(x.Bone) ? x.W : 0) > 0.5f).ToArray();
        var rest = p.Rig.Bones.Select(b => b.Model).ToArray();
        var atRest = Skin(surface, p.Rig.Bones, rest);
        var tiles = new List<(string Name, Canvas Tile)>();
        foreach (var (name, w, pos) in new[] { ("", world, at), ("AT REST: ", rest, atRest) })
        {
            var read = HandMeasure.Read(p.Rig, hand, w);
            var c = read.Points[fi][jk];
            var dir = read.Dir[fi][jk];
            var pad = read.Pad[fi][jk];
            var side = Vector3.Normalize(Vector3.Cross(dir, pad));
            var near = new bool[pos.Length];
            for (var v = 0; v < pos.Length; v++) near[v] = onFinger[v] && (pos[v] - c).Length() < d * 2.2f;
            foreach (var (view, from) in new[] { ("SIDE", side), ("PALM SIDE", pad), ("BACK", -pad) })
            {
                var tile = Draw(surface, pos, near, false, c, from, dir, d * 1.7f, edges: true);
                Marks(tile, p.Rig, hand, w, fi, jk, c, from, dir, d * 1.7f);
                if (p.Row.Rule == "skin.thick") Sections(tile, skin.Sections(p.Rig, hand, w, fi, jk), c, from, dir, d * 1.7f);
                tiles.Add((name + view, tile));
            }
            if (name.Length > 0) break;
        }
        var hread = HandMeasure.Read(p.Rig, hand, world);
        var centre = Vector3.Zero;
        var n = 0;
        for (var v = 0; v < at.Length; v++) if (isHand[v]) { centre += at[v]; n++; }
        centre = n > 0 ? centre / n : world[hand.Bone].Translation;
        var radius = 0.02f;
        for (var v = 0; v < at.Length; v++) if (isHand[v]) radius = MathF.Max(radius, (at[v] - centre).Length());
        var whole = Draw(surface, at, isHand, p.Scene != null, centre, Vector3.Normalize(hread.Radial + hread.Volar * 0.6f), hread.Along, radius * 1.08f);
        Marks(whole, p.Rig, hand, world, fi, jk, centre, Vector3.Normalize(hread.Radial + hread.Volar * 0.6f), hread.Along, radius * 1.08f);
        tiles.Insert(3, ("THE HAND", whole));
        for (var i = 0; i < tiles.Count && i < 7; i++)
        {
            tiles[i].Tile.Text(4, TileH - 12, tiles[i].Name, Ink, 1, new Rgba32(0, 0, 0));
            sheet.Blit(tiles[i].Tile, i * Tile, y + Header);
        }
    }

    private static string Clip(string s, int max) => s.Length <= max ? s : s[..(max - 3)] + "...";

    // The hand with the joint at the nearest comfortable angle (null: the rule is not one joint's).
    private static Matrix4x4[]? Fixed(HandPlace p, Hand hand, int fi, int jk, Matrix4x4[] world, out string words)
    {
        words = "";
        var r = p.Row;
        if (fi < 0 || jk < 0) { words = "NO ONE JOINT TO PUT BACK"; return null; }
        var copy = (Matrix4x4[])world.Clone();
        var read = HandMeasure.Read(p.Rig, hand, copy);
        if (r.Rule == "couple.end")
        {
            var middle = read.Joints[fi][1];
            var end = read.Joints[fi][2];
            HandPose.Set(p.Rig, hand, fi, 2, copy, MathF.Min(end.Flex, MathF.Max(0, middle.Flex) + HandLimits.All["couple.end"].Look * 0.8f), end.Side, end.Twist);
            return copy;
        }
        if (r.Rule == "thumb.zigzag")
        {
            // The knuckle bent only as far as its base has come out of the palm.
            var knuckle = read.Joints[fi][1];
            HandPose.Set(p.Rig, hand, fi, 1, copy, HandLimits.ThumbKnuckleFree + MathF.Max(0, read.Joints[fi][0].Flex), knuckle.Side, knuckle.Twist);
            return copy;
        }
        if (!r.Rule.Contains('.') || r.Rule.StartsWith("couple", StringComparison.Ordinal)) { words = "NO ONE JOINT TO PUT BACK"; return null; }
        var target = HandFix.Clamp(hand.Fingers[fi], jk, read.Joints[fi][jk]);
        HandPose.Set(p.Rig, hand, fi, jk, copy, target.Flex, target.Side, target.Twist);
        return copy;
    }

    // Orthographic: the camera at `from` (a direction), up along the hand, fitted to `radius`.
    private static Canvas Draw(Surface s, Vector3[] p, bool[] isHand, bool held, Vector3 centre, Vector3 from, Vector3 up, float radius, bool edges = false)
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
            var mine = s.Held[t] ? held && Near(p[a], centre, radius * 1.4f) : isHand[a] && isHand[b] || isHand[b] && isHand[c] || isHand[a] && isHand[c];
            if (!mine) continue;
            var normal = Vector3.Cross(p[b] - p[a], p[c] - p[a]);
            if (normal.LengthSquared() < 1e-20f) continue;
            normal = Vector3.Normalize(normal);
            var facing = Vector3.Dot(normal, from);
            var shade = 0.35f + 0.65f * MathF.Abs(Vector3.Dot(normal, light));
            var colour = s.Held[t] ? new Vector3(0.45f, 0.55f, 0.70f) : s.Colour[t];
            if (facing < 0 && !s.Held[t]) colour = Vector3.Lerp(colour, new Vector3(0.6f, 0.15f, 0.15f), 0.5f);
            Fill(canvas, Project(p[a]), Project(p[b]), Project(p[c]), colour * shade);
        }
        if (edges)
        {
            // The polygons' own edges (a polygon's triangles share their diagonals).
            var faces = new Dictionary<(int, int), int>();
            var keep = new HashSet<(int, int)>();
            for (var t = 0; t < s.Tris.Length; t++)
            {
                var (a, b, c) = s.Tris[t];
                if (s.Held[t] || !(isHand[a] && isHand[b] && isHand[c])) continue;
                foreach (var (x, y) in new[] { (a, b), (b, c), (c, a) })
                {
                    var key = (Math.Min(x, y), Math.Max(x, y));
                    var face = s.Face.Length > t ? s.Face[t] : t;
                    if (faces.TryGetValue(key, out var other) && other == face) keep.Remove(key);
                    else { faces[key] = face; keep.Add(key); }
                }
            }
            var ink = new Rgba32(20, 20, 26);
            foreach (var (a, b) in keep)
            {
                var (pa, pb) = (Project(p[a]), Project(p[b]));
                canvas.Line(pa.X, pa.Y, pb.X, pb.Y, 1, ink, pa.Z + radius * 0.01f, pb.Z + radius * 0.01f, 0.12f);
            }
        }
        return canvas;
    }

    private static bool Near(Vector3 v, Vector3 c, float r) => (v - c).LengthSquared() < r * r;

    private static void Fill(Canvas canvas, (float X, float Y, float Z) a, (float X, float Y, float Z) b, (float X, float Y, float Z) c, Vector3 colour)
    {
        var area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        if (MathF.Abs(area) < 1e-6f) return;
        int x0 = Math.Max(0, (int)MathF.Min(a.X, MathF.Min(b.X, c.X))), x1 = Math.Min(canvas.W - 1, (int)MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X))));
        int y0 = Math.Max(0, (int)MathF.Min(a.Y, MathF.Min(b.Y, c.Y))), y1 = Math.Min(canvas.H - 1, (int)MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, c.Y))));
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

    // skin.thick's sections drawn over everything: the finger's own section cyan, the line across it
    // the measure took white.
    private static void Sections(Canvas canvas, List<(Vector3 A, Vector3 B, bool Across)> drawn, Vector3 centre, Vector3 from, Vector3 up, float radius)
    {
        up = Vector3.Normalize(up - from * Vector3.Dot(up, from));
        var right = Vector3.Cross(up, from);
        var scale = (MathF.Min(Tile, TileH) * 0.5f - 6) / radius;
        (float X, float Y) P(Vector3 v) { var d = v - centre; return (Tile * 0.5f + Vector3.Dot(d, right) * scale, TileH * 0.5f - Vector3.Dot(d, up) * scale); }
        foreach (var (a, b, across) in drawn)
        {
            var (pa, pb) = (P(a), P(b));
            canvas.Line(pa.X, pa.Y, pb.X, pb.Y, across ? 3 : 2, across ? new Rgba32(255, 255, 255) : new Rgba32(80, 230, 240), float.MaxValue, float.MaxValue, 1);
        }
    }

    // The finger's joints as a line over the skin (fainter behind it), the bad joint ringed.
    private static void Marks(Canvas canvas, HandRig rig, Hand hand, Matrix4x4[] world, int fi, int jk, Vector3 centre, Vector3 from, Vector3 up, float radius)
    {
        up = Vector3.Normalize(up - from * Vector3.Dot(up, from));
        var right = Vector3.Cross(up, from);
        var scale = (MathF.Min(Tile, TileH) * 0.5f - 6) / radius;
        (float X, float Y, float Z) P(Vector3 v) { var d = v - centre; return (Tile * 0.5f + Vector3.Dot(d, right) * scale, TileH * 0.5f - Vector3.Dot(d, up) * scale, Vector3.Dot(d, from)); }
        if (fi < 0) return;
        var read = HandMeasure.Read(rig, hand, world);
        var pts = read.Points[fi];
        for (var k = 0; k + 1 < pts.Length; k++)
        {
            var (a, b) = (P(pts[k]), P(pts[k + 1]));
            canvas.Line(a.X, a.Y, b.X, b.Y, 2, Joint, a.Z, b.Z, 0.6f);
        }
        if (jk >= 0)
        {
            var j = P(pts[jk]);
            for (var ring = 0; ring < 3; ring++)
            {
                var rr = 7 + ring * 0.7f;
                for (var a = 0; a < 48; a++)
                {
                    var t = a / 48f * MathF.Tau;
                    canvas.Blend((int)(j.X + MathF.Cos(t) * rr), (int)(j.Y + MathF.Sin(t) * rr), Bad);
                }
            }
        }
    }
}
