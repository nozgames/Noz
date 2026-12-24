//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A ragdoll over the mesh editor's view (Ragdoll mode, MeshEditor.Ragdoll.cs): every body
//  as its tapered capsule, and the selected body's joint limits and drag handles. All of it is
//  the view's GPU overlays (FaceMesh3D triangles, LineMesh3D lines, PointMesh3D dots: constant
//  pixel widths, depth-tested against the surface on the GPU, pulled toward the eye).
//
//    capsules  translucent faces and an outline (the two rings where the cone part meets the
//              ends, and four lines along it), drawn through the skin: what the surface hides
//              is drawn too, a little fainter (the capsules are inside the body). The selected body is
//              orange (Blender's selected), the others light blue; what the skin hides keeps 70 %.
//    limits    the selected body's joint, in front of everything: a ball's swing cone (its rim,
//              four spokes and a translucent fan, gold) round its cone axis (white), and its
//              twist arc about the bone's own Y (light blue fan, from min to max, white tick at
//              rest); a hinge's axis (white) and its min..max arc in the plane across it (gold
//              fan, a white line where the bone is at rest).
//    handles   dots on the selected body: its start and end radius (at the side of each end, across
//              the view), its length (the capsule's tip), the cone's edge (swing) and the arc's
//              two ends (min, max). The handle under the cursor or being dragged is orange.
//
//  Geometry comes from the bodies and one model-space matrix per joint (the rest pose, or Play's
//  simulation, MeshRagdollPlay.World, as they fall). RagdollGizmo is the selected body's frame and handles, shared with the editor's drag
//  maths so a handle moves what it is drawn on.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public enum RagdollHandle { None, StartRadius, EndRadius, Length, Swing, Min, Max }

// Where the impact test's shot landed (model space), drawn for MarkSeconds: a point hit's arrow
// along its travel, a blast's cross and ring (its reach on the ground).
public record struct RagdollMark(Vector3 Point, Vector3 Direction, RagdollImpactKind Kind, float Reach, float Age);

// A body's capsule where a pose puts it (model space).
public readonly record struct RagdollCapsule(string Bone, int Joint, Vector3 Start, Vector3 End, float Radius, float EndRadius, Vector3 X, Vector3 Y, Vector3 Z)
{
    public float Length => Vector3.Distance(Start, End);

    public static RagdollCapsule? Of(MeshRagdollBody body, Rig rig, ReadOnlySpan<Matrix4x4> world)
    {
        var joint = rig.FindJoint(body.Bone);
        if (joint < 0) return null;
        var m = joint < world.Length ? world[joint] : rig.RestModel[joint];
        var (x, y, z) = RagdollEdit.Axes(m);
        var start = Vector3.Transform(body.Offset, m);
        var length = body.Length ?? rig.Lengths[joint];
        return new RagdollCapsule(body.Bone, joint, start, start + y * length, body.Radius, body.EndRadius ?? body.Radius, x, y, z);
    }

    // Where a ray first meets the capsule (as a swept sphere, its radius along the segment): the
    // distance along the ray, or null.
    public float? Hit(Vector3 origin, Vector3 direction)
    {
        var length = Length;
        float? best = null;
        const int steps = 24;
        for (var i = 0; i <= steps; i++)
        {
            var t = i / (float)steps;
            var centre = Start + Y * (length * t);
            var r = Radius + (EndRadius - Radius) * t;
            var oc = origin - centre;
            var b = Vector3.Dot(oc, direction);
            var c = oc.LengthSquared() - r * r;
            var disc = b * b - c;
            if (disc < 0) continue;
            var d = -b - MathF.Sqrt(disc);
            if (d < 0) d = -b + MathF.Sqrt(disc);
            if (d >= 0 && (best == null || d < best)) best = d;
        }
        return best;
    }
}

// The selected body's joint and handles in model space, for a view (handles sit across it).
public sealed class RagdollGizmo
{
    public const float FullSwing = 179.95f;

    public required RagdollCapsule Capsule;
    public MeshJointType Joint;
    public Vector3 Pivot;
    // Ball.
    public Vector3 ConeAxis;
    public float ConeLength;
    public float Swing;
    public Vector3 ConeSide;                // across the cone axis, in the view's plane
    // The arc: a ball's twist about the bone, a hinge's turn about its axis.
    public Vector3 ArcCenter;
    public Vector3 ArcNormal;
    public Vector3 ArcZero;                 // the direction at 0 (unit, across ArcNormal)
    public float ArcRadius;
    public float Min, Max;                  // degrees
    public readonly Dictionary<RagdollHandle, Vector3> Handles = [];

    public Vector3 ArcPoint(float degrees)
    {
        var a = degrees * MathF.PI / 180f;
        return ArcCenter + ArcRadius * (MathF.Cos(a) * ArcZero + MathF.Sin(a) * Vector3.Cross(ArcNormal, ArcZero));
    }

    public Vector3 ConePoint(float swingDegrees, Vector3 side)
    {
        var s = swingDegrees * MathF.PI / 180f;
        return Pivot + ConeLength * (MathF.Cos(s) * ConeAxis + MathF.Sin(s) * side);
    }

    // hasParent: the body is jointed (a root body's joint is ignored: no limits drawn).
    public static RagdollGizmo Build(MeshRagdollBody body, RagdollCapsule capsule, in Matrix4x4 boneWorld, bool hasParent, in View3DTransformView view)
    {
        var g = new RagdollGizmo { Capsule = capsule, Joint = hasParent ? body.Joint : MeshJointType.None, Pivot = boneWorld.Translation };
        var length = MathF.Max(capsule.Length, 0.01f);
        var size = MathF.Max(length * 0.7f, capsule.Radius * 2.5f);
        g.Handles[RagdollHandle.StartRadius] = capsule.Start + Across(capsule.Y, view.ViewVector(capsule.Start), capsule.X) * capsule.Radius;
        g.Handles[RagdollHandle.EndRadius] = capsule.End + Across(capsule.Y, view.ViewVector(capsule.End), capsule.X) * capsule.EndRadius;
        g.Handles[RagdollHandle.Length] = capsule.End + capsule.Y * capsule.EndRadius;
        switch (g.Joint)
        {
            case MeshJointType.Ball:
            {
                g.ConeAxis = Vector3.Normalize(Vector3.TransformNormal(body.Axis ?? Vector3.UnitY, boneWorld));
                g.ConeLength = size;
                g.Swing = body.Swing ?? 180f;
                g.ConeSide = Across(g.ConeAxis, view.ViewVector(g.Pivot), capsule.X);
                g.Handles[RagdollHandle.Swing] = g.ConePoint(MathF.Min(g.Swing, FullSwing), g.ConeSide);
                g.ArcNormal = capsule.Y;
                g.ArcZero = capsule.X;
                g.ArcCenter = g.Pivot + capsule.Y * MathF.Min(length * 0.5f, size * 0.5f);
                g.ArcRadius = MathF.Max(capsule.Radius * 1.8f, size * 0.35f);
                break;
            }
            case MeshJointType.Hinge:
            {
                g.ArcNormal = Vector3.Normalize(Vector3.TransformNormal(body.Axis ?? Vector3.UnitX, boneWorld));
                var zero = capsule.Y - g.ArcNormal * Vector3.Dot(capsule.Y, g.ArcNormal);
                g.ArcZero = zero.LengthSquared() > 1e-8f ? Vector3.Normalize(zero) : Across(g.ArcNormal, capsule.X, capsule.Z);
                g.ArcCenter = g.Pivot;
                g.ArcRadius = size;
                break;
            }
        }
        if (g.Joint != MeshJointType.None)
        {
            g.Min = body.Min ?? -180f;
            g.Max = body.Max ?? 180f;
            g.Handles[RagdollHandle.Min] = g.ArcPoint(g.Min);
            g.Handles[RagdollHandle.Max] = g.ArcPoint(g.Max);
        }
        return g;
    }

    // Unit, across `axis` and the view (so it lies in the view's plane); `fallback` the same way.
    public static Vector3 Across(Vector3 axis, Vector3 toEye, Vector3 fallback)
    {
        var a = Vector3.Cross(axis, toEye);
        if (a.LengthSquared() < 1e-8f) a = fallback - axis * Vector3.Dot(fallback, axis);
        return a.LengthSquared() > 1e-12f ? Vector3.Normalize(a) : Vector3.UnitX;
    }
}

internal sealed class MeshRagdollOverlay : IDisposable
{
    public const int Around = 20;                   // segments round a capsule
    public const int CapRings = 5;                  // rings per end
    public const float LinePixels = 1.25f;
    public const float SelectedLinePixels = 2f;
    public const float LimitLinePixels = 1.75f;
    public const float HandlePixels = 9f;
    public const float HandleBandPixels = 13f;
    public const float BehindFade = 0.3f;          // what the skin hides keeps 70 %
    private const int ArcSteps = 48;

    public static readonly Color BodyFace = new(0.36f, 0.7f, 0.95f, 0.22f);
    public static readonly Color BodyLine = new(0.36f, 0.7f, 0.95f, 0.9f);
    // A mesh variant's own bodies (overrides of its parent's), the rest being inherited.
    public static readonly Color OverrideFace = new(0.45f, 0.9f, 0.45f, 0.24f);
    public static readonly Color OverrideLine = new(0.45f, 0.9f, 0.45f, 0.95f);
    public static readonly Color SelectedFace = new(1f, 0.6f, 0f, 0.3f);
    public static readonly Color SelectedLine = new(1f, 0.6f, 0f, 1f);
    public static readonly Color SwingFace = new(1f, 0.82f, 0.25f, 0.3f);
    public static readonly Color SwingLine = new(1f, 0.82f, 0.25f, 1f);
    public static readonly Color TwistFace = new(0.55f, 0.85f, 1f, 0.3f);
    public static readonly Color TwistLine = new(0.55f, 0.85f, 1f, 1f);
    public static readonly Color AxisLine = new(1f, 1f, 1f, 0.95f);
    public static readonly Color HandleColor = new(1f, 1f, 1f, 1f);
    public static readonly Color HandleActive = new(1f, 0.6f, 0f, 1f);
    public static readonly Color HandleBand = new(0f, 0f, 0f, 0.85f);
    public static readonly Color ShotMark = new(1f, 0.25f, 0.15f, 1f);
    public static readonly Color BlastMark = new(1f, 0.72f, 0.1f, 1f);
    public const float MarkSeconds = 2f;
    public const float MarkFadeSeconds = 0.5f;
    public const float ArrowLength = 0.3f;              // m, back along the shot's travel
    public const float MarkLinePixels = 2.5f;
    public const float MarkPointPixels = 8f;

    private readonly OverlayFaces _bodyFaces = new("MeshRagdollOverlay bodies");
    private readonly OverlayLines _bodyLines = new("MeshRagdollOverlay body lines");
    private readonly OverlayLines _selectedLines = new("MeshRagdollOverlay selected lines");
    private readonly OverlayFaces _limitFaces = new("MeshRagdollOverlay limits");
    private readonly OverlayLines _limitLines = new("MeshRagdollOverlay limit lines");
    private readonly OverlayPoints _handles = new("MeshRagdollOverlay handles");
    private readonly OverlayPoints _handleBands = new("MeshRagdollOverlay handle bands");
    private readonly OverlayLines _markLines = new("MeshRagdollOverlay marks");
    private readonly OverlayPoints _markPoints = new("MeshRagdollOverlay mark points");

    private readonly List<FaceVertex3D> _faceVertices = [];
    private readonly List<uint> _faceIndices = [];
    private readonly List<LineInstance3D> _lineList = [];
    private readonly List<LineInstance3D> _selectedList = [];
    private readonly List<PointInstance3D> _pointList = [];
    private readonly List<PointInstance3D> _bandList = [];

    private object? _bodiesKey;
    private object? _bodiesOverrides;
    private string? _bodiesSelected;
    private int _bodiesPose = int.MinValue;

    public int CapsuleCount { get; private set; }
    public int BodyTriangles => _bodyFaces.Count / 3;
    public int LimitSegments { get; private set; }
    public int HandleCount { get; private set; }
    public int MarkCount { get; private set; }

    // The capsules (built again when the ragdoll, the selection or the pose changes).
    // overrides: a variant's own bodies, drawn in the override colours (null: none).
    public void PrepareBodies(MeshRagdoll? ragdoll, Rig rig, ReadOnlySpan<Matrix4x4> world, int poseRevision, string? selected,
        MeshRagdoll? overrides = null)
    {
        if (ReferenceEquals(ragdoll, _bodiesKey) && selected == _bodiesSelected && poseRevision == _bodiesPose && ReferenceEquals(overrides, _bodiesOverrides)) return;
        _bodiesOverrides = overrides;
        _bodiesKey = ragdoll;
        _bodiesSelected = selected;
        _bodiesPose = poseRevision;
        _faceVertices.Clear();
        _faceIndices.Clear();
        _lineList.Clear();
        _selectedList.Clear();
        CapsuleCount = 0;
        foreach (var body in ragdoll?.Bodies ?? [])
        {
            if (RagdollCapsule.Of(body, rig, world) is not { } capsule) continue;
            var isSelected = body.Bone == selected;
            var own = overrides?.FindBody(body.Bone) != null;
            AddCapsule(capsule, isSelected ? SelectedFace : own ? OverrideFace : BodyFace, isSelected ? SelectedLine : own ? OverrideLine : BodyLine,
                isSelected ? _selectedList : _lineList);
            CapsuleCount++;
        }
        _bodyFaces.Set(_faceVertices, _faceIndices);
        _bodyLines.Set(_lineList);
        _selectedLines.Set(_selectedList);
    }

    // The selected body's limits and handles (every frame: the handles sit across the view).
    public void PrepareGizmo(RagdollGizmo? gizmo, RagdollHandle active)
    {
        _faceVertices.Clear();
        _faceIndices.Clear();
        _lineList.Clear();
        _pointList.Clear();
        _bandList.Clear();
        if (gizmo != null)
        {
            switch (gizmo.Joint)
            {
                case MeshJointType.Ball:
                    AddCone(gizmo);
                    AddArc(gizmo, TwistFace, TwistLine);
                    break;
                case MeshJointType.Hinge:
                    _lineList.Add(new LineInstance3D(gizmo.Pivot - gizmo.ArcNormal * gizmo.ArcRadius * 0.6f, gizmo.Pivot + gizmo.ArcNormal * gizmo.ArcRadius * 0.6f, AxisLine, 2.5f));
                    AddArc(gizmo, SwingFace, SwingLine);
                    break;
            }
            foreach (var (handle, at) in gizmo.Handles)
            {
                _pointList.Add(new PointInstance3D(at, handle == active ? HandleActive : HandleColor));
                _bandList.Add(new PointInstance3D(at, HandleBand));
            }
        }
        LimitSegments = _lineList.Count;
        HandleCount = _pointList.Count;
        _limitFaces.Set(_faceVertices, _faceIndices);
        _limitLines.Set(_lineList);
        _handles.Set(_pointList);
        _handleBands.Set(_bandList);
    }

    // The impact test's marks (every frame while there are any: they fade).
    public void PrepareMarks(IReadOnlyList<RagdollMark> marks)
    {
        _lineList.Clear();
        _pointList.Clear();
        MarkCount = 0;
        foreach (var mark in marks)
        {
            if (mark.Age >= MarkSeconds) continue;
            var fade = Math.Clamp((MarkSeconds - mark.Age) / MarkFadeSeconds, 0f, 1f);
            var color = mark.Kind == RagdollImpactKind.Blast ? BlastMark : ShotMark;
            color = color with { A = color.A * fade };
            MarkCount++;
            _pointList.Add(new PointInstance3D(mark.Point, color));
            if (mark.Kind == RagdollImpactKind.Point)
            {
                var d = mark.Direction.LengthSquared() > 1e-12f ? Vector3.Normalize(mark.Direction) : Vector3.UnitZ;
                var tail = mark.Point - d * ArrowLength;
                _lineList.Add(new LineInstance3D(tail, mark.Point, color));
                var side = Vector3.Cross(d, MathF.Abs(d.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX);
                side = Vector3.Normalize(side) * (ArrowLength * 0.18f);
                var back = mark.Point - d * (ArrowLength * 0.3f);
                _lineList.Add(new LineInstance3D(back + side, mark.Point, color));
                _lineList.Add(new LineInstance3D(back - side, mark.Point, color));
                continue;
            }
            const float arm = 0.12f;
            _lineList.Add(new LineInstance3D(mark.Point - Vector3.UnitX * arm, mark.Point + Vector3.UnitX * arm, color));
            _lineList.Add(new LineInstance3D(mark.Point - Vector3.UnitZ * arm, mark.Point + Vector3.UnitZ * arm, color));
            _lineList.Add(new LineInstance3D(mark.Point - Vector3.UnitY * arm, mark.Point + Vector3.UnitY * arm, color));
            const int segments = 48;
            for (var a = 0; a < segments; a++)
            {
                var t0 = a * MathF.Tau / segments;
                var t1 = (a + 1) * MathF.Tau / segments;
                _lineList.Add(new LineInstance3D(mark.Point + new Vector3(MathF.Cos(t0), 0f, MathF.Sin(t0)) * mark.Reach,
                    mark.Point + new Vector3(MathF.Cos(t1), 0f, MathF.Sin(t1)) * mark.Reach, color with { A = color.A * 0.6f }));
            }
        }
        _markLines.Set(_lineList);
        _markPoints.Set(_pointList);
    }

    public void Draw(View3D view)
    {
        var pixel = View3D.PixelSize;
        view.DrawFaces(_bodyFaces.Mesh, seeThrough: true, order: 6, behindFade: BehindFade);
        view.DrawLines(_bodyLines.Mesh, LinePixels * pixel, seeThrough: true, order: 6, behindFade: BehindFade);
        view.DrawLines(_selectedLines.Mesh, SelectedLinePixels * pixel, seeThrough: true, order: 7, behindFade: 0.15f);
        view.DrawFaces(_limitFaces.Mesh, seeThrough: true, order: 8, behindFade: 0f);
        view.DrawLines(_limitLines.Mesh, LimitLinePixels * pixel, seeThrough: true, order: 9, behindFade: 0f);
        view.DrawPoints(_handleBands.Mesh, HandleBandPixels * pixel, seeThrough: true, order: 10, behindFade: 0f);
        view.DrawPoints(_handles.Mesh, HandlePixels * pixel, seeThrough: true, order: 11, behindFade: 0f);
        view.DrawLines(_markLines.Mesh, MarkLinePixels * pixel, seeThrough: true, order: 12, behindFade: 0.5f);
        view.DrawPoints(_markPoints.Mesh, MarkPointPixels * pixel, seeThrough: true, order: 13, behindFade: 0.5f);
    }

    // ---- shapes ----

    private void AddCapsule(in RagdollCapsule c, Color face, Color line, List<LineInstance3D> lines)
    {
        var length = c.Length;
        var r0 = c.Radius;
        var r1 = c.EndRadius;
        // Where the cone part touches each ball (the latitude of the tangent, toward +Y).
        var tangent = length > MathF.Abs(r0 - r1) + 1e-6f ? MathF.Asin(Math.Clamp((r0 - r1) / length, -1f, 1f)) : (r0 >= r1 ? MathF.PI / 2 : -MathF.PI / 2);
        var rings = new List<(Vector3 Centre, float Radius, float Latitude)>();
        for (var k = 0; k <= CapRings; k++)
            rings.Add((c.Start, r0, -MathF.PI / 2 + (tangent + MathF.PI / 2) * k / CapRings));
        for (var k = 0; k <= CapRings; k++)
            rings.Add((c.End, r1, tangent + (MathF.PI / 2 - tangent) * k / CapRings));
        var first = (uint)_faceVertices.Count;
        var points = new Vector3[rings.Count * Around];
        for (var i = 0; i < rings.Count; i++)
        {
            var (centre, radius, lat) = rings[i];
            for (var a = 0; a < Around; a++)
            {
                var theta = a * MathF.Tau / Around;
                var p = centre + radius * (MathF.Sin(lat) * c.Y + MathF.Cos(lat) * (MathF.Cos(theta) * c.X + MathF.Sin(theta) * c.Z));
                points[i * Around + a] = p;
                _faceVertices.Add(new FaceVertex3D(p, 0, face));
            }
        }
        for (var i = 0; i + 1 < rings.Count; i++)
            for (var a = 0; a < Around; a++)
            {
                var b = (a + 1) % Around;
                var p00 = first + (uint)(i * Around + a);
                var p01 = first + (uint)(i * Around + b);
                var p10 = first + (uint)((i + 1) * Around + a);
                var p11 = first + (uint)((i + 1) * Around + b);
                _faceIndices.Add(p00); _faceIndices.Add(p10); _faceIndices.Add(p11);
                _faceIndices.Add(p00); _faceIndices.Add(p11); _faceIndices.Add(p01);
            }
        // The outline: the rings where the cone part meets each end, and four lines along it.
        foreach (var ring in (int[])[CapRings, CapRings + 1])
            for (var a = 0; a < Around; a++)
                lines.Add(new LineInstance3D(points[ring * Around + a], points[ring * Around + (a + 1) % Around], line));
        for (var a = 0; a < Around; a += Around / 4)
            for (var i = 0; i + 1 < rings.Count; i++)
                lines.Add(new LineInstance3D(points[i * Around + a], points[(i + 1) * Around + a], line));
    }

    private void AddCone(RagdollGizmo g)
    {
        _lineList.Add(new LineInstance3D(g.Pivot, g.Pivot + g.ConeAxis * g.ConeLength * 1.15f, AxisLine));
        if (g.Swing >= RagdollGizmo.FullSwing) return;
        var e1 = g.ConeSide;
        var e2 = Vector3.Cross(g.ConeAxis, e1);
        var centre = (uint)_faceVertices.Count;
        _faceVertices.Add(new FaceVertex3D(g.Pivot, 0, SwingFace));
        var previous = Vector3.Zero;
        for (var i = 0; i <= ArcSteps; i++)
        {
            var t = i * MathF.Tau / ArcSteps;
            var side = MathF.Cos(t) * e1 + MathF.Sin(t) * e2;
            var p = g.ConePoint(g.Swing, side);
            _faceVertices.Add(new FaceVertex3D(p, 0, SwingFace));
            if (i > 0)
            {
                _faceIndices.Add(centre); _faceIndices.Add(centre + (uint)i); _faceIndices.Add(centre + (uint)i + 1);
                _lineList.Add(new LineInstance3D(previous, p, SwingLine));
            }
            if (i < ArcSteps && i % (ArcSteps / 4) == 0) _lineList.Add(new LineInstance3D(g.Pivot, p, SwingLine));
            previous = p;
        }
    }

    private void AddArc(RagdollGizmo g, Color face, Color line)
    {
        var steps = Math.Max(2, (int)MathF.Ceiling((g.Max - g.Min) / 360f * ArcSteps));
        var centre = (uint)_faceVertices.Count;
        _faceVertices.Add(new FaceVertex3D(g.ArcCenter, 0, face));
        var previous = Vector3.Zero;
        for (var i = 0; i <= steps; i++)
        {
            var p = g.ArcPoint(g.Min + (g.Max - g.Min) * i / steps);
            _faceVertices.Add(new FaceVertex3D(p, 0, face));
            if (i > 0)
            {
                _faceIndices.Add(centre); _faceIndices.Add(centre + (uint)i); _faceIndices.Add(centre + (uint)i + 1);
                _lineList.Add(new LineInstance3D(previous, p, line));
            }
            previous = p;
        }
        _lineList.Add(new LineInstance3D(g.ArcCenter, g.ArcPoint(g.Min), line));
        _lineList.Add(new LineInstance3D(g.ArcCenter, g.ArcPoint(g.Max), line));
        // Rest (0): the bone as it is.
        _lineList.Add(new LineInstance3D(g.ArcCenter, g.ArcPoint(0f) + (g.ArcPoint(0f) - g.ArcCenter) * 0.15f, AxisLine));
    }

    public void Dispose()
    {
        _bodyFaces.Dispose();
        _bodyLines.Dispose();
        _selectedLines.Dispose();
        _limitFaces.Dispose();
        _limitLines.Dispose();
        _handles.Dispose();
        _handleBands.Dispose();
        _bodiesKey = null;
    }

    // ---- GPU buffers that grow (made again only past their capacity; unused room hidden) ----

    private sealed class OverlayLines(string name)
    {
        private LineInstance3D[] _scratch = [];
        public LineMesh3D? Mesh { get; private set; }

        public void Set(List<LineInstance3D> lines)
        {
            if (Mesh != null && (lines.Count > _scratch.Length || !Mesh.CanUpdate))
            {
                MeshPreviewRenderer.Retire(Mesh);
                Mesh = null;
            }
            if (Mesh == null && lines.Count == 0) return;
            if (Mesh == null) _scratch = new LineInstance3D[Math.Max(64, lines.Count * 2)];
            for (var i = 0; i < _scratch.Length; i++)
                _scratch[i] = i < lines.Count ? lines[i] : new LineInstance3D(Vector3.Zero, Vector3.Zero, Color.Transparent, LineInstance3D.HiddenWidth);
            if (Mesh == null) Mesh = LineMesh3D.Create(name, _scratch);
            else Mesh.Update(0, _scratch);
        }

        public void Dispose()
        {
            if (Mesh != null) MeshPreviewRenderer.Retire(Mesh);
            Mesh = null;
        }
    }

    private sealed class OverlayPoints(string name)
    {
        private PointInstance3D[] _scratch = [];
        public PointMesh3D? Mesh { get; private set; }

        public void Set(List<PointInstance3D> points)
        {
            if (Mesh != null && (points.Count > _scratch.Length || !Mesh.CanUpdate))
            {
                MeshPreviewRenderer.Retire(Mesh);
                Mesh = null;
            }
            if (Mesh == null && points.Count == 0) return;
            if (Mesh == null) _scratch = new PointInstance3D[Math.Max(16, points.Count * 2)];
            for (var i = 0; i < _scratch.Length; i++)
                _scratch[i] = i < points.Count ? points[i] : new PointInstance3D(Vector3.Zero, Color.Transparent, PointInstance3D.HiddenDiameter);
            if (Mesh == null) Mesh = PointMesh3D.Create(name, _scratch);
            else Mesh.Update(0, _scratch);
        }

        public void Dispose()
        {
            if (Mesh != null) MeshPreviewRenderer.Retire(Mesh);
            Mesh = null;
        }
    }

    private sealed class OverlayFaces(string name)
    {
        public FaceMesh3D? Mesh { get; private set; }
        public int Count { get; private set; }

        public void Set(List<FaceVertex3D> vertices, List<uint> indices)
        {
            Count = indices.Count;
            if (Mesh != null && (vertices.Count > Mesh.VertexCapacity || indices.Count > Mesh.IndexCapacity))
            {
                MeshPreviewRenderer.Retire(Mesh);
                Mesh = null;
            }
            var v = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(vertices);
            var i = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(indices);
            if (Mesh == null)
            {
                if (indices.Count == 0) return;
                Mesh = FaceMesh3D.Create(name, v, i, vertices.Count * 2, indices.Count * 2, dynamic: true);
            }
            else Mesh.Update(v, i);
        }

        public void Dispose()
        {
            if (Mesh != null) MeshPreviewRenderer.Retire(Mesh);
            Mesh = null;
        }
    }
}
