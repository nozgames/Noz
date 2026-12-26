//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  as=figure: a jointed figure in place of the skin, so that a motion is seen and nothing else: a stiff solid a bone, as long as that bone is, turning
//  where its joint is. Made from the skeleton at rest, whatever that is: long arms, a tail, wings, four legs.
//
//      sides     what is left blue, what is right orange, as in every strip of this tool; what is neither, grey
//      front     a dark visor where he looks, a pale plate on an upright chest
//      hands     flat, the palm pale, the back in the side's colour
//      feet      a sole on the ground from heel to toe
//      held      what a hand holds, as it is
//
//  Left out: joints nothing hangs on, what he wears (props on other bones), and bones of a person that are no body's (cloth, plates), unless they
//  are called after what a body has.
//

using System.Numerics;
using System.Runtime.CompilerServices;
using MeshConvert.AutoRig;

namespace NoZ.Art;

public sealed class Jointed
{
    public const string Word = "figure";
    public static readonly Param Param = new("as", ParamKind.Text, "figure: a jointed figure in place of the skin, one stiff solid a bone with this skeleton's lengths, left blue, right orange, a visor where he looks, pale palms, what the hands hold: to judge a motion without skin and clothes in the way. outline: he alone, black on light, no floor: whether a pose reads, frames side by side (`frame=3,12,15`). Both: figure,outline");

    private static readonly Vector4 Left = new(0.22f, 0.45f, 0.95f, 1f), Right = new(1f, 0.48f, 0.12f, 1f), Middle = new(0.62f, 0.63f, 0.66f, 1f), Pale = new(0.97f, 0.95f, 0.88f, 1f), Dark = new(0.06f, 0.06f, 0.08f, 1f);
    private static readonly string[] Bodily = ["tail", "wing", "ear", "horn", "trunk", "snout", "jaw", "fin", "toe", "claw", "beak", "tentacle", "antenna"];

    private static readonly ConditionalWeakTable<SkinnedMesh, Jointed> Known = [];
    public static bool Asked(Args args) => Says(args, Word);
    public static bool Says(Args args, string word) => args.Text(Param.Name)?.Split([',', ' ', '+'], StringSplitOptions.RemoveEmptyEntries) is { } words && Array.Exists(words, w => w.Equals(word, StringComparison.OrdinalIgnoreCase));
    public static Model In(Args args, Model model)
    {
        if (Asked(args)) model = model.InFigure();
        return Silhouette.Asked(args) ? model.InOutline() : model;
    }

    private readonly List<MeshVertex3D> _vertices = [];             // at rest
    private readonly List<int> _joints = [];                        // whose each is
    private readonly Matrix4x4[] _back;                             // [joint] from the rest to its own frame
    private readonly int[] _faces;                                  // of each triangle a face of the mesh on the same bone, for `close=LeftHand`; -1: none

    // ---- posed ----

    public static List<Surface> Of(SkinnedMesh mesh, int[] faces, float yaw, Matrix4x4[] skin)
    {
        var figure = Known.GetValue(mesh, m => new Jointed(m, faces, yaw));
        var moved = new Matrix4x4[skin.Length];
        for (var j = 0; j < skin.Length; j++) moved[j] = figure._back[j] * skin[j];
        var vertices = new MeshVertex3D[figure._vertices.Count];
        for (var i = 0; i < vertices.Length; i++)
        {
            var (v, m) = (figure._vertices[i], moved[figure._joints[i]]);
            vertices[i] = new MeshVertex3D(Vector3.Transform(v.Position, m), Vector3.Normalize(Vector3.TransformNormal(v.Normal, m)), v.Tangent, default, v.Color0);
        }
        return [new(Word, vertices, [.. Enumerable.Range(0, vertices.Length).Select(i => (uint)i)], "", figure._faces)];
    }

    // The hand's own weapon, where it is skin of this mesh on a bone in the hand.
    public static int[] Armed(SkinnedMesh mesh)
    {
        var holds = Holding(mesh);
        if (!holds.Contains(true)) return [];
        var its = new List<int>();
        for (var i = 0; i < mesh.Indices.Length; i += 3)
            if (holds[Mainly(mesh.Vertices[mesh.Indices[i]])] && holds[Mainly(mesh.Vertices[mesh.Indices[i + 1]])] && holds[Mainly(mesh.Vertices[mesh.Indices[i + 2]])]) its.Add(i / 3);
        return [.. its];
    }

    // Whether a prop on this joint is something he holds, and nothing he wears.
    public static bool Holds(SkinnedMesh mesh, int joint, string name, string held)
    {
        if (held.Split([' ', ';', ',']).Contains(name)) return true;
        for (var j = joint; j >= 0; j = mesh.Parents[j]) if (ClipNames.Canonical(mesh.JointNames[j]) is "lefthand" or "righthand") return true;
        return false;
    }

    private static bool[] Holding(SkinnedMesh mesh)
    {
        var holds = new bool[mesh.JointCount];
        for (var j = 0; j < holds.Length; j++)
        {
            var name = ClipNames.Canonical(mesh.JointNames[j]);
            if (name.StartsWith("lefthand", StringComparison.Ordinal) || name.StartsWith("righthand", StringComparison.Ordinal)) continue;
            for (var up = mesh.Parents[j]; up >= 0 && !holds[j]; up = mesh.Parents[up]) holds[j] = ClipNames.Canonical(mesh.JointNames[up]) is "lefthand" or "righthand";
        }
        return holds;
    }

    private static int Mainly(in SkinnedVertex3D v)
    {
        var (joint, most) = (0, -1f);
        for (var k = 0; k < 4; k++) if (v.Weights[k] > most) (joint, most) = (v.GetJoint(k), v.Weights[k]);
        return joint;
    }

    // ---- made ----

    private readonly Vector3[] _at;
    private readonly float _height, _ground;
    private readonly Vector3 _front, _left;
    private readonly List<Vector3>[] _skin;                         // [joint] its skin's places at rest
    private Vector3 _middle;                                        // of the solid being made: outside is away from it
    private int _joint;

    private Jointed(SkinnedMesh mesh, int[] faces, float yaw)
    {
        var count = mesh.JointCount;
        var (world, skin) = (new Matrix4x4[count], new Matrix4x4[count]);
        mesh.ComputeSkin(mesh.RestPose, world, skin);
        _back = [.. skin.Select(m => Matrix4x4.Invert(m, out var back) ? back : Matrix4x4.Identity)];
        _at = [.. world.Select(m => m.Translation)];
        var holds = Holding(mesh);
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw * (MathF.PI / 180f));
        (_front, _left) = (Vector3.Transform(Vector3.UnitZ, turn), Vector3.Transform(Vector3.UnitX, turn));

        _skin = [.. Enumerable.Range(0, count).Select(_ => new List<Vector3>())];
        var (low, high) = (float.MaxValue, float.MinValue);
        foreach (ref readonly var v in mesh.Vertices.AsSpan())
        {
            var place = SkinnedMesh.SkinPosition(v.Position, v.Joint0, v.Joint1, v.Joint2, v.Joint3, v.Weights, skin);
            _skin[Mainly(v)].Add(place);
            (low, high) = (MathF.Min(low, place.Y), MathF.Max(high, place.Y));
        }
        if (mesh.Vertices.Length == 0) (low, high) = (_at.Min(p => p.Y), _at.Max(p => p.Y));
        (_height, _ground) = (MathF.Max(high - low, 1e-3f), low);

        var names = mesh.JointNames.Select(ClipNames.Canonical).ToArray();
        var person = names.Contains("hips") && (names.Contains("leftleg") || names.Contains("leftforearm"));
        bool Named(int j) => Array.Exists(Bodily, w => mesh.JointNames[j].Contains(w, StringComparison.OrdinalIgnoreCase));
        var swings = mesh.Swing == null ? new bool[count] : Swinging(mesh);
        var own = Enumerable.Range(0, count).Select(j => !mesh.JointNames[j].Contains('/') && !holds[j] && (Skin.IsPerson(mesh.JointNames[j]) || Named(j) || !person && !swings[j])).ToArray();
        // What hangs on a bone that is none of its body's hangs on the next one that is.
        int Up(int j) { do j = mesh.Parents[j]; while (j >= 0 && !own[j]); return j; }
        var children = Enumerable.Range(0, count).Select(_ => new List<int>()).ToArray();
        for (var j = 0; j < count; j++) if (own[j] && Up(j) is >= 0 and var up) children[up].Add(j);
        var side = mesh.JointNames.Select(BoneSides.Side).ToArray();
        var head = Array.FindIndex(names, n => n == "head");
        if (head < 0) head = Array.FindIndex(mesh.JointNames, n => n.Contains("head", StringComparison.OrdinalIgnoreCase));
        bool Bears(int j, int what) { for (; what >= 0; what = mesh.Parents[what]) if (what == j) return true; return false; }
        float Reach(int j) => children[j].Count == 0 ? 0f : children[j].Max(c => Vector3.Distance(_at[j], _at[c]) + Reach(c));

        // The trunk: from what carries it all to the head; how wide each is by the limbs it bears.
        var trunk = Enumerable.Range(0, count).Where(j => own[j] && head >= 0 && j != head && Bears(j, head) && side[j] == 0).ToArray();
        var wide = new float[count];
        foreach (var j in trunk)
        {
            foreach (var c in children[j].Where(c => side[c] != 0))
            {
                wide[j] = MathF.Max(wide[j], MathF.Abs(Vector3.Dot(_at[c] - _at[j], _left)) * (names[c].Contains("arm", StringComparison.Ordinal) ? 0.85f : 1.25f));
                foreach (var g in children[c]) if (MathF.Abs(Vector3.Dot(_at[g] - _at[j], _left)) is var far && Vector3.Dot(_at[g] - _at[c], _left) is var aside && MathF.Abs(aside) > 0.6f * Vector3.Distance(_at[g], _at[c]) && names[c].Contains("shoulder", StringComparison.Ordinal)) wide[j] = MathF.Max(wide[j], far * 0.8f);
            }
        }
        for (var j = 0; j < count; j++)
        {
            if (!own[j]) continue;
            _joint = j;
            var ink = side[j] > 0 ? Left : side[j] < 0 ? Right : Middle;
            var foot = Foot(j) && side[j] != 0;
            if (names[j] is "lefthand" or "righthand") Hand(j, [.. children[j]], names, ink);
            else if (j == head) Head(j, children[j]);
            else if (foot || Up(j) is >= 0 and var on && Foot(on)) Shoe(j, children[j], foot, ink);
            else if (Array.IndexOf(trunk, j) is >= 0 and var t) Trunk(j, children[j].FirstOrDefault(c => Bears(c, head), children[j][0]), t);
            else if (End(j) is { } end) Limb(_at[j], end, ink);

            bool Foot(int f) => (names[f].Contains("foot", StringComparison.Ordinal) || names[f].Contains("paw", StringComparison.Ordinal) || names[f].Contains("hoof", StringComparison.Ordinal)) && MathF.Abs(_at[f].Y - _ground) < 0.2f * _height;
        }
        _faces = new int[_vertices.Count / 3];
        var faceOf = new int[count];
        Array.Fill(faceOf, -1);
        for (var i = 0; i < faces.Length; i++)
            if (faces[i] >= 0 && Mainly(mesh.Vertices[mesh.Indices[i * 3]]) is var its && faceOf[its] < 0 && its == Mainly(mesh.Vertices[mesh.Indices[i * 3 + 1]]) && its == Mainly(mesh.Vertices[mesh.Indices[i * 3 + 2]])) faceOf[its] = faces[i];
        for (var i = 0; i < _faces.Length; i++) _faces[i] = faceOf[_joints[i * 3]];

        // Where a bone ends: at what goes on from it farthest, else as far as its skin goes; null: nothing hangs on it.
        Vector3? End(int j) => children[j].Count > 0 ? _at[children[j].MaxBy(c => Vector3.Distance(_at[j], _at[c]) + Reach(c))] is var on && Vector3.Distance(on, _at[j]) > 0.004f * _height ? on : null : Tip(j);

        void Trunk(int j, int next, int t)
        {
            var start = Seat(j, next);
            var axis = _at[next] - start;
            if (axis.Length() < 0.004f * _height) return;
            var way = Vector3.Normalize(axis);
            var half = wide[j];
            if (half <= 0f)
            {
                // Between those that bear limbs, or a neck past them.
                var (below, above) = (trunk[..t].LastOrDefault(k => wide[k] > 0f, -1), trunk[(t + 1)..].FirstOrDefault(k => wide[k] > 0f, -1));
                half = below >= 0 && above >= 0 ? 0.8f * MathF.Min(wide[below], wide[above]) : 0.03f * _height;
            }
            // A level back, as an animal's, lies between its legs; an upright one is as wide as they stand.
            var level = MathF.Abs(way.Y) < 0.6f;
            half = Math.Clamp(level ? 0.7f * half : half, 0.02f * _height, 0.2f * _height);
            var aside = Across(_left, way);
            var ahead = Vector3.Cross(aside, way) is var f && Vector3.Dot(f, _front) + 0.01f * f.Y < 0f ? -f : f;
            var bears = children[j].Where(c => side[c] != 0).ToArray();
            var down = bears.Length == 0 ? 0f : MathF.Min(bears.Min(c => Vector3.Dot(_at[c] - start, way)), 0f) - 0.012f * _height;
            if (level && bears.Length > 0) down = MathF.Min(down, -0.8f * half);
            var (from, to) = (start + way * (down + 0.004f * _height), _at[next] - way * 0.004f * _height);
            var deep = (level ? 1f : 0.62f) * half;
            Loft(Middle, Ring(from, aside, ahead, half * 0.92f, deep * 0.95f), Ring(Vector3.Lerp(from, to, 0.6f), aside, ahead, half, deep), Ring(to, aside, ahead, half * 0.8f, deep * 0.8f));
            var chest = bears.Length > 0 && !trunk[(t + 1)..].Any(k => wide[k] > 0f);
            if (chest && way.Y > 0.7f) Plate(Pale, Vector3.Lerp(from, to, 0.55f) + ahead * deep, ahead, aside, 0.6f * half, 0.3f * axis.Length(), 0.006f * _height);
        }

        // Where a trunk's bone begins: at its joint; between what hangs on it where that is far from the joint (a root on the ground).
        Vector3 Seat(int j, int next)
        {
            var legs = children[j].Where(c => side[c] != 0).ToArray();
            if (legs.Length == 0) return _at[j];
            var seat = legs.Aggregate(Vector3.Zero, (sum, c) => sum + _at[c]) / legs.Length;
            if (Vector3.Distance(seat, _at[j]) < 0.2f * _height) return _at[j];
            var tails = children[j].Where(c => side[c] == 0 && c != next).ToArray();
            return tails.Length == 0 ? seat : Vector3.Lerp(seat, tails.Aggregate(Vector3.Zero, (sum, c) => sum + _at[c]) / tails.Length, 0.5f);
        }

        void Head(int j, List<int> on)
        {
            var end = on.Where(c => side[c] == 0).Select(c => (Vector3?)_at[c]).OrderByDescending(p => Vector3.Distance(p!.Value, _at[j])).FirstOrDefault(p => Vector3.Distance(p!.Value, _at[j]) > 0.05f * _height) ?? Tip(j);
            // No head hangs down from its neck.
            if (end is { } low && low.Y < _at[j].Y - 0.7f * Vector3.Distance(low, _at[j])) end = Tip(j, Vector3.UnitY);
            if (end is not { } top) return;
            var (way, tall) = (Vector3.Normalize(top - _at[j]), Vector3.Distance(top, _at[j]));
            var aside = Across(_left, way);
            var ahead = Vector3.Cross(aside, way);
            if (Vector3.Dot(way, _front) > 0.7f)
            {
                // Its head goes ahead of the neck, as an animal's: the visor lies over the eyes, on top. A snout's joint may lie well inside the skull.
                if (Tip(j, way) is { } skull && Vector3.Distance(skull, _at[j]) > tall) (top, tall) = (skull, Vector3.Distance(skull, _at[j]));
                var over = ahead.Y < 0f ? -ahead : ahead;
                Loft(Middle, Ring(_at[j], aside, over, 0.3f * tall, 0.32f * tall), Ring(_at[j] + way * 0.45f * tall, aside, over, 0.3f * tall, 0.3f * tall), Ring(top, aside, over, 0.15f * tall, 0.14f * tall));
                Loft(Dark, Ring(_at[j] + way * 0.42f * tall + over * 0.16f * tall, aside, over, 0.33f * tall, 0.18f * tall), Ring(_at[j] + way * 0.62f * tall + over * 0.12f * tall, aside, over, 0.29f * tall, 0.18f * tall));
                return;
            }
            if (Vector3.Dot(ahead, _front) < 0f) ahead = -ahead;
            var from = _at[j] + ahead * 0.06f * tall;
            Loft(Middle, Ring(from + way * 0.02f * tall, aside, ahead, 0.24f * tall, 0.3f * tall), Ring(from + way * 0.45f * tall, aside, ahead, 0.34f * tall, 0.42f * tall), Ring(from + way * 0.8f * tall, aside, ahead, 0.33f * tall, 0.41f * tall), Ring(from + way * tall, aside, ahead, 0.22f * tall, 0.28f * tall));
            Loft(Dark, Ring(from + way * 0.42f * tall + ahead * 0.27f * tall, aside, ahead, 0.31f * tall, 0.22f * tall), Ring(from + way * 0.66f * tall + ahead * 0.27f * tall, aside, ahead, 0.31f * tall, 0.22f * tall));
        }

        void Hand(int j, int[] on, string[] called, Vector4 ink)
        {
            var left = called[j] == "lefthand";
            var knuckles = on.Where(c => called[c].StartsWith(called[j], StringComparison.Ordinal) && !called[c].Contains("thumb", StringComparison.Ordinal)).ToArray();
            var end = knuckles.Length > 0 ? knuckles.Aggregate(Vector3.Zero, (sum, c) => sum + _at[c]) / knuckles.Length : Tip(j);
            if (end is not { } to) return;
            var (way, length) = (Vector3.Normalize(to - _at[j]), Vector3.Distance(to, _at[j]));
            int Finger(string which) => Array.Find(knuckles, c => called[c].Contains(which, StringComparison.Ordinal)) is var c && c > 0 ? c : -1;
            var (index, small) = (Finger("index"), Finger("pinky") is >= 0 and var little ? little : Finger("ring"));
            // Without knuckles: to the body where the arm hangs, down where it is held out.
            var palm = index >= 0 && small >= 0 ? Vector3.Cross(_at[index] - _at[j], _at[small] - _at[j]) * (left ? -1f : 1f) : _left * (left ? -1f : 1f) - Vector3.UnitY;
            palm = Across(palm, way);
            var thumb = Vector3.Cross(palm, way);
            var half = knuckles.Length > 1 ? MathF.Max(knuckles.Max(c => MathF.Abs(Vector3.Dot(_at[c] - to, thumb))) * 1.25f, 0.3f * length) : 0.36f * length;
            var thick = 0.32f * half;
            // As far as its farthest knuckle, and out to where a thumb begins.
            var far = knuckles.Length > 0 ? knuckles.Max(c => Vector3.Dot(_at[c] - _at[j], way)) : length;
            Loft(ink, Ring(_at[j], thumb, palm, half * 0.75f, thick), Ring(_at[j] + way * far, thumb, palm, half, thick));
            foreach (var c in on.Where(c => called[c].Contains("thumb", StringComparison.Ordinal))) Limb(_at[j] + way * 0.15f * length, _at[c], ink);
            Plate(Pale, Vector3.Lerp(_at[j], to, 0.52f) + palm * thick, palm, thumb, 0.82f * half, 0.42f * length, 0.5f * thick);
        }

        void Shoe(int j, List<int> on, bool foot, Vector4 ink)
        {
            var end = on.Count > 0 ? on.Select(c => _at[c]).MaxBy(p => Vector3.Dot(p - _at[j], _front)) : Tip(j, _front);
            if (end is not { } to) return;
            var ahead = Motion.Flat(to - _at[j]);
            if (ahead.Length() < 0.004f * _height) return;
            var length = ahead.Length();
            ahead = Vector3.Normalize(ahead);
            var aside = Vector3.Cross(Vector3.UnitY, ahead);
            // The sole is as low as the skin of it, a toe at the foot's height.
            var skin = _skin[j].Count > 0 ? _skin[j].Min(p => p.Y) : _ground;
            var sole = MathF.Min(skin, _at[j].Y - 0.004f * _height);
            var half = 0.026f * _height;
            Vector3 At(float along, float y) => new Vector3(_at[j].X, y, _at[j].Z) + ahead * along;
            Vector3[] Slab(float along, float bottom, float top) => [At(along, bottom) - aside * half, At(along, bottom) + aside * half, At(along, top) + aside * half * 0.8f, At(along, top) - aside * half * 0.8f];
            if (foot) Loft(ink, Slab(-0.3f * length, sole, MathF.Min(_at[j].Y, sole + 0.05f * _height)), Slab(0f, sole, _at[j].Y), Slab(0.35f * length, sole, MathF.Min(_at[j].Y, sole + 0.06f * _height)), Slab(length, sole, on.Count == 0 ? sole + 0.02f * _height : MathF.Max(MathF.Min(to.Y, _at[j].Y), sole + 0.012f * _height)));
            else Loft(ink, Slab(0.02f * length, sole, MathF.Max(_at[j].Y, sole + 0.012f * _height)), Slab(length, sole, sole + 0.01f * _height));
        }
    }

    // As far as the skin on a joint goes, the way most of it lies.
    private Vector3? Tip(int joint, Vector3? along = null)
    {
        var skin = _skin[joint];
        if (skin.Count < 3) return null;
        var middle = skin.Aggregate(Vector3.Zero, (a, b) => a + b) / skin.Count;
        var way = along ?? middle - _at[joint];
        if (way.Length() < 0.002f * _height) way = -Vector3.UnitY;
        way = Vector3.Normalize(way);
        var far = skin.Max(p => Vector3.Dot(p - _at[joint], way));
        return far > 0.004f * _height ? _at[joint] + way * far : null;
    }

    private static bool[] Swinging(SkinnedMesh mesh)
    {
        var swings = new bool[mesh.JointCount];
        foreach (var bone in mesh.Swing!.Bones) for (var j = 0; j < swings.Length; j++) for (var up = j; up >= 0 && !swings[j]; up = mesh.Parents[up]) swings[j] = up == bone.Joint;
        return swings;
    }

    private static Vector3 Across(Vector3 way, Vector3 axis)
    {
        var across = way - axis * Vector3.Dot(way, axis);
        if (across.LengthSquared() < 1e-3f * way.LengthSquared()) across = (MathF.Abs(axis.Y) < 0.7f ? Vector3.UnitY : Vector3.UnitZ) is var other ? other - axis * Vector3.Dot(other, axis) : across;
        return Vector3.Normalize(across);
    }

    // ---- solids ----

    private void Limb(Vector3 from, Vector3 to, Vector4 ink)
    {
        var (way, length) = (Vector3.Normalize(to - from), Vector3.Distance(from, to));
        var half = Math.Clamp(0.13f * length, 0.0045f * _height, 0.032f * _height);
        half = MathF.Min(half, 0.4f * length);
        var (u, v) = (Across(_front, way), Vector3.Zero);
        v = Vector3.Cross(way, u);
        var gap = MathF.Min(0.004f * _height, 0.05f * length);
        // A ball where it turns, then the bone, thickest a third of the way.
        Loft(Middle, [.. new[] { -0.8f, -0.3f, 0.3f, 0.8f }.Select(t => Ring(from + way * t * half * 0.95f, u, v, MathF.Sqrt(1f - t * t) * half * 0.95f, MathF.Sqrt(1f - t * t) * half * 0.95f))]);
        Loft(ink, Ring(from + way * (gap + 0.3f * half), u, v, 0.8f * half, 0.8f * half), Ring(from + way * 0.3f * length, u, v, half, half), Ring(to - way * gap, u, v, 0.62f * half, 0.62f * half));
    }

    // Eight corners: a square with its own cut off.
    private static Vector3[] Ring(Vector3 at, Vector3 u, Vector3 v, float a, float b)
    {
        const float Cut = 0.55f;
        return [at + u * a + v * b * Cut, at + u * a * Cut + v * b, at - u * a * Cut + v * b, at - u * a + v * b * Cut, at - u * a - v * b * Cut, at - u * a * Cut - v * b, at + u * a * Cut - v * b, at + u * a - v * b * Cut];
    }

    private void Plate(Vector4 ink, Vector3 middle, Vector3 outward, Vector3 u, float a, float b, float thick)
    {
        var v = Vector3.Cross(outward, u);
        Loft(ink, Ring(middle - outward * thick, u, v, a, b), Ring(middle + outward * thick, u, v, a * 0.92f, b * 0.92f));
    }

    private void Loft(Vector4 ink, params Vector3[][] rings)
    {
        _middle = rings.SelectMany(r => r).Aggregate(Vector3.Zero, (a, b) => a + b) / rings.Sum(r => r.Length);
        for (var r = 0; r + 1 < rings.Length; r++)
            for (var i = 0; i < rings[r].Length; i++)
            {
                var n = (i + 1) % rings[r].Length;
                Face(ink, rings[r][i], rings[r][n], rings[r + 1][n]);
                Face(ink, rings[r][i], rings[r + 1][n], rings[r + 1][i]);
            }
        foreach (var cap in new[] { rings[0], rings[^1] }) for (var i = 1; i + 1 < cap.Length; i++) Face(ink, cap[0], cap[i], cap[i + 1]);
    }

    private void Face(Vector4 ink, Vector3 a, Vector3 b, Vector3 c)
    {
        var normal = Vector3.Cross(b - a, c - a);
        if (normal.LengthSquared() < 1e-16f) return;
        if (Vector3.Dot(normal, (a + b + c) / 3f - _middle) < 0f) (b, c, normal) = (c, b, -normal);
        normal = Vector3.Normalize(normal);
        foreach (var p in new[] { a, b, c })
        {
            _vertices.Add(new MeshVertex3D(p, normal, Vector4.Zero, default, ink));
            _joints.Add(_joint);
        }
    }
}
