//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Text.Json;
using System.Text.Json.Nodes;

namespace NoZ.Drive;

public static partial class Driver
{
    // Save the live view once for a single picture or an entire review. Dispose runs even
    // after cancellation, and tries every setting if one of them fails to restore.
    public sealed class CaptureView(JsonObject args, string restore, bool[] hidden, string? levelChanges, string? generation) : IAsyncDisposable
    {
        // Game.Overlays, whether each is hidden: at the start, and now.
        readonly bool[] _initial = hidden;
        readonly bool[] _hidden = [.. hidden];

        public static async Task<CaptureView> Begin(JsonObject args, string level, CancellationToken ct, string? expectedGeneration = null)
        {
            var before = await Ask(args, "level", null, null, ct);
            if (!before.Ok) throw new ToolException(FormatResponse(before));
            if (before.Result?["name"]?.ToString() != level)
                throw new ToolException($"Load {level} first. Camera unchanged.");
            var generation = before.Result["generation"]?.ToString();
            if (expectedGeneration != null && generation != expectedGeneration)
                throw new ToolException("Level reloaded after planning the walkthrough. Camera unchanged.");
            if (before.Result["local"] is not JsonObject state || !state.ContainsKey("freecam") ||
                Game.Overlays.Any(o => state[o.State]?.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False)))
                throw new ToolException("The game needs current camera diagnostics. Rebuild and start the instance.");
            var restore = "freecam off";
            if (state["freecam"] is JsonArray { Count: 6 } old)
                restore = CameraCommand("held camera", old[0], old[1], old[2], old[3], old[4], old[5], allowDefaultFov: true);
            else if (state["freecam"] != null)
                throw new ToolException("Invalid held camera. Camera unchanged.");
            return new CaptureView(args, restore, [.. Game.Overlays.Select(o => state[o.State]!.GetValue<bool>())], state["levelChanges"]?.ToString(), generation);
        }

        public async Task CheckLevel(string level, CancellationToken ct)
        {
            var after = await Ask(args, "level", null, null, ct);
            if (!after.Ok || after.Result?["name"]?.ToString() != level ||
                after.Result["local"]?["levelChanges"]?.ToString() != levelChanges ||
                after.Result["generation"]?.ToString() != generation)
                throw new ToolException("Level changed during capture. Discarding the view.");
        }

        public async Task Send(string command, CancellationToken ct)
        {
            var r = await Ask(args, "exec", new JsonObject { ["line"] = command }, null, ct);
            if (!r.Ok || r.Result?["reply"]?.ToString().StartsWith(command.Split(' ')[0] + " ", StringComparison.Ordinal) != true)
                throw new ToolException(FormatResponse(r));
        }

        public async Task Prepare(bool showHud, CancellationToken ct)
        {
            for (var i = 0; i < _hidden.Length; i++)
            {
                // The first is the HUD, the only one a caller may want to see.
                var hide = i > 0 || !showHud;
                if (_hidden[i] == hide) continue;
                _hidden[i] = hide;
                await Send($"{Game.Overlays[i].Line} {(hide ? 0 : 1)}", ct);
            }
        }

        public async ValueTask DisposeAsync()
        {
            List<string> failures = [];
            async Task Restore(string line)
            {
                try { await Send(line, CancellationToken.None); }
                catch (Exception ex) { failures.Add($"{line} ({ex.Message})"); }
            }
            await Restore(restore);
            for (var i = _hidden.Length - 1; i >= 0; i--)
                if (_hidden[i] != _initial[i]) await Restore($"{Game.Overlays[i].Line} {(_initial[i] ? 0 : 1)}");
            if (failures.Count > 0) throw new ToolException($"Could not restore {string.Join(", ", failures)}.");
        }
    }
}
