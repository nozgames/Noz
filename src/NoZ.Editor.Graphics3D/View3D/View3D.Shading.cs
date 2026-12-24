//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The 3D view's shading, Blender's viewport shading modes (View3DShading):
//
//    Wireframe   every edge as a line of a constant width in pixels (LineMesh3D and the line3d
//                shader) over a faint see-through tint of the surfaces (DrawWireSurface,
//                WireFaceColor: the form reads, the grid and the far side show through it). A
//                mesh's triangle edges (its corners welded by position), or the editor's own (the
//                native mesh editor: the polygons' edges, not the triangulation's). Always X-ray
//                at alpha 0 (View3D.XRay.cs): back edges show, dimmer (BackwireOpacity, over the
//                surfaces' depth), nothing hides the grid, picking reaches through.
//    Solid       one light grey under studio lights that turn with the camera (solid3d,
//                SolidParams3D.Studio): no textures, no level environment. With X-ray on,
//                translucent at the X-ray alpha, its depth drawn after (XRayDepthLayer).
//    Material    the preview material (MeshPreviewRenderer: the palette texture and its light),
//                lit by the view's world (View3D.World.cs: Studio, the shader's own light, or
//                the editor's scene world with the Scene World toggle on); with Gradient Shading
//                off, each palette gradient one flat colour (View3D.Gradients.cs); a gun's
//                colours shine as in the game (View3D.Shine.cs).
//
//  The choice is per kind of editor, Blender's per viewport (View3DOptions.ShadingKind: the mesh
//  views share one, the vfx editor has its own) and kept between sessions (Editor3DViewSettings);
//  until one is chosen a kind shows its View3DOptions.DefaultShading (mesh views Solid, the vfx
//  editor Material Preview, as the game draws). A view whose editor doesn't offer the choice
//  (View3DOptions.ShadingModes) shows the nearest mode it does, the choice kept. An editor's
//  mode may hold a shading for a while (HoldShading: the mesh editor's paint modes): this view
//  shows it, a choice made meanwhile changes only the held one, and ReleaseShading goes back to
//  the kept choice, which the hold never touched. A mode may also give the buttons a meaning of
//  its own (ShadingButtons, View3D.ShadingButtons.cs: UV paint's Wireframe is a wire over the
//  surface, its Solid the tones, DrawTones). Editors draw through DrawMesh (or DrawSolid /
//  DrawWire for their own geometry) and branch on Shading for the rest; the drawing underneath
//  can change without them.
//

using System.Numerics;
using NoZ.Platform;

namespace NoZ.Editor.Graphics3D;

[Flags]
public enum View3DShadingModes
{
    None = 0,
    Wireframe = 1 << View3DShading.Wireframe,
    Solid = 1 << View3DShading.Solid,
    Material = 1 << View3DShading.Material,
    All = Wireframe | Solid | Material,
}

public sealed partial class View3D
{
    public const ushort WireLayer = EditorLayer.PixelGrid + 4;
    public const float WirePixels = 1.25f;
    // Past this many edges a wireframe shows only the first (a big level's triangles).
    public const int MaxWireEdges = 400_000;

    public static readonly Color WireColor = new(0.80f, 0.80f, 0.82f, 0.85f);
    // Wireframe's faint tint of the surfaces (Blender's edit-mode face colour, a few percent of
    // white): flat, unlit, alpha blended without writing depth, so overlapping layers add up and
    // the form reads while the grid and the far side show through.
    public static readonly Color WireFaceColor = new(0.80f, 0.80f, 0.82f, 0.06f);

    // The shading Shift+Z goes back to from Wireframe (Blender's toggle), per shading kind (an
    // editor's modes may show different kinds: the .mesh editor's View mode); none yet: the default.
    private readonly Dictionary<string, View3DShading> _beforeWireframe = new(StringComparer.OrdinalIgnoreCase);
    // A shading held by the editor's mode (HoldShading), shown in place of the kept choice.
    private View3DShading? _heldShading;

    // DrawWire's lines, one per key (a mesh, a prop, a level), each built for its revision; a key
    // not drawn for a frame lets its lines go.
    private sealed class WireLines
    {
        public required LineMesh3D Lines;
        public int Revision;
        public int Frame;
    }

    private readonly Dictionary<object, WireLines> _wires = new(ReferenceEqualityComparer.Instance);
    private int _wireFrame = int.MinValue;
    private int _wireEdges, _wireEdgesLast;

    public static string ShadingName(View3DShading shading) => shading switch
    {
        View3DShading.Wireframe => "wireframe",
        View3DShading.Solid => "solid",
        _ => "material",
    };

    public static bool TryParseShading(string text, out View3DShading shading)
    {
        switch (text.ToLowerInvariant())
        {
            case "wireframe": case "wire": shading = View3DShading.Wireframe; return true;
            case "solid": shading = View3DShading.Solid; return true;
            case "material": case "materialpreview": case "preview": shading = View3DShading.Material; return true;
        }
        shading = default;
        return false;
    }

    public bool Supports(View3DShading shading) => (Options.ShadingModes & (View3DShadingModes)(1 << (int)shading)) != 0;

    // This kind of view's choice (or its default).
    public View3DShading ChosenShading => _heldShading ?? Editor3DViewSettings.GetShading(Options.ShadingKind, Options.DefaultShading);

    public bool IsShadingHeld => _heldShading != null;

    // Shows shading in this view until ReleaseShading, without changing the kept choice.
    public void HoldShading(View3DShading shading)
    {
        if (Supports(shading)) _heldShading = shading;
    }

    public void ReleaseShading() => _heldShading = null;

    // What the view draws: the chosen shading, or the nearest one this view offers (from Solid,
    // a tie, Material).
    public View3DShading Shading
    {
        get
        {
            // Drawn as a nested editor's backdrop: in that view's shading (View3D.Nested.cs).
            if (_backdropShading is { } backdrop) return backdrop;
            var wanted = ChosenShading;
            if (Supports(wanted) || Options.ShadingModes == View3DShadingModes.None) return wanted;
            for (var d = 1; d <= 2; d++)
            {
                if ((int)wanted + d <= (int)View3DShading.Material && Supports(wanted + d)) return wanted + d;
                if ((int)wanted - d >= 0 && Supports(wanted - d)) return wanted - d;
            }
            return wanted;
        }
    }

    // Chooses the shading of this kind of view (and the next sessions); false where this view
    // doesn't offer it.
    public bool SetShading(View3DShading shading)
    {
        if (!Supports(shading)) return false;
        if (shading != View3DShading.Wireframe) _beforeWireframe[Options.ShadingKind] = shading;
        else if (Shading != View3DShading.Wireframe) _beforeWireframe[Options.ShadingKind] = Shading;
        if (_heldShading != null) _heldShading = shading;
        else Editor3DViewSettings.SetShading(Options.ShadingKind, shading);
        return true;
    }

    // Shift+Z: Wireframe, and from Wireframe back to the shading before it; where the editor's mode
    // gives the buttons a meaning (ShadingButtons), a press of Wireframe's.
    public void ToggleWireframe()
    {
        if (ShadingButtons != null)
        {
            PressShading(View3DShading.Wireframe);
            return;
        }
        if (Shading == View3DShading.Wireframe)
        {
            var back = _beforeWireframe.TryGetValue(Options.ShadingKind, out var before) ? before
                : Options.DefaultShading != View3DShading.Wireframe ? Options.DefaultShading : View3DShading.Solid;
            if (!SetShading(back))
                SetShading(Supports(View3DShading.Solid) ? View3DShading.Solid : View3DShading.Material);
        }
        else SetShading(View3DShading.Wireframe);
    }

    // ---- drawing ----

    // The view's subject in its shading (Wireframe: its triangle edges); revision: a new one
    // rebuilds the wireframe.
    public void DrawMesh(Mesh mesh, int revision)
    {
        // The camera inset (View3D.Lens.cs) shows Material Preview whatever the view's shading.
        if (_lensDrawing)
        {
            DrawMaterial(mesh);
            return;
        }
        switch (Shading)
        {
            case View3DShading.Wireframe:
                DrawWireSurface(mesh.RenderMesh, mesh.Indices.Length, 0);
                DrawWire(mesh, revision, () => TriangleEdges(mesh));
                break;
            case View3DShading.Solid:
                DrawSolid(mesh.RenderMesh, mesh.Indices.Length, 0);
                break;
            default:
                DrawMaterial(mesh);
                break;
        }
    }

    // The preview material (Material Preview), lit by the active world (View3D.World.cs).
    public void DrawMaterial(Mesh mesh) => DrawMaterial(mesh, Matrix4x4.Identity);

    // A mesh placed by a model matrix (the level editor's pieces), as DrawMaterial.
    public void DrawMaterial(Mesh mesh, in Matrix4x4 model)
    {
        using var state = Graphics.PushState();
        BindWorld();
        DrawMaterialInWorld(mesh, model);
    }

    // A level can have hundreds of pieces. Keep the world's uniform override
    // on the enclosing state for the entire group of draws. grid: a greybox level's lines (its
    // environment's `grid`), as the game draws them.
    internal void DrawMaterialInWorld(Mesh mesh, in Matrix4x4 model, float grid = 0f)
    {
        var shader = MeshPreviewRenderer.GetShader();
        if (shader == null || mesh.RenderMesh.Handle == nuint.Zero) return;
        Graphics.SetShader(shader);
        MeshPreviewRenderer.BindMaterialTextures(mesh.Texture, FlatColors);
        Graphics.SetBlendMode(BlendMode.None);
        Graphics.SetLayer(SceneLayer);
        // A gun's: with the palette's shine (View3D.Shine.cs).
        var gloss = GlossOf(mesh);
        if (mesh.Shines && ShowsShine) DrawShining(mesh, Placed(model), gloss);
        else if (grid > 0f || gloss > 0f) DrawGridded(mesh, Placed(model), grid, gloss);
        else global::NoZ.Graphics3D.Draw(mesh, Placed(model), WorldViewProjection);
        // The projection is global to the pass, not part of PushState.
        RestoreDrawCamera();
    }

    // 1 where the palette a mesh is painted with has gloss (Shapes3D.Gloss: a game whose palette has
    // some draws it), else 0. Looked up once a frame for each palette (DrawBackground clears them).
    private static readonly Dictionary<string, float> _glossOf = [];

    private static float GlossOf(Mesh mesh)
    {
        if (string.IsNullOrEmpty(mesh.Texture)) return 0f;
        if (!_glossOf.TryGetValue(mesh.Texture, out var gloss))
            _glossOf[mesh.Texture] = gloss = MeshDocument.FindPaletteDocument(mesh.Texture) is { HasGloss: true } ? 1f : 0f;
        return gloss;
    }

    private void DrawGridded(Mesh mesh, in Matrix4x4 model, float grid, float gloss)
    {
        if (mesh.Indices.Length == 0 || !Matrix4x4.Invert(model, out var inverse)) return;
        Graphics.SetDrawParameters(new TexturedLit3DParams
        {
            Lit = new Lit3DParams { NormalToWorld = Matrix4x4.Transpose(inverse), Model = model, LightDirection = new Vector4(0f, 0f, 0f, grid), Surface = new Vector4(0f, 0f, gloss, 0f) },
        });
        Graphics.SetViewProjection(model * WorldViewProjection);
        Graphics.SetMesh(mesh.RenderMesh);
        Graphics.DrawElements(mesh.Indices.Length);
    }

    // MeshVertex3D triangles of an editor's own (a range of a render mesh's indices: the vfx
    // editor's stands) in the preview material without a texture (their vertex colours), lit by
    // the active world.
    public void DrawMaterial(in RenderMesh mesh, int indexCount, int firstIndex, ushort? layer = null, ushort order = 0) =>
        DrawMaterial(mesh, indexCount, firstIndex, Matrix4x4.Identity, layer, order);

    public void DrawMaterial(in RenderMesh mesh, int indexCount, int firstIndex, in Matrix4x4 model, ushort? layer = null, ushort order = 0)
    {
        var shader = MeshPreviewRenderer.GetShader();
        if (shader == null || mesh.Handle == nuint.Zero || indexCount <= 0) return;
        using (Graphics.PushState())
        {
            Graphics.SetShader(shader);
            var white = ((ITexture)Graphics.WhiteTexture).Handle;
            var slot = 0;
            foreach (var binding in shader.Bindings)
            {
                if (binding.Type is not (ShaderBindingType.Texture2D or ShaderBindingType.Texture2DArray
                    or ShaderBindingType.Texture2DUnfilterable or ShaderBindingType.TextureDepth)) continue;
                Graphics.SetTexture(white, slot);
                Graphics.SetTextureFilter(TextureFilter.Point, slot);
                slot++;
            }
            Graphics.SetBlendMode(BlendMode.None);
            Graphics.SetLayer(layer ?? SceneLayer);
            BindWorld();
            global::NoZ.Graphics3D.SetTransform(Placed(model), WorldViewProjection);
            Graphics.SetMesh(mesh);
            Graphics.DrawElements(indexCount, firstIndex, order: order);
            RestoreDrawCamera();
        }
    }

    // MeshVertex3D triangles (a range of a render mesh's indices) in Solid shading. With X-ray
    // (XRayActive) translucent, alpha blended at the X-ray alpha without writing depth (every
    // layer of the surface shows, nearer ones over farther ones as they meet), then their depth
    // alone after every surface (XRayDepthLayer): what the grid, the overlays and what is drawn
    // later test.
    public void DrawSolid(in RenderMesh mesh, int indexCount, int firstIndex, ushort? layer = null, ushort order = 0) =>
        DrawSolid(mesh, indexCount, firstIndex, Matrix4x4.Identity, layer, order);

    // In a grey of its own (the mesh editor's Body under an item: told apart from the surface).
    public void DrawSolid(in RenderMesh mesh, int indexCount, int firstIndex, Color color) =>
        DrawSolid(mesh, indexCount, firstIndex, Matrix4x4.Identity, color: color);

    // Placed by a model matrix (the level editor's pieces).
    public void DrawSolid(in RenderMesh mesh, int indexCount, int firstIndex, in Matrix4x4 model, ushort? layer = null, ushort order = 0, Color? color = null)
    {
        var shader = View3DShaders.Solid;
        if (shader == null || mesh.Handle == nuint.Zero || indexCount <= 0) return;
        using (Graphics.PushState())
        {
            Graphics.SetShader(shader);
            Graphics.SetLayer(layer ?? SceneLayer);
            var lights = StudioLights();
            if (color is { } own) lights.BaseColor = new Vector4(own.R, own.G, own.B, lights.BaseColor.W);
            if (Shading == View3DShading.Solid && XRayActive)
            {
                lights.Transparency.X = 1f - XRayAlpha;
                Graphics.SetBlendMode(BlendMode.Alpha);
                Graphics.SetDepthMode(DepthMode.ReadOnly);
                lights.Draw(mesh, indexCount, firstIndex, Placed(model), WorldViewProjection, order);
                Graphics.SetBlendMode(BlendMode.None);
                Graphics.SetDepthMode(DepthMode.Shader);
                Graphics.SetColorWrite(false);
                Graphics.SetLayer(XRayDepthLayer);
            }
            else
                Graphics.SetBlendMode(BlendMode.None);
            lights.Draw(mesh, indexCount, firstIndex, Placed(model), WorldViewProjection, order);
            RestoreDrawCamera();
        }
    }

    // Weight paint's heat map (the weight3d shader): the vertex colour's x as Blender's weight
    // ramp under the studio lights, opaque, in Solid or Material Preview (the editor's choice).
    public void DrawWeights(in RenderMesh mesh, int indexCount, int firstIndex, ushort order = 0)
    {
        var shader = View3DShaders.Weight;
        if (shader == null || mesh.Handle == nuint.Zero || indexCount <= 0) return;
        using (Graphics.PushState())
        {
            Graphics.SetShader(shader);
            Graphics.SetLayer(SceneLayer);
            Graphics.SetBlendMode(BlendMode.None);
            StudioLights().Draw(mesh, indexCount, firstIndex, Placed(Matrix4x4.Identity), WorldViewProjection, order);
            RestoreDrawCamera();
        }
    }

    // UV paint's tone view (the weight3d shader with Transparency.w set): each corner's tone, the
    // second UV's x (MeshEditSurface), as grey from 0 black to 1 white, unlit, opaque, interpolated
    // across a face as the colours are; the palette and its gradients don't show. Written as is
    // (the targets aren't sRGB): a pixel's value is the tone, so equal steps of tone are equal
    // steps of grey on screen.
    public void DrawTones(in RenderMesh mesh, int indexCount, int firstIndex, ushort order = 0)
    {
        var shader = View3DShaders.Weight;
        if (shader == null || mesh.Handle == nuint.Zero || indexCount <= 0) return;
        using (Graphics.PushState())
        {
            Graphics.SetShader(shader);
            Graphics.SetLayer(SceneLayer);
            Graphics.SetBlendMode(BlendMode.None);
            var tones = StudioLights();
            tones.Transparency = new Vector4(0f, 0f, 0f, 1f);
            tones.Draw(mesh, indexCount, firstIndex, Placed(Matrix4x4.Identity), WorldViewProjection, order);
            RestoreDrawCamera();
        }
    }

    // Wireframe's surfaces: their faint tint (WireFaceColor: alpha blended, no depth written,
    // nothing hidden by it), then their depth alone after every surface (XRayDepthLayer, no
    // colour): nothing is hidden by it either (X-ray at alpha 0), but what the surface hides is
    // told apart, so back edges draw dimmer (BackwireOpacity) and the form reads in a dense mesh.
    // depth false: the tint alone (the vfx editor's stand: its particles keep showing through).
    // Nothing outside Wireframe.
    public void DrawWireSurface(in RenderMesh mesh, int indexCount, int firstIndex, ushort order = 0, bool depth = true) =>
        DrawWireSurface(mesh, indexCount, firstIndex, Matrix4x4.Identity, order, depth);

    public void DrawWireSurface(in RenderMesh mesh, int indexCount, int firstIndex, in Matrix4x4 model, ushort order = 0, bool depth = true)
    {
        var shader = View3DShaders.Solid;
        if (Shading != View3DShading.Wireframe || shader == null || mesh.Handle == nuint.Zero || indexCount <= 0) return;
        using (Graphics.PushState())
        {
            Graphics.SetShader(shader);
            Graphics.SetLayer(SceneLayer);
            var tint = WireFaceTint();
            Graphics.SetBlendMode(BlendMode.Alpha);
            Graphics.SetDepthMode(DepthMode.ReadOnly);
            tint.Draw(mesh, indexCount, firstIndex, Placed(model), WorldViewProjection, order);
            if (depth)
            {
                Graphics.SetBlendMode(BlendMode.None);
                Graphics.SetDepthMode(DepthMode.Shader);
                Graphics.SetColorWrite(false);
                Graphics.SetLayer(XRayDepthLayer);
                tint.Draw(mesh, indexCount, firstIndex, Placed(model), WorldViewProjection, order);
            }
            RestoreDrawCamera();
        }
    }

    // The solid3d parameters of Wireframe's tint: no lights, the ambient white, so the colour is
    // WireFaceColor's, flat, at its alpha.
    private SolidParams3D WireFaceTint()
    {
        var tint = StudioLights();
        var color = WireFaceColor;
        tint.BaseColor = new Vector4(color.R, color.G, color.B, 0f);
        tint.KeyLight.W = tint.FillLight.W = tint.BackLight.W = 0f;
        tint.AmbientUp = tint.AmbientDown = Vector4.One;
        tint.Transparency = new Vector4(1f - color.A, 0f, 0f, 0f);
        return tint;
    }

    // Solid shading's studio lights for this frame's camera.
    public SolidParams3D StudioLights()
    {
        var orbit = Orbit;
        var forward = -orbit.Direction;
        var right = new Vector3(MathF.Cos(orbit.Yaw), 0f, -MathF.Sin(orbit.Yaw));
        var up = Vector3.Normalize(Vector3.Cross(right, forward));
        return SolidParams3D.Studio(orbit.Eye, forward, right, up, orbit.Perspective);
    }

    // Lines (Wireframe) built once for a key and revision, drawn every frame: every edge, those
    // the surfaces hide dimmer (BackwireOpacity, where DrawWireSurface drew their depth). Each key
    // keeps its own lines (several meshes, as the props of a .mesh, don't rebuild each other's).
    public void DrawWire(object key, int revision, Func<LineSegment3D[]> build)
    {
        var frame = Time.FrameCount;
        if (frame != _wireFrame)
        {
            ReleaseWires(frame);
            _wireFrame = frame;
            _wireEdgesLast = _wireEdges;
            _wireEdges = 0;
        }
        if (!_wires.TryGetValue(key, out var wire) || wire.Revision != revision)
        {
            if (wire != null) MeshPreviewRenderer.Retire(wire.Lines);
            _wires.Remove(key);
            var segments = build();
            if (segments.Length > MaxWireEdges)
                Log.Warning(FormattableString.Invariant($"Wireframe: {segments.Length:N0} edges, showing the first {MaxWireEdges:N0}"));
            if (LineMesh3D.Create("View3DWire", segments.AsSpan(0, Math.Min(segments.Length, MaxWireEdges))) is not { } lines) return;
            wire = new WireLines { Lines = lines, Revision = revision };
            _wires[key] = wire;
        }
        wire.Frame = frame;
        _wireEdges += wire.Lines.SegmentCount;
        DrawLines(wire.Lines, WirePixels, seeThrough: true, layer: WireLayer, behindFade: 1f - BackwireOpacity);
    }

    // The edges the wireframe drew (this frame's so far, else the last frame's).
    public int WireEdgeCount => _wireEdges > 0 ? _wireEdges : _wireEdgesLast;

    // The lines of keys not drawn since the frame before this one (all: int.MaxValue).
    private void ReleaseWires(int frame)
    {
        List<object>? gone = null;
        foreach (var (key, wire) in _wires)
            if (wire.Frame < frame - 1) (gone ??= []).Add(key);
        if (gone == null) return;
        foreach (var key in gone)
        {
            MeshPreviewRenderer.Retire(_wires[key].Lines);
            _wires.Remove(key);
        }
    }

    // The render target's size in pixels (what line widths are measured in).
    public Vector2 TargetPixels
    {
        get
        {
            var size = Workspace.Camera.ScreenSize;
            return new Vector2(MathF.Max(size.X, 1), MathF.Max(size.Y, 1));
        }
    }

    // A mesh's triangle edges, each once: corners at the same position are one (a flat-shaded
    // or UV-split mesh repeats them per face).
    public static LineSegment3D[] TriangleEdges(Mesh mesh)
    {
        var positions = new Vector3[mesh.Vertices.Length];
        for (var i = 0; i < positions.Length; i++) positions[i] = mesh.Vertices[i].Position;
        return TriangleEdges(positions, mesh.Indices, WireColor);
    }

    public static LineSegment3D[] TriangleEdges(ReadOnlySpan<Vector3> positions, ReadOnlySpan<uint> indices, Color color)
    {
        var weld = new int[positions.Length];
        var first = new Dictionary<Vector3, int>(positions.Length);
        for (var i = 0; i < positions.Length; i++)
        {
            if (!first.TryGetValue(positions[i], out var at)) first[positions[i]] = at = i;
            weld[i] = at;
        }
        var seen = new HashSet<(int, int)>();
        var segments = new List<LineSegment3D>();
        for (var t = 0; t + 2 < indices.Length; t += 3)
        {
            for (var k = 0; k < 3; k++)
            {
                var ia = indices[t + k];
                var ib = indices[t + (k + 1) % 3];
                if (ia >= positions.Length || ib >= positions.Length) continue;
                int a = weld[ia], b = weld[ib];
                if (a == b) continue;
                if (seen.Add(a < b ? (a, b) : (b, a))) segments.Add(new LineSegment3D(positions[a], positions[b], color));
            }
        }
        return [.. segments];
    }

    private void DisposeShading()
    {
        ReleaseWires(int.MaxValue);
        _wireFrame = int.MinValue;
        _wireEdges = _wireEdgesLast = 0;
    }
}

// The view's own shaders (this extension's engine assets, imported into the project's library),
// loaded on first use and again when re-imported.
internal static class View3DShaders
{
    private static Shader? _solid, _weight, _line, _point, _grid, _face, _selectFace, _selectLine, _selectPoint, _selectMesh, _sky, _outline;
    private static int _skyLightSlot = -1;
    private static RenderMesh _fullScreenTriangle;
    private static bool _watching;

    public static Shader? Solid => _solid ??= Load("solid3d");
    public static Shader? Weight => _weight ??= Load(WeightShaderName);
    public const string WeightShaderName = "weight3d";
    public static Shader? Line => _line ??= Load(LineMesh3D.ShaderName);
    public static Shader? Point => _point ??= Load(PointMesh3D.ShaderName);
    public static Shader? Grid => _grid ??= Load(Grid3D.ShaderName);
    public static Shader? Face => _face ??= Load(FaceMesh3D.ShaderName);
    public static Shader? SelectFace => _selectFace ??= Load(FaceMesh3D.SelectShaderName);
    public static Shader? SelectLine => _selectLine ??= Load(SelectLineShaderName);
    public static Shader? SelectPoint => _selectPoint ??= Load(SelectPointShaderName);
    public static Shader? SelectMesh => _selectMesh ??= Load(SelectMeshShaderName);
    // Not one without its mask's binding (Outline3D.HasMaskBinding): an asset exported by an
    // importer before NOZ_TEXTURE2D_UINT reads whatever texture the binding last held and
    // outlines that. Refused with one error until outline3d is exported again.
    public static Shader? Outline
    {
        get
        {
            if (_outline != null || _outlineRefused) return _outline;
            var shader = Load(Outline3D.ShaderName);
            if (shader != null && !Outline3D.HasMaskBinding(shader.Bindings))
            {
                Log.Error($"View3D: the imported {Outline3D.ShaderName} shader has no binding for its mask (exported by an importer before NOZ_TEXTURE2D_UINT); selection outlines are off until it is imported again (import).");
                shader.Dispose();
                _outlineRefused = true;
                return null;
            }
            return _outline = shader;
        }
    }
    private static bool _outlineRefused;

    public const string SelectLineShaderName = "select_line3d";
    public const string SelectPointShaderName = "select_point3d";
    public const string SelectMeshShaderName = "select_mesh3d";

    // A scene world's sky (View3D.World.cs): the sky3d shader, its light_data slot and a
    // full-screen triangle (clip space).
    public static Shader? Sky
    {
        get
        {
            if (_sky != null) return _sky;
            _sky = Load(Sky3D.ShaderName);
            _skyLightSlot = _sky != null ? Shapes3D.FindTextureSlot(_sky, "light_data") : -1;
            return _sky;
        }
    }

    public static int SkyLightSlot => _skyLightSlot;

    public static RenderMesh FullScreenTriangle
    {
        get
        {
            if (_fullScreenTriangle.Handle != nuint.Zero) return _fullScreenTriangle;
            ReadOnlySpan<MeshVertex3D> vertices =
            [
                new(new Vector3(-1, -1, 0), Vector3.UnitZ, default, default, Vector4.One),
                new(new Vector3(3, -1, 0), Vector3.UnitZ, default, default, Vector4.One),
                new(new Vector3(-1, 3, 0), Vector3.UnitZ, default, default, Vector4.One),
            ];
            _fullScreenTriangle = Graphics.CreateMesh<MeshVertex3D>(3, 3, BufferUsage.Static, "View3D sky", MeshIndexFormat.UInt32);
            Graphics.UpdateMesh<MeshVertex3D>(_fullScreenTriangle, vertices, [0u, 1u, 2u]);
            return _fullScreenTriangle;
        }
    }

    private static Shader? Load(string name)
    {
        if (!Project.IsInitialized) return null;
        if (!_watching)
        {
            Project.OnExported += OnExported;
            _watching = true;
        }
        var path = System.IO.Path.Combine(Project.OutputPath, "shader", name);
        return File.Exists(path) ? Asset.Load(AssetType.Shader, name, useRegistry: false, libraryPath: Project.OutputPath) as Shader : null;
    }

    // With the preview material's (MeshPreviewRenderer.Shutdown: a project closes or changes).
    public static void Shutdown()
    {
        if (_watching) Project.OnExported -= OnExported;
        _watching = false;
        _solid?.Dispose();
        _solid = null;
        _weight?.Dispose();
        _weight = null;
        _line?.Dispose();
        _line = null;
        _point?.Dispose();
        _point = null;
        _grid?.Dispose();
        _grid = null;
        _sky?.Dispose();
        _sky = null;
        _skyLightSlot = -1;
        if (_fullScreenTriangle.Handle != nuint.Zero) Graphics.DestroyMesh(_fullScreenTriangle);
        _fullScreenTriangle = default;
        _face?.Dispose();
        _face = null;
        _selectFace?.Dispose();
        _selectFace = null;
        _selectLine?.Dispose();
        _selectLine = null;
        _selectPoint?.Dispose();
        _selectPoint = null;
        _selectMesh?.Dispose();
        _selectMesh = null;
        _outline?.Dispose();
        _outline = null;
        _outlineRefused = false;
    }

    private static void OnExported(Document document)
    {
        if (document.Def.Type != AssetType.Shader) return;
        if (document.Name == "solid3d" && _solid != null) { MeshPreviewRenderer.Retire(_solid); _solid = null; }
        if (document.Name == WeightShaderName && _weight != null) { MeshPreviewRenderer.Retire(_weight); _weight = null; }
        if (document.Name == LineMesh3D.ShaderName && _line != null) { MeshPreviewRenderer.Retire(_line); _line = null; }
        if (document.Name == PointMesh3D.ShaderName && _point != null) { MeshPreviewRenderer.Retire(_point); _point = null; }
        if (document.Name == Grid3D.ShaderName && _grid != null) { MeshPreviewRenderer.Retire(_grid); _grid = null; }
        if (document.Name == Sky3D.ShaderName && _sky != null) { MeshPreviewRenderer.Retire(_sky); _sky = null; _skyLightSlot = -1; }
        if (document.Name == FaceMesh3D.ShaderName && _face != null) { MeshPreviewRenderer.Retire(_face); _face = null; }
        if (document.Name == FaceMesh3D.SelectShaderName && _selectFace != null) { MeshPreviewRenderer.Retire(_selectFace); _selectFace = null; }
        if (document.Name == SelectLineShaderName && _selectLine != null) { MeshPreviewRenderer.Retire(_selectLine); _selectLine = null; }
        if (document.Name == SelectPointShaderName && _selectPoint != null) { MeshPreviewRenderer.Retire(_selectPoint); _selectPoint = null; }
        if (document.Name == SelectMeshShaderName && _selectMesh != null) { MeshPreviewRenderer.Retire(_selectMesh); _selectMesh = null; }
        if (document.Name == Outline3D.ShaderName)
        {
            if (_outline != null) { MeshPreviewRenderer.Retire(_outline); _outline = null; }
            _outlineRefused = false;
        }
    }
}
