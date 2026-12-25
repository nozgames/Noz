//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Additive edits on a clip (`.anim`'s `edits` section; docs/MeshFormat.md, "Edits"): sparse
//  keys a person sets on top of a generated clip, which stays untouched as the base. The final
//  clip is the base with each edited bone's offset at that frame applied in the bone's own frame:
//
//      final.rotation    = base.rotation * offset.rotation
//      final.translation = base.translation + base.rotation * (base.scale * offset.translation)
//      final.scale       = base.scale
//
//  (AnimSampler.Apply; the same composition the bake gives a key on its rest.)
//
//      edits {
//          bone mixamorig:LeftArm {
//              r 10 0 0 0
//              r 20 0 0 60
//              r 30 0 0 0
//              t 20 0 0.01 0
//          }
//      }
//
//  `r <frame> x y z` is the offset's rotation (XYZ Euler degrees, as the base keys), `t <frame> x y
//  z` its translation (metres, the bone's frame). Edits sit on whole frames. An edit set is
//  immutable: every change makes a new one (an undo snapshot shares the old one).
//
//  Between keys each channel follows one smooth curve (AnimCurve): a monotone cubic
//  Hermite (Fritsch-Butland, as PCHIP) per component, of the offset's rotation vector (the log
//  of its quaternion, unwrapped key to key so a turn past 180 degrees goes on the same way) or of
//  its translation. It goes through every key, is C1, never overshoots (on each span each component
//  stays between the span's two keys; a key that is a component's turning point is flat there,
//  Blender's auto-clamped handles), and turns large rotations as smoothly as small ones. Before
//  the first key and after the last the value holds; on a looping clip (`anim loop=#true`) the
//  curve wraps from the last key round to the first through the clip's end (frame end = frame 0).
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public enum AnimChannel { Rotation, Translation }

public sealed class AnimEditBone
{
    public AnimEditBone(string name, AnimKey[] rotation, AnimKey[] translation)
    {
        Name = name;
        Rotation = rotation;
        Translation = translation;
    }

    public string Name { get; }
    // Whole frames, ascending. Rotation: XYZ Euler degrees; translation: metres (the bone's frame).
    public AnimKey[] Rotation { get; }
    public AnimKey[] Translation { get; }

    public AnimKey[] Keys(AnimChannel channel) => channel == AnimChannel.Rotation ? Rotation : Translation;

    public bool IsEmpty => Rotation.Length == 0 && Translation.Length == 0;

    // The curves for a loop period (0: no loop), made on first use.
    private AnimCurve? _rotationCurve, _translationCurve;
    private float _curvePeriod = -1f;

    internal (AnimCurve Rotation, AnimCurve Translation) Curves(float period)
    {
        var rotation = _rotationCurve;
        var translation = _translationCurve;
        if (rotation == null || translation == null || _curvePeriod != period)
        {
            rotation = AnimCurve.Rotation(Rotation, period);
            translation = AnimCurve.Translation(Translation, period);
            _rotationCurve = rotation;
            _translationCurve = translation;
            _curvePeriod = period;
        }
        return (rotation, translation);
    }

    // The offset at a frame: (rotation, translation); identity and zero without keys.
    public (Quaternion Rotation, Vector3 Translation) Offset(float frame, float period)
    {
        var (rotation, translation) = Curves(period);
        return (Rotation.Length > 0 ? rotation.RotationAt(frame) : Quaternion.Identity,
                Translation.Length > 0 ? translation.Value(frame) : Vector3.Zero);
    }

    internal bool SameAs(AnimEditBone other) =>
        Name == other.Name && Rotation.AsSpan().SequenceEqual(other.Rotation) && Translation.AsSpan().SequenceEqual(other.Translation);
}

public sealed class AnimEdits
{
    public const string NodeName = "edits";
    public const int RotationDecimals = 3;          // degrees, as the converter writes base keys
    public const int TranslationDecimals = 5;       // metres

    public static readonly AnimEdits Empty = new([]);

    private readonly AnimEditBone[] _bones;

    public AnimEdits(AnimEditBone[] bones) => _bones = bones;

    public IReadOnlyList<AnimEditBone> Bones => _bones;
    public bool IsEmpty => _bones.Length == 0;
    public int KeyCount => _bones.Sum(b => b.Rotation.Length + b.Translation.Length);

    public AnimEditBone? Find(string bone)
    {
        foreach (var b in _bones)
            if (b.Name == bone)
                return b;
        return null;
    }

    // ---- frames ----

    // Every frame where some bone has an edit, ascending (the timeline's summary row).
    public int[] Frames()
    {
        var frames = new SortedSet<int>();
        foreach (var bone in _bones) AddFrames(bone, frames);
        return [.. frames];
    }

    // The frames where one bone has an edit (its row).
    public int[] Frames(string bone)
    {
        var frames = new SortedSet<int>();
        if (Find(bone) is { } b) AddFrames(b, frames);
        return [.. frames];
    }

    private static void AddFrames(AnimEditBone bone, SortedSet<int> frames)
    {
        foreach (var key in bone.Rotation) frames.Add((int)key.Frame);
        foreach (var key in bone.Translation) frames.Add((int)key.Frame);
    }

    // The bones with an edit at a frame.
    public string[] BonesAt(int frame) =>
        [.. _bones.Where(b => b.Rotation.Any(k => k.Frame == frame) || b.Translation.Any(k => k.Frame == frame)).Select(b => b.Name)];

    public bool HasKey(string bone, AnimChannel channel, int frame) =>
        Find(bone) is { } b && Array.FindIndex(b.Keys(channel), k => k.Frame == frame) >= 0;

    public AnimKey? Key(string bone, AnimChannel channel, int frame)
    {
        if (Find(bone) is not { } b) return null;
        var i = Array.FindIndex(b.Keys(channel), k => k.Frame == frame);
        return i >= 0 ? b.Keys(channel)[i] : null;
    }

    // ---- changes (each a new set; this one is left as it is) ----

    // A key set (made or replaced) on a bone at a whole frame, its value rounded as written.
    public AnimEdits WithKey(string bone, AnimChannel channel, int frame, Vector3 value)
    {
        value = Round(channel, value);
        return Change(bone, b =>
        {
            var keys = new List<AnimKey>(b?.Keys(channel) ?? []);
            keys.RemoveAll(k => k.Frame == frame);
            keys.Add(new AnimKey(frame, value));
            keys.Sort((x, y) => x.Frame.CompareTo(y.Frame));
            return channel == AnimChannel.Rotation
                ? new AnimEditBone(bone, [.. keys], b?.Translation ?? [])
                : new AnimEditBone(bone, b?.Rotation ?? [], [.. keys]);
        });
    }

    // A bone's whole track replaced by another (its name; whole frames, ascending, as written);
    // a track without keys takes the bone out (a paste, AnimEditCopy).
    public AnimEdits WithBone(AnimEditBone bone) => Change(bone.Name, _ => bone);

    // A bone's keys at a frame taken away (channel null: both).
    public AnimEdits WithoutKey(string bone, int frame, AnimChannel? channel = null)
    {
        if (Find(bone) is not { } existing) return this;
        var rotation = channel is null or AnimChannel.Rotation ? existing.Rotation.Where(k => k.Frame != frame).ToArray() : existing.Rotation;
        var translation = channel is null or AnimChannel.Translation ? existing.Translation.Where(k => k.Frame != frame).ToArray() : existing.Translation;
        if (rotation.Length == existing.Rotation.Length && translation.Length == existing.Translation.Length) return this;
        return Change(bone, _ => new AnimEditBone(bone, rotation, translation));
    }

    // Every bone's keys at a frame taken away (the summary row's diamond deleted).
    public AnimEdits WithoutFrame(int frame)
    {
        var edits = this;
        foreach (var bone in _bones) edits = edits.WithoutKey(bone.Name, frame);
        return edits;
    }

    // Keys moved from one frame to another (bone null: every bone's, the summary row); keys
    // already at the new frame are replaced by the moved ones.
    public AnimEdits Retimed(string? bone, int from, int to)
    {
        if (from == to) return this;
        var edits = this;
        foreach (var b in _bones)
        {
            if (bone != null && b.Name != bone) continue;
            if (!b.Rotation.Any(k => k.Frame == from) && !b.Translation.Any(k => k.Frame == from)) continue;
            edits = edits.Change(b.Name, existing => new AnimEditBone(b.Name, Move(existing!.Rotation, from, to), Move(existing.Translation, from, to)));
        }
        return edits;
    }

    private static AnimKey[] Move(AnimKey[] keys, int from, int to)
    {
        var at = Array.FindIndex(keys, k => k.Frame == from);
        if (at < 0) return keys;
        var moved = keys.Where(k => k.Frame != from && k.Frame != to).ToList();
        moved.Add(new AnimKey(to, keys[at].Value));
        moved.Sort((x, y) => x.Frame.CompareTo(y.Frame));
        return [.. moved];
    }

    // The bone replaced by what change makes of it (null: a new bone, appended); a bone left
    // without keys is taken out.
    private AnimEdits Change(string bone, Func<AnimEditBone?, AnimEditBone> change)
    {
        var at = Array.FindIndex(_bones, b => b.Name == bone);
        var changed = change(at >= 0 ? _bones[at] : null);
        var bones = new List<AnimEditBone>(_bones);
        if (at >= 0)
        {
            if (changed.IsEmpty) bones.RemoveAt(at);
            else bones[at] = changed;
        }
        else if (!changed.IsEmpty)
            bones.Add(changed);
        return bones.Count == 0 ? Empty : new AnimEdits([.. bones]);
    }

    public static Vector3 Round(AnimChannel channel, Vector3 value)
    {
        var decimals = channel == AnimChannel.Rotation ? RotationDecimals : TranslationDecimals;
        return new Vector3(Round(value.X, decimals), Round(value.Y, decimals), Round(value.Z, decimals));
    }

    private static float Round(float value, int decimals)
    {
        var r = (float)Math.Round((double)value, decimals, MidpointRounding.AwayFromZero);
        return r == 0f ? 0f : r;
    }

    // ---- equality (what a save compares against the file) ----

    public bool SameAs(AnimEdits other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other._bones.Length != _bones.Length) return false;
        for (var i = 0; i < _bones.Length; i++)
            if (!_bones[i].SameAs(other._bones[i])) return false;
        return true;
    }

    // ---- text ----

    // `edits { bone <name> { r ...; t ... } }`; keys on fractional frames are rounded (a warning),
    // a frame given twice keeps the later key (a warning), `s` is ignored (edits don't scale).
    public static AnimEdits Read(KdlNode node, string file, List<MeshDiagnostic> diagnostics)
    {
        var bones = new List<(string Name, List<AnimKey> R, List<AnimKey> T)>();
        foreach (var b in node.Children ?? [])
        {
            if (b.Name != "bone" || b.ArgCount != 1)
            {
                diagnostics.Add(new MeshDiagnostic(file, b.Line, b.Column, $"`{b.Name}` in edits is ignored (an edit is `bone <name> {{ r ...; t ... }}`)"));
                continue;
            }
            var name = b.GetString(0);
            var at = bones.FindIndex(x => x.Name == name);
            if (at < 0)
            {
                bones.Add((name, [], []));
                at = bones.Count - 1;
            }
            foreach (var k in b.Children ?? [])
            {
                var list = k.Name switch { "r" => bones[at].R, "t" => bones[at].T, _ => null };
                if (list == null)
                {
                    diagnostics.Add(new MeshDiagnostic(file, k.Line, k.Column, $"`{k.Name}` in an edit is ignored (edit keys are r or t)"));
                    continue;
                }
                if (k.ArgCount != 4) throw k.Error(k.Name == "r" ? "an edit's rotation key is `r frame x y z` (degrees)" : "an edit's translation key is `t frame x y z` (metres)");
                var frame = k.GetFloat(0);
                var value = new Vector3(k.GetFloat(1), k.GetFloat(2), k.GetFloat(3));
                if (!float.IsFinite(frame) || !float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Z))
                    throw k.Error("key values must be finite");
                if (frame != MathF.Round(frame))
                {
                    diagnostics.Add(new MeshDiagnostic(file, k.Line, k.Column, $"edit key on frame {frame}: edits sit on whole frames; moved to {MathF.Round(frame)}"));
                    frame = MathF.Round(frame);
                }
                if (list.FindIndex(x => x.Frame == frame) is var same and >= 0)
                {
                    diagnostics.Add(new MeshDiagnostic(file, k.Line, k.Column, $"edit of `{name}` gives frame {frame} twice; the later is kept"));
                    list.RemoveAt(same);
                }
                list.Add(new AnimKey(frame, value));
            }
        }
        var result = new List<AnimEditBone>();
        foreach (var (name, r, t) in bones)
        {
            r.Sort((x, y) => x.Frame.CompareTo(y.Frame));
            t.Sort((x, y) => x.Frame.CompareTo(y.Frame));
            if (r.Count > 0 || t.Count > 0) result.Add(new AnimEditBone(name, [.. r], [.. t]));
        }
        return result.Count == 0 ? Empty : new AnimEdits([.. result]);
    }

    public KdlNode Node() => Fill(new KdlNode(NodeName) { Children = [] });

    // The same under another node, as a clip's `posed` keeps them.
    public KdlNode Fill(KdlNode node)
    {
        foreach (var bone in _bones)
        {
            var b = new KdlNode("bone", KdlValue.FromString(bone.Name)) { Children = [] };
            node.AddChild(b);
            foreach (var key in bone.Rotation)
                b.AddChild(new KdlNode("r", Number(key.Frame), Number(key.Value.X), Number(key.Value.Y), Number(key.Value.Z)));
            foreach (var key in bone.Translation)
                b.AddChild(new KdlNode("t", Number(key.Frame), Number(key.Value.X), Number(key.Value.Y), Number(key.Value.Z)));
        }
        return node;
    }

    // The section's text (lines ending in newLine), as a save writes it.
    public string Text(string newLine)
    {
        var text = new System.Text.StringBuilder();
        KdlWriter.WriteNode(text, Node(), 0);
        return newLine == "\n" ? text.ToString() : text.Replace("\n", newLine).ToString();
    }

    private static KdlValue Number(float value) => KdlValue.FromNumber(value == 0 ? 0f : value);
}

// One channel of edits as a curve (AnimEdits' header: the interpolation and why).
public sealed class AnimCurve
{
    private const float TwoPi = MathF.PI * 2f;

    // The keys, and on a loop one wrapped key either side (the last before the first, the first
    // after the last, a period away); First..Last are the real ones.
    private readonly float[] _frames;
    private readonly Vector3[] _values;         // rotation vectors (radians) or translations
    private readonly Vector3[] _tangents;       // per frame
    private readonly Quaternion[]? _rotations;  // a rotation curve's keys exactly (their Euler)
    private readonly int _first, _last;

    public int KeyCount => _last - _first + 1;
    public bool Loops { get; }

    private AnimCurve(float[] frames, Vector3[] values, Quaternion[]? rotations, int first, int last, bool loops)
    {
        _frames = frames;
        _values = values;
        _rotations = rotations;
        _first = first;
        _last = last;
        Loops = loops;
        _tangents = new Vector3[frames.Length];
        for (var i = first; i <= last; i++) _tangents[i] = Tangent(i);
        if (loops)
        {
            _tangents[0] = _tangents[last];
            _tangents[^1] = _tangents[first];
        }
    }

    // A rotation channel (keys in XYZ Euler degrees): the rotation vectors, unwrapped key to key.
    public static AnimCurve Rotation(AnimKey[] keys, float period)
    {
        var rotations = new Quaternion[keys.Length];
        var values = new Vector3[keys.Length];
        for (var i = 0; i < keys.Length; i++)
        {
            rotations[i] = Quaternion.Normalize(AnimMath.EulerXyz(keys[i].Value));
            values[i] = Log(rotations[i]);
            if (i > 0) values[i] = Unwrap(values[i], values[i - 1]);
        }
        return Make(keys, values, rotations, period);
    }

    public static AnimCurve Translation(AnimKey[] keys, float period) =>
        Make(keys, [.. keys.Select(k => k.Value)], null, period);

    private static AnimCurve Make(AnimKey[] keys, Vector3[] values, Quaternion[]? rotations, float period)
    {
        var n = keys.Length;
        var loops = period > 0 && n >= 2;
        if (!loops)
            return new AnimCurve([.. keys.Select(k => k.Frame)], values, rotations, 0, n - 1, false);
        // [last - period, keys..., first + period]: each wrapped key re-expressed near its
        // neighbour (a rotation vector a whole turn away is the same rotation).
        var frames = new float[n + 2];
        var all = new Vector3[n + 2];
        Quaternion[]? exact = rotations != null ? new Quaternion[n + 2] : null;
        frames[0] = keys[n - 1].Frame - period;
        all[0] = rotations != null ? Unwrap(values[n - 1], values[0]) : values[n - 1];
        for (var i = 0; i < n; i++)
        {
            frames[i + 1] = keys[i].Frame;
            all[i + 1] = values[i];
        }
        frames[n + 1] = keys[0].Frame + period;
        all[n + 1] = rotations != null ? Unwrap(values[0], values[n - 1]) : values[0];
        if (exact != null)
        {
            exact[0] = rotations![n - 1];
            for (var i = 0; i < n; i++) exact[i + 1] = rotations[i];
            exact[n + 1] = rotations[0];
        }
        return new AnimCurve(frames, all, exact, 1, n, true);
    }

    // Fritsch-Butland (PCHIP) per component: 0 at a component's turning point (the neighbours'
    // slopes differ in sign or one is flat) and at the ends of a curve that doesn't loop, else the
    // weighted harmonic mean of the two slopes (never more than 3x either: no overshoot).
    private Vector3 Tangent(int i)
    {
        if (i <= 0 || i >= _frames.Length - 1) return Vector3.Zero;
        var h0 = _frames[i] - _frames[i - 1];
        var h1 = _frames[i + 1] - _frames[i];
        if (!(h0 > 0) || !(h1 > 0)) return Vector3.Zero;
        var d0 = (_values[i] - _values[i - 1]) / h0;
        var d1 = (_values[i + 1] - _values[i]) / h1;
        var w1 = 2f * h1 + h0;
        var w2 = h1 + 2f * h0;
        static float Mean(float a, float b, float w1, float w2) => a * b <= 0f ? 0f : (w1 + w2) / (w1 / a + w2 / b);
        return new Vector3(Mean(d0.X, d1.X, w1, w2), Mean(d0.Y, d1.Y, w1, w2), Mean(d0.Z, d1.Z, w1, w2));
    }

    // The curve at a frame: a rotation vector (radians) or a translation.
    public Vector3 Value(float frame)
    {
        if (KeyCount <= 0) return Vector3.Zero;
        var (a, t) = Segment(frame);
        if (t <= 0f) return _values[a];
        var b = a + 1;
        var h = _frames[b] - _frames[a];
        var s2 = t * t;
        var s3 = s2 * t;
        var h00 = 2f * s3 - 3f * s2 + 1f;
        var h10 = s3 - 2f * s2 + t;
        var h01 = -2f * s3 + 3f * s2;
        var h11 = s3 - s2;
        return h00 * _values[a] + h10 * h * _tangents[a] + h01 * _values[b] + h11 * h * _tangents[b];
    }

    // A rotation curve's rotation at a frame (on a key: the key's own rotation, exactly).
    public Quaternion RotationAt(float frame)
    {
        if (KeyCount <= 0) return Quaternion.Identity;
        var (a, t) = Segment(frame);
        if (t <= 0f && _rotations != null) return _rotations[a];
        return Exp(Value(frame));
    }

    // The span a frame is in: its first key and how far along (0: on that key).
    private (int Key, float T) Segment(float frame)
    {
        if (!Loops || KeyCount < 2)
        {
            if (frame <= _frames[_first] || KeyCount == 1) return (_first, 0f);
            if (frame >= _frames[_last]) return (_last, 0f);
        }
        else
        {
            // Before the first key: the wrap from the last; after the last: the wrap to the first.
            if (frame < _frames[_first]) return Along(0, frame);
            if (frame > _frames[_last]) return Along(_last, frame);
        }
        int lo = _first, hi = _last;
        while (hi - lo > 1)
        {
            var mid = (lo + hi) / 2;
            if (_frames[mid] <= frame) lo = mid; else hi = mid;
        }
        if (_frames[hi] == frame) return (hi, 0f);
        return Along(lo, frame);
    }

    private (int Key, float T) Along(int a, float frame)
    {
        var span = _frames[a + 1] - _frames[a];
        if (!(span > 0)) return (a + 1, 0f);
        var t = Math.Clamp((frame - _frames[a]) / span, 0f, 1f);
        return t >= 1f ? (a + 1, 0f) : (a, t);
    }

    // ---- rotation vectors ----

    // The rotation vector of a rotation (axis * angle, radians, the angle 0..pi).
    public static Vector3 Log(Quaternion q)
    {
        double w = q.W, x = q.X, y = q.Y, z = q.Z;
        if (w < 0) { w = -w; x = -x; y = -y; z = -z; }
        var s = Math.Sqrt(x * x + y * y + z * z);
        if (s < 1e-12) return new Vector3((float)(2 * x), (float)(2 * y), (float)(2 * z));
        var angle = 2.0 * Math.Atan2(s, w);
        var k = angle / s;
        return new Vector3((float)(x * k), (float)(y * k), (float)(z * k));
    }

    public static Quaternion Exp(Vector3 r)
    {
        double x = r.X, y = r.Y, z = r.Z;
        var angle = Math.Sqrt(x * x + y * y + z * z);
        if (angle < 1e-12) return Quaternion.Normalize(new Quaternion((float)(x * 0.5), (float)(y * 0.5), (float)(z * 0.5), 1f));
        var k = Math.Sin(angle * 0.5) / angle;
        return new Quaternion((float)(x * k), (float)(y * k), (float)(z * k), (float)Math.Cos(angle * 0.5));
    }

    // The same rotation as r expressed nearest `near`: r plus whole turns about its axis.
    public static Vector3 Unwrap(Vector3 r, Vector3 near)
    {
        var length = r.Length();
        Vector3 axis;
        if (length > 1e-6f) axis = r / length;
        else if (near.Length() > MathF.PI) axis = Vector3.Normalize(near);
        else return r;
        var turns = MathF.Round(Vector3.Dot(near - r, axis) / TwoPi);
        return turns == 0f ? r : r + axis * (turns * TwoPi);
    }
}
