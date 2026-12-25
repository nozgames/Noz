//
//  An .anim changed in place (`hand fix`): the clip as the game plays it, frame by frame, and the bones
//  that changed written back with new keys, every other line of the file (the header, the markers, the
//  other bones, the edits) as it was. Smoothing, untwisting and planting feet are steps of the art tool's `clip`.
//

using System.Numerics;
using System.Text;
using MeshConvert.Rig;

namespace MeshConvert.AutoRig;

public static class ClipFix
{
    // The clip's file and its playback, refusing what cannot be fixed in place.
    public static (string Anim, ClipPlayback Play) Open(Rigged rig, string clip)
    {
        var file = ClipPlayback.Resolve(rig.Path, clip);
        if (!File.Exists(file.Path)) throw new ArgumentException($"no clip {clip} for {Path.GetFileName(rig.Path)} ({file.Path})");
        if (file.Layer != null) throw new ArgumentException($"{clip} is a layer over its parent's clip: fix the parent's clip ({file.Path}), or the layer's edits by hand");
        var text = File.ReadAllText(file.Path).Replace("\r\n", "\n");
        if (text.Split('\n').FirstOrDefault(l => l.StartsWith("anim ", StringComparison.Ordinal))?.Contains("additive=", StringComparison.Ordinal) == true)
            throw new ArgumentException($"{clip} is additive (offsets over another clip): fix it in the mesh editor");
        return (file.Path, ClipPlayback.Load(rig, file));
    }

    // Each frame's local matrices (local * parent world = world), from the clip as the game plays it.
    public static Matrix4x4[][] Locals(Rigged rig, ClipPlayback play)
    {
        var n = rig.Bones.Count;
        var locals = new Matrix4x4[play.Frames][];
        for (var f = 0; f < play.Frames; f++)
        {
            locals[f] = new Matrix4x4[n];
            for (var j = 0; j < n; j++)
            {
                var p = rig.Bones[j].ParentIndex;
                locals[f][j] = p >= 0 && Matrix4x4.Invert(play.World[f][p], out var inverse) ? play.World[f][j] * inverse : play.World[f][j];
            }
        }
        return locals;
    }

    public static Matrix4x4[] World(Rigged rig, Matrix4x4[] local)
    {
        var world = new Matrix4x4[local.Length];
        for (var j = 0; j < local.Length; j++)
        {
            var p = rig.Bones[j].ParentIndex;
            if (p >= j) throw new InvalidOperationException($"bone {rig.Bones[j].Name} comes before its parent");
            world[j] = p >= 0 ? local[j] * world[p] : local[j];
        }
        return world;
    }

    // ---- writing ----

    // The .anim with the changed bones' keys made from their new locals (reduced as `clip` writes
    // keys: no joint head or tail more than RigMath.MaxError off) and every other line as it was.
    // A clip with `edits` (the mesh editor's offsets over its keys, AnimEdits: final = offset * base,
    // whatever the keys) gets the keys that come out at the pose asked once its edits are applied:
    // per frame the edits' offset (as played against the keys alone) taken off; the edits stay.
    public static string Write(string text, Rigged rig, ClipPlayback play, Matrix4x4[][] locals, IReadOnlyCollection<int> changed)
    {
        text = text.Replace("\r\n", "\n");
        var bones = rig.Bones;
        var n = bones.Count;
        var frames = locals.Length;
        var fps = play.Anim.Fps > 0 ? play.Anim.Fps : 24;
        var empty = new BoneKeys();
        var old = bones.Select(b => play.Anim.Bones.GetValueOrDefault(b.Name) ?? empty).ToArray();
        var played = RigMath.ExistingEdits(text).Trim().Length > 0 ? Locals(rig, play) : null;
        var samples = new BasisSample[n][];
        for (var j = 0; j < n; j++)
        {
            samples[j] = new BasisSample[frames];
            for (var f = 0; f < frames; f++)
            {
                if (changed.Contains(j))
                {
                    var want = locals[f][j];
                    if (played != null && Matrix4x4.Invert(RigMath.BasisFromKeys(old[j], f) * bones[j].RestLocal, out var keysInverse)
                        && Matrix4x4.Invert(played[f][j] * keysInverse, out var offsetInverse))
                        want = offsetInverse * want;
                    samples[j][f] = RigMath.Basis(bones[j], Pose.Of(want));
                }
                else
                {
                    var p = Pose.Of(RigMath.BasisFromKeys(old[j], f));
                    samples[j][f] = new BasisSample(p.T, p.R, (p.S.X + p.S.Y + p.S.Z) / 3);
                }
            }
        }
        BoneKeys[] Merge(BoneKeys[] built) => Enumerable.Range(0, n).Select(j => changed.Contains(j) ? built[j] : old[j]).ToArray();
        var tolerance = RigMath.MaxError / 2;
        BoneKeys[]? keys = null;
        for (var tries = 0; tries < 8; tries++, tolerance /= 2)
        {
            var candidate = Merge(RigMath.BuildKeys(samples, bones, tolerance, false));
            if (RigMath.ClipError(bones, samples, candidate, frames - 1, fps).Error <= RigMath.MaxError) { keys = candidate; break; }
        }
        keys ??= Merge(RigMath.BuildKeys(samples, bones, 0, true));

        // Each changed bone's block as `clip` writes one, put where its old block was (a bone that
        // had none: after the last bone), every other span of the file left as it is.
        string Block(int j)
        {
            var only = Enumerable.Range(0, n).Select(i => i == j ? keys[j] : empty).ToArray();
            var whole = RigMath.AnimText(only, bones, frames - 1, fps, 0, [], null, "");
            var span = RigMath.TopLevelSpans(whole).FirstOrDefault(s => s.Name == "bone");
            return span.Name == null ? "" : whole[span.Start..span.End];
        }
        var spans = RigMath.TopLevelSpans(text);
        var byBone = new Dictionary<string, (int Start, int End)>(StringComparer.Ordinal);
        foreach (var (name, start, end) in spans)
            if (name == "bone" && BoneName(text[start..end]) is { } bone) byBone[bone] = (start, end);
        var replace = new List<(int Start, int End, string With)>();
        var insertAt = spans.Where(s => s.Name == "bone").Select(s => s.End).DefaultIfEmpty(spans.Where(s => s.Name is "anim" or "markers" or "version").Select(s => s.End).DefaultIfEmpty(text.Length).Max()).Max();
        var added = new StringBuilder();
        foreach (var j in changed.OrderBy(j => j))
        {
            if (byBone.TryGetValue(bones[j].Name, out var at)) replace.Add((at.Start, at.End, Block(j)));
            else added.Append(Block(j));
        }
        if (added.Length > 0) replace.Add((insertAt, insertAt, added.ToString()));
        var sb = new StringBuilder();
        var pos = 0;
        foreach (var (start, end, with) in replace.OrderBy(r => r.Start))
        {
            sb.Append(text, pos, start - pos).Append(with);
            pos = end;
        }
        sb.Append(text, pos, text.Length - pos);
        return sb.ToString();
    }

    private static string? BoneName(string block)
    {
        var line = block.Split('\n')[0].Trim();
        if (!line.StartsWith("bone ", StringComparison.Ordinal)) return null;
        var rest = line[5..].TrimStart();
        if (rest.StartsWith('"'))
        {
            var close = rest.IndexOf('"', 1);
            return close > 0 ? rest[1..close] : null;
        }
        var stop = rest.IndexOfAny([' ', '{', '\t']);
        return stop > 0 ? rest[..stop] : rest;
    }
}
