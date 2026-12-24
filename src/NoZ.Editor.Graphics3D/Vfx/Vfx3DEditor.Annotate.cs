//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The effect editor's side of annotation mode (docs/Annotate.md; View3D.Annotate.cs) and
//  its `vfx` in `state`: the emitter and module chosen, the effect's time, how it plays. Under a
//  mark: the emitters whose particles are drawn there.
//

using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using NoZ.Diagnostics;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class Vfx3DEditor
{
    private const float AnnotateNearPixels = 24f;
    private static bool _annotateRegistered;

    private static void RegisterAnnotateState()
    {
        if (_annotateRegistered) return;
        _annotateRegistered = true;
        EditorAutomation.RegisterState("vfx", () => Workspace.ActiveEditor is Vfx3DEditor editor ? editor.VfxState() : null);
    }

    private static JsonArray PreviewPixels()
    {
        var rect = UI.Camera!.WorldToScreen(UI.GetElementWorldRect(WidgetIds.PreviewArea));
        return EditorRecorder.Numbers(rect.X, rect.Y, rect.Width, rect.Height);
    }

    private JsonObject VfxState() => new()
    {
        ["emitter"] = _emitter,
        ["module"] = _module == "" ? "main" : _module,
        ["time"] = EditorRecorder.Round(_age),
        ["playing"] = _playing,
        ["speed"] = Speeds[_speed],
        ["repeat"] = _repeat,
        ["stand"] = _stand.ToString().ToLowerInvariant(),
        ["emitters"] = new JsonArray([.. Document.Parsed.Emitters.Select(e => (JsonNode)e.Name)]),
        ["hidden"] = new JsonArray([.. _hidden.Order(StringComparer.Ordinal).Select(e => (JsonNode)e)]),
        ["particles"] = _world.ParticleCount,
        ["trails"] = _world.TrailCount,
        ["peak"] = _world.PeakParticles,
        ["dropped"] = _world.DroppedParticles + _world.DroppedPlays + _world.DroppedTrails + _world.DroppedTrailStrips,
        ["collisions"] = _world.Collisions,
        ["missing"] = _effect == null ? null : new JsonArray([.. _effect.MissingAssets().Select(name => (JsonNode)name)]),
        ["preview"] = PreviewPixels(),
        ["previewRadius"] = Document.Source.PreviewRadius,
        ["ready"] = _effect != null && _shader != null,
        ["errors"] = Document.Errors.Count,
    };

    protected override void AnnotateView(List<string> place, List<string> lines, List<string> steps)
    {
        if (_emitter != null) place.Add($"emitter {_emitter}" + (_module is { } m ? $" ({(m == "" ? "main" : m)})" : ""));
        place.Add(string.Create(CultureInfo.InvariantCulture, $"at {_age:0.00} s"));
        if (_playing) place.Add("playing");
        lines.Add(string.Create(CultureInfo.InvariantCulture, $"Effect: {_age:0.00} s in, {(_playing ? "playing" : "paused")} at {Speeds[_speed]:0.##}x, {_world.ParticleCount} particles, stand {_stand.ToString().ToLowerInvariant()}"));
        if (_hidden.Count > 0) lines.Add("Emitters hidden: " + string.Join(", ", _hidden.Order(StringComparer.Ordinal)));
        if (!Workspace.IsInContext(this)) steps.Add("vfx stand " + _stand.ToString().ToLowerInvariant());
        if (_emitter != null) steps.Add($"vfx choose \"{_emitter}\"" + (_module is { } module ? " " + (module == "" ? "main" : module) : ""));
        steps.Add("vfx pause");
        steps.Add(string.Create(CultureInfo.InvariantCulture, $"vfx at {_age:0.###}"));
    }

    private IEnumerable<(VfxParticleState3D Particle, Vector2 Pixel)> Drawn()
    {
        var names = _effect?.EmitterNames ?? [];
        var states = new VfxParticleState3D[Math.Max(1, _world.ParticleCount)];
        var count = _world.CopyParticles(states);
        for (var i = 0; i < count; i++)
        {
            var emitter = states[i].Emitter;
            if ((uint)emitter < (uint)names.Length && _hidden.Contains(names[emitter])) continue;
            if (View.Project(states[i].Position, out var pixel)) yield return (states[i], pixel);
        }
    }

    protected override void AnnotateNear(Vector2 view, List<AnnotateHit> hits)
    {
        var names = _effect?.EmitterNames ?? [];
        var reach = AnnotateNearPixels * View3D.PixelSize;
        foreach (var group in Drawn().Where(d => Vector2.Distance(d.Pixel, view) <= reach).GroupBy(d => d.Particle.Emitter).OrderBy(g => g.Min(d => Vector2.Distance(d.Pixel, view))))
        {
            var name = (uint)group.Key < (uint)names.Length ? names[group.Key] : "?";
            var nearest = group.MinBy(d => Vector2.Distance(d.Pixel, view)).Particle;
            hits.Add(new AnnotateHit($"{Path.GetFileName(Document.Path)}, emitter {name}",
                string.Create(CultureInfo.InvariantCulture, $"{group.Count()} particles there, the nearest {nearest.Age:0.00} of {nearest.Lifetime:0.00} s old at {EditorRecorder.Text(nearest.Position)}"), new JsonObject
                {
                    ["file"] = EditorRecorder.Relative(Document.Path), ["emitter"] = name, ["particles"] = group.Count(),
                    ["age"] = EditorRecorder.Round(nearest.Age), ["lifetime"] = EditorRecorder.Round(nearest.Lifetime), ["position"] = EditorRecorder.Numbers(nearest.Position),
                }, Thing: true));
        }
    }
}
