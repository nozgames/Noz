//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NoZ.Drive;

public static partial class Driver
{
    // SpatialCapture writes one fixed 44-byte header with interleaved float
    // stereo. Convert to plain PCM16 for browser playback. Accept only these
    // exact forms so copying a clip into a public review carries no metadata.
    public const int MixRate = 44100;
    public const int MaxTakeSeconds = 30;

    public static int CheckWave(string path, bool floating)
    {
        var bytes = floating ? 4 : 2;
        using var f = File.OpenRead(path);
        using var r = new BinaryReader(f);
        if (f.Length <= 44 || f.Length > 44 + MixRate * 2 * bytes * MaxTakeSeconds ||
            !r.ReadBytes(4).AsSpan().SequenceEqual("RIFF"u8) || r.ReadInt32() != f.Length - 8 ||
            !r.ReadBytes(8).AsSpan().SequenceEqual("WAVEfmt "u8) || r.ReadInt32() != 16 ||
            r.ReadInt16() != (floating ? 3 : 1) || r.ReadInt16() != 2 || r.ReadInt32() != MixRate ||
            r.ReadInt32() != MixRate * bytes * 2 || r.ReadInt16() != bytes * 2 || r.ReadInt16() != bytes * 8 ||
            !r.ReadBytes(4).AsSpan().SequenceEqual("data"u8) || r.ReadInt32() != f.Length - 44 ||
            (f.Length - 44) % (2 * bytes) != 0)
            throw new ToolException($"Invalid game mix in {path}. Use a clip from sound_take.");
        return (int)(f.Length - 44) / (2 * bytes);
    }

    public static (int Frames, float Peak) WriteMix(string raw, string path)
    {
        var frames = CheckWave(raw, true);
        using var input = new BinaryReader(File.OpenRead(raw));
        input.BaseStream.Position = 44;
        using var output = new BinaryWriter(new FileStream(path, FileMode.CreateNew));
        output.Write("RIFF"u8);
        output.Write(36 + frames * 4);
        output.Write("WAVEfmt "u8);
        output.Write(16);
        output.Write((short)1);
        output.Write((short)2);
        output.Write(MixRate);
        output.Write(MixRate * 4);
        output.Write((short)4);
        output.Write((short)16);
        output.Write("data"u8);
        output.Write(frames * 4);
        var peak = 0f;
        for (var i = 0; i < 2 * frames; i++)
        {
            var value = input.ReadSingle();
            if (!float.IsFinite(value)) throw new ToolException("Mixer produced a non-finite sample.");
            peak = Math.Max(peak, Math.Abs(value));
            output.Write((short)MathF.Round(Math.Clamp(value, -1f, 1f) * 32767f));
        }
        return (frames, peak);
    }

    // Validate the whole sequence before starting a recording or executing a trigger.
    public static List<(int At, JsonObject Cmd)> TakeInputs(JsonNode? node, int durationMs)
    {
        if (node == null) return [];
        if (node is not JsonArray rows || rows.Count > 32)
            throw new ToolException("inputs must be an array with at most 32 player commands.");
        var fields = Find("sound_take")!.Schema["properties"]!["inputs"]!["items"]!["properties"]!.AsObject();
        var result = new List<(int, JsonObject)>();
        var previous = -1;
        foreach (var row in rows)
        {
            if (row is not JsonObject input || input["atMs"]?.GetValueKind() != JsonValueKind.Number ||
                Num(input, "atMs") is not { } at || !double.IsInteger(at) || at <= previous || at >= durationMs)
                throw new ToolException("Each input needs increasing integer atMs inside the take, starting at 0 or later.");
            var cmd = new JsonObject();
            foreach (var (key, value) in input)
            {
                if (key == "atMs") continue;
                if (fields[key] is not JsonObject field || value == null)
                    throw new ToolException($"Invalid player input field '{key}'.");
                var kind = value.GetValueKind();
                if (field["type"]?.ToString() == "boolean")
                {
                    if (kind is not (JsonValueKind.True or JsonValueKind.False))
                        throw new ToolException($"Input '{key}' must be boolean.");
                }
                else if (field["type"]?.ToString() == "string")
                {
                    // Use the cmd schema so timed inputs accept exactly the same words.
                    if (kind != JsonValueKind.String || field["enum"] is not JsonArray choices ||
                        !choices.Any(choice => JsonNode.DeepEquals(choice, value)))
                        throw new ToolException($"Invalid player input '{key}'.");
                }
                else if (kind != JsonValueKind.Number || Num(input, key) is not { } n || !double.IsFinite(n) || (key switch
                {
                    "frames" => !double.IsInteger(n) || n is < 1 or > 100000,
                    "aimAt" => !double.IsInteger(n) || n is < 0 or >= 1024,
                    "forward" or "right" => Math.Abs(n) > 1,
                    "yawDelta" => Math.Abs(n) > 180,
                    "pitch" => Math.Abs(n) > 90,
                    _ => false
                })) throw new ToolException($"Invalid player input value for '{key}'.");
                cmd[key] = value.DeepClone();
            }
            if (Num(cmd, "frames") == null || Game.RefuseInput?.Invoke(cmd) == true)
                throw new ToolException("Each input needs frames and a valid combination of player controls.");
            previous = (int)at;
            result.Add((previous, cmd));
        }
        return result;
    }

    public static async Task<ToolResult> SoundTake(JsonObject a, CancellationToken ct)
    {
        var root = GameRoot.Resolve(Str(a, "root"));
        var seconds = Num(a, "seconds") ?? 0;
        if (!double.IsInteger(seconds) || seconds is < 1 or > MaxTakeSeconds)
            throw new ToolException("seconds must be a whole number from 1 to 30.");
        var inputs = TakeInputs(a["inputs"], (int)seconds * 1000);
        var prefix = Str(a, "prefix") ?? "";
        var expected = (Str(a, "expect") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (expected.Any(reason => !reason.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
            throw new ToolException("All expected reasons must match the selected prefix.");
        var trigger = Str(a, "trigger")?.Trim();
        if (trigger?.IndexOfAny(['\r', '\n']) >= 0 || trigger?.StartsWith("spatial capture", StringComparison.OrdinalIgnoreCase) == true)
            throw new ToolException("Use one game command that does not replace the recording.");
        var folder = Str(a, "out") is { Length: > 0 } path ? Path.GetFullPath(path, root.Path) : NewOutDir("sound_take");
        if (File.Exists(folder) || Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
            throw new ToolException($"Choose a new or empty folder. {folder} already has content.");
        var file = Path.Combine(folder, "mix.wav");
        var temp = Path.Combine(Instances.ShotsDir, $"mix-{Guid.NewGuid():N}.wav");
        Directory.CreateDirectory(Instances.ShotsDir);

        async Task<JsonObject> ReadEvents(int count)
        {
            var reply = await Ask(a, "sounds", new JsonObject { ["count"] = count }, null, ct);
            if (!reply.Ok || reply.Result is not JsonObject data || data["total"] == null || data["sounds"] is not JsonArray)
                throw new ToolException(FormatResponse(reply));
            return data;
        }
        async Task<string> Run(string line)
        {
            var reply = await Ask(a, "exec", new JsonObject { ["line"] = line }, null, ct);
            if (!reply.Ok || reply.Result?["reply"] is not JsonValue value) throw new ToolException(FormatResponse(reply));
            return value.ToString();
        }

        var before = (await ReadEvents(1))["total"]!.GetValue<int>();
        var started = await Run($"spatial capture {(int)seconds}");
        if (!started.StartsWith("spatial capture: recording ", StringComparison.Ordinal)) throw new ToolException(started);
        var clock = Stopwatch.StartNew();
        var triggered = string.IsNullOrEmpty(trigger) ? null : await Run(trigger);
        var failures = new List<string>();
        var sent = new JsonArray();
        foreach (var (at, cmd) in inputs)
        {
            var delay = TimeSpan.FromMilliseconds(at) - clock.Elapsed;
            if (delay > TimeSpan.Zero) await Task.Delay(delay, ct);
            if (clock.Elapsed.TotalSeconds >= seconds)
            {
                failures.Add($"Recording ended before input at {at} ms.");
                break;
            }
            var start = clock.ElapsedMilliseconds;
            var reply = await Ask(a, "cmd", cmd, null, ct);
            sent.Add(new JsonObject { ["atMs"] = at, ["sentMs"] = start, ["finishedMs"] = clock.ElapsedMilliseconds,
                ["cmd"] = cmd.DeepClone(), ["ok"] = reply.Ok });
            if (!reply.Ok)
            {
                failures.Add($"Input at {at} ms failed: {FormatResponse(reply)}");
                break;
            }
            if (clock.Elapsed.TotalSeconds > seconds)
                failures.Add($"Input at {at} ms finished after the recording ended.");
        }
        var wait = TimeSpan.FromSeconds(seconds) - clock.Elapsed;
        if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
        var after = await ReadEvents(256);
        var recent = after["sounds"]!.AsArray();
        var count = after["total"]!.GetValue<int>() - before;
        var events = new JsonArray();
        if (count < 0 || count > recent.Count) failures.Add("The sound log was reset or wrapped during the take. Try a shorter window.");
        foreach (var e in recent.TakeLast(Math.Clamp(count, 0, recent.Count)))
            if (e?["reason"]?.ToString().StartsWith(prefix, StringComparison.OrdinalIgnoreCase) == true)
                events.Add(e.DeepClone());
        var reasons = events.Select(e => e!["reason"]!.ToString()).ToArray();
        if (events.Any(e => e!["played"]?.GetValue<bool>() != true)) failures.Add("At least one selected cue did not play.");
        if (expected.Length != 0 && !expected.SequenceEqual(reasons, StringComparer.OrdinalIgnoreCase))
            failures.Add($"Expected {string.Join(", ", expected)}.");

        int frames;
        float peak;
        try
        {
            // Let the audio driver finish the last block, even across a map change.
            for (var retry = 0; ; retry++)
            {
                var saved = await Run("spatial capture save " + temp);
                if (!File.Exists(temp)) throw new ToolException(saved);
                if (!saved.Contains("(still recording)", StringComparison.Ordinal) || retry >= 4) break;
                await Task.Delay(125, ct);
            }
            Directory.CreateDirectory(folder);
            (frames, peak) = WriteMix(temp, file);
        }
        finally { File.Delete(temp); }
        if (frames < (int)seconds * MixRate) failures.Add("The mixer did not fill the requested time window.");
        if (peak < 1f / 32768f) failures.Add("The mixer returned silence.");
        var data = new JsonObject
        {
            ["seconds"] = seconds, ["frames"] = frames, ["peak"] = peak, ["triggerReply"] = triggered,
            ["prefix"] = prefix, ["inputs"] = sent, ["events"] = events, ["failures"] = new JsonArray(failures.Select(f => (JsonNode)f).ToArray())
        };
        var report = Path.Combine(folder, "events.json");
        await File.WriteAllTextAsync(report, data.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), ct);
        var result = ToolResult.Text($"{file}\n{report}\n{frames} stereo frames, peak {peak:0.000}. " +
            $"{reasons.Length} selected events in order: {string.Join(", ", reasons)}.", failures.Count > 0);
        result.Texts.AddRange(failures);
        return result;
    }
}
