//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Steps that mend a clip that is dull though nothing is broken in it: what was typed as a few poses with
//  one easing between them for every joint. Each has one number with a default to begin with.
//
//      follow      the joints of a chain arrive one after the other
//      windup      back against its way before it goes
//      settle      past its mark, and back to it
//      sharpen     quicker round a moment and slower beside it; soften the other way
//      push        its poses further out, or held back
//      uneven      one side a little after the other, and a little less
//      breathe     a breath where he stands still
//
//  A chain is hips, spine, neck, arm_l, arm_r, leg_l, leg_r; without one it is the whole body. Afterwards a
//  foot that stood stands where it did, and a hand that went along with the other still does (Keep).
//

using System.Numerics;
using MeshConvert.Body;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class ClipWork
{
    private static readonly string[] Parts = ["hips", "spine", "neck", "arm_l", "arm_r", "leg_l", "leg_r"];
    private const float Rad = MathF.PI / 180f;

    // chain, moment or stretch, by, length: what each of these steps takes.
    private void Liven(string step, string verb, List<string> plain, Func<string, string?> take)
    {
        if (End < 4) throw new ArtException($"{verb}: too short");
        // Hips and spine before the arms, which keep their time: only `follow` does that.
        var trunk = verb == "follow" && plain.Remove("trunk");
        var chain = plain.Find(Parts.Contains);
        var side = verb == "uneven" ? plain.Find(w => w is "left" or "right") : null;
        plain.Remove(chain!);
        plain.Remove(side!);
        var where = plain.FirstOrDefault();
        plain.Remove(where!);
        float? by = null;
        var said = take("by");
        // Frames for what is about time, else a share.
        if (said != null && verb is "follow" or "uneven") by = said == null ? null : Span(said);
        else if (said != null) by = Text.Number(said, out var number) ? number : throw new ArtException($"`{step}`: by={said} is no number");
        // A heavy body is later at the far end of a chain, goes back further and settles slower; a light one springs.
        var mass = verb is "follow" or "settle" or "windup" ? Mass(take("mass")) : 1f;
        var free = take("length") switch { null or "keep" => false, "free" => true, var other => throw new ArtException($"length={other}: keep or free") };
        if (free && verb is not ("sharpen" or "soften" or "windup")) throw new ArtException($"{verb} never changes the length");
        if (where != null && verb is "follow" or "push" or "uneven" && where != null) throw new ArtException($"`{step}`: {verb} is for the whole clip, `{where}` is no chain: {string.Join(", ", Parts)}");
        float Within(float value, float least, float most) => value >= least && value <= most ? value : throw new ArtException(FormattableString.Invariant($"`{step}`: by={least:0.##} to {most:0.##}"));

        var body = new PoseBody(_model, _mesh, _rig);
        var joints = body.Joints(chain);
        if (joints.Length == 0) throw new ArtException($"`{_model.Name}` has no {chain}");
        var before = _played.ToArray();
        var was = Made(verb);
        switch (verb)
        {
            case "follow" when trunk && chain == null: Sooner([.. body.Joints("hips"), .. body.Joints("spine")], Within(by ?? 2f * Fps / 30f, 0f, 0.35f * Fps)); break;
            case "follow": Follow(body, joints, chain, Within(by ?? (chain == null ? 1f : 2f) * MathF.Sqrt(mass) * Fps / 30f, 0f, 0.35f * Fps)); break;
            case "settle": Settle(body, joints, chain, where, Within(by ?? 0.15f / MathF.Max(MathF.Sqrt(mass), 0.7f), 0f, 1f), mass); break;
            case "windup":
                if (WindUp(body, joints, chain, where, Within(by ?? 0.15f * MathF.Pow(mass, 0.35f), 0f, 1f), free, mass)) return;
                break;
            case "sharpen" or "soften":
                Sharpen(verb == "sharpen" ? 1f : -1f, joints, chain, where ?? throw new ArtException($"{verb} which moment? {verb} contact, {verb} 12"), Within(by ?? 0.4f, 0f, 0.8f), free);
                if (chain == null) return;
                break;
            case "push": Push(body, joints, chain, Within(by ?? 1.2f, 0f, 2f)); break;
            case "uneven": Uneven(body, side ?? "left", Within(by ?? 2f * Fps / 30f, 0f, 0.35f * Fps)); break;
            case "breathe": Breathe(body, joints, where, Within(by ?? 1f, 0f, 4f)); break;
        }
        _keys = null;
        Keep(body, before, was, verb == "uneven" ? 0.2f * _height : float.MaxValue);
    }

    // ---- a joint's way through time ----

    private JointPose At(JointPose[][] frames, int joint, float frame)
    {
        if (_loop == true) frame = (frame % End + End) % End;
        frame = Math.Clamp(frame, 0f, End);
        var a = Math.Min((int)frame, End - 1);
        return JointPose.Lerp(frames[a][joint], frames[a + 1][joint], frame - a);
    }

    private bool Goes => Gone.Length() > 0.1f * _height;

    // Each of these joints as it is so many frames later. What plays once still begins and ends as it did.
    private void Lead(IEnumerable<(int Joint, float By)> joints)
    {
        var from = _played.ToArray();
        for (var f = 0; f <= End; f++)
        {
            var pose = _played[f] = (JointPose[])from[f].Clone();
            foreach (var (joint, by) in joints)
            {
                var room = MathF.Min(MathF.Max(4f * MathF.Abs(by), 1f), End * 0.5f);
                var weight = _loop == true ? 1f : Smooth(MathF.Min(f, End - f) / room);
                var there = At(from, joint, f + by * weight);
                pose[joint].Rotation = there.Rotation;
                if (joint != _hips || !Goes) pose[joint].Translation = there.Translation;
            }
        }
    }

    // How fast a chain is at each frame: its end against what it hangs on, metres a second of the file.
    private float[] Speeds(PoseBody body, string? chain)
    {
        var tips = body.Tips(chain);
        var places = _played.Select(p => { var at = Models(p); return tips.Select(t => at[t.Tip].Translation - (t.On >= 0 ? at[t.On].Translation : Vector3.Zero)).ToArray(); }).ToArray();
        // Of a joint that only turns, the way of a point half the body's height off.
        var turns = _played.Select(p => { var at = Models(p); return tips.Select(t => at[t.Tip].Rotation).ToArray(); }).ToArray();
        var speeds = new float[End + 1];
        for (var f = 0; f <= End; f++)
        {
            var (a, b) = (Math.Max(f - 1, 0), Math.Min(f + 1, End));
            for (var i = 0; i < tips.Length; i++)
                speeds[f] += (Vector3.Distance(places[a][i], places[b][i]) + (tips[i].On < 0 ? Between(turns[a][i], turns[b][i]) * Rad * 0.25f * _height : 0f)) * Fps / (b - a) / tips.Length;
        }
        return speeds;
    }

    // The stroke a moment is of: where it sets off, where it is fastest, where it comes to rest. No moment: the fastest there is.
    // `fits`: of those the fastest there is room for what the step does; none: the fastest, and the step says what it lacks.
    private (int Off, int Fast, int Still) Stroke(float[] speed, string? where, bool after, Func<(int Off, int Fast, int Still), bool> fits)
    {
        if (where == null)
        {
            var peaks = Enumerable.Range(0, End + 1).Where(f => speed[f] >= 0.35f * speed.Max() && (f == 0 || speed[f] >= speed[f - 1]) && (f == End || speed[f] > speed[f + 1])).OrderByDescending(f => speed[f]);
            foreach (var peak in peaks) if (Stroke(speed, $"{peak}", after, fits) is var stroke && fits(stroke)) return stroke;
        }
        var top = speed.Max();
        if (top < 0.05f * _height) throw new ArtException("nothing moves there enough to have a stroke");
        var fast = Array.IndexOf(speed, top);
        if (where != null)
        {
            fast = Math.Clamp((int)MathF.Round(At(where)), 0, End);
            // At rest: the stroke that ends there, or the one that begins there.
            if (speed[fast] < 0.15f * top) { var way = after ? -1 : 1; while (fast + way >= 0 && fast + way <= End && speed[fast] < 0.15f * top) fast += way; }
            while (true)
            {
                var next = fast < End && speed[fast + 1] > speed[fast] ? fast + 1 : fast > 0 && speed[fast - 1] > speed[fast] ? fast - 1 : fast;
                if (next == fast) break;
                fast = next;
            }
        }
        var least = 0.2f * speed[fast];
        var (off, rest) = (fast, fast);
        while (off > 0 && speed[off] > least && (speed[off - 1] < speed[off] || off > fast - 2)) off--;
        while (rest < End && speed[rest] > least && (speed[rest + 1] < speed[rest] || rest < fast + 2)) rest++;
        return (off, fast, rest);
    }

    // What a joint turns from one frame to another, as a way about an axis of its own.
    private Vector3 WayOf(int joint, int from, int to)
    {
        var turn = Quaternion.Normalize(Quaternion.Conjugate(_played[from][joint].Rotation) * _played[to][joint].Rotation);
        return BodyMath.Log(turn) * Rad;
    }

    private static Quaternion Exp(Vector3 way) => way.Length() is var angle && angle > 1e-6f ? Quaternion.CreateFromAxisAngle(way / angle, angle) : Quaternion.Identity;

    private void Add(int frame, int joint, Vector3 way) => (_played[frame] = (JointPose[])_played[frame].Clone())[joint].Rotation = Quaternion.Normalize(_played[frame][joint].Rotation * Exp(way));

    // ---- the steps ----

    private void Follow(PoseBody body, int[] joints, string? chain, float by)
    {
        // Fingers go with their hand. Of the whole body the legs go with the hips, so that a foot is where it was on him.
        var arms = body.Limbs.Where(l => !l.Leg).Max(l => (int?)body.Order(l.End)) ?? 4;
        int Late(int joint) => chain == null && body.Limbs.Any(l => l.Leg && (l.Root == joint || body.Carries(l.Root, joint))) ? 0 : Math.Min(body.Order(joint), arms);
        var order = joints.ToDictionary(j => j, Late);
        var last = order.Values.Max();
        // The outermost keeps its time, so what it does at a marker it does there still.
        Lead(joints.Select(j => (j, (last - order[j]) * by)).Where(x => x.Item2 > 0.01f));
        Said.Add(FormattableString.Invariant($"{chain ?? "the whole body"}: each joint {by / Fps:0.000} s ({by:0.#} frames) after the one before it; the outermost keeps its time, {Short(joints.MinBy(j => order[j]))} is {(last - order.Values.Min()) * by:0.#} frames sooner than it was"));
        if (_struck) Said.Add("follow after a `hit` takes the force out of it, he stops before it lands: leave it out, the pose has its joints come one after the other already, or `follow` before the pose");
    }

    private void Sooner(int[] trunk, float by)
    {
        Lead(trunk.Distinct().Select(j => (j, by)));
        Said.Add(FormattableString.Invariant($"hips and spine {by / Fps:0.000} s ({by:0.#} frames) sooner than they were, the arms at their time"));
    }

    private void Settle(PoseBody body, int[] joints, string? chain, string? where, float by, float mass)
    {
        var speed = Speeds(body, chain);
        var whole = 0.42f * MathF.Sqrt(mass) * Fps;
        float Room((int Off, int Fast, int Still) stroke)
        {
            var next = stroke.Still + 1;
            while (next <= End && speed[next] < 0.35f * speed[stroke.Fast]) next++;
            return (next > End && _loop == true ? next + 0.2f * Fps : next) - stroke.Still;
        }
        var least = MathF.Round(0.4f * whole);
        var (off, fast, rest) = Stroke(speed, where, after: true, s => Room(s) >= least);
        var room = Room((off, fast, rest));
        if (room < least) throw new ArtException(FormattableString.Invariant($"settle: {(where == null ? "it" : $"the move at {where}")} comes to rest at frame {rest} and goes on, or ends, {room:0} frames later: it needs {least:0} at least (cut less off its end, `length` with more after it, or another moment)"));
        var pace = MathF.Min(room / whole, 1f);
        var first = joints.Min(body.Order);
        var ways = joints.Select(j => (Joint: j, Way: WayOf(j, off, rest), Late: (body.Order(j) - first) * Fps / 30f * pace)).ToArray();
        // Past it, back over it by a quarter, and there.
        float Swing(float t) => t <= 0f ? 0f : t < 0.3f ? Smooth(t / 0.3f) : t < 0.65f ? 1f - 1.25f * Smooth((t - 0.3f) / 0.35f) : t < 1f ? -0.25f * (1f - Smooth((t - 0.65f) / 0.35f)) : 0f;
        var (most, at) = (0f, joints[0]);
        foreach (var (joint, way, late) in ways)
        {
            var past = way * (by * (0.7f + 0.15f * (body.Order(joint) - first)));
            if (past.Length() > 25f * Rad) past = Vector3.Normalize(past) * 25f * Rad;
            if (past.Length() > most) (most, at) = (past.Length(), joint);
            // It begins on the way in, where the motion slows down.
            var begin = rest - 0.4f * (rest - fast);
            for (var f = (int)begin; f <= End; f++) if (Swing((f - begin - late) / (whole * pace + rest - begin)) is var s && s != 0f) Add(f, joint, past * s);
        }
        Said.Add(FormattableString.Invariant($"{chain ?? "the whole body"} comes to rest at frame {rest} ({rest / Fps:0.00} s): goes past by {by * 100f:0} % of its way, {Short(at)} most, {most / Rad:0} degrees, and settles over {whole * pace / Fps:0.00} s"));
    }

    // True when it is longer now.
    private bool WindUp(PoseBody body, int[] joints, string? chain, string? where, float by, bool free, float mass)
    {
        var wanted = (int)MathF.Round(0.22f * MathF.Sqrt(mass) * Fps);
        var (off, fast, rest) = Stroke(Speeds(body, chain), where, after: false, s => free || s.Off >= 0.4f * wanted);
        var longer = false;
        if (off < wanted && free)
        {
            Wait(off, wanted - off);
            (off, fast, rest, longer) = (wanted, fast + wanted - off, rest + wanted - off, true);
        }
        if (off < 0.4f * wanted) throw new ArtException(FormattableString.Invariant($"windup: it sets off at frame {off}, and there is no room before it: it lacks {wanted - off} frames (length=free puts them in, and the whole gets {(wanted - off) / Fps:0.00} s longer)"));
        var begin = MathF.Max(off - 1.4f * wanted, 0f);
        var over = off + 0.4f * (fast - off);
        var first = joints.Min(body.Order);
        float Back(float f)
        {
            var peak = off - 0.25f * (off - begin);
            return f <= begin || f >= over ? 0f : f < peak ? Smooth((f - begin) / (peak - begin)) : 1f - Smooth((f - peak) / (over - peak));
        }
        var (most, at) = (0f, joints[0]);
        foreach (var joint in joints)
        {
            var back = WayOf(joint, off, rest) * -by;
            if (back.Length() > 25f * Rad) back = Vector3.Normalize(back) * 25f * Rad;
            if (back.Length() > most) (most, at) = (back.Length(), joint);
            for (var f = 0; f <= End; f++) if (Back(f) is var s && s != 0f) Add(f, joint, back * s);
        }
        // The whole body goes down for it.
        if (chain == null)
            for (var f = 0; f <= End; f++) if (Back(f) is var s && s != 0f) Shift(_played[f], new Vector3(0f, -0.12f * by * _height * s, 0f));
        Said.Add(FormattableString.Invariant($"{chain ?? "the whole body"} sets off at frame {off}: back against its way from frame {begin:0} on, {Short(at)} most, {most / Rad:0} degrees") + (longer ? FormattableString.Invariant($"; {Length:0.00} s long now, what comes after begins later, its markers with it") : ""));
        _keys = null;
        return longer;
    }

    // So many frames more in which he stands as at this one.
    private void Wait(int frame, int count)
    {
        var length = frame / Fps;
        var more = count / Fps;
        _played = [.. _played[..(frame + 1)], .. Enumerable.Range(0, count).Select(_ => (JointPose[])_played[frame].Clone()), .. _played[(frame + 1)..]];
        _keys = null;
        Move(f => f > frame ? f + count : f);
        _markers = [.. _markers.Select(m => m.Frame > frame ? m with { Frame = m.Frame + count } : m)];
        var back = _back;
        _back = time => back(time <= length ? time : MathF.Max(time - more, length));
    }

    private void Sharpen(float sign, int[] joints, string? chain, string where, float by, bool free)
    {
        var at = Math.Clamp(At(where), 0f, End);
        var wide = MathF.Min(0.4f * Fps, MathF.Min(at, End - at));
        if (wide < 3f) throw new ArtException(FormattableString.Invariant($"`{where}` is {MathF.Min(at, End - at):0} frames from the clip's end or start: there is nothing beside it to take the time from"));
        by *= sign;
        // How far from the moment in the clip as it was, for one now; both in shares of the stretch.
        float Then(float u) => u + by * MathF.Sin(MathF.PI * u) / MathF.PI;
        if (free && chain == null)
        {
            // Quicker there and as before beside it: the stretch gets shorter.
            var share = 1f / (1f + by * 0.5f);
            var half = wide * share;
            float Now(float u) => u * (1f + by * 0.5f) + by * 0.5f * MathF.Sin(MathF.PI * u) / MathF.PI;
            Timed(End - 2f * (wide - half), f => f <= at - wide ? f : f < at - wide + 2f * half ? at + wide * Math.Clamp(Now((f - (at - wide + half)) / half) / Now(1f), -1f, 1f) : f + 2f * (wide - half));
            Said.Add(FormattableString.Invariant($"{(by > 0f ? "quicker" : "slower")} round frame {at:0.#}, by {MathF.Abs(by) * 100f:0} % at it; {Length:0.00} s long now"));
            return;
        }
        float Source(float f) => MathF.Abs(f - at) < wide ? at + wide * Then((f - at) / wide) : f;
        if (chain == null) Timed(End, Source);
        else
        {
            var from = _played.ToArray();
            for (var f = 0; f <= End; f++)
            {
                _played[f] = (JointPose[])from[f].Clone();
                foreach (var joint in joints) _played[f][joint].Rotation = At(from, joint, Source(f)).Rotation;
                if (joints.Contains(_hips) && !Goes) _played[f][_hips].Translation = At(from, _hips, Source(f)).Translation;
            }
        }
        Said.Add(FormattableString.Invariant($"{chain ?? "all of it"} {(by > 0f ? "quicker" : "slower")} by {MathF.Abs(by) * 100f:0} % at frame {at:0.#}, and {(by > 0f ? "slower" : "quicker")} {wide / Fps:0.00} s before and after it; as long as before"));
    }

    // Other times for everything: a frame now, the one it was.
    private void Timed(float end, Func<float, float> then)
    {
        var count = Math.Max((int)MathF.Round(end), 3);
        var scale = end / count;
        float Was(float f) => Math.Clamp(then(f * scale), 0f, End);
        var (old, marks) = (Fps, _markers.ToArray());
        var frames = Enumerable.Range(0, count + 1).Select(f => f == count ? _played[^1] : Sample(Was(f))).ToArray();
        float Now(float frame)
        {
            var (low, high) = (0f, (float)count);
            for (var i = 0; i < 30; i++) { var mid = (low + high) * 0.5f; if (Was(mid) < frame) low = mid; else high = mid; }
            return (low + high) * 0.5f;
        }
        _markers = [.. marks.Select(m => m with { Frame = MathF.Round(Now(m.Frame), 3) })];
        foreach (var (mark, now) in marks.Zip(_markers)) if (MathF.Abs(mark.Frame - now.Frame) >= 0.5f) Said.Add(FormattableString.Invariant($"marker {mark.Name} goes from frame {mark.Frame:0.#} to {now.Frame:0.#}"));
        var back = _back;
        _back = time => back(Was(time * old) / old);
        Move(frame => (int)MathF.Round(Math.Clamp(Now(frame), 0f, count)));
        (_played, _keys) = (frames, null);
        for (var i = 0; i < Seams.Count; i++) Seams[i] = Seams[i] with { Time = Now(Seams[i].Time * old) / old };
    }

    private void Push(PoseBody body, int[] joints, string? chain, float by)
    {
        // Out from the middle of all it does; an elbow or a knee never past straight.
        var middle = joints.ToDictionary(j => j, j =>
        {
            var sum = Vector4.Zero;
            foreach (var pose in _played)
            {
                var q = pose[j].Rotation;
                if (Quaternion.Dot(q, _played[0][j].Rotation) < 0f) q = -q;
                sum += new Vector4(q.X, q.Y, q.Z, q.W);
            }
            sum = Vector4.Normalize(sum);
            return new Quaternion(sum.X, sum.Y, sum.Z, sum.W);
        });
        var center = _played.Aggregate(Vector3.Zero, (sum, p) => sum + p[_hips].Translation) / (End + 1);
        var (most, at, when) = (0f, joints[0], 0);
        var held = 0;
        for (var f = 0; f <= End; f++)
        {
            var weight = _loop == true ? 1f : Smooth(MathF.Min(f, End - f) / (0.15f * Fps));
            var pose = _played[f] = (JointPose[])_played[f].Clone();
            foreach (var joint in joints)
            {
                var out_ = Quaternion.Normalize(Quaternion.Conjugate(middle[joint]) * pose[joint].Rotation);
                var log = BodyMath.Log(out_);
                // Half round from the middle either way is out: there it stays as it is.
                var way = log * (Rad * (by - 1f) * weight * Smooth((170f - log.Length()) / 60f));
                if (way.Length() > 30f * Rad) way = Vector3.Normalize(way) * 30f * Rad;
                var then = pose[joint].Rotation;
                pose[joint].Rotation = Quaternion.Normalize(then * Exp(way));
                if (by > 1f && Array.Find(body.Limbs, l => l.Mid == joint) is { } limb && !body.Folds(pose, limb)) { pose[joint].Rotation = then; held++; continue; }
                if (way.Length() > most) (most, at, when) = (way.Length(), joint, f);
            }
            if (joints.Contains(_hips) && !Goes) pose[_hips].Translation += (pose[_hips].Translation - center) * ((by - 1f) * weight);
        }
        Said.Add(FormattableString.Invariant($"{chain ?? "the whole body"} {(by >= 1f ? "further out" : "held back")}, {by:0.##} times as far from the middle of what it does: {Short(at)} most, {most / Rad:0} degrees at frame {when}") + (_loop == true ? "" : "; its first and its last pose stay") + (held > 0 ? "; elbows and knees stop where they are straight" : ""));
    }

    private void Uneven(PoseBody body, string side, float by)
    {
        var partners = ClipMirror3D.Partners(_mesh);
        var other = Mirrored(_played);
        int[] left = [.. body.Joints("arm_l")], right = [.. body.Joints("arm_r")];
        if (left.Length == 0 || right.Length == 0) throw new ArtException($"`{_model.Name}` has no two arms");
        bool Busy(int[] arm, int f) => arm.Any(j => Between(_played[f - 1][j].Rotation, _played[f][j].Rotation) * Fps > 15f);
        var moves = Enumerable.Range(1, End).Where(f => Busy(left, f) || Busy(right, f)).ToArray();
        var alike = moves.Count(f => Busy(left, f) && Busy(right, f) && left.Concat(right).Average(j => Between(_played[f][j].Rotation, other[f][j].Rotation)) < 8f);
        if (moves.Length == 0 || alike < 0.15f * moves.Length) { Said.Add("the arms do not do the same: nothing to break up"); return; }
        var its = side == "left" ? left : right;
        Lead(its.Select(j => (j, -by)));
        Push(body, its, side == "left" ? "arm_l" : "arm_r", 0.88f);
        Said.RemoveAt(Said.Count - 1);
        Said.Add(FormattableString.Invariant($"the arms did the same in {alike * 100f / moves.Length:0} % of what they do: the {side} one comes {by:0.#} frames after the other now, and goes a tenth less far (uneven {(side == "left" ? "right" : "left")}: the other way round)"));
    }

    private void Breathe(PoseBody body, int[] joints, string? where, float by)
    {
        var stretches = new List<(int From, int To)>();
        if (where != null) stretches.Add(Range(where));
        else
        {
            var speed = Speeds(body, null);
            for (var f = 0; f <= End; f++)
            {
                var from = f;
                while (f <= End && speed[f] < 0.035f * _height) f++;
                if (f - 1 - from >= 0.3f * Fps) stretches.Add((from, f - 1));
            }
            if (stretches.Count == 0) { Said.Add("he stands still nowhere for 0.3 s: no room for a breath (breathe 12..30 says where all the same)"); return; }
        }
        var (back, neck, collars) = (body.Joints("spine"), body.Joints("neck"), body.Limbs.Where(l => l.Collar >= 0).ToArray());
        foreach (var (from, to) in stretches)
        {
            // About 3 s a breath, a whole number of them; a short stretch has a part of one, in and out.
            var length = (to - from) / Fps;
            var round = _loop == true && from == 0 && to == End;
            var count = Math.Max(MathF.Round(length / 3f), 1f);
            for (var f = from; f <= to; f++)
            {
                var t = (f - from) / (float)(to - from);
                var air = 0.5f - 0.5f * MathF.Cos(MathF.Tau * count * t);
                // A short one is a small one.
                var much = by * air * Math.Clamp(length / 1.2f, 0.35f, 1f);
                var pose = _played[f] = (JointPose[])_played[f].Clone();
                foreach (var joint in back) body.Lean(pose, joint, new Vector3(-1.6f * much / back.Length, 0f, 0f));
                foreach (var joint in neck) body.Lean(pose, joint, new Vector3(1.1f * much / neck.Length, 0f, 0f));
                foreach (var limb in collars) body.Lean(pose, limb.Collar, new Vector3(0f, 0f, 2.2f * much * limb.Side));
                foreach (var limb in body.Limbs.Where(l => !l.Leg)) body.Lean(pose, limb.Root, new Vector3(0f, 0f, 1.2f * much * limb.Side));
            }
        }
        Said.Add($"a breath {(stretches.Count == 1 ? "in the frames" : "each in")} {string.Join(", ", stretches.Select(s => $"{s.From} to {s.To}"))}, where he stands still");
    }

    // ---- what has to stay ----

    // Feet that stood stand where they did, and a hand that went along with the other one, both on one thing, still does;
    // no farther `apart` than that: arms that do the same look like it too. A foot that only touches the ground does there what it did, too.
    private void Keep(PoseBody body, JointPose[][] before, Motion was, float apart)
    {
        if (before.Length != _played.Length) return;
        var ease = MathF.Max(Ease * Fps, 1f);
        var down = Contacts(body, before, [.. body.Limbs.Where(l => l.Leg)]).Down;
        // No foot goes lower than one did before.
        float Low(JointPose[] pose, PoseBody.Limb leg) { var at = Models(pose); return Enumerable.Range(0, at.Length).Where(j => j == leg.End || body.Carries(leg.End, j)).Min(j => at[j].Translation.Y); }
        var ground = body.Limbs.Where(l => l.Leg).SelectMany(l => before.Select(p => Low(p, l))).DefaultIfEmpty(0f).Min();
        Reach(body, before, was, ease, down);
        foreach (var limb in body.Limbs)
        {
            var weights = new float[End + 1];
            Func<JointPose[], int, JointPose[]> hold;
            if (limb.Leg)
            {
                weights = Stood(body, was, limb, ease, down);
                hold = (pose, f) => body.Held(pose, before[f], limb, PoseBody.Stands);
            }
            else
            {
                // Which of the two is on it nobody says: the left one follows the right.
                if (limb.Side < 0 || Array.Find(body.Limbs, l => !l.Leg && l.Side < 0) is not { } other) continue;
                var there = before.Select(p => { var at = Models(p); return Vector3.Transform(at[limb.End].Translation - at[other.End].Translation, Quaternion.Conjugate(at[other.End].Rotation)); }).ToArray();
                var ways = before.Select(p => { var at = Models(p); return at[other.End].Translation - at[other.Root].Translation; }).ToArray();
                for (var f = 0; f <= End; f++)
                {
                    var from = f;
                    while (f < End && Vector3.Distance(there[f + 1], there[from]) < 0.012f * _height) f++;
                    // Together and moving: two hands that only rest hold nothing.
                    if (f - from < 5 || there[from].Length() > apart || Enumerable.Range(from, f - from + 1).Max(k => Vector3.Distance(ways[k], ways[from])) < 0.04f * _height) continue;
                    for (var k = 0; k <= End; k++) weights[k] = MathF.Max(weights[k], Smooth(1f - MathF.Max(from - k, k - f) / ease));
                }
                // One that is still where it was on the other is left alone: solved again, an arm that is straight may turn round.
                for (var f = 0; f <= End; f++)
                    if (weights[f] > 0f && Models(_played[f]) is var at)
                        weights[f] *= Smooth((Vector3.Distance(Vector3.Transform(at[limb.End].Translation - at[other.End].Translation, Quaternion.Conjugate(at[other.End].Rotation)), there[f]) / _height - 0.001f) / 0.002f);
                hold = (pose, f) => body.Along(pose, before[f], limb, other);
            }
            for (var f = 0; f <= End; f++)
            {
                if (weights[f] <= 0f) continue;
                var held = hold(_played[f], f);
                var pose = _played[f] = (JointPose[])_played[f].Clone();
                foreach (var joint in new[] { limb.Root, limb.Mid, limb.End }) pose[joint].Rotation = Quaternion.Normalize(Quaternion.Slerp(pose[joint].Rotation, held[joint].Rotation, weights[f]));
            }
            if (limb.Leg)
                for (var f = 0; f <= End; f++)
                    if (ground - Low(_played[f], limb) is var under && under > 1e-4f * _height) _played[f] = body.Raised(_played[f], limb, under);
        }
    }

    // 1 where this foot stood, going over to 0 beside it.
    private float[] Stood(PoseBody body, Motion was, PoseBody.Limb leg, float ease, float[][]? down = null)
    {
        var weights = new float[End + 1];
        if (down?[Array.IndexOf([.. body.Limbs.Where(l => l.Leg)], leg)] is { } on)
            for (var f = 0; f <= End; f++)
                if (on[f] > 0f)
                    for (var k = Math.Max(f - (int)ease, 0); k <= Math.Min(f + (int)ease, End); k++) weights[k] = MathF.Max(weights[k], Smooth(1f - Math.Abs(k - f) / ease));
        if (Array.Find(was.Feet, f => _rig.FindJoint(_mesh.JointNames[f.Joint]) is var j && (j == leg.End || j >= 0 && body.Carries(leg.End, j))) is not { } foot) return weights;
        foreach (var stand in foot.Stands)
            for (var f = 0; f <= End; f++) weights[f] = MathF.Max(weights[f], Smooth(1f - MathF.Max(stand.From * Fps - f, f - stand.To * Fps) / ease));
        return weights;
    }

    // The hips rise no sooner than a leg that stands lets them: pulled straight by hips that go ahead a knee snaps.
    private void Reach(PoseBody body, JointPose[][] before, Motion was, float ease, float[][]? on)
    {
        const float Bent = 0.965f;      // of the leg's length: a knee bent by 30 degrees
        var down = new float[End + 1];
        foreach (var leg in body.Limbs.Where(l => l.Leg))
        {
            var stood = Stood(body, was, leg, ease, on);
            for (var f = 0; f <= End; f++)
            {
                if (stood[f] <= 0f) continue;
                var (then, now) = (Models(before[f]), Models(_played[f]));
                var foot = then[leg.End].Translation;
                var length = Vector3.Distance(then[leg.Root].Translation, then[leg.Mid].Translation) + Vector3.Distance(then[leg.Mid].Translation, foot);
                var far = MathF.Max(Vector3.Distance(then[leg.Root].Translation, foot), Bent * length);
                var way = now[leg.Root].Translation - foot;
                var aside = way.X * way.X + way.Z * way.Z;
                if (way.Length() > far && aside < far * far) down[f] = MathF.Max(down[f], (way.Y - MathF.Sqrt(far * far - aside)) * stood[f]);
            }
        }
        if (down.Max() < 1e-4f * _height) return;
        // Eased into and out of: never less than it has to be.
        var over = (int)MathF.Ceiling(ease);
        var most = down.Select((_, f) => Enumerable.Range(Math.Max(f - over, 0), Math.Min(f + over, End) - Math.Max(f - over, 0) + 1).Max(k => down[k])).ToArray();
        for (var f = 0; f <= End; f++)
        {
            var (from, to) = (Math.Max(f - over, 0), Math.Min(f + over, End));
            var by = Enumerable.Range(from, to - from + 1).Average(k => most[k]);
            if (by > 1e-5f * _height) Shift(_played[f] = (JointPose[])_played[f].Clone(), new Vector3(0f, -by, 0f));
        }
    }
}
