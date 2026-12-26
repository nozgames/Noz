//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The rig of a native `.mesh` (docs/MeshFormat.md, "Rig"): bones, per-vertex weights and the
//  clips the mesh plays. All optional; a mesh with a `bones` node is a skinned mesh
//  (SkinnedMeshDocument, RigImporter), one without is the static mesh it always was.
//
//      bones {
//          bone mixamorig:Hips { head 0 0.98 0.01; rot 90 0 0; length 0.08 }
//          bone mixamorig:Spine parent=mixamorig:Hips { head 0 1.06 0.01; rot 92.1 0 0; length 0.09 }
//      }
//      clips {
//          clip idle "figure/idle.anim"
//      }
//      vertices {
//          v 0.1 0.9 0 { w mixamorig:Hips 0.734; w mixamorig:Spine 0.266 }
//      }
//
//  A bone is Blender's: `head` its model-space position (metres, Y up), `rot` its model-space
//  rest orientation as XYZ Euler degrees (the bone's Y axis runs along the bone, as Blender's),
//  `length` how far its tail is along that axis (drawing only). The file order is free; the
//  importer puts parents first. Weights name bones; a clip is a `.anim` file (AnimFile) whose
//  path is relative to the .mesh.
//
//  Parse keeps what the file says (more than 4 weights, a weight on a bone that isn't there):
//  the file is the truth and writes back as read. Validate reports what the importer will drop
//  (unknown bones, duplicate names); what makes a rig unusable (a parent cycle, an unknown
//  parent, more than SkinnedMesh.MaxJoints bones) is RigImporter's error.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed class MeshBone
{
    public string Name = "";
    public string? Parent;
    public bool Deform = true;
    public Vector3 Head;
    public Vector3 Rotation;                // degrees, XYZ Euler, model space
    public float Length;
    public int Line;
    public int Column;
    // A held prop's bone (MeshFile.Props.cs): the prop's name (never written), and its exact
    // model-space rest rotation (Rotation is then unused).
    public string? Prop;
    public Quaternion? RestRotation;

    public MeshBone Clone() => (MeshBone)MemberwiseClone();

    // Which of them are pairs, left and right.
    public static BoneSides SidesOf(IReadOnlyList<MeshBone> bones)
    {
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var b = 0; b < bones.Count; b++) index.TryAdd(bones[b].Name, b);
        return new([.. bones.Select(b => b.Name)], [.. bones.Select(b => b.Head)], [.. bones.Select(b => b.Parent != null ? index.GetValueOrDefault(b.Parent, -1) : -1)]);
    }
}

public readonly record struct MeshWeight(string Bone, float Weight);

public sealed class MeshClipRef
{
    public bool Hidden; // A kit's "hide name" entry. Never part of its resolved clip list.
    public string Name = "";
    public string Path = "";                // relative to the .mesh
    // The .mesh the path is relative to when it isn't this one's (a variant's clips are its
    // parent's); null: the mesh's own file.
    public string? From;
    public int Line;
    public int Column;
    // A variant's own clip layered on one of its parent's (`over=<name>`, MeshFile.Variant.cs "own
    // clips"): the parent clip's name as written; null: a clip of its own (standalone), or a body's.
    public string? Over;
    // Resolved (a variant's Clips): declared in the variant's own file (a layer or a standalone
    // clip), and for a layer the parent's clip it sits on (its path from the parent's file).
    public bool Own;
    public MeshClipRef? Base;

    public bool IsLayer => Base != null;

    public MeshClipRef Clone() => (MeshClipRef)MemberwiseClone();
}

public sealed partial class MeshFile
{
    public List<MeshBone> Bones = [];
    // Per vertex (index = vertex), the weights the file gives it; null or past the end: none.
    public List<MeshWeight[]?> Weights = [];
    public List<MeshClipRef> Clips = [];

    public bool IsRigged => Bones.Count > 0;

    public MeshWeight[]? WeightsOf(int vertex) => (uint)vertex < (uint)Weights.Count ? Weights[vertex] : null;

    public int FindBone(string name)
    {
        for (var i = 0; i < Bones.Count; i++)
            if (Bones[i].Name == name)
                return i;
        return -1;
    }

    // The clip's file, absolute (relative paths are from the .mesh's folder).
    public string ClipPath(MeshClipRef clip)
    {
        var from = clip.From ?? File;
        return System.IO.Path.IsPathRooted(clip.Path) || from.Length == 0
            ? clip.Path
            : System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(from)) ?? "", clip.Path));
    }

    // ---- reading ----

    private void ReadBones(KdlNode node)
    {
        foreach (var b in node.Children ?? [])
        {
            if (b.Name != "bone")
            {
                Warn(b, $"`{b.Name}` in bones is ignored (expected `bone name [parent=name] {{ head x y z; rot x y z; length l }}`)");
                continue;
            }
            var bone = new MeshBone
            {
                Name = b.GetString(0),
                Parent = b.Prop("parent")?.AsString(),
                Deform = b.PropBool("deform", true),
                Line = b.Line,
                Column = b.Column,
            };
            foreach (var prop in b.Props)
                if (prop.Name is not ("parent" or "deform"))
                    Warn(b, $"bone property `{prop.Name}` is ignored (expected parent or deform)");
            var head = b.Child("head") ?? throw b.Error($"bone `{bone.Name}` needs `head x y z`");
            bone.Head = ReadVector(head, "a bone head is `head x y z`");
            if (b.Child("rot") is { } rot)
                bone.Rotation = ReadVector(rot, "a bone rotation is `rot x y z` in degrees");
            if (b.Child("length") is { } length)
            {
                if (length.ArgCount != 1) throw length.Error("a bone length is `length l`");
                bone.Length = length.GetFloat(0);
            }
            foreach (var child in b.Children ?? [])
                if (child.Name is not ("head" or "rot" or "length"))
                    Warn(child, $"`{child.Name}` in a bone is ignored (expected head, rot or length)");
            Bones.Add(bone);
        }
    }

    private static Vector3 ReadVector(KdlNode node, string usage)
    {
        if (node.ArgCount != 3) throw node.Error(usage);
        var value = new Vector3(node.GetFloat(0), node.GetFloat(1), node.GetFloat(2));
        if (!float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Z))
            throw node.Error("the values must be finite");
        return value;
    }

    private void ReadClips(KdlNode node)
    {
        foreach (var c in node.Children ?? [])
        {
            if (c.Name == "hide")
            {
                if (c.ArgCount != 1 || c.GetString(0).Length == 0)
                    throw c.Error("expected hide <inherited clip name>");
                Clips.Add(new MeshClipRef { Name = c.GetString(0), Hidden = true, Line = c.Line, Column = c.Column });
                continue;
            }
            if (c.Name != "clip")
            {
                Warn(c, $"`{c.Name}` in clips is ignored (expected `clip name \"path.anim\"`)");
                continue;
            }
            if (c.ArgCount != 2) throw c.Error("a clip is `clip name \"path.anim\"` (the path relative to the .mesh; a variant's may sit on its parent's: `clip name over=<parent clip> \"path.anim\"`)");
            var clip = new MeshClipRef { Name = c.GetString(0), Path = c.GetString(1), Over = c.Prop("over")?.AsString(), Line = c.Line, Column = c.Column };
            if (clip.Name.Length == 0) throw c.Error("a clip's name can't be empty");
            if (clip.Path.Length == 0) throw c.Error($"clip `{clip.Name}` has an empty path");
            if (clip.Over is { Length: 0 }) throw c.Error($"clip `{clip.Name}` has an empty over= (leave it out for a clip of its own)");
            foreach (var prop in c.Props)
                if (prop.Name != "over")
                    Warn(c, $"clip property `{prop.Name}` is ignored (expected over)");
            Clips.Add(clip);
        }
    }

    // The `clips` block (a variant's own clips: over= written where it has one).
    private static void WriteClips(KdlDocument document, List<MeshClipRef> list)
    {
        if (list.Count == 0) return;
        var clips = document.Add(new KdlNode("clips") { Children = [] });
        foreach (var clip in list)
        {
            if (clip.Hidden)
            {
                clips.AddChild(new KdlNode("hide", KdlValue.FromString(clip.Name)));
                continue;
            }
            var c = new KdlNode("clip", KdlValue.FromString(clip.Name), KdlValue.FromString(clip.Path));
            if (clip.Over != null) c.SetProp("over", clip.Over);
            clips.AddChild(c);
        }
    }

    private void ReadWeights(KdlNode v, int vertex)
    {
        var weights = new List<MeshWeight>();
        foreach (var w in v.Children!)
        {
            if (w.Name != "w")
            {
                Warn(w, $"`{w.Name}` in a vertex is ignored (a weight is `w bone weight`)");
                continue;
            }
            if (w.ArgCount != 2) throw w.Error("a weight is `w bone weight`");
            var value = w.GetFloat(1);
            if (!float.IsFinite(value) || value < 0) throw w.Error("a weight must be a finite number, 0 or more");
            weights.Add(new MeshWeight(w.GetString(0), value));
            NoteWeightAt(weights[^1].Bone, w);
        }
        if (weights.Count == 0) return;
        while (Weights.Count < vertex) Weights.Add(null);
        Weights.Add([.. weights]);
    }

    // What the importer drops, said once at load.
    private void ValidateRig()
    {
        if (Bones.Count == 0)
        {
            if (Weights.Count > 0) Warn(0, 0, "vertices have weights but the mesh has no bones; they are ignored");
            if (Clips.Count > 0) Warn(0, 0, "the mesh lists clips but has no bones; they are ignored");
            if (Ragdoll != null) Warn(Ragdoll.Line, Ragdoll.Column, "the mesh has a ragdoll but no bones; it is ignored");
            if (Swing != null) Warn(Swing.Line, Swing.Column, "the mesh has a swing but no bones; it is ignored");
            return;
        }
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var bone in Bones)
            if (!names.Add(bone.Name))
                Warn(bone.Line, bone.Column, $"bone `{bone.Name}` is named twice; the second is ignored");
        var unknown = new Dictionary<string, int>(StringComparer.Ordinal);
        var firstUnknownLine = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < Weights.Count; i++)
        {
            if (Weights[i] is not { } weights) continue;
            foreach (var w in weights)
                if (!names.Contains(w.Bone))
                {
                    unknown[w.Bone] = unknown.GetValueOrDefault(w.Bone) + 1;
                    firstUnknownLine.TryAdd(w.Bone, i < VertexLines.Count ? VertexLines[i] : 0);
                }
        }
        foreach (var (bone, count) in unknown)
            Warn(firstUnknownLine[bone], 0, $"{count} weight{(count == 1 ? "" : "s")} name bone `{bone}`, which the mesh doesn't have; dropped");
        var clipNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var clip in Clips)
            if (!clipNames.Add(clip.Name))
                Warn(clip.Line, clip.Column, $"clip `{clip.Name}` is listed twice; the second is ignored");
    }

    // ---- writing ----

    private static void WriteBones(KdlDocument document, List<MeshBone> from)
    {
        if (!from.Exists(b => b.Prop == null)) return;
        var bones = document.Add(new KdlNode("bones") { Children = [] });
        foreach (var bone in from)
        {
            if (bone.Prop != null) continue;
            var b = new KdlNode("bone", KdlValue.FromString(bone.Name)) { InlineChildren = true };
            if (bone.Parent != null) b.SetProp("parent", bone.Parent);
            if (!bone.Deform) b.SetProp("deform", KdlValue.FromBool(false));
            b.AddChild(new KdlNode("head", Number(bone.Head.X), Number(bone.Head.Y), Number(bone.Head.Z)));
            if (bone.Rotation != Vector3.Zero)
                b.AddChild(new KdlNode("rot", Number(bone.Rotation.X), Number(bone.Rotation.Y), Number(bone.Rotation.Z)));
            if (bone.Length != 0)
                b.AddChild(new KdlNode("length", Number(bone.Length)));
            bones.AddChild(b);
        }
    }

    private void WriteRig(KdlDocument document)
    {
        WriteBones(document, Bones);
        if (Clips.Count > 0)
        {
            var clips = document.Add(new KdlNode("clips") { Children = [] });
            foreach (var clip in Clips)
                clips.AddChild(new KdlNode("clip", KdlValue.FromString(clip.Name), KdlValue.FromString(clip.Path)));
        }
    }

    private KdlNode WriteWeights(KdlNode v, int vertex)
    {
        if (WeightsOf(vertex) is not { Length: > 0 } weights) return v;
        foreach (var w in weights)
            v.AddChild(new KdlNode("w", KdlValue.FromString(w.Bone), Number(w.Weight)));
        v.InlineChildren = true;
        return v;
    }

    // ---- editing weights (weight paint) ----

    // One vertex's weight on a bone (an index into Bones); 0 when it has none.
    public float WeightOf(int vertex, int bone)
    {
        if ((uint)bone >= (uint)Bones.Count || WeightsOf(vertex) is not { } weights) return 0;
        var name = Bones[bone].Name;
        var sum = 0f;
        foreach (var w in weights)
            if (w.Bone == name) sum += w.Weight;
        return sum;
    }

    // The same mesh with some vertices' weights replaced (vertex -> its new weights, null for
    // none): a new MeshFile sharing everything else (the vertex list too: never changed in
    // place), so an editor's surface and topology stay. An open rig follows with
    // Rig.UpdateVertex for each changed vertex.
    public MeshFile WithWeights(IReadOnlyDictionary<int, MeshWeight[]?> changed)
    {
        var mesh = Copy();
        var weights = new List<MeshWeight[]?>(Math.Max(Weights.Count, Vertices.Count));
        weights.AddRange(Weights);
        foreach (var (vertex, value) in changed)
        {
            if ((uint)vertex >= (uint)Vertices.Count) throw new ArgumentOutOfRangeException(nameof(changed), $"no vertex {vertex}");
            while (weights.Count <= vertex) weights.Add(null);
            weights[vertex] = value is { Length: > 0 } ? value : null;
        }
        while (weights.Count > 0 && weights[^1] == null) weights.RemoveAt(weights.Count - 1);
        mesh.Weights = weights;
        return mesh;
    }

    // A vertex's weights with one bone's set to value (0..1; 0 removes it) and the others scaled
    // to make up the rest (Blender's auto-normalise): at most 4, renormalised, rounded to 0.001.
    // What a weight-paint stroke writes for a vertex. round false: the same without the 0.001
    // rounding (a stroke's working weights, rounded once when it ends).
    public static MeshWeight[]? WithWeight(MeshWeight[]? weights, string bone, float value, bool round = true)
    {
        value = Math.Clamp(float.IsFinite(value) ? value : 0, 0, 1);
        var others = new Dictionary<string, float>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var w in weights ?? [])
        {
            if (w.Bone == bone || !(w.Weight > 0)) continue;
            if (!others.ContainsKey(w.Bone)) order.Add(w.Bone);
            others[w.Bone] = others.GetValueOrDefault(w.Bone) + w.Weight;
        }
        var kept = order.Select(name => new MeshWeight(name, others[name]))
            .OrderByDescending(w => w.Weight)
            .Take(value > 0 ? RigImporter.MaxInfluences - 1 : RigImporter.MaxInfluences)
            .ToList();
        var othersSum = kept.Sum(w => w.Weight);
        if (!(othersSum > 0))
            return value > 0 ? [new MeshWeight(bone, 1)] : null;
        var result = new List<MeshWeight>();
        if (value > 0) result.Add(new MeshWeight(bone, value));
        var rest = value > 0 ? 1 - value : 1;
        if (rest <= 0) return [new MeshWeight(bone, 1)];
        foreach (var w in kept) result.Add(new MeshWeight(w.Bone, w.Weight / othersSum * rest));
        return round ? NormaliseWeights([.. result], bone) : [.. result];
    }

    // ---- weights through topology edits ----

    // Weights for a vertex made from several (a merge): the average of theirs (a vertex without
    // weights counts as none), the 4 strongest kept, renormalised, rounded to 0.001 as the file
    // keeps them. Null when none of them has weights.
    public static MeshWeight[]? MergeWeights(IEnumerable<MeshWeight[]?> sources)
    {
        // All the same: kept as they are, not normalised again.
        var list = sources.ToList();
        if (list.Count > 0 && list[0] is { } first && list.All(w => w != null && w.AsSpan().SequenceEqual(first))) return first;
        var sum = new Dictionary<string, float>(StringComparer.Ordinal);
        var order = new List<string>();
        var count = 0;
        var any = false;
        foreach (var weights in list)
        {
            count++;
            if (weights == null) continue;
            any = true;
            foreach (var w in weights)
            {
                if (!sum.ContainsKey(w.Bone)) order.Add(w.Bone);
                sum[w.Bone] = sum.GetValueOrDefault(w.Bone) + w.Weight;
            }
        }
        if (!any || count == 0) return null;
        var strongest = order.Select(bone => new MeshWeight(bone, sum[bone] / count))
            .Where(w => w.Weight > 0)
            .OrderByDescending(w => w.Weight)
            .Take(RigImporter.MaxInfluences)
            .ToArray();
        return NormaliseWeights(strongest);
    }

    // Weights for a vertex a share t of the way from a to b (an edge split): a's by 1 - t plus b's
    // by t (a vertex without weights counts as none), the 4 strongest kept, renormalised, rounded
    // to 0.001. Null when neither has weights.
    public static MeshWeight[]? LerpWeights(MeshWeight[]? a, MeshWeight[]? b, float t)
    {
        if (a == null && b == null) return null;
        t = Math.Clamp(float.IsFinite(t) ? t : 0.5f, 0, 1);
        var sum = new Dictionary<string, float>(StringComparer.Ordinal);
        var order = new List<string>();
        void Add(MeshWeight[]? weights, float share)
        {
            if (weights == null) return;
            foreach (var w in weights)
            {
                if (!sum.ContainsKey(w.Bone)) order.Add(w.Bone);
                sum[w.Bone] = sum.GetValueOrDefault(w.Bone) + w.Weight * share;
            }
        }
        Add(a, 1 - t);
        Add(b, t);
        var strongest = order.Select(bone => new MeshWeight(bone, sum[bone]))
            .Where(w => w.Weight > 0)
            .OrderByDescending(w => w.Weight)
            .Take(RigImporter.MaxInfluences)
            .ToArray();
        return strongest.Length == 0 ? null : NormaliseWeights(strongest);
    }

    // Weights summing to 1, each rounded to 0.001, those that round to 0 dropped. What rounding
    // leaves over goes to the strongest bone, but keep's (a painted bone) when another can take it.
    public static MeshWeight[]? NormaliseWeights(MeshWeight[] weights, string? keep = null)
    {
        var total = 0f;
        foreach (var w in weights) total += w.Weight;
        if (!(total > 0)) return null;
        var result = new List<MeshWeight>(weights.Length);
        foreach (var w in weights)
        {
            var value = (float)Math.Round(w.Weight / total, 3, MidpointRounding.AwayFromZero);
            if (value > 0) result.Add(new MeshWeight(w.Bone, value));
        }
        if (result.Count == 0) return null;
        // What rounding left over (a few 0.001s) goes to the strongest, so the file sums to 1.
        var sum = 0;
        var strongest = 0;
        var other = -1;
        for (var i = 0; i < result.Count; i++)
        {
            sum += (int)MathF.Round(result[i].Weight * 1000);
            if (result[i].Weight > result[strongest].Weight) strongest = i;
            if (result[i].Bone != keep && (other < 0 || result[i].Weight > result[other].Weight)) other = i;
        }
        if (keep != null && other >= 0 && MathF.Round(result[other].Weight * 1000) + 1000 - sum >= 1) strongest = other;
        if (sum != 1000)
            result[strongest] = result[strongest] with { Weight = (float)Math.Round(MathF.Round(result[strongest].Weight * 1000 + 1000 - sum) / 1000.0, 3) };
        return [.. result];
    }
}
