//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ.Editor;

// How a 3D view draws its subject, Blender's viewport shading: Wireframe (every edge, see-through),
// Solid (one grey colour under studio lights), Material Preview (the preview material).
public enum View3DShading { Wireframe, Solid, Material }

// A shading's X-ray, Blender's (View3DShading show_xray / xray_alpha; Wireframe's is fixed, always
// on at alpha 0): on or off, and the surfaces' alpha while it is on (0: no surface hides anything,
// 1: as opaque as without X-ray).
public readonly record struct View3DXRay(bool On, float Alpha)
{
    public View3DXRay WithAlpha(float alpha) => this with { Alpha = Math.Clamp(float.IsFinite(alpha) ? alpha : 0.5f, 0f, 1f) };
}

// How the 3D views navigate (View3DControls' schemes): Unreal Editor's viewport navigation (the
// default: hold the right button to look and fly, middle drag pans, Alt + left orbits, the wheel
// moves forward) or Blender's (middle drag orbits, Shift + middle pans, the wheel dollies). Only
// navigation differs; the editing keys are Blender's in both.
public enum View3DNavigation { Unreal, Blender }

// What the transform's X / Y / Z lock to (View3D.Transform.cs; Blender's transform orientations):
// the world's axes (Global, the default), the selection's own (Local: a bone, socket, prop, effect
// or camera in the mesh editor's Animate or View, the mesh's placed axes in its 1 / 2 / 3) or the
// selection's normal (Normal, the mesh editor's 1 / 2 / 3, Y along the normal; elsewhere the mode's
// Local, else Global). A mode without the one chosen falls back; the setting is kept.
public enum View3DOrientation { Global, Local, Normal }

/// <summary>User preferences shared by mesh and prop editing views.</summary>
public static class Editor3DViewSettings
{
    public static float Yaw { get; set; } = MathF.PI / 4;
    // The navigation scheme every 3D view uses, saved as `view_3d navigation unreal|blender`.
    // NavigationRevision changes with every set or load: View3DControls applies the scheme when it
    // has moved on (View3DControls.Sync).
    public static View3DNavigation Navigation
    {
        get => _navigation;
        set
        {
            _navigation = value;
            NavigationRevision++;
        }
    }
    private static View3DNavigation _navigation = View3DNavigation.Unreal;
    public static int NavigationRevision { get; private set; }
    public static float Pitch { get; set; } = MathF.PI * .15f;
    public static bool ShowBounds { get; set; } = true;
    public static bool ShowLightRange { get; set; }
    public static bool PreviewLight { get; set; }
    // The transform's axes (L cycles them, the view's orientation button), saved as `view_3d
    // orientation global|local|normal`.
    public static View3DOrientation Orientation { get; set; }
    // Proportional editing (W, the view's Proportional button; Blender's): G / R / S also move the
    // unselected vertices within ProportionalSize of a selected one, less with distance (smooth
    // falloff); saved as `view_3d proportional` and `proportional_size` (metres).
    public static bool Proportional { get; set; }
    // Auto Merge (the mesh editor's Auto Merge button; Blender's): a confirmed G / R / S welds each
    // moved vertex that landed on another (MeshEditor.AutoMerge.cs); saved as `view_3d auto_merge`.
    public static bool AutoMerge { get; set; } = true;
    public const float ProportionalSizeMin = 0.001f;
    public const float ProportionalSizeMax = 100f;
    public const float ProportionalSizeDefault = 0.25f;
    public static float ProportionalSize
    {
        get => _proportionalSize;
        set => _proportionalSize = float.IsFinite(value) ? Math.Clamp(value, ProportionalSizeMin, ProportionalSizeMax) : ProportionalSizeDefault;
    }
    private static float _proportionalSize = ProportionalSizeDefault;
    // Material Preview's gradient shading (the mesh editors' Gradient Shading button, one choice for
    // all of them): off, every face shows its gradient's middle colour, flat; saved as
    // `view_3d gradient_shading`.
    public static bool GradientShading { get; set; } = true;
    // Material Preview's shine of the palette's colours on the meshes that shine in the game (the
    // mesh editors' Shine button, one choice for all of them); saved as `view_3d shine`.
    public static bool Shine { get; set; } = true;

    // The 3D views' camera speed (Unity's Scene view CameraSettings.speed: 0.01..2, default 1,
    // linear in speedNormalized; the wheel moves it while flying), saved as `view_3d
    // camera_speed`.
    public const float CameraSpeedMin = 0.01f;
    public const float CameraSpeedMax = 2f;
    public const float CameraSpeedDefault = 1f;
    public static float CameraSpeed
    {
        get => _cameraSpeed;
        set => _cameraSpeed = ClampCameraSpeed(value);
    }
    private static float _cameraSpeed = CameraSpeedDefault;
    public static float ClampCameraSpeed(float speed) =>
        float.IsFinite(speed) ? Math.Clamp(speed, CameraSpeedMin, CameraSpeedMax) : CameraSpeedDefault;
    // Unity's speedNormalized (0..1) for a speed, and back.
    public static float CameraSpeedNormalized(float speed) => (ClampCameraSpeed(speed) - CameraSpeedMin) / (CameraSpeedMax - CameraSpeedMin);
    public static float CameraSpeedAt(float normalized) =>
        CameraSpeedMin + (CameraSpeedMax - CameraSpeedMin) * Math.Clamp(float.IsFinite(normalized) ? normalized : 0.5f, 0f, 1f);

    // The look's (and the Unreal orbit's) factor on Unity's turn, saved as `view_3d
    // look_sensitivity` (default 1).
    public const float LookSensitivityMin = 0.05f;
    public const float LookSensitivityMax = 20f;
    public static float LookSensitivity
    {
        get => _lookSensitivity;
        set => _lookSensitivity = ClampLookSensitivity(value);
    }
    private static float _lookSensitivity = 1f;
    public static float ClampLookSensitivity(float sensitivity) =>
        float.IsFinite(sensitivity) ? Math.Clamp(sensitivity, LookSensitivityMin, LookSensitivityMax) : 1f;

    // The views' shading, Blender's per viewport: one choice per kind of editor (View3DOptions
    // ShadingKind: "mesh" for the mesh, .mesh and level views, "vfx" for the vfx editor), each
    // kind's default (View3DOptions.DefaultShading) until one is chosen, saved as
    // `view_3d shading_<kind>`. A view that doesn't offer its kind's choice shows the nearest
    // mode it does, the choice kept.
    public const string MeshShadingKind = "mesh";
    // The .mesh editor's View mode (the model as it is, no edit overlay): its own choice, Material
    // Preview until one is made, apart from the edit modes' (MeshShadingKind).
    public const string MeshViewShadingKind = "mesh_view";
    // The .mesh editor's UV paint (4): its Solid (the tones) or Material Preview (the colours),
    // Material until one is made, held while painting without touching the edit modes' choice.
    public const string MeshPaintShadingKind = "mesh_paint";
    // Weight paint (5): only its wire over the heat map is kept (WireOver); its shading is held
    // Solid on entering, as always.
    public const string MeshWeightShadingKind = "mesh_weight";
    private const string ShadingKeyPrefix = "shading_";
    private static readonly Dictionary<string, View3DShading> _shading = new(StringComparer.OrdinalIgnoreCase);

    public static View3DShading GetShading(string kind, View3DShading fallback) =>
        _shading.TryGetValue(kind, out var shading) ? shading : fallback;

    public static void SetShading(string kind, View3DShading shading) => _shading[kind] = shading;

    // A choice made for the kind (none: it shows its default).
    public static bool TryGetShading(string kind, out View3DShading shading) => _shading.TryGetValue(kind, out shading);

    // Back to every kind's default (tests).
    public static void ResetShading()
    {
        _shading.Clear();
        _sceneWorld.Clear();
        _xraySolid.Clear();
        _wireOver.Clear();
        PaintMask = true;
        GradientShading = true;
        Shine = true;
        _tools.Clear();
    }

    // X-ray, Blender's, per kind of editor like the shading: Solid's state (Material Preview has
    // none of its own: Blender's edit mode follows Solid's there), off at alpha 0.5 as Blender's
    // factory startup, saved as `view_3d xray_<kind>` / `xray_alpha_<kind>`. Wireframe has no state
    // of its own: it is always X-ray at alpha 0 (WireframeXRay, Blender's factory startup for
    // Wireframe, fixed): nothing hides anything (View3D.XRay.cs). Older files' Wireframe keys
    // (`xray_wireframe_<kind>`, `xray_alpha_wireframe_<kind>`) are skipped and dropped on save.
    public static readonly View3DXRay SolidXRayDefault = new(false, 0.5f);
    public static readonly View3DXRay WireframeXRay = new(true, 0f);
    private const string XRayKeyPrefix = "xray_";
    private const string XRayAlphaKeyPrefix = "xray_alpha_";
    private const string OldXRayWireKeyPrefix = "xray_wireframe_";
    private const string OldXRayWireAlphaKeyPrefix = "xray_alpha_wireframe_";
    private static readonly Dictionary<string, View3DXRay> _xraySolid = new(StringComparer.OrdinalIgnoreCase);

    // The kind's X-ray (Solid's, and Material Preview's).
    public static View3DXRay GetXRay(string kind) =>
        _xraySolid.TryGetValue(kind, out var solid) ? solid : SolidXRayDefault;

    // A state set for the kind (none: Blender's default).
    public static bool TryGetXRay(string kind, out View3DXRay xray) => _xraySolid.TryGetValue(kind, out xray);

    public static void SetXRay(string kind, View3DXRay xray) => _xraySolid[kind] = xray.WithAlpha(xray.Alpha);

    // Material Preview's Scene World toggle (Blender's), per kind of editor like the shading:
    // off until turned on, saved as `view_3d scene_world_<kind>`.
    private const string SceneWorldKeyPrefix = "scene_world_";
    private static readonly HashSet<string> _sceneWorld = new(StringComparer.OrdinalIgnoreCase);

    public static bool GetSceneWorld(string kind) => _sceneWorld.Contains(kind);

    public static void SetSceneWorld(string kind, bool on)
    {
        if (on) _sceneWorld.Add(kind);
        else _sceneWorld.Remove(kind);
    }

    // A mode's wire over its shaded surface (the mesh editor's paint modes: their Wireframe button,
    // MeshPaintViewButtons), per kind like the shading: off until turned on, saved as
    // `view_3d wire_over_<kind>`.
    private const string WireOverKeyPrefix = "wire_over_";
    private static readonly HashSet<string> _wireOver = new(StringComparer.OrdinalIgnoreCase);

    public static bool GetWireOver(string kind) => _wireOver.Contains(kind);

    public static void SetWireOver(string kind, bool on)
    {
        if (on) _wireOver.Add(kind);
        else _wireOver.Remove(kind);
    }

    // The mesh editor's paint modes' selection mask (UV and weight paint, one toggle: M, the
    // paint panels): with faces selected the brushes paint only them. On until turned off, saved
    // as `view_3d paint_mask`.
    public static bool PaintMask { get; set; } = true;

    // The tool chosen in each mode of a 3D editor (the view's tool column, View3D.Tools.cs: the
    // mesh editor's select modes' Select / Knife, UV paint's Soft / Hard / Face / Fill brush,
    // weight paint's Soft / Hard...), one per kind of mode (`mesh_edit`, `mesh_paint`, ...), the
    // mode's first tool until one is chosen, for every document of the kind: saved as
    // `view_3d tool_<kind> <tool>`. ToolChanged (set by the editor: the settings written at once,
    // as the kit's hidden parts are) runs after a choice changes it.
    private const string ToolKeyPrefix = "tool_";
    private static readonly Dictionary<string, string> _tools = new(StringComparer.OrdinalIgnoreCase);
    public static Action? ToolChanged { get; set; }

    public static string? GetTool(string kind) => _tools.TryGetValue(kind, out var tool) ? tool : null;

    public static void SetTool(string kind, string tool)
    {
        if (_tools.TryGetValue(kind, out var was) && string.Equals(was, tool, StringComparison.OrdinalIgnoreCase)) return;
        _tools[kind] = tool;
        ToolChanged?.Invoke();
    }

    // Every mode back to its first tool (tests).
    public static void ResetTools() => _tools.Clear();

    private static bool TryParseShading(string? text, out View3DShading shading) =>
        Enum.TryParse(text, true, out shading) && Enum.IsDefined(shading);

    public static void LoadUserSettings(PropertySet props)
    {
        var yaw = props.GetFloat("view_3d", "yaw", MathF.PI / 4);
        var pitch = props.GetFloat("view_3d", "pitch", MathF.PI * .15f);
        Yaw = float.IsFinite(yaw) ? MathF.IEEERemainder(yaw, MathF.Tau) : MathF.PI / 4;
        Pitch = float.IsFinite(pitch) ? Math.Clamp(pitch, -MathF.PI / 2, MathF.PI / 2) : MathF.PI * .15f;
        ShowBounds = props.GetBool("view_3d", "show_bounds", true);
        ShowLightRange = props.GetBool("view_3d", "show_light_range", false);
        PreviewLight = props.GetBool("view_3d", "preview_light", false);
        CameraSpeed = props.GetFloat("view_3d", "camera_speed", CameraSpeedDefault);
        LookSensitivity = props.GetFloat("view_3d", "look_sensitivity", 1f);
        Navigation = Enum.TryParse<View3DNavigation>(props.GetString("view_3d", "navigation", ""), true, out var navigation) && Enum.IsDefined(navigation)
            ? navigation : View3DNavigation.Unreal;
        Orientation = Enum.TryParse<View3DOrientation>(props.GetString("view_3d", "orientation", ""), true, out var orientation) && Enum.IsDefined(orientation)
            ? orientation : View3DOrientation.Global;
        Proportional = props.GetBool("view_3d", "proportional", false);
        AutoMerge = props.GetBool("view_3d", "auto_merge", true);
        ProportionalSize = props.GetFloat("view_3d", "proportional_size", ProportionalSizeDefault);
        PaintMask = props.GetBool("view_3d", "paint_mask", true);
        GradientShading = props.GetBool("view_3d", "gradient_shading", true);
        Shine = props.GetBool("view_3d", "shine", true);
        _shading.Clear();
        _sceneWorld.Clear();
        _xraySolid.Clear();
        _wireOver.Clear();
        _tools.Clear();
        foreach (var key in props.GetKeys("view_3d"))
        {
            if (After(key, ToolKeyPrefix) is { } toolKind)
            {
                var tool = props.GetString("view_3d", key, "").Trim();
                if (tool.Length > 0) _tools[toolKind] = tool.ToLowerInvariant();
                continue;
            }
            if (key.StartsWith(WireOverKeyPrefix, StringComparison.OrdinalIgnoreCase) && key.Length > WireOverKeyPrefix.Length)
            {
                if (props.GetBool("view_3d", key, false)) _wireOver.Add(key[WireOverKeyPrefix.Length..]);
                continue;
            }
            if (key.StartsWith(XRayKeyPrefix, StringComparison.OrdinalIgnoreCase))
            {
                LoadXRay(props, key);
                continue;
            }
            if (key.StartsWith(SceneWorldKeyPrefix, StringComparison.OrdinalIgnoreCase) && key.Length > SceneWorldKeyPrefix.Length)
            {
                if (props.GetBool("view_3d", key, false)) _sceneWorld.Add(key[SceneWorldKeyPrefix.Length..]);
                continue;
            }
            if (!key.StartsWith(ShadingKeyPrefix, StringComparison.OrdinalIgnoreCase) || key.Length == ShadingKeyPrefix.Length) continue;
            if (TryParseShading(props.GetString("view_3d", key, ""), out var shading))
                _shading[key[ShadingKeyPrefix.Length..]] = shading;
        }
        // Before shading was per kind, one `shading` served every view: it was the mesh views'
        // choice (the vfx editor keeps its own default, Material Preview, as the game draws).
        if (!_shading.ContainsKey(MeshShadingKind) && TryParseShading(props.GetString("view_3d", "shading", ""), out var shared))
            _shading[MeshShadingKind] = shared;
    }

    // One `xray_*` key: the longest prefix it has names what it is (an older file's Wireframe
    // keys: none, skipped).
    private static void LoadXRay(PropertySet props, string key)
    {
        string? kind;
        if (After(key, OldXRayWireAlphaKeyPrefix) != null || After(key, OldXRayWireKeyPrefix) != null) return;
        if ((kind = After(key, XRayAlphaKeyPrefix)) != null)
            _xraySolid[kind] = GetXRay(kind).WithAlpha(props.GetFloat("view_3d", key, SolidXRayDefault.Alpha));
        else if ((kind = After(key, XRayKeyPrefix)) != null)
            _xraySolid[kind] = GetXRay(kind) with { On = props.GetBool("view_3d", key, SolidXRayDefault.On) };
    }

    private static string? After(string key, string prefix) =>
        key.Length > prefix.Length && key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? key[prefix.Length..] : null;

    public static void SaveUserSettings(PropertySet props)
    {
        props.SetFloat("view_3d", "yaw", Yaw);
        props.SetFloat("view_3d", "pitch", Pitch);
        props.SetBool("view_3d", "show_bounds", ShowBounds);
        props.SetBool("view_3d", "show_light_range", ShowLightRange);
        props.SetBool("view_3d", "preview_light", PreviewLight);
        props.SetFloat("view_3d", "camera_speed", CameraSpeed);
        props.SetFloat("view_3d", "look_sensitivity", LookSensitivity);
        props.SetString("view_3d", "navigation", Navigation.ToString().ToLowerInvariant());
        props.SetString("view_3d", "orientation", Orientation.ToString().ToLowerInvariant());
        props.SetBool("view_3d", "proportional", Proportional);
        props.SetBool("view_3d", "auto_merge", AutoMerge);
        props.SetFloat("view_3d", "proportional_size", ProportionalSize);
        props.SetBool("view_3d", "paint_mask", PaintMask);
        props.SetBool("view_3d", "gradient_shading", GradientShading);
        props.SetBool("view_3d", "shine", Shine);
        props.RemoveKey("view_3d", "shading");
        foreach (var (kind, shading) in _shading)
            props.SetString("view_3d", ShadingKeyPrefix + kind.ToLowerInvariant(), shading.ToString().ToLowerInvariant());
        foreach (var key in props.GetKeys("view_3d").ToArray())
            if (key.StartsWith(SceneWorldKeyPrefix, StringComparison.OrdinalIgnoreCase)) props.RemoveKey("view_3d", key);
        foreach (var kind in _sceneWorld)
            props.SetBool("view_3d", SceneWorldKeyPrefix + kind.ToLowerInvariant(), true);
        foreach (var key in props.GetKeys("view_3d").ToArray())
            if (key.StartsWith(WireOverKeyPrefix, StringComparison.OrdinalIgnoreCase)) props.RemoveKey("view_3d", key);
        foreach (var kind in _wireOver)
            props.SetBool("view_3d", WireOverKeyPrefix + kind.ToLowerInvariant(), true);
        foreach (var key in props.GetKeys("view_3d").ToArray())
            if (key.StartsWith(ToolKeyPrefix, StringComparison.OrdinalIgnoreCase)) props.RemoveKey("view_3d", key);
        foreach (var (kind, tool) in _tools)
            props.SetString("view_3d", ToolKeyPrefix + kind.ToLowerInvariant(), tool.ToLowerInvariant());
        foreach (var key in props.GetKeys("view_3d").ToArray())
            if (key.StartsWith(XRayKeyPrefix, StringComparison.OrdinalIgnoreCase)) props.RemoveKey("view_3d", key);
        foreach (var (kind, xray) in _xraySolid)
        {
            props.SetBool("view_3d", XRayKeyPrefix + kind.ToLowerInvariant(), xray.On);
            props.SetFloat("view_3d", XRayAlphaKeyPrefix + kind.ToLowerInvariant(), xray.Alpha);
        }
    }
}
