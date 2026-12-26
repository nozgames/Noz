//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A 3D particle effect (asset type VFX3, source `.vfx3d`): one or more emitters, each one of
//  Unity's Particle System in its own vocabulary (docs/Vfx3D.md). The editor parses the
//  text, bakes every value into the plain structs below (curves and gradients sampled into the
//  asset's tables) and writes them as they are; the runtime (VfxWorld3D) reads them without
//  allocating.
//
//  Layout of an emitter: its own settings and modules as plain fields, every MinMaxCurve in
//  one inline array indexed by VfxCurveId3D, every MinMaxGradient in another indexed by
//  VfxColorId3D, so tools (validation, the phase 2 inspector) can walk them as a table.
//

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace NoZ;

// Unity's MinMaxCurve modes.
public enum VfxValueMode3D : byte { Constant, Curve, TwoConstants, TwoCurves }

// Unity's MinMaxGradient modes.
public enum VfxColorMode3D : byte { Color, Gradient, TwoColors, TwoGradients, RandomColor }

public enum VfxSpace3D : byte { Local, World }

// What the effect's scale does (Unity's Scaling Mode; its Local is not here): Shape, the places and
// speeds of its particles; Hierarchy, their size too, the whole effect at that scale.
public enum VfxScalingMode3D : byte { Shape, Hierarchy }

// Shapes point along the emitter's +Y (Unity's point along +Z; ours are Y up, so an
// unrotated emitter sprays upward like a new Unity system in its scene).
public enum VfxShapeType3D : byte { Sphere, Hemisphere, Cone, ConeVolume, Box, BoxShell, BoxEdge, Circle, Edge, Rectangle, Donut }

// Where round its shape a burst's particles are born (Unity's arc Mode; its loop and ping-pong are
// not here): anywhere, or each in its own equal share.
public enum VfxArcMode3D : byte { Random, BurstSpread }

public enum VfxRenderMode3D : byte { Billboard, StretchedBillboard, HorizontalBillboard, VerticalBillboard, Mesh, None }
public enum VfxBlend3D : byte { Alpha, Additive, Premultiply }

// What a billboard without a texture is: Unity's soft round spot, or a vector shape in the
// particle's one colour with a hard edge at any size (ours). An octagon and a chip, a rough
// five-sided bit, are cut a little differently for each particle; Round is even, with `Sides` sides.
public enum VfxSilhouette3D : byte { Soft, Diamond, Octagon, Chip, Cross, Round }
// What the curves of a particle's start values, its delay among them, run along (ours): the emitter's cycle, its order in its
// burst, its distance from the shape's middle, or the shape's own axes.
public enum VfxStartAlong3D : byte { Cycle, Order, Distance, X, Y, Z }
public enum VfxSortMode3D : byte { None, Distance, OldestInFront, YoungestInFront }
public enum VfxAlignment3D : byte { View, World, Local, Facing, Velocity }
public enum VfxSheetAnimation3D : byte { WholeSheet, SingleRow }
public enum VfxSheetTimeMode3D : byte { Lifetime, Speed, Fps }
public enum VfxTrailMode3D : byte { Particles, Ribbon }
public enum VfxTrailTextureMode3D : byte { Stretch, Tile }
public enum VfxInheritMode3D : byte { Initial, Current }
public enum VfxSubEmitterType3D : byte { Birth, Death }
public enum VfxCollisionType3D : byte { Planes, World }
public enum VfxCollisionQuality3D : byte { High, Medium, Low }

[Flags]
public enum VfxInherit3D : byte { None = 0, Color = 1, Size = 2, Rotation = 4, Lifetime = 8 }

// Which of Unity's modules an emitter uses (a module is in use by being written; Emission,
// Shape and the Renderer are in use unless the file turns them off).
[Flags]
public enum VfxModules3D : uint
{
    None = 0,
    Emission = 1 << 0,
    Shape = 1 << 1,
    VelocityOverLifetime = 1 << 2,
    LimitVelocityOverLifetime = 1 << 3,
    InheritVelocity = 1 << 4,
    ForceOverLifetime = 1 << 5,
    ColorOverLifetime = 1 << 6,
    ColorBySpeed = 1 << 7,
    SizeOverLifetime = 1 << 8,
    SizeBySpeed = 1 << 9,
    RotationOverLifetime = 1 << 10,
    Noise = 1 << 11,
    TextureSheetAnimation = 1 << 12,
    Trails = 1 << 13,
    SubEmitters = 1 << 14,
    Renderer = 1 << 15,
    Collision = 1 << 16,
}

// Every MinMaxCurve of an emitter.
public enum VfxCurveId3D
{
    StartDelay, StartLifetime, StartSpeed, StartSizeX, StartSizeY, StartSizeZ,
    StartRotationX, StartRotationY, StartRotationZ, GravityModifier,
    RateOverTime, RateOverDistance,
    LinearX, LinearY, LinearZ, OrbitalX, OrbitalY, OrbitalZ, OffsetX, OffsetY, OffsetZ, Radial, SpeedModifier,
    LimitSpeed, LimitX, LimitY, LimitZ, Drag,
    InheritMultiplier,
    ForceX, ForceY, ForceZ,
    SizeX, SizeY, SizeZ,
    SpeedSizeX, SpeedSizeY, SpeedSizeZ,
    AngularX, AngularY, AngularZ,
    NoiseStrengthX, NoiseStrengthY, NoiseStrengthZ, NoiseScrollSpeed, NoisePositionAmount, NoiseRotationAmount, NoiseSizeAmount,
    FrameOverTime, StartFrame,
    TrailLifetime, TrailWidth,
    CollisionDampen, CollisionBounce, CollisionLifetimeLoss,
    Hollow,
    ArcStart,
    ParticleDelay,
    Count
}

// Every MinMaxGradient of an emitter.
public enum VfxColorId3D { StartColor, ColorOverLifetime, ColorBySpeed, TrailColorOverLifetime, TrailColorOverTrail, Count }

// A MinMaxCurve: Constant A; TwoConstants A..B; Curve A x curve CurveA; TwoCurves A x
// (CurveA..CurveB). Curves are Vfx3D.CurveSamples samples at CurveA / CurveB (first sample).
[StructLayout(LayoutKind.Sequential)]
public struct VfxCurve3D
{
    public VfxValueMode3D Mode;
    public byte ByStrength;             // of the two, the play's strength picks, not chance
#pragma warning disable CS0169
    private ushort _none;               // named, so that it is 0: what no field covers is written as it lay in memory
#pragma warning restore CS0169
    public float A, B;
    public int CurveA, CurveB;

    public static VfxCurve3D Constant(float value) => new() { Mode = VfxValueMode3D.Constant, A = value, B = value, CurveA = -1, CurveB = -1 };
    public static VfxCurve3D Range(float min, float max) => new() { Mode = VfxValueMode3D.TwoConstants, A = min, B = max, CurveA = -1, CurveB = -1 };
    public readonly bool IsCurve => Mode is VfxValueMode3D.Curve or VfxValueMode3D.TwoCurves;
}

// A MinMaxGradient: Color A; TwoColors A..B; Gradient GradientA (times A); TwoGradients
// GradientA..GradientB; RandomColor: GradientA at a random time. Gradients are
// Vfx3D.GradientSamples samples (linear RGBA as written, no color space conversion).
[StructLayout(LayoutKind.Sequential)]
public struct VfxColor3D
{
    public VfxColorMode3D Mode;
    public byte ByStrength;             // as in VfxCurve3D
#pragma warning disable CS0169
    private ushort _none;               // as in VfxCurve3D
#pragma warning restore CS0169
    public Vector4 A, B;
    public int GradientA, GradientB;

    public static VfxColor3D Solid(Vector4 color) => new() { Mode = VfxColorMode3D.Color, A = color, B = color, GradientA = -1, GradientB = -1 };
}

[StructLayout(LayoutKind.Sequential)]
public struct VfxBurst3D
{
    public float Time;
    public int CountMin, CountMax;
    public int Cycles;          // 0: every interval for as long as the emitter runs
    public float Interval;
    public float Probability;
    public int ByStrength;      // the play's strength picks the count, not chance

    public readonly int Count(float random, float strength) => ByStrength != 0 ? CountMin + (int)MathF.Round((CountMax - CountMin) * strength)
        : Math.Min(CountMin + (int)(random * (CountMax - CountMin + 1)), CountMax);
}

[StructLayout(LayoutKind.Sequential)]
public struct VfxSubEmitter3D
{
    public VfxSubEmitterType3D Type;
    public VfxInherit3D Inherit;
    public short Emitter;       // index into Vfx3D.Emitters
    public float Probability;
}

// A collision plane (Collision, type planes) in the effect's space: a point on it and its normal
// (the side particles stay on).
[StructLayout(LayoutKind.Sequential)]
public struct VfxPlane3D
{
    public Vector3 Point, Normal;
}

[InlineArray((int)VfxCurveId3D.Count)] public struct VfxCurveSet3D { private VfxCurve3D _element; }
[InlineArray((int)VfxColorId3D.Count)] public struct VfxColorSet3D { private VfxColor3D _element; }
[InlineArray(Vfx3D.MaxBursts)] public struct VfxBurstSet3D { private VfxBurst3D _element; }
[InlineArray(Vfx3D.MaxSubEmitters)] public struct VfxSubEmitterSet3D { private VfxSubEmitter3D _element; }
[InlineArray(Vfx3D.MaxPlanes)] public struct VfxPlaneSet3D { private VfxPlane3D _element; }

// One emitter, baked. Booleans are bytes so the struct stays blittable (written as is).
[StructLayout(LayoutKind.Sequential)]
public struct VfxEmitter3D
{
    public VfxModules3D Modules;
    public byte IsSubEmitter;           // played only by another emitter's sub-emitters

    // The emitter's own (Unity's main module).
    public float Duration;
    public byte Looping, Prewarm;
    public VfxSpace3D SimulationSpace;
    public VfxScalingMode3D ScalingMode;
    public float SimulationSpeed;
    public int MaxParticles;
    public Vector3 Position;            // where it sits in the effect
    public Quaternion Rotation;
    public byte StartSize3D, StartRotation3D;
    public float FlipRotation;
    public VfxStartAlong3D StartAlong;  // what the start values' curves run along

    // Shape.
    public VfxShapeType3D ShapeType;
    public float Angle, Radius, RadiusThickness, Arc, Length, DonutRadius;
    public VfxArcMode3D ArcMode;        // burstSpread: from the curve ArcStart on
    public float ArcJitter;             // ... each off its place by up to this share of its room
    public Vector3 ShapePosition;
    public Quaternion ShapeRotation;
    public Vector3 ShapeScale;
    public float RandomizeDirection, SpherizeDirection, RandomizePosition;
    public byte AlignToDirection;
    public Vector2 Ground;              // born on the ground found within x above and y below the effect (0 0: off)

    // Velocity, Limit Velocity, Inherit Velocity, Force over Lifetime.
    public VfxSpace3D VelocitySpace;
    public byte LimitSeparateAxes;
    public VfxSpace3D LimitSpace;
    public float Dampen;
    public byte MultiplyBySize, MultiplyByVelocity;
    public VfxInheritMode3D InheritMode;
    public VfxSpace3D ForceSpace;
    public byte ForceRandomize;

    // Color by Speed, Size over Lifetime / by Speed, Rotation over Lifetime.
    public Vector2 ColorSpeedRange;
    public byte SizeSeparateAxes, SpeedSizeSeparateAxes;
    public Vector2 SizeSpeedRange;
    public byte RotationSeparateAxes;

    // Noise.
    public byte NoiseSeparateAxes, NoiseDamping;
    public float NoiseFrequency;
    public int NoiseOctaves;
    public float NoiseOctaveMultiplier, NoiseOctaveScale;

    // Texture Sheet Animation (grid).
    public int TilesX, TilesY;
    public VfxSheetAnimation3D SheetAnimation;
    public byte SheetRandomRow;
    public int SheetRow;
    public VfxSheetTimeMode3D SheetTimeMode;
    public float SheetFps, SheetCycles;
    public Vector2 SheetSpeedRange;

    // Trails.
    public VfxTrailMode3D TrailMode;
    public float TrailRatio, TrailMinVertexDistance;
    public byte TrailWorldSpace, TrailDieWithParticles, TrailSizeAffectsWidth, TrailSizeAffectsLifetime, TrailInheritParticleColor;
    public VfxTrailTextureMode3D TrailTextureMode;
    public VfxBlend3D TrailBlend;
    public int TrailTexture;            // Vfx3D.Textures index, -1 none
    public byte TrailFlat;              // untextured: one colour to a hard edge, not soft across the width

    // Renderer.
    public VfxRenderMode3D RenderMode;
    public float VelocityScale, LengthScale;
    public VfxSortMode3D SortMode;
    public float SortingFudge, MinParticleSize, MaxParticleSize;
    public float MaxMeshSize;           // a mesh's largest size on the screen, corner to corner, share of its height (0: any)
    public VfxAlignment3D Alignment;
    public Vector3 Pivot;
    public VfxBlend3D Blend;
    public VfxSilhouette3D Silhouette;  // without a texture or a mesh
    public byte Sides;                  // of a Round one
    public byte Lit;
    public byte OwnColor;               // the play's tint leaves it alone
    public byte Yields;                 // makes room for what the picture is about (VfxWorld3D.KeepClear)
    public byte YieldCorners;           // ... a mesh with all of itself, up to the corners of its bounds; else with half its size
    public float YieldLeast;            // ... the least share of its size it keeps
    public Vector2 YieldAge;            // ... from this many seconds of its age on, all the way by the second
    public Vector2 CameraFade;          // fully faded nearer than x, solid beyond y (0 0: off); a vector shape shrinks instead
    public Vector2 SoftParticles;       // fully faded within x of the surface behind, solid beyond y (0 0: off)
    public int Texture;                 // Vfx3D.Textures index, -1 none
    public int Mesh;                    // Vfx3D.Meshes index, -1 none

    // Collision (dampen, bounce and lifetime loss are curves).
    public VfxCollisionType3D CollisionType;
    public VfxCollisionQuality3D CollisionQuality;
    public float MinKillSpeed, MaxKillSpeed, CollisionRadiusScale;
    public int PlaneCount;
    public VfxPlaneSet3D Planes;

    public int BurstCount;
    public VfxBurstSet3D Bursts;
    public int SubEmitterCount;
    public VfxSubEmitterSet3D SubEmitters;

    public VfxCurveSet3D Curves;
    public VfxColorSet3D Colors;

    public readonly bool Has(VfxModules3D module) => (Modules & module) != 0;
}

public sealed class Vfx3D : Asset
{
    public static readonly AssetType Type = AssetType.FromString("VFX3");
    public const ushort Version = 12;
    public const int MaxEmitters = 32;
    public const int MaxBursts = 8;
    public const int MaxSubEmitters = 4;
    public const int MaxPlanes = 6;
    public const int MinSides = 3, MaxSides = 64;
    public const int CurveSamples = 64;
    public const int GradientSamples = 64;
    public const int MaxNames = 64;
    public const int MaxParticlesPerEmitter = 100_000;

    public VfxEmitter3D[] Emitters { get; private set; } = [];
    public string[] EmitterNames { get; private set; } = [];
    public string[] Textures { get; private set; } = [];
    public string[] Meshes { get; private set; } = [];
    public float[] Curves { get; private set; } = [];
    public Vector4[] Gradients { get; private set; } = [];
    public float PreviewRadius { get; private set; } = 2f;
    // An emitter loops: the effect plays until stopped (else it ends by itself).
    public bool Loops { get; private set; }

    // Changes every load; the runtime ends instances of an older revision (live reload).
    public int Revision { get; private set; }

    // Textures and meshes by name, resolved by ResolveAssets (load time; the runtime only reads).
    public Texture?[] ResolvedTextures { get; private set; } = [];
    public Mesh?[] ResolvedMeshes { get; private set; } = [];
    public bool Resolved { get; private set; }

    private static int s_revision;
    internal static int LatestRevision => Volatile.Read(ref s_revision);

    public Vfx3D() : base(Type) { }
    private Vfx3D(string name) : base(Type, name) { }

    public static void RegisterDef() => RegisterOnce(new AssetDef(Type, "Vfx3D", typeof(Vfx3D), LoadAsset, Version));

    // An effect built in memory (the editor preview, tests): validated like a loaded one.
    public static Vfx3D Create(string name, VfxEmitter3D[] emitters, string[] emitterNames, string[] textures, string[] meshes,
        float[] curves, Vector4[] gradients, float previewRadius = 2f)
    {
        var effect = new Vfx3D(name);
        effect.Set(emitters, emitterNames, textures, meshes, curves, gradients, previewRadius);
        return effect;
    }

    private static Asset LoadAsset(Stream stream, string name)
    {
        var effect = new Vfx3D(name);
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        effect.Load(reader);
        return effect;
    }

    public override void Reload() => Reload(dispose: false);

    protected override unsafe void Load(BinaryReader reader)
    {
        var size = reader.ReadInt32();
        if (size != sizeof(VfxEmitter3D))
            throw new InvalidDataException($"VFX3 emitter layout changed ({size} != {sizeof(VfxEmitter3D)} bytes): reimport the effect.");
        var previewRadius = reader.ReadSingle();
        var count = reader.ReadInt32();
        if (count is < 0 or > MaxEmitters) throw new InvalidDataException("Invalid VFX3 emitter count.");
        var emitters = new VfxEmitter3D[count];
        reader.Read(MemoryMarshal.AsBytes(emitters.AsSpan()));
        var names = ReadStrings(reader, MaxEmitters);
        var textures = ReadStrings(reader, MaxNames);
        var meshes = ReadStrings(reader, MaxNames);
        var curveCount = reader.ReadInt32();
        if (curveCount < 0 || curveCount > 1 << 20) throw new InvalidDataException("Invalid VFX3 curve table.");
        var curves = new float[curveCount];
        reader.Read(MemoryMarshal.AsBytes(curves.AsSpan()));
        var gradientCount = reader.ReadInt32();
        if (gradientCount < 0 || gradientCount > 1 << 20) throw new InvalidDataException("Invalid VFX3 gradient table.");
        var gradients = new Vector4[gradientCount];
        reader.Read(MemoryMarshal.AsBytes(gradients.AsSpan()));
        Set(emitters, names, textures, meshes, curves, gradients, previewRadius);
    }

    private void Set(VfxEmitter3D[] emitters, string[] names, string[] textures, string[] meshes, float[] curves, Vector4[] gradients, float previewRadius)
    {
        Validate(emitters, names, textures, meshes, curves, gradients);
        Emitters = emitters; EmitterNames = names; Textures = textures; Meshes = meshes;
        Curves = curves; Gradients = gradients;
        PreviewRadius = float.IsFinite(previewRadius) && previewRadius > 0 ? previewRadius : 2f;
        Loops = false;
        foreach (ref readonly var emitter in emitters.AsSpan())
            if (emitter.Looping != 0) Loops = true;
        ResolvedTextures = new Texture?[textures.Length];
        ResolvedMeshes = new Mesh?[meshes.Length];
        Resolved = false;
        Revision = Interlocked.Increment(ref s_revision);
    }

    // Looks up the textures and meshes the effect names (Asset.Load: registry first). Call at
    // load time; an effect played unresolved resolves itself on its first draw (allocating once).
    public void ResolveAssets(Func<string, Texture?>? textureResolver = null, Func<string, Mesh?>? meshResolver = null)
    {
        for (var i = 0; i < Textures.Length; i++)
            ResolvedTextures[i] = textureResolver != null ? textureResolver(Textures[i]) : Asset.Load(AssetType.Texture, Textures[i]) as Texture;
        for (var i = 0; i < Meshes.Length; i++)
            ResolvedMeshes[i] = meshResolver != null ? meshResolver(Meshes[i]) : Asset.Load(Mesh.Type, Meshes[i]) as Mesh;
        Resolved = true;
    }

    // For tooling after ResolveAssets. The renderer can draw a fallback when a lookup failed.
    public IEnumerable<string> MissingAssets()
    {
        for (var i = 0; i < Textures.Length; i++)
            if (ResolvedTextures[i] == null) yield return "texture/" + Textures[i];
        for (var i = 0; i < Meshes.Length; i++)
            if (ResolvedMeshes[i] == null) yield return "mesh/" + Meshes[i];
    }

    public int FindEmitter(string name) => Array.IndexOf(EmitterNames, name);

    public static unsafe void Write(Stream stream, VfxEmitter3D[] emitters, string[] names, string[] textures, string[] meshes,
        float[] curves, Vector4[] gradients, float previewRadius)
    {
        Validate(emitters, names, textures, meshes, curves, gradients);
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        writer.WriteAssetHeader(Type, Version);
        writer.Write(sizeof(VfxEmitter3D));
        writer.Write(previewRadius);
        writer.Write(emitters.Length);
        writer.Write(MemoryMarshal.AsBytes(emitters.AsSpan()));
        WriteStrings(writer, names); WriteStrings(writer, textures); WriteStrings(writer, meshes);
        writer.Write(curves.Length);
        writer.Write(MemoryMarshal.AsBytes(curves.AsSpan()));
        writer.Write(gradients.Length);
        writer.Write(MemoryMarshal.AsBytes(gradients.AsSpan()));
    }

    private static string[] ReadStrings(BinaryReader reader, int max)
    {
        var count = reader.ReadInt32();
        if (count < 0 || count > max) throw new InvalidDataException("Invalid VFX3 name table.");
        var values = new string[count];
        for (var i = 0; i < count; i++) values[i] = reader.ReadString();
        return values;
    }

    private static void WriteStrings(BinaryWriter writer, string[] values)
    {
        writer.Write(values.Length);
        foreach (var value in values) writer.Write(value);
    }

    // Everything the runtime indexes or divides by is checked, so a damaged or hand-made
    // asset fails here instead of in the simulation.
    public static void Validate(VfxEmitter3D[] emitters, string[] names, string[] textures, string[] meshes, float[] curves, Vector4[] gradients)
    {
        if (emitters.Length > MaxEmitters || names.Length != emitters.Length || textures.Length > MaxNames || meshes.Length > MaxNames)
            throw new InvalidDataException("Invalid VFX3 emitter or name count.");
        if (curves.Length % CurveSamples != 0 || gradients.Length % GradientSamples != 0)
            throw new InvalidDataException("Invalid VFX3 curve tables.");
        foreach (var value in curves) Finite(value);
        foreach (var value in gradients) Finite(value);
        for (var i = 0; i < emitters.Length; i++)
        {
            ref readonly var e = ref emitters[i];
            Finite(e.Duration); Finite(e.SimulationSpeed); Finite(e.Position); Finite(e.Rotation);
            if (e.Duration < 0.001f || e.SimulationSpeed < 0 || e.MaxParticles is < 0 or > MaxParticlesPerEmitter)
                Fail(i, "duration, simulation speed or max particles out of range");
            if (!Enum.IsDefined(e.SimulationSpace) || !Enum.IsDefined(e.ScalingMode) || !Enum.IsDefined(e.ShapeType) || !Enum.IsDefined(e.ArcMode) || !Enum.IsDefined(e.StartAlong) || !Enum.IsDefined(e.RenderMode) || !Enum.IsDefined(e.Blend) || !Enum.IsDefined(e.Silhouette) ||
                !Enum.IsDefined(e.TrailBlend) || !Enum.IsDefined(e.SortMode) || !Enum.IsDefined(e.Alignment) || !Enum.IsDefined(e.SheetAnimation) ||
                !Enum.IsDefined(e.SheetTimeMode) || !Enum.IsDefined(e.TrailMode) || !Enum.IsDefined(e.TrailTextureMode) || !Enum.IsDefined(e.InheritMode) ||
                !Enum.IsDefined(e.VelocitySpace) || !Enum.IsDefined(e.LimitSpace) || !Enum.IsDefined(e.ForceSpace) ||
                !Enum.IsDefined(e.CollisionType) || !Enum.IsDefined(e.CollisionQuality))
                Fail(i, "unknown enum value");
            Finite(e.Angle); Finite(e.Radius); Finite(e.RadiusThickness); Finite(e.Arc); Finite(e.ArcJitter); Finite(e.Length); Finite(e.DonutRadius);
            Finite(e.ShapePosition); Finite(e.ShapeRotation); Finite(e.ShapeScale);
            Finite(e.RandomizeDirection); Finite(e.SpherizeDirection); Finite(e.RandomizePosition); Finite(e.FlipRotation); Finite(e.Ground.X); Finite(e.Ground.Y);
            Finite(e.Dampen); Finite(e.ColorSpeedRange); Finite(e.SizeSpeedRange); Finite(e.SheetSpeedRange);
            Finite(e.NoiseFrequency); Finite(e.NoiseOctaveMultiplier); Finite(e.NoiseOctaveScale);
            Finite(e.SheetFps); Finite(e.SheetCycles); Finite(e.TrailRatio); Finite(e.TrailMinVertexDistance);
            Finite(e.VelocityScale); Finite(e.LengthScale); Finite(e.SortingFudge); Finite(e.MinParticleSize); Finite(e.MaxParticleSize); Finite(e.MaxMeshSize);
            Finite(e.Pivot); Finite(e.CameraFade); Finite(e.SoftParticles); Finite(e.YieldLeast); Finite(e.YieldAge);
            Finite(e.MinKillSpeed); Finite(e.MaxKillSpeed); Finite(e.CollisionRadiusScale);
            if (e.Sides is < MinSides or > MaxSides) Fail(i, "sides out of range");
            if (e.PlaneCount is < 0 or > MaxPlanes) Fail(i, "too many collision planes");
            for (var k = 0; k < e.PlaneCount; k++) { Finite(e.Planes[k].Point); Finite(e.Planes[k].Normal); }
            if (e.NoiseOctaves is < 1 or > 4 || e.TilesX is < 1 or > 64 || e.TilesY is < 1 or > 64 || e.SheetRow < 0)
                Fail(i, "noise octaves or texture sheet tiles out of range");
            if (e.Texture < -1 || e.Texture >= textures.Length || e.TrailTexture < -1 || e.TrailTexture >= textures.Length ||
                e.Mesh < -1 || e.Mesh >= meshes.Length)
                Fail(i, "texture or mesh index out of range");
            if (e.BurstCount is < 0 or > MaxBursts || e.SubEmitterCount is < 0 or > MaxSubEmitters)
                Fail(i, "too many bursts or sub-emitters");
            for (var b = 0; b < e.BurstCount; b++)
            {
                var burst = e.Bursts[b];
                Finite(burst.Time); Finite(burst.Interval); Finite(burst.Probability);
                if (burst.CountMin < 0 || burst.CountMax < burst.CountMin || burst.CountMax > MaxParticlesPerEmitter || burst.Cycles < 0 || burst.Time < 0)
                    Fail(i, "invalid burst");
            }
            for (var s = 0; s < e.SubEmitterCount; s++)
            {
                var sub = e.SubEmitters[s];
                Finite(sub.Probability);
                if (sub.Emitter < 0 || sub.Emitter >= emitters.Length || !Enum.IsDefined(sub.Type))
                    Fail(i, "invalid sub-emitter");
            }
            for (var c = 0; c < (int)VfxCurveId3D.Count; c++)
            {
                var curve = e.Curves[c];
                Finite(curve.A); Finite(curve.B);
                if (!Enum.IsDefined(curve.Mode)) Fail(i, "unknown curve mode");
                if (curve.IsCurve && !Table(curve.CurveA, curves.Length, CurveSamples)) Fail(i, "curve sample index out of range");
                if (curve.Mode == VfxValueMode3D.TwoCurves && !Table(curve.CurveB, curves.Length, CurveSamples)) Fail(i, "curve sample index out of range");
            }
            for (var c = 0; c < (int)VfxColorId3D.Count; c++)
            {
                var color = e.Colors[c];
                Finite(color.A); Finite(color.B);
                if (!Enum.IsDefined(color.Mode)) Fail(i, "unknown color mode");
                var gradient = color.Mode is VfxColorMode3D.Gradient or VfxColorMode3D.TwoGradients or VfxColorMode3D.RandomColor;
                if (gradient && !Table(color.GradientA, gradients.Length, GradientSamples)) Fail(i, "gradient index out of range");
                if (color.Mode == VfxColorMode3D.TwoGradients && !Table(color.GradientB, gradients.Length, GradientSamples)) Fail(i, "gradient index out of range");
            }
        }
    }

    private static bool Table(int first, int length, int samples) => first >= 0 && first % samples == 0 && first + samples <= length;
    private static void Fail(int emitter, string what) => throw new InvalidDataException($"VFX3 emitter {emitter}: {what}.");
    private static void Finite(float value) { if (!float.IsFinite(value)) throw new InvalidDataException("Nonfinite VFX3 value."); }
    private static void Finite(Vector2 v) { Finite(v.X); Finite(v.Y); }
    private static void Finite(Vector3 v) { Finite(v.X); Finite(v.Y); Finite(v.Z); }
    private static void Finite(Vector4 v) { Finite(v.X); Finite(v.Y); Finite(v.Z); Finite(v.W); }
    private static void Finite(Quaternion q) { Finite(q.X); Finite(q.Y); Finite(q.Z); Finite(q.W); }

    // Unity's defaults for an emitter the file says nothing about (a new Particle System's),
    // except the renderer's texture (none: the soft round particle) and the shape's axis (+Y).
    public const float UnsaidYieldLeast = 0.2f;
    public static readonly Vector2 UnsaidYieldAge = new(0.05f, 0.13f);

    public static VfxEmitter3D DefaultEmitter()
    {
        var e = new VfxEmitter3D
        {
            Modules = VfxModules3D.Emission | VfxModules3D.Shape | VfxModules3D.Renderer,
            Duration = 5f, Looping = 1, SimulationSpace = VfxSpace3D.Local, SimulationSpeed = 1f, MaxParticles = 1000,
            Rotation = Quaternion.Identity,
            ShapeType = VfxShapeType3D.Cone, Angle = 25f, Radius = 1f, RadiusThickness = 1f, Arc = 360f, Length = 5f, DonutRadius = 0.2f,
            ShapeRotation = Quaternion.Identity, ShapeScale = Vector3.One,
            Dampen = 1f, MultiplyByVelocity = 0,
            ColorSpeedRange = new(0, 1), SizeSpeedRange = new(0, 1), SheetSpeedRange = new(0, 1),
            NoiseDamping = 1, NoiseFrequency = 0.5f, NoiseOctaves = 1, NoiseOctaveMultiplier = 0.5f, NoiseOctaveScale = 2f,
            TilesX = 1, TilesY = 1, SheetFps = 30f, SheetCycles = 1f,
            TrailRatio = 1f, TrailMinVertexDistance = 0.2f, TrailDieWithParticles = 1, TrailSizeAffectsWidth = 1, TrailInheritParticleColor = 1,
            TrailTexture = -1,
            LengthScale = 2f, MaxParticleSize = 0.5f, Sides = 16, Texture = -1, Mesh = -1, YieldLeast = UnsaidYieldLeast, YieldAge = UnsaidYieldAge,
            MaxKillSpeed = 10000f, CollisionRadiusScale = 1f,
        };
        for (var i = 0; i < (int)VfxCurveId3D.Count; i++) e.Curves[i] = VfxCurve3D.Constant(0f);
        e.Curves[(int)VfxCurveId3D.StartLifetime] = VfxCurve3D.Constant(5f);
        e.Curves[(int)VfxCurveId3D.StartSpeed] = VfxCurve3D.Constant(5f);
        e.Curves[(int)VfxCurveId3D.StartSizeX] = VfxCurve3D.Constant(1f);
        e.Curves[(int)VfxCurveId3D.StartSizeY] = VfxCurve3D.Constant(1f);
        e.Curves[(int)VfxCurveId3D.StartSizeZ] = VfxCurve3D.Constant(1f);
        e.Curves[(int)VfxCurveId3D.RateOverTime] = VfxCurve3D.Constant(10f);
        e.Curves[(int)VfxCurveId3D.SpeedModifier] = VfxCurve3D.Constant(1f);
        e.Curves[(int)VfxCurveId3D.LimitSpeed] = VfxCurve3D.Constant(1f);
        e.Curves[(int)VfxCurveId3D.LimitX] = VfxCurve3D.Constant(1f);
        e.Curves[(int)VfxCurveId3D.LimitY] = VfxCurve3D.Constant(1f);
        e.Curves[(int)VfxCurveId3D.LimitZ] = VfxCurve3D.Constant(1f);
        e.Curves[(int)VfxCurveId3D.InheritMultiplier] = VfxCurve3D.Constant(1f);
        e.Curves[(int)VfxCurveId3D.SizeX] = VfxCurve3D.Constant(1f);
        e.Curves[(int)VfxCurveId3D.SizeY] = VfxCurve3D.Constant(1f);
        e.Curves[(int)VfxCurveId3D.SizeZ] = VfxCurve3D.Constant(1f);
        e.Curves[(int)VfxCurveId3D.SpeedSizeX] = VfxCurve3D.Constant(1f);
        e.Curves[(int)VfxCurveId3D.SpeedSizeY] = VfxCurve3D.Constant(1f);
        e.Curves[(int)VfxCurveId3D.SpeedSizeZ] = VfxCurve3D.Constant(1f);
        e.Curves[(int)VfxCurveId3D.AngularZ] = VfxCurve3D.Constant(45f);
        e.Curves[(int)VfxCurveId3D.NoiseStrengthX] = VfxCurve3D.Constant(1f);
        e.Curves[(int)VfxCurveId3D.NoiseStrengthY] = VfxCurve3D.Constant(1f);
        e.Curves[(int)VfxCurveId3D.NoiseStrengthZ] = VfxCurve3D.Constant(1f);
        e.Curves[(int)VfxCurveId3D.NoisePositionAmount] = VfxCurve3D.Constant(1f);
        e.Curves[(int)VfxCurveId3D.TrailLifetime] = VfxCurve3D.Constant(1f);
        e.Curves[(int)VfxCurveId3D.TrailWidth] = VfxCurve3D.Constant(1f);
        e.Curves[(int)VfxCurveId3D.CollisionBounce] = VfxCurve3D.Constant(1f);
        for (var i = 0; i < (int)VfxColorId3D.Count; i++) e.Colors[i] = VfxColor3D.Solid(Vector4.One);
        return e;
    }
}
