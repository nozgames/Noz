//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The frame's atmosphere for the lit3d shaders: the `environment` constant buffer that
//  lighting3d.hlsli declares (sun, hemisphere ambient, fog, sky colors, color grade, the camera
//  and the light clusters' parameters). A client sets a level's LevelEnvironment once at load
//  (Set; Clear for the default look) and calls Update once a frame with the world camera,
//  before its lit draws: that builds and uploads the lights (Lights3D) and sets the constants.
//
//  Without an environment the constants say so and every lit shader draws exactly as it did
//  before environments existed (its own per-draw light and ambient), plus any point lights.
//  With one, the shaders take sun and ambient from here and add the per-draw light and ambient
//  on top (Shapes3D.Lighting: zero for the world, a fill light for a view model), then fog and
//  grade. The sky (Sky3D) uses the same constants. Update also fits the sun's shadow cascades
//  (Shadows3D.Prepare) and puts them in the constants.
//

using System.Numerics;
using System.Runtime.InteropServices;

namespace NoZ;

// Mirrors `cbuffer environment` in lighting3d.hlsli.
[StructLayout(LayoutKind.Sequential)]
public struct Environment3DConstants
{
    public Vector4 SunDirection;    // xyz: direction the sun's light travels; w: 1 = environment active
    public Vector4 SunColor;        // rgb: color * intensity; w: 1 = fog on
    public Vector4 AmbientUp;       // rgb; w: sky zenith curve exponent
    public Vector4 AmbientDown;     // rgb; w: cos of the sun disc's angular radius
    public Vector4 SkyZenith;       // rgb; w: sun glow strength
    public Vector4 SkyHorizon;      // rgb; w: saturation
    public Vector4 SkyGround;       // rgb; w: fog sun scatter
    public Vector4 FogColor;        // rgb; w: distance fog density (1/m)
    public Vector4 Fog;             // x: fog start (m), y: height fog density, z: height fog base (y), w: height falloff
    public Vector4 Grade;           // rgb: tint * exposure; w: 1 = sky on
    public Vector4 Camera;          // xyz: camera position; w: time (s)
    public Vector4 Clusters;        // x: tiles x, y: tiles y, z: slices, w: visible light count
    public Vector4 ClusterDepth;    // x: cluster near (m), y: slice scale, z: max lights shaded per pixel, w: grade contrast
    public Matrix4x4 ViewProjection;
    public Vector4 CloudColor;      // rgb: sunlit cloud color; w: coverage (0 = no clouds)
    public Vector4 CloudShade;      // rgb: shaded cloud color; w: cloud scale
    // Sun shadows (Shadows3D): world -> each cascade's light clip space.
    public Matrix4x4 ShadowMatrix0;
    public Matrix4x4 ShadowMatrix1;
    public Matrix4x4 ShadowMatrix2;
    public Matrix4x4 ShadowMatrix3;
    public Vector4 Shadow;          // x: strength (0 = no shadows), y: shadow distance (view depth, m), z: cascade blend band (fraction of a cascade's depth span), w: cascade resolution (texels)
    public Vector4 ShadowSplits;    // far view depth of cascades 0..3 (m)
    public Vector4 ShadowCascade0;  // x: texel size (m), y: depth range (m), z: normal offset (m), w: constant depth bias (depth units)
    public Vector4 ShadowCascade1;
    public Vector4 ShadowCascade2;
    public Vector4 ShadowCascade3;
    public Vector4 ShadowFilter;    // x: smallest penumbra (m), y: largest (m), z: penumbra per meter from blocker to receiver, w: 1 / atlas width (texels)
    // Where each cascade, or each tile of the fixed map (Shadows3D.Static.cs), lies in the atlas.
    public Vector4 ShadowTile0;     // x, y: its first texel, z: texels a side, w: 1 / atlas height
    public Vector4 ShadowTile1;
    public Vector4 ShadowTile2;
    public Vector4 ShadowTile3;
    public Vector4 ShadowStatic;    // x: 1 = the fixed map, its static and live atlases (0: cascades), y: texels a pixel covers before the coarser tile, z: smallest filter half width (texels; the cascades too), w: width of the blend at a tile's edge (texels)
    public ShadowLiveMask ShadowLiveFocus;  // the cells of tiles 0 and 1 where the live map holds anything
    public ShadowLiveMask ShadowLiveScene;  // and those of tile 2
    public Vector4 ShadowSkin;      // x: how far toward the sun a character's draw looks its shadow up (m, Shadows3D.OwnSkin), yzw: free
    // Look (LevelEnvironment's look fields):
    public Vector4 ShadeTone;       // rgb: shadow tone (split-tone target); w: shade desaturation
    public Vector4 Tone;            // x: split-tone amount, y: share of a level lamp's colour cast characters lose (CharacterLampNeutral), z: tonemap knee, w: 1 = hue-preserving tonemap
    public Vector4 SkyLook;         // x: sky mid desaturation, y: sun disc tint, z: share of the ambient's and the sun's colour cast that models lose (ModelNeutral), w: how much of the pale band over the horizon is left out (SkyDeep)
    // The rim on characters and held weapons (Environment3D.Rim*): zero = off.
    public Vector4 Rim;             // x: rim strength (0 = off), y: rim width (fresnel), z: rim floor (away from the backlight), w: unused
    // Screen-space occlusion from what moves (Ssao3D).
    public Vector4 Ssao;            // x: 1 = Ssao3D this frame (lighting3d.hlsli env_ssao), y, z: GridAcross, GridUp, w: unused
    // Characters in sun shadow (Environment3D.ShadeForm*): zero = off.
    public Vector4 ShadeForm;       // x: shade light strength, y: its lift toward straight up, z: warmth, w: reach (m) when a draw gives none
    // The sun in the air (SunShafts3D): zero = off.
    public Vector4 Shafts;          // rgb: their light; w: how far they reach (m)
    public Vector4 ShaftsLook;      // x: haze a metre of sun, y: metres of shade before a sunny stretch that show half of it, z: how much they gather toward the sun, w: what that is where the view turns away from it (none from there)
    public Vector4 SkyLow;          // rgb: the last light low in the sky; w: where, radians
    public Vector4 SkyLowLook;      // x: how high it reaches, y: how much of it falls on the level above Shapes3D.LevelUpper, z: 1 = grain on the sky (SkyGrain)
    // The palette's materials (Materials3D): zero = off, every draw as without them.
    public Vector4 MaterialOn;      // x: the sun's and the lamps' shine (0 off), yz: free, w: 1 = facets drawn as ids (Materials3D.Facets)
    public Vector4 MaterialShape;   // x: highlight power at tight 0, y: at tight 1, z: columns of the palette's gradients, w: its rows
    public MaterialSlots Materials; // a slot's material packed (Materials3D.MaxSlots)
}

public static class Environment3D
{
    public const string UniformName = "environment";

    private static LevelEnvironment _environment;
    private static Environment3DConstants _constants;

    public static bool Active => _environment.Enabled;
    public static ref readonly LevelEnvironment Current => ref _environment;
    public static ref readonly Environment3DConstants Constants => ref _constants;

    // Toggles for comparisons (diagnostics / cheats): fog, sky, and the whole environment.
    public static bool FogEnabled { get; set; } = true;
    public static bool SkyEnabled { get; set; } = true;
    public static bool Enabled { get; set; } = true;
    // A game's momentary grade on top of the level's (a hit or dodge flick): multiplies the
    // environment's saturation and exposure; 1 = as authored. Set every frame by whoever uses it.
    public static float SaturationScale { get; set; } = 1f;
    public static float ExposureScale { get; set; } = 1f;

    // The rim on draws that ask for it (Shapes3D.Rim: characters and held weapons;
    // lighting3d.hlsli env_rim_light): light wrapping round the silhouette, continuous (no band).
    // Where the surface grazes the view (fresnel from 1 - RimWidth to 1) the pixel moves
    // toward its fully sunlit colour (never added on top, so it never reads as gloss), by
    // RimStrength times the backlight (1 when the camera looks into the sun, RimFloor looking
    // away from it).
    public static bool Rim { get; set; } = true;
    public static float RimWidth { get; set; } = DefaultRimWidth;
    public static float RimStrength { get; set; } = DefaultRimStrength;
    public static float RimFloor { get; set; } = DefaultRimFloor;
    // How far the pale edge of a draw with Shapes3D.Rim above 1 goes from its lit colour toward white.
    public static float RimPale { get; set; } = DefaultRimPale;
    // Characters in the sun's shadow (lighting3d.hlsli env_surface_shade_ao): a character's draw
    // (Shapes3D.Rim > 0) tests the sun's shadow map ShadeReach metres toward the sun from each
    // pixel (Shapes3D.ShadeReach per draw, else ShadeFormReach): past its own body, so only a
    // shadow from something else counts. Where it stands in shadow its form comes from a second,
    // softer light: from the sun's side lifted ShadeFormLift toward straight up, in the sky's
    // ambient colour warmed ShadeFormWarmth toward the sun's, ShadeFormStrength of it,
    // continuous like the sun. Without it a character in shade has the ambient alone and looks
    // flat (the README's "Characters in shade").
    public static bool ShadeForm { get; set; } = true;
    public static float ShadeFormStrength { get; set; } = DefaultShadeFormStrength;
    public static float ShadeFormLift { get; set; } = DefaultShadeFormLift;
    public static float ShadeFormWarmth { get; set; } = DefaultShadeFormWarmth;
    public static float ShadeFormReach { get; set; } = DefaultShadeFormReach;
    public const float DefaultShadeFormStrength = 0.45f;
    public const float DefaultShadeFormLift = 0.35f;
    public const float DefaultShadeFormWarmth = 0.35f;
    public const float DefaultShadeFormReach = 1.2f;
    public const float DefaultRimWidth = 0.12f;
    public const float DefaultRimStrength = 1f;
    public const float DefaultRimFloor = 0.25f;
    public const float DefaultRimPale = 0.4f;

    // A level's lamp on a character (a draw with Shapes3D.Rim > 0; lighting3d.hlsli point_lights)
    // loses this share of its colour cast, its luminance kept, as the baked light does on them
    // (BakedLight3D.CharacterNeutral): a warm sconce on green skin otherwise turns it lime, where
    // the same lamp on warm stone only reads as warm light. A frame's own lights (a muzzle
    // flash, fire, a spell) keep their colour.
    public static float CharacterLampNeutral { get; set; } = DefaultCharacterLampNeutral;
    public const float DefaultCharacterLampNeutral = 0.8f;

    // The ambient's and the sun's colour on a model (lit3d_textured, lit3d_skinned: whoever plays and what they
    // throw) loses this share of its cast, down to the mean of its channels: a place can be lit violet without its players
    // changing colour. 0: they take the light's colour as everything does.
    public static float ModelNeutral { get; set; } = DefaultModelNeutral;
    public const float DefaultModelNeutral = 0f;

    // The strong lines of a grey box's grid (a level's `grid` without a `grid_major`; lighting3d.hlsli env_grid): one each so
    // many metres across and so many up, the cell and the storey a game's pieces are built to.
    public static float GridAcross { get; set; } = DefaultGridAcross;
    public static float GridUp { get; set; } = DefaultGridUp;
    public const float DefaultGridAcross = 4f;
    public const float DefaultGridUp = 3f;

    // Half a step of grain on the sky, so that a dark gradient has no bands.
    public static bool SkyGrain { get; set; }

    // True when the sky should be drawn this frame.
    public static bool DrawsSky => Enabled && _environment.Enabled && SkyEnabled;
    public static bool IsActive => Enabled && _environment.Enabled;

    public static void Set(in LevelEnvironment environment) => _environment = environment;
    public static void Clear() => _environment = default;

    // Once a frame, before lit draws: lights for this camera, then the constants. view and
    // projection: System.Numerics row-vector matrices of the world camera.
    public static void Update(in Matrix4x4 view, in Matrix4x4 projection, in Vector3 cameraPosition, float time)
    {
        Lights3D.Build(view, projection, time);
        Lights3D.Upload();
        Shadows3D.Prepare(_environment, IsActive, view, projection, cameraPosition);
        Build(view, projection, cameraPosition, time, out _constants);
        Shadows3D.WriteConstants(ref _constants);
        SunShafts3D.Prepare(_environment, IsActive, ref _constants);
        Graphics.SetUniform(UniformName, _constants);
        CapsuleShadows3D.Upload(view, projection, cameraPosition, IsActive);
    }

    // After the frame's shadow casters are known (Shadows3D.Render): the frame's constants again
    // with what only then is known. Draws read what is set last.
    internal static void UpdateShadowConstants()
    {
        Shadows3D.WriteConstants(ref _constants);
        Graphics.SetUniform(UniformName, _constants);
    }

    // For lit draws of their own inside a render texture pass (a UI scene's model preview):
    // no level environment (each draw's own light and ambient, Shapes3D.Lighting), no point
    // lights, no sun shadows, no fog or grade, for the draws recorded until the pass ends
    // (Graphics.OverrideUniform), while the world keeps the frame's environment.
    public static void Isolate(in Matrix4x4 view, in Matrix4x4 projection, in Vector3 cameraPosition)
    {
        var c = default(Environment3DConstants);
        c.Camera = new Vector4(cameraPosition, 0f);
        WriteGrid(ref c);
        c.ClusterDepth = new Vector4(0f, 0f, 0f, 1f);
        c.ViewProjection = view * projection;
        Graphics.OverrideUniform(UniformName, c);
    }

    private static void WriteGrid(ref Environment3DConstants c) =>
        (c.Ssao.Y, c.Ssao.Z) = (MathF.Max(GridAcross, 0.01f), MathF.Max(GridUp, 0.01f));

    public static void Build(in Matrix4x4 view, in Matrix4x4 projection, in Vector3 cameraPosition, float time, out Environment3DConstants c) =>
        Build(_environment, view, projection, cameraPosition, time, out c);

    // The constants of any environment (not the frame's): an editor preview that lights its own
    // scene like a level does, with Graphics.OverrideUniform.
    public static void Build(in LevelEnvironment e, in Matrix4x4 view, in Matrix4x4 projection, in Vector3 cameraPosition, float time, out Environment3DConstants c)
    {
        var active = Enabled && e.Enabled;
        c = default;
        if (active)
        {
            var sun = e.SunDirection.LengthSquared() > 1e-8f ? Vector3.Normalize(e.SunDirection) : -Vector3.UnitY;
            c.SunDirection = new Vector4(sun, 1f);
            c.SunColor = new Vector4(e.SunColor * e.SunIntensity, FogEnabled ? 1f : 0f);
            c.AmbientUp = new Vector4(e.AmbientUp, MathF.Max(e.SkyCurve, 0.05f));
            c.AmbientDown = new Vector4(e.AmbientDown, MathF.Cos(MathF.Max(e.SunSize, 0f) * (MathF.PI / 180f)));
            c.SkyZenith = new Vector4(e.SkyZenith, e.SunGlow);
            c.SkyHorizon = new Vector4(e.SkyHorizon, e.Saturation * SaturationScale);
            c.SkyGround = new Vector4(e.SkyGround, Math.Clamp(e.FogSunScatter, 0f, 1f));
            c.FogColor = new Vector4(e.FogColor, MathF.Max(e.FogDensity, 0f));
            c.Fog = new Vector4(MathF.Max(e.FogStart, 0f), MathF.Max(e.HeightFogDensity, 0f), e.HeightFogBase, MathF.Max(e.HeightFogFalloff, 1e-3f));
            c.Grade = new Vector4(e.Tint * (e.Exposure * ExposureScale), SkyEnabled ? 1f : 0f);
            c.CloudColor = new Vector4(e.CloudColor, Math.Clamp(e.CloudCoverage, 0f, 1f));
            c.CloudShade = new Vector4(e.CloudShade, MathF.Max(e.CloudScale, 0.05f));
            c.ShadeTone = new Vector4(e.ShadowTone, Math.Clamp(e.ShadeDesaturation, 0f, 1f));
            c.Tone = new Vector4(MathF.Max(e.SplitTone, 0f), Math.Clamp(CharacterLampNeutral, 0f, 1f),
                e.TonemapKnee > 0f ? Math.Clamp(e.TonemapKnee, 0.3f, 0.99f) : 0.8f, e.Tonemap == LevelTonemap.Hue ? 1f : 0f);
            c.SkyLook = new Vector4(Math.Clamp(e.SkyMidDesaturation, 0f, 1f), Math.Clamp(e.SunDiscTint, 0f, 1f), Math.Clamp(ModelNeutral, 0f, 1f), Math.Clamp(e.SkyDeep, 0f, 1f));
            c.SkyLow = new Vector4(e.SkyLow, e.SkyLowYaw * (MathF.PI / 180f));
            c.SkyLowLook = new Vector4(MathF.Max(e.SkyLowHigh, 0.01f), e.SkyLowShare, SkyGrain ? 1f : 0f, 0f);
            if (Rim)
                c.Rim = new Vector4(MathF.Max(RimStrength, 0f), Math.Clamp(RimWidth, 0.01f, 1f), Math.Clamp(RimFloor, 0f, 1f), Math.Clamp(RimPale, 0f, 1f));
            c.Ssao.X = Ssao3D.Active ? 1f : 0f;     // screen-space occlusion from what moves this frame (lighting3d.hlsli env_ssao)
            c.Ssao.W = Ssao3D.ShaderSize;
            if (ShadeForm)
                c.ShadeForm = new Vector4(Math.Clamp(ShadeFormStrength, 0f, 2f), Math.Clamp(ShadeFormLift, 0f, 1f),
                    Math.Clamp(ShadeFormWarmth, 0f, 1f), Math.Clamp(ShadeFormReach, 0.05f, 10f));
            Materials3D.WriteConstants(ref c);     // the palette's materials, on the draws that ask (Shapes3D.Shine)
        }
        WriteGrid(ref c);
        c.Camera = new Vector4(cameraPosition, time);
        c.Clusters = new Vector4(Lights3D.TilesX, Lights3D.TilesY, Lights3D.Slices,
            Lights3D.Texture != nuint.Zero ? Lights3D.VisibleCount : 0);
        c.ClusterDepth = new Vector4(Lights3D.ClusterNear, Lights3D.SliceScale, Lights3D.MaxPerClusterShaded, active ? MathF.Max(e.Contrast, 0f) : 1f);
        c.ViewProjection = view * projection;
    }
}
