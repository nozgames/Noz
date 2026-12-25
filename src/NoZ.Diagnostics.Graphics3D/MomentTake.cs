//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A take: how a moment's owner moved, as the game drew it. Every skinned mesh he is drawn with (Shapes3D.Owner,
//  Shapes3D.Posed) becomes an ordinary clip on its own bones, a key a step, with all that blends, turns, springs and a
//  controller did to it:
//
//      <moment>-<mesh>.anim        travels=#true: he goes over the ground in it, from where he stood first; marker `cue`
//
//  Relative to a Carrier (the eye) it holds what moves against that, and doesn't travel. A mesh drawn twice in a frame,
//  a gun in each hand, has a take each. What a take lacks stands with it in facts.json: steps its mesh wasn't drawn in,
//  a pose a clip can't hold.
//

using System.Globalization;
using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Diagnostics;

internal sealed class MomentTake(Moment moment) : IDisposable
{
    // From: seconds after Play that its first frame is. Note: what is not in it.
    public sealed record Kept(string Mesh, string File, float From, float Seconds, string Note);

    private sealed class Drawn(SkinnedMesh mesh)
    {
        public readonly SkinnedMesh Mesh = mesh;
        public readonly List<(int Step, Matrix4x4 Model, Matrix4x4[] Skin)> Poses = [];
    }

    private readonly List<Drawn> _drawn = [];
    private readonly List<Kept> _written = [];
    private int _step;

    public IReadOnlyList<Kept> Written => _written;

    // The next frame drawn shows him after so many steps.
    public void Watch(int step)
    {
        _step = step;
        (Shapes3D.Watched, Shapes3D.Posed) = (moment.Owner!(), Add);
    }

    public void Rest() => (Shapes3D.Watched, Shapes3D.Posed) = (Shapes3D.Nobody, null);

    public void Dispose() => Rest();

    private void Add(SkinnedMesh mesh, in Matrix4x4 model, ReadOnlySpan<Matrix4x4> skin)
    {
        var at = model;
        if (moment.Carrier?.Invoke() is { } carrier && Matrix4x4.Invert(carrier, out var from)) at *= from;
        foreach (var drawn in _drawn)
        {
            if (drawn.Mesh != mesh) continue;
            if (drawn.Poses.Count == 0 || drawn.Poses[^1].Step != _step) { drawn.Poses.Add((_step, at, skin.ToArray())); return; }
            // The same one again, for a shadow or an outline.
            if (drawn.Poses[^1] is var last && last.Model == at && skin.SequenceEqual(last.Skin)) return;
        }
        var first = new Drawn(mesh);
        first.Poses.Add((_step, at, skin.ToArray()));
        _drawn.Add(first);
    }

    // cue: the step the moment's times count from, -1: from Play.
    public void Write(string folder, int cue, List<string> notes)
    {
        Rest();
        foreach (var drawn in _drawn.OrderByDescending(d => d.Mesh.JointCount))
        {
            var mesh = drawn.Mesh.Name[(drawn.Mesh.Name.LastIndexOf('/') + 1)..];
            var stem = $"{moment.Name}-{new string([.. mesh.Select(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' ? c : '_')])}";
            var name = stem;
            for (var n = 2; _written.Exists(w => w.File == name + AnimFile.Extension); n++) name = $"{stem}-{n}";
            var clip = ClipOf(drawn, cue, out var off);
            File.WriteAllText(Path.Combine(folder, name + AnimFile.Extension), clip.Write());
            var said = new List<string>();
            var steps = drawn.Poses[^1].Step - drawn.Poses[0].Step + 1;
            if (steps > drawn.Poses.Count) said.Add($"it was not drawn in {steps - drawn.Poses.Count} of its {steps} steps, what lies between is made up");
            if (drawn.Poses[0].Step > 0 || drawn.Poses[^1].Step < _step) said.Add(string.Create(CultureInfo.InvariantCulture, $"it was drawn from {drawn.Poses[0].Step * MomentFilm.Step:0.00} to {drawn.Poses[^1].Step * MomentFilm.Step:0.00} s of {_step * MomentFilm.Step:0.00}"));
            if (off > 0.001f) said.Add(string.Create(CultureInfo.InvariantCulture, $"a clip can't hold all of its pose (a joint pulled in one direction): it is up to {off * 100f:0.0} cm off"));
            _written.Add(new Kept(drawn.Mesh.Name, name + AnimFile.Extension, drawn.Poses[0].Step * MomentFilm.Step, (steps - 1) * MomentFilm.Step, string.Join("; ", said)));
        }
        if (moment.Motion && _drawn.Count == 0) notes.Add($"{moment.Name}: its owner was not drawn from {moment.Views[0].Name} (a skinned mesh in Shapes3D.Owner), so there is no take");
    }

    // off: how far a joint of it is at most from where it was drawn, metres.
    private AnimFile ClipOf(Drawn drawn, int cue, out float off)
    {
        var mesh = drawn.Mesh;
        var (count, parents) = (mesh.JointCount, mesh.Parents);
        Matrix4x4.Invert(mesh.RootTransform, out var unrooted);
        Matrix4x4.Invert(moment.Carrier == null ? Placed(drawn.Poses[0].Model) : drawn.Poses[0].Model, out var from);
        var bind = mesh.InverseBindMatrices.Select(m => Matrix4x4.Invert(m, out var b) ? b : Matrix4x4.Identity).ToArray();
        var bones = mesh.JointNames.Select(n => new AnimBone { Name = n }).ToArray();
        var (world, again, local) = (new Matrix4x4[count], new Matrix4x4[count], new JointPose[count]);
        off = 0f;
        foreach (var (step, model, skin) in drawn.Poses)
        {
            var frame = step - drawn.Poses[0].Step;
            var place = model * from;
            for (var j = 0; j < count; j++)
            {
                ref readonly var rest = ref mesh.RestPose[j];
                var under = parents[j] < 0 ? mesh.RootTransform * place : world[parents[j]];
                local[j] = rest;
                // Joints no surface hangs on need not be drawn: they rest.
                world[j] = j < skin.Length ? bind[j] * skin[j] * place : rest.ToMatrix() * under;
                if (j < skin.Length && Matrix4x4.Invert(under, out var inverse) && Matrix4x4.Decompose(world[j] * inverse, out var scale, out var rotation, out var translation))
                {
                    // A root carries where he is.
                    if (parents[j] < 0 && !Matrix4x4.Decompose(world[j] * unrooted, out scale, out rotation, out translation)) continue;
                    var (turn, offset) = AnimSampler.OffsetFor(rest, new JointPose(translation, rotation, scale));
                    var size = scale / rest.Scale;
                    var (degrees, k) = (AnimMath.ToEulerXyz(turn, bones[j].Rotation.Count > 0 ? bones[j].Rotation[^1].Value : null), (size.X + size.Y + size.Z) / 3f);
                    bones[j].Rotation.Add(new AnimKey(frame, degrees));
                    bones[j].Translation.Add(new AnimKey(frame, offset));
                    bones[j].Scale.Add(new AnimKey(frame, new Vector3(k, 0f, 0f)));
                    local[j] = new JointPose(rest.Translation + Vector3.Transform(offset * rest.Scale, rest.Rotation), Quaternion.Normalize(rest.Rotation * turn), rest.Scale * k);
                }
            }
            mesh.ComputeWorld(local, again);
            for (var j = 0; j < count; j++) off = MathF.Max(off, Vector3.Distance(again[j].Translation, world[j].Translation));
        }
        var last = drawn.Poses[^1].Step - drawn.Poses[0].Step;
        var clip = new AnimFile { Fps = MathF.Round(1f / MomentFilm.Step), End = last, Loop = false, Travels = moment.Carrier == null };
        if (cue - drawn.Poses[0].Step is >= 0 and var at && at <= last && cue >= 0) clip.Markers.Add(new AnimMarker("cue", at));
        foreach (var bone in bones)
        {
            bone.Rotation = Few(bone.Rotation, Vector3.Zero, 1e-3f);
            bone.Translation = Few(bone.Translation, Vector3.Zero, 1e-6f);
            bone.Scale = Few(bone.Scale, Vector3.UnitX, 1e-4f);
            if (bone.Rotation.Count + bone.Translation.Count + bone.Scale.Count > 0) clip.Bones.Add(bone);
        }
        return clip;
    }

    // Where he stands and which way he looks: a lean stays in the clip.
    private static Matrix4x4 Placed(in Matrix4x4 model)
    {
        var ahead = Vector3.TransformNormal(Vector3.UnitZ, model);
        var size = ahead.Length();
        if (new Vector2(ahead.X, ahead.Z).Length() < 0.1f * size) return model;
        return Matrix4x4.CreateScale(size) * Matrix4x4.CreateRotationY(MathF.Atan2(ahead.X, ahead.Z)) * Matrix4x4.CreateTranslation(model.Translation);
    }

    // A channel that never leaves its rest has no keys, one that holds has one.
    private static List<AnimKey> Few(List<AnimKey> keys, Vector3 rest, float near)
    {
        bool All(Vector3 value) => keys.TrueForAll(k => (k.Value - value).Length() <= near);
        return keys.Count == 0 || All(rest) ? [] : All(keys[0].Value) ? [keys[0]] : keys;
    }
}
