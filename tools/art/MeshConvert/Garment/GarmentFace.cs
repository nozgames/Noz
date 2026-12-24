//
//  A face plate held by its bone (a mask on the head): `hold bone=Head seat=face`, or found by
//  `seat=auto` from its shape. The cap seat lowers an item from above until it sits, which a plate
//  open at the back cannot do (it takes a mask for a cap and shrinks it onto the skull).
//  The face seat, from the item where `place` puts it (the pictures' box):
//
//    size     per axis, as `measure <body> inside <item>` measures it (MeasureInside.cs): band by
//             band, each closed side's reach against the bone's part within it, scaled about the
//             item's centre so the part is inside by the gap (less `under`) on every closed side:
//             the wings clear the temples, the snout the nose;
//    push     moved back along the body's depth (-z), onto the face, until its nearest point is
//             the gap off the skin (or `under` below it), the skin of passed bones (touch, open)
//             left out;
//    report   points under the body's skin and the deepest, the plate's standoff by region (as
//             `measure standoff --by box` on the bone's skin), and the upper rim against the brow:
//             the seat moves and scales the plate whole, never bends it, so where the model's rim
//             was made for another brow it stands off it by what the model gives, and that is said
//             (the most over the nearest along the top), not hidden by a deeper push.
//
//  `under=<m>` trades skin for standing off: the plate may go that deep under the skin at its
//  nearest point (its rim tucked into the temples or the brow, the body's skin drawn over it), so
//  it sits nearer the face. 0 (the default) keeps it out of the skin.
//
//  Found from shape (seat=auto): the item's centre is in front of the middle of its bone's part,
//  and the line from its centre straight back meets none of its faces (it is open at the back).
//  A helmet (closed at the back) and goggles' strap (a ring, seated first) are not face plates.
//

using System.Numerics;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;

namespace MeshConvert.Garment;

public static class GarmentFace
{
    public const float MinScale = 1f, MaxScale = 1.6f;     // never smaller than drawn

    public sealed class Seat
    {
        public bool IsFace;
        public string Why = "";
        public Vector3[] P = [];
        public Vector3 Scale = Vector3.One, Centre;
        public float Push;                  // metres moved along +z (below 0: back onto the face)
        public float Clearance;             // the nearest point's signed distance off the skin
        public float StandOff;              // how far the last push moved it off the face (what the size could not clear)
        public int Under;                   // points under the body's skin
        public float Deepest;
        public Vector3 DeepestAt;
        public JsonObject? Standoff;
        public (float Nearest, float Most) Rim;
        public List<string> Notes = [];
    }

    private static List<int> PartSkin(Rigged body, int bone) =>
        Enumerable.Range(0, body.Mesh.P.Length).Where(v => body.Dominant(v) == bone).ToList();

    public static Seat Detect(Vector3[] placed, GarmentMesh g, Rigged body, int bone)
    {
        var seat = new Seat();
        var skin = PartSkin(body, bone);
        if (skin.Count < 8) { seat.Why = $"{body.Short[bone]} has too little skin to sit on"; return seat; }
        var centre = Vector3.Zero;
        foreach (var q in placed) centre += q / placed.Length;
        float zlo = skin.Min(v => body.Mesh.P[v].Z), zhi = skin.Max(v => body.Mesh.P[v].Z);
        var middle = 0.5f * (zlo + zhi);
        if (centre.Z <= middle) { seat.Why = $"the item's centre is not in front of the middle of {body.Short[bone]} (z {centre.Z:0.###} against {middle:0.###}): not a face plate"; return seat; }
        var surface = new TriSurface(placed, g.Mesh.Tris);
        if (surface.Segment(centre, centre - Vector3.UnitZ) >= 0) { seat.Why = "the item is closed behind its centre: not a face plate"; return seat; }
        seat.IsFace = true;
        seat.Why = $"a face plate on {body.Short[bone]}: in front of the part's middle and open at the back";
        return seat;
    }

    public static Seat Solve(Vector3[] placed, GarmentMesh g, Rigged body, int bone, TriSurface skinSurface, bool[]? pass, float gap, float under, bool asked)
    {
        var seat = Detect(placed, g, body, bone);
        if (!seat.IsFace && !asked) return seat;
        if (!seat.IsFace) seat.Notes.Add($"hold seat=face: {seat.Why}; seated as a face plate as asked");
        seat.IsFace = true;
        var n = placed.Length;
        var h = body.Mesh.H;
        var all = Enumerable.Range(0, n).ToList();

        // ---- depth, size, push ----
        // Depth: the plate moved along z until the part's front within it (the nose, the brow) is the
        // gap (less `under`) inside its front, the move `measure inside` gives an axis with one side
        // open. Size: at that depth, across and up, the part within the plate measured as `measure
        // inside` does, and the plate widened (never narrowed: the picture's size is the least) so its
        // closed sides clear the part by the gap (less `under`): the wings off the temples. Depth and
        // size again, a few turns. Last, the whole plate pushed to the gap (less `under`): what the
        // size could not clear (the bound, or a rim made for another brow) stands the plate off, by as
        // much as it takes, and the report says by how much.
        var bodyTris = body.Mesh.Tris.Where(t => body.Dominant(t.A) == bone && body.Dominant(t.B) == bone && body.Dominant(t.C) == bone).ToArray();
        var margin = gap - under;
        var centre = Vector3.Zero;
        foreach (var q in placed) centre += q / n;
        var reach = 0.15f * h;
        var target = gap - under;
        var step = 0.002f * h;
        var cur = (Vector3[])placed.Clone();
        float Clear(Vector3[] at, float dz, int[]? only)
        {
            var worst = float.MaxValue;
            var gate = new object();
            var shift = new Vector3(0, 0, dz);
            var list = only ?? all.ToArray();
            Parallel.For(0, list.Length, () => float.MaxValue, (i, _, local) =>
            {
                var d = skinSurface.Signed(at[list[i]] + shift, out var hit, reach);
                return pass != null && hit.Found && pass[hit.Tri] ? local : MathF.Min(local, d);
            }, local => { lock (gate) worst = MathF.Min(worst, local); });
            return worst;
        }
        // The move along z that brings the nearest of `only` (null: every point) to `goal`: back while
        // it stays clear, forward while it is not, then halved.
        float Push(Vector3[] at, int[]? only, float goal)
        {
            float lo, hi, z = 0;
            if (Clear(at, z, only) >= goal)
            {
                var k = 0;
                while (Clear(at, z - step, only) >= goal && k++ < 400) z -= step;
                (lo, hi) = (z - step, z);
            }
            else
            {
                var k = 0;
                while (Clear(at, z + step, only) < goal && k++ < 400) z += step;
                (lo, hi) = (z, z + step);
            }
            for (var i = 0; i < 16; i++)
            {
                var mid = 0.5f * (lo + hi);
                if (Clear(at, mid, only) >= goal) hi = mid;
                else lo = mid;
            }
            return hi;
        }
        var all3 = new List<int>(all);
        (float[] Scale, float[] Move) Ask(Vector3[] at) => InsideMeasure.Core(body.Mesh.P, bodyTris, at, all3, g.Mesh.Tris, 0.01f, margin, [1, 0, 2], "", null).Fit;
        var total = 0f;
        void Move(float dz)
        {
            for (var v = 0; v < n; v++) cur[v].Z += dz;
            total += dz;
        }
        var scale = Vector3.One;
        var turns = 0;
        for (; turns < 6; turns++)
        {
            var depth = Ask(cur).Move[2];
            Move(depth);
            var ask = Ask(cur).Scale;
            var want = Vector3.Clamp(scale * new Vector3(ask[0], ask[1], 1), new Vector3(MinScale), new Vector3(MaxScale));
            want.Z = 1;
            var change = want / scale;
            var mid = Vector3.Zero;
            foreach (var q in cur) mid += q / n;
            for (var v = 0; v < n; v++) cur[v] = mid + (cur[v] - mid) * change;
            scale = want;
            if (MathF.Abs(change.X - 1) < 0.005f && MathF.Abs(change.Y - 1) < 0.005f && MathF.Abs(depth) < 0.0005f) break;
        }
        var faceDepth = total;
        Move(Push(cur, null, target));
        if (scale.X >= MaxScale - 1e-4f || scale.Y >= MaxScale - 1e-4f)
            seat.Notes.Add($"face: the size reached its bound, {MaxScale} of the placed size");
        seat.Centre = centre;
        seat.Scale = scale;
        seat.Push = total;
        seat.P = cur;
        seat.Clearance = Clear(cur, 0, null);
        seat.StandOff = total - faceDepth;

        // ---- report ----
        var deepest = 0f;
        for (var v = 0; v < n; v++)
        {
            var d = skinSurface.Signed(seat.P[v], out var hit, reach);
            if (!hit.Found || d >= 0) continue;
            if (pass != null && pass[hit.Tri]) continue;
            seat.Under++;
            if (-d > deepest) { deepest = -d; seat.DeepestAt = seat.P[v]; }
        }
        seat.Deepest = deepest;
        seat.Standoff = Measures.Standoff(seat.P, all, body, body.Mesh.P, Measures.SkinTris(body, [body.Short[bone]]), "box");
        if (seat.Standoff["regions"]?["top"] is JsonObject top && (int)top["n"]! > 0)
            seat.Rim = ((float)(double)top["nearestMm"]! / 1000, (float)(double)top["mostMm"]! / 1000);
        seat.Notes.Add($"face: {seat.Why}; sized x{scale.X:0.###} across and y{scale.Y:0.###} up about its middle (as `measure inside` with the margin {margin * 1000:0.#} mm, at the depth it sits; {turns + 1} turns), " +
                       $"moved {total * 1000:+0.0;-0.0} mm along z: the part's front {margin * 1000:0.0} mm inside its front, then {seat.StandOff * 1000:0.0} mm more for the rest to clear; its nearest point {seat.Clearance * 1000:0.0} mm off the skin (asked {target * 1000:0.0}); " +
                       $"{seat.Under} points under the body's skin" + (seat.Under > 0 ? $", the deepest {deepest * 1000:0.0} mm at {seat.DeepestAt.X:0.###} {seat.DeepestAt.Y:0.###} {seat.DeepestAt.Z:0.###}" : "") +
                       $"; off the {body.Short[bone]}'s skin: {Measures.StandoffText(seat.Standoff)}");
        if (seat.StandOff > 0.002f && seat.Standoff["contact"] is JsonObject contact && contact["at"] is JsonArray cat)
            seat.Notes.Add($"face: what stands it off: its point at {(double)cat[0]!:0.###} {(double)cat[1]!:0.###} {(double)cat[2]!:0.###} against the {body.Short[bone]}'s skin, {seat.StandOff * 1000:0.0} mm further out than its front alone asks");
        if (seat.Rim.Most - seat.Rim.Nearest > 0.004f)
            seat.Notes.Add($"face: its upper rim stands {seat.Rim.Nearest * 1000:0.0} to {seat.Rim.Most * 1000:0.0} mm off the {body.Short[bone]}'s skin along the top: the model's rim is not this brow's shape " +
                           "(the seat moves and sizes the plate whole, never bends it; under=<m> lets it go nearer the face with its rim's ends under the skin, or by hand, or a model shaped for this brow)");
        return seat;
    }
}
