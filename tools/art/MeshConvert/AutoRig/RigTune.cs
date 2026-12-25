// `rig tune`: the settings that matter at one joint, tried against the doctor's numbers.
//
// A joint the doctor faults has a handful of things that can be changed: how wide the bone above
// hands over to it (blend), how long the bone above is when that bone is a collar (above), how far
// the bone's heat reaches (reach), and where the joint sits (place). Each is tried in turn on a
// copy of the mesh in a work folder: the recipe changed, the rig made again, the doctor run on the
// test poses and on the clips. A setting is kept when the joint's own numbers get better and
// nothing else gets worse:
//
//   - the joint's cost is its worst case over every pose and clip frame: the largest of its
//     measures as a share of its limit, plus a quarter of the others;
//   - in the test poses no measure of the joint may cross a limit it was under, nor its cost there
//     rise (the poses are the clean cases: a gain in a clip is not paid for with a corner in the T-pose);
//   - nothing else may get a fault of the doctor's it did not have, and no fault it has may grow
//     by more than a tenth (faults that are a clip's or a pose's own are not counted).
//
// The order of the settings and of their values is fixed, so two runs try the same things in the
// same order; the time limit only cuts the list short, and the result says so. Nothing is written
// to the mesh or its recipe unless asked: the result is the settings, as commands.
//
// After a joint moves, the clips are played with their own keys on the new rest pose (keys are
// turns relative to rest, so this is close); the real clips have to be made again from their source.
using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;

namespace MeshConvert.AutoRig;

public sealed class TuneOptions
{
    public string Mesh = "";
    public List<string> Joints = [];            // none: every body joint the doctor fails
    public List<string> Knobs = ["above", "blend", "reach", "place"];
    public List<PoseDef> Poses = [];
    public bool Clips = true;
    public string? ClipsFrom;                   // judge with the clips this mesh lists (a character built on the body)
    public bool Mirror = true;
    public double Seconds = 120;
    public bool Write;
    public string? Sheet;
    public PaintedMode Painted = PaintedMode.Default;   // weights painted by hand: kept in every setting tried (Replace: tuned and written without them)
    public string Hard = "guard";               // the poses marked hard: guard (a setting that makes one worse is refused) | report (kept, and said)
    public double HardSlack = RigTune.HardSlack;        // the tolerances of --hard guard (and of what --hard report says)
    public float HardScoreDrop = RigTune.HardScoreDrop;
    public Action<string> Log = _ => { };
}

public sealed class TuneNumbers
{
    public double Cost, PoseCost;
    public (float Value, string Where) Volume, Stretch, Crease, Ridge;
    public float Jump;
    public float PoseVolume, PoseStretch, PoseCrease, PoseRidge;
    public double HardCost;                     // the same in the poses marked hard (not in Cost or PoseCost)
    public float HardVolume, HardStretch = 1, HardCrease, HardRidge;
    public float Off = float.NaN;               // `joints centred`: the bone's line off its limb's section centre, in radii (weighed in the costs past its warning)
    public bool Fails;

    public JsonObject Json() => new()
    {
        ["cost"] = Math.Round(Cost, 3), ["poseCost"] = Math.Round(PoseCost, 3), ["fails"] = Fails,
        ["hard"] = new JsonObject { ["cost"] = Math.Round(HardCost, 3), ["volume"] = Math.Round(HardVolume, 3), ["stretch"] = Math.Round(HardStretch, 2), ["crease"] = Math.Round(HardCrease, 2), ["ridge"] = Math.Round(HardRidge, 2) },
        ["offCentre"] = float.IsNaN(Off) ? null : Math.Round(Off, 3),
        ["volume"] = Math.Round(Volume.Value, 3), ["volumeAt"] = Volume.Where ?? "", ["stretch"] = Math.Round(Stretch.Value, 2), ["stretchAt"] = Stretch.Where ?? "",
        ["crease"] = Math.Round(Crease.Value, 2), ["creaseAt"] = Crease.Where ?? "", ["ridge"] = Math.Round(Ridge.Value, 2), ["ridgeAt"] = Ridge.Where ?? "", ["jump"] = Math.Round(Jump, 3),
        ["poses"] = new JsonObject { ["volume"] = Math.Round(PoseVolume, 3), ["stretch"] = Math.Round(PoseStretch, 2), ["crease"] = Math.Round(PoseCrease, 2), ["ridge"] = Math.Round(PoseRidge, 2) },
    };

    public string Line() => FormattableString.Invariant(
        $"cost {Cost:0.00} (poses {PoseCost:0.00}): volume {Volume.Value:+0.00;-0.00} at {Volume.Where}, stretch x{Stretch.Value:0.0}, crease {Crease.Value:0.0}, ridge {Ridge.Value:0.0}, jump {Jump:0.00}; in the poses volume {PoseVolume:+0.00;-0.00}, crease {PoseCrease:0.0}, ridge {PoseRidge:0.0}");
}

public sealed class TuneTry
{
    public string Joint = "", Knob = "", Value = "", Verdict = "";
    public string? Hard;                        // what it would make worse in the poses marked hard (--hard report: said, not refused)
    public bool Kept;
    public TuneNumbers Numbers = new();
}

public sealed class TuneResult
{
    public string Mesh = "";
    public List<string> Joints = [];
    public Dictionary<string, TuneNumbers> Before = new(StringComparer.Ordinal), After = new(StringComparer.Ordinal);
    public List<TuneTry> Tries = [];
    public List<string> Commands = [];
    public List<string> Notes = [];
    public bool Cut, Written, Moved;
    public string? Sheet;
    public double Seconds;
    public bool StillFails => After.Values.Any(n => n.Fails);

    public JsonObject Json()
    {
        static JsonObject Of(Dictionary<string, TuneNumbers> d)
        {
            var o = new JsonObject();
            foreach (var (name, n) in d) o[name] = n.Json();
            return o;
        }
        return new JsonObject
        {
            ["mesh"] = Mesh, ["joints"] = new JsonArray(Joints.Select(j => (JsonNode)j).ToArray()), ["result"] = Commands.Count == 0 ? "nothing better" : StillFails ? "better, still fails" : "better",
            ["before"] = Of(Before), ["after"] = Of(After), ["commands"] = new JsonArray(Commands.Select(c => (JsonNode)c).ToArray()),
            ["written"] = Written, ["jointsMoved"] = Moved, ["sheet"] = Sheet, ["tried"] = Tries.Count, ["cutShort"] = Cut, ["seconds"] = Math.Round(Seconds, 1),
            ["notes"] = new JsonArray(Notes.Select(c => (JsonNode)c).ToArray()),
            ["tries"] = new JsonArray(Tries.Select(t => (JsonNode)new JsonObject { ["joint"] = t.Joint, ["knob"] = t.Knob, ["value"] = t.Value, ["kept"] = t.Kept, ["verdict"] = t.Verdict, ["hard"] = t.Hard, ["numbers"] = t.Numbers.Json() }).ToArray()),
        };
    }
}

public static class RigTune
{
    public const double Better = 0.02;          // a cost must fall by this much to count
    public const double Slack = 0.05;           // and may rise by this much in the test poses without counting (2 % of a joint's volume)
    public const float Grow = 1.1f;             // a fault elsewhere may grow by this much without counting
    public static readonly float[] BlendWidths = [1f, 1.5f, 2f, 3f];    // in the joint's radii
    public static readonly float[] AboveShares = [0.3f, 0.5f, 0.65f];   // of the way from the collar's joint to the arm's
    public static readonly float[] Reaches = [0.8f, 1.25f, 1.5f];
    public const float PlaceStep = 0.5f;        // radii
    public const int Rounds = 2;
    private const int Beside = 6;               // settings tried side by side
    // The poses marked hard (overhead_hard): no clip asks for them, so they are not in the costs, but
    // a setting may not make one worse beyond these (--hard guard), or it is said (--hard report).
    public const double HardSlack = 0.05;       // the joint's cost in those poses may rise this much
    public const float HardScoreDrop = 1f;      // a hard pose's score (rig pose) may fall this many points
    public const double CentredWeight = 0.25;   // `joints centred` in the costs: this much at its failing value (CentredCost)

    private sealed class State
    {
        public Recipe Recipe = new();
        public Rigged Rig = new();
        public DoctorReport Report = new();
        public Dictionary<string, TuneNumbers> Numbers = new(StringComparer.Ordinal);
        public Dictionary<string, float> HardScores = new(StringComparer.Ordinal);
        public List<(string Key, string Command)> Commands = [];
    }

    // `joints centred` weighed while it only warns, a veto when it fails: nothing under its warning,
    // then up to a quarter of a limit's worth at its failing value. A tie-breaker, not a verdict: what
    // an off-centre bone does in a bend or a roll is in the doctor's numbers already, and the
    // hand-made references' upper arms read 0.92 to 1.25 on it.
    private static double CentredCost(float off) => float.IsNaN(off) ? 0 : CentredWeight * Math.Max(0, off - RigCheck.CentredWarn) / (RigCheck.CentredFail - RigCheck.CentredWarn);

    private static double Cost(float volume, float stretch, float crease, float ridge, float jump)
    {
        double[] all =
        [
            Math.Abs(volume) / DoctorLimits.VolumeFail, stretch / DoctorLimits.StretchFail, 0.5 * crease / DoctorLimits.CreaseWarn,
            0.5 * ridge / DoctorLimits.RidgeWarn, 0.5 * jump / DoctorLimits.JumpWarn,
        ];
        var max = all.Max();
        return max + 0.25 * (all.Sum() - max);
    }

    private static string Twin(string name) => Recipe.Other(name);
    private static string N(float v) => v.ToString("0.####", CultureInfo.InvariantCulture);
    private static string MeshArg(string path) => path.Contains(' ') ? $"\"{path}\"" : path;

    public static TuneResult Run(TuneOptions o)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var meshPath = Path.GetFullPath(o.Mesh);
        var first = Rigged.Load(meshPath);
        if (first.Recipe == null)
            throw new ArgumentException($"no recipe beside {meshPath}: tune the mesh `rig` made (the body), then `rig carry` it into the character (--clips-from <character.mesh> judges with that one's clips)");
        var result = new TuneResult { Mesh = meshPath.Replace('\\', '/') };
        // Weights painted by hand: taken into the recipe the tuning starts from, so every setting
        // is tried with them in place (they are the last weight step: no setting moves them).
        var start = Recipe.Parse(first.Recipe.Write(), AutoRigger.RecipePathFor(meshPath));
        var taken = RigPaint.TakeIn(first.File, start, o.Painted, out var unmarked);
        if (unmarked)
            throw new ArgumentException($"{Path.GetFileName(meshPath)} has no marks of what `rig` wrote: run `MeshConvert rig {MeshArg(meshPath)} --painted keep` first (it tells the weights painted by hand from the recipe's and marks the mesh), then tune");
        if (o.Painted == PaintedMode.Replace)
        {
            if (start.Painted.Count + taken > 0) result.Notes.Add($"--painted replace: the {start.Painted.Count} vertices painted by hand were left out of the tuning{(o.Write ? " and get the recipe's weights" : "")}");
            start.Painted.Clear();
        }
        else if (start.Painted.Count > 0)
            result.Notes.Add($"{start.Painted.Count} vertices have weights painted by hand{(taken > 0 ? $" ({taken} since the last rig run, taken into the recipe)" : "")}: every setting was tried with them in place, and no setting moves them (`rig painted` lists them)");
        var work = Path.Combine(Path.GetTempPath(), "meshconvert_tune_" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(work);
        var clipsFrom = Path.GetFullPath(o.ClipsFrom ?? meshPath);
        var poses = o.Poses.Where(p => !p.Hard).ToList();
        var hard = o.Poses.Where(p => p.Hard).ToList();
        if (hard.Count > 0)
            result.Notes.Add(FormattableString.Invariant($"the poses marked hard ({string.Join(", ", hard.Select(p => p.Name))}): {(o.Hard == "guard" ? "guarded" : "reported, not guarded (--hard report)")}: a setting may not take a tuned joint's measure there past a limit it was under, raise its cost there by more than {o.HardSlack:0.00}, or take the pose's score down by more than {o.HardScoreDrop:0.#}"));
        try
        {
            var folders = 0;
            State Evaluate(Recipe recipe, List<(string Key, string Command)> commands, HashSet<string> targets)
            {
                // A folder of its own: several are tried side by side.
                var workMesh = Path.Combine(Directory.CreateDirectory(Path.Combine(work, Interlocked.Increment(ref folders).ToString(CultureInfo.InvariantCulture))).FullName, Path.GetFileName(meshPath));
                File.Copy(meshPath, workMesh, true);
                if (File.Exists(meshPath + ".meta")) File.Copy(meshPath + ".meta", workMesh + ".meta", true);
                File.WriteAllText(AutoRigger.RecipePathFor(workMesh), recipe.Write());
                AutoRigger.Run(new RigOptions { In = workMesh, Out = workMesh, Painted = PaintedMode.Recipe, Log = _ => { } });
                var state = new State { Recipe = recipe, Rig = Rigged.Load(workMesh), Commands = commands };
                state.Report = RigDoctor.Run(state.Rig, new DoctorOptions { Poses = o.Poses, Clips = o.Clips, ClipsFrom = clipsFrom });
                Read(state, targets);
                return state;
            }

            // The targets' numbers in every pose.
            void Read(State state, HashSet<string> targets)
            {
                var zones = state.Report.Joints.Values.Select(w => w.Zone).ToList();
                var hardPosed = hard.Select(p => (Pose: p, Posed: PoseTest.Apply(state.Rig, p))).ToList();
                foreach (var (pose, posed) in hardPosed) state.HardScores[pose.Name] = PoseTest.Measure(state.Rig, pose, posed, zones).Score;
                var centred = RigProbe.Joints(state.Rig);
                foreach (var (name, w) in state.Report.Joints)
                {
                    if (w.Zone.Minor || !targets.Contains(name)) continue;
                    var n = new TuneNumbers { Cost = Cost(w.Volume.Value, w.Stretch.Value, w.Crease.Value, w.Ridge.Value, w.Zone.Jump), Volume = w.Volume, Stretch = w.Stretch, Crease = w.Crease, Ridge = w.Ridge, Jump = w.Zone.Jump };
                    n.PoseStretch = 1;
                    foreach (var pose in poses)
                    {
                        var r = JointScan.Read(state.Rig, w.Zone, PoseTest.Apply(state.Rig, pose));
                        if (r.Bend < JointScan.MinBend) continue;
                        if (MathF.Abs(r.Volume) > MathF.Abs(n.PoseVolume)) n.PoseVolume = r.Volume;
                        n.PoseStretch = MathF.Max(n.PoseStretch, r.Stretch);
                        n.PoseCrease = MathF.Max(n.PoseCrease, r.CreaseLength);
                        n.PoseRidge = MathF.Max(n.PoseRidge, r.RidgeLength);
                    }
                    n.PoseCost = Cost(n.PoseVolume, n.PoseStretch, n.PoseCrease, n.PoseRidge, n.Jump);
                    foreach (var (_, posed) in hardPosed)
                    {
                        var r = JointScan.Read(state.Rig, w.Zone, posed);
                        if (r.Bend < JointScan.MinBend) continue;
                        if (MathF.Abs(r.Volume) > MathF.Abs(n.HardVolume)) n.HardVolume = r.Volume;
                        n.HardStretch = MathF.Max(n.HardStretch, r.Stretch);
                        n.HardCrease = MathF.Max(n.HardCrease, r.CreaseLength);
                        n.HardRidge = MathF.Max(n.HardRidge, r.RidgeLength);
                    }
                    n.HardCost = Cost(n.HardVolume, n.HardStretch, n.HardCrease, n.HardRidge, n.Jump);
                    // Off its limb's centre: weighed in both costs past the rule's warning.
                    n.Off = centred.Find(r => r.Name == name)?.Off ?? float.NaN;
                    n.Cost += CentredCost(n.Off);
                    n.PoseCost += CentredCost(n.Off);
                    // The doctor lists a mirrored pair's fault once, under the worse side.
                    n.Fails = state.Report.Faults.Any(f => f.Level == "fail" && f.Kind != "check" && (f.Joint == name || f.Joint == Twin(name) && f.Text.Contains($"({name} the same", StringComparison.Ordinal)));
                    state.Numbers[name] = n;
                }
            }

            Recipe Clone(Recipe r) => Recipe.Parse(r.Write(), AutoRigger.RecipePathFor(meshPath));

            // ---- which joints ----
            var all = new HashSet<string>(StringComparer.Ordinal);
            var current = Evaluate(Clone(start), [], all);
            var baseline = current;
            var names = o.Joints.Select(j => first.Find(j) is var b and >= 0 ? first.Short[b] : throw new ArgumentException($"no bone {j}")).ToList();
            if (names.Count == 0)
                names = baseline.Report.Faults.Where(f => f.Level == "fail" && f.Kind != "check" && baseline.Report.Joints.ContainsKey(f.Joint)).Select(f => f.Joint).Distinct().ToList();
            // One of a mirrored pair stands for both.
            if (o.Mirror) names = names.Select(n => n.StartsWith("Right", StringComparison.Ordinal) && first.Find(Twin(n)) >= 0 ? Twin(n) : n).Distinct().ToList();
            foreach (var name in names)
            {
                all.Add(name);
                if (o.Mirror && Twin(name) != name && first.Find(Twin(name)) >= 0) all.Add(Twin(name));
            }
            result.Joints = [.. all];
            Read(current, all);
            foreach (var name in all)
                if (current.Numbers.TryGetValue(name, out var n)) result.Before[name] = n;
            // A tuned joint whose zone holds painted vertices: those keep their weights whatever is tried.
            foreach (var name in all)
                if (current.Report.Joints.TryGetValue(name, out var w) && w.Zone.Vertices.Count(v => current.Rig.Painted[v]) is var held and > 0)
                    result.Notes.Add($"{name}: {held} of the {w.Zone.Vertices.Length} vertices around it are painted by hand: a setting changes only the others");
            if (all.Count == 0) result.Notes.Add("no joint to tune: the doctor fails none, and none was named");

            double Target(State s, string name) => new[] { name, Twin(name) }.Where(s.Numbers.ContainsKey).Select(k => s.Numbers[k].Cost).DefaultIfEmpty(0).Max();

            // ---- a candidate against the state it starts from ----
            string? Refusal(State from, State to, string name)
            {
                foreach (var side in new[] { name, Twin(name) }.Distinct())
                {
                    if (!from.Numbers.TryGetValue(side, out var a) || !to.Numbers.TryGetValue(side, out var b)) continue;
                    (string What, float Was, float Now, float Limit)[] measures =
                    [
                        ("volume", MathF.Abs(a.PoseVolume), MathF.Abs(b.PoseVolume), DoctorLimits.VolumeWarn), ("stretch", a.PoseStretch, b.PoseStretch, DoctorLimits.StretchWarn),
                        ("crease", a.PoseCrease, b.PoseCrease, DoctorLimits.CreaseWarn), ("ridge", a.PoseRidge, b.PoseRidge, DoctorLimits.RidgeWarn),
                    ];
                    foreach (var (what, was, now, limit) in measures)
                        if (now >= limit && was < limit) return FormattableString.Invariant($"in the test poses {side}'s {what} crosses its limit ({was:0.00} to {now:0.00}, limit {limit:0.00})");
                    if (b.PoseCost > a.PoseCost + Slack) return FormattableString.Invariant($"in the test poses {side} gets worse (cost {a.PoseCost:0.00} to {b.PoseCost:0.00})");
                }
                if (o.Hard == "guard" && HardWorse(baseline, to, name) is { } worse) return worse;
                foreach (var fault in to.Report.Faults)
                {
                    if (fault.Blame != "rig" || fault.Kind != "check" && all.Contains(fault.Joint)) continue;
                    // Weighed in the costs, not a veto, while it only warns (CentredCost).
                    if (fault.Kind == "check" && fault.Joint == "joints centred" && fault.Level != "fail") continue;
                    // A pose marked hard: guarded above for the tuned joints; elsewhere as any fault, unless only reported.
                    if (o.Hard == "report" && fault.Where.EndsWith("(hard case)", StringComparison.Ordinal)) continue;
                    var had = baseline.Report.Faults.Find(f => f.Blame == "rig" && f.Kind == fault.Kind && (f.Joint == fault.Joint || fault.Kind != "check" && f.Joint == Twin(fault.Joint)));
                    var what = fault.Kind == "check" ? $"the rule `{fault.Joint}`" : $"{fault.Joint}'s {fault.Kind}";
                    if (had == null) return FormattableString.Invariant($"{what} becomes a fault ({fault.Level}{(fault.Kind == "check" ? "" : FormattableString.Invariant($": {fault.Value:+0.00;-0.00} in {fault.Where}"))})");
                    if (fault.Level == "fail" && had.Level != "fail") return $"{what} starts to fail";
                    if (fault.Kind != "check" && MathF.Abs(fault.Value) > MathF.Abs(had.Value) * Grow) return FormattableString.Invariant($"{what} grows ({had.Value:+0.00;-0.00} to {fault.Value:+0.00;-0.00} in {fault.Where})");
                }
                return null;
            }

            // What a candidate makes worse in the poses marked hard, beyond the tolerances (null: nothing).
            string? HardWorse(State from, State to, string name)
            {
                var said = new List<string>();
                foreach (var side in new[] { name, Twin(name) }.Distinct())
                {
                    if (!from.Numbers.TryGetValue(side, out var a) || !to.Numbers.TryGetValue(side, out var b)) continue;
                    (string What, float Was, float Now, float Limit)[] measures =
                    [
                        ("volume", MathF.Abs(a.HardVolume), MathF.Abs(b.HardVolume), DoctorLimits.VolumeWarn), ("stretch", a.HardStretch, b.HardStretch, DoctorLimits.StretchWarn),
                        ("crease", a.HardCrease, b.HardCrease, DoctorLimits.CreaseWarn), ("ridge", a.HardRidge, b.HardRidge, DoctorLimits.RidgeWarn),
                    ];
                    foreach (var (what, was, now, limit) in measures)
                        if (now >= limit && was < limit) said.Add(FormattableString.Invariant($"{side}'s {what} crosses its limit ({was:0.00} to {now:0.00}, limit {limit:0.00})"));
                    if (b.HardCost > a.HardCost + o.HardSlack) said.Add(FormattableString.Invariant($"{side}'s cost there rises {a.HardCost:0.00} to {b.HardCost:0.00} (more than {o.HardSlack:0.00})"));
                }
                foreach (var (pose, score) in to.HardScores)
                    if (from.HardScores.TryGetValue(pose, out var was) && score < was - o.HardScoreDrop)
                        said.Add(FormattableString.Invariant($"{pose}'s score falls {was:0.0} to {score:0.0} (more than {o.HardScoreDrop:0.#})"));
                return said.Count == 0 ? null : $"in the poses marked hard ({string.Join(", ", hard.Select(p => p.Name))}): {string.Join("; ", said)}";
            }

            // ---- the settings ----
            IEnumerable<(string Value, Action<Recipe> Change, string Key, List<string> Commands, bool Moves)> Candidates(string knob, string name, State from)
            {
                var rig = from.Rig;
                var bone = rig.Need(name);
                var zone = from.Report.Joints[name].Zone;
                var twin = o.Mirror && Twin(name) != name && rig.Find(Twin(name)) >= 0 ? Twin(name) : null;
                var mirror = twin != null ? " --mirror 1" : "";
                Vector3 Flip(Vector3 p) => new(2 * rig.Cx - p.X, p.Y, p.Z);
                switch (knob)
                {
                    case "blend":
                        if (rig.Bones[bone].ParentIndex < 0) yield break;
                        foreach (var k in BlendWidths)
                        {
                            var width = MathF.Round(k * zone.Radius, 3);
                            var reach = MathF.Max(width, zone.Radius * JointScan.Reach);
                            yield return (FormattableString.Invariant($"{width:0.###} m ({k:0.##} radii)"), recipe =>
                            {
                                recipe.Edits.RemoveAll(e => e.Op == "blend" && (e.Bone == name || e.Bone == twin));
                                foreach (var side in new[] { name, twin })
                                {
                                    if (side == null) continue;
                                    var at = rig.Head[rig.Need(side)];
                                    recipe.Edits.Add(new WeightEdit { Op = "blend", Bone = side, Width = width, Where = [new Select { Kind = "sphere", N = [at.X, at.Y, at.Z, reach] }] });
                                }
                            }, "blend " + name, new[] { name, twin }.Where(s => s != null).Select(s => $"MeshConvert rig weight {MeshArg(result.Mesh)} blend --bone {s} --width {N(width)}").ToList(), false);
                        }
                        break;
                    case "above":
                    {
                        // The bone above only where it is a collar: a short bone inside the trunk whose length is a choice.
                        var above = rig.Bones[bone].ParentIndex;
                        if (above < 0 || !rig.Short[above].EndsWith("Shoulder", StringComparison.Ordinal)) yield break;
                        var aboveName = Recipe.Resolve(rig.Template, rig.Short[above]);
                        var start = first.Head[first.Need(rig.Short[above])];
                        foreach (var t in AboveShares)
                        {
                            var p = Vector3.Lerp(start, rig.Head[bone], t);
                            yield return (FormattableString.Invariant($"{rig.Short[above]} {t:0.##} of the way to {name} ({(rig.Head[bone] - p).Length() * 100:0.#} cm long)"), recipe =>
                            {
                                recipe.Set(aboveName, p, "tune", true);
                                if (twin != null) recipe.Set(Recipe.Resolve(rig.Template, Twin(rig.Short[above])), Flip(p), "tune", true);
                            }, "joint " + rig.Short[above], [$"MeshConvert rig joint {MeshArg(result.Mesh)} {rig.Short[above]} set {N(p.X)} {N(p.Y)} {N(p.Z)}{mirror}"], true);
                        }
                        break;
                    }
                    case "reach":
                        foreach (var reach in Reaches)
                            yield return (FormattableString.Invariant($"{reach:0.##}"), recipe =>
                            {
                                foreach (var side in new[] { name, twin })
                                {
                                    if (side == null) continue;
                                    var setting = recipe.Bones.Find(b => b.Bone == side);
                                    if (setting == null) recipe.Bones.Add(setting = new BoneSetting { Bone = side });
                                    setting.Reach = reach;
                                }
                            }, "reach " + name, new[] { name, twin }.Where(s => s != null).Select(s => $"MeshConvert rig weight {MeshArg(result.Mesh)} bone {s} --reach {N(reach)}").ToList(), false);
                        break;
                    case "place":
                    {
                        var jointName = Recipe.Resolve(rig.Template, name);
                        var sign = rig.Head[bone].X >= rig.Cx ? 1f : -1f;
                        (string Name, Vector3 D)[] ways = [("up", Vector3.UnitY), ("down", -Vector3.UnitY), ("out", Vector3.UnitX * sign), ("in", -Vector3.UnitX * sign), ("forward", Vector3.UnitZ), ("back", -Vector3.UnitZ)];
                        foreach (var (way, d) in ways)
                        {
                            var p = rig.Head[bone] + d * (PlaceStep * zone.Radius);
                            yield return (FormattableString.Invariant($"{way} {PlaceStep * zone.Radius * 100:0.#} cm"), recipe =>
                            {
                                recipe.Set(jointName, p, "tune", true);
                                if (twin != null) recipe.Set(Recipe.Resolve(rig.Template, twin), Flip(p), "tune", true);
                            }, "joint " + name, [$"MeshConvert rig joint {MeshArg(result.Mesh)} {name} set {N(p.X)} {N(p.Y)} {N(p.Z)}{mirror}"], true);
                        }
                        break;
                    }
                    default: throw new ArgumentException($"no knob {knob} (above, blend, reach, place)");
                }
            }

            // Each setting in turn, and the round once more when one was kept: a width found before
            // the reach changed, a place found before the width did, are tried again from where things now are.
            var set = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var name in names)
                for (var round = 0; round < Rounds && !result.Cut; round++)
                {
                    var any = false;
                    foreach (var knob in o.Knobs)
                    {
                        State? best = null;
                        TuneTry? bestTry = null;
                        var (bestKey, moves) = ("", false);
                        // Each starts from where things now are, so a few are made side by side; judged in their order.
                        var from = current;
                        var tried = Candidates(knob, name, from).Where(c => set.GetValueOrDefault(c.Key) != c.Value).Chunk(Beside).SelectMany(few =>
                        {
                            if (result.Cut |= watch.Elapsed.TotalSeconds > o.Seconds) return [];
                            return few.AsParallel().AsOrdered().WithDegreeOfParallelism(Beside).Select(c =>
                            {
                                var recipe = Clone(from.Recipe);
                                c.Change(recipe);
                                State? state = null;
                                var wrong = "";
                                try { state = Evaluate(recipe, [.. from.Commands.Where(x => x.Key != c.Key), .. c.Commands.Select(x => (c.Key, x))], all); }
                                catch (Exception e) when (e is InvalidDataException or ArgumentException) { wrong = e.Message; }
                                return (c.Value, c.Key, c.Moves, State: state, Wrong: wrong);
                            }).ToArray();
                        });
                        foreach (var (value, key, moved, state, wrong) in tried)
                        {
                            var attempt = new TuneTry { Joint = name, Knob = knob, Value = value };
                            result.Tries.Add(attempt);
                            if (state == null) { attempt.Verdict = "could not be rigged: " + wrong; continue; }
                            attempt.Numbers = state.Numbers.GetValueOrDefault(name) ?? new TuneNumbers();
                            var cost = Target(state, name);
                            var had = Target(best ?? current, name);
                            if (o.Hard == "report") attempt.Hard = HardWorse(baseline, state, name);
                            if (Refusal(current, state, name) is { } refusal) attempt.Verdict = FormattableString.Invariant($"refused ({Target(current, name):0.00} to {cost:0.00}): {refusal}");
                            else if (cost > had - Better) attempt.Verdict = FormattableString.Invariant($"no better ({Target(current, name):0.00} to {cost:0.00})");
                            else
                            {
                                attempt.Verdict = FormattableString.Invariant($"better ({Target(current, name):0.00} to {cost:0.00})");
                                (best, bestTry, bestKey, moves) = (state, attempt, key, moved);
                            }
                        }
                        if (result.Cut || best == null || bestTry == null) continue;
                        bestTry.Kept = true;
                        if (bestTry.Hard != null) result.Notes.Add($"KEPT {name} {knob} {bestTry.Value} though it makes a pose marked hard worse (--hard report): {bestTry.Hard}");
                        current = best;
                        set[bestKey] = bestTry.Value;
                        result.Moved |= moves;
                        any = true;
                    }
                    if (!any) break;
                }

            // ---- the result ----
            foreach (var name in all)
                if (current.Numbers.TryGetValue(name, out var n)) result.After[name] = n;
            result.Commands = current.Commands.Select(c => c.Command).ToList();
            if (result.Cut) result.Notes.Add(FormattableString.Invariant($"cut short by the time limit ({o.Seconds:0} s) after {result.Tries.Count} settings: --seconds raises it"));
            if (result.Moved && o.Clips && RigDoctor.ClipsOf(clipsFrom).Count > 0)
                result.Notes.Add("a joint moved: the clip frames were judged with the clips' keys on the new rest pose; make them again (`art.exe clip <mesh>:* from=<source mesh> fit=align=build`), then `art.exe rig <mesh>`");
            if (o.Sheet != null && all.Count > 0)
            {
                Sheet(first, baseline, current, names, o, clipsFrom).Save(o.Sheet);
                result.Sheet = Path.GetFullPath(o.Sheet).Replace('\\', '/');
            }
            if (o.Write && result.Commands.Count > 0)
            {
                File.WriteAllText(AutoRigger.RecipePathFor(meshPath), current.Recipe.Write());
                var written = AutoRigger.Run(new RigOptions { In = meshPath, Out = meshPath, Painted = o.Painted == PaintedMode.Replace ? PaintedMode.Replace : PaintedMode.Default, Log = _ => { } });
                result.Notes.Add(written.Paint.Line());
                result.Written = true;
            }
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
        result.Seconds = watch.Elapsed.TotalSeconds;
        return result;
    }

    private static Posed? StateOf(Rigged rig, string where, TuneOptions o, string clipsFrom)
    {
        if (o.Poses.Find(p => p.Name == where) is { } pose) return PoseTest.Apply(rig, pose);
        var colon = where.LastIndexOf(':');
        if (colon <= 0 || !int.TryParse(where[(colon + 1)..], out var frame)) return null;
        var clip = RigDoctor.ClipsOf(clipsFrom).Find(c => c.Name == where[..colon]);
        if (clip.Path == null) return null;
        var play = ClipPlayback.Load(rig, clip.Path);
        return frame < play.Frames ? play.Skin(frame) : null;
    }

    // Before over after, the same states from the same side: the joint's worst cases before, and the
    // test poses that bend it most (where nothing may get worse).
    private static Canvas Sheet(Rigged first, State before, State after, List<string> names, TuneOptions o, string clipsFrom)
    {
        var top = new List<Canvas>();
        var bottom = new List<Canvas>();
        foreach (var name in names)
        {
            if (!before.Numbers.TryGetValue(name, out var numbers)) continue;
            var wheres = new List<string>();
            foreach (var where in new[] { numbers.Volume.Where, numbers.Ridge.Value >= numbers.Crease.Value ? numbers.Ridge.Where : numbers.Crease.Where })
                if (!string.IsNullOrEmpty(where) && !wheres.Contains(where)) wheres.Add(where);
            var zone = before.Report.Joints[name].Zone;
            foreach (var pose in o.Poses.Where(p => !p.Hard).Select(p => (p.Name, Bend: JointScan.BendOf(before.Rig, PoseTest.Apply(before.Rig, p), zone.Bone))).Where(p => p.Bend >= 30).OrderByDescending(p => p.Bend).Take(3))
                if (!wheres.Contains(pose.Name)) wheres.Add(pose.Name);
            foreach (var where in wheres)
            {
                if (StateOf(before.Rig, where, o, clipsFrom) is not { } was || StateOf(after.Rig, where, o, clipsFrom) is not { } now) continue;
                var read = JointScan.Read(before.Rig, zone, was);
                var fault = new Fault { Kind = "volume", Joint = name, Where = where, At = was.Heads[zone.Bone], Rest = zone.At, Radius = zone.Radius, Posed = was, Look = read.Volume < 0 ? read.LossAt : read.GainAt };
                var view = RigDoctor.LookFrom(before.Rig, fault);
                Canvas Tile(string label, Rigged rig, Posed posed)
                {
                    var r = JointScan.Read(rig, rig == before.Rig ? zone : after.Report.Joints[name].Zone, posed);
                    return RigRender.Shot(rig, view, new ShotOptions
                    {
                        Width = 400, Height = 400, Positions = posed.P, Heads = posed.Heads, Tails = posed.Tails, Bones = false, Wire = true, CaptionScale = 2,
                        Caption = string.Join('\n', $"{label} {name} {where}", FormattableString.Invariant($"vol {r.Volume:+0.00;-0.00} crease {r.CreaseLength:0.0} ridge {r.RidgeLength:0.0}")),
                    });
                }
                top.Add(Tile("BEFORE", before.Rig, was));
                bottom.Add(Tile("AFTER", after.Rig, now));
            }
        }
        if (top.Count == 0) return RigRender.Shot(first, RigRender.NamedView(first, "front"), new ShotOptions { Width = 360, Height = 360, Caption = "nothing to show" });
        return RigRender.Sheet($"{Path.GetFileNameWithoutExtension(first.Path)}: rig tune, before over after (each joint's worst cases before, then the test poses that bend it most)", [.. top, .. bottom], top.Count);
    }

    public static string Table(TuneResult result)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append($"rig tune: {string.Join(", ", result.Joints)}: {result.Tries.Count} settings tried, {result.Tries.Count(t => t.Kept)} kept ({result.Seconds:0.0} s)\n");
        foreach (var name in result.Joints)
        {
            if (!result.Before.TryGetValue(name, out var before) || !result.After.TryGetValue(name, out var after)) continue;
            sb.Append($"  {name} before: {before.Line()}\n");
            sb.Append($"  {name} after:  {after.Line()}{(after.Fails ? "   (still fails the doctor)" : "")}\n");
        }
        foreach (var t in result.Tries)
            sb.Append($"  {(t.Kept ? "KEPT" : "    ")} {t.Joint} {t.Knob} {t.Value}: {t.Verdict}{(t.Hard != null && !t.Verdict.StartsWith("refused", StringComparison.Ordinal) ? $"; HARD: {t.Hard}" : "")}\n");
        if (result.Commands.Count == 0) sb.Append("  nothing better found\n");
        else
        {
            sb.Append(result.Written ? "  written (the recipe and the mesh); as commands:\n" : "  not written; to apply, in this order (or the same run with --write 1):\n");
            foreach (var c in result.Commands) sb.Append($"    {c}\n");
        }
        foreach (var note in result.Notes) sb.Append($"  note: {note}\n");
        return sb.ToString();
    }
}
