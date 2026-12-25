//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A static 3D level built from a .level (the editor's LevelDocument): render geometry,
//  collision geometry and named markers, all in world space (meters, Y up).
//
//  Loading parses the file into plain arrays and touches no GPU, so a server (or a test) can
//  load a level for its collision and markers with no graphics device. A client that draws
//  the level calls CreateRenderMesh once after loading.
//
//  Binary format (LEVL, version 12; versions 1 to 11 still load), after the asset header:
//      bounds min, bounds max                                Vector3 x2
//      render vertex count, then per vertex                  int
//          position, normal, uv0, color                      Vector3, Vector3, Vector2, Vector4
//          emission strength (version 2)                     float
//      render index count, then the indices                  int, uint32 each
//      collision part count, then per part                   int
//          kind (LevelCollisionKind)                         byte
//          vertex count, positions                           int, Vector3 each
//          index count, indices (into this part's positions) int, uint32 each
//          version 6: piece count, first triangle of each    int, int each (the first 0)
//              (the objects merged into the part: they weld and fill as solids one by one)
//      marker count, then per marker                         int
//          name, empty type                                  string x2
//          position, rotation, half extents                  Vector3, Quaternion, Vector3
//          properties ("key=value" lines)                    string
//      version 2:
//      environment present                                   byte (0/1)
//          LevelEnvironment fields in declaration order      see LevelEnvironment.Write
//          (the shadow fields since version 3, the look fields since version 5, the atmosphere
//          fields in version 11, the grid's strong lines in version 12)
//      light count, then per light                           int
//          LevelLight fields in declaration order            see LevelLight.Write
//      version 4:
//      shadow chunk count, then per chunk                    int
//          first index, index count                          int x2
//          bounds min, bounds max                            Vector3 x2
//          the chunks tile the render indices that cast sun shadows from index 0, grouped
//          by area so a shadow cascade draws only the ones it reaches; the indices after the
//          last chunk (`noshadow` objects such as grass) only receive shadows
//      version 6:
//      flags (LevelFlags)                                    int
//      entity count, then per entity                         int
//          kind, asset (the mesh asset's name)               string x2
//          position, rotation, scale                         Vector3, Quaternion, Vector3
//          properties ("key=value" lines: the asset's        string
//              defaults, then the placed instance's)
//          box count, then per box                           int
//              bone ("" for the model), min, max (model)     string, Vector3 x2
//      navigation mesh present                               byte (0/1)
//          NavMesh.Write                                     see NavMesh.cs
//      version 7 (written only when the level has a shot mesh; otherwise the file is version 6):
//      shot vertex count, positions                          int, Vector3 each
//      shot index count, indices                             int, uint32 each
//          the drawn surfaces that stop shots (collection rules: every rendered triangle but
//          `noshot` ones, or a piece's `shot` collection in place of its render), welded, without
//          degenerate and tiny triangles (LevelShotMesh in the editor)
//      version 8 (written only when the level has effects; the shot mesh above may then be empty):
//      effect count, then per effect                         int
//          name, asset (the Vfx3D's name)                    string x2
//          transform (world, row vectors)                    16 floats
//          the effects of the meshes it places (a mesh's `effects`, MeshEffect.cs), each at its
//          placement: what the client plays while the level is loaded
//      version 9 (written only when the level has live shadow casters; the effects above may
//      then be empty):
//      first live shadow chunk                               int
//          the chunks from this one to the last cast live: their vertices move in the vertex
//          shader (wind cloth), their bounds hold the whole motion. Without it every chunk is
//          static
//      version 10 (written only when the level has baked light; what is above may then be empty,
//      first live shadow chunk = the chunk count):
//      per vertex its place in the light textures (0..1)     2 floats
//      the baked light                                       LevelBakedLight.Write
//      version 11 (written only when the environment has atmosphere, LevelEnvironment.HasAtmosphere,
//      or a lighting file's light was left out (the import knows the file by its id at the end);
//      what is above may then be empty): its fields in the environment, and before version 10's
//      part whether there is one:
//      baked light present                                   byte (0/1), 0: the id of the lighting file
//                                                            left out (8 bytes, 0: none) after it
//      version 12 (written only for a grid with strong lines, LevelEnvironment.HasGridMajor): version
//      11 with one more field at the environment's end.
//      version 13 (written only for a night's sky, LevelEnvironment.HasNightSky): version 12 with
//      five more fields there.
//
//  Collection rules (LevelFlags.CollisionCollection, every level the editor builds now):
//  collision is one part per kind (each a merge of the collision objects, pieces kept) and is
//  for movement (players, monsters, the navigation mesh); what is drawn stops shots, through the
//  shot mesh (the game traces shots, projectiles and sight against it instead); and
//  the navigation mesh was baked at import with every entity's footprint as an area
//  (LevelNavBake); entities are placed instances of entity assets (mesh assets whose .meta has
//  an [entity] section), not baked into render or collision.
//
//  Environment and lights are client-side presentation (sky, fog, sun, ambient, point and
//  spot lights, LevelLighting.cs); a server reads past them.
//
//  Render geometry is one vertex-colored triangle list (material colors baked in), drawn in
//  one call for what lies in the view side by side (DrawRuns). Collision is one closed-or-open triangle mesh per object, so each closed object
//  keeps an inside (CollisionWorld.TestBox / PointContents).
//

using System.Numerics;
using NoZ.Platform;

namespace NoZ;

// What a collision object blocks. The game maps kinds to its own contents bits.
public enum LevelCollisionKind : byte
{
    Solid = 0,          // blocks everything, shots included (visible or `collision*`)
    Clip = 1,           // `clip*`: blocks players and monsters, not shots
    PlayerClip = 2,     // `playerclip*`: blocks players only
    MonsterClip = 3,    // `monsterclip*`: blocks monsters only
    SlideClip = 4,      // `slideclip*`: a playerclip nobody stands on: a player on it slides off
}

// A run of the render indices that casts sun shadows, with its triangles' world bounds. Live:
// it moves (in the vertex shader), so it is cast again every frame and its bounds hold the whole
// motion; the others never do, and can be drawn once into a map that is kept (Shadows3D.Static).
public struct LevelShadowChunk
{
    public int FirstIndex;
    public int IndexCount;
    public Vector3 BoundsMin;
    public Vector3 BoundsMax;
    public bool Live;
}

// A run of a level's render indices as it is drawn, with its triangles' world bounds (cloth's
// swing with them): Shapes3D.Level leaves out what lies outside the view.
public struct LevelDrawRun
{
    public int FirstIndex;
    public int IndexCount;
    public Vector3 BoundsMin;
    public Vector3 BoundsMax;
}

public struct LevelCollisionPart
{
    public LevelCollisionKind Kind;
    public Vector3[] Positions;
    public uint[] Indices;
    // The objects merged into it: piece p is the triangles from PieceFirstTriangle[p] to the next
    // piece's (null or one entry: the whole part is one object).
    public int[]? PieceFirstTriangle;

    public readonly int TriangleCount => Indices.Length / 3;
    public readonly int PieceCount => PieceFirstTriangle is { Length: > 0 } p ? p.Length : 1;

    public readonly void GetPiece(int piece, out int firstTriangle, out int triangleCount)
    {
        if (PieceFirstTriangle is not { Length: > 0 } starts)
        {
            firstTriangle = 0;
            triangleCount = TriangleCount;
            return;
        }
        firstTriangle = starts[piece];
        triangleCount = (piece + 1 < starts.Length ? starts[piece + 1] : TriangleCount) - firstTriangle;
    }
}

[Flags]
public enum LevelFlags : int
{
    None = 0,
    CollisionCollection = 1,    // collision from the `collision` collection, merged per kind; navigation baked at import
}

// A collision box of an entity, in its model's space (meters, Y up; the entity's scale and
// rotation apply). Bone names a joint of a skinned model the box follows ("": the model).
public struct LevelEntityBox
{
    public string Bone;
    public Vector3 Min;
    public Vector3 Max;
}

// A placed entity asset (a mesh asset whose .meta has an [entity] section): what the game
// spawns, where. Kind is the game's word for it (the editor doesn't know game kinds).
// An effect a placed mesh brings (its `effects`), at the placement: played by the client.
public struct LevelEffect
{
    public string Name;             // `<effect>@<instance>`
    public string Asset;            // the Vfx3D asset
    public Matrix4x4 Transform;     // world (its scale spreads the effect's shapes)
}

public struct LevelEntity
{
    public string Kind;
    public string Asset;
    public Vector3 Position;
    public Quaternion Rotation;
    public Vector3 Scale;
    public string Properties;       // "key=value" lines: the asset's defaults, then the instance's
    public LevelEntityBox[] Boxes;

    public readonly float Yaw => LevelMarker.YawFromRotation(Rotation);
    public readonly float UniformScale => (Scale.X + Scale.Y + Scale.Z) / 3f;

    public readonly string? GetProperty(string key) => LevelMarker.GetProperty(Properties, key);

    // World bounds of the boxes under the entity's whole transform (an empty box at Position
    // when it has none).
    public readonly void GetWorldBounds(out Vector3 min, out Vector3 max)
    {
        if (Boxes == null || Boxes.Length == 0)
        {
            min = max = Position;
            return;
        }
        var m = Matrix4x4.CreateScale(Scale) * Matrix4x4.CreateFromQuaternion(Rotation) * Matrix4x4.CreateTranslation(Position);
        min = new Vector3(float.MaxValue);
        max = new Vector3(float.MinValue);
        foreach (var box in Boxes)
            for (var c = 0; c < 8; c++)
            {
                var corner = new Vector3((c & 1) == 0 ? box.Min.X : box.Max.X, (c & 2) == 0 ? box.Min.Y : box.Max.Y, (c & 4) == 0 ? box.Min.Z : box.Max.Z);
                var p = Vector3.Transform(corner, m);
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
    }
}

// A .level marker. Position is its origin; HalfExtents is its size times its scale (the half
// size of its box in its own axes); Yaw is where its local forward (-Z) points, in degrees,
// 0 facing -Z, positive turning left (counter-clockwise seen from above).
public struct LevelMarker
{
    public string Name;
    public string EmptyType;
    public Vector3 Position;
    public Quaternion Rotation;
    public Vector3 HalfExtents;
    public float Yaw;
    public string Properties;

    // World-space bounds of the marker's box (its rotated extents).
    public readonly void GetBounds(out Vector3 min, out Vector3 max)
    {
        var m = Matrix4x4.CreateFromQuaternion(Rotation);
        var e = new Vector3(
            MathF.Abs(m.M11) * HalfExtents.X + MathF.Abs(m.M21) * HalfExtents.Y + MathF.Abs(m.M31) * HalfExtents.Z,
            MathF.Abs(m.M12) * HalfExtents.X + MathF.Abs(m.M22) * HalfExtents.Y + MathF.Abs(m.M32) * HalfExtents.Z,
            MathF.Abs(m.M13) * HalfExtents.X + MathF.Abs(m.M23) * HalfExtents.Y + MathF.Abs(m.M33) * HalfExtents.Z);
        min = Position - e;
        max = Position + e;
    }

    // Yaw of a rotation: where its -Z axis points, projected on the ground.
    public static float YawFromRotation(in Quaternion rotation)
    {
        var forward = Vector3.Transform(-Vector3.UnitZ, rotation);
        if (forward.X * forward.X + forward.Z * forward.Z < 1e-10f)
            return 0f;
        var yaw = MathF.Atan2(-forward.X, -forward.Z) * (180f / MathF.PI);
        return MathF.Abs(yaw) < 1e-4f ? 0f : yaw;
    }

    // Value of key in Properties ("key=value" lines), or null.
    public readonly string? GetProperty(string key) => GetProperty(Properties, key);

    public static string? GetProperty(string? properties, string key)
    {
        if (string.IsNullOrEmpty(properties)) return null;
        foreach (var line in properties.Split('\n'))
        {
            var eq = line.IndexOf('=');
            if (eq > 0 && line.AsSpan(0, eq).SequenceEqual(key))
                return line[(eq + 1)..];
        }
        return null;
    }
}

public sealed class Level3D : Asset
{
    public static readonly AssetType Type = AssetType.FromString("LEVL");
    public const ushort Version = 13;
    public const ushort NightSkyVersion = 13;   // a night's sky (LevelEnvironment.SkyDeep, SkyLow); version 12's parts too
    public const ushort GridVersion = 12;       // a grid with strong lines (LevelEnvironment.GridMajor); version 11's parts too
    public const ushort AtmosphereVersion = 11; // ... or a lighting file that was left out; with baked light or not
    public const ushort BakedVersion = 10;      // a level with baked light; others are written as an older one
    public const int MaxEffects = 4096;
    private const int MaxElementCount = 50_000_000;
    private const uint AssetSignature = 0x4E4F5A41;     // "NOZA" (the engine's Constants.AssetSignature)

    private RenderMesh _renderMesh;

    public MeshVertex3D[] Vertices { get; private set; } = [];
    public uint[] Indices { get; private set; } = [];
    public LevelCollisionPart[] Collision { get; private set; } = [];
    public LevelMarker[] Markers { get; private set; } = [];
    // The level's sky, fog, sun and ambient (Enabled false: the engine's default look).
    public LevelEnvironment Environment { get; private set; }
    public LevelLight[] Lights { get; private set; } = [];
    // Render indices [0, ShadowIndexCount) cast sun shadows, in ShadowChunks (by area); the
    // rest (`noshadow`) don't. The static chunks come first, [0, StaticShadowIndexCount), then the
    // live ones.
    public LevelShadowChunk[] ShadowChunks { get; private set; } = [];
    // The chunks cut at load into consecutive runs of at most ShadowRunTriangles, each with its
    // own bounds (within a chunk the triangles keep the objects' order, so a run is a few
    // neighbouring objects): what the shadow cascades cull, much finer than the chunks' 16 m
    // cells. Same indices, same order: runs that both pass merge back into one draw.
    public LevelShadowChunk[] ShadowRuns { get; private set; } = [];
    public const int ShadowRunTriangles = 1024;
    // All the render indices in order, cut the same way: what is drawn of it is chosen by these.
    public LevelDrawRun[] DrawRuns { get; private set; } = [];
    public int ShadowIndexCount { get; private set; }
    public int StaticShadowIndexCount { get; private set; }
    public Vector3 BoundsMin { get; private set; }
    public Vector3 BoundsMax { get; private set; }
    public LevelFlags Flags { get; private set; }
    public bool UsesCollisionCollection => (Flags & LevelFlags.CollisionCollection) != 0;
    public LevelEntity[] Entities { get; private set; } = [];
    // The navigation mesh baked at import (NavMesh.Write bytes; NavMesh.Read makes one), or null.
    public byte[]? NavMeshData { get; private set; }
    // The shot mesh (version 7): world positions and triangle indices of the drawn surfaces that
    // stop shots; empty when the level has none (its collision stops shots, the old way).
    public Vector3[] ShotPositions { get; private set; } = [];
    public uint[] ShotIndices { get; private set; } = [];
    // The placed meshes' effects (version 8), world space: presentation, the client plays them.
    public LevelEffect[] Effects { get; private set; } = [];
    // Its light from the sky, off its surfaces and from its lamps, worked out beforehand (version
    // 10; docs/BakedLight.md), or null: the environment's ambient. The vertices' TexCoord1
    // is their place in its textures, which live as long as the render mesh.
    public LevelBakedLight? Baked { get; private set; }
    public bool HasShotMesh => ShotIndices.Length > 0;
    public int ShotTriangleCount => ShotIndices.Length / 3;
    public RenderMesh RenderMesh => _renderMesh;
    // Bumped by every successful load: a hot reload (the asset watcher's Reload) replaces the
    // arrays in place, and whoever built something from them (collision, navigation) can tell.
    public int LoadCount { get; private set; }
    public bool HasRenderMesh => _renderMesh.Handle != nuint.Zero;
    public int RenderTriangleCount => Indices.Length / 3;

    public int CollisionTriangleCount
    {
        get
        {
            var n = 0;
            foreach (var part in Collision) n += part.TriangleCount;
            return n;
        }
    }

    public Level3D() : base(Type)
    {
    }

    private Level3D(string name) : base(Type, name)
    {
    }

    public static void RegisterDef()
    {
        var existing = Asset.GetDef(Type);
        if (existing != null)
        {
            if (existing.RuntimeType != typeof(Level3D))
                throw new InvalidOperationException($"Asset type {Type} is already registered by {existing.RuntimeType.FullName}.");
            return;
        }
        RegisterDef(new AssetDef(Type, "Level", typeof(Level3D), LoadAsset, Version, oldestCurrentVersion: 6));     // 6: no shot mesh
    }

    // Reads a whole level file (asset header included) without the asset registry, e.g. from a
    // test or a tool: the caller's alone, freed once it lets go of it. Throws on a malformed file.
    public static Level3D Read(Stream stream, string name)
    {
        RegisterDef();
        using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        if (reader.ReadUInt32() != AssetSignature || new AssetType(reader.ReadUInt32()) != Type)
            throw new InvalidDataException($"{name} is not a level asset.");
        reader.ReadUInt16();    // version
        reader.ReadUInt16();    // flags
        var level = new Level3D(name);
        level.Load(reader);
        return level;
    }

    private static Asset LoadAsset(Stream stream, string name)
    {
        var level = new Level3D(name);
        using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        level.Load(reader);
        return level;
    }

    protected override void Load(BinaryReader reader)
    {
        var payload = reader.BaseStream.Position;
        reader.BaseStream.Position = payload - 4;
        var version = reader.ReadUInt16();
        reader.BaseStream.Position = payload;
        if (version is < 1 or > Version) throw new InvalidDataException($"Unsupported level version {version}.");

        BoundsMin = ReadVector3(reader);
        BoundsMax = ReadVector3(reader);

        var vertices = new MeshVertex3D[ReadCount(reader)];
        for (var i = 0; i < vertices.Length; i++)
        {
            var position = ReadVector3(reader);
            var normal = ReadVector3(reader);
            var uv = new Vector2(reader.ReadSingle(), reader.ReadSingle());
            var color = new Vector4(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            var emission = version >= 2 ? reader.ReadSingle() : 0f;
            if (!float.IsFinite(emission) || emission < 0)
                throw new InvalidDataException("Level emission strength must be finite and nonnegative.");
            vertices[i] = new MeshVertex3D(position, normal, new Vector4(1, 0, 0, 1), uv, color, default, default, emission);
        }
        var indices = ReadIndices(reader, vertices.Length);

        var parts = new LevelCollisionPart[ReadCount(reader)];
        for (var p = 0; p < parts.Length; p++)
        {
            var kind = (LevelCollisionKind)reader.ReadByte();
            var positions = new Vector3[ReadCount(reader)];
            for (var i = 0; i < positions.Length; i++)
                positions[i] = ReadVector3(reader);
            parts[p] = new LevelCollisionPart { Kind = kind, Positions = positions, Indices = ReadIndices(reader, positions.Length) };
            if (version >= 6)
            {
                var pieces = new int[ReadCount(reader)];
                for (var i = 0; i < pieces.Length; i++)
                {
                    pieces[i] = reader.ReadInt32();
                    if (pieces[i] < 0 || pieces[i] > parts[p].TriangleCount || (i == 0 ? pieces[i] != 0 : pieces[i] < pieces[i - 1]))
                        throw new InvalidDataException($"Invalid level collision piece {pieces[i]}.");
                }
                parts[p].PieceFirstTriangle = pieces.Length > 1 ? pieces : null;
            }
        }

        var markers = new LevelMarker[ReadCount(reader)];
        for (var i = 0; i < markers.Length; i++)
        {
            var m = new LevelMarker
            {
                Name = reader.ReadString(),
                EmptyType = reader.ReadString(),
                Position = ReadVector3(reader),
                Rotation = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
                HalfExtents = ReadVector3(reader),
                Properties = reader.ReadString(),
            };
            m.Yaw = LevelMarker.YawFromRotation(m.Rotation);
            markers[i] = m;
        }

        var environment = default(LevelEnvironment);
        var lights = Array.Empty<LevelLight>();
        if (version >= 2)
        {
            if (reader.ReadByte() != 0)
                environment = LevelEnvironment.Read(reader, version);
            var count = reader.ReadInt32();
            if (count is < 0 or > LevelLight.MaxPerLevel)
                throw new InvalidDataException($"Invalid level light count {count}.");
            lights = new LevelLight[count];
            for (var i = 0; i < count; i++)
                lights[i] = LevelLight.Read(reader);
        }
        LevelShadowChunk[] chunks;
        if (version >= 4)
        {
            var count = reader.ReadInt32();
            if (count is < 0 or > MaxShadowChunks)
                throw new InvalidDataException($"Invalid level shadow chunk count {count}.");
            chunks = new LevelShadowChunk[count];
            for (var i = 0; i < count; i++)
                chunks[i] = new LevelShadowChunk
                {
                    FirstIndex = reader.ReadInt32(),
                    IndexCount = reader.ReadInt32(),
                    BoundsMin = ReadVector3(reader),
                    BoundsMax = ReadVector3(reader),
                };
        }
        else
        {
            chunks = indices.Length > 0 ? [new LevelShadowChunk { FirstIndex = 0, IndexCount = indices.Length, BoundsMin = BoundsMin, BoundsMax = BoundsMax }] : [];
        }

        var flags = LevelFlags.None;
        var entities = Array.Empty<LevelEntity>();
        byte[]? nav = null;
        if (version >= 6)
        {
            flags = (LevelFlags)reader.ReadInt32();
            entities = new LevelEntity[ReadCount(reader)];
            for (var i = 0; i < entities.Length; i++)
            {
                var e = new LevelEntity
                {
                    Kind = reader.ReadString(),
                    Asset = reader.ReadString(),
                    Position = ReadVector3(reader),
                    Rotation = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
                    Scale = ReadVector3(reader),
                    Properties = reader.ReadString(),
                };
                e.Boxes = new LevelEntityBox[ReadCount(reader)];
                for (var b = 0; b < e.Boxes.Length; b++)
                    e.Boxes[b] = new LevelEntityBox { Bone = reader.ReadString(), Min = ReadVector3(reader), Max = ReadVector3(reader) };
                entities[i] = e;
            }
            if (reader.ReadByte() != 0)
            {
                // Read once here (it checks the bytes), kept as bytes: each user makes its own.
                var start = reader.BaseStream.Position;
                NavMesh.Read(reader).Free();
                var length = reader.BaseStream.Position - start;
                reader.BaseStream.Position = start;
                nav = reader.ReadBytes((int)length);
            }
        }
        var shotPositions = Array.Empty<Vector3>();
        var shotIndices = Array.Empty<uint>();
        if (version >= 7)
        {
            shotPositions = new Vector3[ReadCount(reader)];
            for (var i = 0; i < shotPositions.Length; i++)
                shotPositions[i] = ReadVector3(reader);
            shotIndices = ReadIndices(reader, shotPositions.Length);
        }
        var effects = Array.Empty<LevelEffect>();
        if (version >= 8)
        {
            var count = reader.ReadInt32();
            if (count is < 0 or > MaxEffects)
                throw new InvalidDataException($"Invalid level effect count {count}.");
            effects = new LevelEffect[count];
            for (var i = 0; i < count; i++)
                effects[i] = new LevelEffect
                {
                    Name = reader.ReadString(),
                    Asset = reader.ReadString(),
                    Transform = new Matrix4x4(
                        reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(),
                        reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(),
                        reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(),
                        reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
                };
        }

        if (version >= 9)
        {
            var firstLive = reader.ReadInt32();
            if (firstLive < 0 || firstLive > chunks.Length)
                throw new InvalidDataException($"Invalid first live shadow chunk {firstLive} of {chunks.Length}.");
            for (var i = firstLive; i < chunks.Length; i++)
                chunks[i].Live = true;
        }
        LevelBakedLight? baked = null;
        if (version >= BakedVersion && (version < AtmosphereVersion || reader.ReadByte() != 0))
        {
            for (var i = 0; i < vertices.Length; i++)
            {
                ref readonly var v = ref vertices[i];
                vertices[i] = new MeshVertex3D(v.Position, v.Normal, v.Tangent, v.TexCoord0, v.Color0, new Vector2(reader.ReadSingle(), reader.ReadSingle()), default, v.EmissionStrength);
            }
            baked = LevelBakedLight.Read(reader);
            if (baked.LampChannel.Length != lights.Length)
                throw new InvalidDataException($"The level's baked light is for {baked.LampChannel.Length} lamps, it has {lights.Length}.");
        }
        var shadowIndexCount = CheckShadowChunks(chunks, indices.Length, out var staticShadowIndexCount);

        DestroyRenderMesh();
        Vertices = vertices;
        Indices = indices;
        Collision = parts;
        Markers = markers;
        Environment = environment;
        Lights = lights;
        ShadowChunks = chunks;
        ShadowRuns = MakeShadowRuns(chunks, vertices, indices, ShadowRunTriangles);
        DrawRuns = MakeDrawRuns(chunks, vertices, indices, ShadowRunTriangles);
        ShadowIndexCount = shadowIndexCount;
        StaticShadowIndexCount = staticShadowIndexCount;
        Flags = flags;
        Entities = entities;
        NavMeshData = nav;
        ShotPositions = shotPositions;
        ShotIndices = shotIndices;
        Effects = effects;
        Baked = baked;
        LoadCount++;
    }

    // A navigation mesh of its own from the baked one (allocates: level load); false when the
    // level has none (it bakes at load, the old way).
    public bool TryReadNavMesh(out NavMesh mesh)
    {
        mesh = default;
        if (NavMeshData == null) return false;
        using var reader = new BinaryReader(new MemoryStream(NavMeshData, writable: false));
        mesh = NavMesh.Read(reader);
        return true;
    }

    public const int MaxShadowChunks = 4096;

    // ShadowRuns: each chunk cut into runs of at most runTriangles, with their own bounds (a live
    // chunk's runs keep the chunk's: the vertices say where they hang, not how far they swing).
    public static LevelShadowChunk[] MakeShadowRuns(LevelShadowChunk[] chunks, MeshVertex3D[] vertices, uint[] indices, int runTriangles)
    {
        var count = 0;
        foreach (var chunk in chunks)
            count += (chunk.IndexCount / 3 + runTriangles - 1) / runTriangles;
        var runs = new LevelShadowChunk[count];
        var n = 0;
        foreach (var chunk in chunks)
        {
            var end = chunk.FirstIndex + chunk.IndexCount;
            for (var first = chunk.FirstIndex; first < end; first += runTriangles * 3)
            {
                var last = Math.Min(end, first + runTriangles * 3);
                var min = chunk.Live ? chunk.BoundsMin : new Vector3(float.MaxValue);
                var max = chunk.Live ? chunk.BoundsMax : new Vector3(float.MinValue);
                for (var i = first; i < last; i++)
                {
                    var p = vertices[indices[i]].Position;
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                }
                runs[n++] = new LevelShadowChunk { FirstIndex = first, IndexCount = last - first, BoundsMin = min, BoundsMax = max, Live = chunk.Live };
            }
        }
        return runs;
    }

    // DrawRuns: the chunks' triangles, then those that cast nothing, cut into runs of at most
    // runTriangles that never reach over a chunk's end.
    public static LevelDrawRun[] MakeDrawRuns(LevelShadowChunk[] chunks, MeshVertex3D[] vertices, uint[] indices, int runTriangles)
    {
        var runs = new List<LevelDrawRun>();
        var from = 0;
        foreach (var chunk in chunks)
        {
            Cut(from, chunk.FirstIndex + chunk.IndexCount);
            from = chunk.FirstIndex + chunk.IndexCount;
        }
        Cut(from, indices.Length);
        return runs.ToArray();

        void Cut(int first, int end)
        {
            for (; first < end; first += runTriangles * 3)
            {
                var run = new LevelDrawRun { FirstIndex = first, IndexCount = Math.Min(end - first, runTriangles * 3), BoundsMin = new Vector3(float.MaxValue), BoundsMax = new Vector3(float.MinValue) };
                for (var i = first; i < first + run.IndexCount; i++)
                {
                    ref readonly var v = ref vertices[indices[i]];
                    var swing = new Vector3(ClothSwing(v));
                    run.BoundsMin = Vector3.Min(run.BoundsMin, v.Position - swing);
                    run.BoundsMax = Vector3.Max(run.BoundsMax, v.Position + swing);
                }
                runs.Add(run);
            }
        }
    }

    // How far cloth3d.hlsli's cloth_position can carry a vertex: 0.036 of its drop along the normal, 0.013 across.
    private static float ClothSwing(in MeshVertex3D v) =>
        v.TexCoord0.Y == -65536f ? MathF.Abs(v.TexCoord0.X) * 0.05f * MathF.Max(v.Normal.Length(), 1f) : 0f;

    // Chunks must tile [0, n) in order, in whole triangles, within the index count, the static ones
    // before the live ones; returns n, and where the live ones start.
    private static int CheckShadowChunks(IReadOnlyList<LevelShadowChunk> chunks, int indexCount, out int staticCount)
    {
        var next = 0;
        var live = false;
        staticCount = 0;
        foreach (var c in chunks)
        {
            if (c.FirstIndex != next || c.IndexCount <= 0 || c.IndexCount % 3 != 0 || c.IndexCount > indexCount - next)
                throw new InvalidDataException($"Invalid level shadow chunk (first {c.FirstIndex}, count {c.IndexCount}) of {indexCount} indices.");
            if (live && !c.Live)
                throw new InvalidDataException("A static level shadow chunk comes after a live one.");
            live = c.Live;
            next += c.IndexCount;
            if (!live) staticCount = next;
        }
        return next;
    }

    public static void Write(
        Stream stream,
        IReadOnlyList<MeshVertex3D> vertices,
        IReadOnlyList<uint> indices,
        IReadOnlyList<LevelCollisionPart> collision,
        IReadOnlyList<LevelMarker> markers,
        Vector3 boundsMin,
        Vector3 boundsMax,
        in LevelEnvironment environment = default,
        IReadOnlyList<LevelLight>? lights = null,
        IReadOnlyList<LevelShadowChunk>? shadowChunks = null,
        LevelFlags flags = LevelFlags.None,
        IReadOnlyList<LevelEntity>? entities = null,
        NavMesh? navMesh = null,
        IReadOnlyList<Vector3>? shotPositions = null,
        IReadOnlyList<uint>? shotIndices = null,
        IReadOnlyList<LevelEffect>? effects = null,
        LevelBakedLight? baked = null,
        ulong bakeSource = 0,      // the lighting file it was made with (LevelBakedLight.Source), also where its light was left out
        ushort importCode = 0)     // the header's flags: which code made it (the editor's LevelImportCode); the game doesn't read it
    {
        // Version 7 only with a shot mesh, 8 only with effects, 9 only with live shadow casters, 10
        // only with baked light, 11 only with atmosphere or a lighting file whose light was left
        // out: a level without them is written as before, byte for byte.
        var atmosphere = environment.Enabled && environment.HasAtmosphere || baked == null && bakeSource != 0;
        var gridMajor = environment.Enabled && environment.HasGridMajor;
        var nightSky = environment.Enabled && environment.HasNightSky;
        atmosphere |= gridMajor || nightSky;
        var shot = shotPositions != null && shotIndices is { Count: > 0 };
        var hasEffects = effects is { Count: > 0 };
        if (hasEffects && effects!.Count > MaxEffects)
            throw new InvalidDataException($"A level holds at most {MaxEffects} effects ({effects.Count}).");
        // Default: everything casts, as one chunk.
        shadowChunks ??= indices.Count > 0 ? [new LevelShadowChunk { FirstIndex = 0, IndexCount = indices.Count, BoundsMin = boundsMin, BoundsMax = boundsMax }] : [];
        if (shadowChunks.Count > MaxShadowChunks)
            throw new InvalidDataException($"A level holds at most {MaxShadowChunks} shadow chunks ({shadowChunks.Count}).");
        CheckShadowChunks(shadowChunks, indices.Count, out _);
        var firstLive = 0;
        while (firstLive < shadowChunks.Count && !shadowChunks[firstLive].Live) firstLive++;
        var hasLive = firstLive < shadowChunks.Count;
        if (lights != null && lights.Count > LevelLight.MaxPerLevel)
            throw new InvalidDataException($"A level holds at most {LevelLight.MaxPerLevel} lights ({lights.Count}).");
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        writer.WriteAssetHeader(Type, nightSky ? NightSkyVersion : gridMajor ? GridVersion : atmosphere ? AtmosphereVersion : baked != null ? BakedVersion : hasLive ? (ushort)9 : hasEffects ? (ushort)8 : shot ? (ushort)7 : (ushort)6, importCode);
        Write(writer, boundsMin);
        Write(writer, boundsMax);

        writer.Write(vertices.Count);
        foreach (var v in vertices)
        {
            Write(writer, v.Position);
            Write(writer, v.Normal);
            writer.Write(v.TexCoord0.X);
            writer.Write(v.TexCoord0.Y);
            writer.Write(v.Color0.X);
            writer.Write(v.Color0.Y);
            writer.Write(v.Color0.Z);
            writer.Write(v.Color0.W);
            writer.Write(v.EmissionStrength);
        }
        WriteIndices(writer, indices, vertices.Count);

        writer.Write(collision.Count);
        foreach (var part in collision)
        {
            writer.Write((byte)part.Kind);
            writer.Write(part.Positions.Length);
            foreach (var p in part.Positions)
                Write(writer, p);
            WriteIndices(writer, part.Indices, part.Positions.Length);
            var pieces = part.PieceFirstTriangle is { Length: > 0 } starts ? starts : [0];
            writer.Write(pieces.Length);
            foreach (var first in pieces) writer.Write(first);
        }

        writer.Write(markers.Count);
        foreach (var m in markers)
        {
            writer.Write(m.Name ?? "");
            writer.Write(m.EmptyType ?? "");
            Write(writer, m.Position);
            writer.Write(m.Rotation.X);
            writer.Write(m.Rotation.Y);
            writer.Write(m.Rotation.Z);
            writer.Write(m.Rotation.W);
            Write(writer, m.HalfExtents);
            writer.Write(m.Properties ?? "");
        }

        writer.Write((byte)(environment.Enabled ? 1 : 0));
        if (environment.Enabled)
            environment.Write(writer, atmosphere, gridMajor, nightSky);
        writer.Write(lights?.Count ?? 0);
        if (lights != null)
            foreach (var light in lights)
                light.Write(writer);
        writer.Write(shadowChunks.Count);
        foreach (var c in shadowChunks)
        {
            writer.Write(c.FirstIndex);
            writer.Write(c.IndexCount);
            Write(writer, c.BoundsMin);
            Write(writer, c.BoundsMax);
        }

        writer.Write((int)flags);
        writer.Write(entities?.Count ?? 0);
        if (entities != null)
            foreach (var e in entities)
            {
                writer.Write(e.Kind ?? "");
                writer.Write(e.Asset ?? "");
                Write(writer, e.Position);
                writer.Write(e.Rotation.X);
                writer.Write(e.Rotation.Y);
                writer.Write(e.Rotation.Z);
                writer.Write(e.Rotation.W);
                Write(writer, e.Scale);
                writer.Write(e.Properties ?? "");
                var boxes = e.Boxes ?? [];
                writer.Write(boxes.Length);
                foreach (var b in boxes)
                {
                    writer.Write(b.Bone ?? "");
                    Write(writer, b.Min);
                    Write(writer, b.Max);
                }
            }
        writer.Write((byte)(navMesh is { IsCreated: true } ? 1 : 0));
        if (navMesh is { IsCreated: true } nav)
            nav.Write(writer);
        if (shot)
        {
            writer.Write(shotPositions!.Count);
            foreach (var p in shotPositions)
                Write(writer, p);
            WriteIndices(writer, shotIndices!, shotPositions.Count);
        }
        else if (hasEffects || hasLive || baked != null || atmosphere)
        {
            writer.Write(0);
            writer.Write(0);
        }
        if (hasEffects || hasLive || baked != null || atmosphere)
        {
            writer.Write(effects?.Count ?? 0);
            foreach (var e in effects ?? [])
            {
                writer.Write(e.Name ?? "");
                writer.Write(e.Asset ?? "");
                var m = e.Transform;
                writer.Write(m.M11); writer.Write(m.M12); writer.Write(m.M13); writer.Write(m.M14);
                writer.Write(m.M21); writer.Write(m.M22); writer.Write(m.M23); writer.Write(m.M24);
                writer.Write(m.M31); writer.Write(m.M32); writer.Write(m.M33); writer.Write(m.M34);
                writer.Write(m.M41); writer.Write(m.M42); writer.Write(m.M43); writer.Write(m.M44);
            }
        }
        if (hasLive || baked != null || atmosphere)
            writer.Write(firstLive);
        if (atmosphere)
            writer.Write((byte)(baked != null ? 1 : 0));
        if (baked != null)
        {
            foreach (var v in vertices)
            {
                writer.Write(v.TexCoord1.X);
                writer.Write(v.TexCoord1.Y);
            }
            baked.Write(writer);
        }
        else if (atmosphere)
            writer.Write(bakeSource);       // where a baked level ends with its file's id (LevelBakePack.HeldBy); 0: no file
    }

    // Client only, once after loading: uploads the render geometry (needs the graphics driver).
    public void CreateRenderMesh()
    {
        DestroyRenderMesh();
        if (Vertices.Length == 0 || Indices.Length == 0)
            return;
        _renderMesh = Graphics.CreateMesh<MeshVertex3D>(Vertices.Length, Indices.Length, BufferUsage.Static, Name, MeshIndexFormat.UInt32);
        Graphics.UpdateMesh(_renderMesh, Vertices.AsSpan(), Indices.AsSpan());
        Native = _renderMesh.Handle;
        Baked?.CreateTextures(Name);
    }

    public void DestroyRenderMesh()
    {
        if (_renderMesh.Handle == nuint.Zero)
            return;
        Graphics.DestroyMesh(_renderMesh);
        Baked?.DestroyTextures();
        _renderMesh = default;
        Native = nuint.Zero;
    }

    public override void Dispose()
    {
        DestroyRenderMesh();
        base.Dispose();
    }

    private static int ReadCount(BinaryReader reader)
    {
        var count = reader.ReadInt32();
        if (count is < 0 or > MaxElementCount)
            throw new InvalidDataException($"Invalid level element count {count}.");
        return count;
    }

    private static uint[] ReadIndices(BinaryReader reader, int vertexCount)
    {
        var indices = new uint[ReadCount(reader)];
        if (indices.Length % 3 != 0)
            throw new InvalidDataException("Level index count is not a multiple of 3.");
        for (var i = 0; i < indices.Length; i++)
        {
            indices[i] = reader.ReadUInt32();
            if (indices[i] >= (uint)vertexCount)
                throw new InvalidDataException($"Level index {indices[i]} is outside its vertex array.");
        }
        return indices;
    }

    private static void WriteIndices(BinaryWriter writer, IReadOnlyList<uint> indices, int vertexCount)
    {
        if (indices.Count % 3 != 0)
            throw new InvalidDataException("Level index count is not a multiple of 3.");
        writer.Write(indices.Count);
        foreach (var index in indices)
        {
            if (index >= (uint)vertexCount)
                throw new InvalidDataException($"Level index {index} is outside its vertex array.");
            writer.Write(index);
        }
    }

    private static Vector3 ReadVector3(BinaryReader reader) =>
        new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

    private static void Write(BinaryWriter writer, Vector3 value)
    {
        writer.Write(value.X);
        writer.Write(value.Y);
        writer.Write(value.Z);
    }
}
