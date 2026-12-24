//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A rig's bones over the mesh editor's view, as Cascadeur draws a skeleton: joint to joint, flat
//  and solid. A round, solid dot at every bone's head (PointMesh3D: no rim, no shading), and a
//  thin solid line of a constant width in pixels (LineMesh3D: no halo) from every bone's head to
//  each child's head: a hand with five fingers gets five lines from the hand's joint to each
//  finger's root, whatever the hand's own length and direction. A chain end (IsLeaf) also gets its
//  own line, head to tail (Y along the bone for its length), and a smaller dot at its tail, so a
//  fingertip, the head's top or the weapon bone shows its length. Built once per rig; a pose
//  (MeshPose's world matrices) rewrites the instances in place (Write), nothing rebuilt.
//
//  Dot sizes (IsMajor): a root or a branch point (two or more lines leave it: the pelvis, the
//  chest, a hand) gets the large dot, every other joint the small one, a chain end's tail a
//  smaller one still.
//
//  Chain end: a bone with no child whose rest head is away from its own (IsLinked). A child on
//  its parent's head (a prop's root bone on the bone that holds it: arms' `rifle/weapon` on
//  `weapon`, bound by parenting, ResolveProps) gets no line from it, and leaves `weapon` a chain
//  end that shows its length.
//
//  Ownership: the line from a parent's head to a child's head is the parent's (its extent), as
//  is a chain end's own line. A bone's look (below) colours its dot and its outgoing lines; a
//  hidden bone (a held prop the outliner hides) draws neither, and a line into a hidden child is
//  hidden too. Places are kept: a slot a joint in each pass, its two lines (the one into it from
//  its parent, drawn in its parent's look, and its own) and its two dots.
//
//  Looks (MeshBoneLook, one rule for "the" bone of every mode: Animate's selected bone, at Rest
//  too, weight paint's bone, Ragdoll's selected bone, View's outliner-highlighted bone, all
//  MeshEditor.ChosenBone), every one flat and solid:
//    plain     Cascadeur's green (BoneColor, a little lighter), lines and dots.
//    keyed     a bone with an edit on the frame shown (Animate): its lines and dot in Blender's
//              selected-keyframe orange (#FFBE33, KeyedColor).
//    selected  the chosen bone: its lines and dot in Blender's selected pose bone blue (#50C8FF,
//              SelectedColor), the lines thicker, the dot a size up.
//    selected + keyed  the selected look, its dot orange: still reads as the selection.
//  Draw order: every line under every dot (a line ends at a dot's centre), each in passes: the
//  plain bones', then the keyed ones', then the selected one's, so a bone lying on another (the
//  prop's root on the bone that holds it) never hides the look of the one chosen.
//
//  In front (on by default): drawn where the mesh hides them too, full strength
//  (OverlayView3D.SeeThrough). Off: the lines depth-tested against the surface like the edit
//  overlay, the dots still on top, dimmer where the mesh hides them (DotsBehindFade).
//
//  Picking (Pick): the dot nearest the click within DotPickPixels first (a joint's dot picks the
//  bone whose head it is, a chain end's tail dot that bone), else the line nearest within
//  LinePickPixels, which picks its owner (a parent-to-child line the parent); a tie keeps the bone
//  first in the rig, so a prop's root bone lying on the bone that holds it picks the holder.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public enum MeshBoneLook { Plain, Keyed, Selected, SelectedKeyed }

// One pass of bones (plain, keyed or selected), a slot a joint: its two lines (Lines[2 * slot]
// the link into it from its parent's head, in its parent's look, so in its parent's pass;
// Lines[2 * slot + 1] its own, head to tail, a chain end's only) and its head and tail dots
// (Dots[2 * slot] the head, Dots[2 * slot + 1] the tail).
public sealed class MeshBonePass
{
    public int Slots { get; }
    public LineInstance3D[] Lines { get; }
    public PointInstance3D[] Dots { get; }

    public MeshBonePass(int slots)
    {
        Slots = slots;
        Lines = new LineInstance3D[slots * 2];
        Dots = new PointInstance3D[slots * 2];
    }

    public static int LinkIndex(int slot) => slot * 2;
    public static int LineIndex(int slot) => slot * 2 + 1;

    public bool LinkShown(int slot) => Lines[slot * 2].A.W >= 0;
    public bool LineShown(int slot) => Lines[slot * 2 + 1].A.W >= 0;
    public bool HeadShown(int slot) => Dots[slot * 2].Position.W >= 0;
    public bool TailShown(int slot) => Dots[slot * 2 + 1].Position.W >= 0;
    // The bone itself drawn in this pass (its dot, its own line); the link into it is its parent's.
    public bool Shown(int slot) => HeadShown(slot) || LineShown(slot);

    public void Hide(int slot)
    {
        for (var k = slot * 2; k < slot * 2 + 2; k++)
        {
            Lines[k] = new LineInstance3D(default, default, default, LineInstance3D.HiddenWidth);
            Dots[k] = new PointInstance3D(default, default, PointInstance3D.HiddenDiameter);
        }
    }
}

// The instances of a rig's bones (CPU only; MeshBoneOverlay puts them on the GPU): three passes
// (plain, keyed, selected) of a slot a joint each. A bone's dot and own line are in its look's
// pass, the link into it in its parent's look's pass; hidden everywhere else (places kept).
public sealed class MeshBoneInstances
{
    // Cascadeur's skeleton green, lightened (theirs, #0D4A17, vanishes where a bone leaves the
    // mesh over the dark background): the plain bones' lines and dots.
    public static readonly Color BoneColor = Color.FromRgb(0x1E7A2E);
    // Blender's selected pose bone (`bone_pose`): the chosen bone's lines and dot.
    public static readonly Color SelectedColor = Color.FromRgb(0x50C8FF);
    // Blender's selected keyframe: a bone with an edit on the frame shown (Animate mode).
    public static readonly Color KeyedColor = Color.FromRgb(0xFFBE33);

    // Sizes in pixels (times View3D.PixelSize).
    public const float LinePixels = 1.5f;
    public const float DotPixels = 8f;                  // a joint
    public const float MajorDotPixels = 14f;            // a root or a branch point
    public const float TailDotPixels = 6f;              // a chain end's tail
    public const float SelectedLinePixels = 3f;
    public const float SelectedDotPixels = 12f;         // each a size up
    public const float SelectedMajorDotPixels = 18f;
    public const float SelectedTailDotPixels = 8f;

    // A click's reach (times View3D.PixelSize): from a dot's centre, from a line.
    public const float DotPickPixels = 7f;
    public const float LinePickPixels = 5f;

    // A child's rest head nearer its parent's than this (metres) is on it: no line between them.
    public const float OnHeadDistance = 1e-4f;

    public int JointCount { get; }
    public MeshBonePass Plain { get; }
    public MeshBonePass Keyed { get; }
    public MeshBonePass Selected { get; }
    // The joint in the selected pass (-1: none, or hidden).
    public int SelectedShown { get; private set; } = -1;

    private Rig? _shapeRig;
    private bool[] _leaf = [];
    private bool[] _linked = [];
    private bool[] _major = [];

    public MeshBoneInstances(int jointCount)
    {
        JointCount = jointCount;
        Plain = new MeshBonePass(jointCount);
        Keyed = new MeshBonePass(jointCount);
        Selected = new MeshBonePass(jointCount);
    }

    public static MeshBoneLook LookOf(bool selected, bool keyed) =>
        selected ? keyed ? MeshBoneLook.SelectedKeyed : MeshBoneLook.Selected : keyed ? MeshBoneLook.Keyed : MeshBoneLook.Plain;

    public static bool IsSelected(MeshBoneLook look) => look is MeshBoneLook.Selected or MeshBoneLook.SelectedKeyed;

    // A look's colours: its lines, its dots.
    public static (Color Line, Color Dot) ColorsOf(MeshBoneLook look) => look switch
    {
        MeshBoneLook.Keyed => (KeyedColor, KeyedColor),
        MeshBoneLook.Selected => (SelectedColor, SelectedColor),
        MeshBoneLook.SelectedKeyed => (SelectedColor, KeyedColor),
        _ => (BoneColor, BoneColor),
    };

    // A look's sizes in pixels: the line, a joint's dot, a root's or branch point's, a tail's.
    public static (float Line, float Dot, float MajorDot, float TailDot) PixelsOf(MeshBoneLook look) =>
        IsSelected(look)
            ? (SelectedLinePixels, SelectedDotPixels, SelectedMajorDotPixels, SelectedTailDotPixels)
            : (LinePixels, DotPixels, MajorDotPixels, TailDotPixels);

    // A chain end: no child away from its head, so it draws its own line, head to tail, and a dot
    // at its tail (when it has length).
    public bool IsLeaf(int joint) => (uint)joint < (uint)_leaf.Length && _leaf[joint];
    // A joint with a line into it from its parent's head (it has a parent and its rest head is away
    // from the parent's).
    public bool IsLinked(int joint) => (uint)joint < (uint)_linked.Length && _linked[joint];
    // A root or a branch point (two or more lines leave it): the large dot.
    public bool IsMajor(int joint) => (uint)joint < (uint)_major.Length && _major[joint];

    // The rig's chain ends, links and major joints (all from the rest pose: a pose moving a child
    // off its parent's head, or onto it, changes nothing).
    public static void Shape(Rig rig, Span<bool> leaf, Span<bool> linked, Span<bool> major)
    {
        leaf.Fill(true);
        linked.Clear();
        major.Clear();
        Span<byte> lines = stackalloc byte[rig.JointCount];
        for (var j = 0; j < rig.JointCount; j++)
        {
            var parent = rig.Parents[j];
            if ((uint)parent >= (uint)rig.JointCount)
            {
                major[j] = true;
                continue;
            }
            if (Vector3.Distance(rig.RestModel[parent].Translation, rig.RestModel[j].Translation) <= OnHeadDistance) continue;
            linked[j] = true;
            leaf[parent] = false;
            if (++lines[parent] >= 2) major[parent] = true;
        }
    }

    // The bones where world puts them (one model-space matrix per joint, Y along the bone; the
    // rest pose past its end). selected: the chosen joint (-1: none). keyed, hidden: per joint
    // (shorter: the rest not). pixel: View3D.PixelSize.
    public void Write(Rig rig, ReadOnlySpan<Matrix4x4> world, int selected, ReadOnlySpan<bool> keyed, ReadOnlySpan<bool> hidden, int pixel)
    {
        var count = Math.Min(rig.JointCount, JointCount);
        UpdateShape(rig);
        SelectedShown = -1;
        for (var j = 0; j < count; j++)
        {
            Plain.Hide(j);
            Keyed.Hide(j);
            Selected.Hide(j);
        }
        for (var j = 0; j < count; j++)
        {
            if (At(hidden, j)) continue;
            var look = LookOf(j == selected, At(keyed, j));
            if (IsSelected(look)) SelectedShown = j;
            var m = j < world.Length ? world[j] : rig.RestModel[j];
            var length = rig.Lengths[j];
            var head = m.Translation;
            var tail = Vector3.Transform(new Vector3(0f, length, 0f), m);
            WriteJoint(PassOf(look), j, look, head, tail, length > 0 && IsLeaf(j), IsMajor(j), pixel);

            // The line into it from its parent's head: the parent's, in the parent's look.
            var parent = rig.Parents[j];
            if (!IsLinked(j) || parent >= count || At(hidden, parent)) continue;
            var parentLook = LookOf(parent == selected, At(keyed, parent));
            var parentHead = (parent < world.Length ? world[parent] : rig.RestModel[parent]).Translation;
            WriteLink(PassOf(parentLook), j, parentLook, parentHead, head, pixel);
        }
    }

    private static bool At(ReadOnlySpan<bool> flags, int joint) => (uint)joint < (uint)flags.Length && flags[joint];

    private MeshBonePass PassOf(MeshBoneLook look) => look switch
    {
        MeshBoneLook.Plain => Plain,
        MeshBoneLook.Keyed => Keyed,
        _ => Selected,
    };

    private void UpdateShape(Rig rig)
    {
        if (ReferenceEquals(rig, _shapeRig) && _leaf.Length == rig.JointCount) return;
        _shapeRig = rig;
        _leaf = new bool[rig.JointCount];
        _linked = new bool[rig.JointCount];
        _major = new bool[rig.JointCount];
        Shape(rig, _leaf, _linked, _major);
    }

    // The bone's head dot, and a chain end's own line and tail dot (ownLine: it has length).
    private static void WriteJoint(MeshBonePass pass, int slot, MeshBoneLook look, Vector3 head, Vector3 tail, bool ownLine, bool major, int pixel)
    {
        var (line, dot) = ColorsOf(look);
        var size = PixelsOf(look);
        pass.Lines[MeshBonePass.LineIndex(slot)] = new LineInstance3D(head, tail, line, ownLine ? size.Line * pixel : LineInstance3D.HiddenWidth);
        pass.Dots[slot * 2] = new PointInstance3D(head, dot, (major ? size.MajorDot : size.Dot) * pixel);
        pass.Dots[slot * 2 + 1] = new PointInstance3D(tail, dot, ownLine ? size.TailDot * pixel : PointInstance3D.HiddenDiameter);
    }

    // The line from the parent's head (from) into the joint's (to), in the parent's look.
    private static void WriteLink(MeshBonePass pass, int slot, MeshBoneLook look, Vector3 from, Vector3 to, int pixel)
    {
        var (line, _) = ColorsOf(look);
        pass.Lines[MeshBonePass.LinkIndex(slot)] = new LineInstance3D(from, to, line, PixelsOf(look).Line * pixel);
    }

    // ---- picking ----

    // A bone where the view shows it, in view pixels: its head dot (where Head is, when HeadShown),
    // the link into it from its parent's head (LinkA to LinkB, cut at the near plane, when
    // LinkShown; it picks Parent), its own line (A to B, when LineShown: a chain end's) and its
    // tail dot (Tail, when TailShown). Hidden bones are left out by their caller (Shown false), and
    // so are links into them or from a hidden parent (LinkShown false).
    public struct Screen
    {
        public bool Shown;
        public bool HeadShown;
        public Vector2 Head;
        public int Parent;
        public bool LinkShown;
        public Vector2 LinkA;
        public Vector2 LinkB;
        public bool LineShown;
        public Vector2 A;
        public Vector2 B;
        public bool TailShown;
        public Vector2 Tail;
    }

    // The bone under a click at `at`: the nearest dot within dotReach, else the nearest line
    // within lineReach (a link picks its parent, the bone's own line the bone); a tie keeps the
    // bone first in the list. -1: none.
    public static int Pick(ReadOnlySpan<Screen> bones, Vector2 at, float dotReach, float lineReach)
    {
        var best = -1;
        var bestDistance = dotReach;
        for (var j = 0; j < bones.Length; j++)
        {
            ref readonly var b = ref bones[j];
            if (!b.Shown) continue;
            if (b.HeadShown) Closer(j, Vector2.Distance(at, b.Head), ref best, ref bestDistance);
            if (b.TailShown) Closer(j, Vector2.Distance(at, b.Tail), ref best, ref bestDistance);
        }
        if (best >= 0) return best;
        bestDistance = lineReach;
        for (var j = 0; j < bones.Length; j++)
        {
            ref readonly var b = ref bones[j];
            if (!b.Shown) continue;
            if (b.LinkShown && (uint)b.Parent < (uint)bones.Length) Closer(b.Parent, SegmentDistance(at, b.LinkA, b.LinkB), ref best, ref bestDistance);
            if (b.LineShown) Closer(j, SegmentDistance(at, b.A, b.B), ref best, ref bestDistance);
        }
        return best;
    }

    private static void Closer(int joint, float distance, ref int best, ref float bestDistance)
    {
        if (distance > bestDistance || distance == bestDistance && best >= 0 && best < joint) return;
        best = joint;
        bestDistance = distance;
    }

    public static float SegmentDistance(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        var length = ab.LengthSquared();
        var t = length > 1e-12f ? Math.Clamp(Vector2.Dot(p - a, ab) / length, 0f, 1f) : 0f;
        return Vector2.Distance(p, a + ab * t);
    }
}

internal sealed class MeshBoneOverlay : IDisposable
{
    // After the mesh's own overlay (its edges 0, dots 1): every line under every dot; the plain
    // bones' lines at LineOrder, the keyed and then the selected ones' at TopLineOrder, the plain
    // dots at PointOrder, the keyed and then the selected ones' at TopOrder (submission order
    // within an order).
    public const ushort LineOrder = 3;
    public const ushort TopLineOrder = 4;
    public const ushort PointOrder = 5;
    public const ushort TopOrder = 6;
    // Bones in front off: the share of the dots' alpha taken away where the mesh hides them.
    public const float DotsBehindFade = 0.5f;
    // Blender's `bone_pose_active`: the active socket's dot (MeshSocketOverlay).
    public static readonly Color ActiveColor = Color.FromRgb(0x8CFFFF);
    public static readonly Color SelectedColor = MeshBoneInstances.SelectedColor;
    public static readonly Color KeyedColor = MeshBoneInstances.KeyedColor;

    // A pass on the GPU.
    private sealed class PassMeshes(string name, MeshBonePass pass) : IDisposable
    {
        private LineMesh3D? _lines = LineMesh3D.Create($"MeshBoneOverlay {name} lines", pass.Lines);
        private PointMesh3D? _dots = PointMesh3D.Create($"MeshBoneOverlay {name} dots", pass.Dots);

        public int LineCount => _lines?.SegmentCount ?? 0;

        public bool CanUpdate => _lines is not { CanUpdate: false } && _dots is not { CanUpdate: false };

        public void Update()
        {
            _lines?.Update(0, pass.Lines);
            _dots?.Update(0, pass.Dots);
        }

        public void DrawLines(View3D view, bool inFront, ushort order) =>
            view.DrawLines(_lines, MeshBoneInstances.LinePixels * View3D.PixelSize, seeThrough: inFront, order: order);

        public void DrawPoints(View3D view, bool inFront, ushort order) =>
            view.DrawPoints(_dots, MeshBoneInstances.DotPixels * View3D.PixelSize, seeThrough: true, order: order, behindFade: inFront ? null : DotsBehindFade);

        public void Dispose()
        {
            if (_lines != null) MeshPreviewRenderer.Retire(_lines);
            if (_dots != null) MeshPreviewRenderer.Retire(_dots);
            _lines = null;
            _dots = null;
        }
    }

    private Rig? _rig;
    private MeshBoneInstances? _instances;
    private PassMeshes? _plain;
    private PassMeshes? _keyedPass;
    private PassMeshes? _selected;
    private int _revision = -1;
    private int _active = -1;
    private int _pixel;
    private bool[] _keyed = [];
    private int _keyedRevision = int.MinValue;
    private bool[] _hidden = [];
    private int _hiddenRevision = int.MinValue;

    public int BoneCount => _rig?.JointCount ?? 0;
    // The line slots on the GPU a pass (two a bone: the link into it, its own; places kept when hidden).
    public int SegmentCount => _plain?.LineCount ?? 0;
    // The lines drawn (links and chain ends' own lines, every pass).
    public int DrawnLines
    {
        get
        {
            if (_instances == null) return 0;
            var n = 0;
            for (var j = 0; j < _instances.JointCount; j++)
            {
                foreach (var pass in (ReadOnlySpan<MeshBonePass>)[_instances.Plain, _instances.Keyed, _instances.Selected])
                {
                    if (pass.LinkShown(j)) n++;
                    if (pass.LineShown(j)) n++;
                }
            }
            return n;
        }
    }
    public int Updates { get; private set; }
    public int Active => _active;
    public bool IsKeyed(int joint) => (uint)joint < (uint)_keyed.Length && _keyed[joint];
    public bool IsHidden(int joint) => (uint)joint < (uint)_hidden.Length && _hidden[joint];
    public bool IsLeaf(int joint) => _instances?.IsLeaf(joint) ?? false;
    public bool IsLinked(int joint) => _instances?.IsLinked(joint) ?? false;
    public MeshBoneLook LookOf(int joint) => MeshBoneInstances.LookOf(joint >= 0 && joint == _active, IsKeyed(joint));

    // The bones where world puts them (one model-space matrix per joint, Y along the bone);
    // revision: a change rewrites the instances (before the first draw of the frame).
    // active: the joint drawn selected (-1: none).
    // keyed: the joints drawn as keyed (empty: none), changed when keyedRevision is.
    // hidden: the joints not drawn (empty: none), changed when hiddenRevision is.
    public void Prepare(Rig? rig, ReadOnlySpan<Matrix4x4> world, int revision, int active = -1, ReadOnlySpan<bool> keyed = default, int keyedRevision = 0,
        ReadOnlySpan<bool> hidden = default, int hiddenRevision = 0)
    {
        if (hiddenRevision != _hiddenRevision || hidden.Length != _hidden.Length)
        {
            _hidden = hidden.ToArray();
            _hiddenRevision = hiddenRevision;
            _revision = int.MinValue;
        }
        if (active != _active)
        {
            _active = active;
            _revision = int.MinValue;
        }
        if (keyedRevision != _keyedRevision || keyed.Length != _keyed.Length)
        {
            _keyed = keyed.ToArray();
            _keyedRevision = keyedRevision;
            _revision = int.MinValue;
        }
        var pixel = View3D.PixelSize;
        if (pixel != _pixel)
        {
            _pixel = pixel;
            _revision = int.MinValue;
        }
        if (!ReferenceEquals(rig, _rig))
        {
            Release();
            _rig = rig;
            _revision = -1;
            if (rig != null && rig.JointCount > 0)
            {
                var instances = _instances = new MeshBoneInstances(rig.JointCount);
                instances.Write(rig, world, _active, _keyed, _hidden, _pixel);
                _plain = new PassMeshes("plain", instances.Plain);
                _keyedPass = new PassMeshes("keyed", instances.Keyed);
                _selected = new PassMeshes("selected", instances.Selected);
                _revision = revision;
            }
        }
        if (rig == null || _instances == null || _revision == revision || world.Length < rig.JointCount) return;
        if (_plain is { CanUpdate: false } || _keyedPass is { CanUpdate: false } || _selected is { CanUpdate: false }) return;
        _instances.Write(rig, world, _active, _keyed, _hidden, _pixel);
        _plain?.Update();
        _keyedPass?.Update();
        _selected?.Update();
        _revision = revision;
        Updates++;
    }

    public void Draw(View3D view, bool inFront)
    {
        if (_plain == null) return;
        // Every line, then every dot; keyed and then selected over the plain ones, in submission
        // order within their order.
        _plain.DrawLines(view, inFront, LineOrder);
        _keyedPass?.DrawLines(view, inFront, TopLineOrder);
        _selected?.DrawLines(view, inFront, TopLineOrder);
        _plain.DrawPoints(view, inFront, PointOrder);
        _keyedPass?.DrawPoints(view, inFront, TopOrder);
        _selected?.DrawPoints(view, inFront, TopOrder);
    }

    private void Release()
    {
        _plain?.Dispose();
        _keyedPass?.Dispose();
        _selected?.Dispose();
        _plain = _keyedPass = _selected = null;
        _instances = null;
    }

    public void Dispose()
    {
        Release();
        _rig = null;
    }
}
