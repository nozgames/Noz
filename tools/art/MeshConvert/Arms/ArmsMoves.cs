//
//  `arms check`'s move rows: can the eye follow a hand from one thing it holds to the next (README
//  "First-person arms", "Moves"). The recipe beside the clips (`<gun>.keys`) says where each hand is
//  in contact: a run of keys at one place that are not `pass=#true` (the fore-end, the magazine, the
//  pouch, the handle). A move is from the last key of one such run to the first of the next at
//  another place; the clip itself is measured over it, at 1/60 s:
//
//    ms          how long the move takes
//    cm, deg     how far the wrist goes and turns, straight from one contact to the next (the view)
//    step        the wrist's largest step in 1/60 s (cm) and its largest turn (degrees) on the screen
//    frames      the move's distance over its largest step: how many steps it would take at its
//                fastest. Under Frames (and the step over StepFloor) fails `quick`: the hand is there
//                in a frame or two
//    arrive      the wrist's speed over its last two whole steps into the next contact, in that
//                contact's frame (the gun's, or the view's for one off the gun), against its fastest
//                there: at Snap of it or more (and over SnapFloor cm a step) it never slowed, `snap`
//
//  Only what is on the screen counts (the wrist or the knuckles in the picture): a hand may leave
//  for the pouch as fast as it likes.
//
//  A move made quick on purpose (a slap, a throw) says why in the recipe: `quick="<reason>"` on any
//  of its keys, from the last of the run it leaves to the first of the one it reaches. It is then
//  told, not failed. The limits came from measuring every gun (README "Moves": the table).
//

using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using MeshConvert.Rig;
using NoZ;

namespace MeshConvert.Arms;

public sealed class MoveRow
{
    public string Clip = "", Side = "", From = "", To = "", Level = "pass", Why = "", Quick = "";
    public float Start, End, Cm, Deg, StepCm, StepDeg, Frames;
    public float SeenMs, SeenCm;                            // the part of it on the screen: its time, the wrist's path
    public float HeldPeak, Arrive;                          // in the contact's frame: the largest step, the last two whole steps'
    public float HeldCm;                                    // the wrist's path in that frame
    public bool FromSeen, ToSeen, Stays;
    public float Ms => End - Start;
}

public static class ArmsMoves
{
    // Set from clips: a reload that reads well takes 6.8 to 12 steps at its fastest, a return of the hand judged
    // too abrupt 2.5.
    public const float Frames = 4, StepFloor = 1;              // steps; cm a step: slower is never too quick
    public const float Snap = 0.75f, SnapFloor = 1;             // of the fastest; cm a step

    public sealed class Contact
    {
        public string Place = "", On = "gun";
        public float Start, End;                                // ms: its first and last key
    }

    public sealed class Track
    {
        public string Clip = "";
        public bool Left;
        public List<Contact> Contacts = [];
        public List<(float Ms, string Quick)> Quick = [];
    }

    // The recipe beside the clips: its `gun`, and each clip with the node its tracks are read from (`like`: another
    // clip's) and the places it uses in that one's stead. Null and none without a recipe.
    public static (KdlNode? Root, List<(string Name, KdlNode Node, Dictionary<string, string> Swap)> Clips) Recipe(ArmsScene scene)
    {
        var path = System.IO.Path.Combine(scene.Folder, scene.Gun + ".keys");
        var read = new List<(string, KdlNode, Dictionary<string, string>)>();
        if (!File.Exists(path)) return (null, read);
        var root = KdlDocument.Parse(File.ReadAllText(path), path).Nodes.Find(n => n.Name == "gun");
        if (root == null) return (null, read);
        // A clip's own recipe beside the gun's (`rifle_gesture_frag.keys`, `gun rifle`): its places and clips are read as the gun's.
        foreach (var own in Directory.GetFiles(scene.Folder, scene.Gun + "_*.keys").OrderBy(f => f, StringComparer.Ordinal))
            if (KdlDocument.Parse(File.ReadAllText(own), own).Nodes.Find(n => n.Name == "gun") is { Children: { } more } && root.Children != null)
                root.Children.AddRange(more);
        var clips = new Dictionary<string, KdlNode>();
        foreach (var node in root.Children ?? []) if (node.Name == "clip") clips[node.GetString(0)] = node;
        foreach (var (name, clip) in clips)
        {
            var node = clip;
            var swap = new Dictionary<string, string>();
            if (clip.PropString("like", "") is { Length: > 0 } like && clips.TryGetValue(like, out var other))
            {
                foreach (var pair in clip.PropString("swap", "").Split(' ', StringSplitOptions.RemoveEmptyEntries)) swap[pair.Split('=')[0]] = pair.Split('=')[1];
                node = other;
            }
            read.Add((name, node, swap));
        }
        return (root, read);
    }

    // Each clip's hands, as the recipe beside the clips writes them. None: no recipe.
    public static List<Track> Tracks(ArmsScene scene)
    {
        var tracks = new List<Track>();
        var (root, clips) = Recipe(scene);
        if (root == null) return tracks;
        var on = new Dictionary<(bool, string), string>();
        var from = new Dictionary<(bool, string), string>();
        foreach (var node in root.Children ?? [])
        {
            if (node.Name is "left" or "right")
            {
                var key = (node.Name == "left", node.GetString(0));
                if (node.Prop("on") != null) on[key] = node.PropString("on", "gun");
                if (node.Prop("from") != null) from[key] = node.PropString("from", "");
            }
        }
        string On(bool left, string place)
        {
            for (var n = 0; n < 8; n++)
            {
                if (on.TryGetValue((left, place), out var o)) return o;
                if (!from.TryGetValue((left, place), out place!)) break;
            }
            return "gun";
        }
        foreach (var (name, node, swap) in clips)
        {
            foreach (var left in new[] { true, false })
            {
                var track = node.Children?.Find(c => c.Name == (left ? "left" : "right"));
                if (track == null) continue;
                var t = new Track { Clip = name, Left = left };
                Contact? run = null;
                foreach (var k in track.Children ?? [])
                {
                    if (k.Name != "k") continue;
                    var ms = k.GetFloat(0);
                    var place = k.Args.Count > 1 && k.Arg(1).IsString ? k.GetString(1) : "";
                    place = swap.GetValueOrDefault(place, place);
                    if (k.Prop("quick") != null) t.Quick.Add((ms, k.PropString("quick", "")));
                    if (k.PropBool("pass", false) || place.Length == 0) { run = null; continue; }
                    if (run != null && run.Place == place) { run.End = ms; continue; }
                    run = new Contact { Place = place, On = On(left, place), Start = ms, End = ms };
                    t.Contacts.Add(run);
                }
                tracks.Add(t);
            }
        }
        return tracks;
    }

    public const float Step = 1000f / 60;

    // The moves of one clip's hand: each from one contact to the next.
    public static List<MoveRow> Clip(ArmsScene scene, GameClip clip, Track track, Action<string>? trace = null)
    {
        var rows = new List<MoveRow>();
        var limb = track.Left ? scene.Left : scene.Right;
        var fps = clip.Anim.Fps;
        var last = (clip.Anim.End ?? 0) * 1000 / fps;
        for (var c = 0; c + 1 < track.Contacts.Count; c++)
        {
            Contact a = track.Contacts[c], b = track.Contacts[c + 1];
            var start = a.End;
            var end = MathF.Min(b.Start, (float)last);
            if (end <= start) continue;
            var count = Math.Max(1, (int)MathF.Ceiling((end - start) / Step - 0.01f));
            var times = Enumerable.Range(0, count + 1).Select(i => MathF.Min(end, start + i * Step)).ToArray();
            var worlds = times.Select(ms => clip.World(ms * fps / 1000)).ToArray();
            // The destination's own frame: the gun (a part of it too: a magazine may ride in the hand), or the view.
            var frameBone = b.On == "view" ? -1 : scene.Weapon;
            Vector3 Wrist(Matrix4x4[] w) => w[limb.Hand].Translation;
            Vector3 Held(Matrix4x4[] w)
            {
                if (frameBone < 0) return Wrist(w);
                Matrix4x4.Invert(w[frameBone], out var inverse);
                return Vector3.Transform(Wrist(w), inverse);
            }
            var row = new MoveRow { Clip = track.Clip, Side = track.Left ? "left" : "right", From = a.Place, To = b.Place, Start = start, End = end };
            row.Cm = (Wrist(worlds[^1]) - Wrist(worlds[0])).Length() * 100;
            row.Deg = ScoreClips.Between(ArmScan.Rotation(worlds[^1][limb.Hand]), ArmScan.Rotation(worlds[0][limb.Hand]));
            var steps = new float[count];
            var turns = new float[count];
            var held = new float[count];
            var heldCm = 0f;
            // On the screen: the wrist or the knuckles (the left wrist under the fore-end is below the picture's edge).
            var seen = worlds.Select(w => ArmScan.OnScreen(scene, w[limb.Hand].Translation) || ArmScan.OnScreen(scene, w[limb.Fingers[2][0]].Translation)).ToArray();
            (row.FromSeen, row.ToSeen) = (seen[0], seen[^1]);
            for (var i = 1; i <= count; i++)
            {
                // A short last step is scaled to a whole one.
                var span = MathF.Max(1e-3f, times[i] - times[i - 1]);
                var scale = Step / span;
                steps[i - 1] = (Wrist(worlds[i]) - Wrist(worlds[i - 1])).Length() * 100 * scale;
                turns[i - 1] = ScoreClips.Between(ArmScan.Rotation(worlds[i][limb.Hand]), ArmScan.Rotation(worlds[i - 1][limb.Hand])) * scale;
                held[i - 1] = (Held(worlds[i]) - Held(worlds[i - 1])).Length() * 100 * scale;
                heldCm += held[i - 1] / scale;
                if (!seen[i] && !seen[i - 1]) continue;         // off the screen, nobody follows it
                row.StepCm = MathF.Max(row.StepCm, steps[i - 1]);
                row.StepDeg = MathF.Max(row.StepDeg, turns[i - 1]);
                row.SeenMs += span;
                row.SeenCm += steps[i - 1] / scale;
            }
            row.Frames = row.StepCm > 1e-4f ? row.Cm / row.StepCm : float.PositiveInfinity;
            row.HeldPeak = held.Max();
            row.HeldCm = heldCm;
            // From one place on the gun to another that hardly moves the hand on it (the revolver's trigger pulled):
            // the gun carries the hand, the eye follows the gun. Not a move.
            row.Stays = a.On != "view" && b.On != "view" && heldCm < StepFloor;
            // The last two whole steps (a short last one counts with the step before it).
            var tail = times[^1] - times[^2] < Step / 2 && count >= 3 ? new[] { count - 3, count - 2 } : count >= 2 ? new[] { count - 2, count - 1 } : new[] { 0 };
            var into = 0f;
            var tailMs = 0f;
            for (var i = tail[0]; i < count; i++) { into += held[i] * (times[i + 1] - times[i]) / Step; tailMs += times[i + 1] - times[i]; }
            row.Arrive = into / MathF.Max(1, tailMs / Step);
            row.Quick = string.Join("; ", track.Quick.Where(q => q.Ms >= start - 0.5f && q.Ms <= b.Start + 0.5f).Select(q => q.Quick));
            var why = new List<string>();
            if (!row.Stays && row.Frames < Frames && row.StepCm > StepFloor) why.Add($"quick: {row.Cm:0.0} cm in {row.Frames:0.0} steps at its fastest ({row.StepCm:0.0} cm), under {Frames:0}");
            if (!row.Stays && row.ToSeen && row.Arrive >= Snap * row.HeldPeak && row.Arrive > SnapFloor) why.Add($"snap: arrives at {row.Arrive:0.0} cm a step, {row.Arrive / row.HeldPeak * 100:0}% of its fastest");
            row.Why = string.Join("; ", why);
            row.Level = why.Count == 0 ? "pass" : row.Quick.Length > 0 ? "told" : "fail";
            rows.Add(row);
            if (trace == null) continue;
            trace($"{track.Clip} {row.Side} {a.Place} -> {b.Place}, {start:0}..{end:0} ms: ms  wrist cm a step (view)  in {b.On}'s frame  deg");
            for (var i = 1; i <= count; i++)
                trace(FormattableString.Invariant($"  {times[i],6:0}{(seen[i] || seen[i - 1] ? " " : "-")} {steps[i - 1],6:0.00}  {held[i - 1],6:0.00}  {turns[i - 1],6:0.0}"));
        }
        return rows;
    }

    public static string Table(IReadOnlyList<MoveRow> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{"clip",-24}{"arm",-6}{"from -> to",-20}{"ms",12}{"cm",7}{"deg",5}{"seen ms",9}{"step cm",9}{"deg",5}{"frames",8}{"arrive",8}{"of",6}  ");
        foreach (var r in rows)
            sb.AppendLine(FormattableString.Invariant($"{r.Clip,-24}{r.Side,-6}{r.From + " -> " + r.To,-20}{$"{r.Start:0}..{r.End:0}",12}{r.Cm,7:0.0}{r.Deg,5:0}{r.SeenMs,9:0}{r.StepCm,9:0.00}{r.StepDeg,5:0}{r.Frames,8:0.0}{r.Arrive,8:0.00}{(r.HeldPeak > 0 ? r.Arrive / r.HeldPeak * 100 : 0),5:0}%{(r.ToSeen ? "" : "-")}  {(r.Stays ? $"(on the gun all the way, {r.HeldCm:0.0} cm on it: the gun carries it)" : r.Level == "pass" ? "" : r.Level == "told" ? $"told ({r.Why}; quick: {r.Quick})" : "! " + r.Why)}"));
        sb.Append($"{rows.Count(r => r.Level == "fail")} fail, {rows.Count(r => r.Level == "told")} quick on purpose, of {rows.Count} moves (quick: under {Frames:0} steps at its fastest, a step over {StepFloor} cm; snap: arriving at {Snap * 100:0}% of its fastest or more, over {SnapFloor} cm a step; a trailing - : it arrives off the screen)");
        return sb.ToString();
    }

    public static JsonArray Json(IEnumerable<MoveRow> rows) => new([.. rows.Select(r => (JsonNode)new JsonObject
    {
        ["clip"] = r.Clip, ["arm"] = r.Side, ["from"] = r.From, ["to"] = r.To, ["start"] = r.Start, ["end"] = r.End, ["cm"] = MathF.Round(r.Cm, 2), ["step_cm"] = MathF.Round(r.StepCm, 2), ["step_deg"] = MathF.Round(r.StepDeg, 1),
        ["deg"] = MathF.Round(r.Deg, 1), ["seen_ms"] = MathF.Round(r.SeenMs), ["frames"] = float.IsInfinity(r.Frames) ? null : MathF.Round(r.Frames, 2), ["arrive"] = MathF.Round(r.Arrive, 2), ["arrive_peak"] = MathF.Round(r.HeldPeak, 2), ["arrive_seen"] = r.ToSeen, ["held_cm"] = MathF.Round(r.HeldCm, 2), ["stays"] = r.Stays, ["level"] = r.Level, ["why"] = r.Why, ["quick"] = r.Quick,
    })]);
}
