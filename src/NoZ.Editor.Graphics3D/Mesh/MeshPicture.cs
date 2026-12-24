//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A picture of an exported mesh as the game draws it, for a page or a document (the design
//  site's pictures): the library asset (a SkinnedMesh posed at a clip's frame, or a Mesh), its
//  props on their bones (as the kit carries them: offsets, scale, the clip's keys on their joints,
//  a prop's own clip), and optionally a weapon held in a closed fist (the game's enemy weapons),
//  drawn with the preview material (lit3d_textured: the palette's gradients, the vertex colours)
//  under a level's environment, with the rim on characters and held
//  weapons as the game draws it; the background transparent, the edges anti-aliased (4x MSAA, drawn at twice the size
//  and halved), cropped to the model with a margin, written as a straight-alpha PNG.
//
//  Script step (EditorAutomation; one editor run can make many):
//
//    picture <mesh> <out.png> [view=front34|front|right|left|back|back34|top] [yaw=<deg> pitch=<deg>]
//            [clip=<name>] [frame=<n>] [props=all|none|<a,b,...>] [hold=<mesh>] [hand=right|left]
//            [curl=<deg>] [fists=left,right] [upper=<clip>@<moment>] [carry=<clip>@<moment>]
//            [grip=x,y,z] [gripturn=x,y,z] [rim=<0..1>] [env=<level>]
//            [sun=<yaw>,<pitch>] [size=<px>] [crop=on|off] [fov=<deg>]
//
//  <mesh>: a mesh document's name or its .mesh file (absolute or under the project). Views as
//  MeshConvert render names them: the camera's azimuth about +Y from the model's front (+Z),
//  front34 = -35 deg, 20 deg up. hold: a static mesh drawn in the fist built from the hand's
//  knuckles (the game's CharacterRig.BuildFist: +Y from the little finger's knuckle to the index
//  finger's, -Z toward the knuckles), its fingers curled curl degrees a joint (72, the game's);
//  grip and gripturn: the weapon's shift (m) and turn (deg about X, Y, Z) in the fist (the game's
//  WeaponGripDef). fists: hands closed with nothing in them (a two-handed hold's other hand).
//  upper / carry: a clip's moment (<frame>, a marker's name or end) on the upper body as the
//  game's carry poses put it, upper blended in (the scout's throw@0), carry added as a
//  change from the clip's first frame (the guard's shield_raise@guard). env: the level
//  whose environment lights it (left out: editor.cfg `[mesh] picture_level`, and without
//  one the engine's default environment), its sun turned to come from
//  sun= (yaw, pitch in degrees from the camera: 35,40 = from the upper left, in front).
//  rim: the rim of the draw (1, characters and held weapons; 0 the world's look, no rim).
//  Tooling: it allocates.
//

using System.Globalization;
using System.Numerics;
using NoZ;
using NoZ.Editor;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace NoZ.Editor.Graphics3D;

public static class MeshPicture
{
    private const int Samples = 4;
    private const int Supersample = 2;
    private const float FistCurlDegrees = 72f;
    private const float HandSocketDepth = 0.035f;
    private const float HandSocketBack = 0.025f;

    public sealed class Request
    {
        public string Mesh = "";
        public string Out = "";
        public float Yaw = -35f;
        public float Pitch = 20f;
        public string Clip = "";
        public int Frame;
        public string Props = "all";
        public string Hold = "";
        public string Hand = "Right";
        public float Curl = FistCurlDegrees;
        public string Fists = "";
        public string Upper = "";
        public string Carry = "";
        public Vector3 Grip;
        public Vector3 GripTurn;
        public float Rim = 1f;
        public string Environment = "";              // a level, or "": the project's (LightingLevel)
        public Vector2 Sun = new(35f, 40f);
        public int Size = 768;
        public bool Crop = true;
        public float FieldOfView = 30f;
        internal TaskCompletionSource<string?> Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private static readonly Queue<Request> _queue = new();

    internal static void RegisterScriptVerb() => EditorAutomation.RegisterAsyncVerb("picture", args =>
    {
        var request = Parse(args, out var error);
        if (request == null) return Task.FromResult<string?>(error);
        _queue.Enqueue(request);
        return request.Done.Task;
    });

    public static readonly Dictionary<string, (float Yaw, float Pitch)> Views = new(StringComparer.OrdinalIgnoreCase)
    {
        ["front34"] = (-35f, 20f), ["back34"] = (145f, 20f), ["right"] = (-90f, 5f), ["front"] = (0f, 5f),
        ["top"] = (0f, 89.5f), ["back"] = (180f, 5f), ["left"] = (90f, 5f),
    };

    public static Request? Parse(string[] a, out string? error)
    {
        error = null;
        if (a.Length < 3) { error = "picture <mesh> <out.png> [key=value ...]"; return null; }
        var r = new Request { Mesh = a[1], Out = a[2] };
        foreach (var option in a.Skip(3))
        {
            var eq = option.IndexOf('=');
            if (eq <= 0) { error = $"picture: '{option}' is not key=value"; return null; }
            var key = option[..eq].ToLowerInvariant();
            var value = option[(eq + 1)..];
            try
            {
                switch (key)
                {
                    case "view":
                        if (!Views.TryGetValue(value, out var v)) { error = $"picture: no view '{value}' ({string.Join(", ", Views.Keys)})"; return null; }
                        (r.Yaw, r.Pitch) = v;
                        break;
                    case "yaw": r.Yaw = Number(value); break;
                    case "pitch": r.Pitch = Number(value); break;
                    case "clip": r.Clip = value; break;
                    case "frame": r.Frame = (int)Number(value); break;
                    case "props": r.Props = value; break;
                    case "hold": r.Hold = value; break;
                    case "hand": r.Hand = value.Equals("left", StringComparison.OrdinalIgnoreCase) ? "Left" : "Right"; break;
                    case "curl": r.Curl = Number(value); break;
                    case "fists": r.Fists = string.Join(',', value.Split(',', StringSplitOptions.RemoveEmptyEntries)
                        .Select(s => s.Equals("left", StringComparison.OrdinalIgnoreCase) ? "Left" : "Right")); break;
                    case "upper": r.Upper = value; break;
                    case "carry": r.Carry = value; break;
                    case "grip": r.Grip = Vector(value); break;
                    case "gripturn": r.GripTurn = Vector(value); break;
                    case "rim": r.Rim = Number(value); break;
                    case "env": r.Environment = value; break;
                    case "sun": { var p = value.Split(','); r.Sun = new Vector2(Number(p[0]), Number(p[1])); break; }
                    case "size": r.Size = Math.Clamp((int)Number(value), 64, 2048); break;
                    case "crop": r.Crop = value is "on" or "1" or "true"; break;
                    case "fov": r.FieldOfView = Math.Clamp(Number(value), 5f, 90f); break;
                    default: error = $"picture: unknown option '{key}'"; return null;
                }
            }
            catch (Exception e) when (e is FormatException or IndexOutOfRangeException)
            {
                error = $"picture: {key}={value}: {e.Message}";
                return null;
            }
        }
        return r;
    }

    private static float Number(string s) => float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);

    private static Vector3 Vector(string s)
    {
        var p = s.Split(',');
        return new Vector3(Number(p[0]), Number(p[1]), Number(p[2]));
    }

    // MeshPreviewRenderer.Update, outside the workspace pass: one queued picture a frame.
    internal static void Update(Shader shader)
    {
        Finish();
        if (_queue.Count == 0) return;
        var request = _queue.Dequeue();
        try
        {
            Render(shader, request);
        }
        catch (Exception e)
        {
            request.Done.TrySetResult($"picture {request.Mesh}: {e.Message}");
        }
    }

    // ---- the geometry ----

    private readonly record struct Part(MeshVertex3D[] Vertices, uint[] Indices, string Texture);

    private static string Library(string type, string name) => Path.Combine(Project.OutputPath, type, name);

    private static string AssetName(string mesh)
    {
        var path = Path.IsPathRooted(mesh) ? mesh : Path.Combine(Project.Path, mesh);
        if (File.Exists(path))
        {
            var full = Path.GetFullPath(path);
            var document = Project.Documents.FirstOrDefault(d => d.Path.Length > 0 && Path.GetFullPath(d.Path).Equals(full, StringComparison.OrdinalIgnoreCase));
            return document?.Name ?? Path.GetFileNameWithoutExtension(path);
        }
        return mesh;
    }

    // The import's turn of the model ([mesh] yaw in its .meta, else its parent's): the views are
    // named from the source's front, as MeshConvert render names them.
    internal static float ImportYaw(string mesh)
    {
        var path = Path.IsPathRooted(mesh) ? mesh : Path.Combine(Project.Path, mesh);
        if (!File.Exists(path))
        {
            var document = Project.Documents.FirstOrDefault(d => d.Name.Equals(mesh, StringComparison.OrdinalIgnoreCase) && d.Path.EndsWith(".mesh", StringComparison.OrdinalIgnoreCase));
            if (document == null) return 0f;
            path = document.Path;
        }
        for (var depth = 0; depth < 8 && File.Exists(path); depth++)
        {
            var section = "";
            if (File.Exists(path + ".meta"))
                foreach (var raw in File.ReadLines(path + ".meta"))
                {
                    var line = raw.Trim();
                    if (line.StartsWith('[')) { section = line; continue; }
                    if (section == "[mesh]" && line.StartsWith("yaw", StringComparison.Ordinal) && line.Split('=') is [_, var value] &&
                        float.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var yaw))
                        return yaw;
                }
            var parent = File.ReadLines(path).Take(20).Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("parent \"", StringComparison.Ordinal));
            if (parent == null) return 0f;
            path = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, parent[8..parent.LastIndexOf('"')]));
        }
        return 0f;
    }

    private static SkinnedMesh? ReadSkinned(string name)
    {
        var path = Library("skinnedmesh", name);
        if (!File.Exists(path)) return null;
        using var stream = File.OpenRead(path);
        return SkinnedMesh.Read(stream, name);
    }

    private static Mesh? ReadMesh(string name)
    {
        var path = Library("mesh", name);
        if (!File.Exists(path)) return null;
        using var stream = File.OpenRead(path);
        return Mesh.Read(stream, name);
    }

    internal static List<(MeshVertex3D[] Vertices, uint[] Indices, string Texture)> Build(Request r)
    {
        var name = AssetName(r.Mesh);
        var parts = new List<Part>();
        var skinned = ReadSkinned(name);
        if (skinned == null)
        {
            var mesh = ReadMesh(name) ?? throw new InvalidOperationException($"no exported mesh '{name}' (import first)");
            if (r.Clip.Length > 0) throw new InvalidOperationException($"'{name}' is not rigged: no clip");
            parts.Add(new Part(mesh.Vertices, mesh.Indices, mesh.Texture));
            return [.. parts.Select(p => (p.Vertices, p.Indices, p.Texture))];
        }

        var count = skinned.JointCount;
        var pose = new JointPose[count];
        Array.Copy(skinned.RestPose, pose, count);
        var clipIndex = -1;
        var time = 0f;
        if (r.Clip.Length > 0)
        {
            clipIndex = skinned.FindClipIndex(r.Clip);
            if (clipIndex < 0) throw new InvalidOperationException($"'{name}' has no clip '{r.Clip}' ({string.Join(", ", skinned.Clips.Select(c => c.Name))})");
            var clip = skinned.Clips[clipIndex];
            time = Math.Clamp(r.Frame / clip.SampleRate, 0f, clip.Duration);
            clip.Sample(time, loop: false, pose);
        }
        for (var i = 0; i < skinned.Props.Length; i++)
            skinned.SamplePropClip(i, clipIndex, time, pose);

        var hand = -1;
        var fist = Matrix4x4.Identity;
        if (r.Upper.Length > 0) Layer(skinned, r.Upper, pose, additive: false);
        if (r.Carry.Length > 0) Layer(skinned, r.Carry, pose, additive: true);
        if (r.Hold.Length > 0 && !Fist(skinned, r.Hand, r.Curl, pose, out hand, out fist))
            throw new InvalidOperationException($"'{name}': no {r.Hand} hand with finger joints to hold '{r.Hold}' in");
        foreach (var side in r.Fists.Split(',', StringSplitOptions.RemoveEmptyEntries))
            if (!Fist(skinned, side, r.Curl, pose, out _, out _))
                throw new InvalidOperationException($"'{name}': no {side} hand with finger joints to close");

        var world = new Matrix4x4[count];
        var skin = new Matrix4x4[count];
        skinned.ComputeSkin(pose, world, skin);
        parts.Add(new Part(Skin(skinned.Vertices, skin), skinned.Indices, skinned.Texture));

        foreach (var i in PropsDrawn(skinned, r.Props))
        {
            var prop = skinned.Props[i];
            if (prop.Skinned)
            {
                var mesh = ReadSkinned(prop.Asset) ?? throw new InvalidOperationException($"prop '{prop.Name}': no exported '{prop.Asset}'");
                var propSkin = new Matrix4x4[prop.JointCount];
                skinned.ComputePropSkin(i, world, mesh, propSkin);
                parts.Add(new Part(Skin(mesh.Vertices, propSkin), mesh.Indices, mesh.Texture));
            }
            else
            {
                var mesh = ReadMesh(prop.Asset) ?? throw new InvalidOperationException($"prop '{prop.Name}': no exported '{prop.Asset}'");
                parts.Add(new Part(Transform(mesh.Vertices, skinned.PropMatrix(i, world)), mesh.Indices, mesh.Texture));
            }
        }

        if (hand >= 0)
        {
            var held = ReadMesh(AssetName(r.Hold)) ?? throw new InvalidOperationException($"hold: no exported mesh '{r.Hold}'");
            const float rad = MathF.PI / 180f;
            var grip = Matrix4x4.CreateRotationX(r.GripTurn.X * rad) * Matrix4x4.CreateRotationY(r.GripTurn.Y * rad) *
                       Matrix4x4.CreateRotationZ(r.GripTurn.Z * rad) * Matrix4x4.CreateTranslation(r.Grip);
            parts.Add(new Part(Transform(held.Vertices, grip * fist * world[hand]), held.Indices, held.Texture));
        }
        return [.. parts.Select(p => (p.Vertices, p.Indices, p.Texture))];
    }

    private static IEnumerable<int> PropsDrawn(SkinnedMesh mesh, string which)
    {
        if (which.Equals("none", StringComparison.OrdinalIgnoreCase)) yield break;
        var all = which.Equals("all", StringComparison.OrdinalIgnoreCase);
        var names = all ? [] : which.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal);
        foreach (var name in names)
            if (mesh.FindProp(name) < 0)
                throw new InvalidOperationException($"'{mesh.Name}' has no prop '{name}' ({string.Join(", ", mesh.Props.Select(p => p.Name))})");
        for (var i = 0; i < mesh.Props.Length; i++)
        {
            var prop = mesh.Props[i];
            // A nested prop goes with its holder.
            var top = prop;
            while (top.Parent >= 0) top = mesh.Props[top.Parent];
            if (all || names.Contains(prop.Name) || names.Contains(top.Name)) yield return i;
        }
    }

    // The closed fist of a hand in the bind pose, relative to the hand joint (the game's
    // CharacterRig.BuildFist), and the hand's fingers (not the thumb) curled in pose.
    private static bool Fist(SkinnedMesh mesh, string side, float curl, JointPose[] pose, out int hand, out Matrix4x4 socket)
    {
        socket = Matrix4x4.Identity;
        hand = Find(mesh, side + "Hand");
        var index = Find(mesh, side + "HandIndex1");
        var middle = Find(mesh, side + "HandMiddle1");
        var pinky = Find(mesh, side + "HandPinky1");
        var thumb = Find(mesh, side + "HandThumb2");
        if (hand < 0 || index < 0 || middle < 0 || pinky < 0 || thumb < 0) return false;
        var count = mesh.JointCount;
        var rest = new Matrix4x4[count];
        mesh.ComputeWorld(mesh.RestPose, rest);
        var h = rest[hand].Translation;
        var i = rest[index].Translation;
        var m = rest[middle].Translation;
        var pk = rest[pinky].Translation;
        var t = rest[thumb].Translation;
        var up = Vector3.Normalize(i - pk);
        var knuckles = m - h;
        knuckles = Vector3.Normalize(knuckles - up * Vector3.Dot(knuckles, up));
        var back = -knuckles;
        var x = Vector3.Cross(up, back);
        var palm = Vector3.Dot(t - h, x) >= 0f ? x : -x;
        var origin = (i + pk) * 0.5f + palm * HandSocketDepth - knuckles * HandSocketBack;
        var frame = new Matrix4x4(x.X, x.Y, x.Z, 0f, up.X, up.Y, up.Z, 0f, back.X, back.Y, back.Z, 0f, origin.X, origin.Y, origin.Z, 1f);
        if (!Matrix4x4.Invert(rest[hand], out var toHand)) return false;
        socket = frame * toHand;
        if (curl == 0f) return true;

        var parents = mesh.Parents;
        var probe = Quaternion.CreateFromAxisAngle(x, curl * (MathF.PI / 180f));
        var tip = m - h;
        var sign = Vector3.Dot(Vector3.Transform(tip, probe) - tip, palm) >= 0f ? 1f : -1f;
        var turn = Quaternion.CreateFromAxisAngle(x, sign * curl * (MathF.PI / 180f));
        var curled = new Quaternion[count];
        var rootRotation = Quaternion.CreateFromRotationMatrix(mesh.RootTransform);
        for (var j = 0; j < count; j++)
        {
            var parent = parents[j];
            var parentWorld = parent < 0 ? Quaternion.Identity : curled[parent];
            var w = Quaternion.Concatenate(mesh.RestPose[j].Rotation, parent < 0 ? rootRotation : parentWorld);
            if (j != hand && IsDescendant(parents, j, hand) && !mesh.JointNames[j].Contains("Thumb", StringComparison.Ordinal))
            {
                w = Quaternion.Concatenate(w, turn);
                pose[j].Rotation = Quaternion.Normalize(Quaternion.Concatenate(w, Quaternion.Inverse(parentWorld)));
            }
            curled[j] = w;
        }
        return true;
    }

    // A clip's moment on the upper body (the game's CharacterRig upper-body mask: Spine 0.3,
    // Spine1 0.6, Spine2 and everything under it 1), "<clip>@<frame>|<marker>|end". Not additive:
    // the clip's pose blended in (the scout's carry, the throw's first frame, over his idle);
    // additive: the clip's change from its first frame added (HitReact.AddLayer: the
    // guard's shield at the raise's guard marker over his idle).
    private static void Layer(SkinnedMesh mesh, string spec, JointPose[] pose, bool additive)
    {
        var at = spec.IndexOf('@');
        var clipName = at < 0 ? spec : spec[..at];
        var index = mesh.FindClipIndex(clipName);
        if (index < 0) throw new InvalidOperationException($"'{mesh.Name}' has no clip '{clipName}' ({string.Join(", ", mesh.Clips.Select(c => c.Name))})");
        var clip = mesh.Clips[index];
        var moment = at < 0 ? "0" : spec[(at + 1)..];
        float time;
        if (moment.Equals("end", StringComparison.OrdinalIgnoreCase)) time = clip.Duration;
        else if (float.TryParse(moment, NumberStyles.Float, CultureInfo.InvariantCulture, out var frame)) time = frame / clip.SampleRate;
        else if ((time = clip.FindMarker(moment)) < 0f) throw new InvalidOperationException($"clip '{clipName}' has no marker '{moment}'");
        time = Math.Clamp(time, 0f, clip.Duration);

        var parents = mesh.Parents;
        var weights = new float[pose.Length];
        int Joint(string n) => Find(mesh, n);
        PoseLayers3D.SetLayerWeight(parents, weights, Joint("Spine"), 0.3f);
        PoseLayers3D.SetLayerWeight(parents, weights, Joint("Spine1"), 0.6f);
        PoseLayers3D.SetLayerWeight(parents, weights, Joint("Spine2"), 1f);
        var sample = new JointPose[pose.Length];
        Array.Copy(pose, sample, pose.Length);
        clip.Sample(time, loop: false, sample);
        if (!additive)
        {
            PoseLayers3D.BlendMasked(pose, sample, weights);
            return;
        }
        var reference = clip.GetFrame(0);
        var count = Math.Min(pose.Length, clip.JointCount);
        for (var j = 0; j < count; j++)
        {
            var amount = weights[j];
            if (amount <= 0f) continue;
            var rotation = Quaternion.Inverse(reference[j].Rotation) * sample[j].Rotation;
            pose[j].Translation += (sample[j].Translation - reference[j].Translation) * amount;
            pose[j].Rotation = Quaternion.Normalize(pose[j].Rotation * Quaternion.Slerp(Quaternion.Identity, rotation, amount));
        }
    }

    private static bool IsDescendant(int[] parents, int j, int of)
    {
        for (var p = parents[j]; p >= 0; p = parents[p])
            if (p == of) return true;
        return false;
    }

    // A joint by its name, or by the part after a `prefix:` (mixamorig:RightHand).
    private static int Find(SkinnedMesh mesh, string name)
    {
        for (var j = 0; j < mesh.JointCount; j++)
        {
            var n = mesh.JointNames[j];
            if (n == name || (n.Length > name.Length && n.EndsWith(name, StringComparison.Ordinal) && n[^(name.Length + 1)] == ':'))
                return j;
        }
        return -1;
    }

    private static MeshVertex3D[] Skin(SkinnedVertex3D[] source, Matrix4x4[] skin)
    {
        var vertices = new MeshVertex3D[source.Length];
        for (var i = 0; i < source.Length; i++)
        {
            ref readonly var v = ref source[i];
            var position = Vector3.Zero;
            var normal = Vector3.Zero;
            var total = 0f;
            for (var k = 0; k < 4; k++)
            {
                var w = v.Weights[k];
                if (w <= 0) continue;
                ref readonly var m = ref skin[v.GetJoint(k)];
                position += Vector3.Transform(v.Position, m) * w;
                normal += Vector3.TransformNormal(v.Normal, m) * w;
                total += w;
            }
            if (total <= 0) { position = v.Position; normal = v.Normal; }
            else if (MathF.Abs(total - 1f) > 1e-3f) position /= total;
            normal = normal.LengthSquared() > 1e-12f ? Vector3.Normalize(normal) : Vector3.UnitY;
            vertices[i] = new MeshVertex3D(position, normal, Vector4.Zero, v.TexCoord0, v.Color0);
        }
        return vertices;
    }

    private static MeshVertex3D[] Transform(MeshVertex3D[] source, in Matrix4x4 m)
    {
        Matrix4x4.Invert(m, out var inverse);
        var normals = Matrix4x4.Transpose(inverse);
        var vertices = new MeshVertex3D[source.Length];
        for (var i = 0; i < source.Length; i++)
            vertices[i] = MeshPropPreview.With(source[i], Vector3.Transform(source[i].Position, m), Vector3.TransformNormal(source[i].Normal, normals));
        return vertices;
    }

    // ---- the render ----

    // The level that lights a picture: its env=, else the project's [mesh] picture_level, else none.
    internal static string LightingLevel(Request r, EditorConfig? config) =>
        r.Environment.Length > 0 ? r.Environment : config?.PictureLevel ?? "";

    internal static LevelEnvironment ReadEnvironment(string level)
    {
        if (level.Length == 0) return LevelEnvironment.Defaults;
        var path = Path.IsPathRooted(level) ? level : null;
        if (path == null)
        {
            var document = Project.Documents.FirstOrDefault(d => d.Name.Equals(level, StringComparison.OrdinalIgnoreCase) && d.Path.EndsWith(".level", StringComparison.OrdinalIgnoreCase));
            path = document?.Path;
        }
        if (path == null || !File.Exists(path)) throw new InvalidOperationException($"no level '{level}' to light it (env=, or editor.cfg [mesh] picture_level)");
        return LevelAssembly.Environment(LevelFile.Load(path));
    }

    private static void Render(Shader shader, Request r)
    {
        var parts = Build(r);
        Vector3 min = new(float.MaxValue), max = new(float.MinValue);
        foreach (var (vertices, indices, _) in parts)
        {
            MeshThumbnail.Bounds(vertices, indices, out var lo, out var hi);
            if (indices.Length == 0) continue;
            (min, max) = (Vector3.Min(min, lo), Vector3.Max(max, hi));
        }
        if (min.X > max.X) throw new InvalidOperationException("nothing to draw");

        // The camera: azimuth about +Y from the model's front (+Z), pitch up; the box fits the view.
        const float rad = MathF.PI / 180f;
        var yaw = (r.Yaw + ImportYaw(r.Mesh)) * rad;
        var pitch = r.Pitch * rad;
        var toEye = new Vector3(MathF.Cos(pitch) * MathF.Sin(yaw), MathF.Sin(pitch), MathF.Cos(pitch) * MathF.Cos(yaw));
        var worldUp = MathF.Abs(toEye.Y) > 0.99f ? -Vector3.UnitZ : Vector3.UnitY;
        var right = Vector3.Normalize(Vector3.Cross(worldUp, toEye));
        var up = Vector3.Cross(toEye, right);
        var target = (min + max) * 0.5f;
        var fov = r.FieldOfView * rad;
        var tan = MathF.Tan(fov * 0.5f) / 1.04f;
        var distance = 0f;
        for (var i = 0; i < 8; i++)
        {
            var corner = new Vector3((i & 1) == 0 ? min.X : max.X, (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z) - target;
            var z = Vector3.Dot(corner, toEye);
            distance = MathF.Max(distance, z + MathF.Abs(Vector3.Dot(corner, right)) / tan);
            distance = MathF.Max(distance, z + MathF.Abs(Vector3.Dot(corner, up)) / tan);
        }
        var radius = MathF.Max((max - min).Length() * 0.5f, 0.01f);
        var eye = target + toEye * distance;
        var near = MathF.Max(distance - radius * 1.1f, radius * 0.01f);
        var far = distance + radius * 1.1f;
        var view = Matrix4x4.CreateLookAt(eye, target, up);
        var projection = global::NoZ.Graphics3D.Perspective(fov, 1f, near, far);
        var viewProjection = view * projection;

        // The level's light, its sun turned to come from sun= as seen from the camera.
        var environment = ReadEnvironment(LightingLevel(r, EditorApplication.Config));
        environment.Enabled = true;
        var sunYaw = r.Sun.X * rad;
        var sunPitch = r.Sun.Y * rad;
        var toSun = Vector3.Normalize(toEye * MathF.Cos(sunPitch) * MathF.Cos(sunYaw) - right * MathF.Cos(sunPitch) * MathF.Sin(sunYaw) + Vector3.UnitY * MathF.Sin(sunPitch));
        environment.SunDirection = -toSun;
        var enabled = Environment3D.Enabled;
        Environment3DConstants constants;
        try
        {
            Environment3D.Enabled = true;
            Environment3D.Build(environment, view, projection, eye, 0f, out constants);
        }
        finally
        {
            Environment3D.Enabled = enabled;
        }
        constants.Clusters.W = 0f;
        constants.Ssao.X = 0f;
        constants.Shadow = Vector4.Zero;

        var size = r.Size * Supersample;
        var target2 = RenderTexture.Create(size, size, sampleCount: Samples, format: TextureFormat.RGBA8, name: "MeshPicture", depth: true);
        var passStarted = false;
        var meshes = new List<Mesh>();
        try
        {
            Graphics.BeginPass(target2, Color.Transparent);
            passStarted = true;
            Graphics.SetTransform(Matrix3x2.Identity);
            Graphics.SetShader(shader);
            Graphics.SetBlendMode(BlendMode.None);
            Graphics.SetLayer(EditorLayer.Document);
            Graphics.OverrideUniform(Environment3D.UniformName, constants);
            var parameters = new Lit3DParams
            {
                NormalToWorld = Matrix4x4.Identity,
                Model = Matrix4x4.Identity,
                LightDirection = new Vector4(0f, -1f, 0f, 0f),
                LightColor = new Vector4(0f, 0f, 0f, r.Rim),
            };
            foreach (var (vertices, indices, texture) in parts)
            {
                if (indices.Length == 0) continue;
                var mesh = Mesh.Create($"picture_{meshes.Count}", vertices, indices, [], texture);
                meshes.Add(mesh);
                if (mesh.RenderMesh.Handle == nuint.Zero) continue;
                MeshPreviewRenderer.BindMaterialTextures(texture);
                global::NoZ.Graphics3D.SetTransform(Matrix4x4.Identity, viewProjection);
                Graphics.SetDrawParameters(parameters);
                Graphics.SetMesh(mesh.RenderMesh);
                Graphics.DrawElements(mesh.Indices.Length);
            }
            Graphics.EndPass();
            passStarted = false;
        }
        catch
        {
            if (passStarted && Graphics.IsRenderTexturePassActive) Graphics.EndPass();
            foreach (var mesh in meshes) MeshPreviewRenderer.Retire(mesh);
            target2.Dispose();
            throw;
        }
        foreach (var mesh in meshes) MeshPreviewRenderer.Retire(mesh);

        _reading.Add((r, target2, size, Graphics.ReadRenderTextureAsync(target2)));
    }

    private static readonly List<(Request Request, RenderTexture Target, int Size, Task<byte[]> Pixels)> _reading = [];

    // Main thread: the readbacks that have their pixels.
    private static void Finish()
    {
        for (var i = _reading.Count - 1; i >= 0; i--)
        {
            var (r, target, size, task) = _reading[i];
            if (!task.IsCompleted) continue;
            _reading.RemoveAt(i);
            MeshPreviewRenderer.Retire(target);
            try
            {
                if (!task.IsCompletedSuccessfully) { r.Done.TrySetResult($"picture {r.Mesh}: {task.Exception?.InnerException?.Message ?? "readback cancelled"}"); continue; }
                var path = Path.IsPathRooted(r.Out) ? r.Out : Path.Combine(Project.Path, r.Out);
                Write(task.Result, size, path, r.Crop);
                Log.Info($"picture: {r.Mesh} -> {path}");
                r.Done.TrySetResult(null);
            }
            catch (Exception e) { r.Done.TrySetResult($"picture {r.Mesh}: {e.Message}"); }
        }
    }

    // The readback (RGBA, the MSAA resolve: colour times coverage over a clear of zero, so
    // premultiplied) halved by averaging, then straight alpha (no light or dark fringe), cropped to
    // what was drawn with a margin.
    internal static void Write(byte[] pixels, int size, string path, bool crop)
    {
        var n = size / Supersample;
        var image = new float[n * n * 4];
        for (var y = 0; y < n; y++)
            for (var x = 0; x < n; x++)
            {
                var o = (y * n + x) * 4;
                for (var sy = 0; sy < Supersample; sy++)
                    for (var sx = 0; sx < Supersample; sx++)
                    {
                        var s = ((y * Supersample + sy) * size + x * Supersample + sx) * 4;
                        for (var c = 0; c < 4; c++) image[o + c] += pixels[s + c];
                    }
                for (var c = 0; c < 4; c++) image[o + c] /= Supersample * Supersample;
            }
        int x0 = n, y0 = n, x1 = -1, y1 = -1;
        for (var y = 0; y < n; y++)
            for (var x = 0; x < n; x++)
                if (image[(y * n + x) * 4 + 3] >= 2f)
                {
                    x0 = Math.Min(x0, x); x1 = Math.Max(x1, x);
                    y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
                }
        if (x1 < 0 || !crop) (x0, y0, x1, y1) = (0, 0, n - 1, n - 1);
        else
        {
            var margin = Math.Max(4, (int)(Math.Max(x1 - x0, y1 - y0) * 0.03f));
            (x0, y0, x1, y1) = (Math.Max(0, x0 - margin), Math.Max(0, y0 - margin), Math.Min(n - 1, x1 + margin), Math.Min(n - 1, y1 + margin));
        }
        var w = x1 - x0 + 1;
        var h = y1 - y0 + 1;
        using var output = new Image<Rgba32>(w, h);
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var o = ((y + y0) * n + x + x0) * 4;
                var a = image[o + 3];
                if (a < 0.5f) { output[x, y] = new Rgba32(0, 0, 0, 0); continue; }
                var k = 255f / a;
                output[x, y] = new Rgba32(
                    (byte)Math.Clamp(MathF.Round(image[o] * k), 0f, 255f),
                    (byte)Math.Clamp(MathF.Round(image[o + 1] * k), 0f, 255f),
                    (byte)Math.Clamp(MathF.Round(image[o + 2] * k), 0f, 255f),
                    (byte)Math.Clamp(MathF.Round(a), 0f, 255f));
            }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        output.SaveAsPng(path);
    }
}
