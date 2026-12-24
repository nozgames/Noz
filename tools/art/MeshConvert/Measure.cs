//
//  `MeshConvert measure <mesh> [what]`: the numbers agents measured with throwaway scripts (a regex
//  over the .mesh's `v x y z { w Bone w }` lines), as one command with JSON: bounds (whole, of a
//  selection, by part or by bone), extents in bands along an axis or a bone, an item's distance off
//  a body's skin by region (the standoff), vertices' weights (a selection's, or the ones nearest a
//  point), the distance between two meshes or parts, the joints, the faces (by corners, gradients,
//  parts, edges, planarity, duplicates and fan triangle quality). Any .mesh: static, rigged, a worn item
//  (on its body's bones), a kit (as drawn); posed by --pose or --clip <name>@<frame> where it has
//  bones. Selections are read at rest; the numbers are of the pose.
//
//  Selection (`--select`, `;` joins, every one must hold): all | sphere x y z r | box x0 y0 z0 x1 y1 z1
//  | above <y|Joint> | below <y|Joint> | side left|right | plane x y z nx ny nz (the side the normal
//  points to) | part <n> (connected, 0 the largest) | bone <Bone[,Bone*]> (its largest weight) |
//  weight <Bone> <least> | gradient <name> (corners of its faces).
//

using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using MeshConvert.Garment;

namespace MeshConvert;

public sealed class MeasureMesh
{
    public string Path = "";
    public RigFile File = new();
    public RigMesh Mesh = new();
    public Rigged? Rig;                     // bones: a rigged mesh, a worn item (its body's), a kit
    public Vector3[] P = [];                // welded vertices as measured (posed when asked)
    public Vector3[]? Heads, Tails;         // the bones as measured
    public string Stance = "rest";
    private GarmentMesh? _parts;
    private DrawnSurface? _drawn;           // loaded with drawnOnly: File and Mesh hold its faces alone
    private (int A, int B, int C)[]? _tris;
    private int[] _triFace = [];

    public GarmentMesh Parts => _parts ??= GarmentMesh.Build(File, Mesh);

    // The surface as the importer cuts it (Mesh.Tris are the rig's fans, which leave a concave face).
    public (int A, int B, int C)[] Tris
    {
        get
        {
            if (_tris != null) return _tris;
            var (tris, face) = DrawnSurface.Triangles(Mesh, File.Faces);
            _triFace = [.. face];
            return _tris = [.. tris];
        }
    }

    // The face triangle `t` of Tris came from.
    public DrawnFace Source(int t) => Tris.Length > t && _drawn is { } d ? d.Sources[_triFace[t]] : new("", "", _triFace[t], 0);

    public string BodyPath => Worn.Read(Path)?.BodyPath ?? Path;

    public Placement Place = Placement.None;

    // `spec`: a file, or a file placed (`<mesh>@x,y,z[,yaw]`, `<mesh>@<box.json>`; Placement.cs);
    // `place` (--place) puts it there instead. Placed after the pose: the numbers are of the model
    // where it is put, its selections read on the file as it is. `drawnOnly`: without the parts that
    // are never drawn (role=collision, shot), also for `part <n>` and `gradient`.
    public static MeasureMesh Load(string spec, string? pose = null, string? clip = null, string? posesFile = null, Placement? place = null, bool drawnOnly = false, bool props = false)
    {
        var (path, at) = Placement.Split(spec);
        var m = LoadFile(path, pose, clip, posesFile, drawnOnly, props);
        if ((place ?? at) is { IsNone: false } p) m.PlaceAt(p);
        else if ((place ?? at) is { } none) m.Place = none;
        return m;
    }

    public void PlaceAt(Placement p)
    {
        Place = p;
        P = (Vector3[])P.Clone();
        p.ApplyAll(P);
        if (Heads != null) { Heads = (Vector3[])Heads.Clone(); p.ApplyAll(Heads); }
        if (Tails != null) { Tails = (Vector3[])Tails.Clone(); p.ApplyAll(Tails); }
    }

    private static MeasureMesh LoadFile(string path, string? pose, string? clip, string? posesFile, bool drawnOnly, bool props)
    {
        if (!System.IO.File.Exists(path)) throw new ArgumentException($"no {path}");
        var m = new MeasureMesh { Path = System.IO.Path.GetFullPath(path) };
        var worn = Worn.Read(path);
        var file = worn == null ? RigFile.Parse(System.IO.File.ReadAllText(path), path) : null;
        if (worn != null || file!.HasBones)
        {
            m.Rig = Rigged.Load(path);
            m.File = m.Rig.File;
            m.Mesh = m.Rig.Mesh;
            m.Heads = m.Rig.Head;
            m.Tails = m.Rig.Tail;
        }
        else
        {
            m.File = file!;
            m.Mesh = RigMesh.Build(file!.Vertices, file.Faces);
        }
        if (drawnOnly) m.KeepDrawn(worn);
        if (props && worn is { IsKit: true }) m.WithProps(clip);
        m.P = m.Mesh.P;
        if (pose == null && clip == null) return m;
        if (m.Rig == null) throw new ArgumentException($"{System.IO.Path.GetFileName(path)} has no bones: --pose and --clip need a rigged mesh, a worn item or a kit");
        m.Pose(pose, clip, posesFile);
        return m;
    }

    // A kit with what it holds and carries joined (Held.cs), but a thrown prop that is out of the
    // hand at the clip's frame.
    private void WithProps(string? clip)
    {
        List<HeldProp> props;
        if (clip == null) props = Held.Drawn(Path, Rig!);
        else
        {
            var (name, frame) = ClipFrame(clip);
            var file = ClipPlayback.Resolve(Path, name);
            var end = MeshConvert.Rig.RigMath.ReadAnim(file.Path).End;
            props = Held.Drawn(Path, Rig!, name, ClipSource.ReadMarkers(file.Path), Math.Clamp(frame, 0, end), end);
        }
        if (props.Count == 0) return;
        Rig = Held.With(Rig!, props);
        File = Rig.File;
        Mesh = Rig.Mesh;
        Heads = Rig.Head;
        Tails = Rig.Tail;
    }

    // `<clip>[@<frame>]`.
    public static (string Name, int Frame) ClipFrame(string clip)
    {
        var at = clip.LastIndexOf('@');
        return at > 0 ? (clip[..at], int.Parse(clip[(at + 1)..], CultureInfo.InvariantCulture)) : (clip, 0);
    }

    // The same vertices with the drawn faces alone. Built on a file read again: a loaded rig is shared.
    private void KeepDrawn(Worn? worn)
    {
        var kit = worn is { IsKit: true } ? worn.Compose() : null;
        _drawn = kit != null ? DrawnSurface.Kit(kit) : DrawnSurface.Read(Path);
        if (_drawn.Faces.Count == 0) throw new ArgumentException($"{System.IO.Path.GetFileName(Path)} draws no face");
        if (_drawn.Hidden == 0 && _drawn.Faces.Count == File.Faces.Count) return;
        File = kit != null ? kit.Kit.File : RigFile.Read(Path);
        File.Faces = _drawn.Faces;
        File.FaceGradients = _drawn.Gradients;
        if (Rig != null) Rig = Rigged.Load(Path, File, worn?.BodyPath ?? Path);
        Mesh = Rig?.Mesh ?? RigMesh.Build(File.Vertices, File.Faces);
    }

    public void Pose(string? pose, string? clip, string? posesFile)
    {
        Posed posed;
        if (pose != null)
        {
            var beside = System.IO.Path.ChangeExtension(BodyPath, ".poses.kdl");
            var poses = PoseSet.Load(posesFile ?? (System.IO.File.Exists(beside) ? beside : null));
            posed = PoseTest.Apply(Rig!, poses.Find(p => p.Name == pose) ?? throw new ArgumentException($"no pose {pose} ({string.Join(", ", poses.Select(p => p.Name))})"));
            Stance = "pose " + pose;
        }
        else
        {
            var (name, frame) = ClipFrame(clip!);
            var play = ClipPlayback.Load(Rig!, ClipPlayback.Resolve(Path, name));
            posed = play.Skin(Math.Clamp(frame, 0, play.Frames - 1));
            Stance = $"{System.IO.Path.GetFileNameWithoutExtension(play.Path)}@{Math.Clamp(frame, 0, play.Frames - 1)}";
        }
        P = posed.P;
        Heads = posed.Heads;
        Tails = posed.Tails;
    }

    public int Bone(string name) => Rig?.Find(name) is var b and >= 0 ? b.Value : throw new ArgumentException($"no bone {name} in {System.IO.Path.GetFileName(Path)}");

    public static bool NameMatches(string bone, string pattern)
    {
        var bare = bone.Contains(':') ? bone[(bone.LastIndexOf(':') + 1)..] : bone;
        return pattern.EndsWith('*') ? bare.StartsWith(pattern[..^1], StringComparison.OrdinalIgnoreCase) : string.Equals(bare, pattern, StringComparison.OrdinalIgnoreCase);
    }

    // The welded vertices a selection holds (read at rest).
    public bool[] Select(string? text)
    {
        var rest = Mesh.P;
        var selected = new bool[rest.Length];
        Array.Fill(selected, true);
        if (string.IsNullOrWhiteSpace(text)) return selected;
        foreach (var part in text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var words = part.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            float N(int k) => k < words.Length && float.TryParse(words[k], NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : throw new ArgumentException($"selection `{part}`: a number at word {k + 1}");
            float Height(int k) => k < words.Length && float.TryParse(words[k], NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f
                : Rig != null && k < words.Length ? Rig.Head[Bone(words[k])].Y : throw new ArgumentException($"selection `{part}`: <y|Joint>");
            Func<int, bool> keep;
            switch (words[0])
            {
                case "all": keep = _ => true; break;
                case "sphere":
                {
                    var c = new Vector3(N(1), N(2), N(3));
                    var r = N(4);
                    keep = v => (rest[v] - c).Length() <= r;
                    break;
                }
                case "box":
                {
                    Vector3 a = new(N(1), N(2), N(3)), b = new(N(4), N(5), N(6));
                    Vector3 lo = Vector3.Min(a, b), hi = Vector3.Max(a, b);
                    keep = v => rest[v].X >= lo.X && rest[v].X <= hi.X && rest[v].Y >= lo.Y && rest[v].Y <= hi.Y && rest[v].Z >= lo.Z && rest[v].Z <= hi.Z;
                    break;
                }
                case "above": { var y = Height(1); keep = v => rest[v].Y >= y; break; }
                case "below": { var y = Height(1); keep = v => rest[v].Y <= y; break; }
                case "side":
                {
                    var cx = Rig?.Cx ?? 0;
                    var left = words.Length > 1 && words[1] == "left";
                    if (words.Length < 2 || words[1] is not ("left" or "right")) throw new ArgumentException("selection side left|right");
                    keep = v => left ? rest[v].X >= cx : rest[v].X <= cx;
                    break;
                }
                case "plane":
                {
                    Vector3 at = new(N(1), N(2), N(3)), n = new(N(4), N(5), N(6));
                    keep = v => Vector3.Dot(rest[v] - at, n) >= 0;
                    break;
                }
                case "part": { var p = (int)N(1); keep = v => Parts.Part[v] == p; break; }
                case "bone":
                {
                    if (Rig == null) throw new ArgumentException("selection bone: the mesh has no weights");
                    var names = words.Skip(1).SelectMany(w => w.Split(',', StringSplitOptions.RemoveEmptyEntries)).ToList();
                    keep = v => Rig.Dominant(v) is var b && b >= 0 && names.Any(n => NameMatches(Rig.Short[b], n));
                    break;
                }
                case "weight":
                {
                    if (Rig == null) throw new ArgumentException("selection weight: the mesh has no weights");
                    var b = Bone(words.Length > 1 ? words[1] : "");
                    var least = N(2);
                    keep = v => Rig.W[v].Any(w => w.Bone == b && w.W >= least);
                    break;
                }
                case "gradient":
                {
                    var name = words.Length > 1 ? words[1] : throw new ArgumentException("selection gradient <name>");
                    var on = new bool[rest.Length];
                    for (var f = 0; f < File.Faces.Count; f++)
                        if (f < File.FaceGradients.Count && File.FaceGradients[f] == name)
                            foreach (var v in File.Faces[f]) on[Mesh.Weld[v]] = true;
                    keep = v => on[v];
                    break;
                }
                default: throw new ArgumentException($"selection `{part}`: all | sphere | box | above | below | side | plane | part | bone | weight | gradient");
            }
            for (var v = 0; v < selected.Length; v++) selected[v] &= keep(v);
        }
        return selected;
    }
}

public static class Measures
{
    public static double R(double v, int digits = 4) => Math.Round(v, digits);
    public static double Mm(float metres) => Math.Round(metres * 1000, 1);
    public static JsonArray J(Vector3 p, int digits = 4) => new(R(p.X, digits), R(p.Y, digits), R(p.Z, digits));

    public static JsonObject Box(IEnumerable<Vector3> points)
    {
        Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
        var n = 0;
        foreach (var p in points)
        {
            lo = Vector3.Min(lo, p);
            hi = Vector3.Max(hi, p);
            n++;
        }
        if (n == 0) return new JsonObject { ["n"] = 0 };
        return new JsonObject { ["n"] = n, ["min"] = J(lo), ["max"] = J(hi), ["size"] = J(hi - lo), ["centre"] = J((lo + hi) * 0.5f) };
    }

    // ---- bounds ----

    public static JsonObject Bounds(MeasureMesh m, bool[] sel, string by)
    {
        var all = Enumerable.Range(0, m.P.Length).Where(v => sel[v]).ToList();
        var result = new JsonObject { ["all"] = Box(all.Select(v => m.P[v])) };
        if (by == "part")
            result["parts"] = new JsonArray(all.GroupBy(v => m.Parts.Part[v]).OrderBy(g => g.Key).Select(g => (JsonNode)With(Box(g.Select(v => m.P[v])), "part", g.Key)
                .Also(o => { var mean = Vector3.Zero; var n = 0; foreach (var v in g) { mean += m.P[v]; n++; } o["mean"] = J(mean / n); o["meanText"] = "its vertices' mean: what `garment part <n> move|turn|scale` turns and scales about, when measured on the garment as placed"; })).ToArray());
        else if (by == "bone")
        {
            if (m.Rig == null) throw new ArgumentException("--by bone: the mesh has no weights");
            result["bones"] = new JsonArray(all.GroupBy(v => m.Rig.Dominant(v)).Where(g => g.Key >= 0).OrderBy(g => g.Key)
                .Select(g => (JsonNode)With(Box(g.Select(v => m.P[v])), "bone", m.Rig.Short[g.Key])).ToArray());
        }
        else if (by != "none") throw new ArgumentException("--by none | part | bone");
        return result;
    }

    private static JsonObject With(JsonObject o, string key, JsonNode value)
    {
        var first = new JsonObject { [key] = value };
        foreach (var (k, v) in o) first[k] = v?.DeepClone();
        return first;
    }

    // ---- bands ----

    // The axes by name as well: height y, width x (left-right), depth z (front-back).
    public static string BandAxis(string axis) => axis switch { "height" => "y", "width" => "x", "depth" => "z", _ => axis };

    public static JsonObject Bands(MeasureMesh m, bool[] sel, string axis, float step, float? from, float? to)
    {
        axis = BandAxis(axis);
        Vector3 origin = Vector3.Zero, along, a, b;
        string aName, bName;
        switch (axis)
        {
            case "y": along = Vector3.UnitY; a = Vector3.UnitX; b = Vector3.UnitZ; aName = "x"; bName = "z"; break;
            case "x": along = Vector3.UnitX; a = Vector3.UnitY; b = Vector3.UnitZ; aName = "y"; bName = "z"; break;
            case "z": along = Vector3.UnitZ; a = Vector3.UnitX; b = Vector3.UnitY; aName = "x"; bName = "y"; break;
            default:
            {
                var bone = m.Bone(axis);
                origin = m.Heads![bone];
                var d = m.Tails![bone] - origin;
                if (d.LengthSquared() < 1e-12f) throw new ArgumentException($"--axis {axis}: the bone has no length");
                along = Vector3.Normalize(d);
                a = Vector3.Normalize(Vector3.Cross(along, MathF.Abs(along.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
                b = Vector3.Cross(along, a);
                aName = "across";
                bName = "across2";
                break;
            }
        }
        var vs = Enumerable.Range(0, m.P.Length).Where(v => sel[v]).ToList();
        if (vs.Count == 0) return new JsonObject { ["axis"] = axis, ["bands"] = new JsonArray() };
        float C(int v) => Vector3.Dot(m.P[v] - origin, along);
        var lo = from ?? vs.Min(C);
        var hi = to ?? vs.Max(C) + 1e-6f;
        if (step <= 0) throw new ArgumentException("--step above 0");
        var bands = new JsonArray();
        for (var s = lo; s < hi - 1e-9f; s += step)
        {
            var e = s + step;
            var inside = vs.Where(v => C(v) >= s && C(v) < e).ToList();
            if (inside.Count == 0) continue;
            JsonObject Extent(Vector3 dir)
            {
                var values = inside.Select(v => Vector3.Dot(m.P[v] - origin, dir)).ToList();
                return new JsonObject { ["min"] = R(values.Min()), ["max"] = R(values.Max()), ["size"] = R(values.Max() - values.Min()) };
            }
            bands.Add(new JsonObject { ["from"] = R(s), ["to"] = R(e), ["n"] = inside.Count, [aName] = Extent(a), [bName] = Extent(b) });
        }
        var result = new JsonObject { ["axis"] = axis, ["step"] = R(step), ["bands"] = bands };
        if (axis is not ("x" or "y" or "z"))
        {
            result["origin"] = J(origin);
            result["along"] = J(along);
            result["note"] = "from/to: metres along the bone from its head; across, across2: perpendicular to it";
        }
        return result;
    }

    // ---- standoff: an item's distance off a body's skin, by region ----

    // The body's triangles whose bone (the one their corners' weights favour) is one of `bones` (null: all).
    public static (int A, int B, int C)[] SkinTris(Rigged body, IReadOnlyList<string>? bones)
    {
        var sum = new float[body.Bones.Count];
        var keep = new List<(int, int, int)>();
        foreach (var (a, b, c) in body.Mesh.Tris)
        {
            if (bones == null || bones.Count == 0) { keep.Add((a, b, c)); continue; }
            Array.Clear(sum);
            foreach (var v in new[] { a, b, c })
                foreach (var (bone, w) in body.W[v]) sum[bone] += w;
            var top = Array.IndexOf(sum, sum.Max());
            if (bones.Any(n => MeasureMesh.NameMatches(body.Short[top], n))) keep.Add((a, b, c));
        }
        return [.. keep];
    }

    // `item`: the points measured; `skin`: the body's positions; `regions` by the points' own box
    // (top, front, back, left, right, lowest) or by the skin's bone.
    public static JsonObject Standoff(Vector3[] item, IList<int> which, Rigged body, Vector3[] skinAt, (int A, int B, int C)[] tris, string by)
    {
        if (tris.Length == 0) throw new ArgumentException("standoff: no skin of those bones");
        // Off the whole skin: signed (below 0 under it). Off some bones' skin: the distance alone (the
        // side of an open patch of skin is not to be trusted past its edge), and `under` counts the
        // points under the body's skin anywhere (an ear the item passes through).
        var subset = tris.Length != body.Mesh.Tris.Length;
        var surface = new TriSurface(skinAt, tris);
        var whole = subset ? new TriSurface(skinAt, body.Mesh.Tris) : surface;
        var d = new float[item.Length];
        var inside = new bool[item.Length];
        var hits = new SurfaceHit[item.Length];
        Parallel.ForEach(which, v =>
        {
            var signed = whole.Signed(item[v], out var wholeHit);
            inside[v] = signed < 0;
            if (!subset) { hits[v] = wholeHit; d[v] = signed; return; }
            hits[v] = surface.Closest(item[v]);
            d[v] = hits[v].Found ? hits[v].Distance : float.MaxValue;
        });
        Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
        foreach (var v in which)
        {
            lo = Vector3.Min(lo, item[v]);
            hi = Vector3.Max(hi, item[v]);
        }
        var size = hi - lo;
        var centre = (lo + hi) * 0.5f;
        JsonObject Row(IEnumerable<int> vs)
        {
            var list = vs.ToList();
            if (list.Count == 0) return new JsonObject { ["n"] = 0 };
            var sorted = list.Select(v => d[v]).OrderBy(x => x).ToArray();
            var near = list.OrderBy(v => d[v]).First();
            return new JsonObject
            {
                ["n"] = list.Count, ["nearestMm"] = Mm(sorted[0]), ["p10Mm"] = Mm(sorted[(int)(0.1f * (sorted.Length - 1))]), ["medianMm"] = Mm(sorted[sorted.Length / 2]),
                ["mostMm"] = Mm(sorted[^1]), ["under"] = list.Count(v => inside[v]), ["nearestAt"] = J(item[near]),
            };
        }
        var result = new JsonObject
        {
            ["unit"] = subset ? "mm off the chosen bones' skin (a distance, never below 0); under: points under the body's skin anywhere" : "mm off the skin (below 0: under it); under: points under it",
            ["all"] = Row(which),
        };
        var contact = which.OrderBy(v => d[v]).First();
        int TriBone(int t)
        {
            var (a, b, c) = tris[t];
            var sum = new Dictionary<int, float>();
            foreach (var v in new[] { a, b, c })
                foreach (var (bone, w) in body.W[v]) sum[bone] = sum.GetValueOrDefault(bone) + w;
            return sum.OrderByDescending(kv => kv.Value).First().Key;
        }
        result["contact"] = new JsonObject
        {
            ["at"] = J(item[contact]), ["skin"] = hits[contact].Found ? J(hits[contact].Point) : null, ["mm"] = Mm(d[contact]),
            ["bone"] = hits[contact].Found ? body.Short[TriBone(hits[contact].Tri)] : null,
            ["text"] = "where it rests: the point nearest the skin",
        };
        if (by == "box")
        {
            float strip = 0.2f * size.X;
            var regions = new JsonObject
            {
                ["top"] = Row(which.Where(v => item[v].Y >= hi.Y - 0.15f * size.Y && MathF.Abs(item[v].X - centre.X) <= strip)),
                ["front"] = Row(which.Where(v => item[v].Z >= hi.Z - 0.15f * size.Z && MathF.Abs(item[v].X - centre.X) <= strip)),
                ["back"] = Row(which.Where(v => item[v].Z <= lo.Z + 0.15f * size.Z && MathF.Abs(item[v].X - centre.X) <= strip)),
                ["left"] = Row(which.Where(v => item[v].X >= hi.X - 0.15f * size.X)),
                ["right"] = Row(which.Where(v => item[v].X <= lo.X + 0.15f * size.X)),
                ["lowest"] = Row(which.Where(v => item[v].Y <= lo.Y + 0.1f * size.Y)),
            };
            result["regions"] = regions;
            result["regionsText"] = "by the item's own box: top 15% of its height (middle fifth across), front and back 15% of its depth (middle fifth), left (+x, the wearer's left) and right 15% of its width, lowest 10% of its height";
        }
        else if (by == "bone")
            result["bones"] = new JsonObject(which.Where(v => hits[v].Found).GroupBy(v => body.Short[TriBone(hits[v].Tri)]).OrderBy(g => g.Key)
                .Select(g => new KeyValuePair<string, JsonNode?>(g.Key, Row(g))));
        else throw new ArgumentException("--by box | bone");
        return result;
    }

    // An item's standoff from its own body at rest (a held item: from its bone's skin).
    public static JsonObject ItemStandoff(Rigged item, Rigged body, IReadOnlyList<string>? bones, string by = "box") =>
        Standoff(item.Mesh.P, Enumerable.Range(0, item.Mesh.P.Length).ToList(), body, body.Mesh.P, SkinTris(body, bones), by);

    public static string StandoffText(JsonObject s)
    {
        if (s["bones"] is JsonObject bones)
            return "by the skin's bone: " + string.Join(", ", bones.Where(kv => (int)kv.Value!["n"]! > 0).Select(kv => $"{kv.Key} {kv.Value!["nearestMm"]}..{kv.Value["medianMm"]}..{kv.Value["mostMm"]} (n {kv.Value["n"]})")) + " mm (nearest..median..most)";
        if (s["regions"] is not JsonObject regions) return "";
        return string.Join(", ", regions.Where(kv => (int)kv.Value!["n"]! > 0).Select(kv => $"{kv.Key} {kv.Value!["nearestMm"]}..{kv.Value["medianMm"]}")) + " mm (nearest..median)";
    }

    // ---- faces the importer calls not planar; faces turned over ----

    public static (float Off, float Size, Vector3 Centre) Planarity(IReadOnlyList<Vector3> corners)
    {
        var centre = Vector3.Zero;
        foreach (var c in corners) centre += c / corners.Count;
        var normal = Geometry.Newell(corners);
        if (normal.LengthSquared() < 1e-20f) return (0, 0, centre);
        normal = Vector3.Normalize(normal);
        Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
        var off = 0f;
        foreach (var c in corners)
        {
            off = MathF.Max(off, MathF.Abs(Vector3.Dot(c - centre, normal)));
            lo = Vector3.Min(lo, c);
            hi = Vector3.Max(hi, c);
        }
        return (off, (hi - lo).Length(), centre);
    }

    // The file's faces as written that the editor's importer warns "face is not planar" about (Geometry.OffPlane).
    public static JsonObject NotPlanar(IReadOnlyList<Vector3> vertices, IReadOnlyList<int[]> faces, int list = 6)
    {
        var bad = new List<(int Face, float Off, float Size, Vector3 At)>();
        for (var f = 0; f < faces.Count; f++)
        {
            if (faces[f].Length <= 3) continue;
            var corners = faces[f].Select(v => vertices[v]).ToList();
            if (!Geometry.OffPlane(corners)) continue;
            var (off, size, at) = Planarity(corners);
            bad.Add((f, off, size, at));
        }
        return new JsonObject
        {
            ["count"] = bad.Count, ["rule"] = "the importer's: a corner off the face's plane by more than a tenth of its size (and 0.1 mm)",
            ["worst"] = new JsonArray(bad.OrderByDescending(b => b.Off / MathF.Max(1e-9f, b.Size)).Take(list)
                .Select(b => (JsonNode)new JsonObject { ["face"] = b.Face, ["offMm"] = Mm(b.Off), ["sizeMm"] = Mm(b.Size), ["at"] = J(b.At, 3) }).ToArray()),
        };
    }

    // The cloth through itself: edges of the surface that pass through one of its own triangles
    // (one not sharing a corner with the edge), and where.
    public static (int Edges, List<Vector3> At) SelfCrossings(Vector3[] p, (int A, int B, int C)[] tris)
    {
        var surface = new TriSurface(p, tris);
        var edges = GarmentFit.Edges(tris);
        var hits = new System.Collections.Concurrent.ConcurrentBag<Vector3>();
        Parallel.For(0, edges.Length, e =>
        {
            var (i, j) = edges[e];
            if (surface.Segment(p[i], p[j], t => tris[t].A != i && tris[t].B != i && tris[t].C != i && tris[t].A != j && tris[t].B != j && tris[t].C != j) >= 0)
                hits.Add((p[i] + p[j]) * 0.5f);
        });
        return (hits.Count, hits.OrderBy(h => h.X).ThenBy(h => h.Y).ThenBy(h => h.Z).ToList());
    }

    // The cloth through itself as fitted, beyond what crossed as placed (a band pushed through its
    // own fold, a roll's layers pressed through each other).
    public static JsonObject ThroughItself((int A, int B, int C)[] tris, Vector3[] placed, Vector3[] fitted, int list = 6)
    {
        var before = SelfCrossings(placed, tris).Edges;
        var (now, at) = SelfCrossings(fitted, tris);
        return new JsonObject
        {
            ["count"] = Math.Max(0, now - before), ["edgesThroughItself"] = now, ["asPlaced"] = before,
            ["rule"] = "edges of the cloth through its own triangles as fitted, less those as placed (asPlaced): what the fit pushed through itself",
            ["at"] = new JsonArray(at.Take(list).Select(x => (JsonNode)J(x, 3)).ToArray()),
        };
    }

    // ---- weights ----

    public static JsonObject Weights(MeasureMesh m, IList<int> vs, int list)
    {
        if (m.Rig == null) throw new ArgumentException("weights: the mesh has no weights");
        var share = new Dictionary<int, float>();
        foreach (var v in vs)
            foreach (var (b, w) in m.Rig.W[v]) share[b] = share.GetValueOrDefault(b) + w / vs.Count;
        return new JsonObject
        {
            ["n"] = vs.Count,
            ["bones"] = new JsonObject(share.OrderByDescending(kv => kv.Value).Select(kv => new KeyValuePair<string, JsonNode?>(m.Rig.Short[kv.Key], R(kv.Value, 3)))),
            ["bonesText"] = "each bone's share of the vertices' weight",
            ["vertices"] = new JsonArray(vs.Take(list).Select(v => (JsonNode)new JsonObject
            {
                ["v"] = v, ["at"] = J(m.P[v]), ["w"] = new JsonObject(m.Rig.W[v].Select(w => new KeyValuePair<string, JsonNode?>(m.Rig.Short[w.Bone], R(w.W, 3)))),
            }).ToArray()),
            ["listed"] = Math.Min(list, vs.Count),
        };
    }

    // ---- distance between two meshes (or selections of them) ----

    public static (int, int, int)[] TrisWithin((int A, int B, int C)[] tris, bool[] sel) => tris.Where(t => sel[t.A] && sel[t.B] && sel[t.C]).ToArray();

    public static JsonObject Distance(MeasureMesh a, bool[] selA, MeasureMesh b, bool[] selB)
    {
        var trisA = TrisWithin(a.Mesh.Tris, selA);
        var trisB = TrisWithin(b.Mesh.Tris, selB);
        if (trisA.Length == 0 || trisB.Length == 0) throw new ArgumentException("distance: a selection without whole triangles");
        var sa = new TriSurface(a.P, trisA);
        var sb = new TriSurface(b.P, trisB);
        float best = float.MaxValue;
        Vector3 from = default, to = default;
        var under = 0;
        for (var v = 0; v < a.P.Length; v++)
        {
            if (!selA[v]) continue;
            var d = sb.Signed(a.P[v], out var hit);
            if (!hit.Found) continue;
            if (d < 0) under++;
            if (hit.Distance < best) (best, from, to) = (hit.Distance, a.P[v], hit.Point);
        }
        for (var v = 0; v < b.P.Length; v++)
        {
            if (!selB[v]) continue;
            var hit = sa.Closest(b.P[v], best);
            if (hit.Found && hit.Distance < best) (best, from, to) = (hit.Distance, hit.Point, b.P[v]);
        }
        var crossings = 0;
        foreach (var (i, j) in GarmentFit.Edges(trisA))
            if (sb.Segment(a.P[i], a.P[j]) >= 0) crossings++;
        foreach (var (i, j) in GarmentFit.Edges(trisB))
            if (sa.Segment(b.P[i], b.P[j]) >= 0) crossings++;
        return new JsonObject
        {
            ["nearestMm"] = Mm(best), ["from"] = J(from), ["to"] = J(to), ["crossings"] = crossings, ["underB"] = under,
            ["text"] = "nearest: the least distance between the two surfaces (vertex to surface, both ways); crossings: edges of one through the other; underB: the first's vertices on the inner side of the second's surface",
        };
    }

    // ---- joints ----

    public static JsonArray Joints(MeasureMesh m, IReadOnlyList<string> names)
    {
        var rig = m.Rig ?? throw new ArgumentException("joints: the mesh has no bones");
        var list = new JsonArray();
        for (var b = 0; b < rig.Bones.Count; b++)
        {
            if (names.Count > 0 && !names.Any(n => MeasureMesh.NameMatches(rig.Short[b], n))) continue;
            list.Add(new JsonObject
            {
                ["bone"] = rig.Short[b], ["head"] = J(m.Heads![b]), ["tail"] = J(m.Tails![b]), ["length"] = R((m.Tails[b] - m.Heads[b]).Length()),
                ["parent"] = rig.Bones[b].ParentIndex >= 0 ? rig.Short[rig.Bones[b].ParentIndex] : null,
            });
        }
        return list;
    }

    // ---- faces ----

    // Compare complete loops over the same weld as the edge counts. Sorting the corners would
    // confuse different paths around the same vertices. Either winding and any start are equivalent.
    private sealed class FaceLoopComparer(int[] weld) : IEqualityComparer<int[]>
    {
        public int GetHashCode(int[] loop)
        {
            var hash = 0;
            var a = weld[loop[^1]];
            foreach (var index in loop)
            {
                var b = weld[index];
                hash = unchecked(hash + HashCode.Combine(Math.Min(a, b), Math.Max(a, b)));
                a = b;
            }
            return hash;
        }

        public bool Equals(int[]? a, int[]? b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null || a.Length != b.Length) return false;
            for (var start = 0; start < b.Length; start++)
            {
                if (weld[b[start]] != weld[a[0]]) continue;
                bool forward = true, reverse = true;
                for (var i = 1; i < a.Length && (forward || reverse); i++)
                {
                    forward &= weld[a[i]] == weld[b[(start + i) % b.Length]];
                    reverse &= weld[a[i]] == weld[b[(start + b.Length - i) % b.Length]];
                }
                if (forward || reverse) return true;
            }
            return false;
        }
    }

    // Twice the area is the same at all three corners. The largest dot product gives the smallest
    // angle. atan2 retains precision close to zero where acos of a normalized dot rounds to zero.
    private static double FanAngle(Vector3 a, Vector3 b, Vector3 c)
    {
        var ab = b - a;
        var ac = c - a;
        var bc = c - b;
        var area2 = Vector3.Cross(ab, ac).Length();
        var longest2 = Math.Max(ab.LengthSquared(), Math.Max(ac.LengthSquared(), bc.LengthSquared()));
        // Allow for rounding when a line of decimal coordinates is read as floats. The tolerance
        // is on altitude / longest side, independent of the units or size of the mesh.
        if (area2 <= 1e-5 * longest2) return 0;
        var dot = Math.Max(Vector3.Dot(ab, ac), Math.Max(-Vector3.Dot(ab, bc), Vector3.Dot(ac, bc)));
        return Math.Atan2(area2, dot) * (180 / Math.PI);
    }

    public static JsonObject Faces(MeasureMesh m)
    {
        var file = m.File;
        var corners = file.Faces.GroupBy(f => f.Length).OrderBy(g => g.Key).ToDictionary(g => g.Key, g => g.Count());
        var edges = new Dictionary<(int, int), int>();
        foreach (var face in m.Mesh.Faces)
            for (var k = 0; k < face.Length; k++)
            {
                int a = face[k], b = face[(k + 1) % face.Length];
                var key = a < b ? (a, b) : (b, a);
                edges[key] = edges.GetValueOrDefault(key) + 1;
            }
        // RigMesh drops collapsed polygons. Inspect every original fan at rest, retaining source
        // face and vertex numbers so each example points directly back to the editable mesh.
        const int examples = 6, thinDegrees = 4;
        int triangles = 0, collapsed = 0, thin = 0, duplicates = 0;
        var first = new Dictionary<int[], int>(new FaceLoopComparer(m.Mesh.Weld));
        var copies = new JsonArray();
        var flat = new JsonArray();
        var narrow = new JsonArray();
        for (var f = 0; f < file.Faces.Count; f++)
        {
            var face = file.Faces[f];
            if (face.Length < 3 || face.Any(v => (uint)v >= (uint)file.Vertices.Count)) continue;
            if (!first.TryAdd(face, f))
            {
                duplicates++;
                if (copies.Count < examples)
                    copies.Add(new JsonObject { ["face"] = f, ["firstFace"] = first[face] });
            }
            for (var k = 1; k + 1 < face.Length; k++)
            {
                triangles++;
                var a = file.Vertices[face[0]];
                var b = file.Vertices[face[k]];
                var c = file.Vertices[face[k + 1]];
                var angle = FanAngle(a, b, c);
                if (angle >= thinDegrees) continue;
                var rows = angle == 0 ? flat : narrow;
                if (angle == 0) collapsed++;
                else thin++;
                if (rows.Count >= examples) continue;
                var row = new JsonObject
                {
                    ["face"] = f, ["fan"] = k - 1, ["vertices"] = new JsonArray(face[0], face[k], face[k + 1]),
                    ["at"] = J((a + b + c) / 3, 6),
                };
                if (angle > 0) row["minAngleDegrees"] = R(angle, 5);
                rows.Add(row);
            }
        }
        // There are no connected parts to build if every polygon collapsed during welding.
        var g = m.Mesh.Faces.Length == 0 ? new GarmentMesh() : m.Parts;
        return new JsonObject
        {
            ["vertices"] = file.Vertices.Count, ["welded"] = m.Mesh.P.Length, ["faces"] = file.Faces.Count,
            ["byCorners"] = new JsonObject(corners.Select(kv => new KeyValuePair<string, JsonNode?>(kv.Key.ToString(CultureInfo.InvariantCulture), kv.Value))),
            ["gradients"] = new JsonObject(file.FaceGradients.Where(x => x.Length > 0).GroupBy(x => x).OrderByDescending(x => x.Count()).Select(x => new KeyValuePair<string, JsonNode?>(x.Key, x.Count()))),
            ["openEdges"] = edges.Count(kv => kv.Value == 1), ["edgesOver2Faces"] = edges.Count(kv => kv.Value > 2),
            ["fanTriangles"] = triangles,
            ["collapsedTriangles"] = new JsonObject
            {
                ["count"] = collapsed, ["rule"] = "shortest altitude at most 0.00001 times the longest side", ["examples"] = flat,
            },
            ["thinTriangles"] = new JsonObject
            {
                ["count"] = thin, ["belowDegrees"] = thinDegrees, ["advisory"] = true,
                ["rule"] = "minimum angle below the threshold, excluding collapsed triangles", ["examples"] = narrow,
            },
            ["duplicateFaces"] = new JsonObject
            {
                ["count"] = duplicates, ["rule"] = "copies after the first welded loop, either winding and any starting corner", ["examples"] = copies,
            },
            ["parts"] = new JsonArray(Enumerable.Range(0, g.PartCount).Select(p => (JsonNode)With(Box(Enumerable.Range(0, m.P.Length).Where(v => g.Part[v] == p).Select(v => m.P[v])), "part", p)
                .Also(o => { o["faces"] = g.PartFaces[p]; o["closed"] = g.PartClosed[p]; })).ToArray()),
            ["notPlanar"] = NotPlanar(file.Vertices, file.Faces),
        };
    }

    private static JsonObject Also(this JsonObject o, Action<JsonObject> more)
    {
        more(o);
        return o;
    }
}
