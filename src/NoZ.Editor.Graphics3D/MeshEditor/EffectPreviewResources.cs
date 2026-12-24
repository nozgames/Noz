//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The editor's mesh and level previews each own a particle world. Resolve the
//  particle art in the project's library, independent of the editor's registry.
//

namespace NoZ.Editor.Graphics3D;

internal sealed class EffectPreviewResources : IDisposable
{
    private Shader? _shader;
    private bool _shaderTried;
    private readonly Dictionary<string, Texture?> _textures = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Mesh?> _meshes = new(StringComparer.Ordinal);

    public bool MissingShader => _shader == null && _shaderTried;

    public bool Uses(string name) => _textures.ContainsKey(name) || _meshes.ContainsKey(name) || name == "vfx3d";

    public void Resolve(Vfx3D effect) => effect.ResolveAssets(TextureFor, MeshFor);

    private Texture? TextureFor(string name)
    {
        if (_textures.TryGetValue(name, out var texture)) return texture;
        texture = File.Exists(Path.Combine(Project.OutputPath, "texture", name))
            ? Asset.Load(AssetType.Texture, name, useRegistry: false, libraryPath: Project.OutputPath) as Texture : null;
        _textures[name] = texture;
        return texture;
    }

    private Mesh? MeshFor(string name)
    {
        if (_meshes.TryGetValue(name, out var mesh)) return mesh;
        mesh = File.Exists(Path.Combine(Project.OutputPath, "mesh", name))
            ? Asset.Load(Mesh.Type, name, useRegistry: false, libraryPath: Project.OutputPath) as Mesh : null;
        _meshes[name] = mesh;
        return mesh;
    }

    public void Draw(View3D viewport, VfxWorld3D world)
    {
        if (!_shaderTried)
        {
            _shaderTried = true;
            if (File.Exists(Path.Combine(Project.OutputPath, "shader", "vfx3d")))
                _shader = Asset.Load(AssetType.Shader, "vfx3d", useRegistry: false, libraryPath: Project.OutputPath) as Shader;
        }
        if (_shader == null) return;
        using var state = Graphics.PushState();
        viewport.BindWorld();
        var camera = viewport.Camera;
        var projection = viewport.Orbit.Perspective ? camera.ProjectionMatrix
            : MeshWorkspaceProjection.OrthographicProjection(camera, viewport.Orbit.OrthographicHeight);
        var view = VfxView3D.From(camera.ViewMatrix, projection);
        view.ViewProjection = viewport.WorldViewProjection;
        Graphics.SetLayer(View3D.WireLayer);
        world.Draw(view, _shader, order: 0);
        Graphics.SetCamera(Workspace.Camera);
    }

    public void Dispose()
    {
        foreach (var texture in _textures.Values) texture?.Dispose();
        foreach (var mesh in _meshes.Values) mesh?.Dispose();
        _textures.Clear();
        _meshes.Clear();
        _shader?.Dispose();
        _shader = null;
    }
}
