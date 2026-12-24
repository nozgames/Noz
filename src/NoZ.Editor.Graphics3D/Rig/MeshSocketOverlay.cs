//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A rigged mesh's sockets over the mesh editor's view (docs/MeshFormat.md, "Sockets on
//  bones"), where the pose shown puts them: a socket on a bone is its frame relative to the
//  bone's rest frame times the bone's posed matrix, so it follows the clip in View, Animate and
//  the pose preview; one on no bone stays in model space. Built once per socket list and rig; a
//  pose rewrites the instances in place (Prepare), nothing rebuilt. A static mesh's sockets (no
//  rig) are all in model space. One look per socket (MeshSocketLook):
//
//    own         the mesh's own socket: a dot at its origin and its three axes as short lines
//                (X red, Y green, Z blue, Blender's axis colours), AxisPixels long on screen
//                whatever the zoom (MeshSocketScale: the view's size of a pixel at the socket's
//                depth), so a socket on a small part doesn't reach past it.
//    own active  the outliner's highlighted (or Rest's selected) one: its dot larger, in the
//                bones' active colour.
//    prop        a held prop's socket (`rifle/scope/aim`, nested props' too), composed through
//                the prop's frame: it can't be moved here (its file is where it is edited), so a
//                small light grey dot in a thin dark ring, no axes: where it is, not which way.
//    prop active the highlighted prop socket: the active colour at the own dot's size, still in
//                its ring and without axes.
//
//  Draw order: the own sockets' axes, the prop sockets' rings and dots, then the own sockets'
//  dots, so an own socket on a prop's (a prop's mount on the socket it is bound to) keeps its
//  look. Sockets are read-only in the view (Rest moves the mesh's own; the text edits any).
//  Hidden sockets (a held prop the outliner hides) keep their place and draw nothing.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public enum MeshSocketLook { Own, OwnActive, Prop, PropActive }

// The instances of a mesh's sockets (CPU only; MeshSocketOverlay puts them on the GPU): three
// axis lines a socket, and a dot a socket in each of the passes (prop rings, prop dots, own
// dots); a socket not in a pass is hidden there (its place kept).
public sealed class MeshSocketInstances
{
    public static readonly Color AxisX = Color.FromRgb(0xFF3352);
    public static readonly Color AxisY = Color.FromRgb(0x8BDC00);
    public static readonly Color AxisZ = Color.FromRgb(0x2890FF);
    public static readonly Color DotColor = Color.FromRgb(0xFFDD33);
    // Blender's `bone_pose_active` (MeshBoneOverlay.ActiveColor): the highlighted socket's dot.
    public static readonly Color ActiveColor = MeshBoneOverlay.ActiveColor;
    // A prop's socket: light grey (reads on the dark background) in a near-black ring (reads on
    // a light gun).
    public static readonly Color PropColor = Color.FromRgb(0xC8C8C8);
    public static readonly Color PropRingColor = Color.FromRgb(0x141414);

    // Sizes in pixels (times View3D.PixelSize): the own sockets' plain dot and axes are the draws'.
    public const float AxisPixels = 22f;
    public const float LinePixels = 2f;
    public const float DotPixels = 6f;
    public const float ActiveDotPixels = 9f;
    public const float PropDotPixels = 4.5f;
    public const float PropRingPixels = 7f;
    public const float PropActiveDotPixels = 8f;
    public const float PropActiveRingPixels = 11f;

    public int Count { get; }
    public LineInstance3D[] Lines { get; }          // three a socket: X, Y, Z
    public PointInstance3D[] PropRings { get; }
    public PointInstance3D[] PropDots { get; }
    public PointInstance3D[] Dots { get; }          // the own sockets'
    public Matrix4x4[] Model { get; }               // each socket's frame where last written

    public MeshSocketInstances(int count)
    {
        Count = count;
        Lines = new LineInstance3D[count * 3];
        PropRings = new PointInstance3D[count];
        PropDots = new PointInstance3D[count];
        Dots = new PointInstance3D[count];
        Model = new Matrix4x4[count];
    }

    public static MeshSocketLook LookOf(bool prop, bool active) =>
        prop ? active ? MeshSocketLook.PropActive : MeshSocketLook.Prop
             : active ? MeshSocketLook.OwnActive : MeshSocketLook.Own;

    // The dot's colour and diameter, and its ring's (0: the draw's size; ring colour default: none).
    public static (Color Dot, float DotPixels, Color Ring, float RingPixels) StyleOf(MeshSocketLook look) => look switch
    {
        MeshSocketLook.OwnActive => (ActiveColor, ActiveDotPixels, default, 0f),
        MeshSocketLook.Prop => (PropColor, PropDotPixels, PropRingColor, PropRingPixels),
        MeshSocketLook.PropActive => (ActiveColor, PropActiveDotPixels, PropRingColor, PropActiveRingPixels),
        _ => (DotColor, 0f, default, 0f),
    };

    public static bool HasAxes(MeshSocketLook look) => look is MeshSocketLook.Own or MeshSocketLook.OwnActive;

    // The sockets where world puts their bones (joints: each socket's joint, -1 on none; world
    // short of a joint: the rig's rest). scale: the view's pixel at a point (the axes' length);
    // active: the highlighted socket (-1: none); hidden: the sockets not drawn (empty: none);
    // pixel: View3D.PixelSize.
    public void Write(List<MeshSocket> sockets, Rig? rig, ReadOnlySpan<int> joints, ReadOnlySpan<Matrix4x4> world,
        in MeshSocketScale scale, int active, ReadOnlySpan<bool> hidden, int pixel)
    {
        for (var i = 0; i < Count; i++)
        {
            var socket = sockets[i];
            var joint = joints[i];
            var m = socket.Local;
            if (joint >= 0) m *= joint < world.Length ? world[joint] : rig!.RestModel[joint];
            Model[i] = m;
            var origin = m.Translation;
            var shown = !((uint)i < (uint)hidden.Length && hidden[i]);
            var look = LookOf(socket.Prop != null, i == active);
            var axes = shown && HasAxes(look);
            var width = axes ? 0f : LineInstance3D.HiddenWidth;
            var axisLength = AxisPixels * pixel * scale.At(origin);
            Lines[i * 3] = new LineInstance3D(origin, Vector3.Transform(new Vector3(axisLength, 0, 0), m), AxisX, width);
            Lines[i * 3 + 1] = new LineInstance3D(origin, Vector3.Transform(new Vector3(0, axisLength, 0), m), AxisY, width);
            Lines[i * 3 + 2] = new LineInstance3D(origin, Vector3.Transform(new Vector3(0, 0, axisLength), m), AxisZ, width);

            var (dot, dotPixels, ring, ringPixels) = StyleOf(look);
            var prop = socket.Prop != null;
            var hiddenDot = new PointInstance3D(origin, dot, PointInstance3D.HiddenDiameter);
            var drawn = new PointInstance3D(origin, dot, dotPixels * pixel);
            Dots[i] = shown && !prop ? drawn : hiddenDot;
            PropDots[i] = shown && prop ? drawn : hiddenDot;
            PropRings[i] = new PointInstance3D(origin, ring, shown && prop ? ringPixels * pixel : PointInstance3D.HiddenDiameter);
        }
    }
}

// The world size of a render-target pixel where a socket is (OverlayView3D's: PixelScale at one
// metre of depth in perspective, anywhere in orthographic).
public readonly record struct MeshSocketScale(Vector3 Eye, Vector3 Forward, bool Perspective, float PixelScale)
{
    public static MeshSocketScale Of(View3D view) => new(view.Eye, -view.Direction, view.Orbit.Perspective, view.PixelScale);

    // The same size everywhere (orthographic, or a test).
    public static MeshSocketScale Flat(float metresPerPixel) => new(default, default, false, metresPerPixel);

    public float At(Vector3 point) => Perspective ? PixelScale * MathF.Max(Vector3.Dot(point - Eye, Forward), 1e-4f) : PixelScale;
}

internal sealed class MeshSocketOverlay : IDisposable
{
    public const ushort LineOrder = 7;
    public const ushort PropRingOrder = 8;
    public const ushort PropDotOrder = 9;
    public const ushort DotOrder = 10;

    private List<MeshSocket>? _sockets;
    private Rig? _rig;
    private int[] _joints = [];
    private MeshSocketInstances? _instances;
    private LineMesh3D? _lines;
    private PointMesh3D? _propRings;
    private PointMesh3D? _propDots;
    private PointMesh3D? _dots;
    private int _revision = int.MinValue;
    private MeshSocketScale _scale;
    private int _active = -1;
    private int _pixel;
    private bool[] _hidden = [];
    private int _hiddenRevision = int.MinValue;

    public int Count => _instances?.Count ?? 0;
    public int Updates { get; private set; }

    // The socket's frame where it was last prepared (model space of the editor's view).
    public Matrix4x4 Model(int socket) => _instances!.Model[socket];
    public string Name(int socket) => _sockets![socket].Name;
    public int Joint(int socket) => _joints[socket];
    public int Active => _active;
    public bool IsHidden(int socket) => (uint)socket < (uint)_hidden.Length && _hidden[socket];
    public MeshSocketLook LookOf(int socket) => MeshSocketInstances.LookOf(_sockets![socket].Prop != null, socket == _active);

    // The sockets where the pose puts them: world = the joints' model-space matrices (the pose's,
    // or the rig's rest matrices); revision: a change rewrites the instances, as does the view's
    // (the axes keep their length on screen). active: the socket drawn highlighted (-1: none);
    // hidden: sockets not drawn, changed when hiddenRevision is.
    public void Prepare(List<MeshSocket> sockets, Rig? rig, ReadOnlySpan<Matrix4x4> world, int revision, View3D view,
        int active = -1, ReadOnlySpan<bool> hidden = default, int hiddenRevision = 0)
    {
        var scale = MeshSocketScale.Of(view);
        if (scale != _scale)
        {
            _scale = scale;
            _revision = int.MinValue + 1;
        }
        if (active != _active)
        {
            _active = active;
            _revision = int.MinValue + 1;
        }
        if (hiddenRevision != _hiddenRevision || hidden.Length != _hidden.Length)
        {
            _hidden = hidden.ToArray();
            _hiddenRevision = hiddenRevision;
            _revision = int.MinValue + 1;
        }
        var pixel = View3D.PixelSize;
        if (pixel != _pixel)
        {
            _pixel = pixel;
            _revision = int.MinValue + 1;
        }
        if (!ReferenceEquals(sockets, _sockets) || !ReferenceEquals(rig, _rig))
        {
            Release();
            _sockets = sockets;
            _rig = rig;
            _revision = int.MinValue;
            _joints = new int[sockets.Count];
            for (var s = 0; s < sockets.Count; s++)
                _joints[s] = sockets[s].Bone != null && rig != null ? rig.FindJoint(sockets[s].Bone!) : -1;
            if (sockets.Count > 0)
            {
                var instances = _instances = new MeshSocketInstances(sockets.Count);
                instances.Write(sockets, rig, _joints, world, _scale, _active, _hidden, _pixel);
                _lines = LineMesh3D.Create("MeshSocketOverlay axes", instances.Lines);
                _propRings = PointMesh3D.Create("MeshSocketOverlay prop rings", instances.PropRings);
                _propDots = PointMesh3D.Create("MeshSocketOverlay prop dots", instances.PropDots);
                _dots = PointMesh3D.Create("MeshSocketOverlay dots", instances.Dots);
                _revision = revision;
            }
        }
        if (_revision == revision || _instances == null || _sockets is not { Count: > 0 }) return;
        if (_lines is { CanUpdate: false } || _propRings is { CanUpdate: false } || _propDots is { CanUpdate: false } || _dots is { CanUpdate: false })
            return;
        var i = _instances;
        i.Write(_sockets, rig, _joints, world, _scale, _active, _hidden, _pixel);
        _lines?.Update(0, i.Lines);
        _propRings?.Update(0, i.PropRings);
        _propDots?.Update(0, i.PropDots);
        _dots?.Update(0, i.Dots);
        _revision = revision;
        Updates++;
    }

    public void Draw(View3D view, bool inFront)
    {
        if (_lines == null) return;
        var pixel = View3D.PixelSize;
        view.DrawLines(_lines, MeshSocketInstances.LinePixels * pixel, seeThrough: inFront, order: LineOrder);
        view.DrawPoints(_propRings, MeshSocketInstances.PropRingPixels * pixel, seeThrough: inFront, order: PropRingOrder);
        view.DrawPoints(_propDots, MeshSocketInstances.PropDotPixels * pixel, seeThrough: inFront, order: PropDotOrder);
        view.DrawPoints(_dots, MeshSocketInstances.DotPixels * pixel, seeThrough: inFront, order: DotOrder);
    }

    private void Release()
    {
        if (_lines != null) MeshPreviewRenderer.Retire(_lines);
        if (_propRings != null) MeshPreviewRenderer.Retire(_propRings);
        if (_propDots != null) MeshPreviewRenderer.Retire(_propDots);
        if (_dots != null) MeshPreviewRenderer.Retire(_dots);
        _lines = null;
        _propRings = null;
        _propDots = null;
        _dots = null;
        _instances = null;
    }

    public void Dispose()
    {
        Release();
        _sockets = null;
        _rig = null;
    }
}
