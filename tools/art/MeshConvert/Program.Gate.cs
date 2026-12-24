//  `MeshConvert gate` and `rig fix`: an in-place change scored before and after (`rig score`'s
//  rows), its files put back when a row got worse (README "Fixing by the score").

using System.Globalization;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using NoZ;

namespace MeshConvert;

public static partial class Program
{
    private const string GateUsage =
        "MeshConvert gate <character.mesh> [--clips a,b] [--force 1] [--dry 1] [--bare 1 | --kit <kit.mesh>] [--scale s] [--json file] -- <in-place command line>\n" +
        "  the command (weights, move, gradient, close, rig weight, garment's in-place verbs) run between two scores of the character (rig score's rows);\n" +
        "  every file beside each .mesh it names (<name>.*) put back when a row got worse or none got better (exit 3), unless --force 1; --dry 1 always puts them back";

    private const string RigFixUsage =
        "MeshConvert rig fix <character.mesh> faces|through <rank> [--clips a,b] [--plan 1] [--force 1] [--dry 1] [--bare 1 | --kit <kit.mesh>] [--scale s] [--json file]\n" +
        "  the rank-th patch that warns or fails in rig faces / rig through (their tables' order) turned into the in-place command that fixes it, run through gate;\n" +
        "  --plan 1: only say the command and the file it changes; a patch no command fixes safely: what to do by hand (exit 0, nothing written)";

    private sealed record GateOptions(string Mesh, string? Clips, bool Force, bool Dry, bool Bare, string? Kit, float? Scale, string? Json);

    private static GateOptions GateOptionsOf(string mesh, Dictionary<string, string> opts) => new(mesh, Take(opts, "clips"), Flag(opts, "force") ?? false, Flag(opts, "dry") ?? false,
        Num(opts, "bare", 0) != 0, Take(opts, "kit"), Take(opts, "scale") is { } sc ? float.Parse(sc, CultureInfo.InvariantCulture) : null, Take(opts, "json"));

    private static int GateCommand(string[] args)
    {
        var split = Array.IndexOf(args, "--");
        if (split < 0 || split == args.Length - 1) throw new ArgumentException(GateUsage);
        var (positional, opts) = Parse(args[..split]);
        if (positional.Count != 1) throw new ArgumentException(GateUsage);
        var o = GateOptionsOf(positional[0], opts);
        NoMore(opts);
        var line = args[(split + 1)..];
        return Gate(o, line, null, null, null);
    }

    // The files a command line can change: each existing .mesh it names and every `<name>.*` beside it.
    private static List<string> GateFiles(IEnumerable<string> line)
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var word in line)
        {
            if (!word.EndsWith(".mesh", StringComparison.OrdinalIgnoreCase) || !File.Exists(word)) continue;
            var full = Path.GetFullPath(word);
            var name = Path.GetFileNameWithoutExtension(full);
            foreach (var f in Directory.EnumerateFiles(Path.GetDirectoryName(full)!, name + ".*"))
                if (Path.GetFileName(f).StartsWith(name + ".", StringComparison.OrdinalIgnoreCase)) files.Add(f);
        }
        return [.. files.Order(StringComparer.OrdinalIgnoreCase)];
    }

    // aim: a row of its own (the patch fixed, before and after) that must come out better.
    private static int Gate(GateOptions o, string[] line, ScoreSide? scored, JsonObject? extra, (string Measure, Func<ScoreSide, float?> Read)? aim)
    {
        if (line.Length == 0 || line[0] is "gate" || (line[0] == "rig" && line.Length > 1 && line[1] == "fix"))
            throw new ArgumentException("gate: give an in-place command after --");
        var files = GateFiles(line);
        if (files.Count == 0) throw new ArgumentException($"gate: `{string.Join(' ', line)}` names no .mesh that exists: nothing to put back if it goes wrong");
        var saved = files.ToDictionary(f => f, File.ReadAllBytes);
        void PutBack()
        {
            foreach (var (f, bytes) in saved) File.WriteAllBytes(f, bytes);
            foreach (var f in GateFiles(line)) if (!saved.ContainsKey(f)) File.Delete(f);
        }
        var before = scored ?? ScoreCompare.Run(o.Mesh, "before", o.Bare, o.Kit, o.Scale, o.Clips);
        int code;
        ScoreSide after;
        try
        {
            Log.Info($"gate: {string.Join(' ', line.Select(w => w.Contains(' ') ? $"\"{w}\"" : w))}");
            code = Dispatch(line);
            if (code != 0)
            {
                PutBack();
                Log.Error($"gate: the command ended with exit {code}: its files are as they were");
                return code;
            }
            after = ScoreCompare.Run(o.Mesh, "after", o.Bare, o.Kit, o.Scale, o.Clips);
        }
        catch
        {
            PutBack();
            throw;
        }
        var rows = ScoreCompare.Rows(before, after);
        ScoreRow? aimed = null;
        if (aim is { } a)
        {
            aimed = new ScoreRow { Tool = "fix", Measure = a.Measure, Lower = 1, Format = "0", Before = a.Read(before), After = a.Read(after) };
            rows.Insert(0, aimed);
        }
        var worse = rows.Where(r => r.Verdict == "worse").ToList();
        var better = rows.Where(r => r.Verdict == "better").ToList();
        var changed = files.Where(f => !File.ReadAllBytes(f).AsSpan().SequenceEqual(saved[f])).ToList();
        var hit = aimed == null ? better.Count > 0 : aimed.Verdict == "better";
        var kept = !o.Dry && changed.Count > 0 && (o.Force || (worse.Count == 0 && hit));
        if (!kept) PutBack();
        var outcome = changed.Count == 0 ? "nothing changed" : o.Dry ? "dry run: put back" : kept ? (worse.Count > 0 ? "written (forced: rows worse)" : "written")
            : worse.Count > 0 ? "refused: rows worse, put back" : aimed != null ? "refused: the patch is no better, put back" : "refused: no row better, put back";
        Log.Info(ScoreCompare.Table(before, after, rows).TrimEnd());
        Log.Info(outcome);
        var result = extra ?? new JsonObject();
        result["command"] = new JsonArray(line.Select(w => (JsonNode)w).ToArray());
        result["changed"] = new JsonArray(changed.Select(f => (JsonNode)f).ToArray());
        result["outcome"] = outcome;
        result["written"] = kept;
        result["worse"] = new JsonArray(worse.Select(r => (JsonNode)$"{r.Tool} {r.Measure}").ToArray());
        result["better"] = new JsonArray(better.Select(r => (JsonNode)$"{r.Tool} {r.Measure}").ToArray());
        result["score"] = ScoreCompare.Json(before, after, rows);
        if (o.Json != null) File.WriteAllText(o.Json, result.ToJsonString(Indented));
        Log.Info($"RESULT {result.ToJsonString()}");
        return kept || o.Dry || changed.Count == 0 ? 0 : 3;
    }

    private static int RigFixCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 3 || positional[1] is not ("faces" or "through") || !int.TryParse(positional[2], out var rank)) throw new ArgumentException(RigFixUsage);
        var o = GateOptionsOf(positional[0], opts);
        var planOnly = Flag(opts, "plan") ?? false;
        NoMore(opts);
        var before = ScoreCompare.Run(o.Mesh, "before", o.Bare, o.Kit, o.Scale, o.Clips);
        var plan = positional[1] == "faces" ? RigFix.Faces(before.Scene, before.Faces, rank) : RigFix.Through(before.Scene, before.Through, rank);
        Log.Info($"{positional[1]} {rank}: {plan.Patch}");
        Log.Info($"  {plan.Why}");
        var result = new JsonObject
        {
            ["patch"] = plan.Patch, ["why"] = plan.Why, ["target"] = plan.Target,
            ["plan"] = new JsonArray(plan.Command.Select(w => (JsonNode)w).ToArray()), ["byHand"] = plan.Command.Count == 0,
        };
        if (planOnly || plan.Command.Count == 0)
        {
            if (plan.Command.Count > 0) Log.Info($"  MeshConvert {string.Join(' ', plan.Command.Select(w => w.Contains(' ') ? $"\"{w}\"" : w))}");
            if (o.Json != null) File.WriteAllText(o.Json, result.ToJsonString(Indented));
            Log.Info($"RESULT {result.ToJsonString()}");
            return 0;
        }
        Func<ScoreSide, float?> read = positional[1] == "faces"
            ? s => plan.Again(s.Faces.Patches.Select(p => (p.Kind, p.Part, p.Spot, p.Score)))
            : s => plan.Again(s.Through.Patches.Select(p => (p.Kind, p.Part, p.Spot, p.Score)));
        return Gate(o, [.. plan.Command], before, result, ($"the patch: {plan.Kind} {plan.Part} (its score)", read));
    }
}
