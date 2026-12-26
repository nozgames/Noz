//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The one table of what a `.vfx3d` emitter can say: each setting's place (the emitter's own
//  lines, "", or a module's block), its word (Unity's inspector label in camelCase, or its
//  scripting name where the label is not a word: startSize3D, shapeType), Unity's label, the
//  kind of value, what it is unsaid (Unity's default, as the file would write it), and how it
//  bakes into VfxEmitter3D. The reader, writer, baker, docs test and (phase 2) the inspector all
//  go through it; nothing else knows a setting's word.
//
//  Modules are Unity's, in its inspector's order. A module is in use by being written (Emission,
//  Shape and the Renderer are in use unless they say `enabled #false`).
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public enum Vfx3DKind { Curve, Color, Float, Int, Bool, Enum, Vector3, Vector2, Euler, Texture, Mesh }

public delegate void Vfx3DSetter(ref VfxEmitter3D emitter, Vfx3DValue value, Vfx3DBakeNames names);

public sealed class Vfx3DTerm
{
    public required string Place, Word, Label, Default;
    public required Vfx3DKind Kind;
    public VfxCurveId3D Curve;
    public VfxColorId3D Color;
    public string[] Options = [];
    public float Min = float.NegativeInfinity, Max = float.PositiveInfinity;
    public Vfx3DSetter? Set;
    public string Help = "";
}

public sealed record Vfx3DModule(string Word, string Label, VfxModules3D Flag, bool OnUnlessSaid, string Help);

// Texture and mesh names an effect refers to, numbered as they are first used.
public sealed class Vfx3DBakeNames
{
    public readonly List<string> Textures = [], Meshes = [];
    public int Texture(string name) => Index(Textures, name);
    public int Mesh(string name) => Index(Meshes, name);
    private static int Index(List<string> list, string name)
    {
        if (string.IsNullOrEmpty(name)) return -1;
        var i = list.IndexOf(name);
        if (i >= 0) return i;
        list.Add(name);
        return list.Count - 1;
    }
}

public static class Vfx3DVocabulary
{
    public const string Emitter = "";

    public const string Emission = "emission", Shape = "shape", Velocity = "velocityOverLifetime", Limit = "limitVelocityOverLifetime",
        Inherit = "inheritVelocity", Force = "forceOverLifetime", ColorLife = "colorOverLifetime", ColorSpeed = "colorBySpeed",
        SizeLife = "sizeOverLifetime", SizeSpeed = "sizeBySpeed", RotationLife = "rotationOverLifetime", Noise = "noise",
        Sheet = "textureSheetAnimation", Trails = "trails", SubEmitters = "subEmitters", Renderer = "renderer", Collision = "collision";

    public static readonly IReadOnlyList<Vfx3DModule> Modules =
    [
        new(Emission, "Emission", VfxModules3D.Emission, true, "how many particles are born: over time, over distance moved, and bursts"),
        new(Shape, "Shape", VfxModules3D.Shape, true, "where particles are born and which way they start moving (along +Y)"),
        new(Velocity, "Velocity over Lifetime", VfxModules3D.VelocityOverLifetime, false, "velocity added over the particle's life (not accumulated), orbits"),
        new(Limit, "Limit Velocity over Lifetime", VfxModules3D.LimitVelocityOverLifetime, false, "drag and a speed limit"),
        new(Inherit, "Inherit Velocity", VfxModules3D.InheritVelocity, false, "particles take the moving emitter's velocity"),
        new(Force, "Force over Lifetime", VfxModules3D.ForceOverLifetime, false, "acceleration (m/s²) over the particle's life"),
        new(ColorLife, "Color over Lifetime", VfxModules3D.ColorOverLifetime, false, "multiplies the start color over the particle's life"),
        new(ColorSpeed, "Color by Speed", VfxModules3D.ColorBySpeed, false, "multiplies the color by speed"),
        new(SizeLife, "Size over Lifetime", VfxModules3D.SizeOverLifetime, false, "multiplies the start size over the particle's life"),
        new(SizeSpeed, "Size by Speed", VfxModules3D.SizeBySpeed, false, "multiplies the size by speed"),
        new(RotationLife, "Rotation over Lifetime", VfxModules3D.RotationOverLifetime, false, "spin (degrees per second)"),
        new(Noise, "Noise", VfxModules3D.Noise, false, "turbulence: a scrolling noise field moves the particles"),
        new(Collision, "Collision", VfxModules3D.Collision, false, "particles bounce off planes or the level: bounce, dampen, lifetime loss"),
        new(Sheet, "Texture Sheet Animation", VfxModules3D.TextureSheetAnimation, false, "flipbooks: the texture as a grid of frames"),
        new(Trails, "Trails", VfxModules3D.Trails, false, "ribbons behind each particle, or one ribbon through all of them"),
        new(SubEmitters, "Sub Emitters", VfxModules3D.SubEmitters, false, "another emitter of the file started at each particle's birth or death"),
        new(Renderer, "Renderer", VfxModules3D.Renderer, true, "how particles are drawn: billboards, stretched, flat, meshes; texture and blend"),
    ];

    // Unity words this runtime does not do yet: a clear error instead of "unknown".
    public static readonly HashSet<string> NotYet = new(StringComparer.OrdinalIgnoreCase)
    {
        "triggers", "lights", "customData", "externalForces", "rotationBySpeed", "lifetimeByEmitterSpeed",
        "playOnAwake", "emitterVelocityMode", "autoRandomSeed", "randomSeed", "stopAction", "cullingMode", "ringBufferMode",
        "customSimulationSpace", "deltaTime", "gravitySource",
        "radiusMode", "radiusSpread", "radiusSpeed", "arcSpread", "arcSpeed", "boxThickness", "meshShapeType", "meshRenderer",
        "skinnedMeshRenderer", "sprite", "spriteRenderer", "alignToDirection",
        "quality", "remap",
        "mode2D", "collidesWith", "enableDynamicColliders", "maxCollisionShapes", "voxelSize", "sendCollisionMessages", "colliderForce",
        "multiplyColliderForceByCollisionAngle", "multiplyColliderForceByParticleSpeed", "multiplyColliderForceByParticleSize", "enableInteriorCollisions", "remapCurve", "remapY", "remapZ",
        "rowMode_meshIndex", "affectedUVChannels", "flipU", "flipV",
        "ribbonCount", "splitSubEmitterRibbons", "attachRibbonsToTransform", "textureScale", "generateLightingData", "shadowBias",
        "freeformStretching", "rotateWithStretch", "meshDistribution", "mesh1", "mesh2", "mesh3", "normalDirection", "flip", "allowRoll",
        "masking", "customVertexStreams", "vertexStreams", "castShadows", "receiveShadows", "sortingLayerId", "sortingOrder", "lightProbes",
        "colorMode", "tintColor", "emissionMap", "emissionColor", "cull", "renderQueue",
    };

    private static readonly string[] Spaces = ["local", "world"];

    public static readonly IReadOnlyList<Vfx3DTerm> Terms = Make();

    public static IEnumerable<Vfx3DTerm> Of(string place) => Terms.Where(t => t.Place == place);
    public static Vfx3DTerm? Term(string place, string word) => Terms.FirstOrDefault(t => t.Place == place && string.Equals(t.Word, word, StringComparison.OrdinalIgnoreCase));
    public static Vfx3DModule? Module(string word) => Modules.FirstOrDefault(m => string.Equals(m.Word, word, StringComparison.OrdinalIgnoreCase));

    private static List<Vfx3DTerm> Make()
    {
        var t = new List<Vfx3DTerm>();
        const string E = Emitter;

        // The emitter's own (Unity's main module: how it runs).
        t.Add(F(E, "duration", "Duration", "5", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.Duration = v.A, 0.001f, help: "seconds of one emission cycle"));
        t.Add(B(E, "looping", "Looping", "#true", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.Looping = (byte)(v.Bool ? 1 : 0), "start the cycle again at its end (until stopped)"));
        t.Add(B(E, "prewarm", "Prewarm", "#false", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.Prewarm = (byte)(v.Bool ? 1 : 0), "looping only: start as if one cycle had already run"));
        t.Add(C(E, "startDelay", "Start Delay", VfxCurveId3D.StartDelay, "0", 0f, "seconds before it starts emitting (constants only)"));
        t.Add(En(E, "simulationSpace", "Simulation Space", "local", ["local", "world"], (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.SimulationSpace = (VfxSpace3D)v.Index,
            "local: particles move with the effect; world: they stay where they were born"));
        t.Add(En(E, "scalingMode", "Scaling Mode", "shape", ["shape", "hierarchy"], (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.ScalingMode = (VfxScalingMode3D)v.Index,
            "what the effect's scale does: shape, spreads its particles; hierarchy, sizes them too"));
        t.Add(F(E, "simulationSpeed", "Simulation Speed", "1", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.SimulationSpeed = v.A, 0f, help: "time scale of this emitter"));
        t.Add(I(E, "maxParticles", "Max Particles", "1000", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.MaxParticles = (int)v.A, 0, Vfx3D.MaxParticlesPerEmitter, "alive at once per emitter run; births beyond are dropped"));
        t.Add(V3(E, "position", "Position", "0 0 0", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.Position = v.Vector, "where the emitter sits in the effect (Unity: its transform)"));
        t.Add(Eu(E, "rotation", "Rotation", "0 0 0", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.Rotation = VfxMath3D.Euler(v.Vector), "degrees x y z (Unity's order: z, x, y); shapes point along its +Y"));

        // The particle's start values.
        t.Add(En(E, "startAlong", "Start Along", "cycle", ["cycle", "order", "distance", "x", "y", "z"], (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.StartAlong = (VfxStartAlong3D)v.Index,
            "what the curves and gradients of the start values and of particleDelay run along, 0 to 1: the emitter's cycle; a particle's order in its burst; its distance from the shape's middle, 1 the farthest; an axis of the shape from end to end (NoZ's)"));
        t.Add(C(E, "particleDelay", "Particle Delay", VfxCurveId3D.ParticleDelay, "0", 0f, "seconds each particle waits, where it will be, before it is born (NoZ's)"));
        t.Add(C(E, "startLifetime", "Start Lifetime", VfxCurveId3D.StartLifetime, "5", 0f, "seconds a particle lives; curves run over the emitter's cycle (or `startAlong`)"));
        t.Add(C(E, "startSpeed", "Start Speed", VfxCurveId3D.StartSpeed, "5", help: "m/s along the shape's direction"));
        t.Add(B(E, "startSize3D", "3D Start Size", "#false", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.StartSize3D = (byte)(v.Bool ? 1 : 0), "separate startSize (x), startSizeY, startSizeZ"));
        t.Add(C(E, "startSize", "Start Size", VfxCurveId3D.StartSizeX, "1", 0f, "meters (x with startSize3D)"));
        t.Add(C(E, "startSizeY", "Start Size Y", VfxCurveId3D.StartSizeY, "1", 0f));
        t.Add(C(E, "startSizeZ", "Start Size Z", VfxCurveId3D.StartSizeZ, "1", 0f));
        t.Add(B(E, "startRotation3D", "3D Start Rotation", "#false", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.StartRotation3D = (byte)(v.Bool ? 1 : 0), "separate startRotationX, startRotationY, startRotation (z; mesh particles)"));
        t.Add(C(E, "startRotationX", "Start Rotation X", VfxCurveId3D.StartRotationX, "0", help: "degrees"));
        t.Add(C(E, "startRotationY", "Start Rotation Y", VfxCurveId3D.StartRotationY, "0", help: "degrees"));
        t.Add(C(E, "startRotation", "Start Rotation", VfxCurveId3D.StartRotationZ, "0", help: "degrees: a billboard's roll (z)"));
        t.Add(F(E, "flipRotation", "Flip Rotation", "0", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.FlipRotation = v.A, 0f, 1f, "share of particles whose rotation and spin go the other way"));
        t.Add(K(E, "startColor", "Start Color", VfxColorId3D.StartColor, "\"#FFFFFF\"", "rgba; values above 1 glow"));
        t.Add(C(E, "gravityModifier", "Gravity Modifier", VfxCurveId3D.GravityModifier, "0", help: "times 9.81 m/s² down (world -Y)"));

        // Emission (and its `burst` lines, read by Vfx3DSource).
        t.Add(C(Emission, "rateOverTime", "Rate over Time", VfxCurveId3D.RateOverTime, "10", 0f, "particles per second; curves run over the cycle"));
        t.Add(C(Emission, "rateOverDistance", "Rate over Distance", VfxCurveId3D.RateOverDistance, "0", 0f, "particles per meter the emitter moves"));

        // Shape.
        t.Add(En(Shape, "shapeType", "Shape", "cone", ["sphere", "hemisphere", "cone", "coneVolume", "box", "boxShell", "boxEdge", "circle", "edge", "rectangle", "donut"],
            (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.ShapeType = (VfxShapeType3D)v.Index, "the volume, surface or line particles are born on"));
        t.Add(F(Shape, "angle", "Angle", "25", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.Angle = v.A, 0f, 90f, "cone: degrees its sides open from +Y"));
        t.Add(F(Shape, "radius", "Radius", "1", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.Radius = v.A, 0f, help: "sphere, hemisphere, cone base, circle, donut ring; edge: half its length"));
        t.Add(F(Shape, "radiusThickness", "Radius Thickness", "1", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.RadiusThickness = v.A, 0f, 1f, "0: from the surface only, 1: the whole volume"));
        t.Add(F(Shape, "arc", "Arc", "360", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.Arc = v.A, 0f, 360f, "degrees of the circle used (cone, circle, donut)"));
        t.Add(En(Shape, "arcMode", "Arc Mode", "random", ["random", "burstSpread"], (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.ArcMode = (VfxArcMode3D)v.Index,
            "burstSpread: a burst's particles at even angles round the arc (cone, circle, donut), evenly over a sphere or hemisphere, along an edge; those of a rate are born anywhere"));
        t.Add(F(Shape, "arcJitter", "Arc Jitter", "0", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.ArcJitter = v.A, 0f, 1f, "burstSpread: how far off its even place each may be, 1 anywhere in its own share (NoZ's)"));
        t.Add(C(Shape, "arcStart", "Arc Start", VfxCurveId3D.ArcStart, "0", help: "burstSpread: degrees where a burst begins; `0 .. 360` turns every burst another way (NoZ's)"));
        t.Add(F(Shape, "length", "Length", "5", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.Length = v.A, 0f, help: "coneVolume: how far up the cone"));
        t.Add(F(Shape, "donutRadius", "Donut Radius", "0.2", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.DonutRadius = v.A, 0f, help: "donut: the tube's radius"));
        t.Add(V3(Shape, "position", "Position", "0 0 0", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.ShapePosition = v.Vector, "offset of the shape"));
        t.Add(Eu(Shape, "rotation", "Rotation", "0 0 0", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.ShapeRotation = VfxMath3D.Euler(v.Vector), "degrees x y z"));
        t.Add(V3(Shape, "scale", "Scale", "1 1 1", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.ShapeScale = v.Vector, "box, rectangle: its size (m); scales every shape"));
        t.Add(F(Shape, "randomizeDirection", "Randomize Direction", "0", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.RandomizeDirection = v.A, 0f, 1f, "blend toward a random direction"));
        t.Add(F(Shape, "spherizeDirection", "Spherize Direction", "0", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.SpherizeDirection = v.A, 0f, 1f, "blend toward outward from the center"));
        t.Add(F(Shape, "randomizePosition", "Randomize Position", "0", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.RandomizePosition = v.A, 0f, help: "meters of random offset"));
        t.Add(V2(Shape, "ground", "Ground", "0 0", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.Ground = v.Vector2,
            "above below: each particle is born on the ground straight under or over it, looked for from above to below (m) the effect's own height, its own height over the effect kept; none there: not born; `0 0` off (NoZ's)"));

        // Velocity over Lifetime.
        t.Add(C(Velocity, "linearX", "Linear X", VfxCurveId3D.LinearX, "0", help: "m/s"));
        t.Add(C(Velocity, "linearY", "Linear Y", VfxCurveId3D.LinearY, "0", help: "m/s"));
        t.Add(C(Velocity, "linearZ", "Linear Z", VfxCurveId3D.LinearZ, "0", help: "m/s"));
        t.Add(En(Velocity, "space", "Space", "local", Spaces, (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.VelocitySpace = (VfxSpace3D)v.Index, "axes of linear velocity"));
        t.Add(C(Velocity, "orbitalX", "Orbital X", VfxCurveId3D.OrbitalX, "0", help: "radians per second about the emitter's x axis"));
        t.Add(C(Velocity, "orbitalY", "Orbital Y", VfxCurveId3D.OrbitalY, "0", help: "radians per second about y"));
        t.Add(C(Velocity, "orbitalZ", "Orbital Z", VfxCurveId3D.OrbitalZ, "0", help: "radians per second about z"));
        t.Add(C(Velocity, "offsetX", "Offset X", VfxCurveId3D.OffsetX, "0", help: "orbit center offset (m)"));
        t.Add(C(Velocity, "offsetY", "Offset Y", VfxCurveId3D.OffsetY, "0"));
        t.Add(C(Velocity, "offsetZ", "Offset Z", VfxCurveId3D.OffsetZ, "0"));
        t.Add(C(Velocity, "radial", "Radial", VfxCurveId3D.Radial, "0", help: "m/s away from the orbit center"));
        t.Add(C(Velocity, "speedModifier", "Speed Modifier", VfxCurveId3D.SpeedModifier, "1", help: "multiplies the whole velocity"));

        // Limit Velocity over Lifetime.
        t.Add(B(Limit, "separateAxes", "Separate Axes", "#false", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.LimitSeparateAxes = (byte)(v.Bool ? 1 : 0), "limit each axis (limitX/Y/Z) instead of speed"));
        t.Add(C(Limit, "speed", "Speed", VfxCurveId3D.LimitSpeed, "1", 0f, "m/s"));
        t.Add(C(Limit, "limitX", "Speed X", VfxCurveId3D.LimitX, "1", 0f));
        t.Add(C(Limit, "limitY", "Speed Y", VfxCurveId3D.LimitY, "1", 0f));
        t.Add(C(Limit, "limitZ", "Speed Z", VfxCurveId3D.LimitZ, "1", 0f));
        t.Add(En(Limit, "space", "Space", "local", Spaces, (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.LimitSpace = (VfxSpace3D)v.Index, "axes of separate limits"));
        t.Add(F(Limit, "dampen", "Dampen", "1", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.Dampen = v.A, 0f, 1f, "share of the excess speed removed each 1/30 s"));
        t.Add(C(Limit, "drag", "Drag", VfxCurveId3D.Drag, "0", 0f, "linear drag (1/s)"));
        t.Add(B(Limit, "multiplyBySize", "Multiply by Size", "#false", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.MultiplyBySize = (byte)(v.Bool ? 1 : 0), "drag times size²"));
        t.Add(B(Limit, "multiplyByVelocity", "Multiply by Velocity", "#false", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.MultiplyByVelocity = (byte)(v.Bool ? 1 : 0), "drag times speed (quadratic drag)"));

        // Inherit Velocity.
        t.Add(En(Inherit, "mode", "Mode", "initial", ["initial", "current"], (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.InheritMode = (VfxInheritMode3D)v.Index,
            "initial: at birth; current: every frame (world space)"));
        t.Add(C(Inherit, "multiplier", "Multiplier", VfxCurveId3D.InheritMultiplier, "1"));

        // Force over Lifetime.
        t.Add(C(Force, "x", "X", VfxCurveId3D.ForceX, "0", help: "m/s²"));
        t.Add(C(Force, "y", "Y", VfxCurveId3D.ForceY, "0", help: "m/s²"));
        t.Add(C(Force, "z", "Z", VfxCurveId3D.ForceZ, "0", help: "m/s²"));
        t.Add(En(Force, "space", "Space", "local", Spaces, (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.ForceSpace = (VfxSpace3D)v.Index));
        t.Add(B(Force, "randomize", "Randomize", "#false", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.ForceRandomize = (byte)(v.Bool ? 1 : 0), "two-value forces pick anew every frame"));

        // Color.
        t.Add(K(ColorLife, "color", "Color", VfxColorId3D.ColorOverLifetime, "\"#FFFFFF\"", "times the start color"));
        t.Add(K(ColorSpeed, "color", "Color", VfxColorId3D.ColorBySpeed, "\"#FFFFFF\"", "over the speed range"));
        t.Add(V2(ColorSpeed, "speedRange", "Speed Range", "0 1", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.ColorSpeedRange = v.Vector2, "m/s mapped to 0..1"));

        // Size.
        t.Add(B(SizeLife, "separateAxes", "Separate Axes", "#false", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.SizeSeparateAxes = (byte)(v.Bool ? 1 : 0)));
        t.Add(C(SizeLife, "size", "Size", VfxCurveId3D.SizeX, "1", 0f, "times the start size (x with separateAxes)"));
        t.Add(C(SizeLife, "y", "Size Y", VfxCurveId3D.SizeY, "1", 0f));
        t.Add(C(SizeLife, "z", "Size Z", VfxCurveId3D.SizeZ, "1", 0f));
        t.Add(B(SizeSpeed, "separateAxes", "Separate Axes", "#false", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.SpeedSizeSeparateAxes = (byte)(v.Bool ? 1 : 0)));
        t.Add(C(SizeSpeed, "size", "Size", VfxCurveId3D.SpeedSizeX, "1", 0f));
        t.Add(C(SizeSpeed, "y", "Size Y", VfxCurveId3D.SpeedSizeY, "1", 0f));
        t.Add(C(SizeSpeed, "z", "Size Z", VfxCurveId3D.SpeedSizeZ, "1", 0f));
        t.Add(V2(SizeSpeed, "speedRange", "Speed Range", "0 1", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.SizeSpeedRange = v.Vector2, "m/s mapped to 0..1"));

        // Rotation over Lifetime.
        t.Add(B(RotationLife, "separateAxes", "Separate Axes", "#false", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.RotationSeparateAxes = (byte)(v.Bool ? 1 : 0)));
        t.Add(C(RotationLife, "x", "Angular Velocity X", VfxCurveId3D.AngularX, "0", help: "degrees per second"));
        t.Add(C(RotationLife, "y", "Angular Velocity Y", VfxCurveId3D.AngularY, "0", help: "degrees per second"));
        t.Add(C(RotationLife, "angularVelocity", "Angular Velocity", VfxCurveId3D.AngularZ, "45", help: "degrees per second (z: a billboard's roll)"));

        // Noise.
        t.Add(B(Noise, "separateAxes", "Separate Axes", "#false", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.NoiseSeparateAxes = (byte)(v.Bool ? 1 : 0)));
        t.Add(C(Noise, "strength", "Strength", VfxCurveId3D.NoiseStrengthX, "1", help: "m/s of displacement over the particle's life (x with separateAxes)"));
        t.Add(C(Noise, "strengthY", "Strength Y", VfxCurveId3D.NoiseStrengthY, "1"));
        t.Add(C(Noise, "strengthZ", "Strength Z", VfxCurveId3D.NoiseStrengthZ, "1"));
        t.Add(F(Noise, "frequency", "Frequency", "0.5", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.NoiseFrequency = v.A, 0.0001f, help: "cells per meter: higher is finer"));
        t.Add(C(Noise, "scrollSpeed", "Scroll Speed", VfxCurveId3D.NoiseScrollSpeed, "0", help: "how fast the field changes"));
        t.Add(B(Noise, "damping", "Damping", "#true", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.NoiseDamping = (byte)(v.Bool ? 1 : 0), "strength divided by frequency"));
        t.Add(I(Noise, "octaves", "Octaves", "1", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.NoiseOctaves = (int)v.A, 1, 4));
        t.Add(F(Noise, "octaveMultiplier", "Octave Multiplier", "0.5", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.NoiseOctaveMultiplier = v.A, 0f, 1f));
        t.Add(F(Noise, "octaveScale", "Octave Scale", "2", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.NoiseOctaveScale = v.A, 1f, 4f));
        t.Add(C(Noise, "positionAmount", "Position Amount", VfxCurveId3D.NoisePositionAmount, "1"));
        t.Add(C(Noise, "rotationAmount", "Rotation Amount", VfxCurveId3D.NoiseRotationAmount, "0", help: "noise on the roll (x 90 degrees per second)"));
        t.Add(C(Noise, "sizeAmount", "Size Amount", VfxCurveId3D.NoiseSizeAmount, "0", help: "noise on the size"));

        // Collision (and its `plane` lines, read by Vfx3DSource).
        t.Add(En(Collision, "type", "Type", "planes", ["planes", "world"], (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.CollisionType = (VfxCollisionType3D)v.Index,
            "planes: the `plane` lines (in the effect's space); world: the level (the game's collision; the editor's floor and wall)"));
        t.Add(C(Collision, "dampen", "Dampen", VfxCurveId3D.CollisionDampen, "0", 0f, "share of the speed lost at each collision (0..1)"));
        t.Add(C(Collision, "bounce", "Bounce", VfxCurveId3D.CollisionBounce, "1", 0f, "share of the speed into the surface that comes back out of it"));
        t.Add(C(Collision, "lifetimeLoss", "Lifetime Loss", VfxCurveId3D.CollisionLifetimeLoss, "0", 0f, "share of its lifetime a particle loses at each collision"));
        t.Add(F(Collision, "minKillSpeed", "Min Kill Speed", "0", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.MinKillSpeed = v.A, 0f, help: "m/s: slower after a collision, it dies"));
        t.Add(F(Collision, "maxKillSpeed", "Max Kill Speed", "10000", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.MaxKillSpeed = v.A, 0f, help: "m/s: faster after a collision, it dies"));
        t.Add(F(Collision, "radiusScale", "Radius Scale", "1", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.CollisionRadiusScale = v.A, 0f, help: "the collision sphere: half the particle's size times this"));
        t.Add(En(Collision, "collisionQuality", "Collision Quality", "high", ["high", "medium", "low"], (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.CollisionQuality = (VfxCollisionQuality3D)v.Index,
            "world: each particle looks ahead every step (high), every 1/30 s (medium) or every 0.1 s (low)"));

        // Texture Sheet Animation (grid mode).
        t.Add(En(Sheet, "mode", "Mode", "grid", ["grid"], (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => { }, "grid (sprites mode is not supported)"));
        t.Add(I(Sheet, "numTilesX", "Tiles X", "1", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.TilesX = (int)v.A, 1, 64, "columns"));
        t.Add(I(Sheet, "numTilesY", "Tiles Y", "1", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.TilesY = (int)v.A, 1, 64, "rows"));
        t.Add(En(Sheet, "animation", "Animation", "wholeSheet", ["wholeSheet", "singleRow"], (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.SheetAnimation = (VfxSheetAnimation3D)v.Index));
        t.Add(En(Sheet, "rowMode", "Row Mode", "custom", ["custom", "random"], (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.SheetRandomRow = (byte)v.Index, "singleRow: `row`, or a random row per particle"));
        t.Add(I(Sheet, "row", "Row", "0", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.SheetRow = (int)v.A, 0, 63));
        t.Add(En(Sheet, "timeMode", "Time Mode", "lifetime", ["lifetime", "speed", "fps"], (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.SheetTimeMode = (VfxSheetTimeMode3D)v.Index));
        t.Add(C(Sheet, "frameOverTime", "Frame over Time", VfxCurveId3D.FrameOverTime, "curve { key 0 0; key 1 1 }", 0f, "0..1 across the frames, over the life (or speed range)"));
        t.Add(V2(Sheet, "speedRange", "Speed Range", "0 1", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.SheetSpeedRange = v.Vector2, "timeMode speed: m/s mapped to 0..1"));
        t.Add(F(Sheet, "fps", "FPS", "30", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.SheetFps = v.A, 0f, help: "timeMode fps: frames per second"));
        t.Add(C(Sheet, "startFrame", "Start Frame", VfxCurveId3D.StartFrame, "0", 0f, "frames added (a random range picks a frame per particle)"));
        t.Add(F(Sheet, "cycles", "Cycles", "1", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.SheetCycles = v.A, 0f, help: "times through the frames over a life"));

        // Trails.
        t.Add(En(Trails, "mode", "Mode", "particles", ["particles", "ribbon"], (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.TrailMode = (VfxTrailMode3D)v.Index,
            "particles: a trail behind each; ribbon: one ribbon through the particles, youngest first"));
        t.Add(F(Trails, "ratio", "Ratio", "1", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.TrailRatio = v.A, 0f, 1f, "share of particles with a trail"));
        t.Add(C(Trails, "lifetime", "Lifetime", VfxCurveId3D.TrailLifetime, "1", 0f, "a point lives this share of its particle's lifetime"));
        t.Add(F(Trails, "minimumVertexDistance", "Minimum Vertex Distance", "0.2", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.TrailMinVertexDistance = v.A, 0.001f,
            help: $"meters between points (at most {VfxWorld3D.MaxTrailPoints} points a trail)"));
        t.Add(B(Trails, "worldSpace", "World Space", "#false", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.TrailWorldSpace = (byte)(v.Bool ? 1 : 0), "local simulation: points stay in the world"));
        t.Add(B(Trails, "dieWithParticles", "Die With Particles", "#true", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.TrailDieWithParticles = (byte)(v.Bool ? 1 : 0), "#false: a trail fades out after its particle dies"));
        t.Add(En(Trails, "textureMode", "Texture Mode", "stretch", ["stretch", "tile"], (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.TrailTextureMode = (VfxTrailTextureMode3D)v.Index,
            "stretch: the texture once along the trail; tile: once per meter"));
        t.Add(B(Trails, "sizeAffectsWidth", "Size affects Width", "#true", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.TrailSizeAffectsWidth = (byte)(v.Bool ? 1 : 0)));
        t.Add(B(Trails, "sizeAffectsLifetime", "Size affects Lifetime", "#false", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.TrailSizeAffectsLifetime = (byte)(v.Bool ? 1 : 0)));
        t.Add(B(Trails, "inheritParticleColor", "Inherit Particle Color", "#true", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.TrailInheritParticleColor = (byte)(v.Bool ? 1 : 0)));
        t.Add(K(Trails, "colorOverLifetime", "Color over Lifetime", VfxColorId3D.TrailColorOverLifetime, "\"#FFFFFF\"", "over the trail (0 at the particle, 1 the oldest point)"));
        t.Add(C(Trails, "widthOverTrail", "Width over Trail", VfxCurveId3D.TrailWidth, "1", 0f, "meters (times size), 0 at the particle, 1 at the tail"));
        t.Add(K(Trails, "colorOverTrail", "Color over Trail", VfxColorId3D.TrailColorOverTrail, "\"#FFFFFF\"", "0 at the particle, 1 at the tail"));
        t.Add(Tx(Trails, "texture", "Texture", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames n) => e.TrailTexture = n.Texture(v.Text), "a texture asset; unsaid: soft across the width, or `flat`"));
        t.Add(B(Trails, "flat", "Flat", "#false", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.TrailFlat = (byte)(v.Bool ? 1 : 0), "without a texture: one colour to a hard edge (NoZ's)"));
        t.Add(En(Trails, "blend", "Blend", "alpha", ["alpha", "additive", "premultiply"], (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.TrailBlend = (VfxBlend3D)v.Index));

        // Renderer.
        t.Add(En(Renderer, "renderMode", "Render Mode", "billboard", ["billboard", "stretchedBillboard", "horizontalBillboard", "verticalBillboard", "mesh", "none"],
            (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.RenderMode = (VfxRenderMode3D)v.Index, "none: only trails"));
        t.Add(F(Renderer, "velocityScale", "Speed Scale", "0", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.VelocityScale = v.A, help: "stretched: extra length per m/s"));
        t.Add(F(Renderer, "lengthScale", "Length Scale", "2", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.LengthScale = v.A, help: "stretched: length in sizes"));
        t.Add(Ms(Renderer, "mesh", "Mesh", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames n) => e.Mesh = n.Mesh(v.Text), "renderMode mesh: a Mesh asset"));
        t.Add(En(Renderer, "sortMode", "Sort Mode", "none", ["none", "distance", "oldestInFront", "youngestInFront"], (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.SortMode = (VfxSortMode3D)v.Index,
            "none: in birth order (newest on top)"));
        t.Add(F(Renderer, "sortingFudge", "Sorting Fudge", "0", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.SortingFudge = v.A, help: "lower draws later (on top of other emitters)"));
        t.Add(F(Renderer, "minParticleSize", "Min Particle Size", "0", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.MinParticleSize = v.A, 0f, help: "share of the screen height"));
        t.Add(F(Renderer, "maxParticleSize", "Max Particle Size", "0.5", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.MaxParticleSize = v.A, 0f, help: "share of the screen height"));
        t.Add(F(Renderer, "maxMeshSize", "Max Mesh Size", "0", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.MaxMeshSize = v.A, 0f,
            help: "renderMode mesh, which maxParticleSize leaves alone: its largest size, corner to corner, as a share of the screen height; 0: any (NoZ's)"));
        t.Add(En(Renderer, "renderAlignment", "Render Alignment", "view", ["view", "world", "local", "facing", "velocity"], (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.Alignment = (VfxAlignment3D)v.Index,
            "billboards: face the view plane, world axes, the emitter's axes, the camera position, or along velocity"));
        t.Add(V3(Renderer, "pivot", "Pivot", "0 0 0", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.Pivot = v.Vector, "offset in particle sizes"));
        t.Add(Tx(Renderer, "texture", "Texture", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames n) => e.Texture = n.Texture(v.Text), "a texture asset; unsaid: Unity's soft round particle, or the `silhouette`"));
        t.Add(En(Renderer, "silhouette", "Silhouette", "soft", ["soft", "diamond", "octagon", "chip", "cross", "round"], (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.Silhouette = (VfxSilhouette3D)v.Index,
            "without a texture: a vector shape in the particle's one colour, its edge a pixel wide at any size; an octagon and a chip (a rough bit) are cut differently for each, a round one is even, with `sides` (NoZ's)"));
        t.Add(I(Renderer, "sides", "Sides", "16", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.Sides = (byte)v.A, Vfx3D.MinSides, Vfx3D.MaxSides, "silhouette round: how many, all alike, one flat at the top; 8 an even octagon, 32 and more a circle to the eye (NoZ's)"));
        t.Add(C(Renderer, "hollow", "Hollow", VfxCurveId3D.Hollow, "0", 0f, "share of the silhouette gone from its middle, over the life: 0 whole, 0.8 a ring, 1 nothing (NoZ's)"));
        t.Add(En(Renderer, "blend", "Blend", "alpha", ["alpha", "additive", "premultiply"], (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.Blend = (VfxBlend3D)v.Index));
        t.Add(B(Renderer, "lit", "Lit", "mesh: #true, else #false", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.Lit = (byte)(v.Bool ? 1 : 0),
            "lit by the level's sun, ambient and point lights (NoZ's, not Unity's)"));
        t.Add(B(Renderer, "tinted", "Tinted", "#true", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.OwnColor = (byte)(v.Bool ? 0 : 1),
            "#false: keeps its own colours whatever tint the effect is played in (NoZ's)"));
        t.Add(B(Renderer, "yields", "Yields", "#false", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.Yields = (byte)(v.Bool ? 1 : 0),
            "smoke: a particle in front of what the game keeps clear shrinks out of its way (NoZ's)"));
        t.Add(F(Renderer, "yieldLeast", "Yield Least", "0.2", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.YieldLeast = v.A, 0f, 1f,
            "yields: the least share of its size a particle keeps; 0 for a trail that must never cover what it follows (NoZ's)"));
        t.Add(V2(Renderer, "yieldAge", "Yield Age", "0.05 0.13", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.YieldAge = v.Vector2,
            "yields: from to, seconds of its age: whole until from, giving way fully by to; 0 0: at once (NoZ's)"));
        t.Add(B(Renderer, "yieldCorners", "Yield Corners", "#false", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.YieldCorners = (byte)(v.Bool ? 1 : 0),
            "yields, renderMode mesh: makes room up to the corners of the mesh's bounds, as it is turned and scaled; #false: half its size (NoZ's)"));
        t.Add(V2(Renderer, "cameraFade", "Camera Fade", "0 0", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.CameraFade = v.Vector2,
            "near far: invisible nearer than near (m), solid beyond far; a silhouette shrinks there and is never half seen (NoZ's)"));
        t.Add(V2(Renderer, "softParticles", "Soft Particles", "0 0", (ref VfxEmitter3D e, Vfx3DValue v, Vfx3DBakeNames _) => e.SoftParticles = v.Vector2,
            "near far: gone within near (m) of the surface behind, whole from far on (Unity's material Soft Particles); 0 0: off"));
        return t;
    }

    private static Vfx3DTerm C(string place, string word, string label, VfxCurveId3D curve, string def, float min = float.NegativeInfinity, string help = "") =>
        new() { Place = place, Word = word, Label = label, Kind = Vfx3DKind.Curve, Curve = curve, Default = def, Min = min, Help = help };
    private static Vfx3DTerm K(string place, string word, string label, VfxColorId3D color, string def, string help = "") =>
        new() { Place = place, Word = word, Label = label, Kind = Vfx3DKind.Color, Color = color, Default = def, Help = help };
    private static Vfx3DTerm F(string place, string word, string label, string def, Vfx3DSetter set, float min = float.NegativeInfinity, float max = float.PositiveInfinity, string help = "") =>
        new() { Place = place, Word = word, Label = label, Kind = Vfx3DKind.Float, Default = def, Set = set, Min = min, Max = max, Help = help };
    private static Vfx3DTerm I(string place, string word, string label, string def, Vfx3DSetter set, float min, float max, string help = "") =>
        new() { Place = place, Word = word, Label = label, Kind = Vfx3DKind.Int, Default = def, Set = set, Min = min, Max = max, Help = help };
    private static Vfx3DTerm B(string place, string word, string label, string def, Vfx3DSetter set, string help = "") =>
        new() { Place = place, Word = word, Label = label, Kind = Vfx3DKind.Bool, Default = def, Set = set, Help = help };
    private static Vfx3DTerm En(string place, string word, string label, string def, string[] options, Vfx3DSetter set, string help = "") =>
        new() { Place = place, Word = word, Label = label, Kind = Vfx3DKind.Enum, Default = def, Options = options, Set = set, Help = help };
    private static Vfx3DTerm V3(string place, string word, string label, string def, Vfx3DSetter set, string help = "") =>
        new() { Place = place, Word = word, Label = label, Kind = Vfx3DKind.Vector3, Default = def, Set = set, Help = help };
    private static Vfx3DTerm Eu(string place, string word, string label, string def, Vfx3DSetter set, string help = "") =>
        new() { Place = place, Word = word, Label = label, Kind = Vfx3DKind.Euler, Default = def, Set = set, Help = help };
    private static Vfx3DTerm V2(string place, string word, string label, string def, Vfx3DSetter set, string help = "") =>
        new() { Place = place, Word = word, Label = label, Kind = Vfx3DKind.Vector2, Default = def, Set = set, Help = help };
    private static Vfx3DTerm Tx(string place, string word, string label, Vfx3DSetter set, string help = "") =>
        new() { Place = place, Word = word, Label = label, Kind = Vfx3DKind.Texture, Default = "none", Set = set, Help = help };
    private static Vfx3DTerm Ms(string place, string word, string label, Vfx3DSetter set, string help = "") =>
        new() { Place = place, Word = word, Label = label, Kind = Vfx3DKind.Mesh, Default = "none", Set = set, Help = help };
}
