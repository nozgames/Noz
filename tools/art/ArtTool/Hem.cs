//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  hem plane:sleeve_* longer=10 wider=3 both=on: a sleeve, a trouser leg or a skirt made longer or shorter, wider or narrower, as one.
//
//  Its measure is the limb: how far along a line through its joints a place lies, which way round it and how far off. The outside is
//  named; its hem, the turn there and its lining are found and go along. All round the hem goes by the same way, so that one that lies on a slant
//  stays as even as it was, and what lies above goes less and less, to nothing where the sleeve closes round the limb. It is laid off what is
//  worn or bare under it there. Where it comes to lie over a joint its shares are those of its place along the limb, the same all round; how wide the bend is
//  is tried in the test poses that bend that joint, and the one is taken in which least comes through and folds over (HemTrial.cs).
//

using System.Numerics;
using MeshConvert.AutoRig;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class Steps
{
    // The test poses of its skeleton, each bone's way from rest into it.
    public Func<IReadOnlyList<(string Name, Dictionary<string, Matrix4x4> Bones)>>? Bent;

    private const float Bare = 0.004f, Sheet = 0.005f; // m: a cloth lies so far off what is under it, and its outside so far off its lining
    private const float OverIt = 0.06f;                 // m: what lies over a face no farther than this is its cloth
    private const float HemHigh = 0.015f;               // m: the hem itself, which keeps its height

    private void Hem(Words words)
    {
        var (longer, wider) = ((words.Number("longer") ?? 0f) * 0.01f, (words.Number("wider") ?? 0f) * 0.01f);
        if (words["longer"] == null && words["wider"] == null && !words.On("even")) throw new ArtException($"`{words.Text}`: hem needs longer= or wider=, centimetres along the limb and off it (-3: shorter, narrower), or even=on");
        if (MathF.Abs(longer) > 1f || MathF.Abs(wider) > 0.3f) throw new ArtException($"`{words.Text}`: longer= and wider= are centimetres: longer=10 wider=3");
        var from = words.Number("from");
        if (from is < 0f or > 0.95f) throw new ArtException($"`{words.Text}`: from= is where it begins to change, 0 where it closes round the limb to 1 at the hem: from=0.3");
        if (Bones.Count == 0) throw new ArtException($"`{words.Text}`: it has no bones");
        var named = Faces(words);
        _besides = "";                                 // each side has its own faces, none needs a twin
        var middle = MeshMiddle.Of(Mesh.Vertices);
        var all = Mesh.Faces.ToArray();
        var skirt = IsSkirt(named, all, middle);
        var sides = skirt ? [0] : new[] { 1, -1 }.Where(s => Numbers(named).Any(f => (Choice.Middle(Mesh, all[f]).X - middle) * s > OnMiddle)).ToArray();
        var (left, told) = (new List<int>(), new List<string>());
        HemWay? way = null;
        foreach (var side in sides)
        {
            var its = named.Select((n, f) => n && (side == 0 || (Choice.Middle(Mesh, all[f]).X - middle) * side > 0f)).ToArray();
            var cloth = HemCloth.Of(this, words, its, side, middle);
            var plan = cloth.Plan(words, longer, wider, from, words.On("even"));
            way ??= plan.Try();                         // both sides alike
            Mesh = plan.Made(way.Value);
            left.AddRange(Numbers(cloth.Faces));
            if (side == sides[0]) told.Add(plan.Says(way.Value));
        }
        _last = [.. left.Distinct().Order()];
        Said.Add($"{string.Join("; ", told)}{(sides.Length > 1 ? "; both sides alike" : "")}");
    }

    // Whether it goes round both legs as one: below where it ends in the middle neither side goes round its own leg.
    private bool IsSkirt(bool[] named, MeshFace[] all, float middle)
    {
        var its = Numbers(named).SelectMany(f => all[f].Vertices).Distinct().Select(v => Mesh.Vertices[v]).ToArray();
        var centre = its.Where(p => MathF.Abs(p.X - middle) < 0.02f).ToArray();
        if (centre.Length == 0 || !its.Any(p => p.X > middle + 0.03f) || !its.Any(p => p.X < middle - 0.03f)) return false;
        var low = centre.Min(p => p.Y) - 0.01f;
        foreach (var side in new[] { 1f, -1f })
        {
            var below = its.Where(p => p.Y < low && (p.X - middle) * side > 0f).ToArray();
            if (below.Length < 8) continue;
            var box = below.Aggregate(Box.Empty, (b, p) => b.With(p)).Middle;
            var ways = new bool[12];
            foreach (var p in below) ways[(int)((MathF.Atan2(p.Z - box.Z, p.X - box.X) / MathF.Tau + 1f) * 12f) % 12] = true;
            if (ways.Count(w => w) >= 11 && box.X * side > 0.04f && below.Min(p => (p.X - middle) * side) > 0.005f) return false;
        }
        return true;
    }

    // The line through a limb's joints, rounded where they bend, and round it a frame that is carried along.
    private sealed class LimbLine
    {
        private const float Step = 0.005f, Past = 0.3f;
        private const int Round = 6;                    // steps to each side a bend is rounded over
        public readonly List<(string Bone, float At)> Joints = [];
        private readonly Vector3[] _at, _way, _side, _ahead;

        public LimbLine(IReadOnlyList<(string Bone, Vector3 At)> joints, Vector3 end)
        {
            var corners = joints.Select(j => j.At).Append(end).ToList();
            var (first, last) = (Vector3.Normalize(corners[1] - corners[0]), Vector3.Normalize(corners[^1] - corners[^2]));
            corners.Insert(0, corners[0] - first * Past);
            corners.Add(corners[^1] + last * Past);
            var (line, far) = (new List<Vector3>(), 0f);
            for (var i = 1; i < corners.Count; i++)
            {
                var size = Vector3.Distance(corners[i - 1], corners[i]);
                if (i - 2 >= 0 && i - 2 < joints.Count) Joints.Add((joints[i - 2].Bone, far));
                for (var d = line.Count * Step - far; d < size; d += Step) line.Add(Vector3.Lerp(corners[i - 1], corners[i], d / size));
                far += size;
            }
            _at = new Vector3[line.Count];
            for (var i = 0; i < line.Count; i++)
            {
                var (sum, reach) = (Vector3.Zero, Math.Min(Round, Math.Min(i, line.Count - 1 - i)));
                for (var k = -reach; k <= reach; k++) sum += line[i + k];
                _at[i] = sum / (2 * reach + 1);
            }
            (_way, _side, _ahead) = (new Vector3[_at.Length], new Vector3[_at.Length], new Vector3[_at.Length]);
            for (var i = 0; i < _at.Length; i++)
            {
                _way[i] = Vector3.Normalize(_at[Math.Min(i + 1, _at.Length - 1)] - _at[Math.Max(i - 1, 0)]);
                var ahead = i > 0 ? _ahead[i - 1] : MathF.Abs(_way[0].Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitY;
                _ahead[i] = Vector3.Normalize(ahead - _way[i] * Vector3.Dot(ahead, _way[i]));
                _side[i] = Vector3.Cross(_way[i], _ahead[i]);
            }
        }

        public float Length => (_at.Length - 1) * Step;

        public (Vector3 At, Vector3 Way, Vector3 Side, Vector3 Ahead) this[float s]
        {
            get
            {
                var x = Math.Clamp(s / Step, 0f, _at.Length - 1.001f);
                var (i, t) = ((int)x, x - (int)x);
                return (Vector3.Lerp(_at[i], _at[i + 1], t), Vector3.Normalize(Vector3.Lerp(_way[i], _way[i + 1], t)), Vector3.Normalize(Vector3.Lerp(_side[i], _side[i + 1], t)), Vector3.Normalize(Vector3.Lerp(_ahead[i], _ahead[i + 1], t)));
            }
        }

        // Where a place is: along the line, across it both ways.
        public (float S, float X, float Y) Of(Vector3 p)
        {
            var (best, near) = (0, float.MaxValue);
            for (var i = 0; i < _at.Length; i++) if (Vector3.DistanceSquared(p, _at[i]) is var d && d < near) (best, near) = (i, d);
            var s = best * Step + Math.Clamp(Vector3.Dot(p - _at[best], _way[best]), -Step, Step);
            var (at, _, side, ahead) = this[s];
            return (s, Vector3.Dot(p - at, side), Vector3.Dot(p - at, ahead));
        }

        public Vector3 Place(float s, float x, float y) => this[s] is var f ? f.At + f.Side * x + f.Ahead * y : default;
        public Vector3 Out(float s, float x, float y) => this[s] is var f && MathF.Sqrt(x * x + y * y) is > 1e-6f and var r ? (f.Side * x + f.Ahead * y) / r : f.Side;
        public (Vector3 From, Vector3 Way) Ray(float s, float angle) => this[s] is var f ? (f.At, f.Side * MathF.Cos(angle) + f.Ahead * MathF.Sin(angle)) : default;
    }

    // A sleeve with all that is its own: faces of the mesh, places by where they lie along the limb.
    private sealed class HemCloth
    {
        public const int Round = 36;                    // ways round the limb its measures are taken

        public required Steps Of_;
        public required LimbLine Line;
        public required HashSet<string> Limb;           // its bones: the limb's, of a skirt both legs' and the hips
        public required string[] Chain;                 // along the line, from the trunk outward; none for a skirt
        public required bool[] Faces, Outer;            // all of it; its outside
        public required int[] Place;
        public required List<List<int>> At;
        public required (float S, float X, float Y)[] Lies;
        public required Vector3[] Normals;              // of faces
        public required bool[] Mine, Outside, Held;     // places: of the cloth, of its outside, of other things as well
        public required float[] Hem;                    // how far along it ends, by the way round
        public required float Closed;                   // from where on it goes round
        public required int Side;
        public string Along = "";                       // what was found and goes along
        public MeshFile Mesh => Of_.Mesh;
        public Vector3 Rest(int p) => Mesh.Vertices[At[p][0]];
        public float HemAt(int p) => Around(Hem, Lies[p].X, Lies[p].Y);

        public static float Around(float[] by, float x, float y)
        {
            var a = (MathF.Atan2(y, x) / MathF.Tau + 1f) % 1f * by.Length;
            var i = (int)a % by.Length;
            return float.Lerp(by[i], by[(i + 1) % by.Length], a - MathF.Floor(a));
        }

        public static HemCloth Of(Steps steps, Words words, bool[] named, int side, float middle)
        {
            var (mesh, bones, pairs) = (steps.Mesh, steps.Bones, steps.Pairs);
            var all = mesh.Faces.ToArray();
            var at = new List<List<int>>();
            var place = Blame.Weld(mesh, at);
            var normals = all.Select(f => MeshFile.IsFaceUsable(f, mesh.Vertices.Count) ? Choice.Normal(mesh, f) : Vector3.Zero).ToArray();
            MeshBone Bone(string name) => bones.Find(b => b.Name == name)!;
            Vector3 End(MeshBone b) => b.Head + Vector3.Transform(Vector3.UnitY * b.Length, MeshFile.BoneRestRotation(b));
            var short_ = bones.ToDictionary(b => b.Name, b => ClipNames.Canonical(b.Name), StringComparer.Ordinal);

            LimbLine line;
            string[] chain = [];
            var limb = new HashSet<string>(StringComparer.Ordinal);
            var sums = Numbers(named).SelectMany(f => all[f].Vertices).SelectMany(v => mesh.WeightsOf(v) ?? []).GroupBy(w => w.Bone).Select(g => (Bone: g.Key, Sum: g.Sum(w => w.Weight))).OrderByDescending(g => g.Sum).ToArray();
            if (sums.Length == 0) throw new ArtException($"`{words.Text}`: these hang on no bone, so there is no limb: `weights` first");
            if (side == 0)
            {
                var box = Numbers(named).SelectMany(f => all[f].Vertices).Aggregate(Box.Empty, (b, v) => b.With(mesh.Vertices[v]));
                var hips = bones.Find(b => short_[b.Name] == "hips")?.Head ?? box.Middle;
                line = new LimbLine([(sums[0].Bone, new Vector3(middle, box.Max.Y, hips.Z))], new Vector3(middle, box.Min.Y - 0.3f, hips.Z));
                foreach (var b in bones) if (sums.Any(s => s.Bone == b.Name) || short_[b.Name].EndsWith("leg", StringComparison.Ordinal)) limb.Add(b.Name);
            }
            else
            {
                // From the bone most of it hangs on up to the trunk, a collar bone is of the trunk, and from there out.
                int Sided(MeshBone b) => pairs.Side(pairs.Find(b.Name));
                if (Array.Find(sums, s => Sided(Bone(s.Bone)) != 0).Bone is not { } most) throw new ArtException($"`{words.Text}`: these hang most on {MeshWhole.LastOf(sums[0].Bone)}, which is of no limb: name the faces of a sleeve, a trouser leg or a skirt");
                var root = Bone(most);
                while (bones.Find(b => b.Name == root.Parent) is { } up && Sided(up) == Sided(root) && !short_[up.Name].EndsWith("shoulder", StringComparison.Ordinal)) root = up;
                int Deep(MeshBone b, int n = 0) => n > 60 ? 0 : bones.Where(c => c.Parent == b.Name).Select(c => Deep(c, n + 1)).DefaultIfEmpty(0).Max() + 1;
                var its = new List<MeshBone> { root };
                while (its.Count < 8 && !Ends(short_[its[^1].Name]) && bones.Where(c => c.Parent == its[^1].Name && Sided(c) == Sided(root)).MaxBy(c => Deep(c)) is { } next && Vector3.Distance(next.Head, its[^1].Head) > 0.02f) its.Add(next);
                line = new LimbLine([.. its.Select(b => (b.Name, b.Head))], End(its[^1]));
                chain = [.. its.Select(b => b.Name)];
                limb.Add(root.Name);
                for (var more = true; more;) { more = false; foreach (var b in bones) if (b.Parent != null && limb.Contains(b.Parent) && limb.Add(b.Name)) more = true; }
            }

            var lies = at.Select(p => line.Of(mesh.Vertices[p[0]])).ToArray();
            var middles = all.Select(f => line.Of(Choice.Middle(mesh, f))).ToArray();
            float Outward(int f) => Vector3.Dot(normals[f], line.Out(middles[f].S, middles[f].X, middles[f].Y));
            var out_ = Enumerable.Range(0, all.Length).Select(Outward).ToArray();
            var outer = named.Select((n, f) => n && out_[f] > 0.25f).ToArray();
            if (!outer.Contains(true)) throw new ArtException($"`{words.Text}`: none of these faces away from the limb: name the outside, what is under it is found");
            var tree = steps.Tree(all, outer);
            bool Covered(int f)
            {
                var (m, o) = (Choice.Middle(mesh, all[f]), line.Out(middles[f].S, middles[f].X, middles[f].Y));
                return tree.Raycast(m + o * 1e-4f, o, OverIt, out _, out _);
            }

            // All along their edges, so that no way round falls between two corners.
            IEnumerable<(float, float, float)> Edged(bool[] of) => Numbers(of).SelectMany(f => all[f].Vertices.Select((v, k) => MeshTopology.Key(v, all[f].Vertices[(k + 1) % all[f].Vertices.Length]))).Distinct()
                .SelectMany(e => Enumerable.Range(0, 6).Select(k => line.Of(Vector3.Lerp(mesh.Vertices[e.Item1], mesh.Vertices[e.Item2], k / 5f))));

            // Where the named ends all round, then on from there: a band of another plane, the turn, the lining. The skin faces out from under it.
            var ends = Farthest(Edged(outer), MathF.Max)!;
            var starts = Farthest(Edged(outer), MathF.Min)!;
            var open = new Dictionary<int, List<int>>();
            for (var f = 0; f < all.Length; f++) foreach (var v in all[f].Vertices) (open.TryGetValue(place[v], out var list) ? list : open[place[v]] = []).Add(f);
            IEnumerable<int> Beside(int f)
            {
                foreach (var v in all[f].Vertices.Select(v => place[v]).Distinct())
                    foreach (var o in open[v]) if (o != f && all[o].Vertices.Count(w => all[f].Vertices.Any(x => place[x] == place[w])) >= 2) yield return o;
            }
            var faces = (bool[])named.Clone();
            float Beyond(int f) => middles[f].S - Around(ends, middles[f].X, middles[f].Y);
            var (band, skin) = (new HashSet<int>(), false);
            var queue = new Queue<int>(Numbers(outer));
            while (queue.TryDequeue(out var f))
                foreach (var o in Beside(f))
                {
                    if (faces[o] || band.Contains(o) || out_[o] < 0.5f || Beyond(o) < -0.004f || Covered(o)) continue;
                    if (Beyond(o) > OverIt) { skin = true; continue; }
                    band.Add(o);
                    queue.Enqueue(o);
                }
            if (!skin) foreach (var f in band) faces[f] = outer[f] = true;
            tree = steps.Tree(all, outer);
            if (band.Count > 0 && !skin) ends = Farthest(Edged(outer), MathF.Max)!;
            queue = new Queue<int>(Numbers(faces));
            var top = starts.Min();
            while (queue.TryDequeue(out var f))
                foreach (var o in Beside(f))
                {
                    if (faces[o] || middles[o].S < top) continue;
                    var covered = Covered(o);
                    var turn = !covered && Beyond(o) > -HemHigh && out_[o] < 0.6f && (out_[o] < 0f || Vector3.Dot(normals[o], line[middles[o].S].Way) > 0.4f);
                    if (!(covered && out_[o] < 0.25f) && !turn) continue;
                    faces[o] = true;
                    queue.Enqueue(o);
                }
            // A lining that hangs together with nothing; what faces inward of a hand is a finger.
            var arm = chain.Length == 0 ? limb : [.. chain.Where(b => !Ends(short_[b]))];
            for (var f = 0; f < all.Length; f++)
                if (!faces[f] && normals[f] != Vector3.Zero && out_[f] < -0.25f && middles[f].S >= top && Hangs(f) && Covered(f) && Most(f, arm)) faces[f] = true;
            bool Hangs(int f) => Most(f, limb);
            bool Most(int f, HashSet<string> on) => all[f].Vertices.All(v => (mesh.WeightsOf(v) ?? []).MaxBy(w => w.Weight) is { Bone: { } bone } && on.Contains(bone));
            // Hanging together by itself it goes whole, the sides of a rip and what wasn't named too, unless what it hangs together with is skin.
            var shell = (bool[])faces.Clone();
            queue = new Queue<int>(Numbers(shell));
            while (queue.TryDequeue(out var f))
                foreach (var o in Beside(f)) if (!shell[o] && middles[o].S >= top && Hangs(o) && (side == 0 || (Choice.Middle(mesh, all[o]).X - middle) * side > 0f)) { shell[o] = true; queue.Enqueue(o); }
            var (whole, body) = (0f, 0f);
            foreach (var f in Numbers(shell)) { var area = Choice.Area(mesh, all[f]).Length(); whole += area; if (!faces[f] && out_[f] > 0.25f && (Covered(f) || Beyond(f) > OverIt)) body += area; }
            if (body < whole * 0.1f)
            {
                // What of its outside wasn't named: the inner side of a leg with a name of its own.
                foreach (var f in Numbers(shell)) if (!faces[f] && out_[f] > 0.25f && !Covered(f)) outer[f] = true;
                faces = shell;
                (tree, starts) = (steps.Tree(all, outer), Farthest(Edged(outer), MathF.Min)!);
            }
            var inside = Enumerable.Range(0, all.Length).Any(f => faces[f] && !outer[f]);
            if (skin && !inside) throw new ArtException($"`{words.Text}`: this has no end of its own, what is beyond goes on in the same skin: its border alone is moved, `border <plane>/<plane> to={(chain.Length > 0 ? MeshWhole.LastOf(chain[Math.Min(1, chain.Length - 1)]) : "LeftUpLeg")}@0.5`");

            var (mine, outside, held) = (new bool[at.Count], new bool[at.Count], new bool[at.Count]);
            for (var f = 0; f < all.Length; f++)
                foreach (var v in all[f].Vertices)
                {
                    if (faces[f]) mine[place[v]] = true; else if (out_[f] > 0.25f && Hangs(f) && tree.Raycast(Choice.Middle(mesh, all[f]), line.Out(middles[f].S, middles[f].X, middles[f].Y), OverIt, out _, out _)) held[place[v]] = true;
                    if (outer[f]) outside[place[v]] = true;
                }
            var hem = Farthest(Edged(faces), MathF.Max)!;
            var parts = mesh.Groups.SelectMany(g => g.Faces.Select(_ => g.Part ?? "")).ToArray();
            string[] along = [.. Enumerable.Range(0, all.Length).Where(f => faces[f] && !named[f]).Select(f => all[f].Plane is { Length: > 0 } plane ? plane : parts[f].Length > 0 ? parts[f] : all[f].Gradient).GroupBy(n => n).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} {g.Count()}")];
            return new HemCloth
            {
                Of_ = steps, Line = line, Limb = limb, Chain = chain, Faces = faces, Outer = outer, Place = place, At = at, Lies = lies, Normals = normals, Mine = mine, Outside = outside,
                Held = held, Hem = hem, Closed = starts.Max(), Side = side, Along = along.Length > 0 ? $"found and taken along: {Look.Few(along, 8)} faces" : "",
            };
        }

        private static bool Ends(string bone) => bone.EndsWith("hand", StringComparison.Ordinal) || bone.EndsWith("foot", StringComparison.Ordinal);

        // By the way round; a way without any takes after those beside it.
        private static float[]? Farthest(IEnumerable<(float S, float X, float Y)> places, Func<float, float, float> of)
        {
            var by = new float[Round];
            Array.Fill(by, float.NaN);
            foreach (var (s, x, y) in places)
            {
                var i = (int)MathF.Round((MathF.Atan2(y, x) / MathF.Tau + 1f) * Round) % Round;
                by[i] = float.IsNaN(by[i]) ? s : of(by[i], s);
            }
            if (by.All(float.IsNaN)) return null;
            var full = new float[Round];
            for (var i = 0; i < Round; i++)
            {
                full[i] = by[i];
                if (!float.IsNaN(by[i])) continue;
                var (a, b) = (1, 1);
                while (float.IsNaN(by[(i - a + Round * 2) % Round])) a++;
                while (float.IsNaN(by[(i + b) % Round])) b++;
                full[i] = float.Lerp(by[(i - a + Round * 2) % Round], by[(i + b) % Round], a / (float)(a + b));
            }
            return full;
        }

        // Where a joint of the limb lies, for what the cloth may bend with: not a hand's or a foot's.
        public IEnumerable<(string Up, string Down, float At)> Hinges()
        {
            for (var i = 1; i < Chain.Length; i++)
                if (!Ends(ClipNames.Canonical(Chain[i]))) yield return (Chain[i - 1], Chain[i], Line.Joints[i].At);
        }

        public HemPlan Plan(Words words, float longer, float wider, float? from, bool even)
        {
            var end = Hem.Min();
            var span = end - Closed;
            if (span < 0.01f) throw new ArtException(FormattableString.Invariant($"`{words.Text}`: it goes nowhere all round the limb: name the whole of it, front, back and inside"));
            var start = Closed + span * (from ?? (longer < 0f ? 0.1f : 0.25f));
            if (longer < 0f && end - start + longer < 0.15f * (end - start)) throw new ArtException(FormattableString.Invariant($"`{words.Text}`: from where it closes round the limb to its hem it is {span * 100f:0.#} cm, {(end - start) * 85f:0.#} at most can go{(from == null ? "" : " with this from=")}"));
            var level = Hem.Average();
            return new HemPlan(this, longer, wider, start, even ? [.. Hem.Select(h => level - h)] : new float[Round]);
        }
    }
}
