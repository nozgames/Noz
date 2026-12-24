//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What a character's feet stand on (presentation only, the client's own): a short vertical ray
//  under a foot, against one of two sources:
//
//    - Collision: the level's solid collision (CollisionWorld, the contents Build is given), what
//      movement walks on. In a level whose stairs collide as a ramp (`collision_*` wedges)
//      that is the ramp: a plane through the steps' inner corners, up to a riser
//      below the drawn treads.
//    - Visible: the level's drawn surfaces that face up (normal.y >= MinUpNormal): every render
//      triangle of Level3D, `nocollide_` parts included (the drawn steps), built once per level
//      load into a compact BVH (CollisionMesh.BuildCompact) the client alone owns. Movement never
//      reads it.
//
//  Mode picks one; Both takes the higher hit (a foot rests on whatever is up). A miss (nothing in
//  the window, or a start inside solid) leaves the foot to its clip.
//
//  Built at level load (allocates); a probe allocates nothing.
//

using System.Numerics;

namespace NoZ;

public enum FootGroundMode : byte
{
    Collision,
    Visible,
    Both,
}

public static unsafe class FootGround
{
    public const float MinUpNormal = 0.5f;      // drawn faces steeper than 60 degrees are walls, not ground

    public static FootGroundMode Mode = FootGroundMode.Visible;

    private static CollisionMesh _visible;
    private static Level3D? _builtFor;
    private static int _builtLoad = -1;
    private static uint _solid;

    // Diagnostics.
    public static int VisibleTriangles => _visible.TriangleCount;
    public static long VisibleBytes => _visible.MemoryBytes;
    public static double BuildMs { get; private set; }
    public static long Probes { get; private set; }
    public static long Hits { get; private set; }

    public static void ResetCounts() => Probes = Hits = 0;

    // A level was loaded (again after a live reload): its drawn ground. solid: the collision
    // contents a foot stands on, the game's own bits.
    public static void Build(Level3D? data, uint solid)
    {
        _solid = solid;
        var loads = data?.LoadCount ?? -1;
        if (data == _builtFor && loads == _builtLoad && data != null)
            return;
        Clear();
        _builtFor = data;
        _builtLoad = loads;
        if (data == null || data.Indices.Length < 3) return;
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        var vertices = data.Vertices;
        var source = data.Indices;
        var positions = new Vector3[vertices.Length];
        for (var i = 0; i < vertices.Length; i++)
            positions[i] = vertices[i].Position;
        var kept = new uint[source.Length];
        var n = 0;
        for (var t = 0; t + 2 < source.Length; t += 3)
        {
            var a = positions[source[t]];
            var b = positions[source[t + 1]];
            var c = positions[source[t + 2]];
            var normal = Vector3.Cross(b - a, c - a);
            var length = normal.Length();
            if (length < 1e-8f || normal.Y < MinUpNormal * length) continue;
            kept[n++] = source[t];
            kept[n++] = source[t + 1];
            kept[n++] = source[t + 2];
        }
        if (n > 0)
            _visible = CollisionMesh.BuildCompact(positions, kept.AsSpan(0, n), Matrix4x4.Identity);
        BuildMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        Log.Info($"FootGround: {_visible.TriangleCount} drawn ground triangles of {source.Length / 3} ({_visible.MemoryBytes / 1024} KB, {BuildMs:0.0} ms)");
    }

    public static void Clear()
    {
        if (!_visible.IsEmpty || _visible.Nodes != null)
            _visible.Free();
        _visible = default;
        _builtFor = null;
        _builtLoad = -1;
    }

    // The ground under x,z between top and bottom (world y): its height and normal. False when
    // nothing is there.
    public static bool Probe(float x, float z, float top, float bottom, out float height, out Vector3 normal)
    {
        Probes++;
        height = bottom;
        normal = Vector3.UnitY;
        var found = false;
        if (Mode != FootGroundMode.Visible && CollisionWorld.IsInitialized)
        {
            var from = new Vector3(x, top, z);
            CollisionWorld.Trace(out var tr, from, new Vector3(x, bottom, z), Vector3.Zero, Vector3.Zero, _solid);
            if (tr.Hit && !tr.StartSolid)
            {
                height = tr.EndPos.Y;
                normal = tr.Normal;
                found = true;
            }
        }
        if (Mode != FootGroundMode.Collision && _visible.NodeCount > 0 &&
            MeshTrace.Raycast(_visible, new Vector3(x, top, z), new Vector3(0f, bottom - top, 0f), 1f, out var t, out var triangle))
        {
            var y = top + (bottom - top) * t;
            if (!found || y > height)
            {
                height = y;
                normal = _visible.Triangles[triangle].Normal;
                if (normal.Y < 0f) normal = -normal;
                found = true;
            }
        }
        if (found) Hits++;
        return found;
    }
}
