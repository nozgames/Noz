//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  clip's step `weight`: what a body does because it weighs something, and a typed pose doesn't.
//
//      before a jump the hips sink and the legs push off; the landing goes through feet, knees, hips, chest and head,
//      one after the other, deeper the higher the fall, and up again slower than down
//      in the air the body's middle (BodyMiddle) goes along one arc, and a flip turns about it, faster curled than open
//      the weight is over the foot that stands before the other one leaves the ground; hips go against big arms
//
//  How much of each is the body's mass: art.cfg [mass], or `mass=`. Only the look changes: the clip is as long as
//  it was, he leaves the ground and comes down when he did, as high as he did, and markers stay. Where the clip
//  has less room than a body of that mass takes, the step does what there is room for and says what it lacks.
//

using System.Numerics;
using MeshConvert.Body;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class ClipWork
{
    // How long he is off the ground: the last frame before, the first after; -1 where the clip has none.
    private readonly record struct Air(int Off, int Land);

    private readonly List<Air> _jumps = [];     // those a step before this one was told of

    private float Mass(string? said) => said == null ? BodyMiddle.MassOf(_studio.Game, _model.Name)
        : Text.Number(said, out var mass) && mass is >= BodyMiddle.Least and <= BodyMiddle.Most ? mass : throw new ArtException(FormattableString.Invariant($"mass={said}: {BodyMiddle.Least} to {BodyMiddle.Most}, 1 is as heavy as people move, 2 twice that"));

    private void Weigh(string step, Func<string, string?> take)
    {
        if (End < 4) throw new ArtException("weight: too short");
        var mass = Mass(take("mass"));
        float One(string name, float normal, float least, float most) => take(name) is not { } said ? normal
            : Text.Number(said, out var number) && number >= least && number <= most ? number : throw new ArtException(FormattableString.Invariant($"`{step}`: {name}={least} to {most}"));
        var by = One("by", 1f, 0f, 2f);
        var fall = One("fall", 0f, 0f, 20f);
        var body = new PoseBody(_model, _mesh, _rig);
        if (body.Limbs.Count(l => l.Leg) < 2) throw new ArtException($"`{_model.Name}` has no two legs that weight could stand on");
        var middle = new BodyMiddle(_studio.Game, _model, body);
        var before = _played.ToArray();
        var was = Made("weight");
        var legs = body.Limbs.Where(l => l.Leg).ToArray();
        var (low, stood, over) = Contacts(body, before, legs);
        int? Moment(string name) => take(name) is { } at ? Math.Clamp((int)MathF.Round(At(at)), 0, End) : null;
        var (off, land) = (Moment("off"), Moment("land"));
        var said = Said.Count;

        var airs = Airs(low, off, land);
        if (off != null || land != null) _jumps.AddRange(airs);
        var metre = 1f / body.Metres(1f);
        if (_loop == true && airs.Count > 0) { Said.Add("a loop: what is in the air in it stays as it is"); airs.Clear(); }
        if (off == null && land == null && _loop != true)
        {
            // Up with both heels and hardly off his toes: on them, or a jump typed too low?
            var rest = legs.Select(l => _rig.RestModel[l.End].Translation.Y).ToArray();
            var heels = before.Select(p => { var at = Models(p); return legs.Select((l, i) => at[l.End].Translation.Y - rest[i]).Min() / _height; }).ToArray();
            for (var f = 0; f <= End; f++)
            {
                var from = f;
                while (f <= End && heels[f] > 0.01f) f++;
                if (f - from < 0.12f * Fps || heels[from..f].Max() < 0.05f || airs.Concat(_jumps).Any(a => a.Off < f && (a.Land < 0 || a.Land > from))) continue;
                Said.Add(FormattableString.Invariant($"from frame {Math.Max(from - 1, 0)} to {Math.Min(f, End)} he is up on his toes and hardly off the ground: left as it is; if that is a jump, `weight off={Math.Max(from - 1, 0)} land={Math.Min(f, End)}` before this one"));
            }
        }
        foreach (var air in airs)
        {
            var (rise, drop) = air.Off >= 0 || air.Land >= 0 ? Fly(middle, air, by, over) : (0f, 0f);
            // He stays where he is and the game takes him up: how far it says nobody.
            var unseen = MathF.Max(rise, drop) < 0.06f * _height;
            if (unseen) (rise, drop) = (0.4f * metre, 0.4f * metre);
            if (fall > 0f) drop = fall * metre;
            if (air.Off > 0) PushOff(body, legs, before, stood, air, rise / metre, mass, by);
            if (air.Land >= 0) TakeUp(body, legs, before, stood, air, drop / metre, mass, by, unseen && fall <= 0f);
        }
        Over(body, middle, legs, before, stood, airs, was, mass, by);
        _keys = null;
        Keep(body, before, was, 0f);        // (the chest carries both hands alike)
        if (Said.Count == said) Said.Add("he stands on both feet all the while and his arms do little: weight changes nothing here");
        else Said.Add(FormattableString.Invariant($"mass {mass:0.##}; as long as before, up and down when he was and as high, markers where they were"));
    }

    // How high the lowest of him is over the ground at each frame, and for each leg where its foot is on it (1): a foot that
    // slides as it lands is down as well, and who lies on his back is not in the air. Over: the same of any pose's joints.
    private (float[] Low, float[][] Down, Func<JointPose[], float> Over) Contacts(PoseBody body, JointPose[][] frames, PoseBody.Limb[] legs)
    {
        var models = frames.Select(Models).ToArray();
        var rest = _rig.RestModel.Min(m => m.Translation.Y);
        var soles = legs.Select(l => Enumerable.Range(0, _rig.JointCount).Where(j => j == l.End || body.Carries(l.End, j)).ToArray()).ToArray();
        // His trunk and his head are thick: whoever lies or rolls on them has their joints well over the ground.
        int[] trunk = [_hips, .. body.Joints("spine"), .. body.Joints("neck"), .. body.Limbs.Where(l => !l.Leg).Select(l => l.Root)];
        var thick = Enumerable.Range(0, _rig.JointCount).Select(j => trunk.Contains(j) ? 0.1f * _height : 0f).ToArray();
        var low = models.Select(at => at.Select((p, j) => p.Translation.Y - thick[j]).Min()).ToArray();
        // Where he stands at rest, or a little off it; a foot that sinks in once is not the ground.
        var ground = Math.Clamp(low.Order().ElementAt(low.Length / 10), rest - 0.01f * _height, rest + 0.025f * _height);
        return ([.. low.Select(y => y - ground)], [.. soles.Select(sole => models.Select(at => sole.Min(j => at[j].Translation.Y) <= ground + Touch * _height ? 1f : 0f).ToArray())],
            at => at.Select((p, j) => p.Translation.Y - thick[j]).Min() - ground);
    }

    private const float Touch = 0.012f;         // of the height: so near the ground is on it

    // Where nothing of him is on the ground.
    private List<Air> Airs(float[] low, int? off, int? land)
    {
        if (off != null || land != null)
        {
            if (off >= land) throw new ArtException($"he lands (frame {land}) before he is off (frame {off})");
            return [new Air(off ?? -1, land ?? -1)];
        }
        var airs = new List<Air>();
        for (var f = 0; f <= End; f++)
        {
            var from = f;
            while (f <= End && low[f] > Touch * _height) f++;
            if (f - from >= 0.12f * Fps && Enumerable.Range(from, f - from).Max(k => low[k]) > 0.022f * _height) airs.Add(new Air(from - 1, f > End ? -1 : f));
        }
        return airs;
    }

    // Through the air: his middle along one arc that is as high as before, and what he turns, about it. How far he goes up and comes down.
    private (float Rise, float Drop) Fly(BodyMiddle middle, Air air, float by, Func<JointPose[], float> over)
    {
        var (from, to) = (Math.Max(air.Off, 0), air.Land < 0 ? End : air.Land);
        var count = to - from;
        if (count < 3 || air.Off >= 0 != air.Land >= 0 && count < 0.12f * Fps) return (0f, 0f);
        by = MathF.Min(by, 1f);
        // The turn: all of it in the same way, as fast as the body is curled up.
        var models = Enumerable.Range(from, count + 1).Select(f => Models(_played[f])).ToArray();
        var ways = Enumerable.Range(0, count).Select(i => BodyMath.Log(Quaternion.Normalize(models[i + 1][_hips].Rotation * Quaternion.Conjugate(models[i][_hips].Rotation))) * Rad).ToArray();
        var sum = ways.Aggregate(Vector3.Zero, (a, b) => a + b);
        if (sum.Length() > 150f * Rad)
        {
            var axis = Vector3.Normalize(sum);
            var turned = new float[count + 1];
            for (var i = 0; i < count; i++) turned[i + 1] = turned[i] + Vector3.Dot(ways[i], axis);
            var ease = Enumerable.Range(0, count).Select(i => 1f / MathF.Max(0.5f * (middle.Spread(models[i], axis) + middle.Spread(models[i + 1], axis)), 1e-4f * _height * _height)).ToArray();
            var all = ease.Sum();
            var (now, most, when) = (0f, 0f, 0);
            for (var i = 0; i < count; i++)
            {
                var more = (now - turned[i]) * by;
                if (MathF.Abs(more) > MathF.Abs(most)) (most, when) = (more, i);
                if (i > 0) Around(from + i, middle.At(models[i]), Quaternion.CreateFromAxisAngle(axis, more));
                now += ease[i] / all * turned[count];
            }
            Said.Add(FormattableString.Invariant($"turns {MathF.Abs(turned[count]) / Rad:0} degrees about his own middle from frame {from} to {to}, {ease.Max() / ease.Min():0.0} times as fast curled up as opened; {MathF.Abs(most) / Rad:0} degrees other than before at frame {from + when}"));
        }
        var at = Enumerable.Range(from, count + 1).Select(f => middle.At(Models(_played[f]))).ToArray();
        var (a, b, top) = (at[0], at[^1], at.Max(p => p.Y));
        // The one arc through both ends that is as high.
        var (d, k) = (b.Y - a.Y, top - a.Y - (b.Y - a.Y) * 0.5f);
        var c = 0.5f * (k + MathF.Sqrt(MathF.Max(k * k - d * d * 0.25f, 0f)));
        var (far, frame) = (0f, from);
        for (var i = 1; i < count; i++)
        {
            var t = i / (float)count;
            var way = (Vector3.Lerp(a, b, t) + new Vector3(0f, 4f * c * t * (1f - t), 0f) - at[i]) * by;
            // Not into the ground.
            way.Y = MathF.Max(way.Y, -MathF.Max(over(Models(_played[from + i])), 0f));
            if (way.Length() > far) (far, frame) = (way.Length(), from + i);
            Shift(_played[from + i] = (JointPose[])_played[from + i].Clone(), way);
        }
        if (far > 0.004f * _height) Said.Add(FormattableString.Invariant($"in the air from frame {from} to {to}: his middle was up to {far / _height * 100f:0.#} % of his height off one arc, at frame {frame}, and goes along it now"));
        return (top - a.Y, top - b.Y);
    }

    // The whole body turned about a place in the file's space.
    private void Around(int frame, Vector3 place, Quaternion turn)
    {
        var pose = _played[frame] = (JointPose[])_played[frame].Clone();
        var at = Models(pose);
        var parent = _rig.Parents[_hips];
        var above = parent >= 0 ? at[parent].Rotation : Quaternion.Identity;
        pose[_hips].Rotation = Quaternion.Normalize(Quaternion.Conjugate(above) * turn * at[_hips].Rotation);
        var arm = at[_hips].Translation - place;
        Shift(pose, Vector3.Transform(arm, turn) - arm);
    }

    // The hips' height at each frame, as it was.
    private float[] Heights(JointPose[][] frames) => [.. frames.Select(p => Places(p)[_hips].Y)];
    private float Leg(JointPose[] pose, PoseBody.Limb leg)
    {
        var at = Models(pose);
        return Vector3.Distance(at[leg.Root].Translation, at[leg.Mid].Translation) + Vector3.Distance(at[leg.Mid].Translation, at[leg.End].Translation);
    }

    private void PushOff(PoseBody body, PoseBody.Limb[] legs, JointPose[][] before, float[][] stood, Air air, float rise, float mass, float by)
    {
        var tall = Leg(before[air.Off], legs[0]);
        var start = air.Off;
        while (start > 0 && stood.Any(s => s[start - 1] > 0f)) start--;
        var hips = Heights(before);
        var wanted = MathF.Min((0.07f + 0.17f * MathF.Sqrt(rise)) * MathF.Pow(mass, 0.35f) * by * tall, 0.45f * tall);
        // Down slowly, up at once.
        var (down, up) = (0.26f * MathF.Sqrt(mass) * Fps, 0.15f * MathF.Pow(mass, 0.25f) * Fps);
        var early = Math.Max(start, air.Off - (int)MathF.Ceiling(1.5f * (down + up)));
        var deepest = Enumerable.Range(early, air.Off - early + 1).MinBy(f => hips[f]);
        var sunk = Enumerable.Range(early, deepest - early + 1).Max(f => hips[f]) - hips[deepest];
        if (sunk >= 0.85f * wanted) { Said.Add(FormattableString.Invariant($"sinks by {sunk / tall * 100f:0} % of his legs before he is off at frame {air.Off}: enough for this jump")); return; }
        var room = air.Off - start;
        if (room < 0.4f * (down + up)) { Said.Add(FormattableString.Invariant($"he is off at frame {air.Off} and there is no room to sink before it: {down + up - room:0} frames are missing in front (a clip before it has to do it, or the game would have to wait)")); return; }
        var share = MathF.Min(room / (down + up), 1f);
        // One that goes down already goes deeper at the same frame.
        var bottom = sunk > 0.2f * wanted && deepest > start ? deepest : air.Off - MathF.Max(up * share, 1f);
        var first = MathF.Max(bottom - down * share, start);
        var deep = (wanted - sunk) * MathF.Sqrt(share);
        float Sink(float f) => f <= first || f >= air.Off ? 0f : f < bottom ? Smooth((f - first) / (bottom - first)) : 1f - Smooth((f - bottom) / (air.Off - bottom));
        for (var f = start; f < air.Off; f++) Down(body, f, deep * Sink(f), 11f * deep / (0.25f * tall) * Sink(f + 0.03f * Fps), -5f * Sink(f + 0.06f * Fps));
        Said.Add(FormattableString.Invariant($"sinks before he is off at frame {air.Off}: {(sunk + deep) / tall * 100f:0} % of his legs, lowest at frame {bottom:0} ({sunk / tall * 100f:0} % before)")
            + (share < 0.8f ? FormattableString.Invariant($"; a body of this mass takes {down + up - room:0} frames more for it than there are") : ""));
    }

    private void TakeUp(PoseBody body, PoseBody.Limb[] legs, JointPose[][] before, float[][] stood, Air air, float drop, float mass, float by, bool unseen)
    {
        var tall = Leg(before[air.Land], legs[0]);
        var hips = Heights(before);
        var last = air.Land;
        if (!Enumerable.Range(last, Math.Min(4, End - last + 1)).Any(f => stood.Any(s => s[f] > 0f))) { Said.Add($"lands at frame {air.Land}, and not on his feet: taken up as it was"); return; }
        while (last < End && (stood.Any(s => s[last + 1] > 0f) || last < air.Land + 3)) last++;
        var wanted = MathF.Min((0.06f + 0.27f * MathF.Sqrt(drop)) * MathF.Pow(mass, 0.35f) * by * tall, 0.5f * tall);
        // As long as it takes to stop what comes down so fast; up again slower.
        var (down, up) = (MathF.Max(2.2f * wanted / tall * 0.85f / MathF.Max(MathF.Sqrt(2f * 9.81f * drop), 1f), 0.08f) * MathF.Pow(mass, 0.2f) * Fps, 0.42f * MathF.Sqrt(mass) * Fps);
        var late = Math.Min(last, air.Land + (int)MathF.Ceiling(2.5f * down));
        var deepest = Enumerable.Range(air.Land, late - air.Land + 1).MinBy(f => hips[f]);
        var sunk = hips[air.Land] - hips[deepest];
        var note = unseen ? "; he does not rise in the clip, so a fall of 0.4 m is taken: fall=1.2 says another" : "";
        if (sunk >= 0.85f * wanted) { Said.Add(FormattableString.Invariant($"takes the landing at frame {air.Land} up by {sunk / tall * 100f:0} % of his legs: enough for this fall") + note); return; }
        var room = last - air.Land;
        if (room < 0.35f * (down + up)) { Said.Add(FormattableString.Invariant($"he lands at frame {air.Land} and his feet are down for {room} frames only: no room to take it up, {down + up - room:0} frames are missing (length, or the clip that comes after)")); return; }
        var share = MathF.Min(room / (down + up), 1f);
        // The time that is missing is taken from the way up.
        var bottom = air.Land + (sunk > 0.25f * wanted ? deepest - air.Land : MathF.Max(down * MathF.Sqrt(share), 1.5f));
        bottom = MathF.Min(bottom, air.Land + 0.5f * room);
        var end = MathF.Min(bottom + up, last);
        var deep = (wanted - sunk) * MathF.Sqrt(share);
        float Sink(float f) => f <= air.Land || f >= end ? 0f : f < bottom ? MathF.Sin(MathF.PI * 0.5f * (f - air.Land) / (bottom - air.Land)) : 1f - Smooth((f - bottom) / (end - bottom));
        // The chest after the hips, the head after the chest; heavy ones later.
        var wait = 0.045f * MathF.Sqrt(mass) * Fps;
        var bow = MathF.Min(13f * deep / (0.25f * tall), 22f);
        for (var f = air.Land; f <= last; f++)
        {
            // What comes late is still there when the clip ends, and it ends as it did.
            var rest = Smooth((last - f) / MathF.Max(3f * wait, 1f));
            Down(body, f, deep * Sink(f), bow * Sink(f - wait) * rest, 0.6f * bow * Sink(f - 2f * wait) * rest);
        }
        Said.Add(FormattableString.Invariant($"lands at frame {air.Land}: down by {(sunk + deep) / tall * 100f:0} % of his legs until frame {bottom:0} ({sunk / tall * 100f:0} % before), chest and head {wait / Fps:0.00} s after each other, up again until frame {end:0}")
            + (share < 0.8f ? FormattableString.Invariant($"; a body of this mass takes {down + up - room:0} frames more than there are, so less deep") : "") + note);
    }

    // The hips so much lower, the chest and the head bowed.
    private void Down(PoseBody body, int frame, float hips, float chest, float head)
    {
        if (hips == 0f && chest == 0f && head == 0f) return;
        var pose = _played[frame] = (JointPose[])_played[frame].Clone();
        Shift(pose, new Vector3(0f, -hips, 0f));
        var (back, neck) = (body.Joints("spine"), body.Joints("neck"));
        foreach (var joint in back) body.Lean(pose, joint, new Vector3(chest / back.Length, 0f, 0f));
        foreach (var joint in neck) body.Lean(pose, joint, new Vector3(head / neck.Length, 0f, 0f));
    }

    // On the ground: over the foot that stands before the other one leaves it, and against the arms.
    private void Over(PoseBody body, BodyMiddle middle, PoseBody.Limb[] legs, JointPose[][] before, float[][] stood, List<Air> airs, Motion was, float mass, float by)
    {
        var goes = Goes || MathF.Abs(_speed) > 0.1f * _height;
        var ways = new Vector3[End + 1];
        var models = before.Select(Models).ToArray();
        // A foot's middle: between its ankle and what hangs on it.
        Vector3 Foot(int f, PoseBody.Limb leg) => Array.FindIndex(_rig.Parents, p => p == leg.End) is >= 0 and var toe ? Vector3.Lerp(models[f][leg.End].Translation, models[f][toe].Translation, 0.5f) : models[f][leg.End].Translation;
        var around = 0.22f * MathF.Sqrt(mass) * Fps;
        var (most, when, whose) = (0f, 0, legs[0]);
        for (var i = 0; i < 2; i++)
        {
            var (on, free) = (stood[i], stood[1 - i]);
            for (var f = 0; f <= End; f++)
            {
                var from = f;
                while (f <= End && on[f] > 0f && free[f] <= 0f) f++;
                // A quick step is over before the body could go there.
                var share = Smooth(((f - from) / Fps - 0.12f) / 0.45f) * 0.7f * MathF.Min(by, 1.3f);
                if (share <= 0f) continue;
                f--;
                for (var k = Math.Max((int)(from - around), 0); k <= Math.Min((int)(f + around), End); k++)
                {
                    // There as the foot leaves, and back when it is down again.
                    var part = Smooth(k < from ? 1f - (from - k) / around : k > f ? 1f - (k - f) / around : 1f);
                    if (_loop != true) part *= Smooth(MathF.Min(k, End - k) / (0.15f * Fps));
                    var aside = Motion.Flat(models[k][legs[0].Root].Translation - models[k][legs[1].Root].Translation);
                    if (part <= 0f || aside.LengthSquared() < 1e-10f) continue;
                    aside = Vector3.Normalize(aside);
                    var off = Motion.Flat(Foot(Math.Clamp(k, from, f), legs[i]) - middle.At(models[k]));
                    if (goes) off = aside * Vector3.Dot(off, aside);
                    var far = off.Length();
                    var near = 0.015f * _height;
                    if (far <= near) continue;
                    var way = off / far * MathF.Min((far - near) * share, 0.07f * _height) * part;
                    ways[k] += way;
                    if (way.Length() > most) (most, when, whose) = (way.Length(), k, legs[i]);
                }
            }
        }
        if (most > 0.004f * _height) Said.Add(FormattableString.Invariant($"his weight goes over {whose.Name} before the other foot lifts: {most / _height * 100f:0.#} % of his height at frame {when}"));

        // What the arms take of the middle one way the hips give back the other.
        var arms = Enumerable.Range(0, _rig.JointCount).Where(j => middle.Weight[j] > 0f && body.Limbs.Any(l => !l.Leg && (l.Root == j || body.Carries(l.Root, j)))).ToArray();
        if (!goes && arms.Length > 0 && body.Joints("spine") is { Length: > 0 } back)
        {
            var takes = models.Select(at => Motion.Flat(arms.Aggregate(Vector3.Zero, (sum, j) => sum + (middle.Of(at, j) - at[back[^1]].Translation) * middle.Weight[j]))).ToArray();
            var usual = takes.Aggregate(Vector3.Zero, (a, b) => a + b) / takes.Length;
            var (far, frame) = (0f, 0);
            for (var f = 0; f <= End; f++)
            {
                var stands = MathF.Max(stood[0][f], stood[1][f]);
                if (stands <= 0f) continue;
                // Eased where he leaves the ground and where the clip ends.
                var edge = airs.Select(a => MathF.Min(a.Off >= 0 && f <= a.Off ? a.Off - f : float.MaxValue, a.Land >= 0 && f >= a.Land ? f - a.Land : float.MaxValue)).DefaultIfEmpty(float.MaxValue).Min();
                if (_loop != true) edge = MathF.Min(edge, MathF.Min(f, End - f));
                var way = (usual - takes[f]) * (by * Smooth(edge / (0.15f * Fps)));
                ways[f] += way;
                if (way.Length() > far) (far, frame) = (way.Length(), f);
            }
            if (far > 0.004f * _height) Said.Add(FormattableString.Invariant($"the hips go against the arms, {far / _height * 100f:0.#} % of his height at frame {frame}"));
        }
        for (var f = 0; f <= End; f++) if (ways[f] != Vector3.Zero) Shift(_played[f] = (JointPose[])_played[f].Clone(), ways[f]);
    }
}
