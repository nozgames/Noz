//
//  A clip on a character, judged with numbers (`MeshConvert clip check`) and drawn as a strip
//  (`clip strip`: the source's skeleton on top, the character below, the same frames).
//
//  What is checked is the .anim on disk, played as the game plays it (keys, slerp, the bones'
//  rests) and skinned onto the mesh. With the source given, the clip is also held against it:
//
//    directions   bones swung onto the source: the angle between the bone and the source's, per
//                 frame (0 by construction: a check of the rule); bones that keep their rest:
//                 their mean offset (the character's own posture, reported, not judged);
//    feet         a foot is planted while its sole is on the ground and the ball of the foot is
//                 down: how far it then slides (against the belt of an in-place clip, and beside
//                 the source's own slide), how far the soles go under the ground or float;
//    body         vertices of one part inside another, frame by frame (worst frame, the pairs,
//                 hands and forearms inside torso, head, ears or thighs counted apart);
//    two hands    when the hands hold their distance in the source (a weapon in both): how much
//                 the character's hand distance varies;
//    loop seam    the last frame against the first, beside an ordinary frame's step;
//    jumps        the largest step of any joint between two frames, beside the source's there;
//    markers      inside the clip, and the source's own at the same frames.
//

using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using MeshConvert.Rig;
using SixLabors.ImageSharp.PixelFormats;

namespace MeshConvert.AutoRig;

// A clip's file as the importer reads it: its .anim, and for a variant's layer (over=) the
// layer's own file of edits on top. Under: for an additive clip, the mesh's own clip of the name it
// is played over (a kit's layered idle, not the bare file of that name). Converts from and to its path.
public sealed record ClipFile(string Path, string? Layer = null, MeshClip? Under = null)
{
    public static implicit operator ClipFile(string path) => new(path);
    public static implicit operator string(ClipFile clip) => clip.Path;
    public override string ToString() => Path;
}

public sealed class ClipPlayback
{
    public Rigged Rig = new();
    public string Path = "";
    public RigMath.AnimFile Anim = new(24, 0, 0, null, []);
    public List<(string Name, double Frame)> Markers = [];
    public Matrix4x4[][] World = [];        // [frame][bone]
    public Vector3[][] Heads = [];
    public int Frames => World.Length;
    private Posed?[] _posed = [];

    public GameClip? Game;                  // the clip as the game plays it (its edits applied)

    // A clip by its name (a clip the mesh lists, resolved as the importer does: a variant's or a
    // kit's own clip, a layer: its parent clip's file with the layer's on top (MeshClip); else the
    // .anim under the mesh's own folder, a worn item's or a kit's: its body's) or its file.
    public static ClipFile Resolve(string meshPath, string clip)
    {
        if (File.Exists(clip) && clip.EndsWith(".anim", StringComparison.OrdinalIgnoreCase)) return clip;
        if (File.Exists(meshPath))
        {
            List<MeshClip> listed;
            try { listed = MeshClip.Of(meshPath); }
            catch (Exception e) when (e is InvalidDataException or NoZ.KdlException or IOException) { listed = []; }
            if (listed.Find(c => c.Name == clip) is { } found && File.Exists(found.Path)) return found.Played(listed);
        }
        return ClipPose.AnimPathFor(Garment.Worn.Read(meshPath)?.BodyPath ?? meshPath, clip);
    }

    // The clip posed on the rig at each whole frame, as the game plays it: its keys and its
    // edits (a layer's on its parent clip's), through the importer's sampler (Rig/GameClip.cs).
    public static ClipPlayback Load(Rigged rig, ClipFile clip)
    {
        var animPath = clip.Path;
        if (!File.Exists(animPath)) throw new ArgumentException($"no {animPath}");
        var anim = RigMath.ReadAnim(animPath);
        var game = new GameClip(rig.Bones, animPath, clip.Layer, under: clip.Under);
        var play = new ClipPlayback { Rig = rig, Path = animPath, Anim = anim, Markers = ClipSource.ReadMarkers(animPath), Game = game };
        play.World = new Matrix4x4[anim.End + 1][];
        play.Heads = new Vector3[anim.End + 1][];
        play._posed = new Posed?[anim.End + 1];
        for (var f = 0; f <= anim.End; f++)
        {
            var world = game.World(f);
            play.World[f] = world;
            play.Heads[f] = world.Select(m => m.Translation).ToArray();
        }
        return play;
    }

    public Posed Skin(int frame)
    {
        if (_posed[frame] is { } done) return done;
        var count = Rig.Bones.Count;
        var move = new Matrix4x4[count];
        for (var j = 0; j < count; j++)
            move[j] = Matrix4x4.Invert(Rig.Bones[j].Model, out var inverse) ? inverse * World[frame][j] : Matrix4x4.Identity;
        return _posed[frame] = PoseTest.Skin(Rig, move, false);
    }
}

public static class ClipCheck
{
    private static string Grade(double value, double warn, double fail) => value >= fail ? "fail" : value >= warn ? "warn" : "pass";

    private static float Angle(Vector3 a, Vector3 b) =>
        a.LengthSquared() < 1e-12f || b.LengthSquared() < 1e-12f ? 0 : MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(b)), -1f, 1f)) * 180 / MathF.PI;

    private static double R(double v, int digits = 3) => Math.Round(v, digits);

    public static (List<CheckRule> Rules, JsonObject Numbers) Run(ClipPlayback play, ClipRun? run, IReadOnlyList<(string Name, double Frame)>? sourceMarkers = null)
    {
        var rig = play.Rig;
        var mesh = rig.Mesh;
        var h = mesh.H;
        var frames = play.Frames;
        var fps = play.Anim.Fps > 0 ? play.Anim.Fps : 24;
        var rules = new List<CheckRule>();
        var numbers = new JsonObject { ["clip"] = Path.GetFileNameWithoutExtension(play.Path), ["frames"] = frames, ["fps"] = fps, ["root_speed"] = R(play.Anim.RootSpeed, 4), ["loop"] = play.Anim.Loop };
        void Add(string name, string status, double value, string detail) => rules.Add(new CheckRule { Name = name, Status = status, Value = Math.Round(value, 4), Detail = detail });
        var canonical = rig.Bones.Select(b => ClipNames.Canonical(b.Name)).ToArray();
        int Bone(string name) => Array.IndexOf(canonical, name);
        if (run != null && run.Frames.Length != frames) run = null;      // not this clip's source, frame for frame
        var cm = 100f;

        // ---- directions ----
        if (run != null)
        {
            var worst = (Degrees: 0f, Bone: "", Frame: 0);
            var solved = (Degrees: 0f, Bone: "", Frame: 0);
            var posture = new JsonObject();
            var kept = new List<string>();
            for (var j = 0; j < rig.Bones.Count; j++)
            {
                var c = run.AimChild[j];
                if (c < 0 || run.Source[j] < 0 || run.Source[c] < 0) continue;
                double sum = 0;
                for (var f = 0; f < frames; f++)
                {
                    var angle = Angle(play.Heads[f][c] - play.Heads[f][j], run.SourcePos[f][run.Source[c]] - run.SourcePos[f][run.Source[j]]);
                    sum += angle;
                    if (run.Solved[j]) { if (angle > solved.Degrees) solved = (angle, rig.Short[j], f); }
                    else if (run.Mode[j] == "aim" && angle > worst.Degrees) worst = (angle, rig.Short[j], f);
                }
                if (run.Mode[j] != "keep") continue;
                posture[rig.Short[j]] = R(sum / frames, 1);
                if (sum / frames >= 5) kept.Add($"{rig.Short[j]} {sum / frames:0}");
            }
            numbers["directions"] = new JsonObject { ["worst_deg"] = R(worst.Degrees, 2), ["bone"] = worst.Bone, ["frame"] = worst.Frame, ["kept_offset_deg"] = posture,
                ["legs_solved_worst_deg"] = R(solved.Degrees, 1), ["legs_solved_bone"] = solved.Bone, ["legs_solved_frame"] = solved.Frame, ["foot_reach_miss_cm"] = R(run.FootReachMiss * 100, 2) };
            Add("directions", Grade(worst.Degrees, 3, 10), worst.Degrees,
                $"swung bones follow the source to {worst.Degrees:0.0} deg (worst {worst.Bone}, frame {worst.Frame})" +
                (solved.Bone.Length > 0 ? $"; legs solved onto their feet stand off it by at most {solved.Degrees:0} deg ({solved.Bone}, frame {solved.Frame})" : "") +
                (kept.Count > 0 ? $"; bones keeping their own rest stand off the source's by (deg): {string.Join(", ", kept)}" : ""));
        }

        // ---- feet ----
        {
            var feet = new JsonObject();
            (string Status, double Value, string Detail)? groundRule = null;
            var status = "pass";
            var notes = new List<string>();
            var sides = new[] { "left", "right" }.Where(s => Bone(s + "foot") >= 0).ToArray();
            var footBones = sides.ToDictionary(s => s, s => new[] { Bone(s + "foot"), Bone(s + "toebase"), Bone(s + "toeend") }.Where(b => b >= 0).ToArray());
            var footVertices = sides.ToDictionary(s => s, s => Enumerable.Range(0, mesh.P.Length).Where(v => footBones[s].Contains(rig.Dominant(v))).ToArray());
            var all = footVertices.Values.SelectMany(v => v).ToArray();
            if (all.Length > 0)
            {
                var ground = all.Min(v => mesh.P[v].Y);
                var low = new Dictionary<string, bool[]>();
                var contact = new Dictionary<string, Vector3[]>();
                var theirs = new Dictionary<string, Vector3[]?>();
                var sole = new Dictionary<string, float[]>();
                foreach (var s in sides)
                {
                    var ball = Bone(s + "toebase") is var t and >= 0 ? t : Bone(s + "foot");
                    var sourceBall = run != null ? run.Source[ball] : -1;
                    low[s] = new bool[frames];
                    contact[s] = new Vector3[frames];
                    sole[s] = new float[frames];
                    theirs[s] = sourceBall >= 0 ? new Vector3[frames] : null;
                    for (var f = 0; f < frames; f++)
                    {
                        var posed = play.Skin(f);
                        sole[s][f] = footVertices[s].Length > 0 ? footVertices[s].Min(v => posed.P[v].Y) - ground : 0;
                        contact[s][f] = play.Heads[f][ball];
                        if (sourceBall >= 0) theirs[s]![f] = run!.SourcePos[f][sourceBall] * run.Unit;
                        // Down: by the source's ball of the foot where there is one (it is the clip as made), else by ours.
                        low[s][f] = sourceBall >= 0 ? theirs[s]![f].Y - run!.SourceRest[sourceBall].Y * run.Unit <= 0.012f * h
                            : sole[s][f] <= 0.015f * h && contact[s][f].Y <= rig.Head[ball].Y + 0.012f * h;
                    }
                }
                // A clip that travels in place: its feet ride a belt while they are down. The belt is
                // measured (the way and the median speed of the low feet), and held against root_speed.
                var belt = Vector3.Zero;
                var sourceBelt = Vector3.Zero;
                if (Math.Abs(play.Anim.RootSpeed) > 0.02 * h)
                {
                    Vector3 Belt(Func<string, Vector3[]?> of)
                    {
                        var sum = Vector3.Zero;
                        foreach (var s in sides)
                            if (of(s) is { } at)
                                for (var f = 0; f + 1 < frames; f++)
                                    if (low[s][f] && low[s][f + 1]) sum += at[f + 1] - at[f];
                        sum.Y = 0;
                        if (sum.Length() < 1e-6f) return Vector3.Zero;
                        var way = Vector3.Normalize(sum);
                        var speeds = new List<float>();
                        foreach (var s in sides)
                            if (of(s) is { } at)
                                for (var f = 0; f + 1 < frames; f++)
                                    if (low[s][f] && low[s][f + 1]) speeds.Add(Vector3.Dot(at[f + 1] - at[f], way));
                        speeds.Sort();
                        return way * speeds[speeds.Count / 2];
                    }
                    belt = Belt(s => contact[s]);
                    sourceBelt = Belt(s => theirs[s]);
                    var measured = belt.Length() * fps;
                    numbers["belt"] = new JsonObject { ["measured"] = R(measured), ["root_speed"] = R(Math.Abs(play.Anim.RootSpeed)), ["ratio"] = R(measured / Math.Abs(play.Anim.RootSpeed), 2), ["source_measured"] = R(sourceBelt.Length() * fps) };
                }
                // Planted: down and riding the belt (still, when there is none), by the source where
                // there is one. Without a source a foot that skates would never read as planted: its
                // contacts are the sole's own (Score/FootScan.cs: height and vertical motion).
                var still = MathF.Max(0.3f * MathF.Max(belt.Length(), sourceBelt.Length()), 0.15f * h / (float)fps);
                var own = run == null ? FootScan.Contacts(rig, Path.GetFileNameWithoutExtension(play.Path), play, 1, null, null, ClipTurns.Of(rig.Path, Path.GetFileNameWithoutExtension(play.Path))) : null;
                foreach (var s in sides)
                {
                    if (own != null)
                    {
                        var mine = own.Where(c => c.Side == s).ToList();
                        var worstContact = mine.OrderByDescending(c => c.SlideCm).FirstOrDefault();
                        var down = mine.Sum(c => c.Up - c.Down);
                        var lowestOwn = sole[s].Min();
                        feet[s] = new JsonObject
                        {
                            ["planted_share"] = R(down / (double)Math.Max(1, frames - 1), 2), ["slide_cm"] = R(worstContact?.SlideCm ?? 0, 2), ["source_slide_cm"] = null,
                            ["under_ground_cm"] = R(MathF.Max(0, -lowestOwn) * cm, 2), ["lowest_sole_cm"] = R(lowestOwn * cm, 2), ["lowest_frame"] = Array.IndexOf(sole[s], lowestOwn),
                            ["float_while_planted_cm"] = R(mine.Select(c => c.FloatCm).DefaultIfEmpty(0).Max(), 2),
                            ["contacts"] = new JsonArray([.. mine.Select(c => (JsonNode)new JsonObject
                            {
                                ["down"] = c.Down, ["up"] = c.Up, ["slide_cm"] = R(c.SlideCm, 2), ["path_cm"] = R(c.PathCm, 2), ["peak_mps"] = R(c.PeakMps, 3), ["sink_cm"] = R(c.SinkCm, 2),
                            })]),
                        };
                        var ownSlide = Grade((worstContact?.SlideCm ?? 0) / cm / h, 0.03, 0.08);
                        var ownDig = Grade(MathF.Max(0, -lowestOwn) / h, 0.015, 0.04);
                        foreach (var grade in new[] { ownSlide, ownDig })
                            status = grade == "fail" || status == "fail" ? "fail" : grade == "warn" || status == "warn" ? "warn" : "pass";
                        notes.Add($"{s}: {mine.Count} contacts, down {down * 100 / Math.Max(1, frames - 1)} % of the clip, slides {worstContact?.SlideCm ?? 0:0.0} cm at most" +
                                  (worstContact != null ? $" (frames {worstContact.Down}-{worstContact.Up}, fastest {worstContact.PeakMps:0.00} m/s)" : "") +
                                  $", {(lowestOwn < -0.001f ? $"{-lowestOwn * cm:0.0} cm under the ground at its lowest (frame {Array.IndexOf(sole[s], lowestOwn)})" : "never under the ground")}");
                        continue;
                    }
                    float worstSpan = 0, sourceSpan = 0;
                    var net = Vector3.Zero;
                    var sourceNet = Vector3.Zero;
                    var plantedFrames = 0;
                    var floats = 0f;
                    for (var f = 0; f + 1 < frames; f++)
                    {
                        var step = contact[s][f + 1] - contact[s][f] - belt;
                        var sourceStep = theirs[s] is { } at ? at[f + 1] - at[f] - sourceBelt : step;
                        step.Y = 0;
                        sourceStep.Y = 0;
                        if (low[s][f] && low[s][f + 1] && sourceStep.Length() <= still)
                        {
                            plantedFrames++;
                            floats = MathF.Max(floats, sole[s][f]);
                            net += step;
                            sourceNet += sourceStep;
                            worstSpan = MathF.Max(worstSpan, net.Length());
                            sourceSpan = MathF.Max(sourceSpan, sourceNet.Length());
                        }
                        else { net = Vector3.Zero; sourceNet = Vector3.Zero; }
                    }
                    var lowest = sole[s].Min();
                    var under = -lowest;
                    var lowestFrame = Array.IndexOf(sole[s], lowest);
                    feet[s] = new JsonObject
                    {
                        ["planted_share"] = R(plantedFrames / (double)Math.Max(1, frames - 1), 2), ["slide_cm"] = R(worstSpan * cm, 2),
                        ["source_slide_cm"] = theirs[s] != null ? R(sourceSpan * cm, 2) : null,
                        ["under_ground_cm"] = R(MathF.Max(0, under) * cm, 2), ["lowest_sole_cm"] = R(lowest * cm, 2), ["lowest_frame"] = lowestFrame, ["float_while_planted_cm"] = R(floats * cm, 2),
                    };
                    var added = theirs[s] != null ? worstSpan - sourceSpan : worstSpan;
                    var slide = Grade(added / h, 0.03, 0.08);
                    var dig = Grade(under / h, 0.015, 0.04);
                    var up = Grade(floats / h, 0.03, 0.08);
                    foreach (var grade in new[] { slide, dig, up })
                        status = grade == "fail" || status == "fail" ? "fail" : grade == "warn" || status == "warn" ? "warn" : "pass";
                    notes.Add($"{s}: planted {plantedFrames * 100 / Math.Max(1, frames - 1)} % of the clip, slides {worstSpan * cm:0.0} cm at most{(theirs[s] != null ? $" (the source {sourceSpan * cm:0.0})" : "")}, " +
                              $"{(under > 0.001f ? $"{under * cm:0.0} cm under the ground at its lowest (frame {lowestFrame})" : $"never under the ground")}, at most {floats * cm:0.0} cm up while planted");
                }
                // The whole body against the ground (a death clip lies down on it).
                var deepest = (Depth: 0f, Frame: 0, Vertex: -1);
                var over = new float[frames];
                for (var f = 0; f < frames; f++)
                {
                    var posed = play.Skin(f);
                    over[f] = float.MaxValue;
                    for (var v = 0; v < posed.P.Length; v++)
                    {
                        over[f] = MathF.Min(over[f], posed.P[v].Y - ground);
                        if (ground - posed.P[v].Y > deepest.Depth) deepest = (ground - posed.P[v].Y, f, v);
                    }
                }
                var part = deepest.Vertex >= 0 && rig.Dominant(deepest.Vertex) is var owner and >= 0 ? PoseTest.Segment(rig, owner) : "";
                numbers["ground"] = new JsonObject { ["deepest_cm"] = R(deepest.Depth * cm, 2), ["frame"] = deepest.Frame, ["part"] = part, ["highest_off_cm"] = R(over.Max() * cm, 2), ["off_at_end_cm"] = R(MathF.Max(0, over[^1]) * cm, 2) };
                var sunk = deepest.Depth > 0.015f * h && !part.StartsWith("foot", StringComparison.Ordinal) ? Grade(deepest.Depth / h, 0.03, 0.1) : "pass";
                // The source's own end, by its joints (it has no skin here): a clip cut in the air ends in the air.
                var sourceEnds = run != null ? MathF.Max(0, run.SourcePos[^1].Min(p => p.Y) - run.SourceRest.Min(p => p.Y)) * run.Unit : 0;
                ((JsonObject)numbers["ground"]!)["source_off_at_end_cm"] = run != null ? R(sourceEnds * cm, 2) : null;
                var ends = Grade((over[^1] - sourceEnds) / h, 0.02, 0.06);
                groundRule = (sunk == "fail" || ends == "fail" ? "fail" : sunk == "warn" || ends == "warn" ? "warn" : "pass", Math.Max(deepest.Depth, over[^1]),
                    (deepest.Depth > 0.001f ? $"the {part} goes {deepest.Depth * cm:0.0} cm under the ground (frame {deepest.Frame})" : "nothing goes under the ground") +
                    $"; the clip ends with the body {(over[^1] > 0.001f ? $"{over[^1] * cm:0.0} cm over the ground" : "on the ground")}{(run != null && sourceEnds > 0.001f ? $" (the source's lowest joint {sourceEnds * cm:0.0} cm over where it stands)" : "")}; at its highest it is {over.Max() * cm:0.0} cm off it");
                numbers["feet"] = feet;
                Add("feet", status, notes.Count, string.Join("; ", notes) + (numbers["belt"] is JsonObject ride ? $"; feet on the ground travel {ride["measured"]} m/s against root_speed {ride["root_speed"]}" : ""));
                if (groundRule is { } g) Add("ground", g.Status, g.Value, g.Detail);
            }
        }

        // ---- the body through itself ----
        {
            var samples = Enumerable.Range(0, Math.Min(frames, 36)).Select(k => frames <= 36 ? k : (int)Math.Round(k * (frames - 1) / 35.0)).Distinct().ToList();
            foreach (var (_, frame) in play.Markers)
                if (frame >= 0 && frame < frames && !samples.Contains((int)frame)) samples.Add((int)frame);
            var worst = (Count: 0, Frame: 0, Depth: 0f);
            var others = (Count: 0, Frame: 0);
            var arms = (Count: 0, Frame: 0);
            var pairs = new Dictionary<(string, string), int>();
            float stretch = 1, squash = 1;
            var dummy = new PoseDef { Name = "frame" };
            static bool Arm(string s) => s.StartsWith("hand", StringComparison.Ordinal) || s.StartsWith("forearm", StringComparison.Ordinal);
            bool Body(string s) => s is "torso" or "head" || s.StartsWith("thigh", StringComparison.Ordinal) || rig.Short.Any(n => n.StartsWith(s, StringComparison.Ordinal) && rig.Extra[Array.IndexOf(rig.Short, n)]);
            foreach (var f in samples)
            {
                var m = PoseTest.Measure(rig, dummy, play.Skin(f));
                if (m.Penetrating > worst.Count) worst = (m.Penetrating, f, m.PenetrationDepth);
                var armCount = 0;
                var apart = m.Penetrating - m.Pairs.Where(p => p.A == p.B).Sum(p => p.Count);
                if (apart > others.Count) others = (apart, f);
                foreach (var (own, other, count) in m.Pairs)
                {
                    if (pairs.GetValueOrDefault((own, other)) < count) pairs[(own, other)] = count;
                    if ((Arm(own) && Body(other)) || (Arm(other) && Body(own))) armCount += count;
                }
                if (armCount > arms.Count) arms = (armCount, f);
                stretch = MathF.Max(stretch, m.StretchP99);
                squash = MathF.Min(squash, m.SquashP01);
            }
            var top = pairs.OrderByDescending(p => p.Value).Take(5).ToList();
            numbers["body"] = new JsonObject
            {
                ["frames_sampled"] = samples.Count, ["worst_inside"] = worst.Count, ["worst_frame"] = worst.Frame, ["inside_another_part"] = others.Count, ["inside_another_frame"] = others.Frame, ["deepest_cm"] = R(worst.Depth * cm, 2),
                ["arms_in_body"] = arms.Count, ["arms_frame"] = arms.Frame, ["stretch_p99"] = R(stretch), ["squash_p01"] = R(squash),
                ["pairs"] = new JsonArray([.. top.Select(p => (JsonNode)new JsonObject { ["part"] = p.Key.Item1, ["inside"] = p.Key.Item2, ["vertices"] = p.Value })]),
            };
            var share = others.Count / (double)mesh.P.Length;
            Add("body", Grade(Math.Max(share / 0.02, arms.Count / (0.01 * mesh.P.Length)), 1, 3), others.Count,
                worst.Count == 0 ? "no part of the body inside another in any frame"
                : $"at most {others.Count} vertices inside another part (frame {others.Frame}) and {worst.Count} counting a part inside itself (frame {worst.Frame}, {worst.Depth * cm:0.0} cm deep): {string.Join(", ", top.Select(p => $"{p.Key.Item1} in {p.Key.Item2} {p.Value}"))}; " +
                  $"hands or forearms in torso, head, ears or thighs: {arms.Count}{(arms.Count > 0 ? $" (frame {arms.Frame})" : "")}");
            Add("deformation", Grade(Math.Max(stretch - 1.5, (0.6 - squash) * 2), 0, 0.4), stretch, $"over the clip the 99th percentile edge stretch is x{stretch:0.00}, the 1st percentile squash x{squash:0.00}");
        }

        // ---- two hands ----
        if (Bone("lefthand") is var leftHand and >= 0 && Bone("righthand") is var rightHand and >= 0)
        {
            var own = Enumerable.Range(0, frames).Select(f => (play.Heads[f][leftHand] - play.Heads[f][rightHand]).Length()).ToArray();
            int ls = Bone("leftarm"), rs = Bone("rightarm");
            var shoulders = ls >= 0 && rs >= 0 ? (rig.Head[ls] - rig.Head[rs]).Length() : 0.25f * h;
            var hands = new JsonObject { ["min_cm"] = R(own.Min() * cm, 1), ["max_cm"] = R(own.Max() * cm, 1), ["mean_cm"] = R(own.Average() * cm, 1), ["shoulder_width_cm"] = R(shoulders * cm, 1) };
            var twoHanded = false;
            float[]? theirs = null;
            float scale = 1;
            if (run != null && run.Source[leftHand] >= 0 && run.Source[rightHand] >= 0)
            {
                theirs = Enumerable.Range(0, frames).Select(f => (run.SourcePos[f][run.Source[leftHand]] - run.SourcePos[f][run.Source[rightHand]]).Length()).ToArray();
                var theirShoulders = ls >= 0 && rs >= 0 && run.Source[ls] >= 0 && run.Source[rs] >= 0 ? (run.SourceRest[run.Source[ls]] - run.SourceRest[run.Source[rs]]).Length() : 1;
                scale = shoulders / MathF.Max(theirShoulders, 1e-5f);
                var mean = theirs.Average();
                twoHanded = theirs.Max() - theirs.Min() < 0.25f * theirShoulders && mean < 1.3f * theirShoulders;
                hands["source_min"] = R(theirs.Min() / theirShoulders, 2);
                hands["source_max"] = R(theirs.Max() / theirShoulders, 2);
                hands["own_min"] = R(own.Min() / shoulders, 2);
                hands["own_max"] = R(own.Max() / shoulders, 2);
            }
            hands["two_handed"] = twoHanded;
            numbers["hands"] = hands;
            if (twoHanded && theirs != null)     // twoHanded is only measured from the source's hands
            {
                var spread = own.Max() - own.Min();
                var off = Enumerable.Range(0, frames).Max(f => MathF.Abs(own[f] - theirs[f] * scale));
                hands["variation_cm"] = R(spread * cm, 1);
                hands["off_source_cm"] = R(off * cm, 1);
                Add("two hands", Grade(spread / h, 0.03, 0.09), spread,
                    $"the source keeps its hands {theirs.Min() * scale * cm:0.#}..{theirs.Max() * scale * cm:0.#} cm apart (at this character's shoulder width); here {own.Min() * cm:0.#}..{own.Max() * cm:0.#} cm, varying {spread * cm:0.0} cm");
            }
        }

        // ---- steps: the loop's seam and sudden jumps ----
        {
            var root = rig.Bones.FindIndex(b => b.ParentIndex < 0);
            float Step(Vector3[] a, Vector3[] b, bool free, out int bone)
            {
                var shift = free ? new Vector3(b[root].X - a[root].X, 0, b[root].Z - a[root].Z) : Vector3.Zero;
                var worst = 0f;
                bone = 0;
                for (var j = 0; j < a.Length; j++)
                {
                    var d = (b[j] - shift - a[j]).Length();
                    if (d > worst) { worst = d; bone = j; }
                }
                return worst;
            }
            var steps = new float[Math.Max(0, frames - 1)];
            var jump = (Ratio: 0f, Step: 0f, Frame: 0, Bone: "", Source: 0f);
            for (var f = 0; f + 1 < frames; f++)
            {
                steps[f] = Step(play.Heads[f], play.Heads[f + 1], false, out var bone);
                var theirs = 0f;
                if (run != null)
                    for (var i = 0; i < run.SourcePos[f].Length; i++) theirs = MathF.Max(theirs, (run.SourcePos[f + 1][i] - run.SourcePos[f][i]).Length() * run.Unit);
                var ratio = run != null ? steps[f] / (theirs + 0.01f * h) : 0;
                if (run != null ? ratio > jump.Ratio : steps[f] > jump.Step) jump = (ratio, steps[f], f, rig.Short[bone], theirs);
            }
            var sorted = steps.Where(s => s > 1e-5f).OrderBy(s => s).ToArray();
            var median = sorted.Length > 0 ? sorted[sorted.Length / 2] : 0;
            if (run == null && median > 0) jump.Ratio = jump.Step / (6 * median + 0.05f * h) * 2.5f;
            numbers["steps"] = new JsonObject { ["median_cm"] = R(median * cm, 2), ["largest_cm"] = R(jump.Step * cm, 2), ["frame"] = jump.Frame, ["bone"] = jump.Bone, ["source_there_cm"] = run != null ? R(jump.Source * cm, 2) : null };
            Add("jumps", Grade(jump.Ratio, 2.5, 5), jump.Ratio,
                frames < 2 ? "one frame" : $"the largest step{(run != null ? " against the source's" : "")} is {jump.Bone} {jump.Step * cm:0.0} cm between frames {jump.Frame} and {jump.Frame + 1}" + (run != null ? $" (the source moves {jump.Source * cm:0.0} cm there)" : $" (median step {median * cm:0.0} cm)"));
            if (frames >= 2)
            {
                var seam = Step(play.Heads[^1], play.Heads[0], Math.Abs(play.Anim.RootSpeed) > 1e-3, out var seamBone);
                numbers["seam"] = new JsonObject { ["cm"] = R(seam * cm, 2), ["bone"] = rig.Short[seamBone], ["steps"] = median > 0 ? R(seam / median, 1) : null };
                if (play.Anim.Loop == true || Math.Abs(play.Anim.RootSpeed) > 1e-3)
                    Add("loop seam", Grade(seam / (3 * median + 0.005f * h), 1, 3), seam, $"the last frame to the first moves {rig.Short[seamBone]} {seam * cm:0.0} cm (an ordinary frame's step is {median * cm:0.0} cm)");
            }
        }

        // ---- markers ----
        {
            var outside = play.Markers.Where(m => m.Frame < 0 || m.Frame > frames - 1).Select(m => m.Name).ToList();
            var differs = sourceMarkers != null && !sourceMarkers.OrderBy(m => m.Frame).ThenBy(m => m.Name).SequenceEqual(play.Markers.OrderBy(m => m.Frame).ThenBy(m => m.Name));
            numbers["markers"] = new JsonArray([.. play.Markers.Select(m => (JsonNode)new JsonObject { ["name"] = m.Name, ["frame"] = m.Frame })]);
            if (play.Markers.Count > 0 || sourceMarkers is { Count: > 0 })
                Add("markers", outside.Count > 0 || differs ? "fail" : "pass", play.Markers.Count,
                    outside.Count > 0 ? "outside the clip: " + string.Join(", ", outside)
                    : differs ? $"not the source's: {string.Join(", ", sourceMarkers!.Select(m => $"{m.Name} {m.Frame}"))} there, {string.Join(", ", play.Markers.Select(m => $"{m.Name} {m.Frame}"))} here"
                    : string.Join(", ", play.Markers.Select(m => $"{m.Name} {m.Frame}")) + (sourceMarkers != null ? " (the source's, at the same frames)" : ""));
        }

        // ---- proportions, for the reader ----
        if (run != null)
        {
            float Length(Func<int, Vector3> at, params string[] chain)
            {
                var total = 0f;
                for (var k = 0; k + 1 < chain.Length; k++)
                {
                    int a = Bone(chain[k]), b = Bone(chain[k + 1]);
                    if (a < 0 || b < 0) return 0;
                    total += (at(b) - at(a)).Length();
                }
                return total;
            }
            Vector3 Own(int j) => rig.Head[j];
            Vector3 Theirs(int j) => run.Source[j] >= 0 ? run.SourceRest[run.Source[j]] : new Vector3(float.NaN);
            float Ratio(params string[] chain) => Length(Own, chain) is var a && Length(Theirs, chain) is var b && b > 1e-5f && !float.IsNaN(b) ? a / b : 0;
            float legs = Ratio("leftupleg", "leftleg", "leftfoot"), arms = Ratio("leftarm", "leftforearm", "lefthand"), torso = Ratio("hips", "spine", "spine1", "spine2", "neck"), wide = Ratio("leftarm", "rightarm");
            numbers["proportions"] = new JsonObject
            {
                ["unit"] = R(run.Unit, 4), ["legs"] = R(legs), ["arms"] = R(arms), ["torso"] = R(torso), ["shoulders"] = R(wide),
                ["arms_per_leg"] = legs > 0 ? R(arms / legs, 2) : null, ["torso_per_leg"] = legs > 0 ? R(torso / legs, 2) : null, ["shoulders_per_leg"] = legs > 0 ? R(wide / legs, 2) : null,
            };
        }
        numbers["score"] = RigCheck.Score(rules);
        numbers["rules"] = new JsonArray(rules.Select(r => (JsonNode)new JsonObject { ["name"] = r.Name, ["status"] = r.Status, ["value"] = r.Value, ["detail"] = r.Detail }).ToArray());
        return (rules, numbers);
    }

    public static string Table(string clip, List<CheckRule> rules)
    {
        var sb = new StringBuilder();
        sb.Append($"clip check {clip}: score {RigCheck.Score(rules)} ({rules.Count(r => r.Status == "pass")} pass, {rules.Count(r => r.Status == "warn")} warn, {rules.Count(r => r.Status == "fail")} fail)\n");
        foreach (var r in rules) sb.Append($"  {r.Status.ToUpperInvariant(),-4} {r.Name,-12} {r.Detail}\n");
        return sb.ToString();
    }

    // ---- the strip ----

    public static Canvas Strip(ClipPlayback play, ClipRun? run, int count, string viewName, string title, bool bones = false, int first = 0, int last = -1, int tileWidth = 300, int tileHeight = 360,
        Func<int, (ClipPlayback Play, Vector3[]? Colours)>? drawn = null)
    {
        // Several views (`front,left`): a row each.
        if (viewName.Contains(','))
            return RigRender.Sheet(title, [.. viewName.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(v => Strip(play, run, count, v, v, bones, first, last, tileWidth, tileHeight, drawn))], 1);
        var rig = play.Rig;
        var h = rig.Mesh.H;
        var frames = play.Frames;
        if (run != null && run.Frames.Length != frames) run = null;
        first = Math.Clamp(first, 0, frames - 1);
        last = last < 0 ? frames - 1 : Math.Clamp(last, first, frames - 1);
        count = Math.Clamp(count, 1, last - first + 1);
        var picks = Enumerable.Range(0, count).Select(k => count == 1 ? first : first + (int)Math.Round(k * (last - first) / (double)(count - 1))).Distinct().ToList();
        var back = viewName switch
        {
            "front" => Vector3.UnitZ, "left" => Vector3.UnitX, "right" => -Vector3.UnitX, "back" => -Vector3.UnitZ,
            "threequarter" => Vector3.Normalize(new Vector3(0.6f, 0.18f, 0.8f)),
            _ => throw new ArgumentException($"--view {viewName}: front, left, right, back or threequarter"),
        };
        var root = rig.Bones.FindIndex(b => b.ParentIndex < 0);
        var ground = rig.Mesh.Min.Y;
        var radius = 0.6f * h;
        var tiles = new List<Canvas>();
        if (run != null)
        {
            var sourceRoot = run.Source[root] >= 0 ? run.Source[root] : 0;
            float top = run.SourceRest.Max(p => p.Y), bottom = run.SourceRest.Min(p => p.Y);
            var size = (rig.Head.Max(p => p.Y) - ground) / MathF.Max(1e-5f, top - bottom);
            foreach (var f in picks)
            {
                var canvas = new Canvas(tileWidth, tileHeight, RigRender.Background) { Depth = null };
                var joints = run.SourcePos[f];
                var centre = new Vector3(joints[sourceRoot].X, bottom + 0.5f * h / size, joints[sourceRoot].Z);
                var right = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, back));
                var up = Vector3.Cross(back, right);
                var scale = MathF.Min(tileWidth, tileHeight) * 0.5f / radius * size;
                Vector2 Project(Vector3 p) => new(tileWidth * 0.5f + Vector3.Dot(p - centre, right) * scale, tileHeight * 0.5f - Vector3.Dot(p - centre, up) * scale);
                var floor = Project(new Vector3(centre.X, bottom, centre.Z));
                canvas.Line(0, floor.Y, tileWidth, floor.Y, 1, new Rgba32(70, 74, 84));
                for (var i = 0; i < joints.Length; i++)
                {
                    var p = run.Clip.Parents[i];
                    if (p < 0 || (run.Clip.Parents[p] < 0 && !run.Source.Contains(p))) continue;      // not the line from a scene root to the hips
                    Vector2 a = Project(joints[p]), b = Project(joints[i]);
                    var name = ClipNames.Canonical(run.Clip.Names[i]);
                    var tint = name.StartsWith("left", StringComparison.Ordinal) ? new Rgba32(255, 150, 90) : name.StartsWith("right", StringComparison.Ordinal) ? new Rgba32(110, 190, 255) : new Rgba32(240, 240, 240);
                    canvas.Line(a.X, a.Y, b.X, b.Y, 2f, tint);
                }
                canvas.Text(6, 6, $"SOURCE F{f}", new Rgba32(255, 255, 255), 1, new Rgba32(0, 0, 0));
                tiles.Add(canvas);
            }
        }
        foreach (var f in picks)
        {
            var (figure, colours) = drawn?.Invoke(f) ?? (play, null);
            var posed = figure.Skin(f);
            var view = new View { Name = viewName, Back = back, Centre = new Vector3(play.Heads[f][root].X, ground + 0.5f * h, play.Heads[f][root].Z), Radius = radius };
            var marks = string.Join(" ", play.Markers.Where(m => (int)m.Frame == f).Select(m => m.Name.ToUpperInvariant()));
            var canvas = RigRender.Shot(figure.Rig, view, new ShotOptions { Width = tileWidth, Height = tileHeight, TriColour = colours, Positions = posed.P, Heads = posed.Heads, Tails = posed.Tails, Labels = "none", Bones = bones });
            var right = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, back));
            var up = Vector3.Cross(back, right);
            var floorY = tileHeight * 0.5f - Vector3.Dot(new Vector3(0, ground, 0) - new Vector3(0, view.Centre.Value.Y, 0), up) * (MathF.Min(tileWidth, tileHeight) * 0.5f / radius);
            canvas.Line(0, floorY, tileWidth, floorY, 1, new Rgba32(70, 74, 84));
            canvas.Text(6, 6, $"F{f}{(marks.Length > 0 ? " " + marks : "")}", new Rgba32(255, 255, 255), 1, new Rgba32(0, 0, 0));
            tiles.Add(canvas);
        }
        return RigRender.Sheet(title, tiles, picks.Count);
    }
}
