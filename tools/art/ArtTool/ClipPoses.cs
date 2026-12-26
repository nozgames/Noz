//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The step `pose`: words (PoseText) made into keys (PoseBody has the pose). They are keys on top of the
//  clip, as a user sets them on the editor's timeline: one for each joint at the moments named, one where it
//  comes in, and where a hand would leave what it holds one more. The clip under them stays as it was.
//
//  What was laid is kept beside them in the file (`posed <name>`), so the same text run again knows its own
//  keys: those still as they were laid give way, those a user has changed, moved or taken away since stay
//  so, and the answer names them. What lay under a laid key is kept as `<name>/was`.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class ClipWork
{
    private const float PoseOver = 0.2f;                // seconds it comes in when nothing says how long
    private const float PoseLoose = 0.008f;             // of the height: what a hand may leave what it holds
    private const string Was = "/was";

    private readonly Dictionary<string, AnimEdits> _laid;

    private static readonly AnimChannel[] Both = [AnimChannel.Rotation, AnimChannel.Translation];

    private static bool Same(AnimChannel channel, AnimKey a, AnimKey b)
    {
        if (channel == AnimChannel.Translation) return Vector3.Distance(a.Value, b.Value) < 0.0005f;
        return Between(Turn(a.Value), Turn(b.Value)) < 0.1f;
        static Quaternion Turn(Vector3 euler) => RigImporter.EulerXyz(euler);
    }

    // `pose wave.pose`, `pose at 0.3s | hand_r ...`, `pose second: at ...`, `pose off`; `anew` last.
    private void Pose(string step)
    {
        var rest = step.Trim()[4..].Trim();
        var anew = rest.EndsWith(" anew", StringComparison.Ordinal);
        if (anew) rest = rest[..^5].Trim();
        var name = "pose";
        if (rest == "off" || rest.EndsWith(" off", StringComparison.Ordinal) && !rest.Contains('|') && !rest.StartsWith("at ", StringComparison.Ordinal))
        {
            if (rest.Length > 3) name = Path.GetFileNameWithoutExtension(rest[..^4].Trim());
            var tracks = Tracks(name);
            if (tracks.Count == 0) throw new ArtException(_laid.Keys.Where(k => !k.EndsWith(Was, StringComparison.Ordinal)).ToArray() is { Length: > 0 } there ? $"no pose `{name}` in it; there is {string.Join(", ", there)}" : "there is no pose in it");
            var (had, left) = (tracks.Sum(t => _laid[t].KeyCount), new HashSet<(string, AnimChannel, int)>());
            foreach (var track in tracks)
            {
                left.UnionWith(TakeBack(track, anew));
                _laid.Remove(track);
            }
            Said.Add($"pose{(name == "pose" ? "" : " " + name)}: its {had} keys are taken off" + (left.Count > 0 ? $", but for {Kept(left)}" : ""));
            return;
        }
        string text;
        if (rest.EndsWith(".pose", StringComparison.OrdinalIgnoreCase))
        {
            var file = new[] { _from, _studio.Game.Root, Path.GetDirectoryName(_model.File)! }.Select(f => Path.GetFullPath(Path.Combine(f, rest))).FirstOrDefault(File.Exists) ?? throw new ArtException($"there is no {rest} in {_from}");
            (text, name) = (File.ReadAllText(file), Path.GetFileNameWithoutExtension(file));
        }
        else
        {
            var colon = rest.IndexOf(':');
            if (colon > 0 && rest[..colon].All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')) (name, rest) = (rest[..colon], rest[(colon + 1)..].Trim());
            text = rest;
        }
        Pose(PoseText.Read(text, name), name, anew);
    }

    private bool _struck;                               // a pose of this call hits

    // What a text of this name laid, the last first as far as is known.
    private List<string> Tracks(string name) => [.. _laid.Keys.Where(k => (k == name || k.StartsWith(name + "/", StringComparison.Ordinal)) && !k.EndsWith(Was, StringComparison.Ordinal)).OrderByDescending(k => k, StringComparer.Ordinal)];

    // Each of its tracks on top of those before it.
    private void Pose(List<PoseText> all, string name, bool anew)
    {
        // Nothing moves in it: it is as long as what is done in it.
        var last = all.SelectMany(p => p.Moments).Select(m => (Frame: (int)MathF.Round(At(m.At)), m.At)).MaxBy(m => m.Frame);
        if (last.Frame > End)
        {
            if (!Still) throw new ArtException(FormattableString.Invariant($"at {last.At}: the clip ends at {Length:0.##}s, frame {End} (`length` before it; one that began with from=rest: say from=rest again, and it is as long as its last moment)"));
            _played = [.. _played, .. Enumerable.Range(End, last.Frame - End).Select(_ => (JointPose[])_played[^1].Clone())];
            _keys = null;
        }

        // What it laid before goes first, the uppermost before what it lies on.
        var before = Tracks(name);
        string[] now = [.. all.Select(p => p.Name)];
        var kept = new Dictionary<string, HashSet<(string, AnimChannel, int)>>();
        foreach (var track in before.OrderByDescending(t => Array.IndexOf(now, t) is >= 0 and var at ? at : now.Length))
        {
            kept[track] = TakeBack(track, anew);
            _laid.Remove(track);
        }
        foreach (var said in all) Pose(said, kept.GetValueOrDefault(said.Name) ?? [], before.Contains(said.Name));
    }

    private readonly record struct Posed(int Frame, Dictionary<string, PoseGoal> Goals, string Moment, PoseMoment? Of = null)
    {
        public bool Hits => Of is { Hit.Length: > 0 };
        // What struck doesn't stay where it hit; the feet and the other hand do.
        public bool Leaves(PoseBody body, PoseBody.Limb limb) => Of is { Hit: "through" or "back" } && body.Striking(Of.Lines).Contains(limb.End);
    }

    // kept: keys it laid before that a user has changed since. again: it laid some before.
    private void Pose(PoseText said, HashSet<(string Bone, AnimChannel Channel, int Frame)> kept, bool again)
    {
        var body = new PoseBody(_model, _mesh, _rig);
        var over = said.Over is { } word ? Span(word) : PoseOver * Fps;
        var at = said.Moments.Select(m => At(m.At)).Select(f => (int)MathF.Round(f)).ToArray();
        for (var i = 0; i < at.Length; i++)
        {
            if (at[i] < 0 || i > 0 && at[i] <= at[i - 1]) throw new ArtException($"at {said.Moments[i].At}: the moments go forward, each a frame at least after the one before");
        }

        var under = _played.Select((_, f) => Under(f)).ToArray();
        var clip = _played.Select(p => (JointPose[])p.Clone()).ToArray();

        // The keys: each moment, where it comes in, and the last of the moment before when it takes a time of its own.
        var goals = new Dictionary<string, PoseGoal>();
        var always = _loop == true && !said.Moments.Any(m => m.Off);        // a loop that is posed all the way round
        var keys = new List<Posed>();
        for (var i = 0; i < at.Length; i++)
        {
            var moment = said.Moments[i];
            var before = goals;
            goals = moment.Off ? [] : new Dictionary<string, PoseGoal>(goals);
            foreach (var line in moment.Lines) body.Ask(goals, line);
            var fresh = i == 0 || said.Moments[i - 1].Off;
            var start = (int)MathF.Round(at[i] - (moment.Over is { } own ? MathF.Max(Span(own), 1f) : over));
            if (i == 0 ? !always && at[0] > 0 : (fresh || moment.Over != null) && start > at[i - 1]) keys.Add(new Posed(Math.Max(start, 0), before, ""));
            keys.Add(new Posed(at[i], goals, moment.At, moment));
        }
        var poses = keys.Select(k => body.Solve(clip[k.Frame], k.Goals)).ToArray();

        var turned = Enumerable.Range(0, _rig.JointCount).Where(j => keys.Where((k, i) => Between(poses[i][j].Rotation, clip[k.Frame][j].Rotation) > 0.05f).Any()).ToArray();
        var moved = Enumerable.Range(0, _rig.JointCount).Where(j => keys.Where((k, i) => Vector3.Distance(poses[i][j].Translation, clip[k.Frame][j].Translation) > 1e-5f * _height).Any()).ToArray();
        if (turned.Length + moved.Length == 0) throw new ArtException("the pose is what the clip does there anyway");
        // As laid now, and what was there before.
        var (laid, was) = (AnimEdits.Empty, AnimEdits.Empty);
        void Lay(int joint, AnimChannel channel, int frame, JointPose wanted)
        {
            var bone = _rig.BoneNames[joint];
            var (rotation, way) = AnimSampler.OffsetFor(under[frame][joint], wanted);
            var first = !laid.HasKey(bone, channel, frame);     // else what is there is its own
            laid = laid.WithKey(bone, channel, frame, channel == AnimChannel.Rotation ? RigImporter.ToEulerXyz(rotation, null) : way);
            if (kept.Contains((bone, channel, frame))) return;
            if (first && _edits.Key(bone, channel, frame) is { } there) was = was.WithKey(bone, channel, frame, there.Value);
            _edits = _edits.WithKey(bone, channel, frame, laid.Key(bone, channel, frame)!.Value.Value);
        }
        // No body arrives all at once. What is nearer the middle comes first and the outermost at the moment itself; out
        // of a hold it goes in the same order. So a hand is at its place when it is told to be, and as long.
        var step = said.Follow is { } apart ? Span(apart) : Fps / 30f;
        if (step < 0f) throw new ArtException("follow: 0 or more frames from one joint to the next");
        var order = turned.Concat(moved).Distinct().ToDictionary(j => j, body.Order);
        var (soonest, latest) = (order.Values.Min(), order.Values.Max());
        bool Alike(int i) => i > 0 && keys[i - 1].Goals.Count == keys[i].Goals.Count && keys[i].Goals.All(g => keys[i - 1].Goals.TryGetValue(g.Key, out var same) && ReferenceEquals(same, g.Value));
        // Of the way between two keys a third at most.
        float Room(int i) => latest == soonest || i <= 0 || i >= keys.Count ? 0f : MathF.Min(step, (keys[i].Frame - keys[i - 1].Frame) / (3f * (latest - soonest)));
        // A blow is there at once, he and what he hits with, or he would be still already when it lands.
        var strikes = keys.Select(k => k.Hits ? body.Striking(k.Of!.Lines) : []).ToArray();
        var carries = strikes.Select(body.Carrying).ToArray();
        int When(int joint, int i) => strikes[i].Contains(joint) || carries[i].Contains(joint) ? keys[i].Frame : keys[i].Frame + (i == 0 || Alike(i) ? (int)MathF.Round((order[joint] - soonest) * Room(i + 1)) : -(int)MathF.Round((latest - order[joint]) * Room(i)));
        var solved = new Dictionary<(int, int), JointPose[]>();
        JointPose[] Asked(int i, int frame) => frame == keys[i].Frame ? poses[i] : solved.TryGetValue((i, frame), out var there) ? there : solved[(i, frame)] = body.Solve(clip[frame], keys[i].Goals);

        // A limb with a place comes after the rest of him, on top of where that is by then.
        var placed = body.Limbs.Where(l => keys.Any(k => body.Placed(k.Goals).Any(p => p.Limb == l))).ToArray();
        var last = placed.SelectMany(l => new[] { l.Root, l.Mid, l.End }).ToHashSet();
        for (var i = 0; i < keys.Count; i++)
        {
            foreach (var j in turned.Where(j => !last.Contains(j))) Lay(j, AnimChannel.Rotation, When(j, i), Asked(i, When(j, i))[j]);
            foreach (var j in moved) Lay(j, AnimChannel.Translation, When(j, i), Asked(i, When(j, i))[j]);
        }
        Play(under, order.Keys.Where(j => !last.Contains(j) || moved.Contains(j)));
        foreach (var limb in body.Ordered(keys.SelectMany(k => k.Goals).GroupBy(g => g.Key).ToDictionary(g => g.Key, g => g.Last().Value)).Where(placed.Contains))
        {
            int[] joints = [.. new[] { limb.Root, limb.Mid, limb.End }.Where(order.ContainsKey)];
            var its = new List<(int Joint, int Frame, JointPose[] Pose)>();
            for (var i = 0; i < keys.Count; i++)
            {
                var goal = body.Placed(keys[i].Goals).FirstOrDefault(p => p.Limb == limb).Goal;
                var there = goal == null ? null : body.Held(_played[keys[i].Frame], clip[keys[i].Frame], limb, goal);
                // Where it only passes, all of it is there at the moment: a place is a place.
                var passes = goal != null && i > 0 && !Alike(i) && (keys[i].Hits || !(i + 1 < keys.Count ? Alike(i + 1) : true));
                foreach (var j in joints)
                {
                    var frame = passes ? keys[i].Frame : When(j, i);
                    if (there == null) { its.Add((j, frame, Asked(i, frame))); continue; }
                    // The same turn on the clip as at the moment.
                    var (rotation, way) = AnimSampler.OffsetFor(under[keys[i].Frame][j], there[j]);
                    var pose = (JointPose[])under[frame].Clone();
                    pose[j] = AnimSampler.Apply(pose[j], rotation, way);
                    its.Add((j, frame, pose));
                }
            }
            foreach (var (joint, frame, pose) in its) Lay(joint, AnimChannel.Rotation, frame, pose[joint]);
            Play(under, joints);
        }

        for (var i = 1; i < keys.Count; i++)
        {
            if (!keys[i].Hits) continue;
            Hit(i);
            _struck = true;
            if (!_markers.Exists(m => ClipFaults.IsHit(m.Name) && MathF.Abs(m.Frame - keys[i].Frame) < 1f)) Said.Add(FormattableString.Invariant($"`check` knows a blow by its marker: `marker hit={keys[i].Frame}`, or `hit = {keys[i].Moment}` in art.cfg [motion]"));
        }

        // A key where a way ends is one it slows down into. What hits goes faster all the way there, a key a frame, and so does
        // what carries it; when it springs off, he stays.
        void Hit(int i)
        {
            var (at, next) = (keys[i].Frame, i + 1 < keys.Count ? keys[i + 1].Frame : End);
            var its = strikes[i].Concat(carries[i]).Where(turned.Contains).ToArray();
            foreach (var joint in its)
            {
                var bone = _rig.BoneNames[joint];
                if (laid.Find(bone) is not { } had) continue;
                var ways = had.Rotation.Select(k => (int)k.Frame).ToArray();
                // Its key of this moment, also where the joints come one after the other.
                var here = ways.Where(f => f <= at).DefaultIfEmpty(-1).Max();
                var from = ways.Where(f => f < here).DefaultIfEmpty(-1).Max();
                if (from < 0) continue;
                Quaternion On(int frame) => RigImporter.EulerXyz(laid.Key(bone, AnimChannel.Rotation, frame)!.Value.Value);
                var (a, b) = (On(from), On(here));
                var way = Quaternion.Normalize(Quaternion.Conjugate(a) * b);
                if (way.W < 0f) way = -way;
                var (half, count) = (MathF.Acos(MathF.Min(way.W, 1f)), here - from);
                if (half < 1e-3f) continue;
                var axis = Vector3.Normalize(new Vector3(way.X, way.Y, way.Z));
                void Set(int frame, float much) => Lay(joint, AnimChannel.Rotation, frame, AnimSampler.Apply(under[frame][joint], Quaternion.Normalize(a * Quaternion.CreateFromAxisAngle(axis, 2f * half * much)), Vector3.Zero));
                for (var k = 1; k < count; k++) Set(from + k, k * k / (float)(count * count));
                // Then: there for a moment; on, slower and slower, and back; or off it again.
                var room = Math.Min(next, End) - at - 1;
                var stays = i + 1 >= keys.Count || Alike(i + 1);
                if (keys[i].Of!.Hit == "stop" || keys[i].Of!.Hit == "back" && carries[i].Contains(joint))
                {
                    for (var k = here + 1; k <= at + Math.Min((int)MathF.Round(0.05f * Fps), room); k++) Set(k, 1f);
                    continue;
                }
                var (through, far) = (keys[i].Of!.Hit == "through", Math.Clamp((int)MathF.Round(MathF.Min(0.12f * Fps, 0.35f * count)), 2, Math.Max(room, 2)));
                for (var k = 1; k <= Math.Min(far + at - here, room + at - here); k++)
                    if (Math.Min(k, far) is var s) Set(here + k, 1f + (through ? 1f : -0.5f) * 2f / count * (s - s * s / (2f * far)));
                if (through && stays && at + 4 * far < Math.Min(next, End)) Set(at + 4 * far, 1f);
            }
            Play(under, its);
        }

        var told = laid.KeyCount;
        var words = new List<string>();
        var held = Hold(body, keys, clip, always, (joint, frame, pose) => { Lay(joint, AnimChannel.Rotation, frame, pose[joint]); Play(under, [joint]); }, words);

        if (_loop == true) (_edits, laid, was) = (Round(_edits, End), Round(laid, End), Round(was, End));
        _laid[said.Name] = laid;
        _laid.Remove(said.Name + Was);
        if (!was.IsEmpty) _laid[said.Name + Was] = was;

        // ---- said ----

        var frames = laid.Frames();
        Said.Add($"pose{(said.Name == "pose" ? "" : " " + said.Name.Replace("pose/", "track ", StringComparison.Ordinal))}: {laid.KeyCount} keys on {Look.Few([.. laid.Bones.Select(b => b.Name[(b.Name.LastIndexOf(':') + 1)..])], 12)} at the frames {string.Join(", ", frames.Take(16))}{(frames.Length > 16 ? $" and {frames.Length - 16} more" : "")}"
            + (again ? "; what it laid before has given way (`pose second: at ..` keeps both)" : ""));
        if (laid.KeyCount > told) Said.Add($"{laid.KeyCount - told} more keys between the moments keep {string.Join(" and ", held)} at its place");
        // The sheet shows what was asked for.
        if (said.Moments.Count <= 8) foreach (var key in keys.Where(k => k.Moment.Length > 0)) Seams.Add((key.Frame / Fps, "pose"));
        if (kept.Count > 0) Said.Add($"changed by hand since, and left so: {Kept(kept)} (`anew` after the pose lays them again)");
        var strange = _edits.Bones.Where(b => laid.Find(b.Name) != null).SelectMany(b => Both.SelectMany(c => b.Keys(c).Where(k => k.Frame > frames[0] && k.Frame < frames[^1] && laid.Key(b.Name, c, (int)k.Frame) == null)
            .Select(k => $"{b.Name[(b.Name.LastIndexOf(':') + 1)..]} at {k.Frame:0}"))).Distinct().ToArray();
        if (strange.Length > 0) Said.Add($"keys that are not the pose's lie between its own and pull it their way: {Look.Few(strange, 8)}");
        for (var i = 0; i < keys.Count; i++)
        {
            if (keys[i].Moment.Length == 0) continue;
            var (played, models) = (Models(_played[keys[i].Frame]), Models(clip[keys[i].Frame]));
            foreach (var (limb, goal) in body.Placed(keys[i].Goals))
            {
                var off = Vector3.Distance(played[limb.End].Translation, body.Wanted(played, models, limb, goal.Place!));
                if (off > PoseLoose * _height) words.Add(FormattableString.Invariant($"{limb.Name} is {body.Metres(off) * 100f:0} cm short of its place at {keys[i].Moment}: {(kept.Count > 0 ? "a key changed by hand, or " : "")}out of its reach, the {(limb.Leg ? "leg" : "arm")} is {body.Metres(Leg(_played[keys[i].Frame], limb)) * 100f:0} cm long and the place {body.Metres(Vector3.Distance(played[limb.Root].Translation, body.Wanted(played, models, limb, goal.Place!))) * 100f:0} from its {(limb.Leg ? "hip" : "shoulder")}"));
            }
            foreach (var strain in body.Strained(poses[i]))
                if (keys[i].Goals.Keys.Any(k => strain.Contains(k, StringComparison.Ordinal))) words.Add($"at {keys[i].Moment} {strain}");
        }
        foreach (var line in words.Concat(body.Notes).Distinct().Take(8)) Said.Add(line);
    }

    // What holds on to a place from one key to the next is held to it between them, where the clip under it moves.
    private List<string> Hold(PoseBody body, List<Posed> keys, JointPose[][] clip, bool always, Action<int, int, JointPose[]> lay, List<string> words)
    {
        var held = new List<string>();
        var stretches = keys.Zip(keys.Skip(1), (a, b) => (From: a.Frame, To: b.Frame, a.Goals, Next: b.Goals, Key: a)).Append((From: keys[^1].Frame, To: End + 1, keys[^1].Goals, Next: keys[^1].Goals, Key: keys[^1])).ToList();
        if (always) stretches.Add((-1, keys[0].Frame, keys[^1].Goals, keys[^1].Goals, default));
        foreach (var limb in body.Limbs)
        {
            var (done, lost, most) = (new HashSet<int>(), new List<int>(), 0f);
            // What went through its place, or came off it, is not held to it; the other hand on the same thing is.
            var its = stretches.Select(s => (s.From, s.To, Leaves: s.Key.Leaves(body, limb), Goal: Both(On(s.Goals), On(s.Next), s.Goals, s.Next))).Where(s => s.Goal != null && (!s.Leaves || body.Carried(limb, s.Goal))).Select(s => (s.From, s.To, Goal: s.Goal!)).ToArray();
            PoseGoal? On(Dictionary<string, PoseGoal> goals) => body.Placed(goals).FirstOrDefault(p => p.Limb == limb).Goal;
            // The same place at both ends; or a foot that only stands while the hips come in or go out: it stands on the way as well.
            PoseGoal? Both(PoseGoal? a, PoseGoal? b, Dictionary<string, PoseGoal> from, Dictionary<string, PoseGoal> to) => a != null && b != null ? PoseBody.SamePlace(a.Place, b.Place) ? a : null
                : ReferenceEquals(a ?? b, PoseBody.Stands) && !(a == null ? from : to).ContainsKey(limb.Name) ? a ?? b : null;
            while (true)
            {
                var worst = (Frame: -1, Off: PoseLoose * _height, Goal: (PoseGoal?)null);
                foreach (var (from, to, goal) in its)
                    for (var f = Math.Max(from, 0); f < to; f++)
                    {
                        if (done.Contains(f)) continue;
                        var played = Models(_played[f]);
                        var off = Vector3.Distance(played[limb.End].Translation, body.Wanted(played, Models(clip[f]), limb, goal.Place!));
                        if (off > worst.Off) worst = (f, off, goal);
                    }
                if (worst.Goal == null) break;
                done.Add(worst.Frame);
                var pose = body.Held(_played[worst.Frame], clip[worst.Frame], limb, worst.Goal);
                var models = Models(pose);
                // Out of its reach a key is no help.
                if (Vector3.Distance(models[limb.End].Translation, body.Wanted(models, Models(clip[worst.Frame]), limb, worst.Goal.Place!)) > 0.7f * worst.Off)
                {
                    lost.Add(worst.Frame);
                    most = MathF.Max(most, worst.Off);
                    continue;
                }
                foreach (var joint in new[] { limb.Root, limb.Mid, limb.End }) lay(joint, worst.Frame, pose);
                if (!held.Contains(limb.Name)) held.Add(limb.Name);
            }
            if (lost.Count > 0) words.Add(FormattableString.Invariant($"{limb.Name} is off its place by up to {body.Metres(most) * 100f:0} cm between the frames {lost.Min()} and {lost.Max()}: out of its reach there ({(limb.Leg ? "the hips lower, or its place nearer" : "bring the chest, the shoulder or the place nearer")})"));
        }
        return held;
    }

    // A clip in which nothing moves.
    private bool Still => _played.All(p => p.Select((j, i) => Between(j.Rotation, _played[0][i].Rotation) < 0.05f && Vector3.Distance(j.Translation, _played[0][i].Translation) < 1e-4f * _height).All(s => s));

    // What is played at these joints: what is under the edits, with them.
    private void Play(JointPose[][] under, IEnumerable<int> joints)
    {
        var its = joints.Distinct().Select(j => (Joint: j, Bone: _edits.Find(_rig.BoneNames[j]))).ToArray();
        for (var f = 0; f <= End; f++)
        {
            var pose = _played[f] = (JointPose[])_played[f].Clone();
            foreach (var (joint, bone) in its)
            {
                pose[joint] = under[f][joint];
                if (bone == null) continue;
                var (rotation, translation) = bone.Offset(f, Period);
                pose[joint] = AnimSampler.Apply(under[f][joint], rotation, translation);
            }
        }
    }

    // The keys of a pose taken off, but for those that are no longer as it laid them: these are named.
    private HashSet<(string Bone, AnimChannel Channel, int Frame)> TakeBack(string name, bool anew)
    {
        var under = _played.Select((_, f) => Under(f)).ToArray();
        var kept = new HashSet<(string, AnimChannel, int)>();
        var joints = new List<int>();
        var was = _laid.GetValueOrDefault(name + Was);
        foreach (var bone in _laid[name].Bones)
        {
            foreach (var channel in Both)
                foreach (var key in bone.Keys(channel))
                {
                    var frame = (int)key.Frame;
                    if (!anew && !(_edits.Key(bone.Name, channel, frame) is { } now && Same(channel, now, key))) { kept.Add((bone.Name, channel, frame)); continue; }
                    _edits = _edits.WithoutKey(bone.Name, frame, channel);
                    if (was?.Key(bone.Name, channel, frame) is { } then) _edits = _edits.WithKey(bone.Name, channel, frame, then.Value);
                }
            if (_rig.FindJoint(bone.Name) is >= 0 and var joint) joints.Add(joint);
        }
        _laid.Remove(name + Was);
        Play(under, joints);
        return kept;
    }

    private string Kept(HashSet<(string Bone, AnimChannel Channel, int Frame)> keys) => Look.Few([.. keys.OrderBy(k => k.Frame).Select(k =>
        $"{k.Bone[(k.Bone.LastIndexOf(':') + 1)..]} at {k.Frame}{(_edits.HasKey(k.Bone, k.Channel, k.Frame) ? "" : " (gone)")}").Distinct()], 10);

    // ---- along with the edits ----

    private void Edited(Func<AnimEdits, AnimEdits> change)
    {
        _edits = change(_edits);
        foreach (var name in _laid.Keys.ToArray())
            if (change(_laid[name]) is { IsEmpty: false } its) _laid[name] = its;
            else _laid.Remove(name);
    }

    // The keys of the clip this one takes the place of that its poses did not lay, or that were changed since. Of a
    // joint a pose lies on they are what the user wants there, whatever the pose is now.
    private AnimEdits PutChanged(AnimFile old)
    {
        var free = old.Edits;
        var said = new List<string>();
        var under = _played.Select((_, f) => Under(f)).ToArray();
        foreach (var (name, laid) in old.Posed)
        {
            if (name.EndsWith(Was, StringComparison.Ordinal)) continue;
            foreach (var bone in laid.Bones)
            {
                if (old.Edits.Find(bone.Name) is not { } now) now = new AnimEditBone(bone.Name, [], []);
                foreach (var channel in Both)
                {
                    foreach (var key in now.Keys(channel))
                    {
                        free = free.WithoutKey(bone.Name, (int)key.Frame, channel);
                        if (laid.Key(bone.Name, channel, (int)key.Frame) is { } its && Same(channel, its, key) || key.Frame > End) continue;
                        _edits = _edits.WithKey(bone.Name, channel, (int)key.Frame, key.Value);
                        said.Add($"{bone.Name[(bone.Name.LastIndexOf(':') + 1)..]} at {key.Frame:0}");
                    }
                    foreach (var key in bone.Keys(channel))
                        if (!old.Edits.HasKey(bone.Name, channel, (int)key.Frame) && _edits.HasKey(bone.Name, channel, (int)key.Frame))
                        {
                            _edits = _edits.WithoutKey(bone.Name, (int)key.Frame, channel);
                            said.Add($"{bone.Name[(bone.Name.LastIndexOf(':') + 1)..]} at {key.Frame:0} (gone)");
                        }
                }
            }
        }
        if (said.Count == 0) return free;
        Play(under, _edits.Bones.Select(b => _rig.FindJoint(b.Name)).Where(j => j >= 0));
        Said.Add($"changed by hand since the pose was laid, and left so: {Look.Few([.. said.Distinct()], 10)}");
        return free;
    }
}
