//
//  A clip posed as the game plays it: read and evaluated by the importer's own code (the anim
//  project: AnimFile, AnimEdits, AnimSampler, shared, not copied), so its `edits` (the clip's
//  own, and a layer's on top of its parent clip's) are applied in every MeshConvert command
//  that poses a clip, as the bake applies them. A layer (`clip <n> "<file>" over=<m>` of a
//  variant or a kit) is read as the importer reads it (MeshFile.LoadClip): the parent clip's
//  keys and edits, then the layer's edits (AnimFile.Layered).
//
//  An additive clip (`additive=idle`, a `hit`) is posed over the clip it
//  names, as the mesh editor previews it (AnimSampler.PreviewBase): alone it is offsets on nothing.
//
//  Poses come out as MeshConvert's world matrices (row vectors, local * parent), local built
//  from the sampler's JointPose (scale, rotation, translation), the rest from the bones'
//  RestLocal: the same rest the importer builds from the bones' head and rot (GameClipTests).
//

using System.Numerics;
using NoZ;
using NoZ.Editor.Graphics3D;

namespace MeshConvert.Rig;

// MeshConvert's bones as the sampler's skeleton.
public sealed class BonesRig : IAnimRig
{
    private readonly Dictionary<string, int> _byName = new(StringComparer.Ordinal);

    public BonesRig(List<RigBone> bones)
    {
        Bones = bones;
        RestPose = new JointPose[bones.Count];
        for (var j = 0; j < bones.Count; j++)
        {
            var rest = Pose.Of(bones[j].RestLocal);
            RestPose[j] = new JointPose(rest.T, rest.R, rest.S);
            _byName.TryAdd(bones[j].Name, j);
        }
    }

    public List<RigBone> Bones { get; }
    public int JointCount => Bones.Count;
    public JointPose[] RestPose { get; }
    public int FindJoint(string name) => _byName.TryGetValue(name, out var j) ? j : -1;
}

public sealed class GameClip
{
    public AnimFile Anim { get; }
    public string Path { get; }
    public string? Layer { get; }
    public BonesRig Rig { get; }
    private readonly AnimSampler _sampler;
    private readonly JointPose[] _local;

    // keysOnly: the keys without any edits (a clip made again over its own file).
    public GameClip(List<RigBone> bones, string path, string? layer = null, bool keysOnly = false, MeshClip? under = null)
    {
        Path = path;
        Layer = layer;
        Anim = Read(path, layer);
        if (keysOnly)
        {
            Anim.Edits = AnimEdits.Empty;
            Anim.BaseEdits = AnimEdits.Empty;
        }
        Rig = new BonesRig(bones);
        _sampler = new AnimSampler(Rig, Anim);
        _local = new JointPose[bones.Count];
        // An additive clip (`additive=<clip>`: edits only, played in the game on top of what is
        // playing) is posed over the clip it names, the .anim of that name beside it, as the mesh
        // editor previews it (`under`: the mesh's own clip of that name, a kit's layered idle); without that clip, over the rest pose.
        if (Anim.Additive is { } name)
        {
            var basePath = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!, name + AnimFile.Extension);
            if (under != null) basePath = under.Path;
            if (File.Exists(basePath))
            {
                var baseAnim = under != null ? Read(under.Path, under.Layer) : AnimFile.Load(basePath);
                if (baseAnim.Additive == null)
                {
                    _sampler.PreviewBase = new AnimSampler(Rig, baseAnim);
                    _sampler.PreviewEdits = keysOnly ? AnimEdits.Empty : baseAnim.Edits;
                    AdditiveOver = name;
                }
            }
            if (AdditiveOver == null) _sampler.PreviewRest = true;
        }
    }

    public string? AdditiveOver { get; }
    public int Gone { get; init; } = -1;    // a bone shrunk to nothing, with what hangs on it (a part this clip is played without)

    // The clip's .anim as the bake reads it (MeshFile.LoadClip): a layer over its parent's clip,
    // a missing layer file: the parent's clip as it is.
    public static AnimFile Read(string path, string? layer = null)
    {
        if (!File.Exists(path)) throw new ArgumentException($"no {path}");
        var anim = AnimFile.Load(path);
        if (layer == null) return anim;
        var name = System.IO.Path.GetFileNameWithoutExtension(layer);
        return AnimFile.Layered(anim, File.Exists(layer) ? AnimFile.Load(layer) : null, layer, name, System.IO.Path.GetFileNameWithoutExtension(path));
    }

    public bool HasEdits => !Anim.Edits.IsEmpty || !Anim.BaseEdits.IsEmpty;
    public int EditedBones => Anim.Edits.Bones.Count + Anim.BaseEdits.Bones.Count;

    // Every joint's local pose at a frame (the clip's own fps frames), as the bake evaluates it.
    public void Local(double frame, Span<JointPose> local) => _sampler.Evaluate((float)frame, Anim.Edits, local);

    // Every joint's world matrix at a frame (into: one per bone).
    public void World(double frame, Matrix4x4[] into)
    {
        _sampler.Evaluate((float)frame, Anim.Edits, _local);
        var bones = Rig.Bones;
        for (var j = 0; j < bones.Count; j++)
        {
            ref readonly var p = ref _local[j];
            var local = Matrix4x4.CreateScale(j == Gone ? Vector3.Zero : p.Scale) * Matrix4x4.CreateFromQuaternion(p.Rotation) * Matrix4x4.CreateTranslation(p.Translation);
            into[j] = bones[j].ParentIndex >= 0 ? local * into[bones[j].ParentIndex] : local;
        }
    }

    public Matrix4x4[] World(double frame)
    {
        var into = new Matrix4x4[Rig.Bones.Count];
        World(frame, into);
        return into;
    }
}
