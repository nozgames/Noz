//
//  `arms key`: first-person clips written as what the hands do (README "First-person arms", "Keying
//  a clip"). A recipe (KDL) names places a hand takes hold and, per clip, a few tracks over time:
//  the gun's own motion, each hand from place to place, the gun's parts, impacts. Every frame is
//  solved from them: hands on their places (a place on a moving part moves with it), fingers closed
//  on the gun, the arms behind the hands (ArmsSolve), and baked to an .anim.
//
//  Lengths are centimetres, angles degrees, times milliseconds. `gun` places are in the gun's own
//  axes (x right, y up, z back, from its grip); `view` places and the gun's motion in the
//  player's (x right, y up, z toward the eye).
//

using System.Numerics;
using MeshConvert.AutoRig;
using MeshConvert.Garment;
using MeshConvert.Rig;
using NoZ;
using NoZ.Editor.Graphics3D;

namespace MeshConvert.Arms;

public sealed class ArmsKeys
{
    private sealed class Place
    {
        public string Name = "", On = "gun";
        public string From = "";                            // another place it starts from
        public bool Hold;                                   // the base clip's own hold
        // Solved: the hand on the place's space, the fingers' joints.
        public Pose Hand;
        public Quaternion[][] Joints = [];
        public string Told = "";
    }

    private sealed class Key
    {
        public float Ms;
        public string What = "";
        public Vector3 A, B;                                // offset and turn
        public string Ease = "io";
        public bool Pass;
        public float Open;
        public string At = "";
        public Vector3? Thrown;                             // let go here with this speed (m/s, the player's axes)
        public Vector3 Spin, About;                         // turning (degrees a second) about this point of the part
        public int Line;
    }

    private sealed class Impact { public float Ms, Rise, Fall; public Vector3 A, B; }

    public sealed class Clip
    {
        public string Name = "", Base = "", Copy = "", Note = "";
        public float Ms, Fps = 60;
        public bool? Loop;
        public KdlNode Node = null!;                        // where its tracks are read (`like`: another clip's)
        public KdlNode Own = null!;                         // its own: a track it has stands in for the other's
        public readonly Dictionary<string, string> Swap = [];   // places it uses in another's stead
    }

    public readonly ArmsScene Scene;
    public readonly List<Clip> Clips = [];
    private readonly Dictionary<string, KdlNode> _left = [], _right = [];
    private readonly ArmsHand _leftHand, _rightHand;
    private readonly Matrix4x4 _toModel;
    private readonly int _body;                             // the spine joint above both arms
    private readonly string _from;                          // clips are read here first (what this run or one before it wrote)

    public ArmsKeys(string mesh, string recipe, string from)
    {
        var text = File.ReadAllText(recipe);
        var document = KdlDocument.Parse(text, recipe);
        var root = document.Nodes.Find(n => n.Name == "gun") ?? throw new ArgumentException($"{recipe}: no `gun <name> {{ }}`");
        // `with=gun_drum`: a recipe of clips played with that part on the gun (the places, the wrap and the pinch find it).
        Scene = ArmsScene.Load(mesh, root.GetString(0), root.Prop("view")?.AsString(), root.Prop("with")?.AsString() is { } part ? [part] : null);
        _from = from;
        // `places=gun.keys`: another recipe's places, its own over them.
        if (root.Prop("places")?.AsString() is { } shared)
        {
            var path = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(recipe))!, shared);
            foreach (var node in KdlDocument.Parse(File.ReadAllText(path), path).Nodes.Find(n => n.Name == "gun")?.Children ?? [])
                if (node.Name is "left" or "right") (node.Name == "left" ? _left : _right)[node.GetString(0)] = node;
        }
        foreach (var node in root.Children ?? [])
            switch (node.Name)
            {
                case "left": _left[node.GetString(0)] = node; break;
                case "right": _right[node.GetString(0)] = node; break;
                case "clip":
                    Clips.Add(new Clip { Name = node.GetString(0), Base = node.PropString("base", $"{Scene.Gun}_idle"), Copy = node.PropString("copy", ""), Ms = node.PropFloat("ms", 0), Fps = node.PropFloat("fps", 60), Loop = node.Prop("loop")?.AsBool(), Node = node, Own = node });
                    break;
                default: throw node.Error($"no {node.Name} here: left, right (places), clip");
            }
        // `like=<clip> swap="fore=under"`: another clip's tracks but those of its own, for a hold whose hand sits elsewhere.
        foreach (var clip in Clips.ToArray())
            if (clip.Node.PropString("like", "") is { Length: > 0 } like)
            {
                var other = Clips.Find(c => c.Name == like) ?? throw clip.Node.Error($"like={like}: no such clip in this recipe");
                foreach (var pair in clip.Node.PropString("swap", "").Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    clip.Swap[pair.Split('=')[0]] = pair.Split('=')[1];
                if (clip.Ms == 0) clip.Ms = other.Ms;
                if (clip.Node.Prop("fps") == null) clip.Fps = other.Fps;
                clip.Node = other.Node;
            }
        _leftHand = new ArmsHand(Scene, Scene.Left);
        _rightHand = new ArmsHand(Scene, Scene.Right);
        Matrix4x4.Invert(Scene.AuthoringView, out _toModel);
        _body = Scene.Bones.FindIndex(b => b.Name == "mixamorig:Spine1");
        if (_body < 0) throw new ArgumentException($"{mesh}: no mixamorig:Spine1 over the arms");
    }

    // A hold measured from the clip it is written into: baked twice it would move twice.
    private static bool Trial(KdlNode hold) => hold.Prop("move") != null || hold.Prop("turn") != null || (hold.Children ?? []).Exists(c => c.Args.Count > 0 && c.Arg(0).IsString && c.GetString(0) == "same");
    public bool Trying => new[] { _left, _right }.Any(places => places.TryGetValue("hold", out var hold) && Trial(hold));

    private string FileOf(string clip) => File.Exists(Path.Combine(_from, clip + ".anim")) ? Path.Combine(_from, clip + ".anim") : Scene.ClipFile(clip);

    private static Vector3 V(KdlNode node, string prop, Vector3 fallback = default)
    {
        if (node.Prop(prop)?.AsString() is not { } text) return fallback;
        var f = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        return f.Length == 3 ? new Vector3(f[0], f[1], f[2]) : throw node.Error($"{prop}: three numbers");
    }

    // `arms grip`: a better hold near a place of the recipe, and how the place holds now.
    private readonly Dictionary<string, (Quaternion[][] Joints, List<string> Told)> _fingers = [];
    private readonly Dictionary<(Quaternion[][], Quaternion[][], float), (float Open, float Side)> _thumbs = [];
    private readonly Dictionary<(bool, float), (float[] Thumb, float Side, float[] Tips, Vector3 Middle, float Miss)> _pinches = [];

    public string Grip(string place, bool left, float reach, float turn, string? dressed = null)
    {
        var nodes = left ? _left : _right;
        if (!nodes.TryGetValue(place, out var node)) throw new ArgumentException($"no place `{place}` for the {(left ? "left" : "right")} hand: {string.Join(", ", nodes.Keys)}");
        var limb = left ? Scene.Left : Scene.Right;
        var baseWorld = Scene.Clip(FileOf($"{Scene.Gun}_idle"), dressed).World(0);
        var gun0 = baseWorld[Scene.Weapon];
        Matrix4x4.Invert(gun0, out var inverse);
        var surface = Scene.GunSurface(new ArmsPose { P = [.. Scene.Skin(baseWorld).P.Select(p => Vector3.Transform(p, inverse))] });
        var grip = new ArmsGrip(Scene, limb, left ? _leftHand : _rightHand, surface, gun0, Vector3.TransformNormal(Natural(left), _toModel), Vector3.Transform(Shoulder(left), _toModel));
        var now = new ArmsGrip.Hold(V(node, "at"), Vector3.Normalize(V(node, "palm", -Vector3.UnitX)), Vector3.Normalize(V(node, "along", -Vector3.UnitZ)));
        var (hold, judged) = grip.Fit(now, reach, turn);
        return $"now:  {Told(now, grip.Judge(now))}\nbest: {Told(hold, judged)}";
        static string N(Vector3 v) => FormattableString.Invariant($"\"{v.X:0.##} {v.Y:0.##} {v.Z:0.##}\"");
        static string Told(ArmsGrip.Hold h, ArmsGrip.Judged j) => FormattableString.Invariant($"at={N(h.At)} palm={N(h.Palm)} along={N(h.Along)}\n      palm on the gun {j.Palm * 100:0}%, deepest {j.Deep:0.0} mm, fingers across {string.Join(' ', j.Across.Select(a => a.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)))}, thumb {(j.Touch[0] ? "on" : "off")}, wrist {j.Flex:0} / {j.Dev:0}, cost {j.Cost:0.00}");
    }

    private static Vector3 Natural(bool left) => left ? new Vector3(-0.40f, -0.62f, 0.67f) : new Vector3(0.34f, -0.60f, 0.72f);
    private static Vector3 Shoulder(bool left) => left ? new Vector3(-0.19f, -0.16f, 0.08f) : new Vector3(0.19f, -0.16f, 0.08f);

    private static Quaternion Euler(Vector3 d) => RigMath.EulerXyz(d);

    // One clip's frames, baked. `told`: what was solved (fingers' touches), for the log.
    public (string Path, List<string> Told, Matrix4x4[][] World) Bake(Clip clip, string outFolder)
    {
        var told = new List<string>();
        var bones = Scene.Bones;
        var weapon = Scene.Weapon;
        var baseWorld = Scene.Clip(FileOf(clip.Base), clip.Name).World(0);
        GameClip? copy = null, copyIdle = null;
        if (clip.Copy.Length > 0)
        {
            // The gun's own motion taken from a clip as it was, against the idle it was made on.
            copy = Scene.Clip(Scene.ClipFile(clip.Copy));
            copyIdle = Scene.Clip(File.Exists(clip.Node.PropString("over", "")) ? clip.Node.PropString("over", "") : Scene.ClipFile($"{Scene.Gun}_idle"));
            if (clip.Ms == 0) clip.Fps = (float)copy.Anim.Fps;
        }
        var end = copy != null && clip.Ms == 0 ? (int)Math.Round(copy.Anim.End ?? 0) : Math.Max(1, (int)MathF.Round(clip.Ms * clip.Fps / 1000));
        var gun0 = baseWorld[weapon];
        var gunBones = Enumerable.Range(Scene.ArmBones, bones.Count - Scene.ArmBones).ToArray();

        // ---- the places ----
        // A part's home: where the base clip has it, on the gun.
        Matrix4x4.Invert(gun0, out var gun0Inverse);
        // One the base clip has put away (shrunk to nothing, or `gone`: the shell outside the hand) is at home where the
        // gun's mesh has it, or every bake would move it further off.
        Matrix4x4.Invert(bones[weapon].Model, out var gunRest);
        var home = gunBones.ToDictionary(b => bones[b].Name[(Scene.Gun.Length + 1)..], b =>
        {
            var based = baseWorld[b] * gun0Inverse;
            var rest = bones[b].Model * gunRest;
            return MathF.Abs(baseWorld[b].GetDeterminant()) < 1e-6f || Vector3.Distance(based.Translation, rest.Translation) > 1f ? rest : based;
        });
        var restPose = Scene.Skin(baseWorld);
        var gunSurface = Scene.GunSurface(new ArmsPose { P = [.. restPose.P.Select(p => Vector3.Transform(p, gun0Inverse))] });
        Dictionary<string, Place> Places(Dictionary<string, KdlNode> nodes, ArmsScene.Limb limb, ArmsHand hand)
        {
            var places = new Dictionary<string, Place>(StringComparer.Ordinal);
            var held = new Place { Name = "hold", Hold = true };
            var relative = baseWorld[limb.Hand] * gun0Inverse;
            held.Hand = new Pose(relative.Translation, ArmScan.Rotation(relative), Vector3.One);
            held.Joints = [.. limb.Fingers.Select(f => f.Select(j => Quaternion.Normalize(Quaternion.Conjugate(ArmScan.Rotation(baseWorld[bones[j].ParentIndex])) * ArmScan.Rotation(baseWorld[j]))).ToArray())];
            places["hold"] = held;
            // `right hold at= palm= along= { fingers ... }`: the recipe's own in its stead, in every clip. `move` and
            // `turn` (from the base's) and a finger's `same` are for trying one: they say what to write here instead.
            if (nodes.TryGetValue("hold", out var regrip))
            {
                if (regrip.Prop("at") != null) held.Hand = hand.Place(V(regrip, "at") / 100, V(regrip, "palm", -Vector3.UnitX), V(regrip, "along", -Vector3.UnitZ));
                var q = Euler(V(regrip, "turn"));
                var middle = held.Hand.T + Vector3.Transform(hand.Palm, held.Hand.R);
                held.Hand = new Pose(middle + V(regrip, "move") / 100 + Vector3.Transform(held.Hand.T - middle, q), Quaternion.Normalize(q * held.Hand.R), Vector3.One);
                if (Trial(regrip))
                {
                    middle += V(regrip, "move") / 100;
                    Vector3 palm = Vector3.Transform(limb.HandPalm, held.Hand.R), along = Vector3.Transform(limb.HandAlong, held.Hand.R);
                    told.Add(FormattableString.Invariant($"  {(limb.Left ? "left" : "right")} hold at=\"{middle.X * 100:0.##} {middle.Y * 100:0.##} {middle.Z * 100:0.##}\" palm=\"{palm.X:0.###} {palm.Y:0.###} {palm.Z:0.###}\" along=\"{along.X:0.###} {along.Y:0.###} {along.Z:0.###}\""));
                }
                if (regrip.Children is { Count: > 0 }) held.Joints = Fingers(regrip, held.Hand, hand, gunSurface, $"{(limb.Left ? "left" : "right")} hold", held.Joints);
            }
            foreach (var (name, node) in nodes) Get(name);
            return places;

            Place Get(string name)
            {
                if (places.TryGetValue(name, out var done)) return done;
                if (!nodes.TryGetValue(name, out var node)) throw new ArgumentException($"no place `{name}` for the {(limb.Left ? "left" : "right")} hand (places: hold, {string.Join(", ", nodes.Keys)})");
                var p = new Place { Name = name, On = node.PropString("on", "gun"), From = node.PropString("from", "") };
                Pose frame;
                if (p.From.Length > 0)
                {
                    var other = Get(p.From);
                    p.On = node.PropString("on", other.On);
                    frame = other.Hand;
                    p.Joints = other.Joints;
                }
                else
                {
                    frame = hand.Place(V(node, "at") / 100, V(node, "palm", -Vector3.UnitX), V(node, "along", -Vector3.UnitZ));
                }
                Vector3 move = V(node, "move") / 100, turn = V(node, "turn");
                if (turn != default)
                {
                    // About the palm's middle, in the place's own axes.
                    var middle = frame.T + Vector3.Transform(hand.Palm, frame.R);
                    var q = Euler(turn);
                    frame = new Pose(middle + Vector3.Transform(frame.T - middle, q), Quaternion.Normalize(q * frame.R), Vector3.One);
                }
                // `roll`: about the hand's own length, `nod`: about its side.
                if (node.PropFloat("roll", 0) is var roll and not 0 || node.PropFloat("nod", 0) is not 0)
                {
                    var middle = frame.T + Vector3.Transform(hand.Palm, frame.R);
                    var q = Quaternion.CreateFromAxisAngle(Vector3.Transform(limb.HandAlong, frame.R), node.PropFloat("roll", 0) * MathF.PI / 180)
                        * Quaternion.CreateFromAxisAngle(Vector3.Transform(limb.HandThumb, frame.R), node.PropFloat("nod", 0) * MathF.PI / 180);
                    frame = new Pose(middle + Vector3.Transform(frame.T - middle, q), Quaternion.Normalize(q * frame.R), Vector3.One);
                }
                frame = frame with { T = frame.T + move };
                p.Hand = frame;
                foreach (var c in node.Children ?? [])
                    if (c.Name != "fingers" && !ArmsHand.Names.Contains(c.Name)) throw c.Error($"no {c.Name} here: fingers, {string.Join(", ", ArmsHand.Names)}");
                if (node.Children is { Count: > 0 } || p.Joints.Length == 0) p.Joints = Fingers(node, frame, hand, p.On == "view" ? null : gunSurface, $"{(limb.Left ? "left" : "right")} {name}");
                // `pinch`: the width (cm) of what the thumb and two fingertips hold. `at` is then its middle,
                // from the middle of the part the place is on.
                if (node.PropFloat("pinch", 0) is var width and > 0)
                {
                    if (!_pinches.TryGetValue((limb.Left, width), out var pinch)) _pinches[(limb.Left, width)] = pinch = hand.Pinch(new Pose(Vector3.Zero, Quaternion.Identity, Vector3.One), width / 100);
                    p.Joints[0] = hand.Bend(0, pinch.Thumb[0], pinch.Thumb[1], pinch.Thumb[2], pinch.Side);
                    for (var f = 1; f < 3; f++) p.Joints[f] = hand.Bend(f, pinch.Tips[0], pinch.Tips[1], pinch.Tips[2], 0);
                    var middle = PartMiddle(p.On);
                    p.Hand = p.Hand with { T = middle + V(node, "at") / 100 + move - Vector3.Transform(pinch.Middle, p.Hand.R) };
                    told.Add(FormattableString.Invariant($"  {(limb.Left ? "left" : "right")} {name}: round {middle.X * 100:0.0} {middle.Y * 100:0.0} {middle.Z * 100:0.0}, tips {pinch.Tips[0]:0} {pinch.Tips[1]:0} {pinch.Tips[2]:0}, thumb {pinch.Thumb[0]:0} {pinch.Thumb[1]:0} {pinch.Thumb[2]:0} side {pinch.Side:0}, {pinch.Miss * 1000:0.0} mm from across them"));
                }
                return places[name] = p;
            }
        }

        // The middle of a part of the gun where it is at home, on the gun.
        Vector3 PartMiddle(string part)
        {
            if (!home.TryGetValue(part, out var at)) return Vector3.Zero;
            var bone = bones.FindIndex(b => b.Name == $"{Scene.Gun}/{part}");
            Matrix4x4.Invert(bones[bone].Model, out var rest);
            Vector3 low = new(float.MaxValue), high = new(float.MinValue);
            for (var v = Scene.ArmVertices; v < Scene.Rest.Length; v++)
            {
                if (Scene.Weights[v].All(w => w.Bone != bone)) continue;
                var p = Vector3.Transform(Vector3.Transform(Scene.Rest[v], rest), at);
                (low, high) = (Vector3.Min(low, p), Vector3.Max(high, p));
            }
            return low.X > high.X ? at.Translation : (low + high) / 2;
        }

        // { fingers wrap|open|<c1 c2 c3>; thumb 20 10 5 side=30; index wrap; ... }: a finger of its own over `fingers`.
        // `same` (in a `hold`): the fingertip where the base has it, the joints as a finger bends.
        Quaternion[][] Fingers(KdlNode? spec, Pose frame, ArmsHand hand, TriSurface? surface, string label, Quaternion[][]? was = null)
        {
            // The same place in the next clip is not solved again.
            var asked = $"{label} {spec?.Line} {frame.T} {frame.R} {string.Join(' ', was?.Select(f => string.Join(' ', f)) ?? [])}";
            if (_fingers.TryGetValue(asked, out var known))
            {
                told.AddRange(known.Told);
                return known.Joints;
            }
            var before = told.Count;
            var result = new Quaternion[5][];
            var said = new string[5];
            float[]? middle = null, beside = null;
            // The thumb first (the others keep off it), then the middle finger and its neighbours after it.
            foreach (var f in (int[])[0, 2, 1, 3, 4])
            {
                var node = spec?.Child(ArmsHand.Names[f]) ?? spec?.Child("fingers");
                var side = node?.PropFloat("side", 0) ?? 0;
                float[] curl;
                var touch = "";
                var word = node == null || node.Args.Count == 0 ? "rest" : node.Args.Count >= 3 ? "" : node.GetString(0);
                switch (word)
                {
                    case "": curl = [node!.GetFloat(0), node.GetFloat(1), node.GetFloat(2)]; break;
                    case "rest": curl = [0, 0, 0]; break;
                    case "open": curl = f == 0 ? [-12, -8, -5] : [-8, 2, 4]; break;
                    case "loose": curl = f == 0 ? [6, 8, 10] : [14 + f * 3, 22 + f * 3, 12]; break;
                    case "fist": curl = f == 0 ? [22, 38, 42] : [74, 88, 52]; break;
                    case "wrap" when surface != null:
                        (curl, var touched, var gap) = hand.Close(frame, f, side, surface, node!.PropFloat("press", 1.5f) / 1000, f switch { 1 => middle, > 2 => beside, _ => null }, f == 0 ? null : result[0]);
                        touch = string.Concat(touched.Select(t => t ? '*' : '.')) + FormattableString.Invariant($" {gap * 1000:0}mm");
                        break;
                    case "same" when was != null:
                        (curl, side, var miss) = hand.Same(frame, f, was[f], surface);
                        touch = FormattableString.Invariant($" side {side:0}, tip {miss * 1000:0.0} mm off");
                        break;
                    default: throw spec!.Error($"fingers {word}: wrap (on the gun), same (in a hold), open, loose, rest, fist or three angles");
                }
                result[f] = hand.Bend(f, curl[0], curl[1], curl[2], side);
                if (f == 2) middle = curl;
                if (f > 1) beside = curl;
                said[f] = ($"{ArmsHand.Names[f]} {curl[0]:0} {curl[1]:0} {curl[2]:0}{touch}");
            }
            if (spec?.Children is { Count: > 0 }) told.Add($"  {label}: {string.Join(", ", said)}");
            _fingers[asked] = (result, told[before..]);
            return result;
        }

        var leftPlaces = Places(_left, Scene.Left, _leftHand);
        var rightPlaces = Places(_right, Scene.Right, _rightHand);

        // ---- the tracks ----
        List<Key> Track(string name, string? arg = null)
        {
            bool Is(KdlNode c) => c.Name == name && (arg == null || c.GetString(0).Split(' ').Contains(arg));
            var node = clip.Own.Children?.Find(Is) ?? clip.Node.Children?.Find(Is);
            var keys = new List<Key>();
            foreach (var k in node?.Children ?? [])
            {
                if (k.Name != "k") throw k.Error("a track holds `k <ms> ...`");
                var key = new Key { Ms = k.GetFloat(0), Ease = k.PropString("ease", "io"), Pass = k.PropBool("pass", false), Open = k.PropFloat("open", -1), At = k.PropString("at", ""), Thrown = k.Prop("v") == null ? null : V(k, "v"), Spin = V(k, "spin"), About = V(k, "about") / 100, Line = k.Line };
                if (k.Args.Count > 1 && k.Arg(1).IsString) { key.What = clip.Swap.GetValueOrDefault(k.GetString(1), k.GetString(1)); key.A = V(k, "move") / 100; key.B = V(k, "turn"); }
                else
                {
                    key.A = new Vector3(F(1), F(2), F(3)) / 100;
                    key.B = new Vector3(F(4), F(5), F(6));
                    float F(int i) => i < k.Args.Count ? k.GetFloat(i) : 0;
                }
                if (keys.Count > 0 && key.Ms < keys[^1].Ms) throw k.Error("keys go forward in time");
                keys.Add(key);
            }
            return keys;
        }
        var gunTrack = Track("gun");
        var leftTrack = Track("left");
        var rightTrack = Track("right");
        var impacts = (clip.Node.Children ?? []).Where(c => c.Name == "hit").Select(c => new Impact { Ms = c.GetFloat(0), A = new Vector3(c.GetFloat(1), c.GetFloat(2), c.GetFloat(3)) / 100, B = new Vector3(c.GetFloat(4), c.GetFloat(5), c.GetFloat(6)), Rise = c.PropFloat("rise", 25), Fall = c.PropFloat("fall", 160) }).ToList();
        var parts = home.Keys.ToDictionary(p => p, p => Track("part", p));
        var docks = new Dictionary<string, (string On, Vector3 At)>();
        foreach (var part in (clip.Node.Children ?? []).Where(c => c.Name == "part"))
        {
            foreach (var name in part.GetString(0).Split(' ')) if (!home.ContainsKey(name)) throw part.Error($"no part {name}: {string.Join(", ", home.Keys)}");
            // `dock=<part>`: its keys are offsets from lying on that part (`at`), and it goes with it.
            if (part.PropString("dock", "") is { Length: > 0 } dock) docks[part.GetString(0)] = home.ContainsKey(dock) ? (dock, V(part, "at") / 100) : throw part.Error($"dock={dock}: no such part");
        }
        var elbowLeft = Track("elbow_left");
        var elbowRight = Track("elbow_right");
        var markers = (clip.Node.Children ?? []).Where(c => c.Name == "marker").Select(c => (c.GetString(0), (double)(c.GetFloat(1) * clip.Fps / 1000))).ToList();
        foreach (var c in clip.Node.Children ?? [])
            if (c.Name is not ("gun" or "left" or "right" or "part" or "hit" or "elbow_left" or "elbow_right" or "marker")) throw c.Error($"no track {c.Name}: gun, left, right, part, hit, elbow_left, elbow_right, marker");

        string? ParentPart(string name) => bones[bones.FindIndex(b => b.Name == $"{Scene.Gun}/{name}")].ParentIndex is var up && up >= Scene.ArmBones ? bones[up].Name[(Scene.Gun.Length + 1)..] : null;
        // What a part goes with comes before it.
        var order = new List<string>();
        void Order(string? name)
        {
            if (name == null || order.Contains(name)) return;
            Order(docks.TryGetValue(name, out var dock) ? dock.On : ParentPart(name));
            order.Add(name);
        }
        foreach (var name in home.Keys) Order(name);

        // ---- the frames ----
        var worlds = new Matrix4x4[end + 1][];
        var hidden = new HashSet<(int Frame, int Bone)>();
        for (var f = 0; f <= end; f++)
        {
            var ms = f * 1000f / clip.Fps;
            var world = (Matrix4x4[])baseWorld.Clone();

            // The gun: its base, a copied clip's motion, the track, the impacts.
            var g = gun0;
            if (copy != null)
            {
                Matrix4x4.Invert(copyIdle!.World(0)[weapon], out var was);
                var share = clip.Ms == 0 ? f : (copy.Anim.End ?? 0) * f / (double)end;
                g = gun0 * was * copy.World(share)[weapon];
            }
            var (offset, turn) = Value(gunTrack, ms);
            foreach (var hit in impacts)
                if (ms > hit.Ms)
                {
                    var t = ms - hit.Ms;
                    var k = t < hit.Rise ? MathF.Sin(t / hit.Rise * MathF.PI / 2) : MathF.Exp(-(t - hit.Rise) / hit.Fall * 2.2f) * MathF.Cos((t - hit.Rise) / hit.Fall * 2.4f);
                    offset += hit.A * k;
                    turn += hit.B * k;
                }
            var viewed = g * Scene.AuthoringView;
            if (copy != null)
            {
                // The same motion as keys, to put in the recipe in place of `copy=`.
                var (still, moved) = (gun0 * Scene.AuthoringView, viewed);
                Matrix4x4.Invert(still with { Translation = default }, out var back);
                var by = back * (moved with { Translation = default });
                var shift = (moved.Translation - still.Translation) * 100;
                const float deg = 180 / MathF.PI;
                told.Add(FormattableString.Invariant($"            k {ms:0.#}  {shift.X:0.##} {shift.Y:0.##} {shift.Z:0.##}  {MathF.Atan2(-by.M32, by.M33) * deg:0.##} {MathF.Asin(Math.Clamp(by.M31, -1, 1)) * deg:0.##} {MathF.Atan2(-by.M21, by.M11) * deg:0.##} ease=lin"));
            }
            var pivot = viewed.Translation;
            viewed = viewed * Matrix4x4.CreateTranslation(-pivot) * Matrix4x4.CreateFromQuaternion(Turn(turn)) * Matrix4x4.CreateTranslation(pivot + offset);
            g = viewed * _toModel;
            world[weapon] = g;

            // The parts by their own keys (a held one is set after the hands).
            var part = new Dictionary<string, Matrix4x4>();
            foreach (var name in order)
            {
                var own = home[name];
                if (copy != null && Scene.Bones.FindIndex(b => b.Name == $"{Scene.Gun}/{name}") is var bone and >= 0)
                {
                    var frame = copy.World(clip.Ms == 0 ? f : (copy.Anim.End ?? 0) * f / (double)end);
                    Matrix4x4.Invert(frame[weapon], out var inverse);
                    if (MathF.Abs(frame[bone].GetDeterminant()) > 1e-6f) own = frame[bone] * inverse;   // not one it has put away
                }
                var (move, spin) = Value(parts[name], ms);
                if (docks.TryGetValue(name, out var dock)) own.Translation = home[dock.On].Translation + dock.At;
                own = own * Matrix4x4.CreateTranslation(-own.Translation) * Matrix4x4.CreateFromQuaternion(Euler(spin)) * Matrix4x4.CreateTranslation(own.Translation + move);
                // A part on a part (or docked on one) goes with it.
                if (copy == null && (dock.On ?? ParentPart(name)) is { } on)
                {
                    Matrix4x4.Invert(home[on], out var still);
                    own = own * still * part[on];
                }
                part[name] = own;
            }

            Pose World(Place p, Key key, bool left)
            {
                var hand = p.Hand;
                if (key.A != default || key.B != default)
                {
                    var middle = hand.T + Vector3.Transform((left ? _leftHand : _rightHand).Palm, hand.R);
                    var q = Euler(key.B);
                    hand = new Pose(middle + Vector3.Transform(hand.T - middle, q) + key.A, Quaternion.Normalize(q * hand.R), Vector3.One);
                }
                var m = ArmsSolve.At(hand.R, hand.T);
                if (p.On == "view") m *= _toModel;
                else
                {
                    if (p.On != "gun")
                    {
                        if (!home.TryGetValue(p.On, out var own)) throw new ArgumentException($"place {p.Name}: no part {p.On} on the {Scene.Gun} ({string.Join(", ", home.Keys)})");
                        Matrix4x4.Invert(own, out var inverse);
                        m = m * inverse * part[p.On];
                    }
                    m *= g;
                }
                return new Pose(m.Translation, ArmScan.Rotation(m), Vector3.One);
            }

            void Hand(ArmsScene.Limb limb, List<Key> track, Dictionary<string, Place> places)
            {
                Place At(Key k) => places.TryGetValue(k.What, out var p) ? p : throw new ArgumentException($"{clip.Name}, line {k.Line}: no place `{k.What}` for the {(limb.Left ? "left" : "right")} hand");
                Pose hand;
                Quaternion[][] joints;
                if (track.Count == 0) (hand, joints) = (World(places["hold"], new Key(), limb.Left), places["hold"].Joints);
                else
                {
                    var i = track.FindLastIndex(k => k.Ms <= ms);
                    if (i < 0) i = 0;
                    if (i == track.Count - 1 || ms <= track[0].Ms) (hand, joints) = (World(At(track[i]), track[i], limb.Left), At(track[i]).Joints);
                    else
                    {
                        Key a = track[i], b = track[i + 1];
                        Pose pa = World(At(a), a, limb.Left), pb = World(At(b), b, limb.Left);
                        var span = b.Ms - a.Ms;
                        var u = Warp((ms - a.Ms) / span, b.Ease);
                        var tangentA = a.Pass && i > 0 ? Tangent(track, i, p => World(At(p), p, limb.Left).T) * span : default;
                        var tangentB = b.Pass && i + 2 < track.Count ? Tangent(track, i + 1, p => World(At(p), p, limb.Left).T) * span : default;
                        var t = Hermite(pa.T, pb.T, tangentA, tangentB, u, b.Ease);
                        var s = Shape(u, b.Ease, a.Pass, b.Pass);
                        hand = new Pose(t, RigMath.Slerp(pa.R, pb.R, s), Vector3.One);
                        Quaternion[][] ja = At(a).Joints, jb = At(b).Joints;
                        var hands = limb.Left ? _leftHand : _rightHand;
                        var open = b.Open >= 0 ? b.Open : Alike(ja, jb) ? 0 : 0.3f;        // not between two places held alike
                        joints = Between(hands, ja, jb, s, open, Thumb(hands, ja, jb, open));
                    }
                }
                // The arm behind it.
                var elbow = Value(limb.Left ? elbowLeft : elbowRight, ms).A * 100;
                var natural = Natural(limb.Left) + elbow;
                var shoulder = Shoulder(limb.Left);
                ArmsSolve.Arm arm;
                if (clip.Node.PropString("arms", "") == "keep")
                {
                    // The arm as the clip had it, gone along with its hand.
                    var had = copy?.World(clip.Ms == 0 ? f : (copy.Anim.End ?? 0) * f / (double)end) ?? baseWorld;
                    var by = hand.T - had[limb.Hand].Translation;
                    arm = new ArmsSolve.Arm(ArmScan.Rotation(had[limb.Fore]), had[limb.Fore].Translation + by, ArmScan.Rotation(had[limb.Arm]), had[limb.Arm].Translation + by);
                }
                else arm = ArmsSolve.Solve(Scene, limb, hand.T, hand.R, Vector3.TransformNormal(natural, _toModel), Vector3.Transform(shoulder, _toModel), clip.Node.PropString("arms", "") != "loose");
                ArmsSolve.Put(limb, arm, hand.T, hand.R, world);
                for (var k = 0; k < 5; k++)
                    for (var j = 0; j < 4; j++)
                    {
                        var bone = limb.Fingers[k][j];
                        world[bone] = ArmsSolve.At(joints[k][j], Pose.Of(bones[bone].RestLocal).T) * world[bones[bone].ParentIndex];
                    }
            }
            Hand(Scene.Left, leftTrack, leftPlaces);
            Hand(Scene.Right, rightTrack, rightPlaces);

            // `body`: the arms keep the base's hold and the whole upper body carries the gun, so only the
            // spine is keyed. For what the game lays over another clip or eases into (aim, fire).
            if (clip.Node.PropBool("body", false))
            {
                var carried = gun0Inverse * g;
                for (var b = _body; b < bones.Count; b++)
                    if (Under(b, _body)) world[b] = baseWorld[b] * carried;
                bool Under(int b, int top) => b == top || b >= 0 && bones[b].ParentIndex >= 0 && Under(bones[b].ParentIndex, top);
            }

            // The parts: on the gun, or in the hand that holds them (as it holds them at `at`).
            foreach (var name in order)
            {
                var b = bones.FindIndex(x => x.Name == $"{Scene.Gun}/{name}");
                var placed = part[name] * g;
                if (copy == null && (docks.TryGetValue(name, out var dock) ? dock.On : ParentPart(name)) is { } on)
                {
                    // With what it is on, in a hand and in the air too.
                    Matrix4x4.Invert(part[on], out var still);
                    placed = part[name] * still * world[bones.FindIndex(x => x.Name == $"{Scene.Gun}/{on}")];
                }
                var at = parts[name].FindLastIndex(k => k.Ms <= ms);
                var key = at < 0 ? null : parts[name][at];
                var from = key is { Thrown: not null } ? (int)MathF.Round(key.Ms * clip.Fps / 1000) : 0;
                if (key is { Thrown: not null } && f <= from) key = at > 0 ? parts[name][at - 1] : null;     // still where it was
                if (key is { Thrown: { } speed })
                {
                    // In the air: from where it was let go, turning about its own middle, falling.
                    var s = (f - from) / clip.Fps;
                    var start = worlds[from][b] * Scene.AuthoringView;
                    var middle = Vector3.Transform(key.About, start);
                    var turned = key.Spin.Length() is var rate and > 0 ? Matrix4x4.CreateFromAxisAngle(key.Spin / rate, rate * s * MathF.PI / 180) : Matrix4x4.Identity;
                    placed = start * Matrix4x4.CreateTranslation(-middle) * turned * Matrix4x4.CreateTranslation(middle + speed * s - Vector3.UnitY * (4.905f * s * s)) * _toModel;
                }
                else if (key is { What: "left" or "right" })
                {
                    var limb = key.What == "left" ? Scene.Left : Scene.Right;
                    var p = (key.What == "left" ? leftPlaces : rightPlaces)[key.At.Length > 0 ? key.At : "hold"];
                    Matrix4x4.Invert(ArmsSolve.At(p.Hand.R, p.Hand.T), out var handInverse);
                    placed = home[name] * handInverse * world[limb.Hand];
                }
                else if (key is { What: "gone" }) placed = home[name] * Matrix4x4.CreateTranslation(0, -3, 3) * g;
                else if (key is { What: "hidden" }) hidden.Add((f, b));                         // where it would be, at no size
                world[b] = placed;
            }
            worlds[f] = world;
        }
        var path = Write(clip, worlds, hidden, markers, outFolder, parts.Values.Any(p => p.Any(k => k.Thrown != null)));
        return (path, told, worlds);
    }

    // The fingers on the way from one place to the next, opened by `open` halfway; the thumb by its own way out.
    private static Quaternion[][] Between(ArmsHand hand, Quaternion[][] a, Quaternion[][] b, float s, float open, (float Open, float Side) thumb)
    {
        var bulge = MathF.Sin(s * MathF.PI);
        var joints = new Quaternion[5][];
        for (var k = 0; k < 5; k++)
        {
            var wide = k == 0 ? hand.Bend(0, -10, -6, -4, thumb.Side) : hand.Bend(k, -4, 6, 6, 0);
            joints[k] = [.. Enumerable.Range(0, 4).Select(j => RigMath.Slerp(RigMath.Slerp(a[k][j], b[k][j], s), wide[j], bulge * (k == 0 ? thumb.Open : open)))];
        }
        return joints;
    }

    // The thumb's way: the least it opens, and to which side, that keeps it clear of the closing fingers from one
    // place to the next (or as near as the two places themselves have it).
    private (float Open, float Side) Thumb(ArmsHand hand, Quaternion[][] a, Quaternion[][] b, float open)
    {
        if (open == 0) return default;
        if (_thumbs.TryGetValue((a, b, open), out var known)) return known;
        const float enough = 0.0135f;
        (float Open, float Side) best = default;
        var most = float.MinValue;
        foreach (var more in (float[])[open, open + 0.15f, open + 0.3f, open + 0.45f, open + 0.6f])
            foreach (var side in (float[])[0, 20, -20, 40, -40])
            {
                if (more > 1) continue;
                var apart = Enumerable.Range(1, 11).Min(i => hand.ThumbApart(Between(hand, a, b, i / 12f, open, (more, side))));
                if (apart > most + 1e-5f) (most, best) = (apart, (more, side));
                if (apart >= enough) return _thumbs[(a, b, open)] = (more, side);
            }
        return _thumbs[(a, b, open)] = best;
    }

    private static bool Alike(Quaternion[][] a, Quaternion[][] b) => ReferenceEquals(a, b) || a.Zip(b).All(f => f.First.Zip(f.Second).All(j => MathF.Abs(Quaternion.Dot(j.First, j.Second)) > 0.9999f));

    // The gun's turn in the player's axes: pitch up, yaw left, roll counter-clockwise.
    private static Quaternion Turn(Vector3 d)
    {
        const float r = MathF.PI / 180;
        return Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitX, d.X * r) * Quaternion.CreateFromAxisAngle(Vector3.UnitY, d.Y * r) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, d.Z * r));
    }

    private static float Warp(float u, string ease) => ease switch
    {
        "io" or "lin" => u,
        "out" => 1 - (1 - u) * (1 - u),                     // off fast, a gentle arrival
        "in" => u * u,                                      // a slow start into a hard stop
        "snap" => 1 - MathF.Pow(1 - u, 3),
        _ => throw new ArgumentException($"no ease {ease}: io, out, in, snap, lin"),
    };

    private static float Shape(float u, string ease, bool fromPass, bool toPass)
    {
        if (ease is "lin" or "in") return u;
        // As the position's curve: at rest where the key stops, moving where it passes.
        float m0 = fromPass ? 1 : 0, m1 = toPass ? 1 : 0;
        float u2 = u * u, u3 = u2 * u;
        return Math.Clamp((u3 - 2 * u2 + u) * m0 + (-2 * u3 + 3 * u2) + (u3 - u2) * m1, 0, 1);
    }

    private static Vector3 Tangent(List<Key> keys, int i, Func<Key, Vector3> at)
    {
        Key a = keys[i - 1], b = keys[i], c = keys[i + 1];
        Vector3 pa = at(a), pb = at(b), pc = at(c);
        // The mean speed through the key, each side weighed by the other's time.
        float h0 = b.Ms - a.Ms, h1 = c.Ms - b.Ms;
        return ((pb - pa) / h0 * h1 + (pc - pb) / h1 * h0) / (h0 + h1);
    }

    private static Vector3 Hermite(Vector3 a, Vector3 b, Vector3 m0, Vector3 m1, float u, string ease)
    {
        if (ease is "lin" or "in") return Vector3.Lerp(a, b, u);
        float u2 = u * u, u3 = u2 * u;
        return a * (2 * u3 - 3 * u2 + 1) + m0 * (u3 - 2 * u2 + u) + b * (-2 * u3 + 3 * u2) + m1 * (u3 - u2);
    }

    // A track of numbers at a time; before its first key the first, after its last the last.
    private static (Vector3 A, Vector3 B) Value(List<Key> track, float ms)
    {
        var keys = track.FindAll(k => k.What.Length == 0 || k.What == "home");
        if (keys.Count == 0) return default;
        var i = keys.FindLastIndex(k => k.Ms <= ms);
        if (i < 0) return (keys[0].A, keys[0].B);
        if (i == keys.Count - 1) return (keys[i].A, keys[i].B);
        Key a = keys[i], b = keys[i + 1];
        var span = b.Ms - a.Ms;
        var u = Warp((ms - a.Ms) / span, b.Ease);
        Vector3 One(Func<Key, Vector3> of) => Hermite(of(a), of(b),
            a.Pass && i > 0 ? Tangent(keys, i, of) * span : default,
            b.Pass && i + 2 < keys.Count ? Tangent(keys, i + 1, of) * span : default, u, b.Ease);
        return (One(k => k.A), One(k => k.B));
    }

    private string Write(Clip clip, Matrix4x4[][] worlds, HashSet<(int Frame, int Bone)> hidden, List<(string, double)> markers, string folder, bool thrown)
    {
        var bones = Scene.Bones;
        var samples = new BasisSample[bones.Count][];
        for (var b = 0; b < bones.Count; b++)
        {
            samples[b] = new BasisSample[worlds.Length];
            for (var f = 0; f < worlds.Length; f++)
            {
                var local = worlds[f][b];
                if (bones[b].ParentIndex >= 0) { Matrix4x4.Invert(worlds[f][bones[b].ParentIndex], out var inverse); local *= inverse; }
                var pose = Pose.Of(local);
                var basis = RigMath.Basis(bones[b], pose);
                // The same turn's nearer sign, so a key is never read the long way round.
                if (f > 0 && Quaternion.Dot(basis.Q, samples[b][f - 1].Q) < 0) basis = basis with { Q = Quaternion.Negate(basis.Q) };
                if (hidden.Contains((f, b))) basis = basis with { K = 0 };
                samples[b][f] = basis;
            }
        }
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, clip.Name + ".anim");
        if (File.Exists(path)) File.Delete(path);           // its old edits belong to the old keys
        // A part in the air keeps every frame: its speed is read off three of them (a magazine thrown out).
        RigMath.WriteClip(path, clip.Name, bones, samples, clip.Fps, 0, clip.Loop ?? false, lossless: thrown, markers: markers);
        return path;
    }
}
