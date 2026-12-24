using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;

namespace MeshConvert.AutoRig;

// rig score: every score tool on a character, and on another version of it, side by side (README
// "One score of a character"). A row a measure: before, after, better / worse / same, or shown when
// the measure has no better (a body's size); no total. The other version is a mesh, or a git
// revision whose assets (assets/character, assets/prop, assets/weapon) are taken out into
// artifacts/temp/score/<rev>/ once. One picture: the worst places of each side, each drawn on
// both, the same clip at the same point of it, from the same camera.
public sealed class ScoreSide
{
    public string Label = "", Named = "";
    public ScoreTarget Target = new();
    public Rigged Body = null!, Dressed = null!;
    public ThroughScan.Scene Scene = null!;
    public TwistReport Twist = null!;
    public FaceReport Faces = null!;
    public ThroughReport Through = null!;
    public FootReport Feet = null!;
    public HeftReport Heft = null!;
    public RingReport Rings = null!;
    public FlickerReport Flicker = null!;
    public List<ScoreClip> Clips = [];
    public double Seconds;
}

public sealed class ScoreRow
{
    public string Tool = "", Measure = "";
    public float? Before, After;
    public int Lower;                           // 1: lower is better, -1: higher is better, 0: shown
    public string Format = "0.#";
    public float? Floor;                        // a lower-is-better number under its warning line on both sides reads the same: no fault either way
    public float? JudgeBefore, JudgeAfter;      // what the verdict compares when not the numbers shown (warns: fails and warns, so a fail become a warning is no worse)
    public string Verdict => (JudgeBefore ?? Before) is not { } b || (JudgeAfter ?? After) is not { } a || Lower == 0 ? "" :
        MathF.Abs(a - b) <= 0.02f * MathF.Max(MathF.Abs(a), MathF.Abs(b)) || a == b || (Floor is { } f && a < f && b < f) ? "same" : (a < b) == (Lower > 0) ? "better" : "worse";
}

public static class ScoreCompare
{
    public static ScoreSide Run(string path, string label, bool bare, string? kit, float? scale, string? only = null)
    {
        var watch = Stopwatch.StartNew();
        var target = ScoreTarget.Of(path, bare, kit);
        if (scale is { } s) target.Scale = s;
        var side = new ScoreSide { Label = label, Named = path, Target = target };
        side.Body = Rigged.Load(path);
        side.Dressed = Rigged.Load(target.Path);
        side.Scene = ThroughScan.Scene.Load(target.Path);
        side.Twist = TwistScan.Run(side.Body, ScoreClips.Load(side.Body, only));
        var clips = side.Clips = ScoreClips.Load(side.Dressed, only);
        side.Faces = FaceScan.Run(side.Dressed, clips, target.Scale);
        side.Through = ThroughScan.Run(side.Scene, only, target.Scale);
        side.Feet = FootScan.Run(side.Dressed, clips, target.Scale);
        side.Heft = HeftScan.Run(side.Scene, ScoreClips.Load(side.Scene.Rig, only), target.Scale, runSpeed: target.Speed);
        side.Rings = RingScan.Run(side.Body);
        side.Flicker = FlickerScan.Run(side.Dressed, clips, target.Scale);
        side.Seconds = watch.Elapsed.TotalSeconds;
        return side;
    }

    public static List<ScoreRow> Rows(ScoreSide? before, ScoreSide after)
    {
        var rows = new List<ScoreRow>();
        void Add(string tool, string measure, int lower, Func<ScoreSide, float?> read, string format = "0.#", float? floor = null) =>
            rows.Add(new ScoreRow { Tool = tool, Measure = measure, Lower = lower, Format = format, Floor = floor, Before = before != null ? read(before) : null, After = read(after) });
        // A tool's warns row, judged on its fails and warns together.
        void Warns(string tool, Func<ScoreSide, int> fails, Func<ScoreSide, int> warns)
        {
            Add(tool, "warns", 1, s => warns(s), "0");
            rows[^1].JudgeBefore = before != null ? fails(before) + warns(before) : null;
            rows[^1].JudgeAfter = fails(after) + warns(after);
        }
        static float? Max<T>(IEnumerable<T> items, Func<T, float> value) => items.Any() ? items.Max(value) : 0;
        static float? Clip(ScoreSide s, string name, Func<HeftClip, float?> value) => s.Heft.Clips.FirstOrDefault(c => c.Clip == name) is { } c ? value(c) : null;

        Add("twist", "fails", 1, s => s.Twist.Fails, "0");
        Warns("twist", s => s.Twist.Fails, s => s.Twist.Warns);
        Add("twist", "worst roll along an arm or leg (deg)", 1, s => Max(s.Twist.Chains, c => MathF.Abs(c.Total)), "0", TwistLimits.HeldWarn);
        Add("twist", "steepest roll (deg a radius)", 1, s => Max(s.Twist.Chains, c => c.Density), "0", TwistLimits.DensityWarn);
        Add("faces", "fails", 1, s => s.Faces.Fails, "0");
        Warns("faces", s => s.Faces.Fails, s => s.Faces.Warns);
        Add("faces", "worst patch (seen cm2 x frames)", 1, s => Max(s.Faces.Patches, p => p.Score), "0", FaceLimits.SeenWarn);
        Add("through", "fails", 1, s => s.Through.Fails, "0");
        Warns("through", s => s.Through.Fails, s => s.Through.Warns);
        Add("through", "worst patch (seen cm2 x frames)", 1, s => Max(s.Through.Patches, p => p.Score), "0", ThroughLimits.SeenWarn);
        Add("feet", "fails", 1, s => s.Feet.Fails, "0");
        Warns("feet", s => s.Feet.Fails, s => s.Feet.Warns);
        Add("feet", "worst slide in a contact (cm)", 1, s => Max(s.Feet.Contacts, c => c.SlideCm), "0.0", FootLimits.SlideWarn);
        Add("feet", "worst sink while down (cm)", 1, s => Max(s.Feet.Contacts, c => c.SinkCm), "0.0", FootLimits.SinkWarn);
        Add("heft", "fails", 1, s => s.Heft.Fails, "0");
        Warns("heft", s => s.Heft.Fails, s => s.Heft.Warns);
        Add("heft", "mass (kg)", 0, s => s.Heft.Kg, "0");
        Add("heft", "walk: hips' give after a footfall (% of the leg)", -1, s => Clip(s, "walk", c => c.DropPct), "0.0");
        Add("heft", "run: hips' give after a footfall (% of the leg)", -1, s => Clip(s, "run", c => c.DropPct), "0.0");
        Add("heft", "run in the game: a body this tall (m)", 0, s => Clip(s, "run", c => c.GameLike), "0.0");
        Add("rings", "fails", 1, s => s.Rings.Fails, "0");
        Warns("rings", s => s.Rings.Fails, s => s.Rings.Warns);
        Add("rings", "rings on the limbs", 1, s => s.Rings.Limbs.Sum(l => l.Rings.Count), "0");
        Add("rings", "upper arms' thickness change, the less (%)", -1, s => s.Rings.Limbs.Where(l => l.Limb.Contains("upper arm")).Select(l => (float?)l.Range * 100).DefaultIfEmpty(null).Min(), "0");
        Add("flicker", "fails", 1, s => s.Flicker.Fails, "0");
        Warns("flicker", s => s.Flicker.Fails, s => s.Flicker.Warns);
        Add("flicker", "worst patch (as on a man, x frames)", 1, s => Max(s.Flicker.Patches, p => p.Score), "0", FlickerLimits.Warn);
        return rows;
    }

    public static string Table(ScoreSide? before, ScoreSide after, List<ScoreRow> rows)
    {
        var sb = new StringBuilder();
        string Name(ScoreSide s) => $"{s.Label} ({s.Target.Path}, {s.Seconds:0} s)";
        sb.AppendLine(before != null ? $"score: {Name(before)} -> {Name(after)}" : $"score: {Name(after)}");
        sb.AppendLine($"  {"tool",-8} {"measure",-48} {(before != null ? $"{"before",9} " : "")}{"after",9}  {(before != null ? "" : "")}");
        foreach (var r in rows)
        {
            string V(float? v) => v is { } x ? x.ToString(r.Format, System.Globalization.CultureInfo.InvariantCulture) : "-";
            sb.AppendLine($"  {r.Tool,-8} {r.Measure,-48} {(before != null ? $"{V(r.Before),9} " : "")}{V(r.After),9}  {(before != null ? (r.Lower == 0 ? "shown" : r.Verdict) : "")}");
        }
        if (before != null)
        {
            var better = rows.Count(r => r.Verdict == "better");
            var worse = rows.Where(r => r.Verdict == "worse").Select(r => $"{r.Tool} {r.Measure}").ToList();
            sb.AppendLine($"  {better} rows better, {worse.Count} worse{(worse.Count > 0 ? $": {string.Join("; ", worse)}" : "")}");
        }
        return sb.ToString();
    }

    public static JsonObject Json(ScoreSide? before, ScoreSide after, List<ScoreRow> rows) => new()
    {
        ["after"] = after.Target.Path, ["before"] = before?.Target.Path,
        ["seconds"] = new JsonObject { ["after"] = Math.Round(after.Seconds, 1), ["before"] = before != null ? Math.Round(before.Seconds, 1) : null },
        ["rows"] = new JsonArray(rows.Select(r => (JsonNode)new JsonObject
        {
            ["tool"] = r.Tool, ["measure"] = r.Measure, ["before"] = r.Before is { } b ? Math.Round(b, 3) : null, ["after"] = r.After is { } a ? Math.Round(a, 3) : null,
            ["better"] = r.Lower switch { 1 => "lower", -1 => "higher", _ => "shown" }, ["verdict"] = r.Verdict,
        }).ToArray()),
    };

    // The worst places of each side (faces, through, twist: by their score), each drawn on both
    // sides at the same point of the same clip from the same camera.
    public static Canvas Sheet(ScoreSide? before, ScoreSide after, int each = 3, int size = 360)
    {
        static List<Fault> Worst(ScoreSide s, int n) =>
            s.Faces.Patches.Where(p => p.Level != "pass" && p.Spot != null).Select(p => (p.Score, p.Spot!))
                .Concat(s.Through.Patches.Where(p => p.Level != "pass" && p.Spot != null).Select(p => (p.Score, p.Spot!)))
                .Concat(s.Twist.Chains.Where(c => c.Level != "pass" && c.Spot != null).Select(c => (100f, c.Spot!)))
                .OrderByDescending(x => x.Item1).Take(n).Select(x => x.Item2).ToList();
        var tiles = new List<Canvas>();
        var sides = before != null ? new[] { before, after } : [after];
        foreach (var from in sides)
            foreach (var spot in Worst(from, each))
            {
                var view = RigDoctor.LookFrom(from.Dressed, spot);
                foreach (var side in sides)
                    tiles.Add(Tile(side, from, spot, view, size));
            }
        if (tiles.Count == 0) tiles.Add(RigRender.Shot(after.Dressed, RigRender.NamedView(after.Dressed, "front"), new ShotOptions { Width = size, Height = size, Caption = "nothing failed or warned" }));
        var title = before != null ? $"{before.Label} | {after.Label}: each side's worst, same camera" : $"{after.Label}: the worst places";
        return RigRender.Sheet(title, tiles, sides.Length);
    }

    private static Canvas Tile(ScoreSide side, ScoreSide from, Fault spot, View view, int size)
    {
        // The spot's clip at the same point of it on this side (clips of other lengths: the same share).
        var (clip, frame) = Split(spot.Where);
        Posed? posed = null;
        var where = "rest";
        if (clip != null)
        {
            var found = side.Clips.FirstOrDefault(c => c.Name == clip);
            if (found != null)
            {
                var fromFrames = from.Clips.FirstOrDefault(c => c.Name == clip)?.Play.Frames ?? found.Play.Frames;
                var f = side == from ? frame : (int)Math.Round(frame * (found.Play.Frames - 1) / (double)Math.Max(1, fromFrames - 1));
                f = Math.Clamp(f, 0, found.Play.Frames - 1);
                posed = found.Play.Skin(f);
                where = $"{clip}:{f}";
            }
            else where = $"no {clip}: at rest";
        }
        var mine = side == from;
        var o = new ShotOptions
        {
            Width = size, Height = size, Positions = posed?.P, Heads = posed?.Heads, Tails = posed?.Tails, Bones = false, Wire = false, CaptionScale = 2,
            Caption = string.Join('\n', $"{side.Label}{(mine ? $": {spot.Level.ToUpperInvariant()} {spot.Kind}" : "")}", mine ? spot.Joint : $"(where {from.Label} {spot.Kind})", where),
            Rings = mine ? [(spot.Look ?? spot.At, size * Math.Clamp(spot.Radius / MathF.Max(1e-4f, view.Radius) * 0.5f, 0.06f, 0.3f))] : null,
        };
        return RigRender.Shot(side.Dressed, view, o);
    }

    private static (string? Clip, int Frame) Split(string where)
    {
        var colon = where.LastIndexOf(':');
        if (colon <= 0) return (null, 0);
        var frame = where[(colon + 1)..].Split('-')[0];
        return int.TryParse(frame, out var f) ? (where[..colon], f) : (null, 0);
    }

    // A mesh as it was at a git revision: the assets taken out once into artifacts/temp/score/<commit>/
    // (the revision resolved to its commit first, so a moving name such as origin/main is never stale).
    public static string AtRevision(string mesh, string rev)
    {
        var full = Path.GetFullPath(mesh);
        var root = Ancestors(Path.GetDirectoryName(full)!).FirstOrDefault(d => Path.Exists(Path.Combine(d, ".git")))
                   ?? throw new ArgumentException($"--against {rev}: {mesh} is not in a git checkout (and no such file)");
        var rel = Path.GetRelativePath(root, full).Replace('\\', '/');
        if (Git(root, $"rev-parse --verify --short=12 \"{rev}^{{commit}}\"", out var commit, out var error) != 0)
            throw new ArgumentException($"--against {rev}: neither a file nor a git revision ({error})");
        var dir = Path.Combine(root, "artifacts", "temp", "score", commit);
        var at = Path.Combine(dir, rel);
        if (File.Exists(at)) return at;
        if (Git(root, $"cat-file -e {commit}:{rel}", out _, out _) != 0) throw new ArgumentException($"--against {rev}: {rel} is not in {commit}");
        Directory.CreateDirectory(dir);
        // The mesh's own folder and those its body, items and props are in.
        var folders = new[] { rel.Contains('/') ? rel[..rel.LastIndexOf('/')] : ".", "assets/character", "assets/prop", "assets/weapon" }
            .Where(f => Git(root, $"cat-file -e {commit}:{(f == "." ? "" : f)}", out _, out _) == 0).Distinct().ToArray();
        var tar = Path.Combine(dir, "assets.tar");
        if (Git(root, $"archive --format=tar -o \"{tar}\" {commit} {string.Join(' ', folders)}", out _, out error) != 0) throw new ArgumentException($"git archive {commit}: {error}");
        using (var untar = Process.Start(new ProcessStartInfo("tar", $"-xf \"{tar}\" -C \"{dir}\"") { UseShellExecute = false, RedirectStandardError = true })!)
        {
            untar.StandardError.ReadToEnd();
            untar.WaitForExit();
        }
        File.Delete(tar);
        if (!File.Exists(at)) throw new ArgumentException($"--against {rev}: {rel} is not in {commit}");
        return at;
    }

    private static IEnumerable<string> Ancestors(string dir)
    {
        for (var d = new DirectoryInfo(dir); d != null; d = d.Parent) yield return d.FullName;
    }

    private static int Git(string root, string args, out string output, out string error)
    {
        using var git = Process.Start(new ProcessStartInfo("git", $"-C \"{root}\" {args}") { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true })!;
        var read = git.StandardError.ReadToEndAsync();
        output = git.StandardOutput.ReadToEnd().Trim();
        error = read.Result.Trim();
        git.WaitForExit();
        return git.ExitCode;
    }
}
