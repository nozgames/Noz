//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Ssao3D, the screen-space ambient occlusion from what moves, as this client draws it: the command `ssao` says
//  how it stands, and a game's command lines `ssao ...` (TryCommand) switch and tune it, unsaved.
//

using System.Text.Json.Nodes;

namespace NoZ.Diagnostics;

public static class SsaoDiag
{
    private static Action<bool> _set = static on => Ssao3D.Enabled = on;
    private static Func<bool> _setting = static () => Ssao3D.Enabled;

    // set: turns it on, with the game's own radius and strengths, or off; setting: what the player's settings say.
    public static void Init(Action<bool> set, Func<bool> setting)
    {
        _set = set;
        _setting = setting;
        Diag.AddCommand("ssao",
            "Screen-space ambient occlusion from what moves (Ssao3D): state (on|off), enabled, setting (the player's), available, " +
            "drawn (last frame computed it: there was an occluder), draws (opaque draws drawn again into its depth), occluders (of them), " +
            "dropped, frames, half (its targets are half the scene's size), everywhere (every pixel worked out, to compare; else only round the occluders), share (of the picture worked out in the last frame), size (its targets), renderSize, msaa, characters (an occluder's own body gets it too), debug, radius, strength, bias, thickness, maxDark, samples, " +
            "nearFadeStart, nearFadeEnd, fadeStart, fadeEnd. As a command line, unsaved: ssao [0|1|off|on] | radius|strength|bias|thickness|maxdark|samples <v> | fade <start> <end> | " +
            "nearfade <start> <end> | half 0|1 | everywhere 0|1 | characters 0|1 | debug 0|1|depth | reset.",
            Query);
    }

    private static void Query(DiagRequest r) => r.Reply(new JsonObject
    {
        ["state"] = Ssao3D.Enabled ? "on" : "off",
        ["enabled"] = Ssao3D.Enabled,
        ["setting"] = _setting(),
        ["available"] = Ssao3D.IsInitialized,
        ["drawn"] = Ssao3D.LastDrawn,
        ["draws"] = Ssao3D.LastDraws,
        ["occluders"] = Ssao3D.LastOccluders,
        ["dropped"] = Ssao3D.Dropped,
        ["frames"] = Ssao3D.Draws,
        ["half"] = Ssao3D.HalfSize,
        ["everywhere"] = Ssao3D.Everywhere,
        ["share"] = Math.Round(Ssao3D.LastShare, 3),
        ["size"] = new JsonArray(Ssao3D.Size.X, Ssao3D.Size.Y),
        ["renderSize"] = new JsonArray(Graphics.RenderSize.X, Graphics.RenderSize.Y),
        ["msaa"] = Graphics.SceneSampleCount,
        ["characters"] = Ssao3D.OccludersReceive,
        ["debug"] = Ssao3D.DebugDepth ? "depth" : Ssao3D.Debug ? "1" : "0",
        ["radius"] = Math.Round(Ssao3D.Radius, 3),
        ["strength"] = Math.Round(Ssao3D.Strength, 3),
        ["bias"] = Math.Round(Ssao3D.Bias, 3),
        ["thickness"] = Math.Round(Ssao3D.Thickness, 3),
        ["maxDark"] = Math.Round(Ssao3D.MaxDarkening, 3),
        ["samples"] = Ssao3D.Samples,
        ["nearFadeStart"] = Math.Round(Ssao3D.NearFadeStart, 2),
        ["nearFadeEnd"] = Math.Round(Ssao3D.NearFadeEnd, 2),
        ["fadeStart"] = Math.Round(Ssao3D.FadeStart, 2),
        ["fadeEnd"] = Math.Round(Ssao3D.FadeEnd, 2),
    });

    public static bool TryCommand(string line, out string reply)
    {
        reply = "";
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0 || parts[0] != "ssao")
            return false;
        const string usage = "usage: ssao [0|1|off|on] | ssao radius|strength|bias|thickness|maxdark|samples <v> | ssao fade <start> <end> | ssao nearfade <start> <end> | ssao half 0|1 | ssao everywhere 0|1 | ssao characters 0|1 | ssao debug 0|1|depth | ssao reset  (unsaved)";
        if (parts.Length == 1) _set(!Ssao3D.Enabled);
        else if (parts.Length == 2 && parts[1] is "0" or "off") _set(false);
        else if (parts.Length == 2 && parts[1] is "1" or "on") _set(true);
        else if (parts.Length == 2 && parts[1] == "reset")
        {
            Ssao3D.ResetSettings();
            if (Ssao3D.Enabled) _set(true);
        }
        else if (parts.Length == 3 && parts[1] == "debug" && parts[2] == "depth")
        {
            Ssao3D.DebugDepth = true;
            Ssao3D.Debug = false;
        }
        else if (parts.Length == 3 && parts[1] is "debug" or "characters" or "half" or "everywhere" && parts[2] is "0" or "1")
        {
            if (parts[1] == "debug") { Ssao3D.Debug = parts[2] == "1"; Ssao3D.DebugDepth = false; }
            else if (parts[1] == "half") Ssao3D.HalfSize = parts[2] == "1";
            else if (parts[1] == "everywhere") Ssao3D.Everywhere = parts[2] == "1";
            else Ssao3D.OccludersReceive = parts[2] == "1";
        }
        else if (parts.Length == 4 && parts[1] is "fade" or "nearfade" && TryFloat(parts[2], out var start) && TryFloat(parts[3], out var end))
        {
            if (parts[1] == "fade") { Ssao3D.FadeStart = start; Ssao3D.FadeEnd = end; }
            else { Ssao3D.NearFadeStart = start; Ssao3D.NearFadeEnd = end; }
        }
        else if (parts.Length == 3 && TryFloat(parts[2], out var v))
        {
            switch (parts[1])
            {
                case "radius": Ssao3D.Radius = v; break;
                case "strength": Ssao3D.Strength = v; break;
                case "bias": Ssao3D.Bias = v; break;
                case "thickness": Ssao3D.Thickness = v; break;
                case "maxdark": Ssao3D.MaxDarkening = v; break;
                case "samples": Ssao3D.Samples = Math.Clamp((int)v, 1, Ssao3D.MaxSamples); break;
                default: reply = usage; return true;
            }
        }
        else
        {
            reply = usage;
            return true;
        }
        reply = string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"ssao {(Ssao3D.Enabled ? "on" : "off")}: radius {Ssao3D.Radius:0.###} m, strength {Ssao3D.Strength:0.###}, bias {Ssao3D.Bias:0.###}, thickness {Ssao3D.Thickness:0.###} m, " +
            $"maxdark {Ssao3D.MaxDarkening:0.###}, samples {Ssao3D.Samples}, nearfade {Ssao3D.NearFadeStart:0.##}..{Ssao3D.NearFadeEnd:0.##} m, fade {Ssao3D.FadeStart:0.#}..{Ssao3D.FadeEnd:0.#} m, " +
            $"half {(Ssao3D.HalfSize ? 1 : 0)}, everywhere {(Ssao3D.Everywhere ? 1 : 0)}, characters {(Ssao3D.OccludersReceive ? 1 : 0)}, debug {(Ssao3D.DebugDepth ? "depth" : Ssao3D.Debug ? "1" : "0")} (client-local, not saved)");
        return true;
    }

    private static bool TryFloat(string s, out float v) =>
        float.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v);
}
