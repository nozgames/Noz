//
//  `clip fix`: a clip's fault fixed in its .anim, in place (README "Fixing a clip"). Each fix does
//  only what it names, on the file as it is: the bones it changes get new keys, every other line
//  of the file (the header, the markers, the other bones, the edits) stays byte for byte. Then
//  the clip is scored as before (`rig score`'s rows on that clip alone) and the file is put back
//  when a row got worse (unless --force) or none got better.
//
//    smooth    the named bones' rotations and offsets low-passed over a frame range (the ends held):
//              a jerk, a facet flicker from the motion.
//    untwist   a limb's roll shared over its joints (by Share), frame by frame, without moving a bone:
//              a joint turned about its own length and its child turned back by as much, so every
//              bone's place and facing in the world stay what they were and only the skin's twist
//              is shared out (each joint's roll against the bone above, as `rig twist` reads it).
//    plant     a foot pinned while it stands: the slide `rig feet` measures in each contact taken
//              off the foot and the sole lifted out of the ground where it sinks (the leg bent to put
//              the ankle there, the foot kept facing as it was), eased in over 0.1 s before it lands
//              and back out after it lifts.
//

using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using MeshConvert.Rig;

namespace MeshConvert.AutoRig;

public sealed class ClipFixRun
{
    public string Op = "", Clip = "", Anim = "";
    public List<int> Bones = [];
    public int FirstFrame, LastFrame;
    public List<string> Notes = [];
    public float MovedMm;                       // the most a changed bone's head is off the pose asked, after the keys were written
}

public static class ClipFix
{
    public const float RampSeconds = 0.1f;

    // The clip's file and its playback, refusing what cannot be fixed in place.
    public static (string Anim, ClipPlayback Play) Open(Rigged rig, string clip)
    {
        var file = ClipPlayback.Resolve(rig.Path, clip);
        if (!File.Exists(file.Path)) throw new ArgumentException($"no clip {clip} for {Path.GetFileName(rig.Path)} ({file.Path})");
        if (file.Layer != null) throw new ArgumentException($"{clip} is a layer over its parent's clip: fix the parent's clip ({file.Path}), or the layer's edits by hand");
        var text = File.ReadAllText(file.Path).Replace("\r\n", "\n");
        if (text.Split('\n').FirstOrDefault(l => l.StartsWith("anim ", StringComparison.Ordinal))?.Contains("additive=", StringComparison.Ordinal) == true)
            throw new ArgumentException($"{clip} is additive (offsets over another clip): fix it in the mesh editor");
        return (file.Path, ClipPlayback.Load(rig, file));
    }

    // Each frame's local matrices (local * parent world = world), from the clip as the game plays it.
    public static Matrix4x4[][] Locals(Rigged rig, ClipPlayback play)
    {
        var n = rig.Bones.Count;
        var locals = new Matrix4x4[play.Frames][];
        for (var f = 0; f < play.Frames; f++)
        {
            locals[f] = new Matrix4x4[n];
            for (var j = 0; j < n; j++)
            {
                var p = rig.Bones[j].ParentIndex;
                locals[f][j] = p >= 0 && Matrix4x4.Invert(play.World[f][p], out var inverse) ? play.World[f][j] * inverse : play.World[f][j];
            }
        }
        return locals;
    }

    public static Matrix4x4[] World(Rigged rig, Matrix4x4[] local)
    {
        var world = new Matrix4x4[local.Length];
        for (var j = 0; j < local.Length; j++)
        {
            var p = rig.Bones[j].ParentIndex;
            if (p >= j) throw new InvalidOperationException($"bone {rig.Bones[j].Name} comes before its parent");
            world[j] = p >= 0 ? local[j] * world[p] : local[j];
        }
        return world;
    }

    // A bone's roll against its parent (rig twist's): the twist about its own length of its local against its rest.
    public static float Roll(Rigged rig, Matrix4x4 local, int bone)
    {
        if (!Matrix4x4.Invert(rig.Bones[bone].RestLocal, out var restInverse)) return 0;
        return Matrix4x4.Decompose(local * restInverse, out _, out var q, out _) ? ScoreClips.Roll(Quaternion.Normalize(q)) : 0;
    }

    // 0 outside the range, 1 inside it, eased over the ramp at each end (none at the clip's own ends).
    private static float Weight(int f, int first, int last, int frames, int ramp)
    {
        if (f < first - ramp || f > last + ramp) return 0;
        float S(float x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); }
        if (f < first) return first == 0 ? 1 : S((f - (first - ramp)) / (float)ramp);
        if (f > last) return last == frames - 1 ? 1 : S(((last + ramp) - f) / (float)ramp);
        return 1;
    }

    // ---- smooth ----

    public static void Smooth(Rigged rig, Matrix4x4[][] locals, IReadOnlyList<int> bones, int first, int last, int passes)
    {
        var frames = locals.Length;
        foreach (var j in bones)
        {
            var poses = locals.Select(l => Pose.Of(l[j])).ToArray();
            var q = poses.Select(p => p.R).ToArray();
            for (var f = 1; f < frames; f++) if (Quaternion.Dot(q[f - 1], q[f]) < 0) q[f] = Quaternion.Negate(q[f]);
            var t = poses.Select(p => p.T).ToArray();
            for (var pass = 0; pass < passes; pass++)
            {
                var q2 = (Quaternion[])q.Clone();
                var t2 = (Vector3[])t.Clone();
                for (var f = Math.Max(1, first + 1); f <= Math.Min(frames - 2, last - 1); f++)
                {
                    var sum = new Quaternion(q[f - 1].X + 2 * q[f].X + q[f + 1].X, q[f - 1].Y + 2 * q[f].Y + q[f + 1].Y, q[f - 1].Z + 2 * q[f].Z + q[f + 1].Z, q[f - 1].W + 2 * q[f].W + q[f + 1].W);
                    q2[f] = Quaternion.Normalize(sum);
                    t2[f] = (t[f - 1] + 2 * t[f] + t[f + 1]) / 4;
                }
                (q, t) = (q2, t2);
            }
            for (var f = first; f <= last; f++)
                locals[f][j] = Matrix4x4.CreateScale(poses[f].S) * Matrix4x4.CreateFromQuaternion(q[f]) * Matrix4x4.CreateTranslation(t[f]);
        }
    }

    // ---- untwist ----

    // The chain's roll shared evenly: each joint but the last turned about its own length so its
    // roll is the chain's mean, its children turned back by as much (their world unchanged).
    // Returns the bones whose locals changed (the chain but its last, and their children).
    public static HashSet<int> Untwist(Rigged rig, Matrix4x4[][] locals, IReadOnlyList<int> chain, int first, int last, int ramp)
    {
        var changed = new HashSet<int>();
        var frames = locals.Length;
        var children = Enumerable.Range(0, rig.Bones.Count).GroupBy(j => rig.Bones[j].ParentIndex).ToDictionary(g => g.Key, g => g.ToArray());
        for (var f = 0; f < frames; f++)
        {
            var w = Weight(f, first, last, frames, ramp);
            if (w <= 0) continue;
            var total = chain.Sum(j => Roll(rig, locals[f][j], j));
            var shares = chain.Select(j => Share(rig.Short[j])).ToArray();
            var sum = shares.Sum();
            for (var i = 0; i + 1 < chain.Count; i++)
            {
                var j = chain[i];
                var m = w * (total * shares[i] / sum - Roll(rig, locals[f][j], j)) * MathF.PI / 180;
                if (MathF.Abs(m) < 1e-5f) continue;
                locals[f][j] = Matrix4x4.CreateRotationY(m) * locals[f][j];
                changed.Add(j);
                foreach (var c in children.GetValueOrDefault(j) ?? [])
                {
                    locals[f][c] *= Matrix4x4.CreateRotationY(-m);
                    changed.Add(c);
                }
            }
        }
        return changed;
    }

    // How much of a chain's roll a joint is given: the upper arm and the forearm roll (pronation), the
    // wrist half as much; the thigh rolls, the knee and the ankle little (README "Fixing a clip").
    public static float Share(string joint) => (joint.StartsWith("Left") ? joint[4..] : joint.StartsWith("Right") ? joint[5..] : joint) switch
    {
        "Hand" => 0.5f,
        "Leg" or "Foot" => 0.3f,
        _ => 1f,
    };

    // A chain by `rig twist`'s name (arm_l, leg_r, spine, neck; also "left arm") without the
    // shoulder (its roll turns the chest's skin) and the toes, its last joint the one whose facing
    // is kept; or the bones named (RightArm,RightForeArm,RightHand).
    public static List<int> Chain(Rigged rig, string name)
    {
        var words = name.ToLowerInvariant().Split([' ', '_', '-'], StringSplitOptions.RemoveEmptyEntries);
        var side = words.Any(w => w is "left" or "l") ? "l" : words.Any(w => w is "right" or "r") ? "r" : null;
        var limb = words.Contains("arm") ? "arm" : words.Contains("leg") ? "leg" : words.Contains("spine") ? "spine" : words.Contains("neck") ? "neck" : null;
        var key = limb is "arm" or "leg" && side != null ? $"{limb}_{side}" : limb is "spine" or "neck" ? limb : null;
        if (key == null) return name.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(rig.Need).ToList();
        var joints = TwistScan.ChainNames.First(c => c.Name == key).Joints.Where(j => !j.EndsWith("Shoulder") && !j.EndsWith("ToeBase"));
        var chain = new List<int>();
        foreach (var b in joints.Select(rig.Find).Where(b => b >= 0))
        {
            // A joint whose length is not along the one above (the foot off the shin) takes no roll
            // from it: turning the shin about its length swings the foot. The chain stops there.
            if (chain.Count > 0 && Vector3.Dot(Along(rig, chain[^1]), Along(rig, b)) < MathF.Cos(25 * MathF.PI / 180)) break;
            chain.Add(b);
        }
        if (chain.Count < 2) throw new ArgumentException($"--chain {name}: {Path.GetFileName(rig.Path)} has {chain.Count} of its joints");
        return chain;
    }

    private static Vector3 Along(Rigged rig, int bone) => Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitY, rig.Bones[bone].Model));

    // ---- plant ----

    // Each standing contact of the side's foot (all, or those over the warning) pinned: per frame
    // the sole's drift from where it stood (as rig feet measures it: carried by the belt and the
    // turn) taken off the ankle, the leg bent to reach it (its knee kept in its plane), the foot
    // kept facing as it was; the offset eased back after it lifts. Returns the bones changed.
    public static HashSet<int> Plant(Rigged rig, string clip, ClipPlayback play, Matrix4x4[][] locals, float scale, string sides, bool all, List<string> notes)
    {
        var changed = new HashSet<int>();
        var soles = FootScan.Soles(rig);
        var belt = Vector3.Zero;
        var round = Matrix4x4.Identity;
        var contacts = FootScan.Contacts(rig, clip, play, scale, soles, null, ClipTurns.Of(rig.Path, clip), (b, r) => (belt, round) = (b, r));
        var h = rig.Mesh.H;
        var ground = soles.Values.SelectMany(v => v).Min(v => rig.Mesh.P[v].Y);
        var touch = FootLimits.Touch * h;
        var frames = play.Frames;
        var ramp = Math.Max(1, (int)MathF.Round(RampSeconds * (float)(play.Anim.Fps > 0 ? play.Anim.Fps : 24)));
        var loops = play.Anim.Loop == true;
        foreach (var side in sides == "both" ? new[] { "left", "right" } : [sides])
        {
            if (!soles.TryGetValue(side, out var sole)) { notes.Add($"no {side} sole"); continue; }
            var cap = char.ToUpperInvariant(side[0]) + side[1..];
            int up = rig.Find(cap + "UpLeg"), knee = rig.Find(cap + "Leg"), foot = rig.Find(cap + "Foot");
            if (up < 0 || knee < 0 || foot < 0) { notes.Add($"no {cap}UpLeg, {cap}Leg and {cap}Foot"); continue; }
            var mine = contacts.Where(c => c.Side == side).OrderBy(c => c.Down).ToList();
            var offset = new Vector3[frames];
            var set = new bool[frames];
            // A looping clip's contact that runs into its last frame goes on from frame 0 (the same pose).
            var wrap = loops ? mine.FirstOrDefault(c => c.Up == frames - 1) : null;
            var head = wrap != null ? mine.FirstOrDefault(c => c.Down == 0) : null;
            foreach (var c in mine)
            {
                if (c == head) continue;
                if (!all && c.Level == "pass" && !(c == wrap && head != null && head.Level != "pass")) continue;
                var drift = Vector3.Zero;
                void Walk(int from, int to)
                {
                    for (var f = from; f <= to; f++)
                    {
                        // Its drift taken off, and lifted out of the ground where the sole sinks.
                        var low = sole.Min(v => play.Skin(f).P[v].Y);
                        offset[f] = -drift + new Vector3(0, MathF.Max(0, ground - low), 0);
                        set[f] = true;
                        if (f < to) drift += Step(play, sole, ground, touch, f, belt, round);
                    }
                }
                Walk(c.Down, c.Up);
                var end = c.Up;
                if (c == wrap && head != null)
                {
                    Walk(0, head.Up);
                    end = head.Up;
                    notes.Add($"{side} {c.Where} goes on into {head.Where} (the loop)");
                }
                // Eased back to nothing after it lifts, until the next contact of this foot, and in
                // from nothing before it lands (a lift at touch-down), after the one before.
                var next = mine.Where(x => x.Down > end).Select(x => x.Down).DefaultIfEmpty(frames).Min();
                for (var k = 1; k <= ramp && end + k < next && end + k < frames; k++)
                {
                    var s = k / (float)(ramp + 1);
                    offset[end + k] = offset[end] * (1 - s * s * (3 - 2 * s));
                    set[end + k] = true;
                }
                var start = c.Down;
                var previous = mine.Where(x => x.Up < start).Select(x => x.Up).DefaultIfEmpty(-1).Max();
                for (var k = 1; k <= ramp && start - k > previous && start - k >= 0; k++)
                {
                    if (set[start - k]) break;
                    var s = k / (float)(ramp + 1);
                    offset[start - k] = offset[start] * (1 - s * s * (3 - 2 * s));
                    set[start - k] = true;
                }
            }
            for (var f = 0; f < frames; f++)
            {
                if (!set[f] || offset[f].LengthSquared() < 1e-12f) continue;
                if (Reach(rig, locals[f], up, knee, foot, offset[f]) is { } note) notes.Add($"{side} frame {f}: {note}");
                changed.Add(up);
                changed.Add(knee);
                changed.Add(foot);
            }
        }
        return changed;
    }

    // The drift of the sole's standing vertices from frame f to f + 1, against the ground's carry.
    private static Vector3 Step(ClipPlayback play, int[] sole, float ground, float touch, int f, Vector3 belt, Matrix4x4 round)
    {
        var a = play.Skin(f).P;
        var b = play.Skin(f + 1).P;
        Vector3 sa = Vector3.Zero, sb = Vector3.Zero;
        var n = 0;
        foreach (var v in sole)
        {
            if (a[v].Y - ground > touch || b[v].Y - ground > touch) continue;
            sa += new Vector3(a[v].X, 0, a[v].Z);
            sb += new Vector3(b[v].X, 0, b[v].Z);
            n++;
        }
        if (n == 0) return Vector3.Zero;
        var step = sb / n - Vector3.Transform(sa / n, round) - belt;
        return new Vector3(step.X, 0, step.Z);
    }

    // The ankle moved by `by`: the thigh and the shin turned (the knee kept in their plane), the foot
    // kept facing as it was. A note when it could not reach.
    private static string? Reach(Rigged rig, Matrix4x4[] local, int up, int knee, int foot, Vector3 by)
    {
        var world = World(rig, local);
        var hip = world[up].Translation;
        var k = world[knee].Translation;
        var a = world[foot].Translation;
        var l1 = (k - hip).Length();
        var l2 = (a - k).Length();
        var want = a + by;
        var reach = want - hip;
        var d = reach.Length();
        string? note = null;
        var most = l1 + l2 - 1e-4f;
        var least = MathF.Abs(l1 - l2) + 1e-4f;
        if (d > most || d < least)
        {
            note = $"the ankle reaches {Math.Clamp(d, least, most) * 100:0.0} of {d * 100:0.0} cm from the hip";
            d = Math.Clamp(d, least, most);
        }
        var dir = Vector3.Normalize(reach);
        var bend = (k - hip) - dir * Vector3.Dot(k - hip, dir);
        if (bend.LengthSquared() < 1e-10f)
        {
            var side = Vector3.Cross(dir, Vector3.UnitY);
            bend = Vector3.Cross(side.LengthSquared() > 1e-8f ? side : Vector3.UnitX, dir);
        }
        bend = Vector3.Normalize(bend);
        var along = (l1 * l1 - l2 * l2 + d * d) / (2 * d);
        var k2 = hip + dir * along + bend * MathF.Sqrt(MathF.Max(0, l1 * l1 - along * along));
        var a2 = hip + dir * d;

        var thigh = About(hip, Turn(k - hip, k2 - hip));
        var upWorld = world[up] * thigh;
        var kneeMoved = world[knee] * thigh;
        var ankleMoved = Vector3.Transform(a, thigh);
        var kneeWorld = kneeMoved * About(k2, Turn(ankleMoved - k2, a2 - k2));
        var footWorld = world[foot];
        footWorld.Translation = a2;

        var parent = rig.Bones[up].ParentIndex;
        local[up] = parent >= 0 && Matrix4x4.Invert(world[parent], out var pi) ? upWorld * pi : upWorld;
        local[knee] = Matrix4x4.Invert(upWorld, out var ui) ? kneeWorld * ui : local[knee];
        local[foot] = Matrix4x4.Invert(kneeWorld, out var ki) ? footWorld * ki : local[foot];
        return note;
    }

    private static Matrix4x4 Turn(Vector3 from, Vector3 to)
    {
        var u = Vector3.Normalize(from);
        var v = Vector3.Normalize(to);
        var axis = Vector3.Cross(u, v);
        var dot = Math.Clamp(Vector3.Dot(u, v), -1f, 1f);
        if (axis.LengthSquared() < 1e-12f) return Matrix4x4.Identity;
        return Matrix4x4.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.Acos(dot));
    }

    private static Matrix4x4 About(Vector3 point, Matrix4x4 rotation) => Matrix4x4.CreateTranslation(-point) * rotation * Matrix4x4.CreateTranslation(point);

    // ---- writing ----

    // The .anim with the changed bones' keys made from their new locals (reduced as `clip` writes
    // keys: no joint head or tail more than RigMath.MaxError off) and every other line as it was.
    // A clip with `edits` (the mesh editor's offsets over its keys, AnimEdits: final = offset * base,
    // whatever the keys) gets the keys that come out at the pose asked once its edits are applied:
    // per frame the edits' offset (as played against the keys alone) taken off; the edits stay.
    public static string Write(string text, Rigged rig, ClipPlayback play, Matrix4x4[][] locals, IReadOnlyCollection<int> changed)
    {
        text = text.Replace("\r\n", "\n");
        var bones = rig.Bones;
        var n = bones.Count;
        var frames = locals.Length;
        var fps = play.Anim.Fps > 0 ? play.Anim.Fps : 24;
        var empty = new BoneKeys();
        var old = bones.Select(b => play.Anim.Bones.GetValueOrDefault(b.Name) ?? empty).ToArray();
        var played = RigMath.ExistingEdits(text).Trim().Length > 0 ? Locals(rig, play) : null;
        var samples = new BasisSample[n][];
        for (var j = 0; j < n; j++)
        {
            samples[j] = new BasisSample[frames];
            for (var f = 0; f < frames; f++)
            {
                if (changed.Contains(j))
                {
                    var want = locals[f][j];
                    if (played != null && Matrix4x4.Invert(RigMath.BasisFromKeys(old[j], f) * bones[j].RestLocal, out var keysInverse)
                        && Matrix4x4.Invert(played[f][j] * keysInverse, out var offsetInverse))
                        want = offsetInverse * want;
                    samples[j][f] = RigMath.Basis(bones[j], Pose.Of(want));
                }
                else
                {
                    var p = Pose.Of(RigMath.BasisFromKeys(old[j], f));
                    samples[j][f] = new BasisSample(p.T, p.R, (p.S.X + p.S.Y + p.S.Z) / 3);
                }
            }
        }
        BoneKeys[] Merge(BoneKeys[] built) => Enumerable.Range(0, n).Select(j => changed.Contains(j) ? built[j] : old[j]).ToArray();
        var tolerance = RigMath.MaxError / 2;
        BoneKeys[]? keys = null;
        for (var tries = 0; tries < 8; tries++, tolerance /= 2)
        {
            var candidate = Merge(RigMath.BuildKeys(samples, bones, tolerance, false));
            if (RigMath.ClipError(bones, samples, candidate, frames - 1, fps).Error <= RigMath.MaxError) { keys = candidate; break; }
        }
        keys ??= Merge(RigMath.BuildKeys(samples, bones, 0, true));

        // Each changed bone's block as `clip` writes one, put where its old block was (a bone that
        // had none: after the last bone), every other span of the file left as it is.
        string Block(int j)
        {
            var only = Enumerable.Range(0, n).Select(i => i == j ? keys[j] : empty).ToArray();
            var whole = RigMath.AnimText(only, bones, frames - 1, fps, 0, [], null, "");
            var span = RigMath.TopLevelSpans(whole).FirstOrDefault(s => s.Name == "bone");
            return span.Name == null ? "" : whole[span.Start..span.End];
        }
        var spans = RigMath.TopLevelSpans(text);
        var byBone = new Dictionary<string, (int Start, int End)>(StringComparer.Ordinal);
        foreach (var (name, start, end) in spans)
            if (name == "bone" && BoneName(text[start..end]) is { } bone) byBone[bone] = (start, end);
        var replace = new List<(int Start, int End, string With)>();
        var insertAt = spans.Where(s => s.Name == "bone").Select(s => s.End).DefaultIfEmpty(spans.Where(s => s.Name is "anim" or "markers" or "version").Select(s => s.End).DefaultIfEmpty(text.Length).Max()).Max();
        var added = new StringBuilder();
        foreach (var j in changed.OrderBy(j => j))
        {
            if (byBone.TryGetValue(bones[j].Name, out var at)) replace.Add((at.Start, at.End, Block(j)));
            else added.Append(Block(j));
        }
        if (added.Length > 0) replace.Add((insertAt, insertAt, added.ToString()));
        var sb = new StringBuilder();
        var pos = 0;
        foreach (var (start, end, with) in replace.OrderBy(r => r.Start))
        {
            sb.Append(text, pos, start - pos).Append(with);
            pos = end;
        }
        sb.Append(text, pos, text.Length - pos);
        return sb.ToString();
    }

    private static string? BoneName(string block)
    {
        var line = block.Split('\n')[0].Trim();
        if (!line.StartsWith("bone ", StringComparison.Ordinal)) return null;
        var rest = line[5..].TrimStart();
        if (rest.StartsWith('"'))
        {
            var close = rest.IndexOf('"', 1);
            return close > 0 ? rest[1..close] : null;
        }
        var stop = rest.IndexOfAny([' ', '{', '\t']);
        return stop > 0 ? rest[..stop] : rest;
    }

    // After a write: the most a changed bone's head and tail is off the pose asked for (mm).
    public static float Off(Rigged rig, ClipPlayback written, Matrix4x4[][] locals, IReadOnlyCollection<int> changed)
    {
        var worst = 0f;
        for (var f = 0; f < Math.Min(written.Frames, locals.Length); f++)
        {
            var want = World(rig, locals[f]);
            foreach (var j in changed)
            {
                var tail = new Vector3(0, rig.Bones[j].Length, 0);
                worst = MathF.Max(worst, (want[j].Translation - written.World[f][j].Translation).Length());
                worst = MathF.Max(worst, (Vector3.Transform(tail, want[j]) - Vector3.Transform(tail, written.World[f][j])).Length());
            }
        }
        return worst * 1000;
    }
}
