//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What the ground and his own weight would have to do to a body for it to move as a clip has it: raw numbers, a
//  frame each, that ClipFaults.Forces.cs judges. The middle of the body (BodyMiddle) says how hard he is pushed; the
//  place where that push would have to come out of the ground says whether what he stands on can give it. So a step, a fall
//  and a lean into a run need no reason of their own: there the push goes through his feet.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed class ClipForces
{
    public const float G = 9.81f;
    private const float Span = 0.067f;                  // seconds to either side a speed is taken over: what a key trembles is no push
    private const int Skins = 500;                      // places of his skin that may touch the ground

    public readonly Vector3[] Middle;                   // [frame], metres
    public readonly Vector3[] Push;                     // ... what speeds it up, m/s2
    public readonly float[] Low;                        // the lowest of his skin over the ground
    public readonly float[] Outside;                    // how far past what he stands on the push would have to come from; NaN: nothing is on the ground
    public readonly Vector3[] Swing;                    // what turns about his middle, m2/s of a body of 1 kg
    private readonly Motion _motion;
    private readonly int _span;

    public static ClipForces? Of(Game game, Motion motion) => motion.Uneven || motion.Feet.Length < 2 || motion.Count < 6 ? null : new ClipForces(game, motion);

    private ClipForces(Game game, Motion motion)
    {
        _motion = motion;
        var (count, step, mesh) = (motion.Count, motion.Step, motion.Take.Mesh);
        _span = Math.Max((int)MathF.Round(Span / step), 1);
        var rig = RigImporter.BuildRig(motion.Model.Source, []);
        var body = new BodyMiddle(game, motion.Model, new PoseBody(motion.Model, mesh, rig));
        var models = motion.Poses.Select(pose => { var model = new JointPose[pose.Length]; AnimSampler.ModelPoses(rig.Parents, pose, model); return model; }).ToArray();
        Middle = [.. models.Select(m => Vector3.Transform(body.At(m), mesh.RootTransform))];
        Push = [.. Enumerable.Range(0, count).Select(f => Bent(Middle, f))];

        // Every part of him goes round the middle, and is turned itself: that is small but for the trunk.
        Swing = new Vector3[count];
        var parts = Enumerable.Range(0, body.Weight.Length).Where(j => body.Weight[j] > 0f).ToArray();
        var places = models.Select(m => parts.Select(j => Vector3.Transform(body.Of(m, j), mesh.RootTransform)).ToArray()).ToArray();
        for (var f = 0; f < count; f++)
        {
            var sum = Vector3.Zero;
            for (var i = 0; i < parts.Length; i++)
                sum += body.Weight[parts[i]] * Vector3.Cross(places[f][i] - Middle[f], Speed(g => places[g][i] - Middle[g], f));
            var trunk = body.Weight.Where((_, j) => body.Part[j] is "chest" or "belly" or "hips").Sum();
            Swing[f] = sum + Spin(f, motion.Joint("spine2") is >= 0 and var c ? c : motion.Hips) * trunk * 0.008f * motion.Height * motion.Height;
        }

        // Where he touches the ground: some of his skin, evenly taken.
        var skin = mesh.Vertices.Select((v, i) => (v.Position, i)).DistinctBy(v => v.Position).Select(v => v.i).ToArray();
        var soles = motion.Feet.SelectMany(o => o.Sole).ToHashSet();
        var every = Math.Max(skin.Length / Skins, 1);
        int[] taken = [.. skin.Where((v, i) => i % every == 0 && !soles.Contains(v)), .. motion.Feet.SelectMany(o => o.Sole.Where((_, i) => i % Math.Max(o.Sole.Length / 24, 1) == 0))];
        Low = new float[count];
        var on = new List<Vector2>[count];
        Parallel.For(0, count, f =>
        {
            var low = float.MaxValue;
            var (its, at) = (new List<Vector2>(), motion.SkinAt(f));
            foreach (var i in taken)
            {
                ref readonly var v = ref mesh.Vertices[i];
                var p = SkinnedMesh.SkinPosition(v.Position, v.Joint0, v.Joint1, v.Joint2, v.Joint3, v.Weights, at);
                low = MathF.Min(low, p.Y - motion.Ground);
                if (p.Y - motion.Ground < 0.015f * motion.Height) its.Add(new Vector2(p.X, p.Z));
            }
            (Low[f], on[f]) = (low, its);
        });
        Outside = new float[count];
        for (var f = 0; f < count; f++)
        {
            // What comes down in a moment or left a moment ago takes its share too.
            var near = Enumerable.Range(f - 1, 3).Where(g => g >= 0 && g < count).SelectMany(g => on[g]).ToList();
            var weight = G + Push[f].Y;
            if (on[f].Count == 0 || weight < 0.15f * G) { Outside[f] = float.NaN; continue; }
            var high = Middle[f].Y - motion.Ground;
            var turn = Speed(g => Swing[g], f);
            var foot2 = new Vector2(Middle[f].X - high * Push[f].X / weight - turn.Z / weight, Middle[f].Z - high * Push[f].Z / weight + turn.X / weight);
            Outside[f] = Past(foot2, near);
        }
    }

    // The bend of a way, a second a second. A loop goes on over its end.
    public Vector3 Bent(Vector3[] way, int f)
    {
        var (a, b) = (At(way, f - _span), At(way, f + _span));
        if (!_motion.Course.Loop && (f < _span || f + _span >= way.Length))
        {
            f = Math.Clamp(f, Math.Min(_span, way.Length / 2), Math.Max(way.Length - 1 - _span, way.Length / 2));
            (a, b) = (At(way, f - _span), At(way, f + _span));
        }
        return (a + b - 2f * way[f]) / (_span * _span * _motion.Step * _motion.Step);
    }

    private Vector3 At(Vector3[] way, int f)
    {
        var last = way.Length - 1;
        if (f >= 0 && f <= last) return way[f];
        if (!_motion.Course.Loop) return way[Math.Clamp(f, 0, last)];
        var gone = Motion.Flat(way[last] - way[0]);
        return f < 0 ? way[f + last] - gone : way[f - last] + gone;
    }

    public Vector3 Speed(Func<int, Vector3> way, int f)
    {
        var last = _motion.Count - 1;
        int a = f - _span / 2 - 1, b = f + _span / 2 + 1;
        if (!_motion.Course.Loop) (a, b) = (Math.Max(a, 0), Math.Min(b, last));
        Vector3 At(int g) => way(g < 0 ? g + last : g > last ? g - last : g);
        return b == a ? Vector3.Zero : (At(b) - At(a)) / ((b - a) * _motion.Step);
    }

    // How fast and about what a joint turns, radians a second.
    public Vector3 Spin(int f, int joint)
    {
        var (a, b) = (Math.Max(f - 1, 0), Math.Min(f + 1, _motion.Count - 1));
        var d = Quaternion.Normalize(_motion.Turned(b, joint) * Quaternion.Conjugate(_motion.Turned(a, joint)));
        if (d.W < 0f) d = -d;
        var axis = new Vector3(d.X, d.Y, d.Z);
        return axis.LengthSquared() < 1e-12f ? Vector3.Zero : Vector3.Normalize(axis) * (2f * MathF.Acos(MathF.Min(d.W, 1f)) / ((b - a) * _motion.Step));
    }

    // How far a place is outside what these places enclose; 0 inside.
    public static float Past(Vector2 p, List<Vector2> of)
    {
        var hull = Hull(of);
        if (hull.Count == 0) return float.NaN;
        if (hull.Count == 1) return Vector2.Distance(p, hull[0]);
        var (inside, near) = (hull.Count > 2, float.MaxValue);
        for (var i = 0; i < hull.Count; i++)
        {
            var (a, b) = (hull[i], hull[(i + 1) % hull.Count]);
            var way = b - a;
            if (way.X * (p.Y - a.Y) - way.Y * (p.X - a.X) < 0f) inside = false;
            near = MathF.Min(near, Vector2.Distance(p, a + way * Math.Clamp(Vector2.Dot(p - a, way) / MathF.Max(way.LengthSquared(), 1e-12f), 0f, 1f)));
        }
        return inside ? 0f : near;
    }

    // Round them, against the clock.
    private static List<Vector2> Hull(List<Vector2> of)
    {
        var all = of.Distinct().OrderBy(p => p.X).ThenBy(p => p.Y).ToArray();
        if (all.Length < 3) return [.. all];
        var hull = new List<Vector2>();
        foreach (var way in new[] { all, [.. all.Reverse()] })
        {
            var from = hull.Count;
            foreach (var p in way)
            {
                while (hull.Count >= from + 2 && (hull[^1] - hull[^2]) is var u && (p - hull[^2]) is var v && u.X * v.Y - u.Y * v.X <= 0f) hull.RemoveAt(hull.Count - 1);
                hull.Add(p);
            }
            hull.RemoveAt(hull.Count - 1);
        }
        return hull;
    }
}
