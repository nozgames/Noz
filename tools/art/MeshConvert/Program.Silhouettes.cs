//
//  `MeshConvert silhouettes`: a list of characters in black beside each other, and which are taken for
//  each other (Silhouettes/).
//

using System.Globalization;
using System.Text.Json.Nodes;
using MeshConvert.Silhouettes;
using NoZ;

namespace MeshConvert;

public static partial class Program
{
    private static int SilhouettesCommand(string[] args)
    {
        const string usage = "silhouettes <name,name,...> | --line-up <name>  [--swap <name>=<file>[@<m>][,...]] [--out <folder>] [--at 12,25] [--screen 1080] [--scale 110] [--blind <seed> [--zoom 1]] [--strip <png> [--view three-quarter] [--pose idle]] [--json <file>]\n" +
                             "    (names as in art.cfg, `player` among them, or a line-up it names; or a .mesh or a picture of a front that isn't in the game yet; `name=<file>` puts it in one's place; everyone in black at true size, as small as a player sees them, and how far apart every two are: exit 2 when two would be taken for each other)";
        var (positional, opts) = Parse(args);
        var lineUp = Take(opts, "line-up");
        var swaps = Take(opts, "swap");
        var strip = Take(opts, "strip");
        var folder = Take(opts, "out");
        var at = Take(opts, "at");
        var screenText = Take(opts, "screen");
        var scaleText = Take(opts, "scale");
        var blind = Take(opts, "blind");
        var zoomText = Take(opts, "zoom");
        var view = Take(opts, "view") ?? "three-quarter";
        var pose = Take(opts, "pose") ?? "idle";
        var json = Take(opts, "json");
        NoMore(opts);
        static List<string> Words(string text) => [.. text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
        static float Number(string text) => float.Parse(text, CultureInfo.InvariantCulture);
        var root = Project.Current.Root;
        var list = positional.SelectMany(Words).ToList();
        if (lineUp != null) list = [.. Cast.LineUp(lineUp), .. list];
        if (list.Count == 0) throw new ArgumentException(usage);
        var screen = screenText == null ? LineUpLimits.Screen : int.Parse(screenText, CultureInfo.InvariantCulture);
        var metres = at == null ? LineUpLimits.Metres : [.. Words(at).Select(Number)];
        var scale = scaleText == null ? 110 : Number(scaleText);
        var cast = Cast.Load(list, swaps == null ? [] : Words(swaps));
        if (lineUp != null && positional.Count == 0) cast = [.. cast.OrderBy(f => f.Top)];       // from small to large; a list keeps its order
        var result = new JsonObject
        {
            ["figures"] = new JsonArray([.. cast.Select(f => (JsonNode)new JsonObject { ["id"] = f.Id, ["name"] = f.Label, ["stands"] = Math.Round(f.Stands, 2), ["height"] = Math.Round(f.Height, 2), ["file"] = Path.GetRelativePath(root, f.Path).Replace('\\', '/') })]),
        };
        result["files"] = new JsonArray([.. cast.SelectMany(f => f.Files).Select(f => Path.GetRelativePath(root, f).Replace('\\', '/')).Distinct().Order(StringComparer.Ordinal).Select(f => (JsonNode)f)]);
        if (strip != null)
        {
            // Only the cut out picture: no sheets, no pairs.
            result["strip"] = LineUp.Strip(cast, strip, pose, Words(view), scale);
            result["picture"] = Path.GetFullPath(strip);
            if (json != null) File.WriteAllText(json, result.ToJsonString(Indented));
            Log.Info($"RESULT {result.ToJsonString()}");
            return 0;
        }
        folder ??= Path.Combine(root, "artifacts", "temp", "silhouettes");
        var pictures = new JsonArray();
        string File_(string name) { var path = Path.GetFullPath(Path.Combine(folder, name)); pictures.Add(path); return path; }
        var shapes = new JsonArray();
        foreach (var one in Cast.Poses) foreach (var row in LineUp.Big(cast, one, File_($"{one}.png"), scale).ToList()) shapes.Add(row!.DeepClone());
        LineUp.Small(cast, File_("small.png"), metres, screen, 1);
        LineUp.Small(cast, File_("small_x4.png"), metres, screen, 4);
        var far = metres.Max();
        if (blind != null)
        {
            var (seed, zoom) = (int.Parse(blind, CultureInfo.InvariantCulture), zoomText == null ? 1 : int.Parse(zoomText, CultureInfo.InvariantCulture));
            result["blind"] = LineUp.Blind(cast, File_("blind.png"), far, screen, seed, zoom, false);
            result["blindOneSize"] = LineUp.Blind(cast, File_("blind_one_size.png"), far, screen, seed + 1, zoom, true);
        }
        var pairs = LineUp.Pairs(cast, far, screen);
        result["shapes"] = shapes;
        result["pairs"] = new JsonArray([.. pairs.Select(p => (JsonNode)new JsonObject
        {
            ["level"] = LineUpLimits.Level(p.Sized, p.Shape), ["a"] = p.A, ["b"] = p.B, ["shape"] = Math.Round(p.Shape, 3), ["view"] = p.View, ["pose"] = p.Pose, ["sized"] = Math.Round(p.Sized, 3), ["sizedView"] = p.SizedView, ["sizedPose"] = p.SizedPose,
        })]);
        result["pictures"] = pictures;
        if (pairs.Count > 0) Log.Info(LineUp.Table(pairs, far, 12));
        foreach (var p in pictures) Log.Info($"{p}");
        if (json != null) File.WriteAllText(json, result.ToJsonString(Indented));
        Log.Info($"RESULT {result.ToJsonString()}");
        return pairs.Any(p => LineUpLimits.Level(p.Sized, p.Shape) == "FAIL") ? 2 : 0;
    }
}
