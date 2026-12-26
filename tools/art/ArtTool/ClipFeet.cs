//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The feet of a clip being worked on, put where they belong by bending the leg (PoseLayers3D.SolveTwoBone);
//  the foot keeps the way it is turned.
//
//      plant       a foot that stands stays there, and none is under the ground; one that comes back nearly to where
//                  it began, in what plays once, comes back to just there
//      a join      a foot that stands before and after it, elsewhere, steps over instead of sliding
//

using System.Numerics;
using MeshConvert.AutoRig;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class ClipWork
{
    private const float Home = 0.03f;                   // of the height: a foot that ends so near to where it began is meant to end there
    private const float Ease = 0.1f;                    // seconds a foot takes to where it is put, and back

    private (int Up, int Knee, int Foot)? Leg(Motion.Foot foot)
    {
        var at = _rig.FindJoint(_mesh.JointNames[foot.Joint]);
        if (at < 0 || _rig.Parents[at] is not (>= 0 and var knee) || _rig.Parents[knee] is not (>= 0 and var up) || up == _hips || _rig.Parents[up] < 0) return null;
        return (up, knee, at);
    }

    // The ankle to a place in the file's space, the foot turned as given.
    private void Put(JointPose[] pose, (int Up, int Knee, int Foot) leg, Vector3 place, Quaternion turned)
    {
        var models = Models(pose);
        var world = new Matrix4x4[pose.Length];
        // A leg that is straight bends the way the foot points; without toes, where it was turned to from ahead.
        var ahead = Enumerable.Range(0, pose.Length).Where(j => _rig.Parents[j] == leg.Foot).Select(j => Motion.Flat(models[j].Translation - models[leg.Foot].Translation)).FirstOrDefault();
        if (ahead.Length() <= 1e-4f && Matrix4x4.Decompose(_rig.RestModel[leg.Foot], out _, out var rest, out _))
            ahead = Motion.Flat(Vector3.Transform(InFile(Vector3.UnitZ), Quaternion.Concatenate(Quaternion.Inverse(rest), models[leg.Foot].Rotation)));
        var pole = models[leg.Knee].Translation + (ahead.Length() > 1e-4f ? Vector3.Normalize(ahead) * (0.03f * _height) : Vector3.Zero);
        PoseLayers3D.SolveTwoBone(pose, world, models[_rig.Parents[leg.Up]].ToMatrix(), leg.Up, leg.Knee, leg.Foot, place, pole, turned, true, 1f);
    }

    // A way in the game's metres, in the file's.
    private Vector3 InFile(Vector3 way) => Matrix4x4.Invert(_mesh.RootTransform, out var inverse) ? Vector3.TransformNormal(way, inverse) : way;

    private static float Smooth(float t) => t <= 0f ? 0f : t >= 1f ? 1f : t * t * (3f - 2f * t);

    // ---- plant ----

    private void Plant()
    {
        var moved = new Dictionary<string, (float Most, float Raised)>();
        // Raised out of the ground, a foot stands at other frames than before: looked at again.
        for (var round = 0; round < 3 && Planted(moved); round++) { }
        Said.Add(moved.Count == 0 ? "the feet stand already" : string.Join("; ", moved.Select(m => FormattableString.Invariant($"{m.Key} moved by {m.Value.Most * 100f:0.#} cm at most{(m.Value.Raised >= 0.005f ? $", and {m.Value.Raised * 100f:0.#} cm up out of the ground" : "")}"))));
    }

    private bool Planted(Dictionary<string, (float Most, float Raised)> moved)
    {
        var motion = Made("plant");
        var legs = motion.Feet.Where(f => Leg(f) != null).ToArray();
        if (legs.Length == 0) throw new ArtException($"`{_model.Name}` has no feet by their names on legs of two bones, so none to plant");
        var changed = false;
        foreach (var foot in legs)
        {
            var leg = Leg(foot)!.Value;
            var moves = new Vector3[motion.Count];
            var stands = foot.Stands.Select(s => (From: (int)MathF.Round(s.From / motion.Step), To: (int)MathF.Round(s.To / motion.Step), s.Drift)).ToList();
            // A loop's last stand goes on in its first.
            var round = _loop == true && stands.Count > 1 && stands[0].From == 0 && stands[^1].To == motion.Count - 1;
            // Back where it began, but for a little: it ends just there.
            var home = _loop != true && motion.Belt == Vector3.Zero && stands.Count > 1 && stands[0].From == 0 && stands[^1].To >= motion.Count - 2;
            Vector3 Spot(int i) => foot.Middle[stands[i].From] + (stands[i].Drift.Aggregate(Vector3.Min) + stands[i].Drift.Aggregate(Vector3.Max)) * 0.5f;
            var back = home ? Motion.Flat(Spot(0) - Spot(stands.Count - 1)) : Vector3.Zero;
            if (back.Length() > Home * motion.Height) back = Vector3.Zero;
            for (var i = 0; i < stands.Count; i++)
            {
                if (round && i == stands.Count - 1) break;
                var (from, to, drift) = stands[i];
                var before = round && i == 0 ? stands[^1] : default;
                var led = before.Drift is { } its ? its[^1] : Vector3.Zero;
                // To the middle of where it has been: the leg has least to reach.
                var places = drift.Select(d => d + led).Concat(before.Drift ?? []).ToArray();
                var middle = (places.Aggregate(Vector3.Min) + places.Aggregate(Vector3.Max)) * 0.5f;
                for (var f = from; f <= to; f++) moves[f] = middle - drift[f - from] - led + (i == stands.Count - 1 ? back : Vector3.Zero);
                if (before.Drift != null) for (var f = before.From; f <= before.To; f++) moves[f] = middle - before.Drift[f - before.From];
                var ramp = Math.Max((int)MathF.Round(Ease / motion.Step), 1);
                Fade(to, 1, i + 1 < stands.Count ? stands[i + 1].From : motion.Count);
                Fade(before.Drift != null ? before.From : from, -1, before.Drift != null ? stands[^2].To : i > 0 ? stands[i - 1].To : -1);

                void Fade(int edge, int way, int next)
                {
                    // Between two stands each has its half.
                    for (var k = 1; k <= ramp && edge + k * way is var f && f >= 0 && f < motion.Count && f != next; k++) moves[f] += moves[edge] * (1f - Smooth(k / (ramp + 1f)));
                }
            }
            var most = moves.Max(m => m.Length());
            for (var f = 0; f < moves.Length; f++) moves[f].Y = MathF.Max(-foot.Low[f] - 0.002f * motion.Height, 0f);
            var raised = moves.Max(m => m.Y);
            if (most < 0.002f && raised < 0.002f) continue;
            for (var f = 0; f <= End; f++)
            {
                var at = Math.Clamp(f / Fps / motion.Step, 0f, moves.Length - 1);
                var move = Vector3.Lerp(moves[(int)at], moves[Math.Min((int)at + 1, moves.Length - 1)], at - (int)at);
                if (move.LengthSquared() < 1e-9f) continue;
                var model = Models(_played[f])[leg.Foot];
                Put(_played[f] = (JointPose[])_played[f].Clone(), leg, model.Translation + InFile(move), model.Rotation);
            }
            changed = true;
            var (all, up) = moved.GetValueOrDefault(foot.Name);
            moved[foot.Name] = (all + most, MathF.Max(up, raised));
        }
        if (changed) _keys = null;
        return changed;
    }

    // ---- across a join ----

    // Feet that stand through all of a blend and somewhere else after it.
    private void StepOver(int start, int count)
    {
        var motion = Made("join");
        var (from, to) = (start / Fps, (start + count) / Fps);
        var first = Models(_played[start]);
        var last = Models(_played[start + count]);
        var size = Vector3.TransformNormal(Vector3.UnitY, _mesh.RootTransform).Length();
        var steps = new List<(string Name, (int Up, int Knee, int Foot) Leg, float Far)>();
        foreach (var foot in motion.Feet)
            if (foot.Stands.Exists(s => s.From <= from + 0.001f && s.To >= to - 0.001f) && Leg(foot) is { } leg && Vector3.Distance(first[leg.Foot].Translation, last[leg.Foot].Translation) * size is var far && far > ClipFaults.Slide)
                steps.Add((foot.Name, leg, far));
        if (steps.Count == 0) return;
        // One after the other, the one with the longest way first.
        steps = [.. steps.OrderByDescending(s => s.Far)];
        for (var i = 0; i < steps.Count; i++)
        {
            var leg = steps[i].Leg;
            var (a, b) = (first[leg.Foot], last[leg.Foot]);
            for (var f = start + 1; f < start + count; f++)
            {
                var t = Math.Clamp((f - start) / (float)count * steps.Count - i, 0f, 1f);
                var place = Vector3.Lerp(a.Translation, b.Translation, Smooth(t));
                place.Y += MathF.Min(0.25f * steps[i].Far / size, 0.06f * _height) * MathF.Sin(MathF.PI * t);
                Put(_played[f] = (JointPose[])_played[f].Clone(), leg, place, Quaternion.Slerp(a.Rotation, b.Rotation, Smooth(t)));
            }
        }
        Said.Add($"instead of sliding {string.Join(" and then ", steps.Select(s => FormattableString.Invariant($"the {s.Name} steps {s.Far * 100f:0} cm")))}");
        if (steps.Max(s => s.Far) * steps.Count / (to - from) > 1.5f * motion.Height) Said.Add(FormattableString.Invariant($"that is quick for {to - from:0.00} s: over={steps.Sum(s => s.Far) / motion.Height:0.0#}s gives it time"));
    }
}
