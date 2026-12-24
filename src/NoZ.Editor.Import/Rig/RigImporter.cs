//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A rigged MeshFile (bones, weights, clips; MeshFile.Rig.cs) -> the runtime SkinnedMesh's
//  data (ImportedSkinnedMesh): joints parents first, local rest poses, inverse binds, 4 weighted joints per vertex
//  and every listed clip baked at the asset's sample rate (AnimationClip3D).
//
//  The rig (Rig, BuildRig) is also what an editor needs to show and pose a mesh without
//  exporting it: the bones' model-space rest matrices, local rest poses and inverse binds, and
//  each source vertex's joints and weights; BakeClips / BakeClip give its clips.
//
//  Bones: a bone's model-space rest matrix is its rotation (`rot`, XYZ Euler) then its head; a
//  joint's local rest pose is that relative to its parent's (a bone's Y axis runs along it, as
//  in Blender, where the rigs first came from); the inverse bind is the inverse of the model-space
//  matrix. Errors (nothing imports): a parent cycle, a parent that isn't a bone, more than
//  SkinnedMesh.MaxJoints bones. A bone named twice: the second is ignored.
//  Weights: per vertex the 4 strongest on deform bones, renormalised; weights on unknown or
//  non-deform bones are dropped; a vertex left without weights follows the first root bone
//  (joint 0). Each is counted in one warning.
//  Geometry: MeshImporter's (faces, normals, palette UVs), welding only corners of the
//  same source vertex.
//  Sockets (BuildSockets): on a bone (`bone=`), their frame relative to the bone's rest frame;
//  without one, in model space at rest (joint -1: moved by nothing but the root transform).
//  Errors: an unknown bone, a socket name given twice.
//  Cameras (BuildCameras): as sockets (on a bone or in model space at rest), with their lens.
//  Errors: an unknown bone, a camera name given twice.
//  Props (BuildProps; the holder resolved by MeshFile.ResolveProps): one SkinnedMeshProp per
//  prop, nested ones too: its asset, the joint and socket it is bound by, and per prop joint the
//  holder joint driving it (the prop's bones are the holder's non-deform `<prop>/<bone>` joints).
//  Clips: each `.anim` (AnimFile) baked at `sampleRate`: FrameCount = round(duration * rate)
//  + 1; each frame starts from the rest pose, a keyed bone's pose = rest *
//  (key rotation, offset, scale). Markers in seconds (frame / fps), root speed as given.
//  Ragdoll: RigImporter.Ragdoll.cs.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed class Rig : IAnimRig
{
    public required string[] BoneNames { get; init; }      // joints, parents first
    public required int[] Parents { get; init; }
    public required int[] SourceBones { get; init; }       // joint -> index in MeshFile.Bones
    public required bool[] Deform { get; init; }
    public required float[] Lengths { get; init; }
    // A joint's model-space rest matrix (System.Numerics row vectors: point * matrix), Y up, its
    // Y axis along the bone; before any [mesh] import option (yaw, height, origin).
    public required Matrix4x4[] RestModel { get; init; }
    public required JointPose[] RestPose { get; init; }    // relative to the parent
    public required Matrix4x4[] InverseBind { get; init; }
    // Per source vertex (MeshFile.Vertices): 4 joints and their weights (sum 1).
    public required int[] VertexJoints { get; init; }
    public required Vector4[] VertexWeights { get; init; }
    public int WeightedVertices { get; internal set; }
    public int UnweightedVertices { get; internal set; }
    public int MaxInfluences { get; internal set; }        // most weights a vertex had in the file

    public int JointCount => BoneNames.Length;

    private Dictionary<string, int>? _jointByName;

    public int FindJoint(string name)
    {
        if (_jointByName == null)
        {
            _jointByName = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var j = 0; j < BoneNames.Length; j++) _jointByName.TryAdd(BoneNames[j], j);
        }
        return _jointByName.TryGetValue(name, out var joint) ? joint : -1;
    }

    // One source vertex's joints and weights again from the mesh's weights for it, in place (a
    // weight-paint stroke re-skins the preview without importing the mesh again). False when the
    // vertex is left without weights (it then follows joint 0).
    public bool UpdateVertex(MeshFile mesh, int vertex) => UpdateVertex(vertex, mesh.WeightsOf(vertex));

    // The same from weights given (a stroke's working weights, before the mesh has them).
    public bool UpdateVertex(int vertex, MeshWeight[]? weights)
    {
        var result = RigImporter.ResolveWeights(weights, this, VertexJoints.AsSpan(vertex * 4, 4), out VertexWeights[vertex]);
        return result.Weighted;
    }

    // The same bones in the same rest pose (weights aside): clips baked for one fit the other.
    public bool SameSkeleton(Rig other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other.JointCount != JointCount) return false;
        for (var j = 0; j < JointCount; j++)
            if (BoneNames[j] != other.BoneNames[j] || Parents[j] != other.Parents[j] || RestModel[j] != other.RestModel[j] ||
                Deform[j] != other.Deform[j] || RestPose[j].Translation != other.RestPose[j].Translation ||
                RestPose[j].Rotation != other.RestPose[j].Rotation || RestPose[j].Scale != other.RestPose[j].Scale)
                return false;
        return true;
    }

    public Vector3 Head(int joint) => RestModel[joint].Translation;
    public Vector3 Tail(int joint) => Vector3.Transform(new Vector3(0, Lengths[joint], 0), RestModel[joint]);

    // The source vertex's position in a pose (skin matrices from SkinnedMesh.ComputeSkin with
    // Parents, identity root, InverseBind).
    public Vector3 SkinVertex(Vector3 position, int vertex, ReadOnlySpan<Matrix4x4> skin) =>
        SkinnedMesh.SkinPosition(position, VertexJoints[vertex * 4], VertexJoints[vertex * 4 + 1],
            VertexJoints[vertex * 4 + 2], VertexJoints[vertex * 4 + 3], VertexWeights[vertex], skin);
}

public static partial class RigImporter
{
    public const int MaxInfluences = 4;

    // XYZ Euler (degrees, Blender's convention): about X, then Y, then Z (AnimMath, shared with
    // tools/art/MeshConvert through the anim project).
    public static Quaternion EulerXyz(Vector3 degrees) => AnimMath.EulerXyz(degrees);

    // The XYZ Euler degrees of a rotation (EulerXyz's inverse), in double; with `near`, the
    // equivalent angles nearest it (no 360 degree jumps, the other solution when nearer).
    public static Vector3 ToEulerXyz(Quaternion q, Vector3? near = null)
    {
        double w = q.W, x = q.X, y = q.Y, z = q.Z;
        var n = Math.Sqrt(w * w + x * x + y * y + z * z);
        if (n > 0) { w /= n; x /= n; y /= n; z /= n; }
        double m00 = 1 - 2 * (y * y + z * z), m10 = 2 * (x * y + w * z);
        double m20 = 2 * (x * z - w * y), m21 = 2 * (y * z + w * x), m22 = 1 - 2 * (x * x + y * y);
        double m11 = 1 - 2 * (x * x + z * z), m12 = 2 * (y * z - w * x);
        var cy = Math.Sqrt(m00 * m00 + m10 * m10);
        (double X, double Y, double Z) first, second;
        if (cy > 1e-9)
        {
            first = (Math.Atan2(m21, m22), Math.Atan2(-m20, cy), Math.Atan2(m10, m00));
            second = (Math.Atan2(-m21, -m22), Math.Atan2(-m20, -cy), Math.Atan2(-m10, -m00));
        }
        else
            first = second = (Math.Atan2(-m12, m11), Math.Atan2(-m20, cy), 0.0);
        const double toDegrees = 180.0 / Math.PI;
        Vector3 Degrees((double X, double Y, double Z) a) => new((float)(a.X * toDegrees), (float)(a.Y * toDegrees), (float)(a.Z * toDegrees));
        if (near is not { } p) return Degrees(first);
        static double Near(double a, double previous) => a + 2 * Math.PI * Math.Round((previous - a) / (2 * Math.PI));
        var pr = (p.X / toDegrees, p.Y / toDegrees, p.Z / toDegrees);
        var a = (Near(first.X, pr.Item1), Near(first.Y, pr.Item2), Near(first.Z, pr.Item3));
        var b = (Near(second.X, pr.Item1), Near(second.Y, pr.Item2), Near(second.Z, pr.Item3));
        var da = Math.Abs(a.Item1 - pr.Item1) + Math.Abs(a.Item2 - pr.Item2) + Math.Abs(a.Item3 - pr.Item3);
        var db = Math.Abs(b.Item1 - pr.Item1) + Math.Abs(b.Item2 - pr.Item2) + Math.Abs(b.Item3 - pr.Item3);
        return Degrees(da <= db ? a : b);
    }

    private static InvalidDataException Error(MeshFile mesh, int line, int column, string message) =>
        new(new MeshDiagnostic(mesh.File, line, column, message).ToString());

    // The rig of a mesh with bones. Throws InvalidDataException (file(line,col): ...) when it
    // can't be one.
    public static Rig BuildRig(MeshFile mesh, List<MeshDiagnostic> diagnostics)
    {
        if (!mesh.IsRigged) throw Error(mesh, 0, 0, "the mesh has no bones");

        // Bones by name (a name given twice: the first).
        var byName = new Dictionary<string, int>(StringComparer.Ordinal);
        var used = new List<int>();
        for (var i = 0; i < mesh.Bones.Count; i++)
            if (byName.TryAdd(mesh.Bones[i].Name, i))
                used.Add(i);
        if (used.Count > SkinnedMesh.MaxJoints)
            throw Error(mesh, mesh.Bones[used[SkinnedMesh.MaxJoints]].Line, mesh.Bones[used[SkinnedMesh.MaxJoints]].Column,
                $"the mesh has {used.Count} bones; a skinned mesh can have {SkinnedMesh.MaxJoints}");

        var parentOf = new Dictionary<int, int>();
        foreach (var i in used)
        {
            var bone = mesh.Bones[i];
            if (bone.Parent == null) { parentOf[i] = -1; continue; }
            if (!byName.TryGetValue(bone.Parent, out var parent))
                throw Error(mesh, bone.Line, bone.Column, $"bone `{bone.Name}` has parent `{bone.Parent}`, which isn't a bone of the mesh");
            parentOf[i] = parent;
        }
        var depth = new Dictionary<int, int>();
        foreach (var i in used)
        {
            var d = 0;
            for (var p = parentOf[i]; p >= 0; p = parentOf[p])
                if (++d > used.Count)
                    throw Error(mesh, mesh.Bones[i].Line, mesh.Bones[i].Column, $"bone `{mesh.Bones[i].Name}` is its own ancestor (the parents make a cycle)");
            depth[i] = d;
        }

        // Parents first: by depth, then in file order. A variant's (a kit's) inherited bones are
        // its first ones, ordered as the parent orders them, so its joints start with the parent's
        // at the same indices (a game poses the body and draws the variant with its palette); its
        // own bones and its own props' come after them, by depth then file order among themselves.
        var inherited = mesh.ParentMesh?.Bones.Count ?? mesh.Bones.Count;
        var order = used.OrderBy(i => i >= inherited ? 1 : 0).ThenBy(i => depth[i]).ThenBy(i => i).ToArray();
        var jointOf = new Dictionary<int, int>();
        for (var j = 0; j < order.Length; j++) jointOf[order[j]] = j;

        var count = order.Length;
        var names = new string[count];
        var parents = new int[count];
        var deform = new bool[count];
        var lengths = new float[count];
        var model = new Matrix4x4[count];
        var rest = new JointPose[count];
        var inverseBind = new Matrix4x4[count];
        var rotations = new Quaternion[count];
        for (var j = 0; j < count; j++)
        {
            var bone = mesh.Bones[order[j]];
            names[j] = bone.Name;
            parents[j] = parentOf[order[j]] < 0 ? -1 : jointOf[parentOf[order[j]]];
            deform[j] = bone.Deform;
            lengths[j] = bone.Length;
            rotations[j] = MeshFile.BoneRestRotation(bone);
            model[j] = Matrix4x4.CreateFromQuaternion(rotations[j]) * Matrix4x4.CreateTranslation(bone.Head);
            if (parents[j] < 0)
                rest[j] = new JointPose(bone.Head, rotations[j], Vector3.One);
            else
            {
                var parentRotation = Quaternion.Conjugate(rotations[parents[j]]);
                var parentHead = mesh.Bones[order[parents[j]]].Head;
                rest[j] = new JointPose(Vector3.Transform(bone.Head - parentHead, parentRotation),
                    Quaternion.Normalize(parentRotation * rotations[j]), Vector3.One);
            }
            Matrix4x4.Invert(model[j], out inverseBind[j]);
        }

        var rig = new Rig
        {
            BoneNames = names,
            Parents = parents,
            SourceBones = order,
            Deform = deform,
            Lengths = lengths,
            RestModel = model,
            RestPose = rest,
            InverseBind = inverseBind,
            VertexJoints = new int[mesh.Vertices.Count * 4],
            VertexWeights = new Vector4[mesh.Vertices.Count],
        };

        // Weights per source vertex. What is wrong with them is said once for the mesh; a kit's
        // vertices are its parent's and its items' (MeshFile.VertexFile), so there it is said
        // for each file they are written in, at the first such vertex's line.
        int weighted = 0, unweighted = 0, maxInfluences = 0;
        var whole = new WeightFaults();
        List<(string File, WeightFaults Faults)>? byFile = mesh.Kit != null ? [] : null;
        for (var v = 0; v < mesh.Vertices.Count; v++)
        {
            var result = ResolveWeights(mesh.WeightsOf(v), rig, rig.VertexJoints.AsSpan(v * 4, 4), out rig.VertexWeights[v]);
            if (result.Weighted) weighted++; else unweighted++;
            maxInfluences = Math.Max(maxInfluences, result.Given);
            var faults = whole;
            if (byFile != null && (!result.Weighted || result.Influences > MaxInfluences || result.NonDeform > 0))
            {
                var file = mesh.VertexFile(v);
                var at = byFile.FindIndex(f => MeshFile.SamePath(f.File, file));
                if (at < 0)
                {
                    at = byFile.Count;
                    byFile.Add((file, new WeightFaults()));
                }
                faults = byFile[at].Faults;
            }
            var line = byFile != null && v < mesh.VertexLines.Count ? mesh.VertexLines[v] : 0;
            if (!result.Weighted && faults.Unweighted++ == 0) faults.UnweightedLine = line;
            if (result.Influences > MaxInfluences && faults.Clamped++ == 0) faults.ClampedLine = line;
            if (result.NonDeform > 0)
            {
                if (faults.NonDeform == 0) faults.NonDeformLine = line;
                faults.NonDeform += result.NonDeform;
            }
        }
        rig.WeightedVertices = weighted;
        rig.UnweightedVertices = unweighted;
        rig.MaxInfluences = maxInfluences;
        void Say(string file, WeightFaults faults)
        {
            if (faults.Unweighted > 0)
                diagnostics.Add(new MeshDiagnostic(file, faults.UnweightedLine, 0, $"{faults.Unweighted} vertices have no weights; they follow the first root bone `{names[0]}`"));
            if (faults.Clamped > 0)
                diagnostics.Add(new MeshDiagnostic(file, faults.ClampedLine, 0, $"{faults.Clamped} vertices have more than {MaxInfluences} weights; the {MaxInfluences} strongest are kept, renormalised"));
            if (faults.NonDeform > 0)
                diagnostics.Add(new MeshDiagnostic(file, faults.NonDeformLine, 0, $"{faults.NonDeform} weights are on bones with deform=#false; dropped"));
        }
        if (byFile == null) Say(mesh.File, whole);
        else
            foreach (var (file, faults) in byFile) Say(file, faults);

        return rig;
    }

    // What is wrong with the weights written in one file: how many of each kind, and the line of
    // the first (0: not said).
    private sealed class WeightFaults
    {
        public int Unweighted, Clamped, NonDeform;
        public int UnweightedLine, ClampedLine, NonDeformLine;
    }

    public readonly record struct WeightsResult(bool Weighted, int Given, int Influences, int NonDeform);

    // A vertex's weights as the GPU takes them: on deform joints of the rig (unknown bones and
    // non-deform ones dropped, a bone named twice summed), the 4 strongest (ties: the lower
    // joint), renormalised; none left: joint 0 at 1.
    public static WeightsResult ResolveWeights(MeshWeight[]? given, Rig rig, Span<int> joints, out Vector4 weights)
    {
        Span<int> joint = stackalloc int[16];
        Span<float> weight = stackalloc float[16];
        var count = 0;
        var nonDeform = 0;
        var influences = 0;
        foreach (var w in given ?? [])
        {
            var j = rig.FindJoint(w.Bone);
            if (j < 0 || !(w.Weight > 0)) continue;
            if (!rig.Deform[j]) { nonDeform++; continue; }
            var at = joint[..count].IndexOf(j);
            if (at >= 0) { weight[at] += w.Weight; continue; }
            influences++;
            if (count == joint.Length)
            {
                // More than 16: keep the 16 strongest so far.
                var weakest = 0;
                for (var k = 1; k < count; k++) if (weight[k] < weight[weakest]) weakest = k;
                if (w.Weight <= weight[weakest]) continue;
                joint[weakest] = j;
                weight[weakest] = w.Weight;
                continue;
            }
            joint[count] = j;
            weight[count] = w.Weight;
            count++;
        }
        // The strongest first (insertion sort; ties keep the lower joint first).
        for (var i = 1; i < count; i++)
            for (var k = i; k > 0 && (weight[k] > weight[k - 1] || weight[k] == weight[k - 1] && joint[k] < joint[k - 1]); k--)
            {
                (weight[k], weight[k - 1]) = (weight[k - 1], weight[k]);
                (joint[k], joint[k - 1]) = (joint[k - 1], joint[k]);
            }
        var kept = Math.Min(count, MaxInfluences);
        var sum = 0f;
        for (var k = 0; k < kept; k++) sum += weight[k];
        if (!(sum > 0))
        {
            joints.Clear();
            weights = new Vector4(1, 0, 0, 0);
            return new WeightsResult(false, given?.Length ?? 0, influences, nonDeform);
        }
        Span<float> w4 = stackalloc float[4];
        for (var k = 0; k < 4; k++)
        {
            joints[k] = k < kept ? joint[k] : 0;
            w4[k] = k < kept ? weight[k] / sum : 0;
        }
        weights = new Vector4(w4[0], w4[1], w4[2], w4[3]);
        return new WeightsResult(true, given?.Length ?? 0, influences, nonDeform);
    }

    // The sockets of a rigged mesh, in file order: each on its bone's joint (or -1) with its
    // frame relative to the bone's rest frame. Throws InvalidDataException with every error (an
    // unknown bone, a name given twice), each file(line,col).
    public static SkinnedMeshSocket[] BuildSockets(MeshFile mesh, Rig rig)
    {
        var errors = new List<MeshDiagnostic>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        var sockets = new SkinnedMeshSocket[mesh.Sockets.Count];
        for (var i = 0; i < sockets.Length; i++)
        {
            var socket = mesh.Sockets[i];
            var at = socket.File ?? mesh.File;
            if (!names.Add(socket.Name))
                errors.Add(new MeshDiagnostic(at, socket.Line, socket.Column, $"socket `{socket.Name}` is named twice"));
            var joint = -1;
            if (socket.Bone != null && (joint = rig.FindJoint(socket.Bone)) < 0)
                errors.Add(new MeshDiagnostic(at, socket.Line, socket.Column, $"socket `{socket.Name}` is on bone `{socket.Bone}`, which the mesh doesn't have"));
            sockets[i] = new SkinnedMeshSocket(socket.Name, joint, socket.Local);
        }
        if (errors.Count > 0)
            throw new InvalidDataException(string.Join("\n", errors));
        return sockets;
    }

    // The cameras of a rigged mesh, in file order, as BuildSockets builds sockets.
    public static SkinnedMeshCamera[] BuildCameras(MeshFile mesh, Rig rig)
    {
        var errors = new List<MeshDiagnostic>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        var cameras = new SkinnedMeshCamera[mesh.Cameras.Count];
        for (var i = 0; i < cameras.Length; i++)
        {
            var camera = mesh.Cameras[i];
            var at = camera.File ?? mesh.File;
            if (!names.Add(camera.Name))
                errors.Add(new MeshDiagnostic(at, camera.Line, camera.Column, $"camera `{camera.Name}` is named twice"));
            var joint = -1;
            if (camera.Bone != null && (joint = rig.FindJoint(camera.Bone)) < 0)
                errors.Add(new MeshDiagnostic(at, camera.Line, camera.Column, $"camera `{camera.Name}` is on bone `{camera.Bone}`, which the mesh doesn't have"));
            cameras[i] = new SkinnedMeshCamera(camera.Name, joint, camera.Local, camera.FovY, camera.Near, camera.Far);
        }
        if (errors.Count > 0)
            throw new InvalidDataException(string.Join("\n", errors));
        return cameras;
    }

    // The props of a holder (resolved: MeshFile.ResolveProps), nested ones after the prop they
    // are in. A prop whose .meta moves its geometry (yaw, height, origin) is a warning: the
    // holder places it by its file's own model space.
    public static SkinnedMeshProp[] BuildProps(MeshFile mesh, Rig rig, List<MeshDiagnostic> diagnostics)
    {
        var bindings = mesh.PropBindings;
        var props = new SkinnedMeshProp[bindings.Count];
        for (var i = 0; i < props.Length; i++)
        {
            var b = bindings[i];
            var joint = b.Bone != null ? rig.FindJoint(b.Bone) : -1;
            var socket = b.Socket != null ? mesh.Sockets.FindIndex(s => s.Name == b.Socket) : -1;
            var map = new int[b.JointNames.Length];
            for (var k = 0; k < map.Length; k++)
                if ((map[k] = rig.FindJoint(b.JointNames[k])) < 0)
                    throw new InvalidDataException(new MeshDiagnostic(b.DeclaredIn, b.Line, b.Column, $"prop `{b.Name}`'s bone `{b.JointNames[k]}` isn't in the rig").ToString());
            props[i] = new SkinnedMeshProp(b.Name, b.Asset, b.IsSkinned, joint, socket, b.Local, b.Parent, map);
            if (PropMovesGeometry(b.File))
                diagnostics.Add(new MeshDiagnostic(b.DeclaredIn, b.Line, b.Column,
                    $"prop `{b.Name}`: {System.IO.Path.GetFileName(b.File)}.meta's [mesh] yaw / height / origin don't apply to a held prop (its file's own model space is placed on the bind)"));
        }
        return props;
    }

    private static bool PropMovesGeometry(string file)
    {
        var meta = file + ".meta";
        if (!File.Exists(meta)) return false;
        var options = MeshImportOptions.FromMeta(PropertySet.LoadFile(meta));
        return options.Height > 0 || options.Yaw != 0 || options.Origin != MeshOrigin.None;
    }

    // Every clip the mesh lists, read from its .anim and baked (a variant's layer on its parent's
    // clip, MeshFile.LoadClip: the parent's keys and edits, then the layer's); a clip that can't
    // be read is a diagnostic and is left out, a layer with keys of its own fails the import.
    public static List<AnimationClip3D> BakeClips(MeshFile mesh, Rig rig, float sampleRate, List<MeshDiagnostic> diagnostics) =>
        BakeClips(mesh, rig, sampleRate, diagnostics, null);

    // The same, each baked clip's .anim added to anims (in the clips' order).
    public static List<AnimationClip3D> BakeClips(MeshFile mesh, Rig rig, float sampleRate, List<MeshDiagnostic> diagnostics, List<AnimFile>? anims)
    {
        var clips = new List<AnimationClip3D>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var reference in mesh.Clips)
        {
            if (!names.Add(reference.Name)) continue;
            AnimFile anim;
            // A variant's layer is read with its parent's clip under it (MeshFile.LoadClip).
            try { anim = mesh.LoadClip(reference, diagnostics); }
            catch (Exception e) when (e is KdlException or IOException or UnauthorizedAccessException)
            {
                diagnostics.Add(new MeshDiagnostic(mesh.File, reference.Line, reference.Column, $"clip `{reference.Name}`: {e.Message}; left out"));
                continue;
            }
            diagnostics.AddRange(anim.Diagnostics);
            clips.Add(BakeClip(rig, anim, reference.Name, sampleRate, diagnostics));
            anims?.Add(anim);
        }
        return clips;
    }

    // ---- a prop's own clip (`prop ... clip=<name>`) ----

    // The prop's clip as the holder's: its .anim read from the prop's file, each bone (and edit)
    // renamed to the holder joint driving it (JointNames: `staff/skull`), its translations in the
    // holder's size (a scaled prop's times its scale). Null when the binding has no clip. Throws
    // (KdlException, IOException) when the file doesn't read.
    // edits: the clip's edits to use in place of the file's (the prop's open document's, unsaved;
    // the editor's preview only).
    public static AnimFile? PropClipAnim(MeshPropBinding binding, AnimEdits? edits = null)
    {
        if (binding.Clip == null || binding.Rig is not { } rig) return null;
        var reference = binding.Mesh.Clips.Find(c => c.Name == binding.Clip)
            ?? throw new InvalidDataException(new MeshDiagnostic(binding.DeclaredIn, binding.Line, binding.Column, $"prop `{binding.Name}` has clip={binding.Clip}, which {System.IO.Path.GetFileName(binding.File)} doesn't have").ToString());
        var anim = AnimFile.Load(binding.Mesh.ClipPath(reference));
        if (edits != null) anim.Edits = edits;
        var scale = binding.Scale;
        string Rename(string bone)
        {
            var joint = rig.FindJoint(bone);
            return joint >= 0 ? binding.JointNames[joint] : binding.Name + "/" + bone;
        }
        List<AnimKey> Scaled(List<AnimKey> keys) => scale == 1f ? keys : [.. keys.Select(k => new AnimKey(k.Frame, k.Value * scale))];
        foreach (var bone in anim.Bones)
        {
            bone.Name = Rename(bone.Name);
            bone.Translation = Scaled(bone.Translation);
        }
        if (!anim.Edits.IsEmpty)
            anim.Edits = new AnimEdits([.. anim.Edits.Bones.Select(e => new AnimEditBone(Rename(e.Name), e.Rotation,
                scale == 1f ? e.Translation : [.. e.Translation.Select(k => new AnimKey(k.Frame, k.Value * scale))]))]);
        return anim;
    }

    // Does the clip key any of these holder joints (keys or edits on them)?
    public static bool AnimKeys(AnimFile anim, IReadOnlySet<string> joints)
    {
        foreach (var bone in anim.Bones)
            if (joints.Contains(bone.Name)) return true;
        foreach (var bone in anim.Edits.Bones)
            if (!bone.IsEmpty && joints.Contains(bone.Name)) return true;
        foreach (var bone in anim.BaseEdits.Bones)
            if (!bone.IsEmpty && joints.Contains(bone.Name)) return true;
        return false;
    }

    // The holder joints a clip keys, in the rig's order.
    public static int[] KeyedJoints(Rig rig, AnimFile anim)
    {
        var keyed = new SortedSet<int>();
        foreach (var bone in anim.Bones)
            if (rig.FindJoint(bone.Name) is >= 0 and var j) keyed.Add(j);
        foreach (var bone in anim.Edits.Bones)
            if (!bone.IsEmpty && rig.FindJoint(bone.Name) is >= 0 and var j) keyed.Add(j);
        return [.. keyed];
    }

    // The props' own clips baked onto the holder's skeleton after its clips (clips, their .anims
    // in anims), each `<prop>/<clip>` keying only that prop's joints, and the props made again
    // with them: the clip's index, its loop flag (its .anim's), the joints it keys, and which of
    // the clips key the prop's joints themselves (those win over it, SkinnedMesh.SamplePropClip).
    // A clip that doesn't read is a diagnostic and the prop has none.
    public static SkinnedMeshProp[] BakePropClips(MeshFile mesh, Rig rig, float sampleRate, List<AnimationClip3D> clips, List<AnimFile> anims,
        SkinnedMeshProp[] props, List<MeshDiagnostic> diagnostics)
    {
        var bindings = mesh.PropBindings;
        var own = new (int Clip, AnimFile Anim)[props.Length];
        Array.Fill(own, (-1, null!));
        var any = false;
        for (var i = 0; i < props.Length && i < bindings.Count; i++)
        {
            var b = bindings[i];
            if (b.Clip == null) continue;
            AnimFile? anim;
            try { anim = PropClipAnim(b); }
            catch (Exception e) when (e is KdlException or IOException or UnauthorizedAccessException)
            {
                diagnostics.Add(new MeshDiagnostic(b.DeclaredIn, b.Line, b.Column, $"prop `{b.Name}` clip `{b.Clip}`: {e.Message}; left out"));
                continue;
            }
            if (anim == null) continue;
            var name = b.Name + "/" + b.Clip;
            if (clips.Exists(c => c.Name == name))
                throw new InvalidDataException(new MeshDiagnostic(b.DeclaredIn, b.Line, b.Column, $"prop `{b.Name}`'s clip would be `{name}`, which the mesh has already").ToString());
            diagnostics.AddRange(anim.Diagnostics);
            // The prop's default clip: one that doesn't loop plays once when its holder appears and
            // then holds its last frame (Animator3D), which is rarely what is meant.
            if (anim.Loop != true)
                diagnostics.Add(new MeshDiagnostic(b.DeclaredIn, b.Line, b.Column, $"prop `{b.Name}` clip `{b.Clip}` doesn't loop: it plays once and then holds its last frame (set loop on the clip to keep it going)"));
            clips.Add(BakeClip(rig, anim, name, sampleRate, diagnostics));
            anims.Add(anim);
            own[i] = (clips.Count - 1, anim);
            any = true;
        }
        if (!any) return props;

        var result = new SkinnedMeshProp[props.Length];
        for (var i = 0; i < props.Length; i++)
        {
            var p = props[i];
            if (own[i].Clip < 0)
            {
                result[i] = p;
                continue;
            }
            var joints = new HashSet<string>(bindings[i].JointNames, StringComparer.Ordinal);
            var keyedBy = new bool[clips.Count];
            for (var c = 0; c < anims.Count && c < clips.Count; c++)
                keyedBy[c] = AnimKeys(anims[c], joints);
            result[i] = new SkinnedMeshProp(p.Name, p.Asset, p.Skinned, p.Joint, p.Socket, p.Local, p.Parent, p.JointMap)
            {
                Clip = own[i].Clip,
                ClipLoops = own[i].Anim.Loop == true,
                ClipJoints = KeyedJoints(rig, own[i].Anim),
                KeyedBy = keyedBy,
            };
        }
        return result;
    }

    // A clip baked at sampleRate: each baked frame is AnimSampler.Evaluate at its time (the
    // generated keys, then the clip's edits), the evaluation the editor's pose preview shows.
    public static AnimationClip3D BakeClip(Rig rig, AnimFile anim, string name, float sampleRate, List<MeshDiagnostic> diagnostics) =>
        BakeClip(rig, anim, anim.Edits, name, sampleRate, diagnostics);

    public static AnimationClip3D BakeClip(Rig rig, AnimFile anim, AnimEdits? edits, string name, float sampleRate, List<MeshDiagnostic> diagnostics)
    {
        if (!(sampleRate > 0)) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        var jointCount = rig.JointCount;
        var sampler = new AnimSampler(rig, anim, diagnostics);
        if (edits != null)
            foreach (var bone in edits.Bones)
                if (rig.FindJoint(bone.Name) < 0)
                    diagnostics.Add(new MeshDiagnostic(anim.File, anim.EditsLine, 1, $"edits of bone `{bone.Name}`, which isn't in the mesh, are ignored"));

        var frameCount = Math.Max(1, (int)MathF.Round(anim.Duration * sampleRate) + 1);
        sampleRate = RateOf(anim, frameCount, sampleRate);
        var samples = new JointPose[frameCount * jointCount];
        for (var f = 0; f < frameCount; f++)
            sampler.Evaluate(FrameAt(anim, f, sampleRate), edits, samples.AsSpan(f * jointCount, jointCount));

        var markers = new ClipMarker[anim.Markers.Count];
        for (var m = 0; m < markers.Length; m++)
            markers[m] = new ClipMarker(anim.Markers[m].Name, anim.Markers[m].Frame / anim.Fps);
        return new AnimationClip3D(name, sampleRate, frameCount, jointCount, anim.RootSpeed, samples, markers)
            { Loop = anim.Loop == true, Additive = anim.Additive != null };
    }

    // A loop that isn't a whole number of baked frames long (24 frames at 32 fps is 22.5 at 30) is
    // baked at the rate nearest sampleRate that ends on its last frame: rounded, its end was cut
    // off, or held, and every round jumped or stopped at the seam. A one-shot keeps sampleRate.
    private static float RateOf(AnimFile anim, int frameCount, float sampleRate)
    {
        var frames = anim.Duration * sampleRate;
        return anim.Loop == true && frameCount > 1 && MathF.Abs(frames - (frameCount - 1)) > 1e-3f ? (frameCount - 1) / anim.Duration : sampleRate;
    }

    // The clip's frame (its own fps) a baked frame samples.
    public static float FrameAt(AnimFile anim, int bakedFrame, float sampleRate) =>
        MathF.Min(bakedFrame / sampleRate, anim.Duration) * anim.Fps;

    // The skinned mesh of a rigged MeshFile, its clips baked at sampleRate (no import options
    // applied: MeshImportOptions.Apply does that). rest: the static import
    // at rest it is made from and each of its vertices' source vertex (the document keeps it);
    // triangleFaces: each of its triangles' source face (MeshImporter.Import), filled before
    // rest is called.
    public static ImportedSkinnedMesh Import(MeshFile mesh, MeshPalette? palette, string name, float sampleRate, List<MeshDiagnostic> diagnostics,
        Action<ImportedMesh, List<int>>? rest = null, List<int>? triangleFaces = null)
    {
        mesh = MeshFile.Resolve(mesh);
        var rig = BuildRig(mesh, diagnostics);
        var sources = new List<int>();
        var sockets = BuildSockets(mesh, rig);
        var props = BuildProps(mesh, rig, diagnostics);
        var cameras = BuildCameras(mesh, rig);
        var imported = MeshImporter.Import(mesh, palette, name, diagnostics, sources, triangleFaces: triangleFaces);
        rest?.Invoke(imported, sources);

        // The faces' vertices and indices (a rigged mesh's import has no socket primitives).
        var faceVertexCount = sources.Count;
        var faceIndexCount = imported.Indices.Length;
        var vertices = new SkinnedVertex3D[faceVertexCount];
        for (var i = 0; i < faceVertexCount; i++)
        {
            ref readonly var v = ref imported.Vertices[i];
            var source = sources[i];
            var j = source * 4;
            vertices[i] = new SkinnedVertex3D(v.Position, v.Normal, v.TexCoord0, v.Color0,
                rig.VertexJoints[j], rig.VertexJoints[j + 1], rig.VertexJoints[j + 2], rig.VertexJoints[j + 3], rig.VertexWeights[source]);
        }

        var anims = new List<AnimFile>();
        var clips = BakeClips(mesh, rig, sampleRate, diagnostics, anims);
        props = BakePropClips(mesh, rig, sampleRate, clips, anims, props, diagnostics);
        var result = new ImportedSkinnedMesh
        {
            Vertices = vertices,
            Indices = imported.Indices[..faceIndexCount],
            JointNames = rig.BoneNames,
            Parents = rig.Parents,
            InverseBindMatrices = rig.InverseBind,
            RestPose = rig.RestPose,
            RootTransform = Matrix4x4.Identity,
            Clips = [.. clips],
            Ragdoll = BuildRagdoll(mesh, rig, diagnostics),
            Sockets = sockets,
            Props = props,
            Cameras = cameras,
            Effects = MeshFile.BuildEffects(mesh, rig),
            BoundsMin = Vector3.Zero,
            BoundsMax = Vector3.Zero,
            SharedTexture = imported.Texture.Length > 0 ? imported.Texture : null,
        };
        var (min, max) = MeshBounds.Of(result.SkinRestPositions());
        return result.With(Matrix4x4.Identity, min, max);
    }
}
