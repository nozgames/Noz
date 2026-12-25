//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Diagnostics;
using System.Text.Json.Nodes;

namespace NoZ.Drive;

public static partial class Driver
{
    // Scout angles before assigning a portal camera or a review detail. The inputs
    // are the same six numbers as either of those, never console commands.
    public static async Task<ToolResult> CameraSheet(JsonObject a, CancellationToken ct)
    {
        var root = GameRoot.Resolve(Str(a, "root"));
        var level = ReqStr(a, "level");
        var width = Num(a, "width") ?? 960;
        if (!double.IsInteger(width) || width is < 64 or > 2048)
            throw new ToolException("width must be an integer from 64 to 2048.");
        if (a["cameras"] is not JsonArray { Count: >= 1 and <= 12 } poses)
            throw new ToolException("Give 1 to 12 cameras.");
        var samples = Num(a, "samples") ?? 1;
        var interval = Num(a, "intervalMs") ?? 300;
        if (!double.IsInteger(samples) || samples < 1 || samples * poses.Count > 12)
            throw new ToolException("Use a positive integer for samples and at most 12 images across all cameras.");
        if (!double.IsInteger(interval) || interval is < 1 or > 2000 || samples == 1 && a["intervalMs"] != null)
            throw new ToolException("intervalMs takes an integer from 1 to 2000 with two or more samples per camera.");
        var lines = poses.Select((pose, i) => pose is JsonArray { Count: 6 } p
            ? CameraCommand($"View {i + 1}", p[0], p[1], p[2], p[3], p[4], p[5])
            : throw new ToolException($"View {i + 1} needs [x,y,z,pitch,yaw,fovY].")).ToArray();
        var folder = Str(a, "out") is { Length: > 0 } path ? Path.GetFullPath(path, root.Path) : NewOutDir("camera_sheet");
        if (File.Exists(folder) || (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any()))
            throw new ToolException($"Choose a new or empty folder. {folder} already has content.");

        var paths = new string[lines.Length * (int)samples];
        var times = new JsonArray();
        var frame = new JsonObject { ["root"] = root.Path, ["name"] = ReqStr(a, "name"), ["width"] = (int)width };
        await using (var view = await CaptureView.Begin(a, level, ct))
        {
            await view.Prepare(Bool(a, "hud"), ct);
            for (var i = 0; i < lines.Length; i++)
            {
                await view.Send(lines[i], ct);
                var clock = Stopwatch.StartNew();
                for (var j = 0; j < (int)samples; j++)
                {
                    // Target elapsed time from the pose change, not from the
                    // previous PNG finishing. A slow capture can still run late.
                    var wait = j * (int)interval - (int)clock.ElapsedMilliseconds;
                    if (wait > 0) await Task.Delay(wait, ct);
                    var index = i * (int)samples + j;
                    var file = $"{index + 1:00}.png";
                    paths[index] = Path.Combine(folder, file);
                    frame["saveTo"] = paths[index];
                    var start = clock.ElapsedMilliseconds;
                    var shot = await Screenshot(frame, ct);
                    if (shot.IsError) return shot;
                    if (samples > 1)
                        times.Add(new JsonObject { ["camera"] = i + 1, ["file"] = file, ["targetMs"] = j * (int)interval,
                            ["startMs"] = start, ["endMs"] = clock.ElapsedMilliseconds });
                }
            }
            await view.CheckLevel(level, ct);
        }

        await File.WriteAllTextAsync(Path.Combine(folder, "cameras.json"), poses.ToJsonString(), ct);
        if (times.Count != 0)
            await File.WriteAllTextAsync(Path.Combine(folder, "timing.json"), times.ToJsonString(), ct);
        var size = Pictures.Limit(Num(a, "max_px"));
        var sheet = Pictures.Sheet(paths, Path.Combine(folder, "sheet.png"), size,
            columns: samples > 1 && samples <= 4 ? (int)samples : paths.Length <= 2 ? 1 : paths.Length <= 8 ? 2 : 3);
        var summary = samples == 1 ? $"{lines.Length} views" : $"{paths.Length} stills, {samples} per view (see timing.json)";
        var result = ToolResult.Text($"{summary} in {level}, in input order. {sheet}\n" +
            "Camera and overlays restored. Numbered PNGs and cameras.json are alongside the sheet.");
        Pictures.Attach(result, sheet, size);
        return result;
    }
}
