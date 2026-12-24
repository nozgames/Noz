//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Preview automatic mesh effects in Material Preview. Read the same exported
//  effects and particle assets as a game loading this level. The mesh editor
//  takes over the one placement being edited, including its unsaved changes.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

internal sealed class LevelEffectPreview : IDisposable
{
    private readonly EffectPreviewResources _resources = new();
    private readonly Dictionary<string, Vfx3D?> _assets = new(StringComparer.Ordinal);
    private readonly HashSet<string> _missing = new(StringComparer.Ordinal);
    private readonly VfxWorld3D _world = new(maxParticles: 16384, maxRuns: 2048, maxInstances: 512, maxTrails: 1024, seed: 123);
    private readonly MeshEffectPlayer3D _player;

    public LevelEffectPreview() => _player = new MeshEffectPlayer3D(512, _world);

    public bool Uses(string name) => _assets.ContainsKey(name) || _resources.Uses(name);
    public int Playing => _player.Playing;
    public bool HasProblems => _missing.Count > 0 || _resources.MissingShader || _player.Dropped > 0 ||
        _world.DroppedParticles > 0 || _world.DroppedTrails > 0 || _world.DroppedTrailStrips > 0;
    public int Particles => _world.ParticleCount + _world.TrailCount;
    public string Describe() =>
        $"{Playing}/{_player.Count} playing, {Particles} particles and trails, {_player.Dropped} dropped" +
        (_world.DroppedParticles > 0 ? $", {_world.DroppedParticles} dropped particles" : "") +
        (_world.DroppedTrails > 0 ? $", {_world.DroppedTrails} dropped trails" : "") +
        (_world.DroppedTrailStrips > 0 ? $", {_world.DroppedTrailStrips} dropped trail strips" : "") +
        (_missing.Count > 0 ? ", missing " + string.Join(", ", _missing) : "") +
        (_resources.MissingShader ? ", missing shader/vfx3d" : "");

    public void Place(LevelObject obj, LevelPieceModel piece, in Matrix4x4 model)
    {
        for (var i = 0; i < piece.Effects.Count; i++)
        {
            var effect = piece.Effects[i];
            if (!_assets.TryGetValue(effect.Asset, out var asset))
                _assets[effect.Asset] = asset = Load(effect.Asset);
            effect.Effect = asset;
            effect.Resolved = true;
            // A move follows the object. A rebuilt mesh gets fresh bindings.
            _player.Update((ulong)piece.Builds, obj, i, effect, effect.FrameIn(model));
        }
    }

    private Vfx3D? Load(string name)
    {
        var path = Project.OutputPath;
        if (File.Exists(Path.Combine(path, "vfx3d", name)) &&
            Asset.Load(Vfx3D.Type, name, useRegistry: false, libraryPath: path) is Vfx3D effect)
        {
            _resources.Resolve(effect);
            foreach (var missing in effect.MissingAssets()) _missing.Add(missing);
            return effect;
        }
        _missing.Add("vfx3d/" + name);
        return null;
    }

    public void EndFrame(View3D view)
    {
        // Hidden, removed, drawn by a nested editor, or outside Material Preview.
        _player.EndFrame(kill: true);
        if (_player.Count == 0) return;
        _world.Update(Time.DeltaTime);
        _resources.Draw(view, _world);
    }

    public void Dispose()
    {
        _player.Clear(kill: true);
        _world.Dispose();
        foreach (var asset in _assets.Values) asset?.Dispose();
        _resources.Dispose();
    }
}
