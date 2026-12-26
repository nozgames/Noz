//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What a person does, measured from recorded clips: a folder the game names (it and what is measured stay on this PC),
//
//      [recorded]                      in art.cfg, or in .noz/art.cfg for this PC alone
//      folder = D:/clips/people        .fbx and .glb clips of persons
//      grade = good                    which of its index.csv, where that has the column (Library.cs); any: all
//
//  Every joint is read as `pose check` reads it (MeshConvert Joints/PoseScan), thirty times a second, both sides alike. Each joint by
//  itself goes nearly anywhere somewhere in a hundred clips, so what is asked is what belongs together, two angles at a time (Pairs): the
//  collar bone with the raise of the arm, the forearm's turn with the elbow's bend, the wrist with the forearm. How far a pose is from
//  people is how many degrees it is from the nearest of all recorded ones there.
//
//  How far is too far the recordings say themselves: each is held against all the others, and what 97 of 100 of them keep to, and half as much again,
//  is no fault (Limits), nor is less than Looks and Fails. It has to last for Lasts: a fall goes through odd places, a pose stays there. What goes round and
//  walks or runs is held against the recorded gaits as well: an arm that a fall has is not one of a run.
//
//  Measured once for a build of the tool, and kept beside what else was worked out (OnDisk).
//

using System.Numerics;
using System.Runtime.InteropServices;
using MeshConvert.Hands;
using MeshConvert.Joints;
using MeshConvert.Rig;

namespace NoZ.Art;

public sealed class People
{
    public const float Rate = 30f, Lasts = 0.15f;           // frames and seconds
    public const float Looks = 15f, Fails = 20f;            // degrees from the nearest recorded one
    private const float Near = 8f;                          // so near it is a recorded one
    private const int Version = 1;

    // The angles, by their places in a row. Those from ArmOut on are a way, in degrees of a ball's surface.
    private static readonly (string Place, string Angle, bool Sided, bool Round, string More, string Less)[] Angles =
    [
        ("collar", "up", false, false, "the shoulder shrugged up {0}", "the shoulder pulled down {0}"), ("collar", "forward", false, false, "the shoulder rolled forward {0}", "the shoulder pulled back {0}"),
        ("shoulder", "raise", false, false, "the upper arm raised {0}", ""), ("shoulder", "roll", false, true, "the upper arm rolled inward {0}", "the upper arm rolled outward {0}"),
        ("elbow", "bend", false, false, "the elbow bent {0}", ""), ("elbow", "side", false, false, "the forearm {0} off the plane the upper arm's front faces", ""),
        ("forearm", "turn", false, true, "the forearm turned palm up {0}", "the forearm turned palm down {0}"),
        ("wrist", "bend", false, false, "the wrist bent toward the palm {0}", "the wrist bent back {0}"), ("wrist", "side", false, false, "the wrist bent toward the thumb {0}", "the wrist bent toward the little finger {0}"),
        ("hip", "forward", false, false, "the thigh raised forward {0}", "the thigh {0} behind the body"), ("hip", "out", false, false, "the thigh {0} out to the side", "the thigh {0} across under the body"),
        ("hip", "roll", false, true, "the thigh rolled inward {0}", "the thigh rolled outward {0}"),
        ("knee", "bend", false, false, "the knee bent {0}", ""), ("knee", "way", false, true, "the knee pointing inward {0}", "the knee pointing outward {0}"), ("knee", "foot", false, false, "the foot turned out {0} against the knee", "the foot turned in {0} against the knee"),
        ("ankle", "up", false, false, "the foot bent up {0}", "the foot pointed down {0}"),
        ("spine", "forward", false, false, "the chest bent forward {0}", "the chest bent back {0}"), ("spine", "side", true, false, "the chest bent {0} to this side", "the chest bent {0} to the other side"), ("spine", "turn", true, false, "the chest turned {0} to this side", "the chest turned {0} to the other side"),
        ("neck", "forward", false, false, "the head bent forward {0}", "the head bent back {0}"), ("neck", "turn", true, false, "the head turned {0} to this side", "the head turned {0} to the other side"),
        ("arm", "out", false, false, "", ""), ("arm", "up", false, false, "", ""), ("arm", "ahead", false, false, "", ""),
    ];
    public const int CollarUp = 0, CollarAhead = 1, Raise = 2, Roll = 3, Elbow = 4, Aside = 5, Turn = 6, WristBend = 7, WristSide = 8, Thigh = 9, ThighOut = 10, ThighRoll = 11, Knee = 12, KneeWay = 13, FootWay = 14, Ankle = 15,
        Bow = 16, Lean = 17, Twist = 18, Nod = 19, Look = 20, ArmOut = 21;
    private const int Wide = 24;
    public const int Upper = ArmOut;                         // the upper arm's way, that says all by itself

    // Limb: whose fault it is, and what is looked for in the recordings as the nearest. Sure: the two belong together, and beyond every recording it is broken;
    // of the others it may be a motion nobody recorded. Gait: asked of a walk or a run beside the recorded ones. The first angle is the one to be turned.
    public sealed record Pair(string Limb, string Place, int[] Of, bool Sure = false, bool Gait = false);

    public static readonly Pair[] Pairs =
    [
        new("arm", "collar", [CollarUp, CollarAhead], Sure: true), new("arm", "collar", [CollarUp, Raise], Sure: true), new("arm", "collar", [CollarAhead, Raise], Sure: true),
        new("arm", "shoulder", [ArmOut, ArmOut + 1, ArmOut + 2], Gait: true), new("arm", "shoulder", [Roll, Raise]), new("arm", "shoulder", [Roll, Elbow], Gait: true),
        new("arm", "elbow", [Aside, Elbow]),
        new("arm", "forearm", [Turn, Elbow], Sure: true, Gait: true), new("arm", "forearm", [Turn, Roll], Sure: true, Gait: true),
        new("arm", "wrist", [WristBend, Turn], Sure: true, Gait: true), new("arm", "wrist", [WristSide, Turn], Sure: true, Gait: true), new("arm", "wrist", [WristBend, WristSide], Sure: true),
        new("leg", "hip", [Thigh, Knee], Sure: true), new("leg", "hip", [Thigh, Bow], Sure: true), new("leg", "hip", [ThighOut, Thigh]), new("leg", "hip", [ThighRoll, Thigh]),
        new("leg", "knee", [KneeWay, Knee]), new("leg", "knee", [FootWay, Knee]), new("leg", "ankle", [Ankle, Knee]),
        new("trunk", "spine", [Twist, Lean]), new("trunk", "spine", [Bow, Lean]), new("trunk", "neck", [Look, Twist]), new("trunk", "neck", [Nod, Bow]),
    ];

    // The limits of PoseLimits that are only for what is usual, and what is asked here instead of them.
    public static readonly HashSet<string> Covered = ["neck.forward", "neck.back", "neck.turn", "spine.forward", "spine.back", "spine.side", "spine.turn", "collar.up", "collar.down", "collar.forward", "collar.back",
        "shoulder.back", "shoulder.across", "shoulder.inward", "shoulder.outward", "shoulder.overhead", "elbow.bend", "elbow.side", "forearm.up", "forearm.down", "wrist.bend", "wrist.back", "wrist.thumb", "wrist.little", "wrist.both", "wrist.fold",
        "hip.forward", "hip.back", "hip.out", "hip.in", "hip.inward", "hip.outward", "knee.bend", "knee.side", "knee.in", "knee.out", "knee.foot", "ankle.up", "ankle.down"];

    public static readonly string[] Limbs = ["arm", "leg", "trunk"];

    private sealed record Clip(string Name, bool Gait, float[][] Left, float[][] Right)
    {
        public float[][] Of(int side) => side == 0 ? Left : Right;
    }

    // One pair's places, those of a clip one after the other.
    private sealed class Cloud(float[] at, int[] clip, int wide)
    {
        public readonly float[] At = at;
        public readonly int[] Clip = clip;
        public readonly int Wide = wide;
    }

    private readonly Clip[] _clips;
    private readonly Cloud[] _all, _gaits;
    private readonly float[] _far, _farGait;                // [pair] what 97 of 100 recordings are from all the others at most

    public int Count => _clips.Length;
    public int Gaits { get; }

    private People(Clip[] clips, float[]? far)
    {
        _clips = clips;
        Gaits = clips.Count(c => c.Gait);
        _all = [.. Pairs.Select(p => CloudOf(p, _ => true))];
        _gaits = [.. Pairs.Select(p => CloudOf(p, c => p.Gait && c.Gait))];
        if (far?.Length == 2 * Pairs.Length) { (_far, _farGait) = (far[..Pairs.Length], far[Pairs.Length..]); return; }
        (_far, _farGait) = (new float[Pairs.Length], new float[Pairs.Length]);
        Parallel.For(0, 2 * Pairs.Length, i =>
        {
            var (pair, gait) = (i % Pairs.Length, i >= Pairs.Length);
            if (gait && !Pairs[pair].Gait) return;
            var each = Enumerable.Range(0, clips.Length).Where(c => !gait || clips[c].Gait).Select(c => Enumerable.Range(0, 2).Max(s => Held(Off(pair, clips[c].Of(s), gait, c)).Off)).Order().ToArray();
            if (each.Length > 1) (gait ? _farGait : _far)[pair] = each[(int)(0.97f * (each.Length - 1))];
        });
    }

    // How far from the nearest recorded one is one to look at, and a fault.
    public (float Looks, float Fails) Limits(int pair, bool gait) => (gait ? _farGait : _far)[pair] is var far ? (MathF.Max(Looks, 1.5f * far), MathF.Max(Fails, 2f * far)) : default;

    // ---- the folder ----

    // The game's people; null, and why: nobody said where they are, or they are not on this PC.
    public static People? Of(Game game, out string why)
    {
        var library = new Library(game);
        var (folder, grade) = library.Recorded;
        why = folder.Length == 0 ? $"no folder of recorded clips is named (art.cfg [recorded] folder = {(library.Folders is [var one, ..] ? one.Replace('\\', '/') : "D:/clips/people")})" : !Directory.Exists(folder) ? $"the folder of recorded clips, {folder}, is not on this PC (art.cfg [recorded])" : "";
        if (why.Length > 0) return null;
        var files = library.In(folder).Where(c => grade == "any" || c.Grade.Length == 0 || c.Grade.Equals(grade, StringComparison.OrdinalIgnoreCase)).ToArray();
        var key = new KeyOf().Add(Version);
        foreach (var file in files) key.Add(MeshConvert.FileMark.Of(file.Path));
        var sum = key.Done;
        var its = Kept.Get("people", sum, () => Read(files, sum), p => p._clips.Sum(c => 2L * c.Left.Length * (Wide * 4 + 24)) + p._all.Sum(a => a.At.Length * 8L));
        if (its.Count < 8) why = $"{its.Count} clips of persons in {folder} are too few to say what people do";
        return why.Length > 0 ? null : its;
    }

    private static People Read(LibraryClip[] files, UInt128 key)
    {
        var known = OnDisk.Read("people", key).ToDictionary(k => k.Key, k => k.Value);
        if (known.Count == files.Length + 1)
            return new People([.. files.Select((f, i) => Unpacked(f.Name, known[(UInt128)i])).OfType<Clip>()], MemoryMarshal.Cast<int, float>(known[(UInt128)files.Length]).ToArray());
        var clips = Parallel.Select(files, f =>
        {
            // Another's file can be broken in any way, or an animal's.
            try { return Measured(f.Name, SourceClip.Load(f.Path)); }
            catch (Exception e) when (e is not OutOfMemoryException) { return null; }
        }, most: Math.Clamp(Environment.ProcessorCount / 4, 1, 8));
        var its = new People([.. clips.OfType<Clip>()], null);
        OnDisk.Write("people", key, [.. clips.Select((c, i) => new KeyValuePair<UInt128, int[]>((UInt128)i, Packed(c))), new((UInt128)files.Length, MemoryMarshal.Cast<float, int>([.. its._far, .. its._farGait]).ToArray())]);
        return its;
    }

    private static int[] Packed(Clip? clip) => clip == null ? [] : [clip.Gait ? 1 : 0, .. MemoryMarshal.Cast<float, int>(clip.Left.Concat(clip.Right).SelectMany(r => r).ToArray())];

    private static Clip? Unpacked(string name, int[] its)
    {
        if (its.Length == 0) return null;
        var all = MemoryMarshal.Cast<int, float>(its.AsSpan(1)).ToArray().Chunk(Wide).ToArray();
        return new Clip(name, its[0] != 0, all[..(all.Length / 2)], all[(all.Length / 2)..]);
    }

    private static Clip? Measured(string name, SourceClip clip)
    {
        var rig = BodyRig.Find([.. clip.Names.Select((n, i) => new RigBone { Name = n, ParentIndex = clip.Parents[i], Model = clip.Rest[i] })]);
        if (rig.Why.Length > 0 || !rig.Arms || !rig.Legs || rig.Chest < 0) return null;
        var count = MeshConvert.Rig.Clips.FrameCount(clip.Duration, Rate);
        var (left, right) = (new float[count][], new float[count][]);
        var world = new Matrix4x4[clip.Names.Length];
        for (var f = 0; f < count; f++)
        {
            clip.WorldsAt(MeshConvert.Rig.Clips.TimeOf(f, Rate, clip.Duration), world);
            (left[f], right[f]) = Rows(rig, world);
        }
        // What goes round and over the ground step by step, upright; a leap that goes on is none.
        var facts = Facts.Of(clip);
        return new Clip(name, facts is { Loop: true, Falls: >= 2, Speed: > 1f, Low: > 0.75f, Air: < 0.15f } && (facts.Travels || facts.InPlace), left, right);
    }

    // ---- a pose ----

    // Its angles, the left side's and the right side's; not a number where one says nothing, as the plane of a straight elbow.
    public static (float[] Left, float[] Right) Rows(BodyRig rig, Matrix4x4[] world)
    {
        var angles = PoseScan.Read(rig, world).Angles;
        return (Row(rig.Left, -1f), Row(rig.Right, 1f));

        float[] Row(Limb limb, float sign)
        {
            var row = new float[Wide];
            for (var i = 0; i < ArmOut; i++)
            {
                var (place, angle, sided, _, _, _) = Angles[i];
                row[i] = angles.TryGetValue((place is "spine" or "neck" ? "" : limb.Side, place, angle), out var its) ? sided ? its * sign : its : float.NaN;
            }
            // Which way the upper arm points, as the chest sees it.
            var turn = Quaternion.Conjugate(BodyRig.Turn(world[rig.Chest]) * Quaternion.Conjugate(rig.RestTurn[rig.Chest]));
            var way = Vector3.Transform(Vector3.Normalize(world[limb.Fore].Translation - world[limb.Upper].Translation), turn) * HandMath.Degrees;
            (row[ArmOut], row[ArmOut + 1], row[ArmOut + 2]) = (Vector3.Dot(way, rig.RightAxis) * limb.Out, Vector3.Dot(way, rig.Up), Vector3.Dot(way, rig.Forward));
            return row;
        }
    }

    // `the right forearm turned palm down 112`, of the row's angle.
    public static string Say(float[] row, int angle, string side)
    {
        if (angle >= ArmOut) return FormattableString.Invariant($"the {side} upper arm held {Way(row[ArmOut], "out", "across the body")}, {Way(row[ArmOut + 2], "ahead", "back")}, {Way(row[ArmOut + 1], "up", "down")}");
        var (_, _, _, _, more, less) = Angles[angle];
        var text = string.Format(System.Globalization.CultureInfo.InvariantCulture, row[angle] < 0f && less.Length > 0 ? less : more, MathF.Round(less.Length > 0 ? MathF.Abs(row[angle]) : row[angle]));
        return side.Length > 0 && !Angles[angle].Sided && Angles[angle].Place is not ("spine" or "neck") ? "the " + side + text[3..] : text.Replace("to this side", side == "left" ? "to the left" : "to the right").Replace("to the other side", side == "left" ? "to the right" : "to the left");

        static string Way(float by, string more, string less) => FormattableString.Invariant($"{MathF.Asin(Math.Clamp(MathF.Abs(by) / HandMath.Degrees, 0f, 1f)) * HandMath.Degrees:0} {(by < 0f ? less : more)}");
    }

    // ---- how far from people ----

    private Cloud CloudOf(Pair pair, Func<Clip, bool> takes)
    {
        var (at, of) = (new List<float>(), new List<int>());
        var cells = new HashSet<(int, int, int)>();
        for (var c = 0; c < _clips.Length; c++)
        {
            if (!takes(_clips[c])) continue;
            cells.Clear();
            for (var side = 0; side < 2; side++)
                foreach (var row in _clips[c].Of(side))
                {
                    if (pair.Of.Any(a => float.IsNaN(row[a]))) continue;
                    // One of each two degrees is enough of a clip.
                    int Cell(int k) => k < pair.Of.Length ? (int)MathF.Floor(row[pair.Of[k]] * 0.5f) : 0;
                    if (!cells.Add((Cell(0), Cell(1), Cell(2)))) continue;
                    foreach (var a in pair.Of) at.Add(row[a]);
                    of.Add(c);
                }
        }
        // In the order of the first angle: the nearest is looked for from there outward.
        var wide = pair.Of.Length;
        int[] order = [.. Enumerable.Range(0, of.Count).OrderBy(i => at[i * wide])];
        return new Cloud([.. order.SelectMany(i => at.GetRange(i * wide, wide))], [.. order.Select(i => of[i])], wide);
    }

    // Degrees to the nearest; without: not of this clip. Nearer than Near is near enough to stop. Not a number: nothing to say of it.
    private static float Nearest(Cloud cloud, Pair pair, ReadOnlySpan<float> row, int without)
    {
        Span<float> its = stackalloc float[3];
        Span<bool> round = stackalloc bool[3];
        for (var k = 0; k < pair.Of.Length; k++) if (float.IsNaN(its[k] = row[pair.Of[k]])) return float.NaN; else round[k] = Angles[pair.Of[k]].Round;
        if (cloud.Clip.Length == 0) return float.NaN;
        var (least, at, wide) = (float.MaxValue, cloud.At, cloud.Wide);
        // A turn goes round: from its other side too.
        for (var (lap, laps) = (0, round[0] ? 3 : 1); lap < laps && least > Near * Near * 0.25f; lap++)
        {
            var first = its[0] + (lap == 0 ? 0f : lap == 1 ? 360f : -360f);
            var (low, high) = (0, cloud.Clip.Length);
            while (low < high) if ((low + high) / 2 is var mid && at[mid * wide] < first) low = mid + 1; else high = mid;
            for (var way = -1; way <= 1; way += 2)
                for (var i = way < 0 ? low - 1 : low; i >= 0 && i < cloud.Clip.Length; i += way)
                {
                    var by = at[i * wide] - first;
                    var far = by * by;
                    if (far >= least) break;
                    for (var k = 1; k < wide; k++)
                    {
                        by = at[i * wide + k] - its[k];
                        if (round[k] && MathF.Abs(by) > 180f) by -= 360f * MathF.Round(by / 360f);
                        far += by * by;
                    }
                    if (far >= least || cloud.Clip[i] == without) continue;
                    least = far;
                    if (least <= Near * Near * 0.25f) break;
                }
        }
        return least == float.MaxValue ? float.NaN : MathF.Sqrt(least);
    }

    public float Off(int pair, float[] row, bool gait) => Nearest((gait ? _gaits : _all)[pair], Pairs[pair], row, -1);

    private float[] Off(int pair, float[][] rows, bool gait, int without) => [.. rows.Select(r => Nearest((gait ? _gaits : _all)[pair], Pairs[pair], r, without))];
    public float[] Off(int pair, float[][] rows, bool gait) => Off(pair, rows, gait, -1);

    // The most it is off for as long as Lasts, and where it is worst in that time.
    public static (float Off, int Worst, int From, int To) Held(float[] off, float limit = float.MaxValue)
    {
        var wide = Math.Clamp((int)MathF.Round(Lasts * Rate) + 1, 1, Math.Max(off.Length, 1));
        var (best, at) = (0f, -1);
        float Least(int from) { var least = float.MaxValue; for (var i = from; i < from + wide; i++) least = MathF.Min(least, float.IsNaN(off[i]) ? 0f : off[i]); return least; }
        for (var f = 0; f + wide <= off.Length; f++) if (Least(f) is var least && least > best) (best, at) = (least, f);
        if (at < 0) return default;
        var worst = Enumerable.Range(at, wide).MaxBy(i => off[i]);
        if (limit >= best) return (best, worst, at, at + wide - 1);
        var (from, to) = (at, at + wide - 1);
        while (from > 0 && off[from - 1] > limit) from--;
        while (to + 1 < off.Length && off[to + 1] > limit) to++;
        return (best, Enumerable.Range(from, to - from + 1).MaxBy(i => off[i]), from, to);
    }

    // The least turn of the pair's first angle that brings it to where people are; null: that angle alone doesn't.
    public float? Back(int pair, float[] row, bool gait)
    {
        if (Pairs[pair].Of[0] >= ArmOut) return null;
        var its = (float[])row.Clone();
        for (var by = 5f; by <= 150f; by += 5f)
            foreach (var way in new[] { by, -by })
            {
                its[Pairs[pair].Of[0]] = row[Pairs[pair].Of[0]] + way;
                if (Off(pair, its, gait) <= Near) return way;
            }
        return null;
    }

    // The recorded pose this limb is nearest to, on the same side of the body: which clip, its second.
    public (string Clip, float Time, float Off)? Nearest(string limb, float[] row, int side, bool gait)
    {
        int[] its = [.. Pairs.Where(p => p.Limb == limb).SelectMany(p => p.Of).Distinct()];
        var (best, found) = (float.MaxValue, ((string, float, float)?)null);
        foreach (var clip in _clips.Where(c => !gait || c.Gait))
            for (var f = 0; f < clip.Of(side).Length; f++)
            {
                var (far, theirs) = (0f, clip.Of(side)[f]);
                foreach (var a in its)
                {
                    var by = theirs[a] - row[a];
                    if (float.IsNaN(by)) by = float.IsNaN(theirs[a]) && float.IsNaN(row[a]) ? 0f : 15f;
                    if (Angles[a].Round) by -= 360f * MathF.Round(by / 360f);
                    far += by * by;
                }
                if (far < best) (best, found) = (far, (clip.Name, f / Rate, MathF.Sqrt(far / its.Length)));
            }
        return found;
    }

    // The stretch of a recording that is nearest to these frames in all its joints. From: its frame, Pace: frames of it a frame of these. Mirrored: with left and right changed over.
    public (string Clip, float From, float Pace, bool Mirrored, float Off)? Alike(float[][] left, float[][] right, bool gait)
    {
        var count = left.Length;
        int[] at = [.. Enumerable.Range(0, Math.Min(count, 16)).Select(i => count <= 16 ? i : i * (count - 1) / 15)];
        var found = _clips.AsParallel().AsOrdered().Select(clip =>
        {
            var best = (clip.Name, From: 0f, Pace: 1f, Mirrored: false, Off: float.MaxValue);
            if (gait && !clip.Gait) return best;
            var last = clip.Left.Length - 1;
            foreach (var pace in new[] { 0.7f, 0.85f, 1f, 1.2f, 1.45f })
            {
                // Shorter than these by a third at most: its ends go on.
                var length = (count - 1) * pace;
                for (var from = MathF.Min(0f, MathF.Round((last - length) / 2f)); from <= MathF.Max(last - length, 0f) && last > 0.67f * length; from += 2f)
                    foreach (var mirrored in new[] { false, true })
                    {
                        var sum = 0f;
                        foreach (var i in at)
                        {
                            var f = Math.Clamp((int)MathF.Round(from + i * pace), 0, last);
                            sum += Far(left[i], clip.Of(mirrored ? 1 : 0)[f]) + Far(right[i], clip.Of(mirrored ? 0 : 1)[f]);
                            if (sum >= best.Off) break;
                        }
                        if (sum < best.Off) best = (clip.Name, from, pace, mirrored, sum);
                    }
            }
            return best;
        }).MinBy(b => b.Off);
        return found.Off == float.MaxValue ? null : found with { Off = MathF.Sqrt(found.Off / (2f * at.Length * Wide)) };

        static float Far(float[] a, float[] b)
        {
            var far = 0f;
            for (var k = 0; k < Wide; k++)
            {
                var by = a[k] - b[k];
                if (float.IsNaN(by)) by = float.IsNaN(a[k]) && float.IsNaN(b[k]) ? 0f : 15f;
                else if (Angles[Math.Min(k, ArmOut)].Round) by -= 360f * MathF.Round(by / 360f);
                far += MathF.Min(by * by, 3600f);
            }
            return far;
        }
    }

    // `52 degrees towards palm up`: the way an angle has to go.
    public static string Towards(int pair, float by)
    {
        var (_, _, _, _, more, less) = Angles[Pairs[pair].Of[0]];
        var text = (by > 0f || less.Length == 0 ? more : less).Replace(" {0}", "").Replace("{0} ", "");
        return less.Length > 0 ? FormattableString.Invariant($"{MathF.Abs(by):0} degrees towards `{text}`") : FormattableString.Invariant($"`{text}` {MathF.Abs(by):0} degrees {(by > 0f ? "more" : "less")}");
    }
}
