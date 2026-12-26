//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A clip being worked on: every joint's pose at every frame as it is played, the base and the user's
//  edits together, and what the steps of `clip` do to that (Do). The edits stay keys of their own: a step
//  moves them along to the frame they belong to, and what is written under them (Write) is whatever base
//  gives, with them on top, the pose wanted at every frame. So no step changes how the clip is played
//  but where it says so, and none takes the user's keys away without a word.
//
//  Mirror, layers and blends are the engine's own (ClipMirror3D, PoseLayers3D, PoseBlend3D), and the keys
//  are taken out of the frames as MeshConvert does it (RigMath.WriteClip, within half a millimetre).
//

using System.Globalization;
using System.Numerics;
using MeshConvert.AutoRig;
using MeshConvert.Rig;
using NoZ.Editor.Graphics3D;
using AnimFile = NoZ.Editor.Graphics3D.AnimFile;
using AnimRig = NoZ.Editor.Graphics3D.Rig;

namespace NoZ.Art;

public sealed partial class ClipWork
{
    public const string About =
        "cut 12..40 (frames, seconds as 0.4s, or markers: cut contact..end); loop [over=0.2s] [end=keep] (finds the best end, spreads what is left over the last part), loop on or off (the flag alone); "
        + "length 0.6s, speed 1.5, or marker by marker: length contact=0.2s end=0.7s; marker release=1.6s (off: away); mirror; plant (feet that stand stay where they are, none in the ground); smooth [LeftArm,LeftForeArm] [12..30] [passes=4] (keys that tremble; without a bone where it is worst); untwist arm_l [12..30] (a limb's roll shared by its joints); natural [arm_r] [12..30] [gait] (an arm no person has, back to where recorded ones are; the hand stays); regrip arm_r turn=x,y,z at=x,y,z (the thing was turned in the fist: the hand goes round it, so that it points where it did); hinge [arm_l] [12..30] (thigh and upper arm rolled so that knee and elbow bend the way they are made to; no joint moves); fps 30; in_place (what it goes becomes its root_speed, and the body stands over its spot), travel [1.4] (m/s); "
        + "layer <clip> from=Spine1 (that joint and all it carries from the other clip; graded: from=Spine:0.3,Spine1:0.6,Spine2); join <clip> [over=0.15s]; "
        + "pose at 0.3s | hand_r to Head 0.25 0.1 0.1, palm ahead | at 0.9s hold | at 1.2s off, or pose wave.pose (the same in a file): keys on top of the clip where he is to do something else (`guide poses`); pose off takes them away; "
        + "against dull motion, by= is how much: follow [arm_r] by=2 (joints arrive one after the other), follow trunk by=2 (hips and chest before the arms), windup [arm_r] [contact] by=0.15 (back before it goes), settle [arm_r] [contact] by=0.15 (past its mark and back), sharpen contact by=0.4 or soften, [length=free] (quicker round a moment), push [arm_r] by=1.2 (poses further out; 0.8 held back), uneven [left] by=2 (arms no longer alike), breathe [20..60] by=1; weight mass=1.5 (sinks before a jump, takes the landing up, one arc and a flip about his middle in the air, over the foot that stands; off= and land= name the moments it does not find); chains are hips, spine, neck, arm_l, arm_r, leg_l, leg_r; "
        + "split plant=0..14 push=14..30 (last: each a clip of its own)";

    public float Fps { get; private set; }
    public int End => _played.Length - 1;
    public float Length => End / Fps;
    public readonly List<string> Said = [];
    public readonly List<(float Time, string Name)> Seams = [];      // where a step put something together: worth a picture

    private readonly Studio _studio;
    private readonly Model _model;
    private readonly SkinnedMesh _mesh;
    private readonly AnimRig _rig;
    private readonly string _from;
    private readonly int _hips;
    public bool Turned { get; private set; }          // left was right in the clip it was made from
    private readonly float _height;                     // of the skeleton, in the file's own metres
    private JointPose[][] _played;                      // [frame][joint], relative to the parent
    private AnimEdits _edits;
    private List<AnimBone>? _keys;                      // the base's as they were, as long as no frame has changed
    private List<AnimMarker> _markers;
    private bool? _loop;
    private float _speed;                               // root_speed
    private AnimDirection? _direction;
    private Func<float, float> _back = time => time;    // seconds of the clip it was made from

    // bake: another clip is made of it, and its edits are no longer keys of their own.
    public ClipWork(Studio studio, Model model, Take take, string from, bool bake = false)
    {
        var anim = take.File;
        _laid = anim.Posed.GroupBy(p => p.Name).ToDictionary(g => g.Key, g => g.First().Keys);
        if (anim.Additive != null) throw new ArtException("an additive clip has offsets and no poses: it is changed in the editor");
        (_studio, _model, _mesh, _from) = (studio, model, take.Mesh, from);
        _rig = RigImporter.BuildRig(model.Source, []);
        _hips = Math.Max(Array.FindIndex(_rig.BoneNames, n => ClipNames.Canonical(n) == "hips"), 0);
        _height = MathF.Max(_rig.RestModel.Max(m => m.Translation.Y) - _rig.RestModel.Min(m => m.Translation.Y), 1e-3f);
        (_edits, _markers, _loop, _speed, _direction, _keys) = (anim.Edits, [.. anim.Markers], anim.Loop, anim.RootSpeed, anim.Direction, anim.Bones);
        // A layer's base has another clip's edits in it.
        if (!anim.BaseEdits.IsEmpty) _keys = null;
        var end = anim.EndFrame > 0f ? Math.Max((int)MathF.Round(anim.EndFrame), 1) : 0;
        Fps = anim.EndFrame > 0f ? anim.Fps * end / anim.EndFrame : anim.Fps;
        if (end != anim.EndFrame) _keys = null;
        _played = Frames(anim, end, frame => end == 0 ? 0f : frame * anim.EndFrame / end);
        if (!bake || _edits.IsEmpty) return;
        (_edits, _keys) = (AnimEdits.Empty, null);
        _laid.Clear();
    }

    // The edits of the clip this one takes the place of, laid over it at their frames; what a pose laid there gives
    // way to the poses of this one.
    public void Put(AnimFile old)
    {
        var edits = old.Posed.Count > 0 ? PutChanged(old) : old.Edits;
        if (edits.IsEmpty) return;
        _keys = null;
        var count = 0;
        var under = _played.Select((_, f) => Under(f)).ToArray();
        foreach (var bone in edits.Bones)
        {
            if (_rig.FindJoint(bone.Name) is not (>= 0 and var joint)) continue;
            var put = Kept(bone, frame => frame <= End ? frame : null);
            if (put.IsEmpty) continue;
            if (_edits.Find(bone.Name) != null)
            {
                // A pose lies on it already: they go between its keys.
                foreach (var channel in Both)
                    foreach (var key in put.Keys(channel).Where(k => !_edits.HasKey(bone.Name, channel, (int)k.Frame))) { _edits = _edits.WithKey(bone.Name, channel, (int)key.Frame, key.Value); count++; }
                Play(under, [joint]);
                continue;
            }
            _edits = _edits.WithBone(put);
            count += put.Rotation.Length + put.Translation.Length;
            for (var f = 0; f <= End; f++)
            {
                var (rotation, translation) = put.Offset(f, Period);
                (_played[f] = (JointPose[])_played[f].Clone())[joint] = AnimSampler.Apply(_played[f][joint], rotation, translation);
            }
        }
        Said.Add($"{count} of {edits.KeyCount} keys edited by hand on the clip it takes the place of stay on top, at their frames: look whether they still fit");
    }

    private ClipWork(ClipWork of)
    {
        (_studio, _model, _mesh, _rig, _from, _hips, _height, Fps) = (of._studio, of._model, of._mesh, of._rig, of._from, of._hips, of._height, of.Fps);
        (_played, _edits, _keys, _markers, _loop, _speed, _direction, _back) = (of._played, of._edits, of._keys, [.. of._markers], of._loop, of._speed, of._direction, of._back);
        (Turned, _laid) = (of.Turned, new Dictionary<string, AnimEdits>(of._laid));
    }

    // The time of the clip it was made from that a time of it was.
    public float Back(float time) => _back(time);

    // Its frames as these are, joint by joint as that mesh calls them.
    public void Lay(SkinnedMesh mesh, JointPose[][] frames)
    {
        var at = mesh.JointNames.Select(_rig.FindJoint).ToArray();
        for (var f = 0; f <= End && f < frames.Length; f++)
        {
            var pose = _played[f] = (JointPose[])_played[f].Clone();
            for (var j = 0; j < at.Length; j++) if (at[j] >= 0) pose[at[j]].Rotation = frames[f][j].Rotation;
        }
        _keys = null;
    }

    private float Period => _loop == true ? End : 0f;

    private JointPose[][] Frames(AnimFile anim, int end, Func<int, float> at)
    {
        var sampler = new AnimSampler(_rig, anim) { BaseEdits = anim.BaseEdits };
        var frames = new JointPose[end + 1][];
        for (var f = 0; f <= end; f++) sampler.Evaluate(at(f), anim.Edits, frames[f] = new JointPose[_rig.JointCount]);
        return frames;
    }

    // ---- the steps ----

    // Does one, answers with the clips it makes when it is a split.
    public List<(string Name, ClipWork Work)>? Do(string step)
    {
        var words = step.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var named = words.Skip(1).Where(w => w.IndexOf('=') > 0).Select(w => (Name: w[..w.IndexOf('=')], Value: w[(w.IndexOf('=') + 1)..])).ToList();
        var plain = words.Skip(1).Where(w => w.IndexOf('=') <= 0).ToList();
        string? Take(string name)
        {
            var at = named.FindIndex(n => n.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (at < 0) return null;
            var value = named[at].Value;
            named.RemoveAt(at);
            return value;
        }
        string One(string what) => plain.Count == 1 ? plain[0] : throw new ArtException($"`{step}`: {what}");
        List<(string, ClipWork)>? parts = null;
        if (words[0].Equals("pose", StringComparison.OrdinalIgnoreCase)) { Pose(step); return null; }
        switch (words[0].ToLowerInvariant())
        {
            case "cut":
            {
                var (a, b) = Range(string.Concat(plain));
                plain.Clear();
                Cut(a, b);
                break;
            }
            case "split":
                parts = [.. named.Select(n => { var part = new ClipWork(this); var (a, b) = Range(n.Value); part.Cut(a, b); return (n.Name, part); })];
                named.Clear();
                if (parts.Count == 0) throw new ArtException("split names its parts: split plant=0..14 push=14..30");
                break;
            case "loop" when plain is ["off"]:
                plain.Clear();
                _loop = false;
                Said.Add("plays once");
                break;
            case "loop" when plain is ["on"]:
                plain.Clear();
                _loop = true;
                Edited(e => Round(e, End));
                Said.Add("goes round, as it is");
                break;
            case "loop":
                Loop(Take("over") is { } over ? Span(over) : null, Take("end") switch { null => false, "keep" => true, var other => throw new ArtException($"`end={other}`: only `keep`; `cut` before it chooses another end") });
                break;
            case "speed":
                if (!Text.Number(One("speed 1.5 is half as fast again"), out var times) || times is < 0.05f or > 20f) throw new ArtException($"`{step}`: how many times as fast, 0.05 to 20");
                plain.Clear();
                Faster(times);
                break;
            case "length" when named.Count > 0:
                Retime(named, plain.Count > 0 ? One("one length") : null);
                named.Clear();
                plain.Clear();
                break;
            case "length":
            {
                var length = Span(One("length 0.6s")) / Fps;
                plain.Clear();
                if (length < 0.02f || End == 0) throw new ArtException($"`{step}`: too short");
                Faster(Length / length);
                break;
            }
            case "marker":
                if (named.Count == 0) throw new ArtException("marker names a moment: marker release=1.6s contact=40, or takes one away: marker contact=off");
                foreach (var (name, value) in named)
                {
                    if (value == "off" ? _markers.RemoveAll(m => m.Name == name) == 0 : name.Any(c => char.IsWhiteSpace(c) || c is '"' or '=')) throw new ArtException($"no marker `{name}`{Marked}");
                    if (value == "off") continue;
                    var at = MathF.Round(At(value), 3);
                    if (at < 0f || at > End) throw new ArtException($"marker {name}={value}: the clip has the frames 0 to {End}");
                    _markers = [.. _markers.Where(m => m.Name != name).Append(new AnimMarker(name, at)).OrderBy(m => m.Frame)];
                }
                named.Clear();
                Said.Add($"markers{(_markers.Count > 0 ? ": " + string.Join(", ", _markers.Select(m => FormattableString.Invariant($"{m.Name} at frame {m.Frame:0.#}"))) : ": none left")}");
                break;
            case "mirror": Mirror(); break;
            case "plant": Plant(); break;
            case "smooth":
            {
                var range = plain.Find(w => w.Contains("..", StringComparison.Ordinal));
                var bones = plain.Find(w => w != range);
                var passes = 4;
                if (Take("passes") is { } asked && (!int.TryParse(asked, out passes) || passes is < 1 or > 50)) throw new ArtException($"passes={asked}: 1 to 50");
                plain.Remove(range!);
                plain.Remove(bones!);
                Smooth(bones, range, passes);
                break;
            }
            case "untwist":
            {
                var range = plain.Find(w => w.Contains("..", StringComparison.Ordinal));
                plain.Remove(range!);
                Untwist(One($"which limb: {string.Join(", ", Chains.Keys)}, or its joints"), range);
                plain.Clear();
                break;
            }
            case "hinge":
            {
                var range = plain.Find(w => w.Contains("..", StringComparison.Ordinal));
                plain.Remove(range!);
                Hinge(plain, range);
                plain.Clear();
                break;
            }
            case "regrip":
            {
                Vector3 Three(string name) => Take(name)?.Split(',') is [var x, var y, var z] && Text.Number(x, out var a) && Text.Number(y, out var b) && Text.Number(z, out var c) ? new(a, b, c) : throw new ArtException($"`{step}`: {name}=x,y,z, as `check` names them");
                Regrip(One("which hand: arm_l or arm_r"), Three("turn"), Three("at"));
                plain.Clear();
                break;
            }
            case "natural":
            {
                var range = plain.Find(w => w.Contains("..", StringComparison.Ordinal));
                plain.Remove(range!);
                var gait = plain.Remove("gait");
                Natural(plain.Count == 0 ? ["arm_l", "arm_r"] : [.. plain], range, gait);
                plain.Clear();
                break;
            }
            case "fps":
                if (!Text.Number(One("fps 30"), out var rate) || rate is < 5f or > 240f) throw new ArtException($"`{step}`: frames a second, 5 to 240");
                plain.Clear();
                Rate(rate);
                break;
            case "follow" or "settle" or "windup" or "sharpen" or "soften" or "push" or "uneven" or "breathe": Liven(step, words[0].ToLowerInvariant(), plain, Take); break;
            case "weight": Weigh(step, Take); break;
            case "in_place": InPlace(); break;
            case "travel":
            {
                float? speed = plain.Count == 0 ? null : Text.Number(One("travel 1.4 is in metres a second"), out var n) && n > 0f ? n : throw new ArtException($"`{step}`: metres a second");
                plain.Clear();
                Travel(speed);
                break;
            }
            case "layer":
                Layer(One("layer <clip> from=<joint>"), Take("from") ?? throw new ArtException("layer needs `from`, the joint that with all it carries is the other clip's: layer wave from=Spine1"));
                plain.Clear();
                break;
            case "join":
                Join(One("join <clip> over=0.15s"), Take("over") is { } blend ? Span(blend) : 0.15f * Fps);
                plain.Clear();
                break;
            default: throw new ArtException($"no step `{words[0]}`: {About}");
        }
        if (named.Count + plain.Count > 0) throw new ArtException($"`{step}`: what is `{(named.Count > 0 ? named[0].Name + "=" : plain[0])}`? {About}");
        return parts;
    }

    // A frame: its number, seconds, a marker, the start or the end.
    private float At(string word)
    {
        if (word.Length == 0) throw new ArtException("a place in the clip is a frame, seconds as 0.4s, or a marker");
        if (Text.Number(word, out var frame)) return frame;
        if (word.EndsWith('s') && Text.Number(word[..^1], out var seconds)) return seconds * Fps;
        if (word.Equals("start", StringComparison.OrdinalIgnoreCase)) return 0f;
        var marked = _markers.FindIndex(m => m.Name.Equals(word, StringComparison.OrdinalIgnoreCase));
        if (marked >= 0) return _markers[marked].Frame;
        if (word.Equals("end", StringComparison.OrdinalIgnoreCase)) return End;
        throw new ArtException($"no marker `{word}`{Marked}");
    }

    private string Marked => _markers.Count > 0 ? "; there is " + string.Join(", ", _markers.Select(m => m.Name).Distinct()) : ", the clip has none (`marker release=1.6s` sets one)";

    // A length, in frames.
    private float Span(string word) => word.EndsWith('s') && Text.Number(word[..^1], out var seconds) ? seconds * Fps : Text.Number(word, out var frames) ? frames : throw new ArtException($"`{word}` is no length: 0.2s, or frames");

    private (int From, int To) Range(string text)
    {
        var at = text.IndexOf("..", StringComparison.Ordinal);
        var wide = 2;
        if (at < 0) (at, wide) = (text.IndexOf('-', StringComparison.Ordinal), 1);
        if (at <= 0) throw new ArtException($"`{text}` is no stretch of the clip: 12..40, 0.4s..1.3s, contact..end");
        var (a, b) = ((int)MathF.Round(At(text[..at])), (int)MathF.Round(At(text[(at + wide)..])));
        if (a < 0 || b > End || a >= b) throw new ArtException($"`{text}`: the clip has the frames 0 to {End}, and a stretch goes forward");
        return (a, b);
    }

    private void Cut(int a, int b)
    {
        if ((a, b) == (0, End)) return;
        var kept = _edits.KeyCount;
        _played = [.. _played[a..(b + 1)].Select(p => (JointPose[])p.Clone())];
        _keys = null;
        Move(frame => frame >= a && frame <= b ? frame - a : null);
        var gone = _markers.Where(m => m.Frame < a || m.Frame > b).Select(m => m.Name).ToArray();
        _markers = [.. _markers.Where(m => m.Frame >= a && m.Frame <= b).Select(m => m with { Frame = m.Frame - a })];
        if (_loop == true) _loop = false;
        Seams.Clear();
        var (back, start) = (_back, a / Fps);
        _back = time => back(time + start);
        Said.Add(FormattableString.Invariant($"frames {a} to {b} of it, {Length:0.00} s")
            + (gone.Length > 0 ? $", without the markers {string.Join(", ", gone)}" : "")
            + (kept > _edits.KeyCount ? $"; {kept - _edits.KeyCount} of the {kept} keys edited by hand lay outside it: what they did inside stays" : ""));
    }

    private void Faster(float times)
    {
        Fps *= times;
        _speed *= times;
        var back = _back;
        _back = time => back(time * times);
        for (var i = 0; i < Seams.Count; i++) Seams[i] = Seams[i] with { Time = Seams[i].Time / times };
        Said.Add(FormattableString.Invariant($"{Length:0.00} s long, {times:0.##} times as fast"));
    }

    // Markers, and the end, put to times of their own; between them the time goes smoothly.
    private void Retime(List<(string Name, string Value)> points, string? whole)
    {
        var (was, now) = (new List<float> { 0f }, new List<float> { 0f });
        var end = whole == null ? (float?)null : Span(whole) / Fps;
        foreach (var (name, value) in points)
        {
            if (name.Equals("end", StringComparison.OrdinalIgnoreCase) && !_markers.Exists(m => m.Name.Equals("end", StringComparison.OrdinalIgnoreCase))) { end = Span(value) / Fps; continue; }
            was.Add(At(name) / Fps);
            now.Add(Span(value) / Fps);
        }
        var order = Enumerable.Range(0, was.Count).OrderBy(i => was[i]).ToArray();
        (was, now) = ([.. order.Select(i => was[i])], [.. order.Select(i => now[i])]);
        // Without an end the rest keeps its length.
        if (was[^1] < Length - 0.5f / Fps) { now.Add(end ?? now[^1] + Length - was[^1]); was.Add(Length); }
        else was[^1] = Length;
        for (var i = 1; i < was.Count; i++)
            if (was[i] <= was[i - 1] || now[i] <= now[i - 1]) throw new ArtException("length: the markers have to stay in their order, each after the one before");
        var (old, count) = (Length, Math.Max((int)MathF.Round(now[^1] * Fps), 1));
        var (fps, frames) = (count / now[^1], new JointPose[count + 1][]);
        float Was(float time) => Smooth(now, was, time);
        for (var f = 0; f <= count; f++) frames[f] = Sample(f == count ? End : Was(f / fps) * Fps);
        float Now(float frame)
        {
            // The other way round, by halves: it only ever goes forward.
            var (low, high) = (0f, now[^1]);
            for (var i = 0; i < 30; i++) { var mid = (low + high) * 0.5f; if (Was(mid) * Fps < frame) low = mid; else high = mid; }
            return (low + high) * 0.5f * fps;
        }
        _markers = [.. _markers.Select(m => m with { Frame = MathF.Round(Now(m.Frame), 3) })];
        (_played, _keys) = (frames, null);
        Move(frame => (int)MathF.Round(Math.Clamp(Now(frame), 0f, count)));
        Fps = fps;
        _speed *= old / Length;
        Seams.Clear();
        var back = _back;
        _back = time => back(Smooth(now, was, time));
        Said.Add(FormattableString.Invariant($"{Length:0.00} s long, {string.Join(", ", points.Select(p => $"{p.Name} at {p.Value}"))}"));
    }

    // Through the points, never back and never past one (Fritsch and Carlson).
    private static float Smooth(List<float> x, List<float> y, float at)
    {
        var n = x.Count;
        if (at <= x[0]) return y[0];
        if (at >= x[^1]) return y[^1];
        float Slope(int i) => (y[i + 1] - y[i]) / (x[i + 1] - x[i]);
        float Tangent(int i) => i == 0 ? Slope(0) : i == n - 1 ? Slope(n - 2) : 2f / (1f / Slope(i - 1) + 1f / Slope(i));
        var k = 0;
        while (k < n - 2 && at > x[k + 1]) k++;
        var (h, t) = (x[k + 1] - x[k], (at - x[k]) / (x[k + 1] - x[k]));
        var (t2, t3) = (t * t, t * t * t);
        return (2 * t3 - 3 * t2 + 1) * y[k] + (t3 - 2 * t2 + t) * h * Tangent(k) + (3 * t2 - 2 * t3) * y[k + 1] + (t3 - t2) * h * Tangent(k + 1);
    }

    private void Mirror()
    {
        var partners = ClipMirror3D.Partners(_mesh);
        if (!partners.Where((p, j) => p != j).Any()) throw new ArtException($"`{_model.Name}` has no bones named Left... and Right..., so nothing to mirror by");
        var under = _played.Select((_, f) => Under(f)).ToArray();
        var (clip, bases) = (Mirrored(_played), Mirrored(under));
        // What a pose laid as the same keys on the other side, so that it still knows them.
        foreach (var (name, laid) in _laid.ToArray())
            _laid[name] = Swapped(laid, Mirrored([.. under.Select((pose, f) =>
            {
                var with = (JointPose[])pose.Clone();
                foreach (var bone in laid.Bones)
                    if (_rig.FindJoint(bone.Name) is >= 0 and var j && bone.Offset(f, Period) is var (turn, way)) with[j] = AnimSampler.Apply(with[j], turn, way);
                return with;
            })]), bases, partners);
        (_edits, _played, _keys, Turned) = (Swapped(_edits, clip, bases, partners), clip, null, !Turned);
        var swapped = 0;
        _markers = [.. _markers.Select(m =>
        {
            var name = BoneSides.Named(m.Name) ?? m.Name;
            if (name != m.Name) swapped++;
            return m with { Name = name };
        })];
        _direction = _direction switch { AnimDirection.Left => AnimDirection.Right, AnimDirection.Right => AnimDirection.Left, var same => same };
        Said.Add("left and right changed over" + (swapped > 0 ? ", in the markers' names too" : ""));
    }

    // Keys for the other side: clip and bases are mirrored already, with them and without.
    private AnimEdits Swapped(AnimEdits of, JointPose[][] clip, JointPose[][] bases, int[] partners)
    {
        var edits = AnimEdits.Empty;
        foreach (var bone in of.Bones)
        {
            if (_rig.FindJoint(bone.Name) is not (>= 0 and var joint)) continue;
            var p = partners[joint];
            AnimKey[] Keys(AnimKey[] keys, bool rotation)
            {
                Vector3? near = null;
                return [.. keys.Where(k => k.Frame <= End).Select(k =>
                {
                    var f = (int)k.Frame;
                    var (turn, way) = AnimSampler.OffsetFor(bases[f][p], clip[f][p]);
                    return new AnimKey(f, rotation ? Rounded((near = RigImporter.ToEulerXyz(turn, near)).Value, AnimEdits.RotationDecimals) : Rounded(way, AnimEdits.TranslationDecimals));
                })];
            }
            edits = edits.WithBone(new AnimEditBone(_rig.BoneNames[p], Keys(bone.Rotation, true), Keys(bone.Translation, false)));
        }
        return edits;
    }

    private JointPose[][] Mirrored(JointPose[][] frames)
    {
        var clip = new AnimationClip3D("", Fps, frames.Length, _rig.JointCount, 0f, [.. frames.SelectMany(f => f)], []);
        var mirrored = ClipMirror3D.Mirror(_mesh, clip, "");
        return [.. frames.Select((_, f) => mirrored.GetFrame(f).ToArray())];
    }

    // ---- over the ground ----

    // Where the hips are in the file's space, and each joint.
    private Vector3[] Places(JointPose[] pose) => [.. Models(pose).Select(p => p.Translation)];

    private JointPose[] Models(JointPose[] pose)
    {
        var model = new JointPose[pose.Length];
        AnimSampler.ModelPoses(_rig.Parents, pose, model);
        return model;
    }

    // The hips, and all they carry, moved in the file's space.
    private void Shift(JointPose[] pose, Vector3 by)
    {
        var parent = _rig.Parents[_hips];
        if (parent >= 0)
        {
            var above = Models(pose)[parent];
            by = Vector3.Transform(by, Quaternion.Conjugate(above.Rotation)) / above.Scale;
        }
        pose[_hips].Translation += by;
    }

    private Vector3 Gone => Motion.Flat(Places(_played[^1])[_hips] - Places(_played[0])[_hips]);

    // The steady part of his way taken out, then the hips put over their spot: of a loop their middle, of what plays once its start.
    private void InPlace()
    {
        var gone = End == 0 ? Vector3.Zero : Gone;
        var size = Vector3.TransformNormal(Vector3.UnitY, _mesh.RootTransform).Length();
        if (gone.Length() < 0.02f * _height)
        {
            // Made in place: how fast he goes only his feet tell.
            var feet = _speed == 0f && End > 0 ? Made("in_place").Belt.Length() / size : 0f;
            if (feet > 0f) _speed = feet;
            Said.Add("it goes nowhere from its start to its end" + (feet > 0f ? FormattableString.Invariant($"; its feet go at {feet:0.0#} m/s, which is its root_speed now") : ""));
        }
        else
        {
            for (var f = 0; f <= End; f++) Shift(_played[f] = (JointPose[])_played[f].Clone(), -gone * (f / (float)End));
            (_keys, _speed) = (null, gone.Length() / Length);
            Said.Add(FormattableString.Invariant($"in place: what it went, {gone.Length() * size:0.00} m, is its root_speed, {_speed:0.0#} m/s"));
        }

        var stood = _played.Select(pose => Motion.Flat(Places(pose)[_hips])).ToArray();
        var by = Motion.Flat(_rig.RestModel[_hips].Translation) - (_loop == true ? stood.Aggregate(Vector3.Zero, (sum, p) => sum + p) / stood.Length : stood[0]);
        if (by.Length() >= 0.005f * _height)
        {
            for (var f = 0; f <= End; f++) Shift(_played[f] = (JointPose[])_played[f].Clone(), by);
            _keys = null;
            Said.Add(FormattableString.Invariant($"the whole body put back over its spot, by {by.Length() * size * 100f:0} cm"));
        }
        // What is left goes out and comes back, or goes at one moment and not all the time.
        var spot = new ClipSpot(Made("in_place"));
        if (spot.At(spot.Farthest) > ClipSpot.Off * MathF.Max(_height * size / 1.8f, 1f)) Said.Add("between them he still leaves it: " + spot.Says);
    }

    private void Travel(float? asked)
    {
        if (Gone.Length() > 0.3f * _height) throw new ArtException(FormattableString.Invariant($"it goes {Gone.Length():0.00} m already: in_place first, for another speed"));
        var motion = Made("travel");
        // Its size in the game is the import's.
        var size = Vector3.TransformNormal(Vector3.UnitY, _mesh.RootTransform).Length();
        var speed = asked / size ?? (_speed > 0f ? _speed : motion.Belt.Length() / size);
        if (speed <= 0f) throw new ArtException("it names no root_speed and its feet tell none: travel 1.4 says how fast, in metres a second");
        var way = motion.Belt.Length() > 0f ? -Vector3.Normalize(motion.Belt) : Vector3.Transform(Vector3.UnitZ, Matrix4x4.CreateRotationY((_model.Yaw + _direction switch { AnimDirection.Back => 180f, AnimDirection.Left => 90f, AnimDirection.Right => -90f, _ => 0f }) * (MathF.PI / 180f)));
        Matrix4x4.Invert(_mesh.RootTransform, out var inverse);
        way = Vector3.Normalize(Motion.Flat(Vector3.TransformNormal(way, inverse)));
        for (var f = 0; f <= End; f++) Shift(_played[f] = (JointPose[])_played[f].Clone(), way * (speed * f / Fps));
        (_keys, _speed) = (null, 0f);
        Said.Add(FormattableString.Invariant($"travels at {speed * size:0.0#} m/s, {Gone.Length() * size:0.00} m in all"));
    }

    // ---- a loop ----

    private void Loop(float? over, bool keep)
    {
        if (End < 3) throw new ArtException("too short to loop");
        var places = _played.Select(Places).ToArray();
        var least = Math.Max((int)(0.4f * End), (int)MathF.Min(MathF.Ceiling(0.3f * Fps), End - 1));
        // How unlike the start an end is: where the joints are, and in the way they go a tenth of a second on.
        float Unlike(int e)
        {
            var gone = Travels(places[e][_hips] - places[0][_hips]);
            var sum = 0f;
            for (var j = 0; j < places[0].Length; j++)
            {
                sum += (places[e][j] - gone - places[0][j]).LengthSquared();
                sum += ((places[e][j] - places[e - 1][j] - (places[1][j] - places[0][j])) * (0.1f * Fps)).LengthSquared();
            }
            return MathF.Sqrt(sum / places[0].Length);
        }
        var end = End;
        if (!keep && Unlike(End) > 0.004f * _height)
        {
            var scores = Enumerable.Range(least, End - least + 1).Select(e => (Frame: e, Unlike: Unlike(e))).ToArray();
            var best = scores.Min(s => s.Unlike);
            // The longest of those as good.
            end = scores.Last(s => s.Unlike <= best * 1.15f + 0.001f * _height).Frame;
        }
        var was = End;
        if (end < End) Cut(0, end);
        if (end < was) Said[^1] = FormattableString.Invariant($"ends at frame {end} of {was}, where it is most like its start");

        var (first, last) = (_played[0], _played[^1]);
        // What travels goes on from where it is.
        var carried = Travels(places[end][_hips] - places[0][_hips]);
        var (far, turned, farthest, most) = (0f, 0f, 0, 0);
        for (var j = 0; j < first.Length; j++)
        {
            if (Vector3.Distance(places[end][j] - carried, places[0][j]) is var gap && gap > far) (far, farthest) = (gap, j);
            if (Between(last[j].Rotation, first[j].Rotation) is var angle && angle > turned) (turned, most) = (angle, j);
        }
        // Unless it is said: long enough that no joint has to hurry for it, by a metre or 200 degrees a second at most.
        var count = Math.Clamp((int)MathF.Round(over ?? Math.Clamp(MathF.Max(1.5f * far, 1.5f * turned / 200f), 0.25f, MathF.Max(0.25f, Length * 0.4f)) * Fps), 1, End);
        if (far > 0.0005f * _height || turned > 0.05f)
        {
            var wanted = (JointPose[])first.Clone();
            if (carried != Vector3.Zero) Shift(wanted, carried);
            for (var f = End - count + 1; f <= End; f++)
            {
                var t = (f - (End - count)) / (float)count;
                t = t * t * (3f - 2f * t);
                var pose = _played[f] = (JointPose[])_played[f].Clone();
                for (var j = 0; j < pose.Length; j++)
                {
                    var turn = Quaternion.Normalize(Quaternion.Conjugate(last[j].Rotation) * wanted[j].Rotation);
                    if (turn.W < 0f) turn = -turn;
                    pose[j] = new JointPose(pose[j].Translation + (wanted[j].Translation - last[j].Translation) * t, Quaternion.Normalize(pose[j].Rotation * Quaternion.Slerp(Quaternion.Identity, turn, t)), Vector3.Lerp(pose[j].Scale, wanted[j].Scale, t));
                }
            }
            _keys = null;
            Said.Add(far < 0.003f * _height && turned < 1f ? "its end is its start" : FormattableString.Invariant($"closed: {Short(farthest)} was {far * 100f:0.#} cm off its start, {Short(most)} {turned:0} degrees, spread over the last {count} frames"));
            if (far > 0.02f * _height || turned > 5f) Seams.Add(((End - count * 0.5f) / Fps, "closing"));
            if (far > 0.08f * _height && Better(places, end, far) is { } better) Said.Add(better);
        }
        else Said.Add("its end is its start");
        if (_loop != true) Edited(e => Round(e, End));
        _loop = true;
        if (carried != Vector3.Zero) Said.Add(FormattableString.Invariant($"it goes {carried.Length():0.00} m a round (in_place makes it stand)"));

        // What is left: the way a joint goes changes at once there.
        var (one, two, before) = (Places(_played[0]), Places(_played[1]), Places(_played[End - 1]));
        var at = Places(_played[End]);
        var (kick, kicked) = (0f, 0);
        for (var j = 0; j < one.Length; j++)
            if (Vector3.Distance(two[j] - one[j], at[j] - before[j]) * Fps is var change && change > kick) (kick, kicked) = (change, j);
        Said.Add(FormattableString.Invariant($"left at the seam: {Short(kicked)} changes its speed by {kick:0.0#} m/s"));
    }

    // Another start that would close with less than half of what this one lacks, and still has a good part of
    // the motion in it: a stretch where he stands still closes best of all.
    private string? Better(Vector3[][] places, int end, float far)
    {
        var (best, from, to) = (far * 0.5f, -1, -1);
        var moved = new float[end + 1];
        for (var f = 1; f <= end; f++) moved[f] = moved[f - 1] + places[f].Zip(places[f - 1], Vector3.Distance).Sum();
        for (var a = 0; a < end; a++)
            for (var b = end; b >= a + Math.Max(end / 2, 3); b--)
            {
                if (moved[b] - moved[a] < 0.4f * moved[end]) break;
                var gone = Travels(places[b][_hips] - places[a][_hips]);
                var worst = 0f;
                for (var j = 0; j < places[a].Length && worst < best; j++) worst = MathF.Max(worst, Vector3.Distance(places[b][j] - gone, places[a][j]));
                if (worst < best) (best, from, to) = (worst, a, b);
            }
        return from < 0 ? "no other start does much better: it never comes back to a pose it had"
            : FormattableString.Invariant($"cut {from}..{to} before the loop would be off by {best * 100f:0} cm only");
    }

    // The whole of it several times over: a loop's rounds.
    private void Repeat(int rounds)
    {
        var whole = _played;
        var (end, length, back, markers) = (End, Length, _back, _markers.Where(m => m.Frame < End).ToArray());
        var gone = Travels(Places(_played[end])[_hips] - Places(_played[0])[_hips]);
        var frames = new JointPose[end * rounds + 1][];
        for (var f = 0; f < frames.Length; f++)
        {
            var round = Math.Min(f / end, rounds - 1);
            frames[f] = (JointPose[])_played[f - round * end].Clone();
            if (gone != Vector3.Zero) Shift(frames[f], gone * round);
        }
        AnimKey[] Keys(AnimKey[] keys) => [.. Enumerable.Range(0, rounds).SelectMany(r => keys.Where(k => k.Frame < end || r == rounds - 1).Select(k => k with { Frame = k.Frame + r * end }))];
        Edited(edits => new AnimEdits([.. edits.Bones.Select(b => new AnimEditBone(b.Name, Keys(b.Rotation), Keys(b.Translation)))]));
        (_played, _keys) = (frames, null);
        _markers = [.. Enumerable.Range(0, rounds).SelectMany(r => markers.Select(m => m with { Frame = m.Frame + r * end }))];
        _back = time => back(time >= length * rounds ? length : time % length);
        // Between two rounds the end of one is the start of the next.
        var start = Places(whole[0]);
        var ends = Places(whole[end]);
        var worst = Enumerable.Range(0, start.Length).MaxBy(j => Vector3.Distance(ends[j] - gone, start[j]));
        var off = Vector3.Distance(ends[worst] - gone, start[worst]);
        Said.Add($"{rounds} rounds of it" + (off > 0.015f * _height ? FormattableString.Invariant($", whose own loop does not close: {Short(worst)} jumps {off * 100f:0} cm at each round (`loop end=keep` before this closes it; look at its feet then)") : ""));
    }

    // Over the ground, when it is more than a sway.
    private Vector3 Travels(Vector3 way) => Motion.Flat(way) is var flat && flat.Length() > 0.25f * _height ? flat : Vector3.Zero;

    // A loop's last frame is its first: one key for both.
    private static AnimEdits Round(AnimEdits edits, int end)
    {
        foreach (var bone in edits.Bones.ToArray())
        {
            AnimKey[] Keys(AnimKey[] keys) => keys.Length > 1 && keys[0].Frame == 0f ? [.. keys.Where(k => k.Frame < end)] : keys;
            edits = edits.WithBone(new AnimEditBone(bone.Name, Keys(bone.Rotation), Keys(bone.Translation)));
        }
        return edits;
    }

    // ---- with another clip ----

    private AnimFile Second(string clip, out string note)
    {
        var take = Clips.Find(_studio, _model, clip, _from, out note);
        if (take.File.Additive != null) throw new ArtException($"`{clip}` is additive: it has offsets and no poses");
        return take.File;
    }

    private void Layer(string clip, string from)
    {
        var other = Second(clip, out var note);
        var weights = new float[_rig.JointCount];
        foreach (var one in from.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var colon = one.LastIndexOf(':');
            var weight = 1f;
            var name = colon > 0 && Text.Number(one[(colon + 1)..], out weight) ? one[..colon] : one;
            if (name == one) weight = 1f;
            PoseLayers3D.SetLayerWeight(_rig.Parents, weights, Joint(name), Math.Clamp(weight, 0f, 1f));
        }
        // Two loops: as many rounds of both as fit without the upper one being hurried or slowed by much.
        // What plays once keeps its own time, and all of it: the loop goes on under it as long, and the whole plays once.
        var length = other.EndFrame / other.Fps;
        var both = _loop == true && other.Loop == true && length > 0f;
        var rounds = 0f;
        if (both)
        {
            float Pace(int n) => MathF.Max(MathF.Round(n * Length / length), 1f) * length / (n * Length);
            float Off(int n) => MathF.Abs(MathF.Log(Pace(n)));
            var times = Enumerable.Range(1, 8).Where(n => n == 1 || n * Length < 20f).ToArray();
            var fits = times.FirstOrDefault(n => Off(n) < 0.18f);
            if (fits == 0) fits = times.MinBy(Off);
            if (fits > 1) Repeat(fits);
            rounds = MathF.Max(MathF.Round(Length / length), 1f);
        }
        var once = _loop == true && !both && length > 0f;
        if (once)
        {
            if (length > Length) Repeat((int)MathF.Ceiling(length / Length - 0.001f));
            var whole = Said.Count;
            Cut(0, Math.Clamp((int)MathF.Round(length * Fps), 1, End));
            if (Said.Count > whole) Said.RemoveAt(whole);
            _loop = false;
        }
        var pace = rounds > 0f ? rounds * length / Length : 1f;
        var over = Frames(other, End, f =>
        {
            var time = f / Fps * pace;
            return (other.Loop == true && length > 0f && f < End ? time % length : MathF.Min(time, length)) * other.Fps;
        });
        // The edits on what is replaced went with it.
        var gone = 0;
        foreach (var bone in _edits.Bones.ToArray())
            if (_rig.FindJoint(bone.Name) is >= 0 and var joint && weights[joint] >= 1f)
            {
                gone += bone.Rotation.Length + bone.Translation.Length;
                Edited(e => e.WithBone(new AnimEditBone(bone.Name, [], [])));
            }
        for (var f = 0; f <= End; f++) PoseLayers3D.BlendMasked(_played[f] = (JointPose[])_played[f].Clone(), over[f], weights);
        _keys = null;
        var marked = other.Markers.Where(m => m.Frame / other.Fps / pace <= Length && !_markers.Exists(n => n.Name == m.Name)).Select(m => new AnimMarker(m.Name, MathF.Round(m.Frame / other.Fps / pace * Fps, 3))).ToArray();
        _markers = [.. _markers.Concat(marked).OrderBy(m => m.Frame)];
        Said.Add($"{clip} from {from} upward ({weights.Count(w => w > 0f)} of {weights.Length} bones)"
            + (rounds > 0f && MathF.Abs(pace - 1f) > 0.005f ? FormattableString.Invariant($", {pace:0.##} times as fast to fit {rounds:0} round{(rounds > 1f ? "s" : "")}") : "")
            + (once ? FormattableString.Invariant($", which plays once, so this does: {Length:0.00} s (`loop` after it makes it go round)") : "")
            + (rounds == 0f && length < Length - 0.5f / Fps && other.Loop != true ? FormattableString.Invariant($", which ends at {length:0.00} s and holds") : "")
            + (marked.Length > 0 ? $", with its markers {string.Join(", ", marked.Select(m => m.Name))}" : "")
            + (gone > 0 ? $"; {gone} keys edited by hand on those bones are gone with what they lay on" : "")
            + (note.Length > 0 ? "; " + note : ""));
    }

    private void Join(string clip, float over)
    {
        var other = Second(clip, out var note);
        var (length, count) = (other.EndFrame / other.Fps, (int)MathF.Round(over));
        var frames = Math.Max((int)MathF.Round(length * Fps), 1);
        if (count < 0 || count >= End || count >= frames) throw new ArtException(FormattableString.Invariant($"over={over / Fps:0.##}s is longer than one of the two ({Length:0.00} and {length:0.00} s)"));
        var second = Frames(other, frames, f => MathF.Min(f / Fps, length) * other.Fps);
        var start = End - count;
        // It goes on from where the first one stands, when it does not stand about there anyway.
        var (one, two) = (Models(_played[start])[_hips], Models(second[0])[_hips]);
        var way = Motion.Flat(one.Translation - two.Translation);
        var travels = way.Length() > 0.15f * _height;
        if (travels) foreach (var pose in second) Shift(pose, way);
        var facing = MathF.Abs(Heading(one.Rotation) - Heading(two.Rotation)) is var d && d > 180f ? 360f - d : d;
        var joined = new JointPose[start + frames + 1][];
        for (var f = 0; f < joined.Length; f++)
        {
            if (f < start || f == start && count > 0) joined[f] = _played[f];
            else if (f >= start + count) joined[f] = second[f - start];
            else
            {
                var t = (f - start) / (float)count;
                t = t * t * (3f - 2f * t);
                PoseBlend3D.Blend(joined[f] = new JointPose[_rig.JointCount], _played[f], 1f - t, second[f - start], t);
            }
        }
        var (back, was, begins) = (_back, Length, start / Fps);
        _back = time => back(MathF.Min(time, was));
        (_played, _keys) = (joined, null);
        _markers = [.. _markers, .. other.Markers.Select(m => new AnimMarker(m.Name, MathF.Round(start + m.Frame / other.Fps * Fps, 3)))];
        _loop = false;
        Seams.Clear();
        Seams.Add((begins + count * 0.5f / Fps, "joined"));
        var speeds = MathF.Abs(_speed - other.RootSpeed) > 0.05f;
        if (speeds) _speed = 0f;
        Said.Add(FormattableString.Invariant($"{clip} follows from {begins:0.00} s on (frame {start}), blended over {count / Fps:0.00} s; {Length:0.00} s in all")
            + (travels ? FormattableString.Invariant($"; it goes on where the first one is, {way.Length():0.00} m away") : "")
            + (facing > 40f ? FormattableString.Invariant($"; the two face {facing:0} degrees apart there") : "")
            + (speeds ? "; the two go at different speeds in place, so it names no root_speed: the ground will slide under one of them" : "")
            + (note.Length > 0 ? "; " + note : ""));
        if (count > 1) StepOver(start, count);
    }

    private float Heading(Quaternion hips)
    {
        Matrix4x4.Decompose(_rig.RestModel[_hips], out _, out var rest, out _);
        var way = Vector3.Transform(Vector3.UnitZ, Quaternion.Normalize(hips * Quaternion.Conjugate(rest)));
        return MathF.Atan2(way.X, way.Z) * (180f / MathF.PI);
    }

    private int Joint(string name)
    {
        if (_rig.FindJoint(name) is >= 0 and var exact) return exact;
        var canonical = ClipNames.Canonical(name);
        var at = Array.FindIndex(_rig.BoneNames, n => ClipNames.Canonical(n) == canonical);
        return at >= 0 ? at : throw new ArtException($"`{_model.Name}` has no bone `{name}`; it has {Look.Few(_rig.BoneNames, 40)}");
    }

    // ---- frames and edits ----

    private JointPose[] Sample(float frame)
    {
        frame = Math.Clamp(frame, 0f, End);
        var a = Math.Min((int)frame, Math.Max(End - 1, 0));
        var (one, two) = (_played[a], _played[Math.Min(a + 1, End)]);
        return [.. one.Select((p, j) => JointPose.Lerp(p, two[j], frame - a))];
    }

    // The edits at other frames, null: that one goes.
    private void Move(Func<int, int?> to)
    {
        Edited(edits => new AnimEdits([.. edits.Bones.Select(b => Kept(b, to)).Where(b => !b.IsEmpty)]));
    }

    private static AnimEditBone Kept(AnimEditBone bone, Func<int, int?> to)
    {
        AnimKey[] Keys(AnimKey[] keys) => [.. keys.Select(k => (To: to((int)k.Frame), k.Value)).Where(k => k.To != null).GroupBy(k => k.To!.Value).OrderBy(g => g.Key).Select(g => new AnimKey(g.Key, g.Last().Value))];
        return new AnimEditBone(bone.Name, Keys(bone.Rotation), Keys(bone.Translation));
    }

    // What has to be under the edits at a frame, so that with them it is what is played.
    private JointPose[] Under(int frame)
    {
        var pose = (JointPose[])_played[frame].Clone();
        foreach (var bone in _edits.Bones)
        {
            if (_rig.FindJoint(bone.Name) is not (>= 0 and var joint)) continue;
            var (rotation, translation) = bone.Offset(frame, Period);
            ref var p = ref pose[joint];
            var turned = Quaternion.Normalize(p.Rotation * Quaternion.Conjugate(rotation));
            p = new JointPose(p.Translation - Vector3.Transform(translation * p.Scale, turned), turned, p.Scale);
        }
        return pose;
    }

    // By the sine: near nothing the cosine has lost a twentieth of a degree to rounding.
    private static float Between(Quaternion a, Quaternion b)
    {
        var off = Quaternion.Conjugate(a) * b;
        return 2f * MathF.Atan2(new Vector3(off.X, off.Y, off.Z).Length(), MathF.Abs(off.W)) * (180f / MathF.PI);
    }
    private string Short(int joint) => _rig.BoneNames[joint][(_rig.BoneNames[joint].LastIndexOf(':') + 1)..];
    private static Vector3 Rounded(Vector3 v, int decimals) => new(MathF.Round(v.X, decimals) + 0f, MathF.Round(v.Y, decimals) + 0f, MathF.Round(v.Z, decimals) + 0f);

    // ---- what comes of it ----

    // The .anim's text.
    public string Write(string name)
    {
        var anim = new AnimFile { Fps = MathF.Round(Fps, 4), End = End, RootSpeed = MathF.Round(_speed, 4), Loop = _loop, Direction = _direction, Markers = _markers, Edits = _edits, Bones = _keys ?? Keys(name), Posed = [.. _laid.OrderBy(l => l.Key, StringComparer.Ordinal).Select(l => (l.Key, l.Value))] };
        return anim.Write();
    }

    private List<AnimBone> Keys(string name)
    {
        var bones = RigMath.ReadBones(Clips.BonesOf(_model));
        var joints = bones.Select(b => _rig.FindJoint(b.Name)).ToArray();
        var under = Enumerable.Range(0, End + 1).Select(Under).ToArray();
        var samples = bones.Select((bone, b) => under.Select(pose => joints[b] < 0 ? new BasisSample(Vector3.Zero, Quaternion.Identity, 1f)
            : RigMath.Basis(bone, new Pose(pose[joints[b]].Translation, pose[joints[b]].Rotation, pose[joints[b]].Scale))).ToArray()).ToArray();
        var file = Path.Combine(_studio.Game.Work, $"writing{Environment.ProcessId}.anim");
        try
        {
            RigMath.WriteClip(file, name, bones, samples, Fps, 0, false);
            return AnimFile.Load(file).Bones;
        }
        finally { File.Delete(file); }
    }

    // As it is played on the mesh, from a file of the tool's own.
    public Motion Made(string name) => new(_studio.Game, _model, _model.Take(new MeshClipRef { Name = name, Path = _studio.Kept(name, Write(name)) }), name);
}
