//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What swings, held against the body's own limbs: whether a cloak, a skirt or a lock goes into a thigh, an arm or the chest in the clips and in
//  takes of the game, where the clip alone shows nothing, for no clip moves it (Swung.cs). Asked by `check`, `ready` and `check clip=<take>`.
//
//  A limb is its skin at rest as it goes round its bone, a radius each way at each height, carried by the bone. What hangs on the swinging bones
//  is laid over with spots, and each is asked how deep it lies in there, less than it does at rest: a cloak is modelled against the back. It is a
//  fault from two centimetres on, on a person.
//
//  Where the game moves him otherwise than his clips do it goes deeper: the blend from one into the next, a dash, a knock, and what the
//  game draws (Swing3D). `pushed=` and `drawn=` have the last ones in the clips, a take of the game has them all; an answer without says so.
//
//  The step is tried on copies: a body on that limb and the row that stays out of it, then firm, then the row thicker, then with more way to go.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

// Row: of the mesh's `swing`. From, To, Worst: frames of the clip. Depth: metres. Spot: at rest. Out: which way the cloth lies from the limb there, in that pose. Others: clips it does it in too.
public sealed record Hang(string Row, int Limb, string Clip, float From, float To, float Worst, float Depth, float Past, Vector3 Spot, Vector3 Out, string[] Others)
{
    public float Drawn { get; init; }                   // as the call had the clips (Take.Moved)
    public Vector3 Pushed { get; init; }
}

public static class SwingThrough
{
    private const float Deep = 0.011f;                  // of the height, 2 cm on a person
    private const float Fine = 0.004f;                  // ... between two samples of a limb's skin
    private const float Coarse = 0.02f;                 // ... between two spots of what swings
    private const float Ends = 0.08f;                   // of a limb's length at either end, where the skin bends with the next one
    private const int Along = 32, Round = 48;            // about 1 cm of a thigh each way: with wider ones a hem or a curl counts for all beside it
    private const int Apart = 2;                        // frames: in and out again within them is once
    private const float Mends = 0.6f;                   // of a fault so much may stay, for a step to be told

    // ---- the body ----

    private sealed class Limb(int joint, Vector3 head, Vector3 axis, float low, float high)
    {
        public readonly int Joint = joint;
        public readonly Vector3 Head = head, Axis = axis;
        public readonly float Low = low, High = high;
        public readonly float[] Radius = new float[Along * Round];
        public readonly Vector3 X = Side(axis), Y = Vector3.Cross(axis, Side(axis));
        public float Widest;
        public Vector3 Middle => Head + Axis * ((Low + High) * 0.5f);
        public float Reach => MathF.Sqrt((High - Low) * (High - Low) * 0.25f + Widest * Widest);     // from its middle

        private static Vector3 Side(Vector3 axis) => Vector3.Normalize(Vector3.Cross(axis, MathF.Abs(axis.Z) < 0.8f ? Vector3.UnitZ : Vector3.UnitX));

        public (float Along, float Turn, float Far, Vector3 Out) Of(Vector3 p)
        {
            var off = p - Head;
            var along = Vector3.Dot(off, Axis);
            off -= Axis * along;
            var far = off.Length();
            return ((along - Low) / (High - Low), (MathF.Atan2(Vector3.Dot(off, Y), Vector3.Dot(off, X)) / MathF.Tau + 1f) * Round, far, far > 1e-6f ? off / far : X);
        }

        // How deep a place at rest lies in it, 0: it doesn't.
        public float DepthOf(Vector3 p, out Vector3 way)
        {
            // Most lie nowhere near: no more is asked of them than this.
            way = default;
            var off = p - Head;
            var high = Vector3.Dot(off, Axis);
            if (off.LengthSquared() - high * high >= Widest * Widest || high < Low || high > High) return 0f;
            (var along, var turn, var far, way) = Of(p);
            if (along is < Ends or > 1f - Ends) return 0f;
            var (row, round) = (Math.Clamp(along * Along - 0.5f, 0f, Along - 1.001f), turn - 0.5f);
            var (r, a) = ((int)row, (int)MathF.Floor(round));
            float At(int r, int a) => Radius[r * Round + (a + Round) % Round];
            var (up, on) = (row - r, round - a);
            var skin = float.Lerp(float.Lerp(At(r, a), At(r, a + 1), on), float.Lerp(At(r + 1, a), At(r + 1, a + 1), on), up);
            return MathF.Max(skin - far, 0f);
        }
    }

    private readonly record struct Spot(int Triangle, float U, float V, int Bone, float[] Rest);

    // What hangs on one of its bones: its spots, and the places their triangles stand on.
    private sealed record Part(int Bone, int First, int End, int[] Places);

    private sealed record Body(Limb[] Limbs, Spot[] Spots, Part[] Parts, int[] Joints);

    // The share of a place that hangs on what swings, and which bone of it most.
    private static (float Share, int Bone) Hung(in SkinnedVertex3D v, int[] joints)
    {
        var (share, most, bone) = (0f, 0f, -1);
        for (var k = 0; k < 4; k++)
            if (v.Weights[k] is > 0f and var w && Array.IndexOf(joints, v.GetJoint(k)) is >= 0 and var at)
            {
                share += w;
                if (w > most) (most, bone) = (w, at);
            }
        return (share, bone);
    }

    private static Body Of(Model model) => KeptOf.Get(model, "swing body", () =>
    {
        var (mesh, skin) = (model.Skeleton, Skin.Of(model.Skeleton));
        int[] joints = [.. mesh.Swing!.Bones.Select(b => b.Joint)];
        var hung = Array.ConvertAll(skin.First, i => Hung(mesh.Vertices[i], joints));
        bool Swings(int t) => hung[skin.Corners[t * 3]].Share >= 0.5f && hung[skin.Corners[t * 3 + 1]].Share >= 0.5f && hung[skin.Corners[t * 3 + 2]].Share >= 0.5f;
        bool Still(int t) => hung[skin.Corners[t * 3]].Share <= 0f && hung[skin.Corners[t * 3 + 1]].Share <= 0f && hung[skin.Corners[t * 3 + 2]].Share <= 0f;
        IEnumerable<(float U, float V, Vector3 At)> Over(int t, float step)
        {
            var (a, b, c) = (skin.Rest[skin.Corners[t * 3]], skin.Rest[skin.Corners[t * 3 + 1]], skin.Rest[skin.Corners[t * 3 + 2]]);
            var n = Math.Clamp((int)MathF.Ceiling(MathF.Max(Vector3.Distance(a, b), MathF.Max(Vector3.Distance(b, c), Vector3.Distance(c, a))) / step), 1, 40);
            for (var i = 0; i <= n; i++)
                for (var j = 0; j <= n - i; j++) yield return ((float)i / n, (float)j / n, a + (b - a) * ((float)i / n) + (c - a) * ((float)j / n));
        }

        var limbs = new List<Limb>();
        foreach (var its in Enumerable.Range(0, skin.Count).Where(t => skin.Fair(t) && Still(t) && !mesh.JointNames[skin.Joint[t]].Contains('/')).GroupBy(t => skin.Joint[t]))
        {
            var axis = skin.Tails[its.Key] - skin.Heads[its.Key];
            if (axis.LengthSquared() < 1e-8f) continue;
            axis = Vector3.Normalize(axis);
            var at = its.SelectMany(t => Over(t, Fine * skin.Height)).Select(p => p.At).ToArray();
            var (low, high) = (at.Min(p => Vector3.Dot(p - skin.Heads[its.Key], axis)), at.Max(p => Vector3.Dot(p - skin.Heads[its.Key], axis)));
            if (high - low < 0.02f * skin.Height) continue;
            var limb = new Limb(its.Key, skin.Heads[its.Key], axis, low, high);
            foreach (var p in at)
            {
                var (along, turn, far, _) = limb.Of(p);
                ref var radius = ref limb.Radius[Math.Clamp((int)(along * Along), 0, Along - 1) * Round + (int)turn % Round];
                radius = MathF.Max(radius, far);
            }
            // Where no skin of its own is, at a shoulder's inside: as beside it, the nearer the more.
            for (var r = 0; r < Along; r++)
            {
                var row = limb.Radius[(r * Round)..((r + 1) * Round)];
                if (row.Count(x => x > 0f) < Round / 2) { Array.Clear(limb.Radius, r * Round, Round); continue; }
                for (var a = 0; a < Round; a++)
                {
                    if (row[a] > 0f) continue;
                    var (left, right) = (1, 1);
                    while (row[(a - left + Round) % Round] <= 0f) left++;
                    while (row[(a + right) % Round] <= 0f) right++;
                    limb.Radius[r * Round + a] = float.Lerp(row[(a - left + Round) % Round], row[(a + right) % Round], (float)left / (left + right));
                }
            }
            limb.Widest = limb.Radius.Max();
            if (limb.Widest > 0f) limbs.Add(limb);
        }

        var spots = new List<Spot>();
        var seen = new HashSet<(int, int, int)>();
        foreach (var t in Enumerable.Range(0, skin.Count).Where(Swings))
            foreach (var (u, v, at) in Over(t, Coarse * skin.Height))
                if (seen.Add(((int)MathF.Round(at.X * 1000f), (int)MathF.Round(at.Y * 1000f), (int)MathF.Round(at.Z * 1000f))))
                    spots.Add(new(t, u, v, hung[skin.Corners[t * 3 + (u > 0.5f ? 1 : v > 0.5f ? 2 : 0)]].Bone, [.. limbs.Select(l => l.DepthOf(at, out _))]));
        var (all, parts) = (spots.OrderBy(s => s.Bone).ToArray(), new List<Part>());
        for (var (first, end) = (0, 0); first < all.Length; first = end)
        {
            while (end < all.Length && all[end].Bone == all[first].Bone) end++;
            parts.Add(new(all[first].Bone, first, end, [.. all[first..end].SelectMany(s => new[] { skin.Corners[s.Triangle * 3], skin.Corners[s.Triangle * 3 + 1], skin.Corners[s.Triangle * 3 + 2] }).Distinct()]));
        }
        return new Body([.. limbs], all, [.. parts], joints);
    });

    // ---- in motion ----

    private readonly record struct Most(float Depth, int Spot, Vector3 Out);
    private sealed record Run(string Row, int Limb, float From, float To, float Worst, float Depth, int Spot, Vector3 Out);

    private static string RowOf(Model model, int joint) => model.Source.Swing!.Bones.Find(b => b.Fits(model.Skeleton.JointNames[joint]))?.Bone ?? MeshWhole.LastOf(model.Skeleton.JointNames[joint]);

    // Each time one row's cloth is in one limb.
    private static Run[] In(Model model, Take take) => KeptOf.Get(model, $"swing through {TakeKey.Of(take)}", () =>
    {
        using var spent = Spent.On(Spent.Hung);
        var (body, skin, mesh) = (Of(model), Skin.Of(model.Skeleton), take.Mesh);
        if (body.Limbs.Length == 0 || body.Spots.Length == 0) return [];
        string[] rows = [.. body.Joints.Select(j => RowOf(model, j))];
        string[] kinds = [.. rows.Distinct()];
        var (frames, limbs) = (take.Clip.FrameCount, body.Limbs.Length);
        var most = new Most[frames * kinds.Length * limbs];
        var (pose, offsets, world, joints, at) = (new JointPose[mesh.JointCount], new JointPose[mesh.JointCount], new Matrix4x4[mesh.JointCount], new Matrix4x4[mesh.JointCount], new Vector3[skin.Rest.Length]);
        var (back, middle, near) = (new Matrix4x4[limbs], new Vector3[limbs], new int[limbs]);
        for (var f = 0; f < frames; f++)
        {
            take.Sample(f / take.Clip.SampleRate, pose, offsets);
            mesh.ComputeSkin(pose, world, joints);
            for (var l = 0; l < limbs; l++)
            {
                middle[l] = Vector3.Transform(body.Limbs[l].Middle, joints[body.Limbs[l].Joint]);
                if (!Matrix4x4.Invert(joints[body.Limbs[l].Joint], out back[l])) back[l] = Matrix4x4.Identity;
            }
            foreach (var part in body.Parts)
            {
                var (low, high) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
                foreach (var p in part.Places)
                {
                    at[p] = skin.Placed(joints, p);
                    (low, high) = (Vector3.Min(low, at[p]), Vector3.Max(high, at[p]));
                }
                var nears = 0;
                for (var l = 0; l < limbs; l++) if (Vector3.Distance(middle[l], Vector3.Clamp(middle[l], low, high)) < body.Limbs[l].Reach) near[nears++] = l;
                if (nears == 0) continue;
                var kind = Array.IndexOf(kinds, rows[part.Bone]);
                for (var s = part.First; s < part.End; s++)
                {
                    ref readonly var spot = ref body.Spots[s];
                    var a = at[skin.Corners[spot.Triangle * 3]];
                    var there = a + (at[skin.Corners[spot.Triangle * 3 + 1]] - a) * spot.U + (at[skin.Corners[spot.Triangle * 3 + 2]] - a) * spot.V;
                    foreach (var l in near.AsSpan(0, nears))
                    {
                        var depth = body.Limbs[l].DepthOf(Vector3.Transform(there, back[l]), out var way) - spot.Rest[l];
                        ref var known = ref most[(f * kinds.Length + kind) * limbs + l];
                        if (depth > known.Depth) known = new(depth, s, Vector3.TransformNormal(way, joints[body.Limbs[l].Joint]));
                    }
                }
            }
        }

        var runs = new List<Run>();
        var perFrame = take.Fps / take.Clip.SampleRate;
        for (var k = 0; k < kinds.Length; k++)
            for (var l = 0; l < limbs; l++)
            {
                var (from, to, worst) = (-1, -1, -1);
                for (var f = 0; f <= frames; f++)
                {
                    var into = f < frames && most[(f * kinds.Length + k) * limbs + l].Depth >= Deep * skin.Height;
                    if (from >= 0 && (f == frames || into && f > to + Apart + 1))
                    {
                        var its = most[(worst * kinds.Length + k) * limbs + l];
                        runs.Add(new(kinds[k], body.Limbs[l].Joint, from * perFrame, to * perFrame, worst * perFrame, its.Depth, its.Spot, its.Out));
                        from = -1;
                    }
                    if (!into) continue;
                    if (from < 0) (from, worst) = (f, f);
                    if (most[(f * kinds.Length + k) * limbs + l].Depth > most[(worst * kinds.Length + k) * limbs + l].Depth) worst = f;
                    to = f;
                }
            }
        return runs.ToArray();
    });

    // Whether its bones have numbers to swing by.
    public static bool Swings(Model model) => model.Rigged && model.Skeleton.Swing is { Bones.Length: > 0 };

    // The bones that swing by their names and have no numbers.
    public static string[] Untold(Model model)
    {
        if (!model.Rigged || model.Skeleton.Swing != null) return [];
        return [.. model.Skeleton.JointNames.Where(n => !n.Contains('/') && n.Contains("swing", StringComparison.OrdinalIgnoreCase)).Select(MeshWhole.LastOf)];
    }

    // Of these takes, by the name each is to be told by; each row and limb once, where it is worst, the worst first.
    public static List<Hang> Of(Model model, IReadOnlyList<(string Clip, Take Take)> takes)
    {
        if (!Swings(model)) return [];
        var each = Together.Of(takes.Count, i => In(model, takes[i].Take));
        var (skin, body) = (Skin.Of(model.Skeleton), Of(model));
        return [.. each.SelectMany((runs, i) => runs.Select(r => (Run: r, takes[i].Clip))).GroupBy(r => (r.Run.Row, r.Run.Limb)).Select(g =>
        {
            var (run, clip) = g.MaxBy(r => r.Run.Depth);
            var spot = body.Spots[run.Spot];
            var a = skin.Rest[skin.Corners[spot.Triangle * 3]];
            var rest = a + (skin.Rest[skin.Corners[spot.Triangle * 3 + 1]] - a) * spot.U + (skin.Rest[skin.Corners[spot.Triangle * 3 + 2]] - a) * spot.V;
            return new Hang(run.Row, run.Limb, clip, run.From, run.To, run.Worst, run.Depth, run.Depth / (Deep * skin.Height), rest, run.Out, [.. g.Where(r => r.Clip != clip).OrderByDescending(r => r.Run.Depth).Select(r => r.Clip).Distinct()]) { Drawn = takes[0].Take.Drawn, Pushed = takes[0].Take.Pushed };
        }).OrderByDescending(h => h.Depth)];
    }

    public static readonly Param Drawn = new("drawn", ParamKind.Number, "what swings as far drawn to its rows' `drawn` as the game does it, 0 to 1"),
        Pushed = new("pushed", ParamKind.Text, "what swings when he is at this speed at once as each clip begins, a dash or a knock back: 0,0,-20 metres a second along the mesh's axes");

    private static (float Drawn, Vector3 Pushed) Moved(Args args)
    {
        var drawn = args.Number(Drawn.Name) ?? 0f;
        if (drawn is not (>= 0f and <= 1f)) throw new ArtException("drawn= goes from 0 to 1");
        var pushed = args.Text(Pushed.Name) is { Length: > 0 } said ? Steps.Three(said) ?? throw new ArtException($"pushed={said} is not x,y,z in metres a second, 0,0,-20") : Vector3.Zero;
        return pushed.Length() <= 60f ? (drawn, pushed) : throw new ArtException("pushed= goes up to 60 metres a second");
    }

    // What the clips alone don't show; "": nothing swings, or the call asked for more than them.
    public static string Beyond(Model model, Args args)
    {
        if (!Swings(model) || args.Text("poses") == "0" || args.Has("clip") || args.Has(Drawn.Name) || args.Has(Pushed.Name)) return "";
        return "what swings was seen in its clips alone: the game's blends, dashes and knocks take it up to twice as deep. Those are asked for with `pushed=0,0,-20`, metres a second at once as each clip begins"
            + (model.Skeleton.Swing!.Bones.Any(b => b.Drawn != Vector3.Zero) ? ", `drawn=1`, what the game draws of it" : "") + ", or all of it in a take of the game, `clip=<take>`\n";
    }

    private static (string, Take)[] Clips(Model model, (float Drawn, Vector3 Pushed) moved) => [.. model.Readable(out _).Select(c => (c, model.Take(c).Moved(moved.Drawn, moved.Pushed)))];

    // In all its clips, or in those a call names. older: what was so there, as deep or nearly, is left out.
    public static List<Hang> Found(Studio studio, Model model, Model? older, Args args)
    {
        if (!Swings(model)) return [];
        var moved = Moved(args);
        var found = Of(model, args.List("clip") is { Length: > 0 } named
            ? [.. named.SelectMany(c => c.Contains('*') ? model.Played.Where(p => System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(c, p)) : [c]).Select(c => (c, Art.Clips.Find(studio, model, c, args.From, out _, args).Moved(moved.Drawn, moved.Pushed)))]
            : Clips(model, moved));
        if (older == null || found.Count == 0 || !Swings(older)) return found;
        var was = Of(older, Clips(older, moved));
        return [.. found.Where(h => !was.Exists(w => older.Skeleton.JointNames[w.Limb] == model.Skeleton.JointNames[h.Limb] && w.Row == h.Row && h.Depth < w.Depth * 1.33f))];
    }

    // ---- in words ----

    public static string LimbOf(string joint)
    {
        var side = BoneSides.Side(joint) switch { > 0 => "left ", < 0 => "right ", _ => "" };
        return side + MeshConvert.AutoRig.ClipNames.Canonical(joint) switch
        {
            "leftupleg" or "rightupleg" => "thigh", "leftleg" or "rightleg" => "shin", "leftfoot" or "rightfoot" => "foot",
            "leftarm" or "rightarm" => "upper arm", "leftforearm" or "rightforearm" => "forearm", "lefthand" or "righthand" => "hand", "leftshoulder" or "rightshoulder" => "shoulder",
            "hips" => "hips", "spine" => "belly", "spine1" or "spine2" => "chest", "neck" => "neck", "head" => "head",
            _ => side.Length > 0 ? BoneSides.Sideless(MeshWhole.LastOf(joint)).Trim('_', '.', '-') : MeshWhole.LastOf(joint),
        };
    }

    private static string Frames(Hang h) => h.To - h.From < 0.5f ? FormattableString.Invariant($"frame {h.From:0}") : FormattableString.Invariant($"frames {h.From:0} to {h.To:0}");

    public static string Says(Model model, Hang h) =>
        FormattableString.Invariant($"what hangs on {h.Row} goes through the {LimbOf(model.Skeleton.JointNames[h.Limb])} in {h.Clip}, {Frames(h)}, {h.Depth * 100f:0.#} cm deep")
        + (h.Pushed != Vector3.Zero ? FormattableString.Invariant($", pushed at {h.Pushed.Length():0.#} m/s") : "") + (h.Drawn > 0f ? ", drawn" : "")
        + (h.Others.Length > 0 ? $"; also in {Look.Few(h.Others, 5)}" : "");

    // From the side the cloth lies on.
    public static string Picture(Model model, Hang h)
    {
        var way = Vector3.Transform(h.Out, Quaternion.CreateFromAxisAngle(Vector3.UnitY, -model.Yaw * (MathF.PI / 180f)));
        var view = MathF.Abs(way.X) > MathF.Abs(way.Z) ? way.X > 0f ? "left" : "right" : way.Z > 0f ? "front" : "back";
        var close = $"close={MeshWhole.LastOf(model.Skeleton.JointNames[h.Limb])}";
        return FormattableString.Invariant($"look {model.Name} shots=\"{h.Clip}:{h.Worst:0} {view} {close}; {h.Clip}:{h.Worst:0} {(view is "left" or "right" ? "back34" : "left")} {close}; {h.Clip}:{h.Worst:0} {view}\"");
    }

    // ---- the step ----

    // A capsule in the limb: its name, and what `swing body` takes.
    private static (string Name, string Words) Capsule(Model model, Limb limb)
    {
        var mesh = model.Skeleton;
        var said = LimbOf(mesh.JointNames[limb.Joint]).Split(' ');
        var side = BoneSides.Side(mesh.JointNames[limb.Joint]);
        var name = string.Join('_', side == 0 ? said : said[1..]) + (side > 0 ? "_l" : side < 0 ? "_r" : "");
        for (var n = 2; model.Source.Swing!.Bodies.Exists(b => b.Name == name); n++) name = $"{name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9')}{n}";
        float[] sorted = [.. limb.Radius.Where(r => r > 0f).Order()];
        var radius = sorted[sorted.Length / 2];
        // Its round ends stay within it.
        var (low, high) = (limb.Low + radius * 0.5f, limb.High - radius * 0.5f);
        if (high < low) low = high = (low + high) * 0.5f;
        var (from, to) = (limb.Axis * low, limb.Axis * high);
        return (name, FormattableString.Invariant($"on={MeshWhole.LastOf(mesh.JointNames[limb.Joint])} from={from.X:0.###},{from.Y:0.###},{from.Z:0.###} to={to.X:0.###},{to.Y:0.###},{to.Z:0.###} radius={radius:0.###}"));
    }

    // The least that keeps it out, tried on copies in the clip where it is worst; "": nothing does. why: what was tried, then.
    public static string Step(Studio studio, Model model, Hang h, out string why)
    {
        why = "";
        if (model.Source.Swing!.Bones.Find(b => b.Bone == h.Row) is not { } row || Of(model).Limbs.FirstOrDefault(l => l.Joint == h.Limb) is not { } limb || model.Listed(h.Clip) == null) return "";
        var joint = model.Skeleton.JointNames[h.Limb];
        var its = model.Source.Swing.Bodies.Find(b => b.Bone == joint);
        var steps = new List<string>();
        var name = its?.Name ?? "";
        if (its == null)
        {
            (name, var words) = Capsule(model, limb);
            steps.Add($"swing body {name} {words}");
        }
        string Row(bool firm, float thick, float most) => $"swing bone {row.Bone}{(row.Past.Contains(name) ? "" : $" past=+{name}")}{(firm && !row.Firm ? " firm=on" : "")}"
            + (thick > row.Thick ? FormattableString.Invariant($" thick={thick:0.###}") : "") + (most > row.Most ? FormattableString.Invariant($" most={most:0}") : "");
        var (depth, wide) = (h.Depth, MathF.Min(row.Most * 1.6f, 150f));
        var tries = new[] { Row(false, 0f, 0f), Row(true, 0f, 0f), Row(true, row.Thick + depth * 0.6f, 0f), Row(true, row.Thick + depth * 1.2f, 0f), Row(true, row.Thick + depth * 1.2f, wide), Row(true, row.Thick + depth * 2f, wide) }
            .Where(s => s.Contains('=')).Distinct().ToArray();
        float All(List<Hang> found) => found.Sum(f => f.Past);
        var before = All(Of(model, [(h.Clip, model.Take(h.Clip).Moved(h.Drawn, h.Pushed))]));
        var (best, least) = ("", h.Past * Mends);
        foreach (var one in tries)
        {
            var call = $"edit {model.Name} {string.Join(' ', steps.Append(one).Select(s => $"do=\"{s}\""))}";
            if (Tried.Made(studio, model, call) is not { } made) continue;
            var now = Of(made, [(h.Clip, made.Take(h.Clip).Moved(h.Drawn, h.Pushed))]);
            var left = now.Where(f => f.Row == h.Row && made.Skeleton.JointNames[f.Limb] == joint).Select(f => f.Past).DefaultIfEmpty(0f).Max();
            // Out of one limb and into another is no help.
            if (left >= least || All(now) - left > (before - h.Past) * 1.1f + 0.5f) continue;
            (best, least) = (call, left);
            if (left <= 0f) break;
        }
        if (best.Length == 0) why = "no body on it, firm=on, thick= or most= keeps it out: the bone is held off the limb down its length, not what hangs beside it; a second bone, or it hangs further off at rest";
        return best;
    }

    // ---- for `check` and `ready` ----

    private const int Told = 6;

    // why: with the steps, tried on copies.
    public static string Lines(Studio studio, Model model, List<Hang> found, bool all, bool why)
    {
        var text = new System.Text.StringBuilder();
        foreach (var h in found.Take(all ? int.MaxValue : Told))
        {
            var (step, not) = ("", "");
            if (why) step = Step(studio, model, h, out not);
            text.Append($"{Says(model, h)}\n{(step.Length > 0 ? $"   to try: {step}\n" : not.Length > 0 ? $"   {not}\n" : "")}{(h.Drawn > 0f || h.Pushed != Vector3.Zero ? "" : $"   picture: {Picture(model, h)}\n")}");      // `look` has the clip alone
        }
        if (!all && found.Count > Told) text.Append($"and {found.Count - Told} more limbs that what swings goes through (all=true)\n");
        if (!why && found.Count > 0) text.Append($"   with a step that was tried: check {model.Name}{Again(found[0])} why=true\n");
        return text.ToString();
    }

    private static string Again(Hang h) => (h.Pushed != Vector3.Zero ? FormattableString.Invariant($" pushed={h.Pushed.X:0.##},{h.Pushed.Y:0.##},{h.Pushed.Z:0.##}") : "") + (h.Drawn > 0f ? FormattableString.Invariant($" drawn={h.Drawn:0.##}") : "");

    public static string NotKnown(string[] bones) => $"what hangs on {Look.Few(bones, 6)} is seen as if it stood still: the mesh doesn't say how it swings. `edit <mesh> do=\"swing bone <Name*> rate= damp= most=\"` with the game's numbers (docs/MeshFormat.md, \"Swing\")";

    public static IEnumerable<ReadyRow> Rows(ReadyWork work)
    {
        var (studio, model) = (work.Studio, work.Subject.Model);
        if (Untold(model) is { Length: > 0 } bones) return [new ReadyRow { Id = "swing", State = ReadyState.Passed, Says = NotKnown(bones).Replace("<mesh>", model.Name) }];
        if (!Swings(model)) return [new ReadyRow { Id = "swing", State = ReadyState.Passed, Says = "nothing of it swings" }];
        List<ReadyRow> rows = [.. Found(studio, model, work.Than(), new Args([], studio.Game.Root)).Select(h =>
        {
            var step = Step(studio, model, h, out var why);
            return new ReadyRow
            {
                Id = $"swing.{h.Row.TrimEnd('*')}.{MeshWhole.LastOf(model.Skeleton.JointNames[h.Limb])}", Past = h.Past, Size = h.Depth * 100f, Unit = " cm deep", At = h.Spot,
                Says = Says(model, h) + (why.Length > 0 ? $"; {why}" : ""), Try = step, Picture = Picture(model, h),
            };
        })];
        return rows.Count > 0 ? rows : [new ReadyRow { Id = "swing", State = ReadyState.Passed, Says = $"what hangs on {Look.Few([.. model.Source.Swing!.Bones.Select(b => b.Bone)], 6)} stays out of every limb in its {Steps.Of(model.Played.Count(), "clips")}" }];
    }
}
