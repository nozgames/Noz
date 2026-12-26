//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A band wound round a limb: a wrap, a cuff, a bandage, a strap.
//
//      band LeftForeArm@0.85 wide=0.06 [off=0.006] [turns=1] [step=0.04] [sides=8] to=wrap gradient=cloth [tone=0.6] [part=] [both=on]
//
//  0 is where the bone begins, 1 where it ends; there is the middle of its first turn. It lies `off` over the skin, by rays from the bone outwards, and is
//  widened till none of its flat sides cuts into that. What it lies over includes a sleeve worn there. Its edges go down into the skin, so one sees no gap.
//  One turn is closed; of several each begins `step` farther along and lies over the one before. It is weighted as the skin under it, and bends with that.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class Steps
{
    private const float Sunken = 0.001f;                // metres: so far its edges go into the skin

    // Across the band at one place: along the limb below and above, each in the skin and outside.
    private readonly record struct BandCut(Vector3 LowIn, Vector3 Low, Vector3 High, Vector3 HighIn, MeshWeight[]? LowHeld, MeshWeight[]? HighHeld);

    private void Band(Words words)
    {
        if (words["along"] != null) { Strap(words); return; }
        if ((words["over"] ?? words["ends"] ?? words["hang"] ?? words["fade"]) != null) throw new ArtException($"`{words.Text}`: over=, ends=, hang= and fade= go with along=, a band on the body along a path");
        if (words.What is not [var where]) throw new ArtException($"`{words.Text}`: band <bone>@<0..1> wide=0.06 to=name gradient=: LeftForeArm@0.85; or along=x,y,z:x,y,z, flat on the body by these places");
        var at = where.IndexOf('@');
        var share = 0.5f;
        if (at >= 0 && (!Text.Number(where[(at + 1)..], out share) || share is < 0f or > 1f)) throw new ArtException($"`{words.Text}`: {where}: after the @ comes how far along the bone, 0 to 1");
        var name = words["to"] is { Length: > 0 } to ? to : throw new ArtException($"`{words.Text}`: band needs to=name, what its planes are called");
        var gradient = words["gradient"] ?? throw new ArtException($"`{words.Text}`: band needs gradient=");
        CheckGradient(words, gradient);
        var tone = words.Number("tone") ?? 0.5f;
        if (tone is < 0f or > 1f) throw new ArtException($"`{words.Text}`: tone={words["tone"]} is 0 to 1");
        var wide = words.Number("wide") ?? throw new ArtException($"`{words.Text}`: band needs wide=, in metres along the limb: wide=0.06");
        var (off, count, sides) = (words.Number("off") ?? 0.006f, words.Number("turns") ?? 1f, (int)(words.Number("sides") ?? 8f));
        if (wide is < 0.002f or > 1f || off is < 0.0005f or > 0.2f) throw new ArtException($"`{words.Text}`: wide= and off= are in metres, 0.06 and 0.006 for a wrap");
        if (sides is < 4 or > 32) throw new ArtException($"`{words.Text}`: sides is 4 to 32");
        if (count != MathF.Floor(count) || count is < 1f or > 12f) throw new ArtException($"`{words.Text}`: turns is a whole number, 1 to 12");
        var turns = (int)count;
        var step = words.Number("step") ?? (turns > 1 ? wide * 0.6f : 0f);
        if (turns == 1 && step != 0f) throw new ArtException($"`{words.Text}`: step= is from one turn to the next, and this has one");

        var bone = Bones.Find(b => b.Name == Given(words, at < 0 ? where : where[..at])[0].Bone)!;
        var axis = Vector3.Normalize(Vector3.Transform(Vector3.UnitY, MeshFile.BoneRestRotation(bone)));
        var side = Vector3.Normalize(Vector3.Cross(axis, MathF.Abs(axis.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
        var ahead = Vector3.Cross(axis, side);
        var start = bone.Head + axis * (bone.Length * share);
        Vector3 Way(float angle) => side * MathF.Cos(angle) + ahead * MathF.Sin(angle);

        // The limb's own skin and what is worn there, not the hip beside a hand.
        MeshFace[] all = [.. Mesh.Faces];
        var near = Bones.Where(b => b.Name == bone.Name || b.Name == bone.Parent || b.Parent == bone.Name).Select(b => b.Name).ToHashSet(StringComparer.Ordinal);
        var skin = new List<(int Face, Vector3 A, Vector3 B, Vector3 C)>();
        for (var f = 0; f < all.Length; f++)
        {
            var its = all[f].Vertices;
            if (its.Any(v => Mesh.WeightsOf(v) is not { Length: > 0 } held || !near.Contains(held.MaxBy(w => w.Weight).Bone))) continue;
            for (var i = 2; i < its.Length; i++) skin.Add((f, Mesh.Vertices[its[0]], Mesh.Vertices[its[i - 1]], Mesh.Vertices[its[i]]));
        }

        // How far out the skin is there, and which face it is.
        (float Far, int Face) Out(float along, float angle)
        {
            var (from, way, far, face) = (start + axis * along, Way(angle), -1f, -1);
            foreach (var (f, a, b, c) in skin)
                if (Met(from, way, a, b, c) is { } hit && hit > far) (far, face) = (hit, f);
            return face >= 0 ? (far, face) : throw new ArtException(FormattableString.Invariant($"`{words.Text}`: no skin goes round {MeshWhole.LastOf(bone.Name)} {along * 100f:0.#} cm from {where}: is it past the limb's end? Another place, or a smaller wide="));
        }

        // Its corners: first where the skin is, then out till the flat sides between them clear it.
        const int Fine = 5;
        var stations = turns * sides + (turns > 1 ? 1 : 0);
        var spans = turns * sides;
        var (low, high) = (new float[stations], new float[stations]);
        float Angle(int i) => i * MathF.Tau / sides;
        float Along(float i) => step * i / sides;
        float Over(float i) => off * Math.Min(1 + (int)(i / sides + 1e-4f), turns);      // a turn over the one before
        for (var i = 0; i < stations; i++) (low[i], high[i]) = (Out(Along(i) - wide * 0.5f, Angle(i)).Far + Over(i), Out(Along(i) + wide * 0.5f, Angle(i)).Far + Over(i));
        // Of each side what it has to clear: how far round it and how far along, 0 to 1, and how far out.
        var asked = Enumerable.Range(0, spans).Select(_ => new List<(float Round, float Along, float Far)>()).ToArray();
        for (var i = 0; i < spans; i++)
            for (var u = 0; u < Fine; u++)
                for (var v = 0; v < Fine; v++)
                    if (i + u / (Fine - 1f) is var s) asked[i].Add((u / (Fine - 1f), v / (Fine - 1f), Out(Along(s) + wide * (v / (Fine - 1f) - 0.5f), s * MathF.Tau / sides).Far + Over(i)));
        // And each corner of the skin under it: a knuckle or a ridge can lie between two of those.
        foreach (var p in skin.SelectMany(t => new[] { t.A, t.B, t.C }).Distinct())
        {
            var from = p - start;
            var (x, y, along) = (Vector3.Dot(from, side), Vector3.Dot(from, ahead), Vector3.Dot(from, axis));
            var round = MathF.Atan2(y, x) / MathF.Tau * sides;
            if (round < 0f) round += sides;
            for (var turn = 0; turn < turns; turn++)
            {
                var s = round + turn * sides;
                var i = Math.Min((int)s, spans - 1);
                if ((along - Along(s)) / wide + 0.5f is >= 0f and <= 1f and var t) asked[i].Add((Math.Clamp(s - i, 0f, 1f), t, MathF.Sqrt(x * x + y * y) + Over(i)));
            }
        }
        for (var again = 0; again < 6; again++)
            for (var i = 0; i < spans; i++)
            {
                var (j, less) = ((i + 1) % stations, 0f);
                foreach (var (u, t, far) in asked[i])
                {
                    // Where the straight line from corner to corner is, that way out.
                    var angle = u * MathF.Tau / sides;
                    var (a, b) = (float.Lerp(low[i], high[i], t), float.Lerp(low[j], high[j], t));
                    var flat = a * b * MathF.Sin(MathF.Tau / sides) / (a * MathF.Sin(angle) + b * MathF.Sin(MathF.Tau / sides - angle));
                    less = MathF.Max(less, far - flat);
                }
                if (less < 1e-5f) continue;
                foreach (var k in (ReadOnlySpan<int>)[i, j]) (low[k], high[k]) = (low[k] + less, high[k] + less);
            }

        var made = new BandCut[stations];
        for (var i = 0; i < stations; i++)
        {
            var (below, above, way) = (Along(i) - wide * 0.5f, Along(i) + wide * 0.5f, Way(Angle(i)));
            Vector3 At(float along, float far) => start + axis * along + way * far;
            var (down, up) = (Out(below, Angle(i)), Out(above, Angle(i)));
            made[i] = new(At(below, MathF.Max(down.Far - Sunken, 0f)), At(below, low[i]), At(above, high[i]), At(above, MathF.Max(up.Far - Sunken, 0f)),
                WeightsAt(all[down.Face], At(below, down.Far)), WeightsAt(all[up.Face], At(above, up.Far)));
        }

        var part = words["part"];
        var like = part == null ? -1 : Array.LastIndexOf([.. Mesh.Groups.SelectMany(g => g.Faces.Select(_ => g.Part ?? ""))], part);
        var edit = Begin();
        var faces = new List<int>(Make(made, start, axis));
        if (words.On("both"))
        {
            var across = 2f * MeshMiddle.Of(Mesh.Vertices);
            Vector3 Mirrored(Vector3 p) => p with { X = across - p.X };
            faces.AddRange(Make([.. made.Select(m => new BandCut(Mirrored(m.LowIn), Mirrored(m.Low), Mirrored(m.High), Mirrored(m.HighIn), Turned(m.LowHeld), Turned(m.HighHeld)))], Mirrored(start), axis with { X = -axis.X }));
        }
        Commit(edit, faces, FormattableString.Invariant($"a band of {Of(turns, "turns")} and {sides} sides round {MeshWhole.LastOf(bone.Name)}{(words.On("both") ? ", and its twin" : "")}: {Of(faces.Count, "faces")}, {off * 100f:0.##} cm over the skin and up to {(low.Concat(high).Max() - off) * 200f:0.#} cm across; open underneath, its edges in the skin; planes {Look.Few([.. faces.Select(edit.FacePlane).Distinct()], 8)}"));
        if (part != null && like < 0) IntoPart(words, part, faces.Count);

        int[] Make(BandCut[] its, Vector3 middle, Vector3 axis)
        {
            var at = its.Select(s => new[] { New(s.LowIn, s.LowHeld), New(s.Low, s.LowHeld), New(s.High, s.HighHeld), New(s.HighIn, s.HighHeld) }).ToArray();
            var planes = new Dictionary<string, List<int>>();
            for (var i = 0; i < spans; i++)
            {
                var (a, b) = (at[i], at[(i + 1) % its.Length]);
                var turn = turns > 1 ? $"{i / sides + 1}_" : "";
                var outward = (its[i].Low + its[i].High + its[(i + 1) % its.Length].Low + its[(i + 1) % its.Length].High) * 0.25f - middle;
                Face($"{name}_{turn}{i % sides + 1}", [a[1], b[1], b[2], a[2]], outward - axis * Vector3.Dot(outward, axis));
                Face($"{name}_{turn}low", [a[0], b[0], b[1], a[1]], -axis);
                Face($"{name}_{turn}high", [a[2], b[2], b[3], a[3]], axis);
            }
            if (turns > 1)
            {
                Face($"{name}_start", at[0], its[0].Low - its[1].Low);
                Face($"{name}_end", at[^1], its[^1].Low - its[^2].Low);
            }
            foreach (var (plane, those) in planes) MeshPlanes.Assign(edit, those, plane, gradient, tone);
            return [.. planes.Values.SelectMany(p => p)];

            int New(Vector3 place, MeshWeight[]? held)
            {
                var v = edit.AddVertex(Rounded(place));
                edit.SetWeights(v, held);
                return v;
            }

            void Face(string plane, int[] corners, Vector3 way)
            {
                var (p, q, r) = (edit.Position(corners[0]), edit.Position(corners[1]), edit.Position(corners[2]));
                if (Vector3.Dot(Vector3.Cross(q - p, r - p), way) < 0f) corners = [.. corners.Reverse()];
                var f = edit.AddFace(like, corners, [.. corners.Select(_ => tone)], after: false);
                edit.SetFacePlane(f, "");
                (planes.TryGetValue(plane, out var its) ? its : planes[plane] = []).Add(f);
            }
        }
    }

    // How far along a ray it meets a triangle, from either side.
    private static float? Met(Vector3 from, Vector3 way, Vector3 a, Vector3 b, Vector3 c)
    {
        var (u, v) = (b - a, c - a);
        var p = Vector3.Cross(way, v);
        var det = Vector3.Dot(u, p);
        if (MathF.Abs(det) < 1e-12f) return null;
        var s = from - a;
        var x = Vector3.Dot(s, p) / det;
        var q = Vector3.Cross(s, u);
        var y = Vector3.Dot(way, q) / det;
        // A hair over the edge, so that no ray slips between two triangles.
        return x < -1e-4f || y < -1e-4f || x + y > 1f + 1e-4f || Vector3.Dot(v, q) / det is var far && far <= 0f ? null : Vector3.Dot(v, q) / det;
    }
}
