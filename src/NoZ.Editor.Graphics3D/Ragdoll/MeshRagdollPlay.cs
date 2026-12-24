//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Ragdoll mode's impact test (MeshEditor.RagdollPlay.cs): the document's ragdoll as it is
//  in memory, held standing in a pose until it is shot, then killed into a ragdoll the way a game
//  does it (the engine's RagdollImpacts and RagdollSim), with nothing of the editor's UI in it.
//
//    build     the document's Source through the export's own path: RigImporter.Import
//              (geometry, rig, the `ragdoll` block -> RagdollData), written and read back as the
//              SkinnedMesh asset it would be (no [mesh] import options: the editor shows the
//              source's own space), then RagdollRig.Build on the mesh's ragdoll. Unsaved edits
//              count; a mesh without bodies doesn't play (no built-in Mixamo default here). Kept
//              while the Source is the same (a reset, a replay build nothing).
//    arm       Armed: the body held in a pose (the caller's: the rest pose, or a clip's frame as
//              the pose preview evaluates it; joint matrices and skinned positions), standing
//              where the pose has it. The floor is the skin's lowest rest point (the editor
//              draws its grid there), whatever the pose.
//    shots     a point hit (a shot: its point on the skin, its travel, N s) or a blast (its
//              centre, N s, reach). The first one starts the hit window (Stacking): every shot
//              until HitWindow after it stacks, and the body is released then, the way a game's
//              kill takes every hit within its window before the killing one (the last of them)
//              and a blast that went off as it died. Released: RagdollImpacts.Release from the
//              held pose (PlaceFromPose, pulled out of the floor, CaptureTwist), every particle
//              given the inherited velocity, the stacked shots' push (RagdollImpacts.Push), then
//              its own steps. A shot on the ragdoll after that pushes at once
//              (RagdollImpacts.Apply, RagdollSim.AddVelocities, which wakes it).
//    record    every shot is kept (MeshRagdollShot: its point in the world and on its joint, its
//              direction, impulse, reach, when: its time after the first shot before the release,
//              the tick after it); Replay arms the same pose again and makes the same shots at
//              the same moments (deterministic: the same document gives the same particles bit
//              for bit; an edited one takes each point from its joint where it is now).
//    skin      every joint follows its body (RagdollRig.JointBody): its pose transform captured
//              relative to its body's frame at the release, then drawn as that offset times the
//              frame. World: those joint matrices; Skin: inverse bind times world; Positions:
//              every source vertex skinned on the CPU (Rig.SkinVertex).
//    time      one clock for both: the test's (TimeScale of real time: 0.25 in slow motion).
//              Advance(dt): real time; StepFor(s): whole ticks of the solver's step, the clock
//              held after (deterministic, for scripts and screenshots). Released, each tick is
//              one solver step (RagdollSim.Advance by one step: sleep and its support checks as
//              in a game); asleep it lies where it fell.
//    rays      Raycast: the skin's triangles where they are drawn now (the rest triangulation of
//              every usable face over the current positions, MeshRayTree), the point and the
//              joint that carries it most.
//    follow    Follow(source, rig): a Source or rig other than the one it was built from (any
//              edit, an undo: the document replaces its Source) stops it. Nothing here is saved
//              or undoable.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public enum RagdollTestPhase { Off, Armed, Stacking, Released }

// A shot as it was made (for Replay).
public struct MeshRagdollShot
{
    public RagdollImpactKind Kind;
    public string Preset;
    public float Impulse;           // N s
    public float Reach;             // m, a blast's
    public Vector3 Point;           // world, when it hit (a blast's centre)
    public int Joint;               // the joint the point rode (-1: none, the floor)
    public Vector3 Local;           // the point in that joint's frame then
    public Vector3 Direction;       // a point hit's travel (unit)
    public float Time;              // s after the first shot (before the release)
    public int Tick;                // -1: stacked before the release; else the tick after it
}

public sealed unsafe class MeshRagdollPlay
{
    public const float SlowMotion = 0.25f;
    private const float SampleRate = 30f;           // the import's clip sampling (the clips aren't played here)

    private RagdollPlane _plane;
    private Ragdoll _state;
    private Matrix4x4[] _offsets = [];
    private Matrix4x4[] _world = [];
    private Matrix4x4[] _skin = [];
    private Vector3[] _positions = [];
    private Matrix4x4[] _heldWorld = [];
    private Vector3[] _heldPositions = [];
    private Vector3 _inherited;
    private readonly List<RagdollImpact> _stacked = [];
    private readonly List<MeshRagdollShot> _shots = [];
    private readonly List<MeshRagdollShot> _scheduled = [];     // a replay's shots after the release, by tick
    private float _firstAt;
    private float _accum;
    private int[] _triangleCorners = [];
    private int[] _triangleFaces = [];
    private int[][] _faceVertices = [];
    private MeshRayTree? _tree;
    private int _treeRevision = -1;
    private MeshFile? _builtFrom;
    private RagdollRig? _builtRig;
    private SkinnedMesh? _builtMesh;
    private bool _fromJoints;

    public RagdollSettings Settings = RagdollSettings.Default;

    // What it was built from (null: not running).
    public MeshFile? Source { get; private set; }
    public Rig? SourceRig { get; private set; }
    public RagdollRig? Rig { get; private set; }
    public SkinnedMesh? Mesh { get; private set; }

    public RagdollTestPhase Phase { get; private set; }
    public bool Active => Phase != RagdollTestPhase.Off;
    public bool Released => Phase == RagdollTestPhase.Released;
    public bool Asleep => Released && _state.Sleeping;
    // The clock held (StepFor): real time doesn't advance it.
    public bool Held { get; private set; }
    public float TimeScale { get; set; } = 1f;
    public float Clock { get; private set; }
    public float ReleaseAt => _firstAt + Settings.HitWindow;
    public float Floor { get; private set; }
    public int Steps => _state.Steps;
    public int Ticks { get; private set; }
    // Point hits and blasts that pushed (stacked ones counted at the release).
    public int Hits { get; private set; }
    public int Blasts { get; private set; }
    public int Stacked => _stacked.Count;
    public int Wakes => _state.Wakes;
    public RagdollImpactResult LastRelease { get; private set; }
    // Bumped whenever World / Positions change.
    public int Revision { get; private set; }
    public double BuildMs { get; private set; }
    public Vector3 Inherited => _inherited;

    public ref readonly Ragdoll State => ref _state;
    public ReadOnlySpan<Matrix4x4> World => Released ? _world : _heldWorld;
    public ReadOnlySpan<Matrix4x4> Skin => _skin;
    public Vector3[] Positions => Released ? _positions : _heldPositions;
    public IReadOnlyList<MeshRagdollShot> Shots => _shots;

    // ---- building ----

    // The SkinnedMesh the export would write for this source (its ragdoll as it is in memory) and
    // the solver's rig on it; null with the reason when it has no ragdoll or it doesn't build.
    public static RagdollRig? Build(MeshFile source, out SkinnedMesh? mesh, out string? error)
    {
        mesh = null;
        error = null;
        if (source.Ragdoll is not { Bodies.Count: > 0 })
        {
            error = "the mesh has no ragdoll bodies (Auto-generate, or Shift+A on a bone)";
            return null;
        }
        var diagnostics = new List<MeshDiagnostic>();
        ImportedSkinnedMesh imported;
        try
        {
            imported = RigImporter.Import(source, null, Path.GetFileNameWithoutExtension(source.File), SampleRate, diagnostics);
        }
        catch (InvalidDataException e)
        {
            error = e.Message;
            return null;
        }
        if (imported.Ragdoll == null)
        {
            error = "the ragdoll doesn't build";
            return null;
        }
        using var stream = new MemoryStream();
        SkinnedMesh.Write(stream, imported.Vertices, imported.Indices, imported.JointNames, imported.Parents, imported.InverseBindMatrices,
            imported.RestPose, imported.RootTransform, imported.Clips, imported.BoundsMin, imported.BoundsMax, null, imported.Ragdoll);
        stream.Position = 0;
        mesh = SkinnedMesh.Read(stream, Path.GetFileNameWithoutExtension(source.File));
        var rig = mesh.Ragdoll != null ? RagdollRig.Build(mesh, mesh.Ragdoll) : null;
        if (rig == null) error = "the ragdoll doesn't make a solver rig (1 to 24 bodies in one tree, at most 32 particles; see the log)";
        return rig;
    }

    // The skin's lowest rest point (the bones' without vertices): where the floor is.
    public static float LowestRestPoint(MeshFile source, Rig rig)
    {
        var min = float.MaxValue;
        foreach (var v in source.Vertices) min = MathF.Min(min, v.Y);
        if (min == float.MaxValue)
            for (var j = 0; j < rig.JointCount; j++)
                min = MathF.Min(min, MathF.Min(rig.Head(j).Y, rig.Tail(j).Y));
        return min == float.MaxValue ? 0f : min;
    }

    // ---- arm, stop ----

    // Held in a pose (poseWorld: model-space joint matrices; posePositions: every source vertex
    // there; both empty: the rest pose), inheriting `inherited` (m/s) when it is released. False
    // (and stopped) with the reason when it can't run.
    public bool Arm(MeshFile source, Rig rig, ReadOnlySpan<Matrix4x4> poseWorld, ReadOnlySpan<Vector3> posePositions, in Vector3 inherited, out string? error)
    {
        error = null;
        Stop();
        if (!ReferenceEquals(source, _builtFrom) || _builtRig == null || _builtMesh == null)
        {
            _builtFrom = null;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var solver = Build(source, out var mesh, out error);
            BuildMs = clock.Elapsed.TotalMilliseconds;
            if (solver == null || mesh == null) return false;
            if (mesh.JointCount != rig.JointCount)
            {
                error = $"the export has {mesh.JointCount} joints, the rig {rig.JointCount}";
                return false;
            }
            _builtRig = solver;
            _builtMesh = mesh;
            _builtFrom = source;
            Triangulate(source);
        }
        Rig = _builtRig;
        Mesh = _builtMesh;
        Source = source;
        SourceRig = rig;
        Settings = RagdollSettings.Default;
        Floor = LowestRestPoint(source, rig);
        _plane = RagdollPlane.Floor(Floor);
        var joints = rig.JointCount;
        if (_world.Length != joints)
        {
            _offsets = new Matrix4x4[joints];
            _world = new Matrix4x4[joints];
            _skin = new Matrix4x4[joints];
            _heldWorld = new Matrix4x4[joints];
        }
        if (poseWorld.Length == joints) poseWorld.CopyTo(_heldWorld);
        else rig.RestModel.CopyTo(_heldWorld, 0);
        var count = source.Vertices.Count;
        if (_positions.Length != count) _positions = new Vector3[count];
        if (_heldPositions.Length != count) _heldPositions = new Vector3[count];
        if (posePositions.Length == count) posePositions.CopyTo(_heldPositions);
        else source.Vertices.CopyTo(_heldPositions);
        _inherited = inherited;
        _state = new Ragdoll { Scale = 1f };
        Phase = RagdollTestPhase.Armed;
        Revision++;
        return true;
    }

    public void Stop()
    {
        Source = null;
        SourceRig = null;
        Rig = null;
        Mesh = null;
        Phase = RagdollTestPhase.Off;
        Held = false;
        Clock = 0f;
        Ticks = 0;
        Hits = Blasts = 0;
        LastRelease = default;
        _accum = 0f;
        _stacked.Clear();
        _shots.Clear();
        _scheduled.Clear();
        _fromJoints = false;
        _state = default;
    }

    // Stops when the document moved on from what it was built from (an edit, an undo). True when
    // it did.
    public bool Follow(MeshFile source, Rig? rig)
    {
        if (!Active || (ReferenceEquals(source, Source) && ReferenceEquals(rig, SourceRig))) return false;
        Stop();
        return true;
    }

    // ---- shots ----

    // A shot now: stacked before the release (the first one starts the window), else pushing at
    // once. False when it isn't armed or a blast doesn't reach the body.
    public bool Shoot(MeshRagdollShot shot)
    {
        if (Rig is not { } rig || !Active) return false;
        switch (Phase)
        {
            case RagdollTestPhase.Armed:
                Phase = RagdollTestPhase.Stacking;
                _firstAt = Clock;
                goto case RagdollTestPhase.Stacking;
            case RagdollTestPhase.Stacking:
                shot.Time = Clock - _firstAt;
                shot.Tick = -1;
                _stacked.Add(Impact(shot, Clock));
                _shots.Add(shot);
                return true;
            default:
            {
                Span<Vector3> v = stackalloc Vector3[RagdollRig.MaxPoints];
                v.Clear();
                if (!RagdollImpacts.Apply(rig, _state, Impact(shot, Clock), Settings, v)) return false;
                RagdollSim.AddVelocities(ref _state, rig, v, Settings.StepSeconds);
                if (shot.Kind == RagdollImpactKind.Point) Hits++;
                else Blasts++;
                shot.Time = Clock - _firstAt;
                shot.Tick = Ticks;
                _shots.Add(shot);
                return true;
            }
        }
    }

    private static RagdollImpact Impact(in MeshRagdollShot shot, float time) => shot.Kind == RagdollImpactKind.Point
        ? RagdollImpact.Hit(time, shot.Point, shot.Direction, shot.Impulse)
        : RagdollImpact.Blast(time, shot.Point, shot.Impulse, shot.Reach);

    // After Arm: the recorded shots again at their moments (the ones before the release now, at
    // their times after the first; the rest at their ticks). fromJoints: each point taken from
    // its joint where the body is when it is made (an edited ragdoll), else the point recorded.
    public void Schedule(IReadOnlyList<MeshRagdollShot> shots, bool fromJoints)
    {
        if (!Active) return;
        _fromJoints = fromJoints;
        foreach (var shot in shots)
        {
            if (shot.Tick >= 0)
            {
                _scheduled.Add(shot);
                continue;
            }
            var s = shot;
            if (fromJoints) s.Point = PointNow(s);
            if (Phase == RagdollTestPhase.Armed)
            {
                Phase = RagdollTestPhase.Stacking;
                _firstAt = Clock - s.Time;
            }
            _stacked.Add(Impact(s, _firstAt + s.Time));
            _shots.Add(s);
        }
    }

    // A recorded shot's point on the body as it is now: on its joint where the pose or the
    // ragdoll has it.
    public Vector3 PointNow(in MeshRagdollShot shot)
    {
        var world = World;
        return shot.Joint >= 0 && shot.Joint < world.Length ? Vector3.Transform(shot.Local, world[shot.Joint]) : shot.Point;
    }

    // ---- time ----

    // Real time (nothing while held or asleep before a shot): the ticks it took.
    public int Advance(float dt)
    {
        if (Rig == null || Held || dt <= 0f) return 0;
        var scaled = dt * TimeScale;
        if (!Released)
        {
            Clock += scaled;
            if (Phase == RagdollTestPhase.Stacking && Clock >= ReleaseAt) Release();
            return 0;
        }
        Clock += scaled;
        var h = Settings.StepSeconds;
        _accum = MathF.Min(_accum + scaled, h * Settings.MaxSteps);
        var ticks = 0;
        while (_accum >= h)
        {
            _accum -= h;
            Tick();
            ticks++;
        }
        if (ticks > 0) Compose();
        return ticks;
    }

    // Whole ticks for `seconds`, the clock held from now on (before the release the clock runs
    // to it, the rest are ticks): the solver steps they took (none asleep).
    public int StepFor(float seconds)
    {
        if (Rig == null) return 0;
        Held = true;
        var h = Settings.StepSeconds;
        var count = (int)MathF.Round(MathF.Max(0f, seconds) / h);
        var before = _state.Steps;
        var ticks = 0;
        for (var n = 0; n < count; n++)
        {
            Clock += h;
            if (!Released)
            {
                if (Phase == RagdollTestPhase.Stacking && Clock >= ReleaseAt - h * 0.001f) Release();
                continue;
            }
            Tick();
            ticks++;
        }
        if (ticks > 0) Compose();
        return _state.Steps - before;
    }

    // Real time again (Held off).
    public void Unhold() => Held = false;

    private void Tick()
    {
        var rig = Rig!;
        for (var i = 0; i < _scheduled.Count; i++)
        {
            if (_scheduled[i].Tick != Ticks) continue;
            var shot = _scheduled[i];
            if (_fromJoints && shot.Kind == RagdollImpactKind.Point) shot.Point = PointNow(shot);
            Shoot(shot);
            _scheduled.RemoveAt(i--);
        }
        fixed (RagdollPlane* plane = &_plane)
            RagdollSim.Advance(ref _state, rig, Settings.StepSeconds, Settings, RagdollCollision.Plane(plane));
        Ticks++;
    }

    // The stacked shots kill it: released from the held pose.
    private void Release()
    {
        var rig = Rig!;
        _state = new Ragdoll { Scale = 1f };
        var impacts = _stacked.ToArray();
        fixed (RagdollPlane* plane = &_plane)
            LastRelease = RagdollImpacts.Release(ref _state, rig, _heldWorld, Matrix4x4.Identity, _inherited, impacts, ReleaseAt, MathF.Max(Clock, ReleaseAt), Settings,
                RagdollCollision.Plane(plane));
        Hits += LastRelease.Hits;
        Blasts += LastRelease.Blasts;

        // Each joint relative to its body's frame.
        RagRotations rot = default;
        RagdollSim.Rotations(rig, _state, ref rot);
        Span<Matrix4x4> inverse = stackalloc Matrix4x4[RagdollRig.MaxBodies];
        for (var b = 0; b < rig.BodyCount; b++)
            inverse[b] = RagdollSim.InverseFrame(RagdollSim.Frame(rig, b, _state.Pos, rot));
        for (var j = 0; j < _offsets.Length; j++)
            _offsets[j] = _heldWorld[j] * inverse[rig.JointBody[j]];
        Phase = RagdollTestPhase.Released;
        Ticks = 0;
        _accum = 0f;
        Compose();
    }

    // ---- where it is ----

    // A body's capsule middle (its head and tail particles; before the release where the held
    // pose has them), by its bone's name.
    public bool BodyCentre(string bone, out Vector3 centre)
    {
        centre = default;
        if (Rig is not { } rig || Mesh is not { } mesh) return false;
        var joint = mesh.FindJoint(bone);
        if (joint < 0) return false;
        for (var b = 0; b < rig.BodyCount; b++)
        {
            if (rig.Def.Bodies[b].Bone != joint) continue;
            ref readonly var body = ref rig.Bodies[b];
            if (Released)
                centre = (_state.Pos[body.Head] + _state.Pos[body.Tail]) * 0.5f;
            else
            {
                var head = Vector3.Transform(rig.PointLocal[body.Head], _heldWorld[rig.PointJoint[body.Head]]);
                var tail = Vector3.Transform(rig.PointLocal[body.Tail], _heldWorld[rig.PointJoint[body.Tail]]);
                centre = (head + tail) * 0.5f;
            }
            return true;
        }
        return false;
    }

    // A bone's middle (its head to its tail) where the body has it now: its body's capsule middle
    // when it has one, else the bone's own (a head without a body of its own rides its parent's).
    public bool BonePoint(string bone, out Vector3 point)
    {
        if (BodyCentre(bone, out point)) return true;
        if (SourceRig is not { } rig) return false;
        var joint = Array.IndexOf(rig.BoneNames, bone);
        if (joint < 0 || !Matrix4x4.Invert(rig.RestModel[joint], out var inverse)) return false;
        var middle = (rig.Head(joint) + rig.Tail(joint)) * 0.5f;
        point = Vector3.Transform(Vector3.Transform(middle, inverse), World[joint]);
        return true;
    }

    // The mass-weighted centre of the particles (before the release: of the held pose's).
    public Vector3 Centre
    {
        get
        {
            if (Rig is not { } rig) return default;
            var sum = Vector3.Zero;
            var mass = 0f;
            for (var i = 0; i < rig.PointCount; i++)
            {
                var m = 1f / rig.InverseMass[i];
                var p = Released ? _state.Pos[i] : Vector3.Transform(rig.PointLocal[i], _heldWorld[rig.PointJoint[i]]);
                sum += p * m;
                mass += m;
            }
            return mass > 0f ? sum / mass : default;
        }
    }

    // ---- rays ----

    private void Triangulate(MeshFile source)
    {
        var nv = source.Vertices.Count;
        var corners = new List<int>();
        var faces = new List<int>();
        var polygon = new List<Vector3>();
        var all = source.Faces.ToArray();
        _faceVertices = new int[all.Length][];
        for (var f = 0; f < all.Length; f++)
        {
            var v = all[f].Vertices;
            _faceVertices[f] = v;
            if (!MeshFile.IsFaceUsable(all[f], nv)) continue;
            var normal = MeshNormals.Newell(source.Vertices, v);
            if (normal.LengthSquared() < 1e-24f) continue;
            polygon.Clear();
            foreach (var index in v) polygon.Add(source.Vertices[index]);
            var identity = new int[v.Length];
            for (var k = 0; k < identity.Length; k++) identity[k] = k;
            foreach (var (a, b, c) in MeshImporter.Triangulate(polygon, identity, Vector3.Normalize(normal)))
            {
                corners.Add(v[a]);
                corners.Add(v[b]);
                corners.Add(v[c]);
                faces.Add(f);
            }
        }
        _triangleCorners = [.. corners];
        _triangleFaces = [.. faces];
        _tree = null;
        _treeRevision = -1;
    }

    // The skin's triangles where they are drawn now, along a ray: the nearest point and the
    // joint carrying it most (the hit face's vertex nearest the point, its heaviest weight).
    public bool Raycast(Vector3 origin, Vector3 direction, out Vector3 point, out int joint)
    {
        point = default;
        joint = -1;
        if (!Active || SourceRig is not { } rig) return false;
        var positions = Positions;
        if (_tree == null || _treeRevision != Revision)
        {
            _tree = new MeshRayTree(positions, _triangleCorners, _triangleFaces);
            _treeRevision = Revision;
        }
        if (!_tree.Raycast(origin, direction, float.MaxValue, out var t, out var face)) return false;
        point = origin + direction * t;
        var best = float.MaxValue;
        var vertex = -1;
        foreach (var v in _faceVertices[face])
        {
            var d = Vector3.DistanceSquared(positions[v], point);
            if (d < best) { best = d; vertex = v; }
        }
        if (vertex >= 0 && vertex * 4 + 3 < rig.VertexJoints.Length)
        {
            var w = rig.VertexWeights[vertex];
            var k = w.X >= w.Y && w.X >= w.Z && w.X >= w.W ? 0 : w.Y >= w.Z && w.Y >= w.W ? 1 : w.Z >= w.W ? 2 : 3;
            joint = rig.VertexJoints[vertex * 4 + k];
        }
        return true;
    }

    // A shot's point on its joint (Local) where the body is now.
    public Vector3 LocalOn(int joint, Vector3 point)
    {
        var world = World;
        if (joint < 0 || joint >= world.Length || !Matrix4x4.Invert(world[joint], out var inverse)) return point;
        return Vector3.Transform(point, inverse);
    }

    // ---- the skin ----

    private void Compose()
    {
        if (Rig is not { } rig || SourceRig is not { } source || Source is not { } mesh) return;
        RagRotations rot = default;
        RagdollSim.Rotations(rig, _state, ref rot);
        Span<Matrix4x4> frames = stackalloc Matrix4x4[RagdollRig.MaxBodies];
        for (var b = 0; b < rig.BodyCount; b++)
            frames[b] = RagdollSim.Frame(rig, b, _state.Pos, rot);
        var bodies = rig.JointBody;
        for (var j = 0; j < _world.Length; j++)
        {
            _world[j] = _offsets[j] * frames[bodies[j]];
            _skin[j] = source.InverseBind[j] * _world[j];
        }
        var vertices = mesh.Vertices;
        if (vertices.Count == source.VertexWeights.Length)
            for (var v = 0; v < _positions.Length; v++)
                _positions[v] = source.SkinVertex(vertices[v], v, _skin);
        Revision++;
    }
}
