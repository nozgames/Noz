//
//  The first-person arms with one gun, as the game draws them (README "First-person arms"): the
//  arms' mesh, the gun its clips are named after (`<gun>_<clip>`) and what is fitted to it, on
//  one skeleton: the arms' bones, then the gun's as `<gun>/<bone>`, bound as the importer binds a
//  held skinned prop (its rest frame on the holder's bone). A clip is posed by the engine's own
//  sampler (Rig/GameClip.cs), so its keys on the gun's bones (`rifle/mag`) move the magazine here
//  too. The view is the mesh's own camera (`<gun>`, else `eye`): what the player sees at the hip.
//  The gun's file is ../weapon/<gun>/<gun>.mesh from the arms'. What the game's code does with a gun
//  and no file says is in art.cfg: [arms] fitted, and a [gun <name>]'s mounted, hold and hidden.
//

using System.Numerics;
using MeshConvert.AutoRig;
using MeshConvert.Garment;
using MeshConvert.Rig;
using NoZ.Editor.Graphics3D;

namespace MeshConvert.Arms;

public sealed class ArmsPose
{
    public Matrix4x4[] World = [];          // every bone, the arms' then the gun's
    public Vector3[] P = [];                // the scene's vertices
}

public sealed class ArmsScene
{
    // What a clip of a hold is played with beside the parts a player first has (`hold _drum = rifle_drum mag`:
    // the drum for `rifle_reload_drum`). Null for the gun as it is.
    public static string[]? Wears(string clip) =>
        Project.Current.Gun(GunOf(clip)).Holds.FirstOrDefault(h => clip.EndsWith(h.Hold, StringComparison.Ordinal)) is { Part: not null } hold ? [hold.Part] : null;

    public static string GunFile(string arms, string gun) => GarmentFiles.Resolve(arms, $"../weapon/{gun}/{gun}.mesh");

    public static string ClipFile(string arms, string clip) => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(arms))!, "arms", clip + ".anim");

    // Every gun the arms have clips for and that has its own .mesh, in the clips' order.
    public static List<string> Guns(string arms) => [.. MeshClip.Of(arms).Select(c => GunOf(c.Name)).Distinct().Where(g => File.Exists(GunFile(arms, g)))];

    public string Path = "", Gun = "";
    public Rigged Arms = new();
    public List<RigBone> Bones = [];        // the arms', then the gun's
    public int ArmBones, Weapon;
    public int ArmVertices;                 // the arms' vertices (the file's) come first
    public Vector3[] Rest = [];
    public (int Bone, float W)[][] Weights = [];
    public List<(int A, int B, int C, int Face)> Tris = [];
    public int ArmTris;                     // the arms' triangles come first
    public int GunTris;                     // then the gun's own file's, up to here (its fitted parts follow)
    public Vector3[] FaceColour = [];
    public string[] FaceGradient = [];      // each face's gradient, as its file names it
    public Matrix4x4 View;                  // model to view (the camera looks down -Z)
    public Matrix4x4 AuthoringView;         // axes the recipe was written in, normally View
    public float FovY = 54;
    public Dictionary<string, (int Bone, Matrix4x4 Local)> Sockets = [];
    private Matrix4x4[] _restInverse = [];
    public Limb Left = null!, Right = null!;

    public string Folder => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path))!, "arms");

    // One arm: its bones and its hand's and forearm's own axes, read from the rest pose (a hand in
    // line with its forearm, the palm toward the body).
    public sealed class Limb
    {
        public bool Left;
        public int Shoulder, Arm, Fore, Hand;
        public int[][] Fingers = [];        // thumb, index, middle, ring, pinky: four joints each
        public Vector3 HandAlong, HandThumb, HandPalm;      // in the hand bone's frame: to the knuckles, to the thumb's side, out of the palm
        public Vector3 ForeAlong;                           // in the forearm bone's frame: to the wrist
        public Vector3 ArmAlong;                            // in the upper arm bone's frame: to the elbow
        public Quaternion Straight;                         // the hand's rotation on the forearm's for a straight wrist (row order: hand = Straight * fore)
        public float ArmLength, ForeLength;
    }

    public static string GunOf(string clip) => clip.Split('_')[0];

    // `with`: props fitted beside those a player first has (a part the gun's own clips are played with).
    public static ArmsScene Load(string path, string gun, string? authoringCamera = null, string[]? with = null)
    {
        var scene = new ArmsScene { Path = path, Gun = gun, Arms = Rigged.Load(path) };
        var arms = scene.Arms;
        scene.Bones = [.. arms.Bones];
        scene.ArmBones = arms.Bones.Count;
        scene.Weapon = arms.Need("weapon");
        var points = new List<Vector3>(arms.File.Vertices);
        var weights = new List<(int, float)[]>();
        var index = arms.Bones.Select((b, i) => (b.Name, i)).ToDictionary(x => x.Name, x => x.i);
        foreach (var w in arms.File.Weights()) weights.Add([.. w.Where(x => index.ContainsKey(x.Bone)).Select(x => (index[x.Bone], x.W))]);
        scene.ArmVertices = points.Count;
        var colours = new List<Vector3>();
        var gradients = new List<string>();
        void Faces(RigFile file, int start, Func<int[], bool>? without = null)
        {
            for (var f = 0; f < file.Faces.Count; f++)
            {
                var face = file.Faces[f];
                if (without?.Invoke(face) == true) continue;
                for (var k = 1; k + 1 < face.Length; k++) scene.Tris.Add((face[0] + start, face[k] + start, face[k + 1] + start, colours.Count));
                colours.Add(Colour(file.FaceGradients[f]));
                gradients.Add(file.FaceGradients[f]);
            }
        }
        Faces(arms.File, 0);
        scene.ArmTris = scene.Tris.Count;

        // The gun: its root bone rides the arms' `weapon` (the mesh's prop line, no offset), its own
        // bones follow under it, its fitted parts on theirs.
        var gunPath = GunFile(path, gun);
        var known = Project.Current.Gun(gun);
        var fitted = Project.Current.Words("arms", "fitted").ToHashSet(StringComparer.Ordinal);
        if (fitted.Count == 0) fitted.Add("magazine");
        var file = RigFile.Read(gunPath);
        var gunBones = RigMath.ReadBones(gunPath);
        var toModel = arms.Bones[scene.Weapon].Model;
        var map = new int[gunBones.Count];
        for (var b = 0; b < gunBones.Count; b++)
        {
            var bone = gunBones[b];
            if (bone.ParentIndex < 0) { map[b] = scene.Weapon; continue; }
            map[b] = scene.Bones.Count;
            var added = new RigBone { Name = $"{gun}/{bone.Name}", ParentIndex = map[bone.ParentIndex], Parent = scene.Bones[map[bone.ParentIndex]].Name, Length = bone.Length, Model = bone.Model * toModel };
            Matrix4x4.Invert(scene.Bones[added.ParentIndex].Model, out var inverse);
            added.RestLocal = added.Model * inverse;
            scene.Bones.Add(added);
        }
        var gunIndex = gunBones.Select((b, i) => (b.Name, i)).ToDictionary(x => x.Name, x => x.i);
        void Add(RigFile part, Matrix4x4 place, Func<int, (string Bone, float W)[]?>? of, int bone, Func<int[], bool>? without = null)
        {
            var start = points.Count;
            for (var v = 0; v < part.Vertices.Count; v++)
            {
                points.Add(Vector3.Transform(part.Vertices[v], place * toModel));
                var w = of?.Invoke(v)?.Where(x => gunIndex.ContainsKey(x.Bone)).Select(x => (map[gunIndex[x.Bone]], x.W)).ToArray();
                weights.Add(w is { Length: > 0 } ? w : [(bone, 1f)]);
            }
            Faces(part, start, without);
        }
        var gunWeights = file.Weights();
        // A part worn in the place of the gun's own: without that bone's faces of the gun's mesh.
        var magazines = known.Holds.Where(h => h.Bone.Length > 0 && (with ?? []).Contains(h.Part)).ToArray();
        Add(file, Matrix4x4.Identity, v => gunWeights[v], scene.Weapon, magazines.Length == 0 ? null
            : face => face.All(v => gunWeights[v]?.Any(w => w.Bone == magazines[0].Bone && w.W > 0.5f) == true));
        scene.GunTris = scene.Tris.Count;
        if (GarmentFiles.Node(file.Text, gunPath, "sockets") is { } sockets)
            foreach (var s in sockets.ChildrenNamed("socket"))
                if (gunIndex.TryGetValue(s.PropString("bone", "weapon"), out var b))
                    scene.Sockets[s.GetString(0)] = (b, Frame(s));
        if (GarmentFiles.Node(file.Text, gunPath, "props") is { } props)
            foreach (var p in props.ChildrenNamed("prop"))
            {
                var name = p.GetString(0);
                if (!fitted.Contains(name) && !fitted.Contains($"{name}_{gun}") && !(with ?? []).Contains(name)) continue;
                var at = 0;
                var local = Frame(p);
                if (p.PropString("bone", "") is { Length: > 0 } on) at = gunIndex[on];
                else if (scene.Sockets.TryGetValue(p.PropString("socket", ""), out var socket)) { at = socket.Bone; local *= socket.Local; }
                var partPath = GarmentFiles.Resolve(gunPath, p.GetString(1));
                if (!File.Exists(partPath)) continue;
                Add(RigFile.Read(partPath), local * gunBones[at].Model, null, map[at]);
            }
        foreach (var (part, bone) in known.Mounted.Concat(magazines.Select(m => (m.Part, m.Bone))))
            if (gunIndex.TryGetValue(bone, out var at) && GarmentFiles.Resolve(gunPath, part + ".mesh") is var partPath && File.Exists(partPath))
                Add(RigFile.Read(partPath), gunBones[at].Model, null, map[at]);
        foreach (var (name, (b, local)) in scene.Sockets.ToList()) scene.Sockets[name] = (map[b], local);
        scene.Rest = [.. points];
        scene.Weights = [.. weights];
        scene.FaceColour = [.. colours];
        scene.FaceGradient = [.. gradients];
        scene._restInverse = [.. scene.Bones.Select(b => Matrix4x4.Invert(b.Model, out var inverse) ? inverse : Matrix4x4.Identity)];
        var cameras = GarmentFiles.Node(arms.File.Text, path, "cameras");
        if (cameras != null)
        {
            var camera = cameras.ChildrenNamed("camera").FirstOrDefault(c => c.GetString(0) == gun) ?? cameras.ChildrenNamed("camera").First(c => c.GetString(0) == "eye");
            Matrix4x4.Invert(Frame(camera), out scene.View);
            scene.FovY = camera.PropFloat("fov", 54);
        }
        scene.AuthoringView = scene.View;
        if (authoringCamera != null)
        {
            var author = cameras?.ChildrenNamed("camera").FirstOrDefault(c => c.GetString(0) == authoringCamera)
                ?? throw new ArgumentException($"{path}: no authoring camera '{authoringCamera}' for {gun}");
            Matrix4x4.Invert(Frame(author), out scene.AuthoringView);
        }
        scene.Left = scene.LimbOf(true);
        scene.Right = scene.LimbOf(false);
        return scene;
    }

    private static Matrix4x4 Frame(NoZ.KdlNode node)
    {
        var position = node.Child("position") is { } p && p.Args.Count >= 3 ? new Vector3(p.GetFloat(0), p.GetFloat(1), p.GetFloat(2)) : Vector3.Zero;
        var rotation = node.Child("rotation") is { } r && r.Args.Count >= 3 ? new Vector3(r.GetFloat(0), r.GetFloat(1), r.GetFloat(2)) : Vector3.Zero;
        return RigMath.Frame(position, rotation);
    }

    private static Vector3 Colour(string gradient) => gradient switch
    {
        "cloth_navy" => new(0.30f, 0.29f, 0.50f),
        "cloth_khaki" => new(0.72f, 0.60f, 0.30f),
        "skin_human" => new(0.95f, 0.50f, 0.30f),
        "polymer_olive_drab" => new(0.45f, 0.50f, 0.30f),
        var g when g.Contains("black") => new(0.24f, 0.24f, 0.27f),
        var g when g.Contains("dark") => new(0.42f, 0.41f, 0.43f),
        var g when g.Contains("metal") => new(0.62f, 0.61f, 0.62f),
        var g when g.Contains("orange") || g.Contains("wood") => new(0.80f, 0.42f, 0.20f),
        _ => new(0.55f, 0.52f, 0.50f),
    };

    private Limb LimbOf(bool left)
    {
        var side = left ? "Left" : "Right";
        var limb = new Limb { Left = left, Shoulder = Arms.Need(side + "Shoulder"), Arm = Arms.Need(side + "Arm"), Fore = Arms.Need(side + "ForeArm"), Hand = Arms.Need(side + "Hand") };
        limb.Fingers = [.. new[] { "Thumb", "Index", "Middle", "Ring", "Pinky" }.Select(f => Enumerable.Range(1, 4).Select(k => Arms.Need($"{side}Hand{f}{k}")).ToArray())];
        Vector3 At(int bone) => Bones[bone].Model.Translation;
        var wrist = At(limb.Hand);
        var along = Vector3.Normalize((At(limb.Fingers[1][0]) + At(limb.Fingers[2][0]) + At(limb.Fingers[3][0]) + At(limb.Fingers[4][0])) / 4 - wrist);
        var thumb = At(limb.Fingers[1][0]) - At(limb.Fingers[4][0]);
        thumb = Vector3.Normalize(thumb - along * Vector3.Dot(thumb, along));
        var palm = Vector3.Cross(along, thumb) * (left ? 1 : -1);
        // Out of the palm: the side the fingers curl to at rest.
        var tip = At(limb.Fingers[2][3]) - At(limb.Fingers[2][0]);
        if (Vector3.Dot(tip, palm) < 0) palm = -palm;
        limb.HandAlong = In(limb.Hand, along);
        limb.HandThumb = In(limb.Hand, thumb);
        limb.HandPalm = In(limb.Hand, palm);
        limb.ForeAlong = In(limb.Fore, Vector3.Normalize(wrist - At(limb.Fore)));
        limb.ArmAlong = In(limb.Arm, Vector3.Normalize(At(limb.Fore) - At(limb.Arm)));
        limb.ForeLength = (wrist - At(limb.Fore)).Length();
        limb.ArmLength = (At(limb.Fore) - At(limb.Arm)).Length();
        // A straight wrist: the rest's hand swung the least way into line with the forearm.
        var handRest = Quaternion.CreateFromRotationMatrix(Bones[limb.Hand].Model);
        var foreRest = Quaternion.CreateFromRotationMatrix(Bones[limb.Fore].Model);
        var swing = Between(along, Vector3.Normalize(wrist - At(limb.Fore)));
        limb.Straight = Quaternion.Normalize(Quaternion.Conjugate(foreRest) * (swing * handRest));
        return limb;
        Vector3 In(int bone, Vector3 v) => Vector3.Normalize(Vector3.TransformNormal(v, _restInverse[bone]));
    }

    // The least rotation taking one direction to another.
    public static Quaternion Between(Vector3 from, Vector3 to)
    {
        var d = Vector3.Dot(from, to);
        if (d < -0.99999f)
        {
            var side = MathF.Abs(from.X) < 0.8f ? Vector3.UnitX : Vector3.UnitY;
            return Quaternion.CreateFromAxisAngle(Vector3.Normalize(Vector3.Cross(from, side)), MathF.PI);
        }
        var c = Vector3.Cross(from, to);
        return Quaternion.Normalize(new Quaternion(c.X, c.Y, c.Z, 1 + d));
    }

    // `dressed`: the clip whose parts the gun wears, when not the file's own.
    public GameClip Clip(string file, string? dressed = null) => new(Bones, file) { Gone = Without(dressed ?? System.IO.Path.GetFileNameWithoutExtension(file)) };

    // The bone a clip is played without, of two parts mounted where only one can be: `hidden _drum = pump`, `hidden = drum`.
    private int Without(string clip) =>
        Project.Current.Gun(Gun).Hidden.FirstOrDefault(h => clip.Contains(h.In, StringComparison.Ordinal)) is { Bone: not null } hidden ? Bones.FindIndex(b => b.Name == $"{Gun}/{hidden.Bone}") : -1;

    public string ClipFile(string clip) => System.IO.Path.Combine(Folder, clip + ".anim");

    // The arms' clips of this gun, in the mesh's order.
    public List<string> Clips() => [.. MeshClip.Of(Path).Select(c => c.Name).Where(n => GunOf(n) == Gun)];

    // The gun's surface as posed (what a finger may touch).
    public TriSurface GunSurface(ArmsPose pose)
    {
        _gunTris ??= [.. Tris.Skip(ArmTris).Select(t => (t.A, t.B, t.C))];
        return new TriSurface(pose.P, _gunTris);
    }

    private (int A, int B, int C)[]? _gunTris;

    // The vertices of a hand (the hand's bone and its fingers').
    public int[] HandVertices(Limb limb)
    {
        ref var kept = ref limb.Left ? ref _leftHand : ref _rightHand;
        if (kept != null) return kept;
        var on = new HashSet<int>(limb.Fingers.SelectMany(f => f)) { limb.Hand };
        return kept = [.. Enumerable.Range(0, ArmVertices).Where(v => Weights[v].Sum(w => on.Contains(w.Bone) ? w.W : 0) > 0.6f)];
    }

    private int[]? _leftHand, _rightHand;

    public Matrix4x4 RestInverse(int bone) => _restInverse[bone];

    public ArmsPose Skin(Matrix4x4[] world, bool all = true)
    {
        var move = new Matrix4x4[Bones.Count];
        for (var j = 0; j < move.Length; j++) move[j] = _restInverse[j] * world[j];
        var p = new Vector3[Rest.Length];
        for (var v = all ? 0 : ArmVertices; v < p.Length; v++)
        {
            Vector3 sum = default;
            var total = 0f;
            foreach (var (bone, w) in Weights[v]) { sum += Vector3.Transform(Rest[v], move[bone]) * w; total += w; }
            p[v] = total > 0 ? sum / total : Rest[v];
        }
        return new ArmsPose { World = world, P = p };
    }
}
