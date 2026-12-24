//
//  `arms check`'s carry rows: how a hand holds the part of the gun it carries, a magazine, a drum, a
//  shell, a speedloader (README "First-person arms", "What a hand carries"). The recipe beside the
//  clips says which part is in which hand and when (`part mag { k 215 left at=mag; k 625 home }`), and
//  a contact at a place on that part (`left mag on=mag`) counts too, before it comes off and after it
//  is home. Over those frames the hand is measured as a hold on the gun is (ArmsHold.Measure), against
//  the part alone and what hangs on it, in the part's own axes:
//
//    deep        the palm's and each digit's deepest skin inside the part
//    thumb       the thumb's nearest skin off it
//    fingers     the second nearest finger's skin off it: a thumb and two fingers hold a thing
//
//  Read at the game's own samples (ArmsMotion.BakeRate). Only what is on the screen counts, and only
//  what stays: a row's value is the most it keeps up over Lasts samples running, told with its time
//  and joint.
//

using System.Text;
using System.Text.Json.Nodes;
using MeshConvert.Rig;

namespace MeshConvert.Arms;

public sealed class CarryRow
{
    public string Clip = "", Side = "", Part = "", What = "", Joint = "", Level = "pass";
    public float Value, Limit, Ms;
}

public static class ArmsCarry
{
    // Millimetres: wider than ArmsHold's (a part held out in the air touches less than a gun in both hands).
    public const float Deep = 6, Thumb = 7, Fingers = 3;
    public const int Lasts = 2;                             // samples of the game's running: one alone is not seen

    private const float Spacing = 0.002f;                   // the skin's samples, metres: enough for these limits

    public sealed class Part
    {
        public string Name = "";
        public int Bone;
        public (int A, int B, int C)[] Corners = [];
    }

    public sealed class Carry
    {
        public string Clip = "", Part = "";
        public bool Left;
        public List<(float From, float To)> Spans = [];     // ms
        public bool At(float ms) => Spans.Exists(s => ms >= s.From - 0.5f && ms <= s.To + 0.5f);
    }

    // A part's faces, with those of the parts on it (the rounds in a loader).
    public static Part? PartOf(ArmsScene scene, string name)
    {
        var bone = scene.Bones.FindIndex(b => b.Name == $"{scene.Gun}/{name}");
        if (bone < 0) return null;
        bool On(int b) => b == bone || b > bone && On(scene.Bones[b].ParentIndex);
        var corners = scene.Tris.Skip(scene.ArmTris).Where(t => scene.Weights[t.A].All(w => On(w.Bone))).Select(t => (t.A, t.B, t.C)).ToArray();
        return corners.Length == 0 ? null : new Part { Name = name, Bone = bone, Corners = corners };
    }

    // Which parts the hands carry in each clip, as the recipe beside the clips writes them. None: no recipe.
    public static List<Carry> Carries(ArmsScene scene)
    {
        var carries = new List<Carry>();
        var tracks = ArmsMoves.Tracks(scene);
        foreach (var (clip, node, _) in ArmsMoves.Recipe(scene).Clips)
            foreach (var part in (node.Children ?? []).Where(c => c.Name == "part"))
                foreach (var name in part.GetString(0).Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    foreach (var left in new[] { true, false })
                    {
                        var carry = new Carry { Clip = clip, Part = name, Left = left };
                        var from = -1f;
                        foreach (var k in (part.Children ?? []).Where(k => k.Name == "k"))
                        {
                            var held = k.Args.Count > 1 && k.Arg(1).IsString && k.GetString(1) == (left ? "left" : "right");
                            if (held && from < 0) from = k.GetFloat(0);
                            if (held || from < 0) continue;
                            carry.Spans.Add((from, k.GetFloat(0)));
                            from = -1;
                        }
                        if (from >= 0) carry.Spans.Add((from, float.MaxValue));
                        if (carry.Spans.Count == 0) continue;
                        foreach (var track in tracks.Where(t => t.Clip == clip && t.Left == left))
                            carry.Spans.AddRange(track.Contacts.Where(c => c.On == name).Select(c => (c.Start, c.End)));
                        carries.Add(carry);
                    }
        return carries;
    }

    public static List<CarryRow> Clip(ArmsScene scene, GameClip clip, Carry carry, Action<string>? trace = null)
    {
        var rows = new List<CarryRow>();
        if (PartOf(scene, carry.Part) is not { } part) return rows;
        var limb = carry.Left ? scene.Left : scene.Right;
        var side = carry.Left ? "left" : "right";
        var samples = ArmsHold.SamplesOf(scene, limb, Spacing);
        const float ms = 1000 / ArmsMotion.BakeRate;
        var end = (int)MathF.Round((float)((clip.Anim.End ?? 0) / clip.Anim.Fps) * ArmsMotion.BakeRate);
        var bones = limb.Fingers.SelectMany(f => f).Prepend(limb.Hand).ToArray();
        // Each frame it is in the hand, or null: away, put away, or the hand off the screen.
        var frames = new ArmsHold.Frame?[end + 1];
        var worlds = new System.Numerics.Matrix4x4[end + 1][];
        var known = new List<(System.Numerics.Matrix4x4[] Held, ArmsHold.Frame Frame)>();
        for (var f = 0; f <= end; f++)
        {
            if (!carry.At(f * ms)) continue;
            var world = worlds[f] = clip.World(Math.Min(f * ms / 1000 * clip.Anim.Fps, clip.Anim.End ?? 0));
            if (MathF.Abs(world[part.Bone].GetDeterminant()) < 1e-6f) continue;
            if (!bones.Any(b => ArmScan.OnScreen(scene, world[b].Translation))) continue;
            // Held as in an earlier frame: that one's.
            var inverse = ArmsHold.GunInverse(world, part.Bone);
            var held = bones.Select(b => world[b] * inverse).ToArray();
            var same = known.Find(k => Enumerable.Range(0, held.Length).All(i => ArmsHold.Alike(k.Held[i], held[i], 2e-4f)));
            if (same.Frame == null) known.Add(same = (held, ArmsHold.Measure(scene, limb, samples, null, world, false, part)));
            frames[f] = same.Frame;
        }
        if (known.Count == 0) return rows;
        bool Seen(int f, int bone) => ArmScan.OnScreen(scene, worlds[f][bone].Translation);

        // The most a row keeps up over Lasts frames running (one out of sight or out of the hand ends the run).
        void Add(string what, float limit, Func<int, ArmsHold.Frame, (float Value, int Bone)?> of)
        {
            var values = frames.Select((x, f) => x == null ? null : of(f, x)).ToArray();
            CarryRow? worst = null;
            for (var f = 0; f + Lasts <= values.Length; f++)
            {
                var run = values[f..(f + Lasts)];
                if (run.Any(v => v == null)) continue;
                var least = run.MinBy(v => v!.Value.Value)!.Value;
                if (worst != null && least.Value <= worst.Value) continue;
                var at = f + Array.FindIndex(run, v => v!.Value.Value == least.Value);
                worst = new CarryRow { Clip = carry.Clip, Side = side, Part = part.Name, What = what, Limit = limit, Value = least.Value, Joint = least.Bone < 0 ? "" : scene.Bones[least.Bone].Name.Split(':')[^1], Ms = at * ms, Level = least.Value > limit ? "fail" : "pass" };
            }
            if (worst != null) rows.Add(worst);
        }
        // A digit's bone nearest what was measured: 0 the palm, else ArmsHold's parts.
        int BoneOf(int sampled) => sampled <= 0 ? limb.Hand : limb.Fingers[(sampled - 1) / 4][(sampled - 1) % 4];
        for (var d = 0; d < 6; d++)
        {
            var digit = d;
            Add($"deep {(d == 0 ? "palm" : ArmsHold.Digits[d - 1])}", Deep, (f, x) => BoneOf(x.DeepPart[digit]) is var bone && (x.Deep[digit] <= 0 || Seen(f, bone)) ? (x.Deep[digit], bone) : null);
        }
        Add("thumb", Thumb, (f, x) => BoneOf(x.GapPart[1]) is var bone && Seen(f, bone) ? (MathF.Max(0, x.Gap[1]), bone) : null);
        Add("fingers", Fingers, (f, x) =>
        {
            var second = Enumerable.Range(2, 4).OrderBy(d => x.Gap[d]).ElementAt(1);
            var bone = BoneOf(x.GapPart[second]);
            return Seen(f, bone) ? (MathF.Max(0, x.Gap[second]), bone) : null;
        });
        if (trace == null) return rows;
        trace($"{carry.Clip} {side} on {part.Name}: ms  deep mm (palm thumb index middle ring little)  off it mm (the same)");
        for (var f = 0; f <= end; f++)
            if (frames[f] is { } x)
                trace(FormattableString.Invariant($"  {f * ms,6:0}  {string.Join(' ', x.Deep.Select(v => $"{v,5:0.0}"))}   {string.Join(' ', x.Gap.Select(v => $"{v,6:0.0}"))}"));
        return rows;
    }

    // A part and hand a line: each row's value, a fail marked `!` with its time and joint.
    public static string Table(IReadOnlyList<CarryRow> rows)
    {
        var sb = new StringBuilder();
        foreach (var group in rows.GroupBy(r => (r.Clip, r.Side, r.Part)))
        {
            sb.Append($"{group.Key.Clip,-24}{group.Key.Side,-6}{group.Key.Part,-8}");
            foreach (var r in group) sb.Append(FormattableString.Invariant($"  {r.What} {(r.Level == "fail" ? "!" : "")}{r.Value:0.0}{(r.Level == "fail" ? $"@{r.Ms:0}ms {r.Joint}" : "")}"));
            sb.AppendLine();
        }
        sb.Append($"{rows.Count(r => r.Level == "fail")} fail of {rows.Count} (mm, kept up over {Lasts} of the game's samples on the screen; limits: deep {Deep}, the thumb {Thumb} off, the second finger {Fingers} off)");
        return sb.ToString();
    }

    public static JsonArray Json(IEnumerable<CarryRow> rows) => new([.. rows.Select(r => (JsonNode)new JsonObject
    {
        ["clip"] = r.Clip, ["arm"] = r.Side, ["part"] = r.Part, ["what"] = r.What, ["joint"] = r.Joint, ["ms"] = MathF.Round(r.Ms), ["value"] = MathF.Round(r.Value, 2), ["limit"] = r.Limit, ["level"] = r.Level,
    })]);
}
