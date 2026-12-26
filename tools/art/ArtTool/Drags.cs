//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What a raised arm draws along: the flank, the belly and the far side of the chest that hang on the upper arm, and swell out or lift
//  with it. Each arm is turned by itself from rest by 90 degrees, ahead and aside. Near the joint some give is right, and what the collar
//  bone carries is right too (Shoulder): neither is asked. Nor is a sleeve, however wide: it goes round the arm (Round). Told is what a place as large as a palm's half moves at least: a corner or two
//  are no flank. A person's: which joints of another skeleton lie in a trunk nobody says.
//

using System.Numerics;
using System.Runtime.CompilerServices;
using MeshConvert.AutoRig;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

// Moves: m, by Size of the skin and more. Area: m2 that go along by a third of the limit. On: what they hang on, the arm's bone and those below it.
public sealed record Drag(int Joint, string Way, float Moves, float Area, Vector3 At, float Reach, int[] On, float Height)
{
    private const float Far = 0.08f, Size = 9e-4f;      // of the height, 15 cm on a person, from the joint on; of its square, 30 cm2
    private const float Most = 0.022f;                  // of the height: 4 cm. On sound shoulders and stiff ones it is 2.5 at most

    private static readonly ConditionalWeakTable<Model, List<Drag>> Known = [];
    private static readonly (string Joint, string Next, int Side)[] Limbs = [("leftarm", "leftforearm", 1), ("rightarm", "rightforearm", -1)];

    // Each arm the way it draws most.
    public static List<Drag> All(Game game, Model model)
    {
        if (!model.Rigged || model.Skeleton.Vertices.Length == 0 || Skeleton.Of(game, model) is { Person: false } or { Stiff: true }) return [];
        if (Known.TryGetValue(model, out var known)) return known;
        var (skin, found) = (Skin.Of(model.Skeleton), new List<Drag>());
        foreach (var (name, next, side) in Limbs)
        {
            var (j, n) = (Array.IndexOf(skin.Canonical, name), Array.IndexOf(skin.Canonical, next));
            if (j < 0 || n < 0) continue;
            var (head, elbow) = (skin.Heads[j], skin.Heads[n]);
            var down = Vector3.Normalize(elbow - head);
            var under = Corner.Under(skin.Mesh, j);
            if (Reworked.Of(model) is { } was && was.Spares(under) && Skin.Of(was.From.Skeleton).Radius[j] == skin.Radius[j]) { found.AddRange(All(game, was.From).Where(d => d.Joint == j)); continue; }
            var share = Corner.Share(skin, under);
            // The trunk: what hangs on the limb by less than half; and what hangs on it by more and lies beside the upper bone, twice as far off as the limb is thick.
            bool Trunk(Vector3 p, float its)
            {
                if (Vector3.Distance(p, head) < Far * skin.Height) return false;
                var t = Vector3.Dot(p - head, down) / Vector3.Distance(elbow, head);
                return its < 0.5f || t < 1f && Vector3.Distance(p, head + (elbow - head) * MathF.Max(t, 0f)) > 2f * skin.Radius[j];
            }
            var own = Round(skin, head, elbow);
            Drag? most = null;
            foreach (var (way, to) in new[] { ("ahead", Vector3.UnitZ), (side > 0 ? "left" : "right", Vector3.UnitX * side) })
            {
                var axis = Vector3.Cross(down, Vector3.Transform(to, Matrix4x4.CreateRotationY(Model.Front * (MathF.PI / 180f))));
                if (axis.Length() < 0.1f) continue;
                var turn = Matrix4x4.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.PI / 2f);
                var moved = new List<(float Far, float Area, Vector3 At, int Face)>();
                for (var t = 0; t < skin.Count; t++)
                {
                    var (a, b, c) = (skin.Corners[t * 3], skin.Corners[t * 3 + 1], skin.Corners[t * 3 + 2]);
                    var (middle, its) = ((skin.Rest[a] + skin.Rest[b] + skin.Rest[c]) / 3f, (share[a] + share[b] + share[c]) / 3f);
                    if (its > 0.01f && Trunk(middle, its) && !own[t]) moved.Add((its * Vector3.Distance(Vector3.TransformNormal(middle - head, turn), middle - head), skin.Area(skin.Rest, t), middle, t));
                }
                moved.Sort((x, y) => y.Far.CompareTo(x.Far));
                var (much, area) = (0f, 0f);
                foreach (var m in moved) if ((area += m.Area) >= Size * skin.Height * skin.Height) { much = m.Far; break; }
                if (most != null && much <= most.Moves) continue;
                var along = moved.Where(m => m.Far > Most / 3f * skin.Height).ToArray();
                var sum = along.Sum(m => m.Area);
                var at = sum > 0f ? along.Aggregate(Vector3.Zero, (s, m) => s + m.At * m.Area) / sum : head;
                most = new Drag(j, way, much, sum, at, along.Select(m => Vector3.Distance(m.At, at)).DefaultIfEmpty(0f).Max(), Held(skin, along.Select(m => m.Face), under), skin.Height);
            }
            if (most != null) found.Add(most);
        }
        Known.AddOrUpdate(model, found);
        return found;
    }

    private const float Slice = 0.004f;                 // of the height, 7 mm on a person: so far apart the arm is cut across
    private const int Ways = 36, Closed = 32;           // round the bone, and so many of them a line has to go to be round it

    // What lies round the arm and not round the trunk: a sleeve however wide, its lining and its hem. Cut across the upper bone, the line it lies on
    // goes all round that bone and not round the spine; a flank's goes round the spine, and that of an armpit round both.
    private static bool[] Round(Skin skin, Vector3 head, Vector3 elbow)
    {
        var round = new bool[skin.Count];
        var (hips, neck) = (Array.IndexOf(skin.Canonical, "hips"), Array.IndexOf(skin.Canonical, "neck"));
        var (along, length) = (Vector3.Normalize(elbow - head), Vector3.Distance(elbow, head));
        var (right, up) = (Vector3.Normalize(Vector3.Cross(along, MathF.Abs(along.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX)), Vector3.Zero);
        up = Vector3.Cross(along, right);
        var far = skin.Rest.Select(p => Vector3.Dot(p - head, along)).ToArray();
        var (parts, cuts, ends) = (new Dictionary<(int, int), int>(), new List<(int Triangle, Vector2 A, Vector2 B, int Part)>(), new Vector2[3]);
        for (var at = 0f; at < length; at += Slice * skin.Height)
        {
            parts.Clear();
            cuts.Clear();
            var above = new List<int>();
            int Top(int i) { while (above[i] != i) i = above[i] = above[above[i]]; return i; }
            int Of((int, int) edge) { if (!parts.TryGetValue(edge, out var part)) { parts[edge] = part = above.Count; above.Add(part); } return part; }
            for (var t = 0; t < skin.Count; t++)
            {
                var (count, one) = (0, -1);
                for (var e = 0; e < 3; e++)
                {
                    var (a, b) = (skin.Corners[t * 3 + e], skin.Corners[t * 3 + (e + 1) % 3]);
                    if (far[a] < at == far[b] < at) continue;
                    var p = Vector3.Lerp(skin.Rest[a], skin.Rest[b], (at - far[a]) / (far[b] - far[a])) - head;
                    ends[count++] = new(Vector3.Dot(p, right), Vector3.Dot(p, up));
                    var part = Of((Math.Min(a, b), Math.Max(a, b)));
                    if (one < 0) one = part; else above[Top(one)] = Top(part);
                }
                if (count == 2) cuts.Add((t, ends[0], ends[1], one));
            }
            Vector2? spine = null;
            if (hips >= 0 && neck >= 0 && skin.Heads[neck] - skin.Heads[hips] is var trunk && Vector3.Dot(trunk, along) is var steep && MathF.Abs(steep) > 0.2f * trunk.Length())
                spine = skin.Heads[hips] + trunk * ((at - Vector3.Dot(skin.Heads[hips] - head, along)) / steep) - head is var s ? new(Vector3.Dot(s, right), Vector3.Dot(s, up)) : null;
            foreach (var line in cuts.GroupBy(c => Top(c.Part)))
                if (Goes(line, Vector2.Zero) && !(spine is { } middle && Goes(line, middle))) foreach (var cut in line) round[cut.Triangle] = true;
        }
        // A small one between two cuts goes with those that touch it.
        var touched = new bool[skin.Rest.Length];
        for (var t = 0; t < skin.Count; t++) if (round[t]) for (var e = 0; e < 3; e++) touched[skin.Corners[t * 3 + e]] = true;
        return [.. round.Select((r, t) => r || touched[skin.Corners[t * 3]] && touched[skin.Corners[t * 3 + 1]] && touched[skin.Corners[t * 3 + 2]])];

        static bool Goes(IEnumerable<(int Triangle, Vector2 A, Vector2 B, int Part)> line, Vector2 middle)
        {
            Span<bool> ways = stackalloc bool[Ways];
            foreach (var (_, a, b, _) in line)
            {
                var (from, to) = (MathF.Atan2(a.Y - middle.Y, a.X - middle.X), MathF.Atan2(b.Y - middle.Y, b.X - middle.X));
                var by = MathF.IEEERemainder(to - from, MathF.Tau);
                var steps = (int)(MathF.Abs(by) / MathF.Tau * Ways * 2f) + 1;
                for (var i = 0; i <= steps; i++) ways[(int)((from + by * i / steps) / MathF.Tau * Ways + 2 * Ways) % Ways] = true;
            }
            var count = 0;
            foreach (var way in ways) if (way) count++;
            return count >= Closed;
        }
    }

    // The bones of the limb that some corner of these faces hangs on.
    private static int[] Held(Skin skin, IEnumerable<int> faces, bool[] under)
    {
        var on = new SortedSet<int>();
        foreach (var t in faces)
            for (var e = 0; e < 3; e++)
            {
                ref readonly var v = ref skin.Mesh.Vertices[skin.First[skin.Corners[t * 3 + e]]];
                for (var k = 0; k < 4; k++) if (v.Weights[k] > 0.001f && under[v.GetJoint(k)]) on.Add(v.GetJoint(k));
            }
        return [.. on];
    }

    public static List<Drag> Of(Game game, Model model) => [.. All(game, model).Where(d => d.Moves > Most * d.Height).OrderByDescending(d => d.Moves)];

    // What was not so before, or moves further by a quarter.
    public static List<Drag> New(Model after, List<Drag> now, Model before, List<Drag> was) =>
        [.. now.Where(d => !was.Exists(b => before.Skeleton.JointNames[b.Joint] == after.Skeleton.JointNames[d.Joint] && b.Moves * 1.25f > d.Moves))];

    public static (string Says, string Step, string Picture, Vector3 At) Describe(Model model, Drag d, bool twin)
    {
        var name = MeshWhole.LastOf(model.Skeleton.JointNames[d.Joint]);
        var bones = string.Join(',', d.On.Select(k => MeshWhole.LastOf(model.Skeleton.JointNames[k])));
        var place = FormattableString.Invariant($"near:{d.At.X:0.###},{d.At.Y:0.###},{d.At.Z:0.###},{d.Reach + 0.01f:0.##}");
        var says = FormattableString.Invariant($"{name} draws the trunk along: turned 90 degrees {(d.Way == "ahead" ? "ahead" : "aside")} it moves {d.Area * 1e4f:0} cm2 of the trunk away from its joint, by {d.Moves * 100f:0.#} cm")
            + $". That skin hangs on {bones} and should hang on the trunk alone; {place}";
        // Off the limb, which leaves a hard border at the armhole; that is smoothed, and only where some give is right.
        var (both, joint) = (twin ? " both=on" : "", Skin.Of(model.Skeleton).Heads[d.Joint]);
        var step = $"edit {model.Name} do=\"weights points {place} not:bone:{name} without={bones}{both}\" " + FormattableString.Invariant($"do=\"weights points near:{joint.X:0.###},{joint.Y:0.###},{joint.Z:0.###},{Far * d.Height:0.##} smooth=6{both}\"");
        return (says, step, $"look {model.Name} bend={name}:90:{d.Way} clay=true", d.At);
    }
}
