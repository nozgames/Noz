//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Of the step `hem`: where each corner goes, and which shares it has there. How wide the bend at a joint is and how much more room the
//  cloth has round it can't be said beforehand: a narrow bend folds a wide sleeve inside out, a wide one draws it over the elbow. So
//  some twenty are bent on a copy as the test poses bend that joint, and the one with the least that comes through and folds over is taken.
//

using System.Numerics;
using MeshConvert.AutoRig;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class Steps
{
    // Over: metres a joint's bend goes over, 0 the shares it has. Room: metres more at the joint. Skin: what is under it bends with it.
    private readonly record struct HemWay(float Over, float Room, bool Skin);

    private sealed class HemPlan
    {
        private const int Rows = 80;                    // of a centimetre
        private static readonly float[] Overs = [0.12f, 0.16f, 0.2f, 0.25f, 0.3f], Rooms = [0f, 0.012f];

        private const float Peeps = 0.02f;              // m: so near the hem one sees what is under it

        private readonly HemCloth _c;
        private readonly float _longer, _start;
        private readonly float[] _level, _share, _s;    // by the way round; places: how much of it goes, where it comes to lie along the limb
        private readonly Vector3[] _at;                 // places, without more room at a joint
        private readonly (string Up, string Down, float At)[] _hinges;
        private readonly int[] _cloth, _skin;           // places: its own; the corners of what is under it
        private readonly (int A, int B, int C, Vector3 By, Vector3 Out, float Area)[] _spots;   // of what is under it, a centimetre apart: between which places
        private readonly (int A, int B, int C, Vector3 By, float Wide)[][] _lines; // of the skin along the limb, by the way round, a centimetre apart, out past the hem
        private readonly int[] _under;                  // faces: what it lies over
        private readonly MeshFace[] _all;
        private readonly (string Name, Dictionary<string, Matrix4x4> Bones)[] _poses, _tried;
        private readonly float _pushed;
        private readonly bool _bared;                   // shorter: under it there is nothing

        public HemPlan(HemCloth cloth, float longer, float wider, float start, float[] level)
        {
            (_c, _longer, _start, _level) = (cloth, longer, start, level);
            var (mesh, line, lies) = (cloth.Mesh, cloth.Line, cloth.Lies);
            _all = mesh.Faces.ToArray();
            _cloth = [.. Enumerable.Range(0, lies.Length).Where(p => cloth.Mine[p])];
            (_share, _s, _at) = (new float[lies.Length], [.. lies.Select(l => l.S)], [.. Enumerable.Range(0, lies.Length).Select(cloth.Rest)]);
            var radius = new float[lies.Length];
            foreach (var p in _cloth)
            {
                var (s, x, y) = lies[p];
                radius[p] = MathF.Sqrt(x * x + y * y);
                // Where its lining is made one with the skin, that holds it.
                if (cloth.Held[p] && !cloth.Outside[p]) continue;
                var hem = cloth.HemAt(p);
                var u = Math.Clamp((s - start) / MathF.Max(hem - MathF.Min(HemHigh, (hem - start) * 0.25f) - start, 1e-3f), 0f, 1f);
                _share[p] = u;
                _s[p] = s + (longer + HemCloth.Around(level, x, y)) * u;
                radius[p] = MathF.Max(radius[p] + wider * u * u * (3f - 2f * u), 0.005f);
            }

            // What it lies over, there where it comes to lie, and how far it has to go out for that.
            var under = Enumerable.Range(0, _all.Length).Select(f => !cloth.Faces[f] && cloth.Normals[f] != Vector3.Zero && _all[f].Vertices.All(v => (mesh.WeightsOf(v) ?? []).MaxBy(w => w.Weight) is { Bone: { } bone } && cloth.Limb.Contains(bone))
                && line.Of(Choice.Middle(mesh, _all[f])) is var m && Vector3.Dot(cloth.Normals[f], line.Out(m.S, m.X, m.Y)) > 0f).ToArray();
            var most = new float[HemCloth.Round];       // how far out the cloth is, so that a hand beside a hip is nothing it lies over
            foreach (var p in _cloth) if (_share[p] > 0f) most[Way(p)] = MathF.Max(most[Way(p)], radius[p]);
            var first = start - 0.02f;
            var push = new float[HemCloth.Round, Rows];
            if (under.Contains(true))
            {
                var skin = new float[HemCloth.Round, Rows];
                var tree = cloth.Of_.Tree(_all, under);
                Parallel.For(0, HemCloth.Round, a =>
                {
                    var far = (most[a] > 0f ? most[a] : most.Max()) + 0.03f;
                    for (var r = 0; r < Rows; r++)
                    {
                        var (from, way) = line.Ray(first + r * 0.01f, a * MathF.Tau / HemCloth.Round);
                        for (var (d, n) = (0f, 0); n < 12 && tree.Raycast(from + way * d, way, far - d, out var hit, out _); n++) skin[a, r] = d += hit + 1e-4f;
                    }
                });
                foreach (var p in _cloth)
                {
                    if (_share[p] <= 0f) continue;
                    var (a, r) = (Way(p), Math.Clamp((int)MathF.Round((_s[p] - first) * 100f), 0, Rows - 1));
                    var need = 0f;
                    for (var da = -1; da <= 1; da++) for (var dr = -1; dr <= 1; dr++) if (skin[(a + da + HemCloth.Round) % HemCloth.Round, Math.Clamp(r + dr, 0, Rows - 1)] is > 0f and var there) need = MathF.Max(need, there + Bare + (cloth.Outside[p] ? Sheet : 0f) - radius[p]);
                    push[a, r] = MathF.Max(push[a, r], need);
                }
                push = Spread(push);
            }
            if (longer < 0f)
            {
                var (tree, bare) = (cloth.Of_.Tree(_all, under), 0);
                for (var a = 0; a < HemCloth.Round; a++) { var (from, way) = line.Ray(cloth.Hem[a] + longer * 0.5f, a * MathF.Tau / HemCloth.Round); if (!tree.Raycast(from, way, 0.2f, out _, out _)) bare++; }
                _bared = bare > HemCloth.Round / 3;
            }
            foreach (var p in _cloth)
            {
                if (_share[p] <= 0f) continue;
                var more = Read(push, lies[p].X, lies[p].Y, (_s[p] - first) * 100f) * MathF.Min(_share[p] * 4f, 1f);
                _pushed = MathF.Max(_pushed, more);
                radius[p] += more;
                _at[p] = Out(p, radius[p]);
            }

            var last = _cloth.Max(p => _s[p]);
            _hinges = [.. cloth.Hinges().Where(h => h.At > start - 0.06f && h.At < last + 0.1f)];
            var its = Tree(v => _at[cloth.Place[v]]);
            var spots = new List<(int, int, int, Vector3, Vector3, float)>();
            for (var f = 0; f < _all.Length; f++)
            {
                if (!under[f]) continue;
                for (var (v, k) = (_all[f].Vertices, 1); k + 1 < v.Length; k++)
                {
                    var (a, b, c) = (cloth.Place[v[0]], cloth.Place[v[k]], cloth.Place[v[k + 1]]);
                    var (pa, pb, pc) = (_at[a], _at[b], _at[c]);
                    var n = Math.Clamp((int)MathF.Ceiling(MathF.Max(Vector3.Distance(pa, pb), MathF.Max(Vector3.Distance(pb, pc), Vector3.Distance(pc, pa))) * 100f), 1, 20);
                    var area = Vector3.Cross(pb - pa, pc - pa).Length() * 0.5f / (n * n);
                    for (var i = 0; i < n; i++)
                        for (var j = 0; j < 2 * (n - i) - 1; j++)
                        {
                            var by = new Vector3(i + (j % 2 == 0 ? 1 : 2) / 3f, j / 2 + (j % 2 == 0 ? 1 : 2) / 3f, 0f) / n;
                            by.Z = 1f - by.X - by.Y;
                            var p = pa * by.X + pb * by.Y + pc * by.Z;
                            var m = line.Of(p);
                            var o = line.Out(m.S, m.X, m.Y);
                            if (m.S > start && m.S < HemCloth.Around(cloth.Hem, m.X, m.Y) + longer + HemCloth.Around(level, m.X, m.Y) - Peeps && its.Raycast(p + o * 1e-4f, o, OverIt * 1.5f, out _, out _)) spots.Add((a, b, c, by, o, area));
                        }
                }
            }
            _spots = [.. spots];
            _skin = [.. spots.SelectMany(s => new[] { s.Item1, s.Item2, s.Item3 }).Distinct()];
            (_lines, _under) = ([], Numbers(under));
            if (under.Contains(true))
            {
                var tree = cloth.Of_.Tree(_all, under);
                var end = cloth.Hem.Max() + MathF.Max(longer, 0f) + 0.15f;
                var lines = new (int, int, int, Vector3, float)[HemCloth.Round][];
                Parallel.For(0, lines.Length, a =>
                {
                    var its = new List<(int, int, int, Vector3, float)>();
                    for (var s = start; s < end; s += 0.01f)
                    {
                        var (from, way) = line.Ray(s, a * MathF.Tau / HemCloth.Round);
                        var (far, f) = (0f, -1);
                        for (var n = 0; n < 12 && tree.Raycast(from + way * far, way, 0.2f - far, out var hit, out var on); n++) (far, f) = (far + hit + 1e-4f, on);
                        if (f < 0) continue;
                        var v = _all[f].Vertices;
                        for (var k = 1; k + 1 < v.Length; k++)
                        {
                            var (pa, pb, pc) = (mesh.Vertices[v[0]], mesh.Vertices[v[k]], mesh.Vertices[v[k + 1]]);
                            var n = Vector3.Cross(pb - pa, pc - pa);
                            var at = from + way * far;
                            var by = new Vector3(Vector3.Dot(Vector3.Cross(pc - pb, at - pb), n), Vector3.Dot(Vector3.Cross(pa - pc, at - pc), n), Vector3.Dot(Vector3.Cross(pb - pa, at - pa), n)) / MathF.Max(n.LengthSquared(), 1e-24f);
                            if (by.X < -0.01f || by.Y < -0.01f || by.Z < -0.01f) continue;
                            its.Add((cloth.Place[v[0]], cloth.Place[v[k]], cloth.Place[v[k + 1]], by, far * MathF.Tau / HemCloth.Round));
                            break;
                        }
                    }
                    lines[a] = [.. its];
                });
                _lines = lines;
            }
            _poses = [.. cloth.Of_.Bent?.Invoke() ?? []];
            _tried = Hardest();
        }

        // Its outside with the vertices where they are now.
        private MeshRayTree Tree(Func<int, Vector3> at, bool under = false)
        {
            var (corners, order, of) = (new List<Vector3>(), new List<int>(), new List<int>());
            for (var f = 0; f < _all.Length; f++)
            {
                if (!_c.Outer[f] && !(under && Array.BinarySearch(_under, f) >= 0)) continue;
                for (var (v, k) = (_all[f].Vertices, 1); k + 1 < v.Length; k++)
                {
                    corners.AddRange([at(v[0]), at(v[k]), at(v[k + 1])]);
                    order.AddRange([corners.Count - 3, corners.Count - 2, corners.Count - 1]);
                    of.Add(f);
                }
            }
            return new MeshRayTree(corners, order, of);
        }

        private int Way(int p) => (int)MathF.Round((MathF.Atan2(_c.Lies[p].Y, _c.Lies[p].X) / MathF.Tau + 1f) * HemCloth.Round) % HemCloth.Round;
        private Vector3 Radial(int p) => _c.Line.Out(_s[p], _c.Lies[p].X, _c.Lies[p].Y);
        private Vector3 Out(int p, float radius)
        {
            var (s, x, y) = _c.Lies[p];
            var r = MathF.Max(MathF.Sqrt(x * x + y * y), 1e-5f);
            // What of its place the frame there doesn't say, past a bend, goes along.
            var (now, then) = (_c.Line[_s[p]].Way, _c.Line[s].Way);
            return _c.Line.Place(_s[p], x / r * radius, y / r * radius) + now * Vector3.Dot(_c.Rest(p) - _c.Line.Place(s, x, y), then);
        }

        // The most round each place, eased: a cloth has no dents.
        private static float[,] Spread(float[,] from)
        {
            var (rounds, now) = (from.GetLength(0), from);
            for (var pass = 0; pass < 6; pass++)
            {
                var next = new float[rounds, Rows];
                for (var a = 0; a < rounds; a++)
                    for (var r = 0; r < Rows; r++)
                    {
                        var (most, sum, n) = (0f, 0f, 0);
                        for (var da = -1; da <= 1; da++) for (var dr = -1; dr <= 1; dr++) if (r + dr is >= 0 and < Rows and var q) (most, sum, n) = (MathF.Max(most, now[(a + da + rounds) % rounds, q]), sum + now[(a + da + rounds) % rounds, q], n + 1);
                        next[a, r] = pass < 3 ? most : sum / n;
                    }
                now = next;
            }
            return now;
        }

        private static float Read(float[,] grid, float x, float y, float row)
        {
            var a = (MathF.Atan2(y, x) / MathF.Tau + 1f) % 1f * HemCloth.Round;
            var (i, t) = ((int)a % HemCloth.Round, a - MathF.Floor(a));
            var r = Math.Clamp(row, 0f, Rows - 1.001f);
            var (j, w) = ((int)r, r - (int)r);
            float At(int a, int r) => grid[a % HemCloth.Round, r];
            return float.Lerp(float.Lerp(At(i, j), At(i + 1, j), t), float.Lerp(At(i, j + 1), At(i + 1, j + 1), t), w);
        }

        // ---- the ways it can be made ----

        // The poses that bend it most: of a joint it lies over the one next to a right angle and the farthest, else what turns the limb.
        private (string Name, Dictionary<string, Matrix4x4> Bones)[] Hardest()
        {
            if (_poses.Length == 0) return [];
            var bones = _c.Of_.Bones;
            float Turn((string Name, Dictionary<string, Matrix4x4> Bones) pose, string up, string down)
            {
                if (!pose.Bones.TryGetValue(up, out var a) || !pose.Bones.TryGetValue(down, out var b) || !Matrix4x4.Invert(a, out var back)) return 0f;
                var by = back * b;
                return MathF.Acos(Math.Clamp((by.M11 + by.M22 + by.M33 - 1f) * 0.5f, -1f, 1f)) * (180f / MathF.PI);
            }
            var its = new List<(string, Dictionary<string, Matrix4x4>)>();
            foreach (var (up, down, _) in _hinges) { its.Add(_poses.MinBy(p => MathF.Abs(Turn(p, up, down) - 90f))); its.Add(_poses.MaxBy(p => Turn(p, up, down))); }
            if (its.Count == 0)
                foreach (var root in _c.Chain.Length > 0 ? _c.Chain[..1] : bones.Where(b => _c.Limb.Contains(b.Name) && ClipNames.Canonical(b.Name).EndsWith("upleg", StringComparison.Ordinal)).Select(b => b.Name))
                    if (bones.Find(b => b.Name == root)?.Parent is { } up) its.AddRange(_poses.OrderByDescending(p => Turn(p, up, root)).Take(2));
            return [.. its.DistinctBy(p => p.Item1)];
        }

        public HemWay Try()
        {
            var ways = new List<HemWay> { new(0f, 0f, false) };
            if (_hinges.Length > 0 && _tried.Length > 0) ways.AddRange(from over in Overs from room in Rooms from skin in new[] { false, true } select new HemWay(over, room, skin));
            else if (_hinges.Length > 0) return new(0.2f, 0f, false);
            else return ways[0];
            // Skin that bends over much of its limb is a hose, not a joint.
            var bad = new float[ways.Count];
            Parallel.For(0, ways.Count, i => bad[i] = Judged(Bend(ways[i], _tried)) + (ways[i].Room * 400f + (ways[i].Skin ? 10f + MathF.Max(ways[i].Over - 0.12f, 0f) * 600f : 0f) + (ways[i].Over > 0f ? MathF.Abs(ways[i].Over - 0.16f) * 2f : 0f)));
            return ways[Array.IndexOf(bad, bad.Min())];
        }

        private static float Judged((float Through, float Folded)[] all) => all.Sum(a => a.Through + a.Folded * 0.2f);

        private Vector3 PlaceOf(HemWay way, int p)
        {
            if (way.Room <= 0f || !_c.Mine[p] || _share[p] <= 0f) return _at[p];
            var near = _hinges.Select(h => 1f - MathF.Min(MathF.Abs(_s[p] - h.At) / 0.1f, 1f)).DefaultIfEmpty(0f).Max();
            return _at[p] + Radial(p) * (way.Room * near * near * (3f - 2f * near) * MathF.Min(_share[p] * 4f, 1f));
        }

        private MeshWeight[]? SharesOf(HemWay way, int p)
        {
            var own = _c.Mesh.WeightsOf(_c.At[p][0]);
            if (way.Over <= 0f || _hinges.Length == 0) return own;
            float much;
            if (_c.Mine[p]) much = Eased(_share[p] * 2f);
            else if (way.Skin) much = Eased((_s[p] - _start) / 0.04f) * Eased((_c.HemAt(p) + _longer - 0.01f - _s[p]) / 0.05f);
            else return own;
            if (much <= 0f) return own;
            // Along the limb: whole on the bone there, over a joint from the one to the next.
            var its = new List<MeshWeight> { new(_hinges[0].Up, 1f) };
            foreach (var (up, down, at) in _hinges)
            {
                var past = Math.Clamp((_s[p] - at) / way.Over + 0.5f, 0f, 1f);
                if (past <= 0f) continue;
                its.Add(new(down, its[^1].Weight * past));
                its[^2] = its[^2] with { Weight = its[^2].Weight * (1f - past) };
            }
            return MeshFile.LerpWeights(own, MeshFile.NormaliseWeights([.. its.Where(w => w.Weight > 0f)]), much);
        }

        private static float Eased(float t) => Math.Clamp(t, 0f, 1f) is var x ? x * x * (3f - 2f * x) : 0f;

        // In each pose: square centimetres of what is under it that come through its outside, and of its faces that are turned inside out.
        private (float Through, float Folded)[] Bend(HemWay way, (string Name, Dictionary<string, Matrix4x4> Bones)[] poses, bool before = false)
        {
            var places = _cloth.Concat(_under.SelectMany(f => _all[f].Vertices).Select(v => _c.Place[v])).Distinct().ToArray();
            var (rest, shares) = (new Vector3[_at.Length], new MeshWeight[]?[_at.Length]);
            foreach (var p in places) (rest[p], shares[p]) = before ? (_c.Rest(p), _c.Mesh.WeightsOf(_c.At[p][0])) : (PlaceOf(way, p), SharesOf(way, p));
            // Only faces it changes.
            int[] faces = [.. Enumerable.Range(0, _all.Length).Where(f => _c.Faces[f] && _all[f].Vertices.Any(v => _share[_c.Place[v]] > 0f))];
            int[] corners = [.. faces.SelectMany(f => _all[f].Vertices.Select(v => _c.Place[v]))];
            var areas = faces.Select(f => Area(f, rest)).ToArray();
            return [.. poses.Select(pose =>
            {
                var now = new Vector3[rest.Length];
                Vector3 Go(int p, Vector3 at, bool way_)
                {
                    var sum = Vector3.Zero;
                    var all = 0f;
                    foreach (var w in shares[p] ?? []) if (pose.Bones.TryGetValue(w.Bone, out var m)) { sum += (way_ ? Vector3.TransformNormal(at, m) : Vector3.Transform(at, m)) * w.Weight; all += w.Weight; }
                    return all > 1e-6f ? sum / all : at;
                }
                foreach (var p in places) now[p] = Go(p, rest[p], false);
                var folded = 0f;
                for (var i = 0; i < faces.Length; i++)
                {
                    var turned = Vector3.Zero;
                    foreach (var v in _all[faces[i]].Vertices) turned += Go(_c.Place[v], areas[i], true);
                    if (Vector3.Dot(Area(faces[i], now), turned) < 0f) folded += areas[i].Length() * 0.5f;
                }
                var (tree, whole) = (Tree(v => now[_c.Place[v]]), Tree(v => now[_c.Place[v]], under: true));
                var through = 0f;
                foreach (var (a, b, c, by, way_, area) in _spots)
                {
                    var o = Go(a, way_, true) * by.X + Go(b, way_, true) * by.Y + Go(c, way_, true) * by.Z;
                    if (o.LengthSquared() < 1e-6f) continue;
                    o = Vector3.Normalize(o);
                    // In the crook skin lies on skin, and that is not seen.
                    if (!whole.Raycast(now[a] * by.X + now[b] * by.Y + now[c] * by.Z + o * 0.001f, o, 0.25f, out _, out _)) through += area;
                }
                // The limb goes out of it at the hem and nowhere before: else what lies between there and the hem hangs beside it.
                foreach (var its in _lines)
                    for (var i = 1; i < its.Length; i++)
                    {
                        Vector3 At((int A, int B, int C, Vector3 By, float Wide) l) => now[l.A] * l.By.X + now[l.B] * l.By.Y + now[l.C] * l.By.Z;
                        var (from, to) = (At(its[i - 1]), At(its[i]));
                        if (Vector3.Distance(from, to) is < 1e-5f or > 0.1f || !tree.Raycast(from, Vector3.Normalize(to - from), Vector3.Distance(from, to), out _, out var f, out var front) || front) continue;
                        var of = _all[f].Vertices.Average(v => _c.HemAt(_c.Place[v]) + _longer - _s[_c.Place[v]]);
                        through += its[i].Wide * MathF.Max(of, 0.01f);
                        break;
                    }
                return (through * 1e4f, folded * 1e4f);
            })];

            Vector3 Area(int f, Vector3[] at)
            {
                var (v, sum) = (_all[f].Vertices, Vector3.Zero);
                for (var i = 0; i < v.Length; i++) sum += Vector3.Cross(at[_c.Place[v[i]]] - at[_c.Place[v[0]]], at[_c.Place[v[(i + 1) % v.Length]]] - at[_c.Place[v[0]]]);
                return sum;
            }
        }

        private List<int>[]? _facesOf;
        private List<int> FacesOf(int v)
        {
            if (_facesOf == null)
            {
                var by = Enumerable.Range(0, _c.Place.Length).Select(_ => new List<int>()).ToArray();
                for (var f = 0; f < _all.Length; f++) foreach (var c in _all[f].Vertices) by[c].Add(f);
                _facesOf = by;
            }
            return _facesOf[v];
        }

        public MeshFile Made(HemWay way)
        {
            var (positions, weights) = (_c.Mesh.Vertices.ToArray(), new Dictionary<int, MeshWeight[]?>());
            foreach (var p in _cloth) if (_share[p] > 0f) foreach (var v in _c.At[p]) (positions[v], weights[v]) = (Rounded(PlaceOf(way, p)), SharesOf(way, p));
            if (way.Skin) foreach (var p in _skin) if (!_c.Mine[p]) foreach (var v in _c.At[p]) weights[v] = SharesOf(way, p);
            return _c.Mesh.WithVertices(positions).WithWeights(weights);
        }

        public string Says(HemWay way)
        {
            var limb = _c.Chain.Length > 0 ? $"round {string.Join(", ", _c.Chain.Where((b, i) => i == 0 || _hinges.Any(h => h.Down == b)).Select(MeshWhole.LastOf))}" : "round both legs";
            var said = FormattableString.Invariant($"a hem {limb}: {Of(_cloth.Count(p => _share[p] > 0f), "places")} go, from {(_start - _c.Hem.Min()) * -100f:0.#} cm over the hem on, the hem itself {_longer * 100f:0.#} cm along");
            if (_c.Along.Length > 0) said += $"; {_c.Along}";
            if (_pushed > 0.001f) said += FormattableString.Invariant($"; up to {_pushed * 1000f:0} mm farther out, over what is under it there");
            if (way.Over > 0f) said += FormattableString.Invariant($"; from {string.Join(" to ", _hinges.Select(h => MeshWhole.LastOf(h.Up)).Append(MeshWhole.LastOf(_hinges[^1].Down)))} over {way.Over * 100f:0} cm, all round alike{(way.Room > 0f ? $", {way.Room * 1000f:0} mm wider at the joint" : "")}{(way.Skin ? ", and the skin under it bends as it does" : "")}");
            if (_bared) said += "; NOTHING LIES UNDER IT where it was: the skin there was taken away, so one looks into an empty sleeve. `tube along=<bones> to=<name>` makes it, `take` brings it from another mesh";
            if (_poses.Length == 0) return said + "; no test poses, so nothing is known of it bent: look at it with bend=";
            var (was, now) = (Bend(way, _poses, before: true), Bend(way, _poses));
            // What was so before is none of its doing.
            var worst = Enumerable.Range(0, _poses.Length).Select(i => (_poses[i].Name, Now: now[i], Was: was[i])).Where(w => w.Now.Through + w.Now.Folded > MathF.Max(w.Was.Through + w.Was.Folded, 0f) + 0.5f).OrderByDescending(w => w.Now.Through + w.Now.Folded).ToArray();
            said += worst.Length == 0 ? $"; bent into all {_poses.Length} test poses: in none does more come through it or fold over than before"
                : $"; bent into {_poses.Length} test poses, worse than before in {Look.Few([.. worst.Select(w => FormattableString.Invariant($"`{w.Name}` {w.Now.Through:0.#} cm2 through, {w.Now.Folded:0.#} folded over (before {w.Was.Through:0.#}, {w.Was.Folded:0.#})"))], 4)}";
            return said;
        }
    }
}
