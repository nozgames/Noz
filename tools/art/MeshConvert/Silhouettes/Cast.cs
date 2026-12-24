//
//  Who stands in a silhouette table (Silhouettes.cs) and how each is posed: as the game draws it,
//  from its own files, at the size it is drawn at.
//
//    who      a list: one of art.cfg's characters by its id or name, `player` for the one marked so,
//             or a file that isn't in the game yet (a .mesh, a picture of its front), alone or in
//             one's place (`guard=<file>`), `@<m>` after a file its height. art.cfg names whole
//             lists too ([silhouettes] line_up <name>), drawn from small to large.
//    size     the character's height times its scale over its body's height; without a height, and a
//             file of no character's body, as built.
//    pose     its own `idle` at frame 0, and its `run` (without one its `walk`) at the frame its feet
//             are furthest apart; what the game adds on top is added here too: the kit's props, the
//             weapon the game's own code puts in a fist (`weapon`), the fists closed on it, a clip
//             held on the upper body ([silhouettes] raised: a shield up), a gun at the shoulder with
//             both hands on it as the first-person arms have them (`aims`).
//

using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using MeshConvert.AutoRig;
using MeshConvert.Hands;
using MeshConvert.Rig;
using NoZ;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace MeshConvert.Silhouettes;

// One of the list, posed: its surface as triangles (three points each) in metres, its hips over
// x 0, z 0, the floor at y 0; or its front from a picture.
public sealed class CastFigure
{
    public string Id = "";                      // the character's id, or the file's name
    public string Label = "";
    public string Path = "";
    public float Height;                        // m, its model at rest: the character's, or the body as built
    public float Stands;                        // m, as it is met: the top of its body in its idle, without its arms and what it holds
    public float Top;                           // m, the same with its arms
    public bool Swapped;                        // a file in a character's place, or on its own
    public Dictionary<string, Vector3[]> Surface = [];      // by pose
    public Dictionary<string, string> Clip = [];            // by pose: clip and frame
    public SortedSet<string> Files = new(StringComparer.OrdinalIgnoreCase);     // everything its shape was made from
    public bool[]? Picture;                     // the front's figure, row 0 at the top...
    public int PictureW, PictureH;              // ...cut to it: PictureH px are Height
}

public static class Cast
{
    public static readonly string[] Poses = ["idle", "run"];
    public const string Player = "player";

    // A list art.cfg names: [silhouettes] line_up <name> = a, b, c.
    public static List<string> LineUp(string name) =>
        [.. Project.Current.Need("silhouettes", $"line_up {name}", $"--line-up {name}").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

    // `name`, `name=<file>[@<m>]` or `<file>[@<m>]`; swaps: more `name=<file>[@<m>]` for names of the list.
    public static List<CastFigure> Load(IReadOnlyList<string> list, IReadOnlyList<string> swaps)
    {
        var put = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var swap in swaps)
        {
            var at = swap.IndexOf('=');
            if (at <= 0) throw new ArgumentException($"--swap {swap}: name=<file>[@<height in m>]");
            put[Named(swap[..at]).Id] = swap[(at + 1)..];
        }
        var asked = new List<(string Id, string Label, string? File)>();
        foreach (var one in list)
        {
            var at = one.IndexOf('=');
            if (at > 0) { var (id, label) = Named(one[..at]); asked.Add((id, label, one[(at + 1)..])); }
            else if (IsFile(one)) asked.Add((System.IO.Path.GetFileNameWithoutExtension(Split(one).File), System.IO.Path.GetFileNameWithoutExtension(Split(one).File), one));
            else { var (id, label) = Named(one); asked.Add((id, label, put.Remove(id, out var file) ? file : null)); }
        }
        if (put.Count > 0) throw new ArgumentException($"--swap {put.Keys.First()}: not in the list");
        if (asked.GroupBy(a => a.Id).FirstOrDefault(g => g.Count() > 1) is { } twice) throw new ArgumentException($"{twice.Key} is in the list twice");
        return [.. asked.Select(a => One(a.Id, a.Label, a.File))];
    }

    private static bool IsFile(string text) => Split(text).File is var f && (f.EndsWith(".mesh", StringComparison.OrdinalIgnoreCase) || IsPicture(f));
    private static bool IsPicture(string file) => System.IO.Path.GetExtension(file).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp";

    private static (string File, float? Height) Split(string text)
    {
        var at = text.LastIndexOf('@');
        return at > 0 && float.TryParse(text[(at + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out var h) && h > 0 ? (text[..at], h) : (text, null);
    }

    private static (string Id, string Label) Named(string name)
    {
        var all = Project.Current.Characters;
        static string Bare(string t) => new([.. t.ToLowerInvariant().Where(char.IsLetterOrDigit)]);
        var asked = Bare(name);
        var one = all.Find(c => c.Id.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? (name.Equals(Player, StringComparison.OrdinalIgnoreCase) ? all.Find(c => c.Player) : null) ??
                  all.Find(c => Bare(c.Short) == asked || Bare(c.Name) == asked);
        return one != null ? (one.Id, one.Name)
            : throw new ArgumentException($"{name}: no character of that name ({(all.Count == 0 ? $"no [character <id>] in {Project.FileName}" : string.Join(", ", all.Select(c => c.Player ? Player : c.Short)))}; or a .mesh or a picture: name=<file>)");
    }

    private static CastFigure One(string id, string label, string? swap)
    {
        var (file, height) = swap != null ? Split(swap) : ("", null);
        var row = Project.Current.ById(id);
        var figure = new CastFigure { Id = id, Label = label, Swapped = swap != null };
        var path = swap != null ? System.IO.Path.GetFullPath(file) : Project.Current.At(row!.Model);
        if (!File.Exists(path)) throw new ArgumentException($"{label}: no {path}");
        figure.Path = path;
        Read(figure, path);
        if (IsPicture(path))
        {
            figure.Height = height ?? (row is { Height: > 0 } ? row.DrawnHeight : throw new ArgumentException($"{file}: how tall is it? <file>@<height in m>"));
            figure.Stands = figure.Top = figure.Height;
            FromPicture(figure);
            return figure;
        }
        var body = Garment.Worn.Read(path)?.BodyPath;
        var raw = RigFile.Read(body ?? path);      // a kit's own file holds no surface
        // A file of no character is drawn at the size of the first one with a kit on its body.
        if (row == null && body != null)
            row = Project.Current.Characters.Find(c => c.Height > 0 && File.Exists(Project.Current.At(c.Model)) && Garment.Worn.Read(Project.Current.At(c.Model))?.BodyPath is { } other && Same(body, other));
        float Tall(float built) => height ?? (row is { Height: > 0 } ? row.DrawnHeight : built * (row?.Scale ?? 1));
        if (body == null && !raw.HasBones)
        {
            // Nothing to pose: as it stands in the file.
            var tall = raw.Vertices.Max(v => v.Y) - raw.Vertices.Min(v => v.Y);
            figure.Height = Tall(tall);
            var still = Triangles(raw, [.. raw.Vertices], figure.Height / tall, Vector3.Zero);
            figure.Stands = figure.Top = raw.Vertices.Max(v => v.Y) * figure.Height / tall;
            foreach (var pose in Poses) { figure.Surface[pose] = still; figure.Clip[pose] = "as it stands"; }
            return figure;
        }
        var bare = Rigged.Load(path);
        var built = raw.Vertices.Max(v => v.Y) - raw.Vertices.Min(v => v.Y);
        figure.Height = Tall(built);
        Pose(figure, bare, figure.Height / built);
        return figure;
    }

    // A file of his, and what a .mesh names in turn: a kit's body, its items and its props.
    private static void Read(CastFigure figure, string path)
    {
        path = System.IO.Path.GetFullPath(path);
        if (!File.Exists(path) || !figure.Files.Add(path) || !path.EndsWith(".mesh", StringComparison.OrdinalIgnoreCase)) return;
        foreach (Match m in MeshNamed.Matches(File.ReadAllText(path))) Read(figure, System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path)!, m.Groups[1].Value));
    }

    private static readonly Regex MeshNamed = new("\"([^\"]+\\.mesh)\"", RegexOptions.Compiled);

    private static void Read(CastFigure figure, ClipFile clip)
    {
        figure.Files.Add(System.IO.Path.GetFullPath(clip.Path));
        foreach (var file in new[] { clip.Layer, clip.Under?.Path, clip.Under?.Layer }) if (file != null) figure.Files.Add(System.IO.Path.GetFullPath(file));
    }

    private static bool Same(string a, string b) => string.Equals(System.IO.Path.GetFullPath(a), System.IO.Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    // ------------------------------------------------------------------ posing

    private static void Pose(CastFigure figure, Rigged bare, float scale)
    {
        var project = Project.Current;
        var character = project.ById(figure.Id);
        var props = Held.Of(figure.Path, bare);
        if ((project.Of(figure.Path) ?? character) is { } staged) props.RemoveAll(p => staged.Staged.Contains(p.Name));     // not drawn as he is mostly met
        if (character?.Weapon is { } weapon && bare.Find(weapon.Bone) is var hand and >= 0 && Fist(bare, bare.Short[hand].StartsWith("Left", StringComparison.OrdinalIgnoreCase) ? "Left" : "Right") is { } fist)
            props.Add(new HeldProp { Name = "weapon", Path = project.At(weapon.Mesh), Bone = weapon.Bone, Joint = hand, Local = Matrix4x4.CreateTranslation(weapon.Offset) * fist, Hand = true });
        foreach (var prop in props) figure.Files.Add(System.IO.Path.GetFullPath(prop.Path));
        // The gun is placed by the shoulder and the hands follow: a prop of the hips, moved each pose.
        HeldProp? gun = null;
        if (character?.Aims is { Length: > 0 } aims && !figure.Swapped)
        {
            var arms = project.Arms($"{figure.Label} aims {aims}");
            var file = Arms.ArmsScene.GunFile(arms, aims);
            foreach (var used in new[] { file, arms, Arms.ArmsScene.ClipFile(arms, $"{aims}_idle") }) figure.Files.Add(used);
            props.Add(gun = new HeldProp { Name = aims, Path = file, Joint = 0, Bone = bare.Short[0], Local = Matrix4x4.Identity });
        }
        var rig = Held.With(bare, props);
        var kit = System.IO.Path.GetFileNameWithoutExtension(figure.Path);
        var closed = HandCheck.Fist(rig);
        var listed = MeshClip.Of(rig.Path);
        if (listed.Count == 0 && Garment.Worn.Read(rig.Path)?.BodyPath is { } body) listed = MeshClip.Of(body);
        var raised = project.Words("silhouettes", "raised");        // <clip> <marker>
        var guard = raised.Length == 2 ? listed.Find(c => c.Name == raised[0]) : null;
        foreach (var pose in Poses)
        {
            var clip = listed.Find(c => c.Name == pose) ?? (pose == "run" ? listed.Find(c => c.Name == "walk") : null);
            if (clip == null || !File.Exists(clip.Path)) continue;
            var played = clip.Played(listed);
            Read(figure, played);
            if (guard != null) Read(figure, guard.Played(listed));
            var game = new GameClip(rig.Bones, played.Path, played.Layer, under: played.Under);
            var frame = pose == "idle" ? 0 : Stride(rig, game);
            var local = new JointPose[rig.Bones.Count];
            game.Local(frame, local);
            if (guard != null) Add(rig, local, guard.Played(listed), raised[1]);
            foreach (var side in new[] { "Left", "Right" })
                if (props.Exists(p => p.Hand && p != gun && rig.Short[p.Joint].StartsWith(side, StringComparison.Ordinal))) Close(rig, local, closed, side);
            var world = Worlds(rig, local);
            if (gun != null) world = Shoulder(project.Arms(figure.Label), rig, local, world, gun);
            var move = new Matrix4x4[world.Length];
            for (var j = 0; j < move.Length; j++) move[j] = Matrix4x4.Invert(rig.Bones[j].Model, out var inverse) ? inverse * world[j] : Matrix4x4.Identity;
            var skin = PoseTest.Skin(rig, move, false).P;
            var points = new Vector3[rig.File.Vertices.Count];
            for (var v = 0; v < points.Length; v++) points[v] = skin[rig.Mesh.Weld[v]];
            if (gun != null)
                for (var v = gun.Start; v < gun.Start + gun.Count; v++) points[v] = Vector3.Transform(Vector3.Transform(rig.File.Vertices[v], Inverse(rig.Bones[0].Model)), gun.Local);
            var markers = ClipSource.ReadMarkers(played.Path);
            var gone = Held.ThrownBy(kit) is { } thrown && Held.Away(kit, clip.Name, markers, frame, RigMath.ReadAnim(played.Path).End) ? props.FindAll(p => p.Name == thrown) : [];
            var hips = world[0].Translation;
            if (figure.Stands == 0)
            {
                var arms = new bool[rig.Bones.Count];
                for (var j = 0; j < arms.Length; j++) arms[j] = rig.Short[j] is "LeftArm" or "RightArm" || rig.Bones[j].ParentIndex is var p and >= 0 && arms[p];
                for (var v = 0; v < bare.File.Vertices.Count; v++)
                {
                    figure.Top = MathF.Max(figure.Top, points[v].Y * scale);
                    if (rig.Dominant(rig.Mesh.Weld[v]) is var bone && (bone < 0 || !arms[bone])) figure.Stands = MathF.Max(figure.Stands, points[v].Y * scale);
                }
            }
            figure.Surface[pose] = Triangles(rig.File, points, scale, new Vector3(hips.X, 0, hips.Z), face => gone.Exists(p => face >= p.Start && face < p.Start + p.Count));
            figure.Clip[pose] = $"{clip.Name}@{frame}";
        }
        if (figure.Surface.Count == 0) throw new ArgumentException($"{figure.Label}: {System.IO.Path.GetFileName(figure.Path)} lists no idle and no run or walk");
    }

    private static Matrix4x4 Inverse(Matrix4x4 m) => Matrix4x4.Invert(m, out var inverse) ? inverse : Matrix4x4.Identity;

    private static Matrix4x4[] Worlds(Rigged rig, JointPose[] local)
    {
        var world = new Matrix4x4[local.Length];
        for (var j = 0; j < world.Length; j++) world[j] = rig.Bones[j].ParentIndex is var p and >= 0 ? local[j].ToMatrix() * world[p] : local[j].ToMatrix();
        return world;
    }

    // The frame of a loop with the feet furthest apart along the floor: every rig's stride at its widest.
    private static int Stride(Rigged rig, GameClip clip)
    {
        int left = rig.Find("LeftFoot"), right = rig.Find("RightFoot");
        if (left < 0 || right < 0) (left, right) = (Array.FindIndex(rig.Short, s => s.Contains("paw", StringComparison.OrdinalIgnoreCase)), Array.FindLastIndex(rig.Short, s => s.Contains("paw", StringComparison.OrdinalIgnoreCase)));
        if (left < 0 || right < 0) return 0;
        var last = RigMath.ReadAnim(clip.Path).End;
        var (best, at) = (-1f, 0);
        for (var f = 0; f <= last; f++)
        {
            var world = clip.World(f);
            var apart = world[left].Translation - world[right].Translation;
            apart.Y = 0;
            if (apart.Length() is var d && d > best + 1e-4f) (best, at) = (d, f);
        }
        return at;
    }

    // What a clip differs from its first frame at a marker, added on the upper body.
    private static void Add(Rigged rig, JointPose[] pose, ClipFile clip, string marker)
    {
        var game = new GameClip(rig.Bones, clip.Path, clip.Layer, under: clip.Under);
        var markers = ClipSource.ReadMarkers(clip.Path);
        var frame = markers.Exists(m => m.Name == marker) ? markers.Find(m => m.Name == marker).Frame : RigMath.ReadAnim(clip.Path).End;
        var (first, at) = (new JointPose[pose.Length], new JointPose[pose.Length]);
        game.Local(0, first);
        game.Local(frame, at);
        var weights = new float[pose.Length];
        var parents = rig.Bones.Select(b => b.ParentIndex).ToArray();
        foreach (var (name, weight) in new[] { ("Spine", 0.3f), ("Spine1", 0.6f), ("Spine2", 1f) })
            if (rig.Find(name) is var j and >= 0) PoseLayers3D.SetLayerWeight(parents, weights, j, weight);
        for (var j = 0; j < pose.Length; j++)
        {
            if (weights[j] <= 0) continue;
            var turn = Quaternion.Slerp(Quaternion.Identity, Quaternion.Inverse(first[j].Rotation) * at[j].Rotation, weights[j]);
            pose[j].Translation += (at[j].Translation - first[j].Translation) * weights[j];
            pose[j].Rotation = Quaternion.Normalize(pose[j].Rotation * turn);
        }
    }

    // A hand's fingers in the game's fist (HandCheck.Fist, the thumb left to the clip).
    private static void Close(Rigged rig, JointPose[] pose, Matrix4x4[] closed, string side)
    {
        for (var j = 0; j < pose.Length; j++)
            if (rig.Short[j].StartsWith(side + "Hand", StringComparison.Ordinal) && rig.Short[j].Length > side.Length + 4 && !rig.Short[j].Contains("Thumb", StringComparison.Ordinal) && rig.Bones[j].ParentIndex is var p and >= 0)
                pose[j].Rotation = PoseLayers3D.RotationOf(closed[j] * Inverse(closed[p]));
    }

    // The fist's frame on its hand's joint.
    private static Matrix4x4? Fist(Rigged rig, string side)
    {
        int hand = rig.Find(side + "Hand"), index = rig.Find(side + "HandIndex1"), middle = rig.Find(side + "HandMiddle1"), pinky = rig.Find(side + "HandPinky1"), thumb = rig.Find(side + "HandThumb2");
        if (hand < 0 || index < 0 || middle < 0 || pinky < 0 || thumb < 0) return null;
        Vector3 At(int j) => rig.Bones[j].Model.Translation;
        var up = Vector3.Normalize(At(index) - At(pinky));
        var knuckles = At(middle) - At(hand);
        knuckles = Vector3.Normalize(knuckles - up * Vector3.Dot(knuckles, up));
        var x = Vector3.Cross(up, -knuckles);
        var palm = Vector3.Dot(At(thumb) - At(hand), x) >= 0 ? x : -x;
        var origin = (At(index) + At(pinky)) * 0.5f + palm * 0.035f - knuckles * 0.025f;
        return new Matrix4x4(x.X, x.Y, x.Z, 0, up.X, up.Y, up.Z, 0, -knuckles.X, -knuckles.Y, -knuckles.Z, 0, origin.X, origin.Y, origin.Z, 1) * Inverse(rig.Bones[hand].Model);
    }

    // The gun at the right shoulder, level and straight ahead, the chest turned behind it and both
    // hands where the first-person arms hold it (the file faces +z). gun.Local: the gun's own frame
    // in the model's.
    private static Matrix4x4[] Shoulder(string armsFile, Rigged rig, JointPose[] pose, Matrix4x4[] world, HeldProp gun)
    {
        const float blade = -28, share = 0.25f, degrees = MathF.PI / 180;       // the chest's turn, how much of it the spine's lower joints take
        var arms = Rigged.Load(armsFile);
        var listed = MeshClip.Of(arms.Path);
        var hold = listed.Find(c => c.Name == $"{gun.Name}_idle") ?? throw new InvalidDataException($"{armsFile}: no {gun.Name}_idle");
        var played = hold.Played(listed);
        var held = new GameClip(arms.Bones, played.Path, played.Layer, under: played.Under).World(0);
        var toGun = Inverse(held[arms.Need("weapon")]);
        Matrix4x4 right = held[arms.Need("RightHand")] * toGun, left = held[arms.Need("LeftHand")] * toGun;
        var stock = Vector3.Transform(held[arms.Need("RightArm")].Translation, toGun) + new Vector3(0, 0.035f, -0.02f);
        var ahead = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI);

        int spine = rig.Need("Spine"), spine1 = rig.Need("Spine1"), spine2 = rig.Need("Spine2"), head = rig.Need("Head");
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, blade * share * degrees);
        var chest = Quaternion.CreateFromAxisAngle(Vector3.UnitY, blade * degrees);
        int shoulderL = rig.Need("LeftShoulder"), shoulderR = rig.Need("RightShoulder"), armL = rig.Need("LeftArm"), armR = rig.Need("RightArm");
        for (var j = 0; j < pose.Length; j++)
        {
            var parent = rig.Bones[j].ParentIndex >= 0 ? world[rig.Bones[j].ParentIndex] : Matrix4x4.Identity;
            void Face(Quaternion model) => pose[j].Rotation = Quaternion.Normalize(Quaternion.Concatenate(model, Quaternion.Inverse(PoseLayers3D.RotationOf(parent))));
            if (j == spine || j == spine1) Face(Quaternion.Concatenate(PoseLayers3D.RotationOf(pose[j].ToMatrix() * parent), turn));
            else if (j == spine2) Face(Quaternion.Concatenate(PoseLayers3D.RotationOf(rig.Bones[j].Model), chest));
            else if (j == head) Face(PoseLayers3D.RotationOf(rig.Bones[j].Model));
            world[j] = pose[j].ToMatrix() * parent;
        }
        var at = world[armR].Translation;
        var weapon = Matrix4x4.CreateFromQuaternion(ahead);
        weapon.Translation = at - Vector3.Transform(stock, ahead);
        void Reach(int shoulder, int arm, string side, Matrix4x4 hand, Vector3 pole)
        {
            var to = hand * weapon;
            PoseLayers3D.SolveTwoBone(pose, world, world[shoulder], arm, rig.Need(side + "ForeArm"), rig.Need(side + "Hand"), to.Translation, world[arm].Translation + Vector3.Transform(pole, ahead), PoseLayers3D.RotationOf(to), true, 1);
        }
        Reach(shoulderL, armL, "Left", left, new Vector3(-0.5f, -1, -0.3f));
        Reach(shoulderR, armR, "Right", right, new Vector3(0.9f, -1, 0.35f));
        // The fingers as the arms hold them.
        var fingers = held.Select((m, j) => arms.Bones[j].ParentIndex is var p and >= 0 ? PoseLayers3D.RotationOf(m * Inverse(held[p])) : Quaternion.Identity).ToArray();
        for (var j = 0; j < pose.Length; j++)
            if (rig.Short[j].Contains("Hand", StringComparison.Ordinal) && !rig.Short[j].EndsWith("Hand", StringComparison.Ordinal) && arms.Find(rig.Short[j]) is var k and >= 0) pose[j].Rotation = fingers[k];
        gun.Local = weapon;
        return Worlds(rig, pose);
    }

    private static Vector3[] Triangles(RigFile file, Vector3[] points, float scale, Vector3 middle, Func<int, bool>? gone = null)
    {
        var list = new List<Vector3>();
        foreach (var face in file.Faces)
        {
            if (gone != null && gone(face[0])) continue;
            for (var k = 2; k < face.Length; k++)
            {
                list.Add((points[face[0]] - middle) * scale);
                list.Add((points[face[k - 1]] - middle) * scale);
                list.Add((points[face[k]] - middle) * scale);
            }
        }
        return [.. list];
    }

    // ------------------------------------------------------------------ a picture

    // What isn't the background: by its alpha when it has any, else what differs from the corners' colour.
    private static void FromPicture(CastFigure figure)
    {
        using var image = Image.Load<Rgba32>(figure.Path);
        int w = image.Width, h = image.Height;
        var pixels = new Rgba32[w * h];
        image.CopyPixelDataTo(pixels);
        var clear = pixels.Any(p => p.A < 128);
        var corners = new[] { pixels[0], pixels[w - 1], pixels[(h - 1) * w], pixels[h * w - 1] };
        bool On(Rgba32 p) => clear ? p.A >= 128 : corners.All(c => Math.Abs(p.R - c.R) + Math.Abs(p.G - c.G) + Math.Abs(p.B - c.B) > 60);
        int x0 = w, x1 = -1, y0 = h, y1 = -1;
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                if (On(pixels[y * w + x])) (x0, x1, y0, y1) = (Math.Min(x0, x), Math.Max(x1, x), Math.Min(y0, y), Math.Max(y1, y));
        if (x1 < 0) throw new ArgumentException($"{figure.Path}: no figure found (a figure on one plain colour, or on nothing)");
        (figure.PictureW, figure.PictureH) = (x1 - x0 + 1, y1 - y0 + 1);
        figure.Picture = new bool[figure.PictureW * figure.PictureH];
        for (var y = y0; y <= y1; y++)
            for (var x = x0; x <= x1; x++) figure.Picture[(y - y0) * figure.PictureW + x - x0] = On(pixels[y * w + x]);
    }
}
