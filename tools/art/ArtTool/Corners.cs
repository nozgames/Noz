//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Whether a limb has a corner where its hinge is. An elbow at 90 degrees is an upper arm, a corner and a forearm; where the skin goes
//  over from the one bone to the other along too much of the limb there is one even arc from end to end, a hose. It keeps its thickness
//  (Holds) and nothing in it is stretched (Strain), so only its outline tells, on the outer side: how far that turns at its sharpest
//  place, over a twelfth of the limb's length; how much of the limb is left straight on either side of the bend; and over how much of it
//  the turn is spread. A hose has no sharp place, and either too little left straight or a longer turn than its thickness asks for: a
//  thick limb with sound weights bends into two corners of 45 degrees, the further apart the thicker it is, and is no hose by that.
//
//  Each hinge is bent by itself from rest, the way it closes: a person's elbows ahead and knees back, any other skeleton's by its
//  hinges (art.cfg [skeleton] limits, or its ragdoll's), as far as they go, 90 degrees at most. What is measured is the widest
//  piece of skin or cloth that goes over the joint: one that ends there, or hangs on one bone alone, doesn't bend.
//

using System.Numerics;
using System.Runtime.CompilerServices;
using MeshConvert.AutoRig;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

// Turns: degrees of the outline at its sharpest, over a twelfth of the limb. Straight: the shorter straight piece, Spread: what the
// middle two thirds of the turn take, Wide: how thick it is there, all shares of the limb. Bent: degrees of the
// hinge. Theirs: what it turns there on the approved ones, the middle one of them; 0: none was asked.
public sealed record Corner(int Joint, int Above, float Turns, float Straight, float Spread, float Wide, float Bent, float Theirs, float Reach, float Length)
{
    private const float Round = 34f, Stub = 0.3f, Slack = 0.7f;     // of 90 degrees: approved limbs turn 40 and more; of the limb, half would be all; of the approved ones' turn
    private const float Thick = 0.75f, Long = 0.11f;    // what a sound turn takes: so much of the thickness, and so much of the limb besides
    private const float Window = 1f / 12f, Whole = 0.35f, Near = 0.08f;     // shares of the limb: what the turn is taken over; what a piece has to cover; about the bend's middle
    private const int Steps = 200, Tangent = 6;         // the limb in so many slices; a tangent is taken over so many
    private const float Asked = 45f;                    // degrees: a hinge that goes less far shows no corner

    public bool Hose => Drawn && Turns < Round * Bent / 90f;
    private bool Drawn => Straight < Stub || Spread > Thick * Wide + Long;
    public bool Worse => Drawn && Theirs > 0f && Turns < Theirs * Slack;

    private static readonly ConditionalWeakTable<Model, List<Corner>> Known = [];
    private static readonly (string Joint, float Way)[] Person = [("leftforearm", 1f), ("rightforearm", 1f), ("leftleg", -1f), ("rightleg", -1f)];

    // Each hinge that bends a skin.
    public static List<Corner> All(Game game, Model model)
    {
        if (!model.Rigged || model.Skeleton.Vertices.Length == 0) return [];
        var its = Skeleton.Of(game, model);
        if (its.Stiff) return [];
        // The limits are art.cfg's, which may change: a person's are the tool's.
        if (its.Person && Known.TryGetValue(model, out var known)) return known;
        var (mesh, skin, found, was) = (model.Skeleton, Skin.Of(model.Skeleton), new List<Corner>(), its.Person ? Reworked.Of(model) : null);
        for (var j = 0; j < mesh.JointCount; j++)
        {
            if (mesh.Parents[j] < 0 || skin.Told[j] != j) continue;
            var (axis, bent) = (Vector3.Zero, 90f);
            if (its.Person)
            {
                if (Person.FirstOrDefault(p => p.Joint == skin.Canonical[j]) is not { Joint: not null } hinge) continue;
                // On a copy where nothing of this limb hangs otherwise.
                if (was != null && was.Spares(Limb(skin, j))) { found.AddRange(All(game, was.From).Where(c => c.Joint == j)); continue; }
                var ahead = Vector3.Transform(Vector3.UnitZ, Matrix4x4.CreateRotationY(Model.Front * (MathF.PI / 180f)));
                axis = Vector3.Cross(skin.Tails[j] - skin.Heads[j], ahead * hinge.Way);
            }
            else if (its.LimitOf(j) is { } limit && limit.Axis != Vector3.Zero)
            {
                axis = Vector3.TransformNormal(limit.Axis, Matrix4x4.Invert(mesh.InverseBindMatrices[j], out var bind) ? bind : Matrix4x4.Identity);
                bent = MathF.Min(MathF.Max(MathF.Abs(limit.Min), MathF.Abs(limit.Max)), 90f);
                if (MathF.Abs(limit.Min) > MathF.Abs(limit.Max)) axis = -axis;
            }
            if (bent >= Asked && axis.LengthSquared() > 1e-12f && Measure(skin, j, Vector3.Normalize(axis), bent) is { } one) found.Add(one);
        }
        if (its.Person) Known.AddOrUpdate(model, found);
        return found;
    }

    // How much of each place hangs on a joint and all below it.
    public static float[] Share(Skin skin, bool[] with)
    {
        var share = new float[skin.Rest.Length];
        for (var i = 0; i < share.Length; i++)
        {
            ref readonly var v = ref skin.Mesh.Vertices[skin.First[i]];
            for (var k = 0; k < 4; k++) if (with[v.GetJoint(k)]) share[i] += v.Weights[k];
        }
        return share;
    }

    public static bool[] Under(SkinnedMesh mesh, int joint)
    {
        var under = new bool[mesh.JointCount];
        for (var k = 0; k < under.Length; k++) under[k] = k == joint || mesh.Parents[k] >= 0 && under[mesh.Parents[k]];
        return under;
    }

    // The bone above with what is told by it, and all below the joint.
    public static bool[] Limb(Skin skin, int joint)
    {
        var (limb, above) = (Under(skin.Mesh, joint), skin.Told[skin.Mesh.Parents[joint]]);
        for (var k = 0; k < limb.Length; k++) limb[k] |= skin.Told[k] == above;
        return limb;
    }

    private static Corner? Measure(Skin skin, int joint, Vector3 axis, float bent)
    {
        var (mesh, above) = (skin.Mesh, skin.Told[skin.Mesh.Parents[joint]]);
        var (head, up, down) = (skin.Heads[joint], skin.Heads[above] - skin.Heads[joint], skin.Tails[joint] - skin.Heads[joint]);
        if (up.Length() < 0.01f * skin.Size || down.Length() < 0.01f * skin.Size) return null;
        var along = Vector3.Normalize(Vector3.Normalize(up) - Vector3.Normalize(down));
        // The outer side: away from where the lower end goes.
        var outer = -Vector3.Cross(axis, -along);
        outer = Vector3.Normalize(outer - along * Vector3.Dot(outer, along));
        var (top, bottom, length) = (Vector3.Dot(up, along), Vector3.Dot(down, along), up.Length() + down.Length());

        // What is the limb's: the bone above with what is told by it, and all below the joint.
        var (below, limb) = (Under(mesh, joint), Limb(skin, joint));
        var (share, own) = (Share(skin, below), Share(skin, limb));
        // The hinge moves only what hangs below it: each place goes over by its share.
        var turn = Matrix4x4.CreateFromAxisAngle(axis, bent * (MathF.PI / 180f));
        var posed = new Vector3[share.Length];
        for (var i = 0; i < posed.Length; i++) posed[i] = Vector3.Lerp(skin.Rest[i], head + Vector3.TransformNormal(skin.Rest[i] - head, turn), share[i]);
        Vector2 Flat(Vector3 p) => new(Vector3.Dot(p - head, along), Vector3.Dot(p - head, outer));

        Corner? best = null;
        var widest = 0f;
        foreach (var edges in Pieces(skin))
        {
            var (least, most) = (1f, 0f);
            foreach (var (a, _) in edges) if (own[a] > 0.5f && Flat(skin.Rest[a]).X is var high && high < top && high > bottom) (least, most) = (MathF.Min(least, share[a]), MathF.Max(most, share[a]));
            if (least > 0.2f || most < 0.8f) continue;
            if (Outline(edges, share, own, skin.Rest, posed, Flat, top, bottom, length) is not { } line || line.Wide <= widest) continue;
            if (Of(line.Still, line.Posed, length, bent) is not { } its) continue;
            widest = line.Wide;
            // As far as anything of it hangs on both.
            var reach = edges.Where(e => own[e.A] > 0.5f && share[e.A] is > 0.02f and < 0.98f).Select(e => Vector3.Distance(skin.Rest[e.A], head)).DefaultIfEmpty(0f).Max();
            best = new Corner(joint, above, its.Turns, its.Straight, its.Spread, line.Wide / length, bent, 0f, reach, length);
        }
        return best;
    }

    // The edges of each piece that hangs together.
    private static IEnumerable<(int A, int B)[]> Pieces(Skin skin)
    {
        var of = Enumerable.Range(0, skin.Rest.Length).ToArray();
        int Root(int i) { while (of[i] != i) i = of[i] = of[of[i]]; return i; }
        var edges = new HashSet<(int A, int B)>();
        for (var t = 0; t < skin.Corners.Length; t += 3)
            for (var e = 0; e < 3; e++)
            {
                var (a, b) = (skin.Corners[t + e], skin.Corners[t + (e + 1) % 3]);
                if (a == b) continue;
                edges.Add((Math.Min(a, b), Math.Max(a, b)));
                of[Root(a)] = Root(b);
            }
        return edges.SelectMany(e => new[] { e, (A: e.B, B: e.A) }).GroupBy(e => Root(e.A)).Select(g => g.ToArray());
    }

    // The outermost points of the piece, slice by slice from the bone above down, at rest and bent; null: it covers too little of the limb.
    private static (List<Vector2> Still, List<Vector2> Posed, float Wide)? Outline((int A, int B)[] edges, float[] share, float[] own, Vector3[] rest, Vector3[] posed, Func<Vector3, Vector2> flat, float top, float bottom, float length)
    {
        var step = length / Steps;
        var count = (int)((top - bottom) / step);
        var (outmost, inmost, n) = (new (float Out, Vector2 Still, Vector2 Posed)[count], new float[count], new int[count]);
        Array.Fill(outmost, (float.MinValue, default, default));
        Array.Fill(inmost, float.MaxValue);
        // Each edge is there both ways round: the one that goes down is taken.
        foreach (var (a, b) in edges)
        {
            var (p, q) = (flat(rest[a]), flat(rest[b]));
            if (p.X <= q.X) continue;
            for (var i = Math.Max(0, (int)MathF.Ceiling((top - p.X) / step)); i < count && top - i * step > q.X; i++)
            {
                var k = (p.X - (top - i * step)) / (p.X - q.X);
                if (own[a] + (own[b] - own[a]) * k <= 0.5f) continue;
                var at = Vector2.Lerp(p, q, k);
                n[i]++;
                inmost[i] = MathF.Min(inmost[i], at.Y);
                if (at.Y > outmost[i].Out) outmost[i] = (at.Y, at, flat(Vector3.Lerp(posed[a], posed[b], k)));
            }
        }
        int[] taken = [.. Enumerable.Range(0, count).Where(i => n[i] > 3)];
        if (taken.Length * step < Whole * length) return null;
        var wide = taken.Where(i => MathF.Abs(top - i * step) < 0.1f * length).Select(i => outmost[i].Out - inmost[i]).Order().ToArray();
        return wide.Length == 0 ? null : ([.. taken.Select(i => outmost[i].Still)], [.. taken.Select(i => outmost[i].Posed)], wide[wide.Length / 2]);
    }

    private static (float Turns, float Straight, float Spread)? Of(List<Vector2> rest, List<Vector2> posed, float length, float bent)
    {
        // Both at even steps along the bent one.
        var (step, a, b, gone) = (length / Steps, new List<Vector2>(), new List<Vector2>(), 0f);
        for (var i = 1; i < posed.Count; i++)
        {
            var far = Vector2.Distance(posed[i - 1], posed[i]);
            for (; a.Count * step < gone + far; ) { var k = (a.Count * step - gone) / far; a.Add(Vector2.Lerp(posed[i - 1], posed[i], k)); b.Add(Vector2.Lerp(rest[i - 1], rest[i], k)); }
            gone += far;
        }
        if (a.Count < Steps / 4) return null;
        var (now, was) = (Angles(a), Angles(b));
        var apart = now.Zip(was, (x, y) => MathF.Abs(x - y)).ToArray();
        // Where it is bent by half; and the first and the last sixth of the turn, what lies before and after them is straight.
        var half = Enumerable.Range(0, apart.Length).MinBy(i => MathF.Abs(apart[i] - bent / 2f));
        var first = Array.FindIndex(apart, x => x >= bent / 6f);
        var last = Array.FindIndex(apart, x => x >= bent * 5f / 6f);
        if (first < 0) return null;
        var straight = last < 0 ? 0f : MathF.Min(first, apart.Length - 1 - last) / (float)Steps;
        var (over, near, turns) = ((int)(Steps * Window), (int)(Steps * Near), 0f);
        for (var i = Math.Max(0, half - near - over); i + over < now.Length && i <= half + near; i++) turns = MathF.Max(turns, MathF.Abs(now[i + over] - now[i]));
        return (turns, straight, ((last < 0 ? apart.Length - 1 : last) - first) / (float)Steps);
    }

    // Which way a line goes at each place, degrees, without a jump at the half turn.
    private static float[] Angles(List<Vector2> line)
    {
        var angles = new float[line.Count - Tangent];
        for (var i = 0; i < angles.Length; i++)
        {
            var way = line[i + Tangent] - line[i];
            var angle = way.LengthSquared() < 1e-14f && i > 0 ? angles[i - 1] : MathF.Atan2(way.Y, way.X) * (180f / MathF.PI);
            angles[i] = i == 0 ? angle : angles[i - 1] + MathF.IEEERemainder(angle - angles[i - 1], 360f);
        }
        return angles;
    }

    // Those that are a hose, the roundest first. them: approved ones of its kind.
    public static List<Corner> Of(Game game, Model model, IEnumerable<Model> them)
    {
        var all = All(game, model);
        if (all.Count == 0) return [];
        var theirs = them.SelectMany(o => All(game, o).Select(c => (Name: ClipNames.Canonical(o.Skeleton.JointNames[c.Joint]), c.Turns))).ToLookup(c => c.Name, c => c.Turns);
        return [.. all.Select(c => theirs[ClipNames.Canonical(model.Skeleton.JointNames[c.Joint])].Order().ToArray() is { Length: > 0 } its ? c with { Theirs = its[(its.Length - 1) / 2] } : c).Where(c => c.Hose || c.Worse).OrderBy(c => c.Turns)];
    }

    // What was not so before, or is rounder by a tenth.
    public static List<Corner> New(Model after, List<Corner> now, Model before, List<Corner> was) =>
        [.. now.Where(c => !was.Exists(b => before.Skeleton.JointNames[b.Joint] == after.Skeleton.JointNames[c.Joint] && b.Turns < c.Turns * 1.1f))];

    public static (string Says, string Step, string Picture, Vector3 At) Describe(Game game, Model model, Corner c, bool twin)
    {
        var (names, at) = (model.Skeleton.JointNames, Skin.Of(model.Skeleton).Heads[c.Joint]);
        var (name, above) = (MeshWhole.LastOf(names[c.Joint]), MeshWhole.LastOf(names[c.Above]));
        var says = FormattableString.Invariant($"{name} bends like a hose: at {c.Bent:0} degrees there is no corner, its outer side turns only {c.Turns:0} degrees at its sharpest place")
            + (c.Theirs > 0f ? FormattableString.Invariant($", {c.Theirs:0} on the approved ones") : "")
            + FormattableString.Invariant($", the turn is spread over {c.Spread * c.Length * 100f:0.#} cm, and {c.Straight * c.Length * 100f:0.#} cm stay straight on its shorter side. {above} and {name} share too long a piece of it")
            + FormattableString.Invariant($"; near:{at.X:0.###},{at.Y:0.###},{at.Z:0.###},{c.Reach:0.##}");
        // Wholly on the lower bone an eighth of the limb below the joint: shorter gives no better corner and tears at the crook.
        var step = FormattableString.Invariant($"edit {model.Name} do=\"weights points near:{at.X:0.###},{at.Y:0.###},{at.Z:0.###},{c.Reach + 0.01f:0.##} bone:{above},{name} fade={above},{name} over={MathF.Max(c.Length / 8f, 0.002f):0.###}{(twin ? " both=on" : "")}\"");
        var way = !Skeleton.Of(game, model).Person ? "" : names[c.Joint].Contains("arm", StringComparison.OrdinalIgnoreCase) ? ":ahead view=left,right" : ":back view=left,right";
        return (says, step, FormattableString.Invariant($"look {model.Name} bend={name}:{c.Bent:0}{way} clay=true"), at);
    }
}
