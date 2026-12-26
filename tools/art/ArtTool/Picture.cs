//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Pictures by the engine: what the game draws a mesh with (Shapes3D and its shaders, the palette's
//  texture, all the light at a spot of a level: Place), at four samples and twice the size, halved.
//  Shadows and lamps are a frame's, so each such picture is one; without a level (the engine's light, its
//  sun over the camera's shoulder) and of effects several are. The views are the editor's `picture`'s and
//  MeshConvert render's: yaw about +Y from the model's front (+Z), pitch up.
//

using System.Numerics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace NoZ.Art;

public readonly record struct View(string Name, float Yaw, float Pitch)
{
    public static readonly View[] Named =
    [
        new("front34", -35f, 20f), new("front", 0f, 5f), new("right", -90f, 5f), new("left34", 35f, 20f), new("right34", -35f, 20f), new("back34", 145f, 20f), new("back", 180f, 5f), new("left", 90f, 5f),
        new("top", 0f, 89.5f), new("below", -35f, -35f), new("bottom", 0f, -89.5f),
    ];

    // A name, `yaw,pitch` in degrees, a name with a pitch of its own (front,-40), or a yaw alone, as high as `front`.
    public static View Parse(string text)
    {
        foreach (var view in Named)
            if (view.Name.Equals(text, StringComparison.OrdinalIgnoreCase)) return view;
        var parts = text.Split(',');
        if (parts.Length == 2 && Text.Number(parts[0], out var yaw) && Text.Number(parts[1], out var pitch)) return new View(text, yaw, Math.Clamp(pitch, -89.5f, 89.5f));
        if (parts.Length == 2 && Text.Number(parts[1], out var tilt) && Named.FirstOrDefault(v => v.Name.Equals(parts[0], StringComparison.OrdinalIgnoreCase)) is { Name: not null } from) return new View(text, from.Yaw, Math.Clamp(tilt, -89.5f, 89.5f));
        if (parts.Length == 1 && Text.Number(text, out var alone)) return new View(text, alone, 5f);
        throw new ArtException($"no view `{text}`: {string.Join(", ", Named.Select(v => v.Name))}, one of them with a pitch, front/-40, or yaw/pitch in degrees, 40/10");
    }
}

// Where a picture is taken from. Distance is to the target; two cameras of one distance and one
// height in pixels show things at one scale.
public readonly record struct Viewpoint(Vector3 Target, float Yaw, float Pitch, float Distance)
{
    public const float FieldOfView = 30f * MathF.PI / 180f;
    private const float Margin = 1.05f;

    public Vector3 ToEye
    {
        get
        {
            var (sinYaw, cosYaw) = MathF.SinCos(Yaw * (MathF.PI / 180f));
            var (sinPitch, cosPitch) = MathF.SinCos(Pitch * (MathF.PI / 180f));
            return new Vector3(cosPitch * sinYaw, sinPitch, cosPitch * cosYaw);
        }
    }

    public void Axes(out Vector3 right, out Vector3 up)
    {
        var toEye = ToEye;
        right = Vector3.Normalize(Vector3.Cross(MathF.Abs(toEye.Y) > 0.99f ? -Vector3.UnitZ * MathF.Sign(toEye.Y) : Vector3.UnitY, toEye));
        up = Vector3.Cross(toEye, right);
    }

    // Where a point is in a picture of this size; null: behind the camera.
    public Vector2? On(Vector3 point, int width, int height)
    {
        Axes(out var right, out var up);
        var at = point - Target;
        var depth = Distance - Vector3.Dot(at, ToEye);
        if (depth < 0.01f) return null;
        var scale = height * 0.5f / MathF.Tan(FieldOfView * 0.5f) / depth;
        return new Vector2(width * 0.5f + Vector3.Dot(at, right) * scale, height * 0.5f - Vector3.Dot(at, up) * scale);
    }

    // How wide a picture from here has to be for all the points, over its height.
    public float AspectOf(IReadOnlyList<Vector3> points)
    {
        Axes(out var right, out _);
        var toEye = ToEye;
        var tan = MathF.Tan(FieldOfView * 0.5f) / Margin;
        var widest = 0.02f;
        foreach (var p in points)
        {
            var at = p - Target;
            widest = MathF.Max(widest, MathF.Abs(Vector3.Dot(at, right)) / MathF.Max(Distance - Vector3.Dot(at, toEye), 1e-4f));
        }
        return Math.Clamp(widest / tan, 0.15f, 3f);
    }

    // The nearest camera of this view that has every point in the picture, the points in its middle.
    // aspect: the picture's width over its height, 0 to take the points' own (between the two limits).
    public static Viewpoint Fit(IReadOnlyList<Vector3> points, View view, float yaw, ref float aspect)
    {
        var box = Box.Empty;
        foreach (var p in points) box = box.With(p);
        if (box.IsEmpty) throw new ArtException("nothing to draw");
        var camera = new Viewpoint(box.Middle, view.Yaw + yaw, view.Pitch, 1f);
        camera.Axes(out var right, out var up);
        var toEye = camera.ToEye;
        if (aspect <= 0f)
        {
            float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue;
            foreach (var p in points)
            {
                var (x, y) = (Vector3.Dot(p, right), Vector3.Dot(p, up));
                (x0, x1, y0, y1) = (MathF.Min(x0, x), MathF.Max(x1, x), MathF.Min(y0, y), MathF.Max(y1, y));
            }
            aspect = Math.Clamp((x1 - x0) / MathF.Max(y1 - y0, 1e-4f), 0.4f, 2f);
        }
        var tanY = MathF.Tan(FieldOfView * 0.5f) / Margin;
        var tanX = tanY * aspect;
        // Each side's nearest plane through the points: where the opposite two meet is the camera.
        for (var pass = 0; pass < 2; pass++)
        {
            float left = float.MinValue, rightmost = float.MinValue, low = float.MinValue, high = float.MinValue;
            foreach (var point in points)
            {
                var p = point - camera.Target;
                var z = Vector3.Dot(p, toEye);
                var x = Vector3.Dot(p, right);
                var y = Vector3.Dot(p, up);
                left = MathF.Max(left, z - x / tanX);
                rightmost = MathF.Max(rightmost, z + x / tanX);
                low = MathF.Max(low, z - y / tanY);
                high = MathF.Max(high, z + y / tanY);
            }
            var distance = MathF.Max((left + rightmost) * 0.5f, (low + high) * 0.5f);
            camera = camera with
            {
                Target = camera.Target + right * ((rightmost - left) * 0.5f * tanX) + up * ((high - low) * 0.5f * tanY),
                Distance = MathF.Max(distance, 0.01f),
            };
        }
        return camera;
    }
}

// A line through the world, a dot at each place: near dots are slow, wide ones fast.
public sealed record Path3D(Vector3[] Points, Rgba32 Ink);

// The pass a picture is drawn in, for what draws itself.
public readonly record struct DrawView(Matrix4x4 View, Matrix4x4 Projection, Vector3 Eye);

// A picture as a game takes it: its own camera, its own size, its level's sun and glow. Crop: the part
// of the picture that is drawn, every pixel of it where and as it is in the whole.
public sealed record GameView(Vector3 Eye, Vector3 Forward, float FieldOfView, int Width, int Height)
{
    public RectInt Crop = new(0, 0, Width, Height);
    public GameView Of(RectInt crop, float scale) => this with
    {
        Width = (int)(Width * scale), Height = (int)(Height * scale), Crop = new RectInt((int)(crop.X * scale), (int)(crop.Y * scale), (int)(crop.Width * scale), (int)(crop.Height * scale)),
    };
}

public sealed class Shot
{
    public required IReadOnlyList<Surface> Surfaces;
    public Viewpoint From;
    public float Front = Model.Front;                   // where its front is, degrees from +Z: it stands to the light by it
    public GameView? Game;                              // seen so in place of From; Width and Height are its crop's
    public Func<VfxWorld3D>? Effect;                    // drawn with what it plays, as it is by then
    public int Painted;                                 // the first so many surfaces in the mark's colour, flat
    public bool Raw;                                    // the answer is Pixels, as the game's own picture: not taken finer and halved
    public byte[] Pixels = [];                          // RGBA8
    public int Width = 512, Height = 512;
    public bool[]? Marked;                              // faces drawn in the mark's colour
    public float Zoom = 1f;                             // closer without coming nearer: what is before a place stays there
    public string? Light;                               // another than the call's: `light=` of one shot
    public float? Sun;                                  // the side of its front the sun is on, degrees as a view's
    public bool Clay;                                   // no colours: the form and its shading alone
    public Vector3[] Points = [];                       // what else has to be between the near and the far plane
    public Path3D[] Paths = [];
    public Action<DrawView>? Also;                      // drawn after the surfaces, in the same pass
    public Image<Rgba32>? Image;                        // the answer
    internal Task<byte[]>? Glow;                        // of the whole picture, to be added to a part of it
}

public sealed class Photographer(Host host, Game game)
{
    private const int Samples = 4;
    private const int Finer = 2;
    private const int MaxSide = 2048;
    public static readonly Color Paper = Color.FromRgb(0x8C8F94);
    private static readonly Vector4 Mark = new(1f, 0f, 0.85f, 0.8f);

    // Each shot's picture, all in one frame (a few where they are many).
    // One that has its picture already, a film's, stays as it is.
    public void Take(IReadOnlyList<Shot> shots, string? level = null)
    {
        foreach (var shot in shots.Where(s => s.Image == null && Silhouette.Is(s)))
        {
            var (view, projection, _) = Through(shot);
            shot.Image = Silhouette.Draw(shot.Surfaces, view * projection, shot.Width, shot.Height);
        }
        shots = [.. shots.Where(s => s.Image == null)];
        if (shots.Count == 0) return;
        try { TakeAll(shots, level); }
        finally
        {
            LetGo([]);
        }
    }

    private void TakeAll(IReadOnlyList<Shot> shots, string? level)
    {
        // How even planes are is seen in a light of its own, whatever the game's is.
        var bare = shots.All(s => s.Surfaces.Any(f => f.Leaks != null || f.Shares != null));
        if (!bare && shots.All(s => s.Game == null) && host.Places.Of(level).Place is { } place)
        {
            var reads = new Task<byte[]>[shots.Count];
            Places.Enter(place);
            try
            {
                for (var i = 0; i < shots.Count; i++)
                {
                    host.Frame(() => reads[i] = Draw(shots[i], place));
                    LetGo(shots.Skip(i + 1));
                }
            }
            finally { Places.Clear(); }
            Finish(shots, reads);
            return;
        }
        var light = bare ? LeakSight.Light() : game.Light(level);
        light.Enabled = true;
        // A frame has room for 64 passes, a glow takes nine of a picture's ten.
        // Each plane in a colour of its own takes one of its places for a colour: a picture of them has a frame to itself.
        var many = shots.Any(s => s.Surfaces.Any(f => f.Planes != null)) ? 1 : shots.Any(s => s.Game != null) && light.Glow > 0f ? 6 : 8;
        for (var from = 0; from < shots.Count; from += many)
        {
            var some = shots.Skip(from).Take(many).ToArray();
            var reads = new Task<byte[]>[some.Length];
            host.Frame(() =>
            {
                for (var i = 0; i < some.Length; i++) reads[i] = Draw(some[i], light);
            });
            Finish(some, reads);
            LetGo(shots.Skip(from + many));
        }
    }

    // The meshes none of these need: a film has hundreds, each in a pose of its own.
    private void LetGo(IEnumerable<Shot> next)
    {
        var needed = next.SelectMany(s => s.Surfaces).Select(s => s.Vertices).ToHashSet();
        foreach (var (key, known) in _meshes.Where(m => !needed.Contains(m.Key.Vertices)).ToArray())
        {
            host.Retire(known.Mesh);
            _meshes.Remove(key);
        }
    }

    private static void Finish(IReadOnlyList<Shot> some, Task<byte[]>[] reads)
    {
        using var spent = Spent.On(Spent.Smooth);
        Parallel.For(0, some.Count, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
        {
            if (some[i].Raw) { some[i].Pixels = reads[i].Result; return; }
            some[i].Image = Halve(reads[i].Result, some[i].Width, some[i].Height);
            if (some[i].Glow is { } glow) Add(some[i], glow.Result);
            foreach (var path in some[i].Paths) Trace(some[i], path);
            Wires.Write(some[i]);
            LeakSight.Write(some[i]);
            Shares.Write(some[i]);
            Planes.Name(some[i]);
            Numbers.Write(some[i]);
        });
    }

    // Where a mesh's camera is, and what it sees through.
    private static (Matrix4x4 View, Matrix4x4 Projection, Vector3 Eye) Through(Shot shot)
    {
        if (shot.Width is < 8 or > MaxSide || shot.Height is < 8 or > MaxSide) throw new ArtException($"a picture is 8 to {MaxSide} pixels a side, not {shot.Width} x {shot.Height}");
        var camera = shot.From;
        camera.Axes(out _, out var up);
        var toEye = camera.ToEye;
        var eye = camera.Target + toEye * camera.Distance;
        float near = float.MaxValue, far = 0f;
        foreach (var surface in shot.Surfaces)
            foreach (ref readonly var v in surface.Vertices.AsSpan())
            {
                var depth = Vector3.Dot(eye - v.Position, toEye);
                (near, far) = (MathF.Min(near, depth), MathF.Max(far, depth));
            }
        foreach (var p in shot.Points)
        {
            var depth = Vector3.Dot(eye - p, toEye);
            (near, far) = (MathF.Min(near, depth), MathF.Max(far, depth));
        }
        far = MathF.Max(far * 1.01f, 0.02f);
        near = Math.Clamp(near * 0.99f, far * 1e-4f, far * 0.99f);
        return (Matrix4x4.CreateLookAt(eye, camera.Target, up),
            Graphics3D.Perspective(2f * MathF.Atan(MathF.Tan(Viewpoint.FieldOfView * 0.5f) / shot.Zoom), shot.Width / (float)shot.Height, near, far), eye);
    }

    // The surfaces where `stand` puts them, for a pass or, casting alone, for the sun's shadows.
    private void Submit(Shot shot, in Matrix4x4 stand)
    {
        foreach (var surface in shot.Surfaces)
        {
            var texture = surface.Leaks != null ? host.Leaks : shot.Clay ? host.Clay : host.Palette(surface.Texture);
            if (shot.Marked is { } marked && surface.Faces != null)
                Submit(surface, texture, stand, marked, face => (uint)face < (uint)marked.Length && marked[face] ? 1 : 0, part => part > 0 ? Mark : default);
            else if (surface.Planes is { } planes && surface.Faces != null)
                Submit(surface, texture, stand, planes, planes.PartOf, plane => plane >= 0 ? planes.All[plane].Tint : default);
            else Submit(surface, texture, stand);
        }
    }

    // One frame: a mesh at its spot in the level.
    private Task<byte[]> Draw(Shot shot, Place place)
    {
        Shadows3D.OwnSkin = game.Art.GetFloat("look", "own_skin", Shadows3D.DefaultOwnSkin);
        var (near, projection, from) = Through(shot);
        var stand = place.Stand(shot.Front, shot.Sun ?? Place.Usual);
        Matrix4x4.Invert(stand, out var back);
        var view = back * near;
        var eye = Vector3.Transform(from, stand);
        var box = Box.Empty;
        foreach (var surface in shot.Surfaces)
            foreach (ref readonly var v in surface.Vertices.AsSpan()) box = box.With(v.Position);
        var middle = Vector3.Transform(box.Middle, stand);
        BakedLight3D.SampleAt = middle;                 // all of a thing is lit as one
        Environment3D.Update(view, projection, eye, 0f);

        Shapes3D.CastShadows = Shapes3D.CastOnly = true;
        try
        {
            Shapes3D.Begin(view * projection);
            Places.Cast(place.Level);
            Submit(shot, stand);
            Shapes3D.End();
        }
        finally { Shapes3D.CastShadows = Shapes3D.CastOnly = false; }
        Shadows3D.Render();

        var target = host.Target(shot.Width * Finer, shot.Height * Finer, Samples, depth: true);
        Graphics.BeginPass(target, Paper);
        try
        {
            Graphics.SetTransform(Matrix3x2.Identity);
            var lighting = Shapes3D.EnvironmentLighting();
            var rim = game.Art.GetFloat("look", "rim", 1f);
            if (host.Places.Own is > 0f and var own)
            {
                lighting.LightDirection = new Vector4(Vector3.Normalize(Vector3.Normalize(middle - eye) - Vector3.UnitY), lighting.LightDirection.W);
                lighting.LightColor = new Vector4(own, own, own, rim);
            }
            Shapes3D.Lighting = lighting;
            Shapes3D.Gloss = game.Art.GetFloat("look", "gloss", 0f);
            Shapes3D.Rim = rim;
            Shapes3D.RimEven = game.Switch("look", "rim_even");
            Shapes3D.ShadeReach = game.Art.GetFloat("look", "shade_reach", 0f);
            Shapes3D.Begin(view * projection);
            Submit(shot, stand);
            Shapes3D.End();
            shot.Also?.Invoke(new DrawView(near, projection, from));
        }
        finally
        {
            Graphics.EndPass();
            Shapes3D.ShadeReach = 0f;
        }
        return Graphics.ReadRenderTextureAsync(target);
    }

    private Task<byte[]> Draw(Shot shot, LevelEnvironment light)
    {
        if (shot.Game is { } seen) return Draw(shot, seen, light);
        var (view, projection, eye) = Through(shot);
        shot.From.Axes(out var right, out _);
        var toEye = shot.From.ToEye;

        // The sun over the camera's left shoulder (35 degrees aside, 40 up), whatever the view.
        const float Aside = 35f * MathF.PI / 180f, High = 40f * MathF.PI / 180f;
        light.SunDirection = -Vector3.Normalize(toEye * MathF.Cos(High) * MathF.Cos(Aside) - right * MathF.Cos(High) * MathF.Sin(Aside) + Vector3.UnitY * MathF.Sin(High));
        if (shot.Sun is { } side)
        {
            var (sin, cos) = MathF.SinCos((side + shot.Front) * (MathF.PI / 180f));
            light.SunDirection = -new Vector3(sin * MathF.Cos(High), MathF.Sin(High), cos * MathF.Cos(High));
        }
        Environment3D.Build(light, view, projection, eye, 0f, out var constants);
        constants.Clusters.W = 0f;                      // no lamps, no shadow map: the thing alone
        constants.Ssao.X = 0f;
        constants.Shadow = Vector4.Zero;
        var bare = shot.Surfaces.Any(s => s.Leaks != null);

        var target = host.Target(shot.Width * Finer, shot.Height * Finer, Samples, depth: true);
        Graphics.BeginPass(target, Paper);
        try
        {
            Graphics.SetTransform(Matrix3x2.Identity);
            Graphics.OverrideUniform(Environment3D.UniformName, constants);
            Shapes3D.Lighting = Shapes3D.EnvironmentLighting();       // the level's light alone
            Shapes3D.Gloss = bare ? 0f : game.Art.GetFloat("look", "gloss", 0f);
            Shapes3D.Rim = bare ? 0f : game.Art.GetFloat("look", "rim", 1f);
            Shapes3D.RimEven = game.Switch("look", "rim_even");
            Shapes3D.Begin(view * projection);
            Submit(shot, Matrix4x4.Identity);
            Shapes3D.End();
            shot.Also?.Invoke(new DrawView(view, projection, eye));
        }
        finally { Graphics.EndPass(); }
        return Graphics.ReadRenderTextureAsync(target);
    }

    private Task<byte[]> Draw(Shot shot, GameView seen, LevelEnvironment light)
    {
        const float Near = 0.05f, Far = 400f;
        var finer = shot.Raw ? 1 : Finer;
        var view = Matrix4x4.CreateLookAt(seen.Eye, seen.Eye + seen.Forward, MathF.Abs(seen.Forward.Y) > 0.99f ? -Vector3.UnitZ : Vector3.UnitY);
        var whole = Graphics3D.Perspective(seen.FieldOfView * (MathF.PI / 180f), seen.Width / (float)seen.Height, Near, Far);
        var (w, h, crop) = ((float)seen.Width, (float)seen.Height, seen.Crop);
        var cut = Matrix4x4.Identity;
        (cut.M11, cut.M41) = (w / crop.Width, (w - 2f * crop.X) / crop.Width - 1f);
        (cut.M22, cut.M42) = (h / crop.Height, 1f - (h - 2f * crop.Y) / crop.Height);
        var projection = whole * cut;
        Environment3D.Build(light, view, projection, seen.Eye, 0f, out var constants);
        constants.Clusters.W = 0f;
        constants.Ssao.X = 0f;
        constants.Shadow = Vector4.Zero;
        Environment3D.Set(light);                       // the glow asks it

        var target = host.Target(shot.Width * finer, shot.Height * finer, Samples, depth: true);
        Graphics.BeginPass(target, new Color(light.SkyHorizon.X, light.SkyHorizon.Y, light.SkyHorizon.Z, 1f));
        var all = VfxView3D.From(view, whole);
        try
        {
            Graphics.SetTransform(Matrix3x2.Identity);
            Graphics.OverrideUniform(Environment3D.UniformName, constants);
            Shapes3D.Lighting = Shapes3D.EnvironmentLighting();
            Shapes3D.Gloss = game.Art.GetFloat("look", "gloss", 0f);
            Shapes3D.Rim = game.Art.GetFloat("look", "rim", 1f);
            Shapes3D.RimEven = game.Switch("look", "rim_even");
            Shapes3D.Begin(view * projection);
            Glow3D.Begin();
            for (var i = 0; i < shot.Surfaces.Count; i++)
            {
                if (i < shot.Painted) Shapes3D.Flash = Mark with { W = 1f };
                Submit(shot.Surfaces[i], host.Palette(shot.Surfaces[i].Texture), Matrix4x4.Identity);
                Shapes3D.Flash = default;
            }
            Shapes3D.End();
            if (shot.Effect?.Invoke() is { } world)
            {
                var near = all;
                near.ViewProjection = view * projection;
                world.Draw(near, host.Vfx);
                Glow3D.ForegroundEffects(world, host.Vfx, all);
            }
        }
        finally { Graphics.EndPass(); }
        if (Glow3D.Recording)
        {
            Glow3D.Render(all);
            var part = crop.Width != seen.Width || crop.Height != seen.Height;
            if (part)
            {
                // It is spread over the whole picture: a small one of it, for Add.
                var spread = host.Target(GlowWide, GlowHigh, 1, depth: false);
                Graphics.BeginPass(spread, Color.Black);
                Glow3D.Composite(1);
                Graphics.EndPass();
                shot.Glow = Graphics.ReadRenderTextureAsync(spread);
            }
            else
            {
                Graphics.ResumePass(target);
                Glow3D.Composite(1);
                Graphics.EndPass();
            }
        }
        Environment3D.Clear();
        return Graphics.ReadRenderTextureAsync(target);
    }

    private const int GlowWide = 480, GlowHigh = 270;

    private static void Add(Shot shot, byte[] glow)
    {
        var (seen, crop) = (shot.Game!, shot.Game!.Crop);
        shot.Image!.ProcessPixelRows(rows =>
        {
            for (var y = 0; y < shot.Height; y++)
            {
                var v = Math.Clamp((crop.Y + y + 0.5f) / seen.Height * GlowHigh - 0.5f, 0f, GlowHigh - 1.001f);
                var row = rows.GetRowSpan(y);
                for (var x = 0; x < shot.Width; x++)
                {
                    var u = Math.Clamp((crop.X + x + 0.5f) / seen.Width * GlowWide - 0.5f, 0f, GlowWide - 1.001f);
                    var (i, fu, fv) = (((int)v * GlowWide + (int)u) * 4, u - (int)u, v - (int)v);
                    int Lit(int c) => (int)((glow[i + c] * (1f - fu) + glow[i + 4 + c] * fu) * (1f - fv) + (glow[i + GlowWide * 4 + c] * (1f - fu) + glow[i + GlowWide * 4 + 4 + c] * fu) * fv + 0.5f);
                    row[x] = new Rgba32((byte)Math.Min(row[x].R + Lit(0), 255), (byte)Math.Min(row[x].G + Lit(1), 255), (byte)Math.Min(row[x].B + Lit(2), 255));
                }
            }
        });
    }

    private static void Trace(Shot shot, Path3D path)
    {
        Vector2? before = null;
        foreach (var p in path.Points)
        {
            if (shot.From.On(p, shot.Width, shot.Height) is not { } here) { before = null; continue; }
            if (before is { } from) Timeline.Stroke(shot.Image!, from.X, from.Y, here.X, here.Y, path.Ink, 1);
            Letters.Fill(shot.Image!, (int)here.X - 1, (int)here.Y - 1, 3, 3, path.Ink);
            before = here;
        }
    }

    // The same surface in many pictures is one mesh, also where parts of it have a colour of their own: its triangles
    // lie in it part by part. (A mesh for each part would be more than the engine has room for.)
    private readonly Dictionary<(MeshVertex3D[] Vertices, uint[] Indices, object? By), (Mesh Mesh, (int Part, int First, int Count)[] Parts)> _meshes = [];

    // by: what sorts its faces into parts, as long as it is the same the mesh is.
    private void Submit(Surface surface, Texture? texture, in Matrix4x4 stand, object? by = null, Func<int, int>? partOf = null, Func<int, Vector4>? colour = null)
    {
        if (surface.Indices.Length == 0) return;
        if (!_meshes.TryGetValue((surface.Vertices, surface.Indices, by), out var known))
        {
            var (indices, parts) = partOf == null ? (surface.Indices, [(0, 0, surface.Indices.Length)]) : Sorted(surface, partOf);
            known = _meshes[(surface.Vertices, surface.Indices, by)] = (Mesh.Create("art", surface.Vertices, indices, [], surface.Texture), parts);
        }
        texture ??= Graphics.WhiteTexture;
        if (colour == null || Shapes3D.CastOnly) { Shapes3D.Mesh(known.Mesh, texture, stand); return; }
        try
        {
            foreach (var (part, first, count) in known.Parts)
            {
                Shapes3D.Flash = colour(part);
                Shapes3D.Mesh(known.Mesh, texture, stand, default, first, count);
            }
        }
        finally { Shapes3D.Flash = default; }
    }

    private static (uint[] Indices, (int Part, int First, int Count)[] Parts) Sorted(Surface surface, Func<int, int> partOf)
    {
        var by = new SortedDictionary<int, List<uint>>();
        for (var t = 0; t < surface.Indices.Length / 3; t++)
        {
            var part = partOf(surface.Faces![t]);
            if (!by.TryGetValue(part, out var list)) by[part] = list = [];
            list.AddRange(surface.Indices.AsSpan(t * 3, 3));
        }
        var (indices, parts) = (new List<uint>(surface.Indices.Length), new List<(int, int, int)>());
        foreach (var (part, list) in by)
        {
            parts.Add((part, indices.Count, list.Count));
            indices.AddRange(list);
        }
        return ([.. indices], [.. parts]);
    }

    private static Image<Rgba32> Halve(byte[] pixels, int width, int height)
    {
        var image = new Image<Rgba32>(width, height);
        var stride = width * Finer * 4;
        image.ProcessPixelRows(rows =>
        {
            for (var y = 0; y < height; y++)
            {
                var row = rows.GetRowSpan(y);
                var from = y * Finer * stride;
                for (var x = 0; x < width; x++)
                {
                    var o = from + x * Finer * 4;
                    int r = 0, g = 0, b = 0;
                    for (var sy = 0; sy < Finer; sy++)
                        for (var sx = 0; sx < Finer; sx++)
                        {
                            var s = o + sy * stride + sx * 4;
                            (r, g, b) = (r + pixels[s], g + pixels[s + 1], b + pixels[s + 2]);
                        }
                    row[x] = new Rgba32((byte)((r + 2) / 4), (byte)((g + 2) / 4), (byte)((b + 2) / 4));
                }
            }
        });
        return image;
    }
}
