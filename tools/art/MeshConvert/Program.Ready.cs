//
//  rig ready: a character's checklist (Score/Ready.cs), and the looks
//  and waivers recorded on its rows. Exit 2 when not ready; 3 when a record is refused.
//

using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using NoZ;

namespace MeshConvert;

public static partial class Program
{
    private const string RigReadyUsage =
        "rig ready <rigged.mesh> [--game run.json] [--all 1] [--clips a,b] [--json file] [--records file] [--bare 1 | --kit <kit.mesh>] [--scale s]   (the checklist: PASS, FAIL or LOOK a row, worst first, each with what shows it and what fixes it; exit 2 unless no FAIL and no LOOK)\n" +
        "rig ready look <rigged.mesh> <row id> pass|fail --line \"<what was seen>\" --picture <png> [--who <name>] [--records file] [--bare 1 | --kit <kit.mesh>]   (a look at a LOOK row, kept against the hash of the files it is about; not by whoever made them)\n" +
        "rig ready waive <rigged.mesh> <row id> --reason \"<why>\" --word \"<whose word, when>\" [--who <name>] [--records file] [--bare 1 | --kit <kit.mesh>]   (a FAIL or LOOK row let through, for these files; not by whoever made them)";

    private static int RigReadyCommand(string[] args)
    {
        if (args.Length > 0 && args[0] is "look" or "waive") return RigReadyRecordCommand(args[0], args[1..]);
        var (positional, opts) = Parse(args);
        if (positional.Count != 1) throw new ArgumentException(RigReadyUsage);
        var game = Take(opts, "game");
        var all = Num(opts, "all", 0) != 0;
        var only = Take(opts, "clips");
        var json = Take(opts, "json");
        var records = Take(opts, "records");
        var bare = Num(opts, "bare", 0) != 0;
        var kit = Take(opts, "kit");
        var scale = Take(opts, "scale") is { } sc ? float.Parse(sc, System.Globalization.CultureInfo.InvariantCulture) : (float?)null;
        NoMore(opts);
        var report = Ready.Run(positional[0], bare, kit, scale, only, game, records);
        Log.Info(Ready.Table(report, all).TrimEnd());
        var result = Ready.Json(report);
        if (json != null) File.WriteAllText(json, result.ToJsonString(Indented));
        Log.Info($"RESULT {result.ToJsonString()}");
        return report.Ready ? 0 : 2;
    }

    private static int RigReadyRecordCommand(string what, string[] args)
    {
        var (positional, opts) = Parse(args);
        var look = what == "look";
        if (positional.Count != (look ? 3 : 2) || look && positional[2] is not ("pass" or "fail")) throw new ArgumentException(RigReadyUsage);
        var (mesh, id) = (positional[0], positional[1]);
        var line = look ? Take(opts, "line") : null;
        var picture = look ? Take(opts, "picture") : null;
        var reason = look ? null : Take(opts, "reason");
        var word = look ? null : Take(opts, "word");
        var who = Take(opts, "who");
        var records = Take(opts, "records");
        var bare = Num(opts, "bare", 0) != 0;
        var kit = Take(opts, "kit");
        NoMore(opts);
        if (look && (string.IsNullOrWhiteSpace(line) || picture == null)) throw new ArgumentException("a look needs --line (what was seen) and --picture (what it was seen on)");
        if (look && !File.Exists(picture)) throw new ArgumentException($"--picture {picture}: no such file");
        if (!look && (string.IsNullOrWhiteSpace(reason) || string.IsNullOrWhiteSpace(word))) throw new ArgumentException("a waiver needs --reason and --word (whose word it was, and when)");
        Ready.OnItsBody(ref mesh, ref kit, bare);
        var target = ScoreTarget.Of(mesh, bare, kit);
        var scene = ThroughScan.Scene.Load(target.Path);
        var hashes = new Ready.Hashes(mesh, target.Path, scene);
        if (hashes.For(id) is not { } about)
            throw new ArgumentException($"no row {id}: ids are rest.*, rig.*, clip.<clip>.*, look.clip.<clip>, game.*, look.* (clips: {string.Join(", ", hashes.Clips)}); `rig ready` lists them");
        var character = Path.GetFileNameWithoutExtension(target.Path);
        var file = records ?? ReadyRecords.DefaultFile(target.Path, character);
        var root = ReadyRecords.Root(target.Path);
        who ??= root != null ? ReadyRecords.Branch(root) : null;
        if (who == null) throw new ArgumentException("--who: who is recording it (no branch to take it from)");
        var maker = ReadyRecords.Maker(about.Files);
        if (maker != null && string.Equals(ReadyRecords.Short(who), maker, StringComparison.OrdinalIgnoreCase))
        {
            Log.Error($"refused: {who} made these files ({string.Join(", ", about.Files.Select(Path.GetFileName))}); the maker can't record a {what} on its own work");
            return 3;
        }
        var entry = new JsonObject { ["row"] = id, ["hash"] = about.Hash, ["who"] = who, ["maker"] = maker, ["at"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture) };
        if (look)
        {
            entry["verdict"] = positional[2];
            entry["line"] = line;
            entry["picture"] = root != null && Path.GetFullPath(picture!).StartsWith(root, StringComparison.OrdinalIgnoreCase) ? Path.GetRelativePath(root, Path.GetFullPath(picture!)).Replace('\\', '/') : Path.GetFullPath(picture!);
        }
        else
        {
            entry["reason"] = reason;
            entry["word"] = word;
        }
        ReadyRecords.Record(file, look ? "looks" : "waivers", entry);
        Log.Info($"recorded {what} on {id} for files {about.Hash} by {who} (made by {maker ?? "unknown"}) in {file}");
        Log.Info($"RESULT {entry.ToJsonString()}");
        return 0;
    }
}
