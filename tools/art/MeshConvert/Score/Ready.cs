using System.Diagnostics;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MeshConvert.Rig;

namespace MeshConvert.AutoRig;

// rig ready: a character's checklist (README "Is a character ready"). A row a check, each PASS, FAIL
// or LOOK, worst first, with the command that shows it and the one that fixes it; no total.
// Parts: 1 the shape at rest, 2 the rig, 3 every clip measured, 4 a look at every clip, 5 in the
// game (the numbers of a run the game writes, and the looks art.cfg lists), 6 looks at a player's
// distances (5, 10 and 20 m drawn by `render`, unless art.cfg lists its own).
// A look is somebody's eyes on a LOOK row: who, a picture, one line, pass or fail, kept against
// the hash of the files the row is about (a change to them puts the row back to LOOK). A FAIL
// stays a FAIL until fixed or waived: a reason and whose word it was. Neither may be recorded by
// whoever made the files (ReadyRecords.Maker). Ready: no FAIL and no LOOK.
public sealed class ReadyRow
{
    public int Part;
    public string Id = "", Check = "", Status = "PASS", Text = "", Show = "", Fix = "", Hash = "";
    public string? Record;                      // the look or waiver that decided it
    public int Order => Status switch { "FAIL" => 0, "LOOK" => 1, "WAIVED" => 2, _ => 3 };
}

public sealed class ReadyReport
{
    public string Character = "", Named = "", Path = "", Records = "";
    public List<ReadyRow> Rows = [];
    public bool Ready => Rows.All(r => r.Status is "PASS" or "WAIVED");
    public double Seconds;
}

public static class ReadyLimits
{
    public const float GameSlideCm = 5;         // the feet as the game drew them (--game): no contact slides more
    public const float MarkerMs = 70;           // a contact marker this far outside its swing (from the peak to the stop) is off
    public const float StopShare = 0.5f;        // a swing has stopped when its end is down to this share of its peak speed
    public const float MarkerWindow = 0.5f;     // seconds round a marker searched for the swing it belongs to
    public static readonly int[] Ranges = [5, 10, 20];
}

public static class Ready
{
    static string Q(string path) => path.Contains(' ') ? $"\"{path}\"" : path;

    // A kit named alone is judged as that kit on its body: the rig and the limbs are the body's.
    public static void OnItsBody(ref string named, ref string? kit, bool bare)
    {
        if (kit != null || bare || Garment.Worn.Read(named) is not { BodyPath: { } body, Items.Count: > 0 } || !File.Exists(body)) return;
        (named, kit) = (body, named);
    }

    public static ReadyReport Run(string named, bool bare, string? kit, float? scale, string? only, string? game, string? records)
    {
        var watch = Stopwatch.StartNew();
        OnItsBody(ref named, ref kit, bare);
        var target = ScoreTarget.Of(named, bare, kit);
        if (scale is { } s) target.Scale = s;
        var body = Rigged.Load(named);
        var dressed = Rigged.Load(target.Path);
        var scene = ThroughScan.Scene.Load(target.Path);
        var character = System.IO.Path.GetFileNameWithoutExtension(target.Path);
        var report = new ReadyReport { Character = character, Named = named, Path = target.Path };
        report.Records = records ?? ReadyRecords.DefaultFile(target.Path, character);
        var hashes = new Hashes(named, target.Path, scene);
        var mesh = Q(named);
        var on = kit != null ? $" --kit {Q(kit)}" : bare ? " --bare 1" : "";
        void Add(int part, string id, string check, string status, string text, string show, string fix, string hash) =>
            report.Rows.Add(new ReadyRow { Part = part, Id = id, Check = check, Status = status, Text = text, Show = show, Fix = fix, Hash = hash });

        // 1. The shape at rest.
        foreach (var file in hashes.Shapes)
        {
            var cut = Planar.Cut(File.ReadAllText(file), file);
            var name = System.IO.Path.GetFileNameWithoutExtension(file);
            Add(1, $"rest.planar.{name}", $"faces flat ({name})", cut.Faces == 0 ? "PASS" : "FAIL",
                cut.Faces == 0 ? "every face on its plane" : $"{cut.Faces} faces off their plane (the importer's `face is not planar`)",
                $"MeshConvert planar {Q(file)} --dry 1", cut.Faces == 0 ? "" : $"MeshConvert planar {Q(file)}", hashes.Rig);
        }
        var rings = RingScan.Run(body);
        foreach (var limb in rings.Limbs.Where(l => l.Level != "pass"))
            Add(1, $"rest.rings.{Id(limb.Limb)}", $"limb shape ({limb.Limb})", limb.Level == "fail" ? "FAIL" : "LOOK", limb.Text,
                $"MeshConvert rig rings {Q(named)} --trace \"{limb.Limb}\"", "by hand: the limb's loops (README \"The shape along a limb\")", hashes.Rig);
        if (rings.Limbs.All(l => l.Level == "pass"))
            Add(1, "rest.rings", "limb shape", "PASS", $"{rings.Limbs.Count} limbs: tubes or muscle, no stack of rings", $"MeshConvert rig rings {Q(named)}", "", hashes.Rig);

        // 2. The rig.
        foreach (var rule in RigCheck.Run(body))
            Add(2, $"rig.rule.{Id(rule.Name)}", $"rig rule: {rule.Name}", rule.Status switch { "fail" => "FAIL", "warn" => "LOOK", _ => "PASS" }, rule.Detail,
                $"MeshConvert rig check {Q(named)}", rule.Fix, hashes.Rig);
        var doctor = RigDoctor.Run(body, new DoctorOptions { Poses = PoseSet.Load(null), Clips = false, Static = false });
        var faults = doctor.Faults.Where(f => f.Blame == "rig").ToList();
        foreach (var fault in faults)
            Add(2, $"rig.doctor.{Id(fault.Joint)}.{fault.Kind}.{Id(fault.Where)}", $"rig at {fault.Joint} ({fault.Kind}, {fault.Where})", fault.Level == "fail" ? "FAIL" : "LOOK",
                fault.Text, $"MeshConvert rig doctor {Q(named)} --clips 0 --sheet doctor.png", fault.Fix.Length > 0 ? fault.Fix : fault.Advice, hashes.Rig);
        if (faults.Count == 0)
            Add(2, "rig.doctor", "rig in the test poses", "PASS", $"{doctor.Poses.Count} poses, no fault at a joint", $"MeshConvert rig doctor {Q(named)} --clips 0", "", hashes.Rig);

        // 3 and 4. Every clip.
        var clips = ScoreClips.Load(dressed, only);
        var played = Q(target.Path);
        var carriage = CarriageScan.Run(dressed, clips, target.Scale, only != null ? ScoreClips.Load(dressed) : null);
        var feet = FootScan.Run(dressed, clips, target.Scale);
        var flicker = FlickerScan.Run(dressed, clips, target.Scale);
        var heft = HeftScan.Run(scene, ScoreClips.Load(scene.Rig, only), target.Scale, runSpeed: target.Speed);
        var h = dressed.Mesh.H * target.Scale;
        foreach (var clip in clips)
        {
            var c = clip.Name;
            var hash = hashes.Clip(c);
            var one = new List<ScoreClip> { clip };
            string Measured(string tool) => $"MeshConvert rig {tool} {mesh} --clips {c}{on}";

            // Slide, and the feet on the ground.
            var contacts = feet.Contacts.Where(k => k.Clip == c).ToList();
            var slide = contacts.MaxBy(k => k.SlideCm);
            var noContact = feet.NoContact.Contains(c);
            Add(3, $"clip.{c}.slide", $"{c}: feet hold (slide <= {FootLimits.SlideFail} cm)",
                slide != null && slide.SlideCm > FootLimits.SlideFail && slide.Level == "fail" ? "FAIL" : "PASS",
                slide == null ? (noContact ? "no foot stands in it" : "no contact") : $"the worst contact slides {slide.SlideCm:0.0} cm ({slide.Side} foot, {slide.Where})",
                Measured("feet"), slide is { SlideCm: > FootLimits.SlideFail } ? $"MeshConvert clip fix {mesh} {c} plant{on}" : "", hash);
            var sink = contacts.MaxBy(k => k.SinkCm);
            var under = feet.EndsUnder.Where(e => e.Clip == c).OrderByDescending(e => e.Cm).FirstOrDefault();
            var sinkCm = MathF.Max(sink?.SinkCm ?? 0, under.Cm);
            Add(3, $"clip.{c}.ground", $"{c}: on the ground (within {FootLimits.SinkFail} cm)", sinkCm > FootLimits.SinkFail ? "FAIL" : "PASS",
                under.Clip != null && under.Cm >= (sink?.SinkCm ?? 0) ? $"its last frame lies {under.Cm:0.0} cm in the floor ({under.Part})" :
                sink == null ? "no contact" : $"the deepest sole while down {sink.SinkCm:0.0} cm under ({sink.Side} foot, {sink.Where})",
                Measured("feet"), sinkCm > FootLimits.SinkFail ? $"MeshConvert clip fix {mesh} {c} plant{on}" : "", hash);

            // Roll along the limbs.
            var twist = TwistScan.Run(dressed, one);
            var rolled = twist.Chains.Where(k => k.Level != "pass").OrderByDescending(k => MathF.Abs(k.Total)).ToList();
            var worstRoll = twist.Chains.MaxBy(k => MathF.Abs(k.Total));
            Add(3, $"clip.{c}.roll", $"{c}: roll <= {TwistLimits.HeldWarn:0} deg held, {TwistLimits.FastWarn:0} fast", rolled.Count > 0 ? "FAIL" : "PASS",
                rolled.Count > 0 ? string.Join("; ", rolled.Take(2).Select(k => $"{k.Name} {k.Total:+0;-0} deg at {k.TotalAt}: {k.Fault}")) :
                worstRoll != null ? $"the most along a limb {MathF.Abs(worstRoll.Total):0} deg ({worstRoll.Name})" : "no limb",
                $"MeshConvert rig twist {played} --clips {c}", rolled.Count > 0 ? $"MeshConvert clip fix {mesh} {c} untwist --chain {rolled[0].Name}{on}" : "", hash);

            // Faces collapsed, folded, flickering.
            var faces = FaceScan.Run(dressed, one, target.Scale);
            ToolRow(3, $"clip.{c}.faces", $"{c}: no face collapses or folds", faces.Patches.Select(p => (p.Level, $"{p.Kind} {p.Part} at {p.Where}, score {p.Score:0}")).ToList(),
                "every face keeps its shape", $"{Measured("faces")} --sheet faces.png", rank => $"MeshConvert rig fix {mesh} faces {rank} --clips {c}{on}", hash, Add);
            ToolRow(3, $"clip.{c}.flicker", $"{c}: nothing flickers", flicker.Patches.Where(p => p.Clip == c).Select(p => (p.Level, $"{p.Part} ({p.Bone}) at {p.Where}, {p.Swing:0} deg back and forth, score {p.Score:0}")).ToList(),
                "no face flicks out and back", Measured("flicker"), _ => $"MeshConvert clip fix {mesh} {c} smooth{on}", hash, Add);

            // A loop closes.
            if (clip.Loops)
            {
                var cycle = clip.Play.Game != null ? ClipCycles.Measure(dressed.Bones, clip.Play.Game, clip.Play.Frames) : ClipCycles.Measure(dressed.Bones, clip.Play.Anim);
                Add(3, $"clip.{c}.loop", $"{c}: the loop closes", cycle.Cyclic ? "PASS" : "FAIL",
                    cycle.Cyclic ? $"seam {cycle.SeamCm:0.0} cm ({cycle.Bone})" : $"seam {cycle.SeamCm:0.0} cm at {cycle.Bone}: {cycle.Why}",
                    $"MeshConvert clip cycles {played}", cycle.Cyclic ? "" : "by hand: the last frame back onto the first (the keys at the seam)", hash);
            }

            // A clip that travels says which way, the one the game plays it in (by its name).
            if (Travels.TryGetValue(c, out var way) && DirectionOf(ClipPlayback.Resolve(target.Path, c)) is var said)
                Add(3, $"clip.{c}.direction", $"{c}: travels {way}", said == way ? "PASS" : "FAIL",
                    said.Length == 0 ? $"its header says no direction, the game plays it {way}" : $"its header says {said}{(said == way ? "" : $", the game plays it {way}")}",
                    $"MeshConvert clip cycles {played}", said == way ? "" : $"by hand: direction={way} in the .anim's `anim` line (the mesh editor's Ground row)", hash);

            // What goes through what: the body and the floor, the clothes, the grip.
            var through = ThroughScan.Run(scene, c, target.Scale);
            var shown = through.Patches.Where(p => p.Level != "pass").ToList();
            var held = scene.Props.Where(p => p.Hand).Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
            void Through(string id, string check, string[] kinds, string none, Func<ThroughPatch, bool>? also = null)
            {
                var mine = through.Patches.Where(p => kinds.Contains(p.Kind) && (also == null || also(p))).ToList();
                ToolRow(3, $"clip.{c}.{id}", $"{c}: {check}", mine.Select(p => (p.Level, $"{p.Kind} {p.Part}{(p.Other.Length > 0 ? " / " + p.Other : "")} at {p.Where}, score {p.Score:0} (the {p.Whose})")).ToList(),
                    none, $"{Measured("through")} --sheet through.png",
                    rank => mine.Where(p => p.Level != "pass").ElementAtOrDefault(rank - 1) is { } p ? $"MeshConvert rig fix {mesh} through {shown.IndexOf(p) + 1} --clips {c}{on}" : "", hash, Add);
            }
            Through("body", "nothing through the body or the floor", ["body_through", "prop_through", "prop_floor"], "nothing passes through him or the floor");
            if (scene.Items.Count > 0)
                Through("cloth", "the clothes stay on and outside", ["skin_through", "hole", "sunk", "cloth_through", "standing_off"], "the clothes keep outside the skin");
            if (held.Count > 0)
                Through("grip", "the grip holds", ["grip", "prop_out"], "what he holds stays in the hand", p => p.Kind == "grip" || held.Contains(p.Part));
            if (scene.Props.Any(p => !p.Hand))
                Through("props", "what he wears stays on", ["prop_out"], "what is fixed on him stays where it sits", p => !held.Contains(p.Part));

            // Markers on time.
            foreach (var (marker, frame) in clip.Play.Markers)
            {
                var (status, text) = MarkerOnTime(dressed, clip, marker, frame, contacts, h);
                if (status == null) continue;
                Add(3, $"clip.{c}.marker.{marker}", $"{c}: `{marker}` on its frame", status, text,
                    $"MeshConvert clip strip {played} {c} --out {c}.png --frames 12", status == "PASS" ? "" : "by hand: move the marker in the .anim's `markers` block", hash);
            }

            // How heavy it moves.
            var heavy = heft.Rows.Where(r => r.Clip == c && r.Level != "info").ToList();
            ToolRow(3, $"clip.{c}.heft", $"{c}: moves with weight", heavy.Select(r => (r.Level, $"{r.Measure}: {r.Text}")).ToList(),
                "nothing floats, stops dead or hangs", $"MeshConvert rig heft {mesh} --clips {c} --sheet heft.png{on}", _ => "by hand (README \"How heavy it moves\")", hash, Add);

            // The whole body does it.
            ToolRow(3, $"clip.{c}.carriage", $"{c}: the whole body does it", carriage.Rows.Where(r => r.Clip == c).Select(r => (r.Level, $"{r.Measure}: {r.Text}")).ToList(),
                "chest, arms, hips and feet go with it", $"MeshConvert rig carriage {played} --clips {c}", _ => "by hand (README \"The whole body\")", hash, Add);

            // The fingers (Hands/HandCheck.Ready, README "Fingers").
            var (handStatus, handText, handShow) = Hands.HandCheck.Ready(dressed, clip, target.Path);
            Add(3, $"clip.{c}.hands", $"{c}: fingers move as fingers do", handStatus, handText, handShow, handStatus == "PASS" ? "" : $"MeshConvert hand fix {played} {c}", hash);

            // The joints from the neck to the toes (Joints/PoseCheck.Ready, README "Joints").
            var (boneStatus, boneText, boneShow) = Joints.PoseCheck.Ready(dressed, clip, target.Path);
            Add(3, $"clip.{c}.skeleton", $"{c}: every joint moves as a body can", boneStatus, boneText, boneShow, "", hash);

            // 4. Somebody looks at it.
            Add(4, $"look.clip.{c}", $"{c}: looked at, in motion", "LOOK", "no one has looked at this version",
                $"MeshConvert clip strip {played} {c} --out {c}.png --frames 12", "", hash);
        }
        foreach (var row in heft.Rows.Where(r => r.Clip.Length == 0 && r.Level != "info"))
            Add(1, $"rest.heft.{Id(row.Measure)}", $"weight: {row.Measure}", row.Level == "fail" ? "FAIL" : "LOOK", row.Text, $"MeshConvert rig heft {mesh}{on}", "by hand", hashes.Rig);

        // His outline at a distance: against the other kits on his body, and each wind-up against his idle.
        var outline = OutlineScan.Run(target.Path, null, only);
        foreach (var group in outline.Rows.GroupBy(r => (r.Measure, r.Other)))
        {
            var worst = group.OrderBy(r => r.Level == "fail" ? 0 : r.Level == "warn" ? 1 : 2).ThenBy(r => r.Measure == "back" ? -r.Share : r.Share).First();
            var kin = worst.Measure == "kin";
            Add(kin ? 1 : 3, kin ? $"rest.outline.{Id(worst.Other)}" : worst.Measure == "windup" ? $"clip.{worst.Other}.outline" : $"clip.{worst.Other}.{worst.Measure}",
                worst.Measure switch { "kin" => $"told from {worst.Other} by his outline", "windup" => $"{worst.Other}: the wind-up seen from the front", "carry" => $"{worst.Other}: what he carries clear above his shoulders", _ => $"{worst.Other}: his back upright" },
                worst.Level switch { "fail" => "FAIL", "warn" => "LOOK", _ => "PASS" }, worst.Text, $"MeshConvert rig outline {played}",
                worst.Level == "pass" ? "" : kin ? "by hand: the stance, the gear's biggest shape" : worst.Measure == "windup" ? "by hand: the wind-up's extreme pose, further out of the body's own shape" : "by hand: the thing over the shoulder, the chest up", kin ? hashes.Rig : hashes.Clip(worst.Other));
        }

        // 5 and 6. In the game, and at a player's distances.
        GameRows(report, target, game, hashes, Add);
        Looks(target, named, hashes, Add);

        ReadyRecords.Apply(report);
        report.Rows = [.. report.Rows.OrderBy(r => r.Order).ThenBy(r => r.Part)];
        report.Seconds = watch.Elapsed.TotalSeconds;
        return report;
    }

    // A tool's patches as one row: its worst fail, else its worst warn (a LOOK), else a pass.
    static void ToolRow(int part, string id, string check, List<(string Level, string Text)> found, string none, string show, Func<int, string> fix, string hash,
        Action<int, string, string, string, string, string, string, string> add)
    {
        var bad = found.Where(f => f.Level != "pass").ToList();
        var worst = bad.FirstOrDefault(f => f.Level == "fail");
        if (worst.Text == null && bad.Count > 0) worst = bad[0];
        var status = worst.Text == null ? "PASS" : worst.Level == "fail" ? "FAIL" : "LOOK";
        var text = worst.Text == null ? none : worst.Text + (bad.Count > 1 ? $" (and {bad.Count - 1} more)" : "");
        add(part, id, check, status, text, show, worst.Text == null ? "" : fix(bad.IndexOf(worst) + 1), hash);
    }

    // The clips a game plays while a body travels, by the names they have here, and the way.
    private static readonly Dictionary<string, string> Travels = new(StringComparer.Ordinal)
    {
        ["walk"] = "forward", ["run"] = "forward", ["charge"] = "forward", ["run_back"] = "back", ["walk_back"] = "back", ["strafe_left"] = "left", ["strafe_right"] = "right",
    };

    // `direction=` on an .anim's header line, empty when it says none.
    private static string DirectionOf(string path)
    {
        var header = File.ReadLines(path).FirstOrDefault(l => l.StartsWith("anim ", StringComparison.Ordinal)) ?? "";
        return header.Split(' ').FirstOrDefault(w => w.StartsWith("direction=", StringComparison.Ordinal))?["direction=".Length..].Trim('"') ?? "";
    }

    // A contact marker (hit, impact, contact, strike, slam, release) lies on its swing: the frames
    // from the fastest end's peak speed to its stop; `land` on a foot coming down. Others: not judged.
    public static (string? Status, string Text) MarkerOnTime(Rigged rig, ScoreClip clip, string marker, double at, List<FootContact> contacts, float h)
    {
        var fps = clip.Fps;
        var m = (int)Math.Round(at);
        var tolerance = Math.Max(1, (int)Math.Round(ReadyLimits.MarkerMs / 1000 * fps));
        if (marker == "land")
        {
            var down = contacts.Select(k => k.Down).OrderBy(d => Math.Abs(d - m)).Cast<int?>().FirstOrDefault();
            if (down == null) return ("LOOK", $"`land` at {m}: no foot comes down in it to check it against");
            return Math.Abs(down.Value - m) <= tolerance ? ("PASS", $"`land` at {m}, a foot down at {down}") :
                ("FAIL", $"`land` at {m}, but the nearest foot comes down at {down} ({(down - m) * 1000 / fps:+0;-0} ms)");
        }
        if (marker is not ("hit" or "impact" or "contact" or "strike" or "slam" or "release")) return (null, "");
        var play = clip.Play;
        var n = play.Frames;
        if (n < 3) return (null, "");
        // The ends that strike: the hands, what they hold, the feet.
        var canonical = rig.Bones.Select(b => ClipNames.Canonical(b.Name)).ToArray();
        bool Under(int b, string name)
        {
            for (var k = b; k >= 0; k = rig.Bones[k].ParentIndex)
                if (canonical[k] == name) return true;
            return false;
        }
        static bool Finger(string name) => name.Contains("thumb") || name.Contains("index") || name.Contains("middle") || name.Contains("ring") || name.Contains("pinky");
        var ends = Enumerable.Range(0, rig.Bones.Count).Where(b => (Under(b, "lefthand") || Under(b, "righthand")) && !Finger(canonical[b]) || canonical[b] is "leftfoot" or "rightfoot").ToList();
        if (ends.Count == 0) return ("LOOK", $"`{marker}` at {m}: no hand or foot to time it by");
        var window = (int)Math.Round(ReadyLimits.MarkerWindow * fps);
        int from = Math.Max(1, m - window), to = Math.Min(n - 1, m + window);
        float Speed(int b, int f) => Vector3.Distance(play.Heads[f][b], play.Heads[f - 1][b]) * (float)fps;
        var (end, peak, top) = (-1, -1, 0f);
        foreach (var b in ends)
            for (var f = from; f <= to; f++)
                if (Speed(b, f) is var v && v > top) (end, peak, top) = (b, f, v);
        if (top < HeftLimits.StrikeSpeed * h * 0.5f)
            return ("LOOK", $"`{marker}` at {m}: nothing swings near it (the fastest end {top:0.0} m/s)");
        var stop = peak;
        while (stop < n - 1 && Speed(end, stop) > ReadyLimits.StopShare * top) stop++;
        var name = rig.Short[end];
        if (m < peak - tolerance) return ("FAIL", $"`{marker}` at {m} is early: {name} is fastest at {peak} and stops at {stop}");
        if (m > stop + tolerance) return ("FAIL", $"`{marker}` at {m} is late: {name} is fastest at {peak} and stops at {stop}");
        return ("PASS", $"`{marker}` at {m}, on {name}'s swing ({peak} to {stop})");
    }

    // Whose model this is, as the game's own commands name it: its character's id after the last dot.
    public static string? Kind(string path) => Project.Current.Of(path)?.Short;

    // The looks art.cfg lists under [ready]: `<row id> = <check> | <what shows it>[ | when <word>]`, the
    // last only for a mesh whose text has the word. {who} is the character, {mesh} its file. An id of
    // game.* is a look in the game, look.* one at a player's distances.
    static void Looks(ScoreTarget target, string named, Hashes hashes, Action<int, string, string, string, string, string, string, string> add)
    {
        const string none = "no one has looked at this version";
        var project = Project.Current;
        var ranged = false;
        foreach (var id in project.Keys("ready"))
        {
            if (!id.StartsWith("game.", StringComparison.Ordinal) && !id.StartsWith("look.", StringComparison.Ordinal)) continue;
            var parts = Filled(project.Text("ready", id), target).Split(" | ");
            if (parts.Length is not (2 or 3) || parts.Length == 3 && !parts[2].StartsWith("when ", StringComparison.Ordinal))
                throw new ArgumentException($"{project.Path}: [ready] {id}: <check> | <what shows it>[ | when <word>]");
            ranged |= id.StartsWith("look.", StringComparison.Ordinal);
            if (parts.Length == 3 && parts[2]["when ".Length..].Trim() is var word && !File.ReadAllText(target.Path).Contains(word, StringComparison.OrdinalIgnoreCase) && !File.ReadAllText(named).Contains(word, StringComparison.OrdinalIgnoreCase)) continue;
            add(id.StartsWith("look.", StringComparison.Ordinal) ? 6 : 5, id, parts[0].Trim(), "LOOK", none, parts[1].Trim(), "", hashes.All);
        }
        if (ranged) return;
        foreach (var m in ReadyLimits.Ranges)
            add(6, $"look.range.{m}m", $"at {m} m: reads as itself", "LOOK", none, $"MeshConvert render {Q(target.Path)} --sheet r.png --range {m} --clip <clip>@<frame>", "", hashes.All);
    }

    static string Filled(string text, ScoreTarget target) =>
        text.Replace("{who}", Kind(target.Path) ?? System.IO.Path.GetFileNameWithoutExtension(target.Path)).Replace("{mesh}", Q(target.Path));

    // The numbers of a run of the game itself (--game): a JSON with `root` (the project it ran from),
    // `kind` (the character) and `footslide` { contacts, over2cm, over5cm, worst [{ cm, foot, phase }],
    // pops, worstPops [{ deg, joint, phase, clipChanged }] }. Asked for only when art.cfg says how to
    // make one ([ready] run) or one is given.
    static void GameRows(ReadyReport report, ScoreTarget target, string? game, Hashes hashes, Action<int, string, string, string, string, string, string, string> add)
    {
        var kind = Kind(target.Path) ?? report.Character;
        var run = Filled(Project.Current.Text("ready", "run"), target);
        if (run.Length == 0 && game == null) return;
        JsonObject? json = null;
        string? why = null;
        if (game == null) why = "no numbers of a run given (--game): run the game";
        else if (!File.Exists(game)) why = $"no {game}";
        else
        {
            json = JsonNode.Parse(File.ReadAllText(game)) as JsonObject;
            var ran = json?["kind"]?.ToString();
            var newest = hashes.Files.Max(File.GetLastWriteTimeUtc);
            if (json?["footslide"] is not JsonObject) { why = $"{game} has no footslide"; json = null; }
            else if (ran != null && !string.Equals(ran, kind, StringComparison.OrdinalIgnoreCase)) { why = $"{game} ran {ran}, not {kind}"; json = null; }
            // The game ran from the checkout these files are in.
            else if (json?["root"]?.ToString() is not { } where ||
                !(System.IO.Path.GetFullPath(target.Path) + "").StartsWith(System.IO.Path.GetFullPath(where).TrimEnd('\\', '/') + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                ReadyRecords.Root(target.Path) is { } here && !string.Equals(System.IO.Path.GetFullPath(where).TrimEnd('\\', '/'), here.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
                { why = $"{game} is not a run of this checkout's game ({json?["root"]?.ToString() ?? "no root in it"}): run it here"; json = null; }
            else if (File.GetLastWriteTimeUtc(game) < newest) { why = $"{game} is older than the character's files: run it again"; json = null; }
        }
        if (json?["footslide"] is JsonObject slide)
        {
            var over = slide["over5cm"]?.GetValue<long>() ?? 0;
            var worst = (slide["worst"] as JsonArray)?.FirstOrDefault();
            add(5, "game.slide", $"the drawn feet hold in the game (<= {ReadyLimits.GameSlideCm:0} cm)", over == 0 ? "PASS" : "FAIL",
                $"{slide["contacts"]} contacts, {over} over {ReadyLimits.GameSlideCm:0} cm, {slide["over2cm"]} over 2 cm{(worst != null ? $"; the worst {worst["cm"]} cm ({worst["foot"]}, {worst["phase"]})" : "")}",
                run, over == 0 ? "" : $"the clip it plays then (the run's phase): MeshConvert clip fix <mesh> <clip> plant, or the game's turn ({Project.FileName} turns)", "");
            var pops = slide["pops"]?.GetValue<long>() ?? 0;
            var pop = (slide["worstPops"] as JsonArray)?.FirstOrDefault();
            add(5, "game.pops", "no joint pops in the game", pops == 0 ? "PASS" : "FAIL",
                pops == 0 ? "no joint jumps in a frame" : $"{pops} pops{(pop != null ? $"; the worst {pop["deg"]} deg at {pop["joint"]} ({pop["phase"]}{(pop["clipChanged"]?.GetValue<bool>() == true ? ", at a clip change" : "")})" : "")}",
                run, pops == 0 ? "" : "the blend or the clip at that moment: MeshConvert clip fix <mesh> <clip> smooth, or the game's blend time", "");
        }
        else
        {
            add(5, "game.slide", $"the drawn feet hold in the game (<= {ReadyLimits.GameSlideCm:0} cm)", "LOOK", why!, run, "", "");
            add(5, "game.pops", "no joint pops in the game", "LOOK", why!, run, "", "");
        }
        foreach (var row in report.Rows.Where(r => r.Part == 5 && r.Hash.Length == 0)) row.Hash = hashes.All;
    }

    static string Id(string text)
    {
        var sb = new StringBuilder();
        foreach (var ch in text.ToLowerInvariant())
            sb.Append(char.IsLetterOrDigit(ch) || ch is '_' or '-' ? ch : sb.Length > 0 && sb[^1] == '_' ? "" : "_");
        return sb.ToString().Trim('_');
    }

    public static string Table(ReadyReport report, bool all)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"ready: {report.Character} ({report.Path}, {report.Seconds:0} s)");
        var shown = report.Rows.Where(r => all || r.Status != "PASS").ToList();
        foreach (var part in new[] { "FAIL", "LOOK", "WAIVED", "PASS" })
            foreach (var r in shown.Where(r => r.Status == part))
            {
                sb.AppendLine($"  {r.Status,-6} {r.Part} {r.Check}");
                sb.AppendLine($"         {r.Text}{(r.Record != null ? $" [{r.Record}]" : "")}");
                sb.AppendLine($"         id {r.Id}");
                if (r.Show.Length > 0) sb.AppendLine($"         show: {r.Show}");
                if (r.Fix.Length > 0 && r.Status != "PASS") sb.AppendLine($"         fix:  {r.Fix}");
            }
        if (!all) sb.AppendLine("  (the PASS rows: --all 1)");
        sb.AppendLine(report.Ready ? "READY: no FAIL, no LOOK" : $"NOT READY: the first row above ({report.Rows[0].Id})");
        return sb.ToString();
    }

    public static JsonObject Json(ReadyReport report) => new()
    {
        ["character"] = report.Character, ["mesh"] = report.Named, ["judged"] = report.Path, ["records"] = report.Records, ["ready"] = report.Ready,
        ["seconds"] = Math.Round(report.Seconds, 1),
        ["rows"] = new JsonArray(report.Rows.Select(r => (JsonNode)new JsonObject
        {
            ["part"] = r.Part, ["id"] = r.Id, ["check"] = r.Check, ["status"] = r.Status, ["text"] = r.Text, ["show"] = r.Show, ["fix"] = r.Fix, ["hash"] = r.Hash, ["record"] = r.Record,
        }).ToArray()),
    };

    // The files the rows are about, hashed: the shape and rig (the body, the kit, its items and
    // props), each clip's .anim (and the layer on it), all of them.
    public sealed class Hashes
    {
        public readonly List<string> Shapes = [], Files = [];
        public readonly string Rig, All;
        readonly Dictionary<string, string> _clips = new(StringComparer.Ordinal);
        readonly Dictionary<string, List<string>> _clipFiles = new(StringComparer.Ordinal);

        public Hashes(string named, string target, ThroughScan.Scene scene)
        {
            void Shape(string? p)
            {
                if (p == null || !File.Exists(p)) return;
                var full = System.IO.Path.GetFullPath(p);
                if (!Shapes.Contains(full, StringComparer.OrdinalIgnoreCase)) Shapes.Add(full);
            }
            Shape(named);
            Shape(Garment.Worn.Read(target)?.BodyPath);
            Shape(target);
            foreach (var item in scene.ItemPaths) Shape(item);
            foreach (var prop in scene.Props) Shape(prop.Path);
            Rig = Of(Shapes);
            Files.AddRange(Shapes);
            _shapeCount = Shapes.Count;
            List<MeshClip> listed;
            try { listed = MeshClip.Of(target); }
            catch (Exception e) when (e is InvalidDataException or NoZ.KdlException or IOException) { listed = []; }
            if (listed.Count == 0 && Garment.Worn.Read(target)?.BodyPath is { } body) listed = MeshClip.Of(body);
            foreach (var clip in listed)
            {
                var files = new List<string>();
                if (File.Exists(clip.Path)) files.Add(System.IO.Path.GetFullPath(clip.Path));
                if (clip.Layer is { } layer && File.Exists(layer)) files.Add(System.IO.Path.GetFullPath(layer));
                _clips[clip.Name] = Of([.. Shapes, .. files]);
                _clipFiles[clip.Name] = [.. Shapes, .. files];
                Files.AddRange(files);
            }
            All = Of(Files);
            // A kit without a surface of its own: no planar faces to judge.
            Shapes.RemoveAll(p => !File.ReadAllText(p).Contains("\nf ", StringComparison.Ordinal) && !File.ReadAllText(p).Contains("faces", StringComparison.Ordinal));
        }

        public string Clip(string name) => _clips.GetValueOrDefault(name) ?? Rig;
        public IEnumerable<string> Clips => _clips.Keys;

        // A row's id to the clip it is about, if any: clip.<clip>.<check>, look.clip.<clip>.
        public string? ClipOf(string id)
        {
            var rest = id.StartsWith("look.clip.", StringComparison.Ordinal) ? id[10..] : id.StartsWith("clip.", StringComparison.Ordinal) ? id[5..] : null;
            if (rest == null) return null;
            return _clips.Keys.Where(c => rest == c || rest.StartsWith(c + ".", StringComparison.Ordinal)).OrderByDescending(c => c.Length).FirstOrDefault() ?? "";
        }

        // What a row is about: its hash and its files (rest and rig rows the shape, clip rows the
        // shape and the clip, the looks in the game and at a distance all of them). Null: no such row.
        public (string Hash, List<string> Files)? For(string id)
        {
            if (ClipOf(id) is { } clip) return clip.Length == 0 ? null : (_clips[clip], _clipFiles[clip]);
            if (id.StartsWith("rest.", StringComparison.Ordinal) || id.StartsWith("rig.", StringComparison.Ordinal)) return (Rig, [.. Files.Take(_shapeCount)]);
            if (id.StartsWith("game.", StringComparison.Ordinal) || id.StartsWith("look.", StringComparison.Ordinal)) return (All, Files);
            return null;
        }
        readonly int _shapeCount;

        static string Of(IEnumerable<string> files)
        {
            using var sha = SHA256.Create();
            foreach (var f in files.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
            {
                var name = Encoding.UTF8.GetBytes(System.IO.Path.GetFileName(f).ToLowerInvariant() + "\n");
                sha.TransformBlock(name, 0, name.Length, null, 0);
                var bytes = Encoding.UTF8.GetBytes(File.ReadAllText(f).Replace("\r\n", "\n"));
                sha.TransformBlock(bytes, 0, bytes.Length, null, 0);
            }
            sha.TransformFinalBlock([], 0, 0);
            return Convert.ToHexString(sha.Hash!)[..12].ToLowerInvariant();
        }
    }
}

// The looks and waivers kept for a character (<records>/<character>.json; art.cfg's [ready] records,
// else art/records), and who made its files: whoever made them may not record a look or a waiver on them.
public static class ReadyRecords
{
    static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static string DefaultFile(string mesh, string character)
    {
        var root = Root(mesh) ?? System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(mesh))!;
        return System.IO.Path.Combine(root, Project.Current.Text("ready", "records", System.IO.Path.Combine("art", "records")), character + ".json");
    }

    public static string? Root(string path)
    {
        for (var dir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path)); dir != null; dir = System.IO.Path.GetDirectoryName(dir))
            if (Directory.Exists(System.IO.Path.Combine(dir, ".git")) || File.Exists(System.IO.Path.Combine(dir, ".git"))) return dir;
        return null;
    }

    public static JsonObject Load(string file) =>
        File.Exists(file) && JsonNode.Parse(File.ReadAllText(file)) is JsonObject o ? o : new JsonObject { ["looks"] = new JsonArray(), ["waivers"] = new JsonArray() };

    // Each row's record for the files as they are now: a look decides a LOOK row; a waiver a FAIL
    // or a LOOK row. A record for other files is ignored (the row asks again).
    public static void Apply(ReadyReport report)
    {
        var records = Load(report.Records);
        JsonObject? Find(string list, ReadyRow row) => (records[list] as JsonArray ?? []).OfType<JsonObject>()
            .LastOrDefault(r => r["row"]?.ToString() == row.Id && r["hash"]?.ToString() == row.Hash);
        foreach (var row in report.Rows)
        {
            if (row.Status == "LOOK" && Find("looks", row) is { } look)
            {
                row.Status = look["verdict"]?.ToString() == "pass" ? "PASS" : "FAIL";
                row.Record = $"looked at by {look["who"]} on {look["at"]}: {look["line"]} ({look["picture"]})";
            }
            if (row.Status is "FAIL" or "LOOK" && Find("waivers", row) is { } waiver)
            {
                row.Status = "WAIVED";
                row.Record = $"waived on {waiver["word"]}'s word, recorded by {waiver["who"]} on {waiver["at"]}: {waiver["reason"]}";
            }
        }
    }

    public static void Record(string file, string list, JsonObject entry)
    {
        var records = Load(file);
        if (records[list] is not JsonArray array) records[list] = array = [];
        array.Add(entry);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(file))!);
        File.WriteAllText(file, records.ToJsonString(Indented) + "\n");
    }

    // Who made the files: the branch where they changed last. Changed and not committed, or in a
    // commit not yet on origin/main: this checkout's branch. On main: the branch whose merge
    // brought that commit in. Null when unknown (no git, or committed on main itself).
    public static string? Maker(IEnumerable<string> files)
    {
        var list = files.ToList();
        if (list.Count == 0 || Root(list[0]) is not { } root) return null;
        var rel = list.Select(f => System.IO.Path.GetRelativePath(root, f).Replace('\\', '/')).ToList();
        var here = Branch(root);
        if (Git(root, ["status", "--porcelain", "--", .. rel]).Trim().Length > 0) return here;
        var last = Git(root, ["log", "-1", "--format=%H", "--", .. rel]).Trim();
        if (last.Length == 0) return null;
        var main = Git(root, ["rev-parse", "--verify", "--quiet", "origin/main"]).Trim().Length > 0 ? "origin/main" : Git(root, ["rev-parse", "--verify", "--quiet", "main"]).Trim().Length > 0 ? "main" : null;
        if (main == null) return here;
        if (!Ancestor(root, last, main)) return here;
        var merges = Git(root, ["log", "--merges", "--ancestry-path", "--reverse", "--format=%s", $"{last}..{main}"]).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        foreach (var subject in merges)
            if (System.Text.RegularExpressions.Regex.Match(subject, @"Merge branch '([^']+)'") is { Success: true } m) return Short(m.Groups[1].Value);
        return null;
    }

    public static string? Branch(string root) => Git(root, ["symbolic-ref", "--short", "-q", "HEAD"]).Trim() is { Length: > 0 } b ? Short(b) : null;

    public static string Short(string branch) => branch.Contains('/') ? branch[(branch.LastIndexOf('/') + 1)..] : branch;

    static bool Ancestor(string root, string commit, string of)
    {
        var p = Start(root, ["merge-base", "--is-ancestor", commit, of]);
        p.WaitForExit();
        return p.ExitCode == 0;
    }

    static string Git(string root, string[] args)
    {
        var p = Start(root, args);
        var output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return p.ExitCode == 0 ? output : "";
    }

    static Process Start(string root, string[] args)
    {
        var info = new ProcessStartInfo("git") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, WorkingDirectory = root };
        foreach (var a in args) info.ArgumentList.Add(a);
        return Process.Start(info)!;
    }
}
