//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What the effect plays in, in the editor's view (the shared View3D, as the mesh editor's):
//
//    stand        Floor (+Y up from the ground, on the grid: no floor mesh), Wall (+Y out of a
//                 wall, for impacts) or Muzzle (+Y along a stand-in gun barrel, for muzzle
//                 flashes): where the effect plays and the props around it, drawn in the view's
//                 shading (Material Preview: the preview material lit by the view's world; Solid:
//                 the studio grey; Wireframe: their edges, StandTriangles).
//    scene world  World: the environment of the level named by editor.cfg's
//                 `[vfx3d] preview_level` (its imported asset), else LevelEnvironment.Defaults,
//                 offered to the view (View.World) for Material Preview's Scene World toggle: the
//                 sky behind, the props lit by its sun and ambient, fog and grade on props and
//                 particles alike (vfx3d with lighting3d.hlsli), as the game draws them.
//
//  Additive colours above 1 are the reason for the scene world: the scene is 8-bit, so what is
//  added over a sunlit surface clips toward white where over the dark background it still shows
//  its hue.
//

using System.Numerics;
using System.Runtime.InteropServices;
using NoZ.Platform;

namespace NoZ.Editor.Graphics3D;

public enum Vfx3DStand { Floor, Wall, Muzzle }

internal sealed class Vfx3DPreviewScene : IDisposable
{
    private static readonly Vector4 WallColor = new(0.62f, 0.60f, 0.56f, 1f);
    private static readonly Vector4 GunColor = new(0.16f, 0.16f, 0.17f, 1f);
    private static readonly Vector4 StockColor = new(0.36f, 0.25f, 0.17f, 1f);

    private RenderMesh _mesh;
    private readonly List<MeshVertex3D> _vertices = [];
    private readonly List<uint> _indices = [];
    private (int First, int Count) _wall, _gun;
    private float _builtRadius = -1f;
    private readonly View3DWorld _world = new();
    private bool _worldLoaded;

    // Where the effect plays for a stand, and which way its +Y points.
    public static Vector3 Origin(Vfx3DStand stand, float radius) => stand switch
    {
        Vfx3DStand.Wall => new Vector3(0f, WallHeight(radius), 0f),
        Vfx3DStand.Muzzle => new Vector3(0f, MuzzleHeight, 0f),
        _ => Vector3.Zero,
    };

    public static Quaternion Rotation(Vfx3DStand stand) => stand switch
    {
        Vfx3DStand.Wall => Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2f),      // +Y out of the wall (+Z)
        Vfx3DStand.Muzzle => Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -MathF.PI / 2f),   // +Y along the barrel (+X)
        _ => Quaternion.Identity,
    };

    // ---- collision (type world): the grid's plane (y 0) and, On a Wall, the wall ----

    private static Vfx3DStand s_collideStand;
    private static float s_collideRadius = 2f;

    // What the preview's world is for the next steps (one preview plays at a time).
    public static void SetCollisionWorld(Vfx3DStand stand, float radius)
    {
        s_collideStand = stand;
        s_collideRadius = radius;
    }

    public static unsafe delegate*<in Vector3, in Vector3, float, out VfxCollisionHit3D, bool> Raycast => &CollisionRaycast;

    private static bool CollisionRaycast(in Vector3 start, in Vector3 end, float radius, out VfxCollisionHit3D hit)
    {
        hit = new VfxCollisionHit3D { Fraction = 1f };
        var all = new Vector3(float.PositiveInfinity);
        Face(start, end, radius, Vector3.UnitY, 0f, -all, all, ref hit);                                  // the floor: the grid's plane
        if (s_collideStand == Vfx3DStand.Wall)
        {
            var w = WallHalfWidth(s_collideRadius);
            var h = WallTop(s_collideRadius);
            Face(start, end, radius, Vector3.UnitZ, 0f, new Vector3(-w, 0f, float.NegativeInfinity), new Vector3(w, h, float.PositiveInfinity), ref hit);
            Face(start, end, radius, Vector3.UnitY, h, new Vector3(-w, float.NegativeInfinity, -0.4f), new Vector3(w, float.PositiveInfinity, 0f), ref hit);
        }
        return hit.Fraction < 1f;
    }

    // A sphere's center from start to end crossing the face n.x = offset (from its front) where
    // the crossing lies within min..max (widened by the radius): the nearest such crossing.
    private static void Face(Vector3 start, Vector3 end, float radius, Vector3 n, float offset, Vector3 min, Vector3 max, ref VfxCollisionHit3D hit)
    {
        var plane = offset + radius;
        var d0 = Vector3.Dot(n, start) - plane;
        var d1 = Vector3.Dot(n, end) - plane;
        if (d0 < 0f || d1 >= 0f) return;
        var t = d0 / (d0 - d1);
        if (t >= hit.Fraction) return;
        var p = Vector3.Lerp(start, end, t);
        if (Vector3.Clamp(p, min - new Vector3(radius), max + new Vector3(radius)) != p) return;
        hit = new VfxCollisionHit3D { Fraction = t, Normal = n };
    }

    private const float MuzzleHeight = 1.3f;
    private static float WallHeight(float radius) => Math.Clamp(radius * 0.5f, 0.5f, 1.4f);
    private static float WallHalfWidth(float radius) => MathF.Max(radius * 4f, 3f);
    private static float WallTop(float radius) => MathF.Max(WallHeight(radius) + radius * 2.5f, 3f);

    // ---- the scene world ----

    // The level's environment (read once from its imported asset), else the engine's defaults.
    public View3DWorld World
    {
        get
        {
            if (_worldLoaded) return _world;
            _worldLoaded = true;
            var environment = LevelEnvironment.Defaults;
            var name = "defaults";
            var level = EditorApplication.Config?.GetString("vfx3d", "preview_level", "") ?? "";
            if (level.Length > 0 && File.Exists(System.IO.Path.Combine(Project.OutputPath, "level", level)))
            {
                try
                {
                    if (Asset.Load(Level3D.Type, level, useRegistry: false, libraryPath: Project.OutputPath) is Level3D asset)
                    {
                        if (asset.Environment.Enabled) { environment = asset.Environment; name = level; }
                        asset.Dispose();
                    }
                }
                catch (Exception e)
                {
                    Log.Warning($"vfx3d preview_level '{level}': {e.Message}");
                }
            }
            _world.Environment = environment;
            _world.Name = name;
            _world.Revision++;
            return _world;
        }
    }

    // A level was imported again: its environment is read again when next used.
    public void EnvironmentChanged() => _worldLoaded = false;

    // ---- drawing ----

    // The stand's props in the view's shading (Wireframe: their faint tint, the editor draws their
    // edges from StandTriangles; On the Floor there are no props: the grid is the floor).
    public void Draw(View3D view, Vfx3DStand stand, float radius)
    {
        if (stand == Vfx3DStand.Floor) return;
        Build(radius);
        var (first, count) = stand == Vfx3DStand.Wall ? _wall : _gun;
        switch (view.Shading)
        {
            case View3DShading.Solid:
                view.DrawSolid(_mesh, count, first);
                break;
            case View3DShading.Material:
                view.DrawMaterial(_mesh, count, first);
                break;
            default:
                // Wireframe: their faint see-through tint (no depth: the particles behind show;
                // the Vfx3DEditor draws their edges).
                view.DrawWireSurface(_mesh, count, first, depth: false);
                break;
        }
    }

    // The stand's props as positions and triangles (none On the Floor), for their Wireframe
    // edges; the same arrays until the stand or the radius change.
    private Vector3[]? _standPositions;
    private uint[]? _standIndices;
    private (Vfx3DStand Stand, float Radius) _standBuilt = (Vfx3DStand.Floor, -1f);

    public (Vector3[]? Positions, uint[]? Indices) StandTriangles(Vfx3DStand stand, float radius)
    {
        if (stand == Vfx3DStand.Floor) return (null, null);
        Build(radius);
        if (_standBuilt.Stand == stand && MathF.Abs(_standBuilt.Radius - radius) < 1e-4f) return (_standPositions, _standIndices);
        var (first, count) = stand == Vfx3DStand.Wall ? _wall : _gun;
        var map = new Dictionary<uint, uint>();
        var positions = new List<Vector3>();
        var indices = new uint[count];
        for (var i = 0; i < count; i++)
        {
            var source = _indices[first + i];
            if (!map.TryGetValue(source, out var index))
            {
                index = (uint)positions.Count;
                map[source] = index;
                positions.Add(_vertices[(int)source].Position);
            }
            indices[i] = index;
        }
        _standPositions = [.. positions];
        _standIndices = indices;
        _standBuilt = (stand, radius);
        return (_standPositions, _standIndices);
    }

    // ---- the props, made for the effect's preview radius ----

    private void Build(float radius)
    {
        if (_mesh.Handle != nuint.Zero && MathF.Abs(_builtRadius - radius) < 1e-4f) return;
        _builtRadius = radius;
        _vertices.Clear();
        _indices.Clear();

        // The wall: its face on z = 0 looking +Z, wide and tall around the effect.
        var first = _indices.Count;
        var w = WallHalfWidth(radius);
        Box(new Vector3(-w, 0f, -0.4f), new Vector3(w, WallTop(radius), 0f), WallColor);
        _wall = (first, _indices.Count - first);

        // The gun: a barrel along +X ending at the muzzle (the origin of the effect, at x = 0),
        // a receiver and a stock behind it: a rifle's length, whatever the radius.
        first = _indices.Count;
        var y = MuzzleHeight;
        Box(new Vector3(-0.42f, y - 0.018f, -0.018f), new Vector3(0f, y + 0.018f, 0.018f), GunColor);
        Box(new Vector3(-0.47f, y - 0.03f, -0.03f), new Vector3(-0.38f, y + 0.03f, 0.03f), GunColor);
        Box(new Vector3(-0.85f, y - 0.06f, -0.035f), new Vector3(-0.42f, y + 0.05f, 0.035f), GunColor);
        Box(new Vector3(-0.72f, y - 0.2f, -0.03f), new Vector3(-0.64f, y - 0.06f, 0.03f), GunColor);
        Box(new Vector3(-1.2f, y - 0.09f, -0.03f), new Vector3(-0.85f, y + 0.03f, 0.03f), StockColor);
        _gun = (first, _indices.Count - first);

        if (_mesh.Handle != nuint.Zero) MeshPreviewRenderer.Retire(new RetiredMesh(_mesh));
        _mesh = Graphics.CreateMesh<MeshVertex3D>(_vertices.Count, _indices.Count, BufferUsage.Static, "Vfx3D preview", MeshIndexFormat.UInt32);
        Graphics.UpdateMesh<MeshVertex3D>(_mesh, CollectionsMarshal.AsSpan(_vertices), CollectionsMarshal.AsSpan(_indices));
    }

    // A render mesh freed after the frames that may still draw it.
    private sealed class RetiredMesh(RenderMesh mesh) : IDisposable
    {
        public void Dispose() => Graphics.DestroyMesh(mesh);
    }

    // A rectangle about center, spanning ±u and ±v, facing normal.
    private void Quad(Vector3 center, Vector3 u, Vector3 v, Vector3 normal, Vector4 color)
    {
        var start = (uint)_vertices.Count;
        var tangent = new Vector4(Vector3.Normalize(u), 1f);
        _vertices.Add(new MeshVertex3D(center - u - v, normal, tangent, new Vector2(0, 0), color));
        _vertices.Add(new MeshVertex3D(center + u - v, normal, tangent, new Vector2(1, 0), color));
        _vertices.Add(new MeshVertex3D(center + u + v, normal, tangent, new Vector2(1, 1), color));
        _vertices.Add(new MeshVertex3D(center - u + v, normal, tangent, new Vector2(0, 1), color));
        // Wound to face the normal (counter-clockwise seen from it).
        var front = Vector3.Dot(Vector3.Cross(u, v), normal) > 0f;
        if (front) _indices.AddRange([start, start + 1, start + 2, start, start + 2, start + 3]);
        else _indices.AddRange([start, start + 2, start + 1, start, start + 3, start + 2]);
    }

    private void Box(Vector3 min, Vector3 max, Vector4 color)
    {
        var c = (min + max) * 0.5f;
        var h = (max - min) * 0.5f;
        Quad(c + new Vector3(h.X, 0, 0), new Vector3(0, 0, h.Z), new Vector3(0, h.Y, 0), Vector3.UnitX, color);
        Quad(c - new Vector3(h.X, 0, 0), new Vector3(0, 0, h.Z), new Vector3(0, h.Y, 0), -Vector3.UnitX, color);
        Quad(c + new Vector3(0, h.Y, 0), new Vector3(h.X, 0, 0), new Vector3(0, 0, h.Z), Vector3.UnitY, color);
        Quad(c - new Vector3(0, h.Y, 0), new Vector3(h.X, 0, 0), new Vector3(0, 0, h.Z), -Vector3.UnitY, color);
        Quad(c + new Vector3(0, 0, h.Z), new Vector3(h.X, 0, 0), new Vector3(0, h.Y, 0), Vector3.UnitZ, color);
        Quad(c - new Vector3(0, 0, h.Z), new Vector3(h.X, 0, 0), new Vector3(0, h.Y, 0), -Vector3.UnitZ, color);
    }

    public void Dispose()
    {
        if (_mesh.Handle != nuint.Zero) Graphics.DestroyMesh(_mesh);
        _mesh = default;
        _builtRadius = -1f;
    }
}
