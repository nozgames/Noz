//
//  Where a garment as modelled goes before it is fitted (the recipe's `place`, `parts { part n
//  move|turn|scale }` and `lay`), and the numbers a picture box gives it:
//
//    place   scaled about the source's origin (its base, centred), turned (degrees about x, then
//            y, then z), moved by the offset.
//    shape   a part moved, turned and scaled along x, y, z about its own middle as placed (a pouch
//            along the belt, a buckle flatter): the fit then takes it as modelled that way.
//    lay     an item (or a part) laid along a bone: its own axis, from its shape (the direction its
//            faces' normals do not go: a tube's length), turned onto the bone by the shortest turn
//            (so the side the picture showed stays where the conversion put it), `roll` degrees
//            about the bone, its middle at `at` of the way from the bone's head joint to its tail.
//            The coarse fit then works along that bone instead of along the height.
//
//  `garment place <item> box <box.json>` reads `picture-box`'s JSON: the box is measured on the
//  body's picture from its feet and its centre line (the converter centres a character on its
//  bounds), so on the body it is the body's lowest point and the middle of its bounds, scaled by
//  the body's height over the picture's.
//

using System.Numerics;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;

namespace MeshConvert.Garment;

public sealed class LayFrame
{
    public LayRule Rule = new();
    public int Bone;
    public Vector3 Head, Tail;              // the bone's joints at rest
    public Vector3 Up, U, V;                // up the bone (tail to head), and across it
    public float At;                        // where along it the item's middle is (0 head, 1 tail)
    public Vector3 Axis;                    // the item's own axis as it was before the lay
    public float Turned;                    // degrees the lay turned it
    public List<int> Members = [];          // welded vertices laid by this rule
    public Vector3 Origin => Head;
}

public sealed class Placement
{
    public Vector3[] P = [];                // per welded vertex
    public int[] Frame = [];                // per welded vertex: -1 the body's own frame (height up), else a lay
    public List<LayFrame> Lays = [];
    public List<string> Notes = [];
}

public static class GarmentPlace
{
    public static Quaternion Euler(Vector3 degrees)
    {
        const float k = MathF.PI / 180;
        return Quaternion.Normalize(
            Quaternion.CreateFromAxisAngle(Vector3.UnitZ, degrees.Z * k) *
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, degrees.Y * k) *
            Quaternion.CreateFromAxisAngle(Vector3.UnitX, degrees.X * k));
    }

    // The source's vertices (welded) as the recipe places them.
    public static Placement Run(GarmentMesh g, GarmentRecipe recipe, Rigged body)
    {
        var mesh = g.Mesh;
        var n = mesh.P.Length;
        var result = new Placement { P = new Vector3[n], Frame = new int[n] };
        Array.Fill(result.Frame, -1);
        var turn = Euler(recipe.Turn);
        for (var v = 0; v < n; v++) result.P[v] = Vector3.Transform(mesh.P[v] * recipe.Scale, turn) + recipe.Offset;

        // ---- parts reshaped ----
        // A part carried by another (`on`) is reshaped with it too, about the carrier's middle.
        var middles = new Dictionary<int, Vector3>();
        Vector3 Middle(int part)
        {
            if (middles.TryGetValue(part, out var m)) return m;
            var own = Enumerable.Range(0, n).Where(v => g.Part[v] == part).ToList();
            m = Vector3.Zero;
            foreach (var v in own) m += result.P[v] / own.Count;
            return middles[part] = m;
        }
        foreach (var part in recipe.PartShapes.Keys.Concat(recipe.PartOn.Keys).Concat(recipe.PartOn.Values))
        {
            if ((uint)part >= (uint)g.PartCount) throw new ArgumentException($"part {part}: the item has parts 0..{g.PartCount - 1}");
            Middle(part);
        }
        void Reshape(PartShape shape, Vector3 middle, int part)
        {
            var q = Euler(shape.Turn);
            for (var v = 0; v < n; v++)
                if (g.Part[v] == part) result.P[v] = middle + shape.Move + Vector3.Transform((result.P[v] - middle) * shape.Scale, q);
        }
        foreach (var (part, shape) in recipe.PartShapes) Reshape(shape, middles[part], part);
        foreach (var (part, carrier) in recipe.PartOn)
            if (recipe.PartShapes.TryGetValue(carrier, out var shape)) Reshape(shape, middles[carrier], part);

        // ---- laid along bones ----
        // A lay with a part or a band (`where`, read on the garment as modelled) takes those
        // vertices; a lay of the whole item takes what no other lay took.
        var taken = new int[n];
        Array.Fill(taken, -1);
        for (var k = 0; k < recipe.Lays.Count; k++)
        {
            var rule = recipe.Lays[k];
            if (rule.Part >= g.PartCount) throw new ArgumentException($"lay part {rule.Part}: the item has parts 0..{g.PartCount - 1}");
            if (rule.Part < 0 && rule.Where.Count == 0) continue;
            var band = rule.Where.Count > 0 ? GarmentFit.Selected(g, mesh.P, body, rule.Where) : null;
            for (var v = 0; v < n; v++)
                if (taken[v] < 0 && (rule.Part < 0 || g.Part[v] == rule.Part) && (band == null || band[v])) taken[v] = k;
        }
        var moves = new List<(Quaternion Turn, Vector3 Middle, Vector3 To)>();
        for (var k = 0; k < recipe.Lays.Count; k++)
        {
            var rule = recipe.Lays[k];
            var bone = body.Need(rule.Bone);
            var whole = rule.Part < 0 && rule.Where.Count == 0;
            var members = Enumerable.Range(0, n).Where(v => whole ? taken[v] < 0 : taken[v] == k).ToList();
            if (members.Count < 3) continue;
            var frame = Frame(body, bone);
            frame.Rule = rule;
            frame.Members = members;
            var (axis, middle) = TubeAxis(mesh, result.P, members);
            // The end of the tube toward the bone's head: the sign that turns it least.
            if (Vector3.Dot(axis, frame.Up) < 0) axis = -axis;
            if (rule.Flip) axis = -axis;
            frame.Axis = axis;
            var at = rule.At ?? Math.Clamp(Vector3.Dot(middle - frame.Head, frame.Tail - frame.Head) / MathF.Max(1e-9f, (frame.Tail - frame.Head).LengthSquared()), 0f, 1f);
            frame.At = at;
            var swing = FromTo(axis, frame.Up);
            var roll = Quaternion.CreateFromAxisAngle(frame.Up, rule.Roll * MathF.PI / 180);
            var q = Quaternion.Normalize(roll * swing);
            frame.Turned = MathF.Acos(Math.Clamp(Vector3.Dot(axis, frame.Up), -1f, 1f)) * 180 / MathF.PI;
            var to = frame.Head + (frame.Tail - frame.Head) * at;
            var index = result.Lays.Count;
            foreach (var v in members) result.Frame[v] = index;
            moves.Add((q, middle, to));
            result.Lays.Add(frame);
        }

        // Each vertex moved with its lay; where two lays (or a lay and the rest) meet in one piece
        // of cloth, the vertices within `blend` of the other side go part of the way its way, so
        // the seam between them bends instead of tearing (half and half at the seam itself).
        if (moves.Count > 0)
        {
            var before = (Vector3[])result.P.Clone();
            Vector3 Move(int k, Vector3 q) => k < 0 ? q : moves[k].To + Vector3.Transform(q - moves[k].Middle, moves[k].Turn);
            for (var v = 0; v < n; v++) result.P[v] = Move(result.Frame[v], before[v]);
            var blend = LayBlend * body.Mesh.H;
            var groups = result.Frame.Distinct().OrderBy(k => k).ToList();
            foreach (var other in groups)
            {
                var from = GarmentFit.Distance(mesh, before, Enumerable.Range(0, n).Where(v => result.Frame[v] == other));
                for (var v = 0; v < n; v++)
                {
                    if (result.Frame[v] == other || !(from[v] < blend)) continue;
                    var w = 0.5f * (1 - GarmentFit.Smoothstep(from[v] / blend));
                    result.P[v] = Vector3.Lerp(result.P[v], Move(other, before[v]), w);
                }
            }
        }
        if (recipe.Lean > 0 && recipe.Hold == null && recipe.Lays.Count == 0 && !recipe.Adopted) Lean(g, recipe, body, result);
        return result;
    }

    // `fit lean=<0..1>`: a garment modelled standing straight laid on a body that leans (its trunk
    // behind its head). The shoulder line is read at rest: the middle between the cloth's front and
    // back over each shoulder, outside the neck, against the arm's root (the ridge belongs over the
    // arm's axis, so the arm leaves between the front and back of an open garment). Everything at and below the
    // ridge is moved in depth by `lean` of the difference (what hangs from the shoulders moves with
    // the ridge); above it the move eases to nothing at the middle of the head, where a hood or a
    // collar stays as placed. A rigid part moves whole, by the shift at its middle. Heights and
    // widths stay the model's. A garment with no cloth over the shoulders is not moved.
    public static void Lean(GarmentMesh g, GarmentRecipe recipe, Rigged body, Placement result)
    {
        var n = result.P.Length;
        var h = body.Mesh.H;
        var rigid = g.RigidParts(recipe);
        var cloth = Enumerable.Range(0, n).Where(v => !rigid[g.Part[v]]).ToList();
        var lines = new List<(float Y, float Shift, string What)>();
        // ---- the shoulder line ----
        var shoulders = new[] { "LeftArm", "RightArm" }.Where(a => body.Find(a) >= 0).Select(body.Need).ToList();
        if (shoulders.Count > 0)
        {
            float sum = 0, height = 0;
            var found = 0;
            var said = new List<string>();
            foreach (var arm in shoulders)
            {
                var root = body.Head[arm];
                var side = MathF.Sign(root.X - body.Cx);
                if (side == 0) continue;
                // Over the shoulder, outside the neck and a hood's side: 1% to 5% of the height beyond the
                // arm's root, from a little under it to over it.
                var band = cloth.Where(v => (result.P[v].X - root.X) * side is var beyond && beyond >= 0.01f * h && beyond <= 0.05f * h
                                             && result.P[v].Y >= root.Y - 0.03f * h && result.P[v].Y <= root.Y + 0.06f * h).ToList();
                if (band.Count < 3) continue;
                // Between the front and the back of the cloth there: the middle of its depth, at the
                // height of its top.
                var z = 0.5f * (band.Min(v => result.P[v].Z) + band.Max(v => result.P[v].Z));
                sum += root.Z - z;
                height += band.Max(v => result.P[v].Y);
                found++;
                said.Add($"{body.Short[arm]} {(z - root.Z) * 1000:+0;-0} mm");
            }
            if (found > 0) lines.Add((height / found, sum / found, $"the ridge over the shoulders against the arms' roots ({string.Join(", ", said)})"));
        }
        // ---- at the head: as placed (a hood or collar sits where the pictures have it) ----
        var head = body.Find("Head");
        if (head >= 0 && lines.Count > 0)
        {
            var y = 0.5f * (body.Head[head].Y + body.Tail[head].Y);
            if (cloth.Count(v => MathF.Abs(result.P[v].Y - y) <= 0.01f * h) >= 3) lines.Add((y, 0, "at the head as placed"));
        }
        if (lines.Count == 0) { result.Notes.Add("lean: no cloth over the shoulders: nothing moved"); return; }
        lines.Sort((a, b) => a.Y.CompareTo(b.Y));
        float At(float y)
        {
            if (lines.Count == 1 || y <= lines[0].Y) return recipe.Lean * lines[0].Shift;
            if (y >= lines[^1].Y) return recipe.Lean * lines[^1].Shift;
            var t = (y - lines[0].Y) / MathF.Max(1e-6f, lines[^1].Y - lines[0].Y);
            return recipe.Lean * (lines[0].Shift + (lines[^1].Shift - lines[0].Shift) * GarmentFit.Smoothstep(t));
        }
        var middles = new Dictionary<int, float>();
        for (var part = 0; part < g.PartCount; part++)
            if (rigid[part])
            {
                var own = Enumerable.Range(0, n).Where(v => g.Part[v] == part).ToList();
                if (own.Count > 0) middles[part] = At(own.Average(v => result.P[v].Y));
            }
        for (var v = 0; v < n; v++)
            result.P[v].Z += rigid[g.Part[v]] && middles.TryGetValue(g.Part[v], out var m) ? m : At(result.P[v].Y);
        result.Notes.Add($"lean {recipe.Lean:0.##}: " + string.Join("; ", lines.Select(l => $"{l.What}: moved {recipe.Lean * l.Shift * 1000:+0;-0} mm at {l.Y:0.###}")) +
                         (lines.Count > 1 ? ", straight between, as the nearer beyond" : ", the whole item"));
    }

    public const float LayBlend = 0.02f;    // a share of the body's height

    // Each part's middle as placed (scaled, turned, moved), before its own shape: what `part <n>
    // move|turn|scale` turns and scales about.
    public static Vector3[] PartCentres(GarmentMesh g, GarmentRecipe recipe)
    {
        var turn = Euler(recipe.Turn);
        var sum = new Vector3[g.PartCount];
        var count = new int[g.PartCount];
        for (var v = 0; v < g.Mesh.P.Length; v++)
        {
            sum[g.Part[v]] += Vector3.Transform(g.Mesh.P[v] * recipe.Scale, turn) + recipe.Offset;
            count[g.Part[v]]++;
        }
        for (var p = 0; p < sum.Length; p++) sum[p] /= Math.Max(1, count[p]);
        return sum;
    }

    public static LayFrame Frame(Rigged body, int bone)
    {
        var frame = new LayFrame { Bone = bone, Head = body.Head[bone], Tail = body.Tail[bone] };
        var along = frame.Tail - frame.Head;
        if (along.LengthSquared() < 1e-12f) throw new ArgumentException($"lay: {body.Short[bone]} has no length to lay along");
        frame.Up = Vector3.Normalize(-along);
        var across = MathF.Abs(frame.Up.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX;
        frame.V = Vector3.Normalize(across - frame.Up * Vector3.Dot(across, frame.Up));
        frame.U = Vector3.Cross(frame.Up, frame.V);
        return frame;
    }

    // The shortest turn carrying unit vector a onto unit vector b.
    public static Quaternion FromTo(Vector3 a, Vector3 b)
    {
        var d = Vector3.Dot(a, b);
        if (d > 0.999999f) return Quaternion.Identity;
        if (d < -0.999999f)
        {
            var side = MathF.Abs(a.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY;
            return Quaternion.CreateFromAxisAngle(Vector3.Normalize(Vector3.Cross(a, side)), MathF.PI);
        }
        var axis = Vector3.Cross(a, b);
        return Quaternion.Normalize(new Quaternion(axis, 1 + d));
    }

    // A tube's (or a band's) own axis: the direction its faces' normals least go, weighted by
    // area; and its middle, the faces' centres by area.
    public static (Vector3 Axis, Vector3 Middle) TubeAxis(RigMesh mesh, Vector3[] p, List<int> members)
    {
        var on = new bool[p.Length];
        foreach (var v in members) on[v] = true;
        var m = new double[3, 3];
        var middle = Vector3.Zero;
        var area = 0f;
        foreach (var (a, b, c) in mesh.Tris)
        {
            if (!on[a] || !on[b] || !on[c]) continue;
            var cross = Vector3.Cross(p[b] - p[a], p[c] - p[a]);
            var twice = cross.Length();
            if (twice < 1e-14f) continue;
            var normal = cross / twice;
            for (var i = 0; i < 3; i++)
                for (var j = 0; j < 3; j++) m[i, j] += twice * normal[i] * normal[j];
            middle += (p[a] + p[b] + p[c]) / 3f * twice;
            area += twice;
        }
        if (area <= 0) return (Vector3.UnitY, members.Aggregate(Vector3.Zero, (s, v) => s + p[v]) / members.Count);
        var (values, vectors) = Eigen3(m);
        var least = 0;
        for (var k = 1; k < 3; k++)
            if (values[k] < values[least]) least = k;
        var axis = Vector3.Normalize(new Vector3((float)vectors[0, least], (float)vectors[1, least], (float)vectors[2, least]));
        return (axis, middle / area);
    }

    // A symmetric 3x3 matrix's eigenvalues and eigenvectors (columns), by Jacobi turns.
    public static (double[] Values, double[,] Vectors) Eigen3(double[,] input)
    {
        var a = (double[,])input.Clone();
        var v = new double[3, 3] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
        for (var sweep = 0; sweep < 50; sweep++)
        {
            var off = a[0, 1] * a[0, 1] + a[0, 2] * a[0, 2] + a[1, 2] * a[1, 2];
            if (off < 1e-24) break;
            for (var p = 0; p < 3; p++)
                for (var q = p + 1; q < 3; q++)
                {
                    if (Math.Abs(a[p, q]) < 1e-300) continue;
                    var theta = (a[q, q] - a[p, p]) / (2 * a[p, q]);
                    var t = Math.Sign(theta) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1));
                    if (theta == 0) t = 1;
                    var c = 1 / Math.Sqrt(t * t + 1);
                    var s = t * c;
                    for (var k = 0; k < 3; k++)
                    {
                        double akp = a[k, p], akq = a[k, q];
                        a[k, p] = c * akp - s * akq;
                        a[k, q] = s * akp + c * akq;
                    }
                    for (var k = 0; k < 3; k++)
                    {
                        double apk = a[p, k], aqk = a[q, k];
                        a[p, k] = c * apk - s * aqk;
                        a[q, k] = s * apk + c * aqk;
                    }
                    for (var k = 0; k < 3; k++)
                    {
                        double vkp = v[k, p], vkq = v[k, q];
                        v[k, p] = c * vkp - s * vkq;
                        v[k, q] = s * vkp + c * vkq;
                    }
                }
        }
        return ([a[0, 0], a[1, 1], a[2, 2]], v);
    }

    // How far a laid item's ends are from the joints its bone lies between, along the bone (from
    // its head joint toward its tail): below 0 the item reaches past that joint and covers it,
    // so it must bend with it (the skin's weights there).
    public static JsonObject Ends(Rigged body, LayFrame frame, Vector3[] p, IEnumerable<int> members)
    {
        var along = frame.Tail - frame.Head;
        var length = along.Length();
        var dir = along / length;
        float lo = float.MaxValue, hi = float.MinValue;
        foreach (var v in members)
        {
            var s = Vector3.Dot(p[v] - frame.Head, dir);
            lo = MathF.Min(lo, s);
            hi = MathF.Max(hi, s);
        }
        var bone = frame.Bone;
        var child = Enumerable.Range(0, body.Bones.Count).Where(b => body.Bones[b].ParentIndex == bone).OrderBy(b => (body.Head[b] - frame.Tail).LengthSquared()).FirstOrDefault(-1);
        var headJoint = body.Short[bone];
        var tailJoint = child >= 0 ? body.Short[child] : body.Short[bone] + " tail";
        string Say(float gap, string joint, string side) => gap >= 0
            ? $"its {side} end {gap * 1000:0} mm short of the {joint} joint"
            : $"its {side} end {-gap * 1000:0} mm past the {joint} joint: it covers that joint and bends with the skin there";
        return new JsonObject
        {
            ["bone"] = body.Short[bone], ["part"] = frame.Rule.Part < 0 ? "all" : frame.Rule.Part, ["at"] = Math.Round(frame.At, 3), ["turned"] = Math.Round(frame.Turned, 1),
            ["boneLength"] = Math.Round(length, 4), ["from"] = Math.Round(lo, 4), ["to"] = Math.Round(hi, 4),
            ["headJoint"] = headJoint, ["toHead"] = Math.Round(lo, 4), ["tailJoint"] = tailJoint, ["toTail"] = Math.Round(length - hi, 4),
            ["text"] = $"along {body.Short[bone]} ({length * 1000:0} mm): {Say(lo, headJoint, "upper")}; {Say(length - hi, tailJoint, "lower")}",
        };
    }

    // A picture box (`picture-box --json`) on the body: (offset, scale, the box's bottom) in the
    // body's space. `pictureHeight`: the --height the box was measured with (its JSON's own).
    public static (Vector3 Offset, float Scale, float Bottom, Vector3 Min, Vector3 Max) FromBox(string path, Rigged body, float itemHeight)
    {
        var json = JsonNode.Parse(File.ReadAllText(path)) ?? throw new InvalidDataException($"{path}: not JSON");
        var height = json["height"]?.GetValue<double>() ?? throw new InvalidDataException($"{path}: no `height` (a picture-box JSON)");
        var k = (float)(body.Mesh.H / height);
        float Get(string axis, int i, float fallback) => json[axis] is JsonArray a && a.Count == 2 ? (float)a[i]!.GetValue<double>() : fallback;
        var bottom = (float)json["bottom"]!.GetValue<double>();
        var top = (float)json["top"]!.GetValue<double>();
        var centre = new Vector3((body.Mesh.Min.X + body.Mesh.Max.X) * 0.5f, body.Mesh.Min.Y, (body.Mesh.Min.Z + body.Mesh.Max.Z) * 0.5f);
        var min = centre + new Vector3(Get("x", 0, 0), bottom, Get("z", 0, 0)) * k;
        var max = centre + new Vector3(Get("x", 1, 0), top, Get("z", 1, 0)) * k;
        var offset = new Vector3((min.X + max.X) * 0.5f, min.Y, (min.Z + max.Z) * 0.5f);
        var scale = itemHeight > 1e-6f ? (max.Y - min.Y) / itemHeight : 1;
        return (offset, scale, min.Y, min, max);
    }
}
