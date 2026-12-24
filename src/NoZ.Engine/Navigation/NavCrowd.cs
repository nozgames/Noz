//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Agents walking a NavMesh (after Detour's crowd, THIRD-PARTY.md):
//  each keeps a corridor (the polygons of its way, from the one it is on to the goal's) and
//  says, every tick, the velocity it wants: toward the first corner of the corridor pulled
//  tight (Nav.StringPull), turned aside by local avoidance when other agents are near. The
//  caller moves it however it moves (the game's own pmove) and tells it where it got to.
//
//    corridor  the polygon it is on is looked for along the corridor first (it has walked
//              into one further on: the ones behind are dropped), else the nearest polygon
//    follow    the goal moved off the corridor's last polygon: onto one joined to it, the
//              corridor grows by it; back onto one of its last few, it ends there (Detour's
//              moveTargetPosition, in short); else, once the way's end is StaleGoal further
//              from the goal than it was when the way was made, it repaths
//    repath    when it has no way, is off its corridor, its goal has moved far (more than
//              max(RepathMove, a fifth of the way left)) or off the corridor's end (follow), a
//              polygon was blocked or opened, or every RepathMs; at most RepathsPerTick a
//              tick, the rest wait their turn
//    goal      a goal off the mesh (on a crate, a ledge) is taken to the nearest point of the
//              mesh its own island has: the way goes as near as it can get
//    avoid     Detour's adaptive velocity sampling (NavAvoidance, ported): velocities round
//              the wanted one scored by how far they are from it and from the current one and
//              how soon they meet another agent or an edge of the mesh; only when other agents
//              are near, so an agent alone walks its corridor exactly; an agent ignores those
//              behind it (they step round it), so a file of agents doesn't stall
//    unstick   not in Detour: walking but held up for UnstickMs (a body caught on a corner, a
//              lip) it steps aside for SideStepMs, alternating sides
//    drops     going down off a ledge: NavCrowd.Drops.cs
//
//  Static, one crowd, fixed capacity (Init): nothing is allocated after Init and SetMesh.
//

using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;

namespace NoZ;

public enum NavAgentState : byte
{
    None,
    Walking,        // on its way
    Arrived,        // at the goal (or as near as the mesh lets it)
    NoMesh,         // not over the mesh (fell off, or no mesh): it walks straight at the goal
    Waiting,        // wants a path; waiting for a repath turn
    LiningUp,       // at a ledge's edge, going to exactly where it may go over (NavCrowd.Drops.cs)
    Dropping,       // over a ledge's edge: straight out and down
}

public unsafe struct NavAgent
{
    public const int MaxPath = 96;
    public const int MaxCorners = 4;

    public bool Active;
    public int Owner;               // the caller's id (an entity number)
    public float Radius;
    public float Height;
    public float MaxSpeed;

    public Vector3 Position;        // feet
    public Vector3 Velocity;        // as last moved (flat)
    public bool Falling;            // going down through the air, as last moved
    public Vector3 Target;          // the goal asked for
    public bool HasTarget;

    public int Poly;                // the polygon it is on (-1 none)
    public int TargetPoly;
    public Vector3 Goal;            // where the way ends: the goal, or the nearest point to it
    public Vector3 PathedTarget;    // the goal asked for when the path was made
    public float GoalOffset;        // how far (flat) the way's end was from the goal asked for, then
    public NavPathStatus Status;
    public NavAgentState State;
    public bool Truncated;          // the way was longer than MaxPath
    public bool NeedsRepath;
    public int FlagsVersion;
    public int RepathTime;          // the next timed repath (ms)
    public int Repaths;

    public int PathCount;
    public fixed int Path[MaxPath];
    public fixed int Links[MaxPath];
    public int CornerCount;
    public fixed float Corners[MaxCorners * 3];

    public Vector3 Desired;         // toward the next corner at full speed
    public Vector3 Steered;         // after avoidance: what to walk
    public bool Avoiding;
    public float AvoidAlong;        // the last sampled avoidance, in the frame of the wanted velocity
    public float AvoidSide;         // (along it and to its left, as fractions of its speed): off ticks turn the new one the same way
    public bool AvoidHeld;          // the last sampling chose a velocity (AvoidAlong/AvoidSide hold it)

    public int BlockedSince;        // walking but held up since (ms), -1 not
    public int SideStepUntil;       // stepping aside until (ms)
    public int Side;                // which way it stepped last (1 left, -1 right)
    public int Unsticks;

    public int Drop;                // the drop link it is going down by (State Dropping), -1 none
    public int DropSince;           // over the edge since (ms)
    public int DropSteered;         // last steered down it (ms)
    public int DropBlockedSince;    // a body under all of its way's next drop since (ms), -1 not
    public int LineUpSince;         // at the edge and not yet where it may go over since (ms), -1 not
    public int LineUpDrop;          // ... by this drop link, LineUpAt m along it
    public float LineUpAt;
    public int DropPaceOf;          // how fast it goes over drop link DropPaceOf near DropPaceAt m along it
    public float DropPaceAt;
    public float DropPace;
    public int DropShut;            // the link that didn't let it down, left out until DropShutUntil
    public int DropShutUntil;

    public readonly Vector3 Corner(int i) => new(Corners[i * 3], Corners[i * 3 + 1], Corners[i * 3 + 2]);
    // Where it goes matters to the decimetre: a body that walks the way it faces turns there first.
    public readonly bool Precise => State is NavAgentState.LiningUp or NavAgentState.Dropping;
    public readonly float SpeedFraction => MaxSpeed > 0f ? Math.Clamp(Steered.Length() / MaxSpeed, 0f, 1f) : 0f;
}

public static unsafe partial class NavCrowd
{
    public static int RepathsPerTick = 4;
    public static int RepathMs = 1500;
    public static float RepathMove = 1f;
    public static bool Follow = true;
    public static long FollowGrown { get; private set; }       // corridor grown onto the goal's polygon
    public static long FollowTrimmed { get; private set; }     // corridor ended at one of its own
    public static long FollowStale { get; private set; }       // the way's end too far from the goal: repath
    public static float StaleGoal = 0.75f;
    public static float CornerReached = 0.15f;
    public static float BlockedSpeed = 0.15f;       // of MaxSpeed: slower than this while walking is held up
    public static int UnstickMs = 600;
    public static int SideStepMs = 400;
    public static float SideStepAngle = 70f;
    private const float SideStepLook = 0.25f;       // seconds: it slows down for an edge this far ahead of a step aside
    public static float AvoidHorizon = 1f;      // seconds ahead it looks for what it may meet
    public static float WallClear = 0.1f;       // from an edge of the (already eroded) mesh
    public static bool Avoidance = true;
    // Avoidance samples every AvoidInterval ticks per agent, staggered by owner; the ticks between
    // turn the wanted velocity as the last sampling did (1: every tick, as Detour does).
    public static int AvoidInterval = 2;
    public static Vector3 FindExtents = new(1.5f, 1.5f, 1.5f);
    public static Vector3 GoalExtents = new(2f, 3f, 2f);
    public static Vector3 FarGoalExtents = new(10f, 6f, 10f);

    private static NavAgent* _agents;
    private static int _capacity;
    private static int _count;          // highest used slot + 1
    private static NavMesh* _mesh;
    private static int _time;
    private static int _repathsLeft;
    private static int _tick;

    public static int Capacity => _capacity;
    public static int SlotCount => _count;
    public static NavMesh* Mesh => _mesh;
    public static bool HasMesh => _mesh != null && _mesh->IsCreated && _mesh->PolyCount > 0;

    // Per tick measurements (BeginTick moves the running ones over).
    public static long AvoidCalls;          // avoidance run (neighbours looked for) since start
    public static long AvoidSamplings;      // ... that sampled velocities (someone near, not clear ahead)
    public static int RepathsLastTick { get; private set; }
    public static long RepathsTotal { get; private set; }
    public static double LastTickUs { get; private set; }
    public static double MaxTickUs { get; private set; }
    public static int AgentsLastTick { get; private set; }
    private static long _ticks;
    private static int _repaths;
    private static int _agentsThisTick;

    // Profiling (the game's per-section timing; off: nothing measured): Stopwatch ticks summed
    // until taken.
    public static bool Profile;
    private static long _profileSteer;
    private static long _profileRepath;
    private static long _profileAvoid;
    public static long TakeSteerTicks() { var t = _profileSteer; _profileSteer = 0; return t; }
    public static long TakeRepathTicks() { var t = _profileRepath; _profileRepath = 0; return t; }
    public static long TakeAvoidTicks() { var t = _profileAvoid; _profileAvoid = 0; return t; }

    public static void Init(int capacity)
    {
        Shutdown();
        _capacity = capacity;
        _agents = (NavAgent*)NativeMemory.AllocZeroed((nuint)capacity, (nuint)sizeof(NavAgent));
        _near = (Near*)NativeMemory.AllocZeroed(MostRound, (nuint)sizeof(Near));
        _walls = (Wall*)NativeMemory.AllocZeroed(MostWalls, (nuint)sizeof(Wall));
        _pattern = (float*)NativeMemory.AllocZeroed((7 * 3 + 1) * 2, sizeof(float));
        _bodies = (NavBody*)NativeMemory.AllocZeroed(MaxBodies, (nuint)sizeof(NavBody));
        _bodyCount = 0;
        _count = 0;
        _tick = 0;
    }

    public static void Shutdown()
    {
        if (_agents != null) NativeMemory.Free(_agents);
        if (_near != null) NativeMemory.Free(_near);
        if (_walls != null) NativeMemory.Free(_walls);
        if (_pattern != null) NativeMemory.Free(_pattern);
        if (_bodies != null) NativeMemory.Free(_bodies);
        _agents = null;
        _near = null;
        _walls = null;
        _pattern = null;
        _bodies = null;
        _bodyCount = 0;
        _capacity = 0;
        _count = 0;
        _mesh = null;
    }

    // The mesh every agent walks (null: none, they walk straight). Every agent is removed.
    public static void SetMesh(NavMesh* mesh)
    {
        _mesh = mesh;
        Clear();
    }

    public static void Clear()
    {
        if (_agents != null) new Span<NavAgent>(_agents, _capacity).Clear();
        _count = 0;
        _tick = 0;          // the avoidance stagger starts over: the same level and seed, the same fight
        MaxTickUs = 0;
        RepathsTotal = 0;
        FollowGrown = FollowTrimmed = FollowStale = 0;
        _bodyCount = 0;
        LedgesLeft = DropsGivenUp = 0;
    }

    public static int Add(int owner, in Vector3 feet, float radius, float height, float maxSpeed)
    {
        for (var slot = 0; slot < _capacity; slot++)
        {
            if (_agents[slot].Active) continue;
            ref var a = ref _agents[slot];
            a = default;
            a.Active = true;
            a.Owner = owner;
            a.Radius = radius;
            a.Height = height;
            a.MaxSpeed = maxSpeed;
            a.Position = feet;
            a.Poly = -1;
            a.TargetPoly = -1;
            a.NeedsRepath = true;
            a.BlockedSince = -1;
            a.Drop = a.DropShut = a.DropPaceOf = a.DropBlockedSince = a.LineUpSince = -1;
            a.Side = (owner & 1) == 0 ? 1 : -1;
            if (slot >= _count) _count = slot + 1;
            return slot;
        }
        return -1;
    }

    public static void Remove(int slot)
    {
        if ((uint)slot >= (uint)_capacity) return;
        _agents[slot] = default;
        while (_count > 0 && !_agents[_count - 1].Active) _count--;
    }

    public static ref NavAgent Get(int slot) => ref _agents[slot];

    public static int ActiveCount
    {
        get
        {
            var n = 0;
            for (var i = 0; i < _count; i++) if (_agents[i].Active) n++;
            return n;
        }
    }

    // Once a tick before any agent steers: the repath budget and the clock (ms). The caller then
    // tells where the bodies are that are no agents (AddBody).
    public static void BeginTick(int timeMs)
    {
        LastTickUs = _ticks * 1_000_000.0 / Stopwatch.Frequency;
        if (LastTickUs > MaxTickUs) MaxTickUs = LastTickUs;
        RepathsLastTick = _repaths;
        AgentsLastTick = _agentsThisTick;
        _ticks = 0;
        _repaths = 0;
        _agentsThisTick = 0;
        _time = timeMs;
        _tick++;
        _repathsLeft = RepathsPerTick;
        _bodyCount = 0;
    }

    public static void SetTarget(int slot, in Vector3 target)
    {
        ref var a = ref _agents[slot];
        a.Target = target;
        a.HasTarget = true;
    }

    public static void ClearTarget(int slot)
    {
        ref var a = ref _agents[slot];
        a.HasTarget = false;
        a.PathCount = 0;
        a.CornerCount = 0;
        a.State = NavAgentState.None;
        a.Desired = a.Steered = Vector3.Zero;
        a.BlockedSince = -1;
        a.SideStepUntil = 0;
        a.Drop = a.DropBlockedSince = a.LineUpSince = -1;
    }

    // Where it got to after it moved (feet), and its velocity.
    public static void Moved(int slot, in Vector3 feet, in Vector3 velocity)
    {
        ref var a = ref _agents[slot];
        a.Position = feet;
        a.Velocity = new Vector3(velocity.X, 0f, velocity.Z);
        a.Falling = velocity.Y < -FallingSpeed;

        // Held up: its way wants it walking (half speed or more) and it hardly moves (stopped by
        // something, or avoidance found no way past).
        var wants = a.HasTarget && a.State == NavAgentState.Walking
            && a.Desired.LengthSquared() > a.MaxSpeed * a.MaxSpeed * 0.25f;
        var slow = a.Velocity.LengthSquared() < a.MaxSpeed * a.MaxSpeed * (BlockedSpeed * BlockedSpeed);
        if (!wants || !slow) a.BlockedSince = -1;
        else if (a.BlockedSince < 0) a.BlockedSince = _time;
    }

    // The velocity it wants to walk this tick (flat, up to MaxSpeed).
    public static Vector3 Steer(int slot)
    {
        var start = Stopwatch.GetTimestamp();
        ref var a = ref _agents[slot];
        _agentsThisTick++;
        Update(ref a);
        a.Avoiding = false;
        a.Steered = a.Desired;
        if (Avoidance && a.State != NavAgentState.Dropping && a.Desired.LengthSquared() > 1e-6f)
        {
            if (AvoidInterval <= 1 || (uint)(a.Owner + _tick) % (uint)AvoidInterval == 0)
            {
                var avoidStart = Profile ? Stopwatch.GetTimestamp() : 0;
                a.AvoidHeld = false;
                if (Avoid(slot, ref a, out var chosen))
                {
                    a.Steered = chosen;
                    a.Avoiding = true;
                    // In the wanted velocity's frame (x along, z to its left), per its speed squared.
                    var d = a.Desired;
                    var speed2 = d.X * d.X + d.Z * d.Z;
                    a.AvoidAlong = (chosen.X * d.X + chosen.Z * d.Z) / speed2;
                    a.AvoidSide = (d.X * chosen.Z - d.Z * chosen.X) / speed2;
                    a.AvoidHeld = true;
                }
                if (Profile) _profileAvoid += Stopwatch.GetTimestamp() - avoidStart;
            }
            else if (a.AvoidHeld)
            {
                // Between samplings: the new wanted velocity turned and scaled as the last one was.
                var d = a.Desired;
                a.Steered = new Vector3(d.X * a.AvoidAlong - d.Z * a.AvoidSide, 0f, d.Z * a.AvoidAlong + d.X * a.AvoidSide);
                a.Avoiding = true;
            }
        }
        else a.AvoidHeld = false;
        Unstick(ref a);
        var took = Stopwatch.GetTimestamp() - start;
        _ticks += took;
        if (Profile) _profileSteer += took;
        return a.Steered;
    }

    // Held up for UnstickMs (a body caught on a corner the mesh cuts closer than it gets, a
    // lip at the foot of a wall, two face to face): step aside, SideStepAngle off its way for
    // SideStepMs, the other side from last time (the one with more room before a ledge), then carry on.
    // It steps past the mesh's edge beside a wall, which is how it comes off a corner, but never over a ledge.
    private static void Unstick(ref NavAgent a)
    {
        if (a.State != NavAgentState.Walking) return;
        var way = a.Steered.LengthSquared() > a.MaxSpeed * a.MaxSpeed * 0.25f ? a.Steered : a.Desired;
        if (_time >= a.SideStepUntil && a.BlockedSince >= 0 && _time - a.BlockedSince >= UnstickMs)
        {
            a.Side = a.Side > 0 ? -1 : 1;
            if (RoomAhead(a, Aside(way, a.Side), SideStepMs * 0.001f) < RoomAhead(a, Aside(way, -a.Side), SideStepMs * 0.001f)) a.Side = -a.Side;
            a.SideStepUntil = _time + SideStepMs;
            a.BlockedSince = -1;
            a.Unsticks++;
        }
        if (_time >= a.SideStepUntil) return;
        var aside = Aside(way, a.Side);
        a.Steered = aside * RoomAhead(a, aside, SideStepLook);
    }

    private static Vector3 Aside(in Vector3 way, int side)
    {
        var (sin, cos) = MathF.SinCos(SideStepAngle * (MathF.PI / 180f) * side);
        return new Vector3(way.X * cos - way.Z * sin, 0f, way.X * sin + way.Z * cos);
    }

    // How much of `seconds` at velocity comes before a ledge, 0..1: an edge of the mesh with floor of it lower down
    // beyond (both eroded by the agent's radius). 1 beside a wall.
    private static float RoomAhead(in NavAgent a, in Vector3 velocity, float seconds)
    {
        if (!HasMesh || a.Poly < 0) return 1f;
        ref var mesh = ref *_mesh;
        var from = Nav.ClosestPoint(mesh, a.Poly, a.Position, out _);       // it may stand in the margin by an edge
        if (!Nav.Raycast(mesh, a.Poly, from, from + velocity * seconds, out var room, out _)) return 1f;
        var reach = mesh.Settings.AgentRadius * 2f + mesh.Settings.CellSize * 2f;
        var below = mesh.Settings.AgentMaxDrop * 0.5f;
        var beyond = from + velocity * (seconds * room) + Vector3.Normalize(velocity with { Y = 0f }) * reach - new Vector3(0f, below + mesh.Settings.AgentClimb, 0f);
        return Nav.FindNearestPoly(ref mesh, beyond, new Vector3(reach, below, reach), out _) >= 0 ? room : 1f;
    }

    // ------------------------------------------------------------------ corridor

    private static bool OverAt(ref NavMesh mesh, int poly, in Vector3 p) =>
        Nav.IsOver(mesh, poly, p) && MathF.Abs(Nav.HeightOver(mesh, poly, p) - p.Y) < 1.2f;

    private static void Update(ref NavAgent a)
    {
        a.CornerCount = 0;
        a.Desired = Vector3.Zero;
        if (!a.HasTarget)
        {
            a.State = NavAgentState.None;
            return;
        }

        if (!HasMesh)
        {
            Straight(ref a, a.Target);
            a.State = NavAgentState.NoMesh;
            return;
        }
        ref var mesh = ref *_mesh;
        var who = DropperOf(a);
        if (a.Drop >= 0 && GoDown(ref mesh, ref a, who)) return;

        // The polygon it is on: along the corridor first.
        var onCorridor = false;
        if (a.PathCount > 0)
        {
            for (var i = 0; i < a.PathCount; i++)
            {
                if (!OverAt(ref mesh, a.Path[i], a.Position)) continue;
                Trim(ref a, i);
                onCorridor = true;
                break;
            }
        }
        if (!onCorridor)
        {
            var poly = a.Poly >= 0 && a.Poly < mesh.PolyCount && OverAt(ref mesh, a.Poly, a.Position)
                ? a.Poly
                : Nav.FindNearestPoly(ref mesh, a.Position, FindExtents, out _);
            a.Poly = poly;
            if (poly < 0)
            {
                Straight(ref a, a.Target);
                a.State = NavAgentState.NoMesh;
                return;
            }
            // Pushed off the mesh's edge beside its corridor (into the margin by a wall): still on it.
            if (a.PathCount > 0 && a.Path[0] == poly) onCorridor = true;
            else
            {
                for (var i = 1; i < a.PathCount && !onCorridor; i++)
                {
                    if (a.Path[i] != poly) continue;
                    Trim(ref a, i);
                    onCorridor = true;
                }
            }
        }
        else a.Poly = a.Path[0];

        if (LeaveBlocked(ref mesh, ref a)) return;

        if (Follow && onCorridor) FollowGoal(ref mesh, ref a);

        // Does it want a new way?
        if (!onCorridor || a.PathCount == 0 || a.FlagsVersion != mesh.FlagsVersion || _time >= a.RepathTime ||
            (a.Truncated && a.PathCount < 8))
            a.NeedsRepath = true;
        else
        {
            var moved = Vector3.Distance(a.Target, a.PathedTarget);
            var left = Vector3.Distance(a.Position, a.Target);
            if (moved > MathF.Max(RepathMove, left * 0.2f)) a.NeedsRepath = true;
        }

        if (a.NeedsRepath && _repathsLeft > 0)
        {
            _repathsLeft--;
            var repathStart = Profile ? Stopwatch.GetTimestamp() : 0;
            Repath(ref mesh, ref a);
            if (Profile) _profileRepath += Stopwatch.GetTimestamp() - repathStart;
        }

        if (a.PathCount == 0)
        {
            // Waiting for its turn: toward the goal while it can see it, else stand.
            a.State = NavAgentState.Waiting;
            if (!Nav.Raycast(mesh, a.Poly, a.Position, a.Target, out _, out _)) Straight(ref a, a.Target);
            return;
        }

        // Where the way ends: the goal itself while it is over the last polygon.
        var last = a.Path[a.PathCount - 1];
        var goal = a.Status == NavPathStatus.Complete && !a.Truncated && OverAt(ref mesh, last, a.Target)
            ? new Vector3(a.Target.X, Nav.HeightOver(mesh, last, a.Target), a.Target.Z)
            : a.Goal;

        // Over the edge of the ledge it goes down from: straight out until it falls.
        if (LeaveLedge(ref mesh, ref a, who)) return;

        var corners = stackalloc Vector3[NavAgent.MaxCorners];
        int count;
        fixed (int* links = a.Links)
            count = Nav.StringPull(mesh, a.Position, goal, links, a.PathCount - 1, corners, NavAgent.MaxCorners, &who);
        DropBlocked(ref a, who.Blocked);
        a.CornerCount = count;
        for (var i = 0; i < count; i++)
        {
            a.Corners[i * 3] = corners[i].X;
            a.Corners[i * 3 + 1] = corners[i].Y;
            a.Corners[i * 3 + 2] = corners[i].Z;
        }

        a.State = NavAgentState.Walking;
        if (LineUp(ref mesh, ref a, who)) return;

        // The first corner it hasn't reached.
        var next = 0;
        while (next < count - 1 && Flat(corners[next] - a.Position).LengthSquared() < CornerReached * CornerReached) next++;
        var to = Flat(corners[next] - a.Position);
        var distance = to.Length();
        if (next == count - 1 && distance < CornerReached)
        {
            a.State = NavAgentState.Arrived;
            return;
        }
        a.Desired = distance > 1e-5f ? to * (a.MaxSpeed / distance) : Vector3.Zero;
    }

    // Pushed onto blocked floor: off it the nearest way, and only then on. A way made from there leads
    // straight across what blocks it (ch1_yard_siege: through a brazier, or into the gap beside it that
    // is no wider than a body, where enemies stood for seconds, 2026-12-24).
    private static bool LeaveBlocked(ref NavMesh mesh, ref NavAgent a)
    {
        ref var pl = ref mesh.Polys[a.Poly];
        if ((pl.Flags & NavPolyFlags.Blocked) == 0) return false;
        if (Nav.FindNearestPoly(ref mesh, a.Position, GoalExtents, out var off, pl.Island, skipBlocked: true) < 0) return false;
        Straight(ref a, off);
        if (a.Desired == Vector3.Zero) return false;
        a.State = NavAgentState.Walking;
        a.NeedsRepath = true;
        return true;
    }

    private static Vector3 Flat(in Vector3 v) => new(v.X, 0f, v.Z);

    private static void Straight(ref NavAgent a, in Vector3 to)
    {
        var d = Flat(to - a.Position);
        var length = d.Length();
        a.Desired = length > 1e-4f ? d * (a.MaxSpeed / length) : Vector3.Zero;
    }

    private static void Trim(ref NavAgent a, int first)
    {
        if (first <= 0) return;
        var left = a.PathCount - first;
        for (var i = 0; i < left; i++)
        {
            a.Path[i] = a.Path[i + first];
            a.Links[i] = a.Links[i + first];
        }
        a.PathCount = left;
    }

    // The goal moved off the corridor's last polygon since the way was made (and no repath yet):
    // onto a polygon joined to it, the corridor grows by that one; back onto one of its last
    // few, the corridor ends there. Else, once the way ends StaleGoal further from the goal than
    // it did, it wants a new way (the goal is off the mesh: by a wall, on a crate; or it went
    // further than a polygon).
    private const int FollowBack = 4;

    private static void FollowGoal(ref NavMesh mesh, ref NavAgent a)
    {
        if (a.PathCount == 0 || a.Status != NavPathStatus.Complete || a.Truncated) return;
        var last = a.Path[a.PathCount - 1];
        if (OverAt(ref mesh, last, a.Target)) return;

        for (var i = a.PathCount - 2; i >= 0 && i >= a.PathCount - 1 - FollowBack; i--)
        {
            if (!OverAt(ref mesh, a.Path[i], a.Target)) continue;
            a.PathCount = i + 1;
            a.Links[i] = -1;
            FollowTrimmed++;
            Followed(ref mesh, ref a, a.Path[i]);
            return;
        }

        ref var pl = ref mesh.Polys[last];
        for (var l = 0; l < pl.LinkCount && a.PathCount < NavAgent.MaxPath; l++)
        {
            var to = mesh.Links[pl.FirstLink + l].To;
            if ((mesh.Polys[to].Flags & NavPolyFlags.Blocked) != 0 || !OverAt(ref mesh, to, a.Target)) continue;
            a.Links[a.PathCount - 1] = pl.FirstLink + l;
            a.Path[a.PathCount] = to;
            a.Links[a.PathCount] = -1;
            a.PathCount++;
            FollowGrown++;
            Followed(ref mesh, ref a, to);
            return;
        }

        if (!a.NeedsRepath && Flat(a.Goal - a.Target).Length() > a.GoalOffset + StaleGoal)
        {
            a.NeedsRepath = true;
            FollowStale++;
        }
    }

    private static void Followed(ref NavMesh mesh, ref NavAgent a, int poly)
    {
        a.TargetPoly = poly;
        a.Goal = new Vector3(a.Target.X, Nav.HeightOver(mesh, poly, a.Target), a.Target.Z);
        a.GoalOffset = 0f;
    }

    private static void Repath(ref NavMesh mesh, ref NavAgent a)
    {
        _repaths++;
        RepathsTotal++;
        a.Repaths++;
        a.NeedsRepath = false;
        a.FlagsVersion = mesh.FlagsVersion;
        // Spread over agents so they don't all repath on the same tick.
        a.RepathTime = _time + RepathMs + (a.Owner * 37) % 400;
        a.PathedTarget = a.Target;
        a.Truncated = false;

        var island = mesh.Polys[a.Poly].Island;
        var goalPoly = Nav.FindNearestPoly(ref mesh, a.Target, GoalExtents, out var goal, island, skipBlocked: true);
        if (goalPoly < 0) goalPoly = Nav.FindNearestPoly(ref mesh, a.Target, FarGoalExtents, out goal, island, skipBlocked: true);
        if (goalPoly < 0)
        {
            // Nothing of its island near the goal: as near as the search gets (Partial).
            goalPoly = -1;
            goal = a.Target;
        }

        a.TargetPoly = goalPoly;
        NavPathStatus status;
        int count;
        Vector3 reached;
        var who = DropperOf(a);
        who.Keep = NextDrop(mesh, a);
        fixed (int* path = a.Path)
        fixed (int* links = a.Links)
            status = Nav.FindPath(ref mesh, a.Poly, a.Position, goalPoly, goal, path, links, NavAgent.MaxPath, out count, out reached, &who);
        a.Status = status;
        a.PathCount = status == NavPathStatus.Failed ? 0 : count;
        a.Goal = status == NavPathStatus.Complete ? goal : reached;
        a.GoalOffset = Flat(a.Goal - a.Target).Length();
        if (status == NavPathStatus.Complete && count == NavAgent.MaxPath && a.Path[count - 1] != goalPoly)
        {
            a.Truncated = true;
            a.Goal = mesh.Polys[a.Path[count - 1]].Center;
        }
    }

    // ------------------------------------------------------------------ avoidance

    private const int MostRound = 6;
    private const int MostWalls = 6;
    private const float WallReach = 1f;     // edges looked at: within this of the agent's disc
    private const float Margin = 0.05f;
    private const float WeightWanted = 1f;
    private const float WeightCurrent = 0.3f;
    private const float WeightTime = 1.5f;
    private const float LeftBias = 0.02f;
    private const float VelocityBias = 0.4f;
    // Detour's adaptive sampling at RecastDemo's "medium" quality.
    private const int Divisions = 5;
    private const int Rings = 2;
    private const int Depth = 2;

    // What Soonest needs of another agent and of a wall that doesn't depend on the velocity
    // tried, worked out once per Avoid (by the expressions TimeToAgent, TimeToWall and
    // TimeToDisc have always used, so the numbers are the same bit for bit).
    private struct Near
    {
        public Vector3 Offset;
        public Vector3 Velocity;
        public float Radius;
        public float Distance;
        public float C;             // |offset|^2 - radius^2
    }

    private struct Wall
    {
        public Vector3 From;
        public Vector3 To;
        public float Distance;
        public Vector3 Along;       // To - From
        public float Length2;
        public bool Point;          // too short: a disc at From
        public bool Close;          // already within the clear radius: only straight into it is shut
        public float NearX;         // the nearest point of it
        public float NearZ;
        public float HalfNear2;     // 0.5 * |near|^2
        public float NormalX;
        public float NormalZ;
        public float Num;           // side * radius + From . normal
        public float FromApart;     // |From|^2, |To|^2
        public float ToApart;
    }

    private static Near* _near;
    private static Wall* _walls;
    private static float* _pattern;
    private static int _nearCount;
    private static int _wallCount;

    private static bool Avoid(int slot, ref NavAgent me, out Vector3 chosen)
    {
        chosen = me.Desired;
        var speed = me.Desired.Length();
        if (speed < 1e-4f) return false;
        AvoidCalls++;
        var horizon = AvoidHorizon;

        // The nearest agents (all of them looked at: a crowd is small).
        _nearCount = 0;
        _wallCount = 0;
        var reach = me.Radius * 2f + (speed + me.MaxSpeed) * horizon;
        for (var i = 0; i < _count; i++)
        {
            if (i == slot) continue;
            ref var other = ref _agents[i];
            if (!other.Active) continue;
            if (other.Position.Y >= me.Position.Y + me.Height || other.Position.Y + other.Height <= me.Position.Y) continue;
            var offset = Flat(other.Position - me.Position);
            // Far past reach (a metre to spare for rounding): no square root.
            var far = reach + other.Radius + 1f;
            if (offset.X * offset.X + offset.Z * offset.Z > far * far) continue;
            var distance = offset.Length();
            if (distance - other.Radius > reach) continue;
            // Behind it (going its way): that one steps round this one, not this one round it
            // (Unity's avoidance priority, by who is ahead). Agents in a file through a gap
            // otherwise all slow for each other and stand.
            if (Vector3.Dot(offset, me.Desired) < 0f) continue;
            Keep(offset, other.Velocity, me.Radius + other.Radius + Margin, distance);
        }
        if (_nearCount == 0) return false;

        // The edges of the mesh near it (its corridor's first polygons and theirs beside them),
        // as Detour's crowd gathers its boundary.
        if (HasMesh && me.Poly >= 0)
        {
            ref var mesh = ref *_mesh;
            var wallReach = me.Radius + WallReach;
            var polys = Math.Min(me.PathCount, 3);
            if (polys == 0) GatherWalls(ref mesh, me.Poly, me.Position, wallReach, -1);
            for (var i = 0; i < polys; i++)
            {
                var poly = me.Path[i];
                GatherWalls(ref mesh, poly, me.Position, wallReach, i + 1 < me.PathCount ? me.Path[i + 1] : -1);
                ref var pl = ref mesh.Polys[poly];
                for (var l = 0; l < pl.LinkCount; l++)
                {
                    ref var link = ref mesh.Links[pl.FirstLink + l];
                    if ((link.Flags & NavLinkFlags.Drop) != 0) continue;     // the floor below: not its walls
                    var to = link.To;
                    if (i + 1 < polys && me.Path[i + 1] == to) continue;
                    if ((mesh.Polys[to].Flags & NavPolyFlags.Blocked) == 0) GatherWalls(ref mesh, to, me.Position, wallReach, -1);
                }
            }
        }

        var wanted = me.Desired;
        var current = me.Velocity;
        var clear = WallClear;

        // Clear ahead: no velocity can score better than the wanted one (the others are further
        // from it by more than they can be nearer the current one), so no sampling.
        if (Soonest(wanted, current, horizon, clear) >= horizon) return false;
        AvoidSamplings++;
        var most = MathF.Max(me.MaxSpeed, speed);
        var count = Pattern(wanted.X / speed, wanted.Z / speed);
        var ringReach = most * (1f - VelocityBias);
        var centre = wanted * VelocityBias;
        for (var depth = 0; depth < Depth; depth++)
        {
            var best = float.MaxValue;
            var bestVelocity = Vector3.Zero;
            for (var i = 0; i < count; i++)
            {
                var velocity = new Vector3(centre.X + _pattern[i * 2] * ringReach, 0f, centre.Z + _pattern[i * 2 + 1] * ringReach);
                if (velocity.X * velocity.X + velocity.Z * velocity.Z > (most + 0.001f) * (most + 0.001f)) continue;

                var penalty = WeightWanted * (velocity - wanted).Length() / most + WeightCurrent * (velocity - current).Length() / most;
                if (wanted.X * velocity.Z - wanted.Z * velocity.X > 1e-6f) penalty += LeftBias;
                if (penalty + WeightTime * (1f / 1.1f) >= best) continue;

                penalty += WeightTime / (0.1f + Soonest(velocity, current, horizon, clear, penalty, best) / horizon);
                if (penalty < best)
                {
                    best = penalty;
                    bestVelocity = velocity;
                }
            }
            centre = bestVelocity;
            ringReach *= 0.5f;
        }

        chosen = centre;
        return true;
    }

    // A ledge with a drop link off it is a wall, unless the corridor drops there (next).
    private static void GatherWalls(ref NavMesh mesh, int poly, in Vector3 position, float reach, int next)
    {
        ref var pl = ref mesh.Polys[poly];
        var v = mesh.Vertices + pl.FirstVertex;
        for (int e = 0, n = pl.VertexCount; e < n; e++)
        {
            // An edge with an open way through it is not a wall.
            var open = false;
            for (var l = 0; l < pl.LinkCount && !open; l++)
            {
                ref var link = ref mesh.Links[pl.FirstLink + l];
                open = link.Edge == e && (mesh.Polys[link.To].Flags & NavPolyFlags.Blocked) == 0
                    && ((link.Flags & NavLinkFlags.Drop) == 0 || link.To == next);
            }
            if (open) continue;
            var from = Flat(v[e] - position);
            var to = Flat(v[e + 1 < n ? e + 1 : 0] - position);
            var distance = DistanceToWall(from, to);
            if (distance > reach) continue;
            KeepWall(from, to, distance);
        }
    }

    private static void Keep(in Vector3 offset, in Vector3 velocity, float radius, float distance)
    {
        var at = _nearCount;
        if (at == MostRound)
        {
            at = 0;
            for (var i = 1; i < MostRound; i++)
                if (_near[i].Distance > _near[at].Distance) at = i;
            if (_near[at].Distance <= distance) return;
        }
        else _nearCount++;
        _near[at] = new Near { Offset = offset, Velocity = velocity, Radius = radius, Distance = distance,
            C = offset.X * offset.X + offset.Z * offset.Z - radius * radius };
    }

    private static void KeepWall(in Vector3 from, in Vector3 to, float distance)
    {
        var at = _wallCount;
        if (at == MostWalls)
        {
            at = 0;
            for (var i = 1; i < MostWalls; i++)
                if (_walls[i].Distance > _walls[at].Distance) at = i;
            if (_walls[at].Distance <= distance) return;
        }
        else _wallCount++;
        ref var w = ref _walls[at];
        w = new Wall { From = from, To = to, Distance = distance };
        PrepareWall(ref w, WallClear);
    }

    // Detour's sample pattern round a centre of 0 and radius 1, turned to the wanted direction.
    private static readonly float PatternTurn = MathF.PI * 2f / Divisions;
    private static readonly float PatternCos = MathF.Cos(PatternTurn);
    private static readonly float PatternSin = MathF.Sin(PatternTurn);
    private static readonly float PatternHalfCos = MathF.Cos(PatternTurn * 0.5f);
    private static readonly float PatternHalfSin = MathF.Sin(PatternTurn * 0.5f);
    private static int Pattern(float x, float z)
    {
        const int divisions = Divisions;
        const int rings = Rings;
        var c = PatternCos;
        var s = PatternSin;
        var halfC = PatternHalfCos;
        var halfS = PatternHalfSin;
        var turnedX = x * halfC - z * halfS;
        var turnedZ = x * halfS + z * halfC;

        _pattern[0] = 0f;
        _pattern[1] = 0f;
        var count = 1;
        for (var ring = 0; ring < rings; ring++)
        {
            var size = (float)(rings - ring) / rings;
            _pattern[count * 2] = (ring % 2 == 0 ? x : turnedX) * size;
            _pattern[count * 2 + 1] = (ring % 2 == 0 ? z : turnedZ) * size;
            var right = count;
            var left = count;
            count++;
            for (var i = 1; i < divisions - 1; i += 2)
            {
                float rx = _pattern[right * 2], rz = _pattern[right * 2 + 1];
                float lx = _pattern[left * 2], lz = _pattern[left * 2 + 1];
                _pattern[count * 2] = rx * c + rz * s;
                _pattern[count * 2 + 1] = -rx * s + rz * c;
                _pattern[count * 2 + 2] = lx * c - lz * s;
                _pattern[count * 2 + 3] = lx * s + lz * c;
                right = count;
                left = count + 1;
                count += 2;
            }
            // (An even number of divisions would add one more, on the left: Divisions is odd.)
        }
        return count;
    }

    // The soonest it meets another agent (which takes half of the way round, as Detour's
    // crowd has it) or an edge of the mesh, or the horizon.
    //
    // With penalty and best (a sample being scored): it stops as soon as the sample can't beat
    // best, returning the soonest so far. The soonest only falls and the score only rises as it
    // falls (every step of WeightTime / (0.1 + soonest / horizon) is monotonic in floats too), so
    // the sample scores best or worse either way: the same choice, sooner.
    private static float Soonest(in Vector3 velocity, in Vector3 current, float horizon, float clear,
        float penalty = 0f, float best = float.PositiveInfinity)
    {
        var soonest = horizon;
        for (var i = 0; i < _nearCount; i++)
        {
            ref var other = ref _near[i];
            var t = MathF.Min(soonest, TimeToAgent(other, velocity * 2f - current - other.Velocity, soonest));
            if (t <= 0f) return 0f;
            var fell = t < soonest;
            soonest = t;
            if (fell && penalty + WeightTime / (0.1f + soonest / horizon) >= best) return soonest;
        }
        if (_wallCount == 0) return soonest;
        var speed2 = velocity.X * velocity.X + velocity.Z * velocity.Z;
        for (var i = 0; i < _wallCount; i++)
        {
            ref var wall = ref _walls[i];
            var t = MathF.Min(soonest, TimeToWall(wall, velocity, speed2, clear, soonest));
            if (t <= 0f) return 0f;
            var fell = t < soonest;
            soonest = t;
            if (fell && penalty + WeightTime / (0.1f + soonest / horizon) >= best) return soonest;
        }
        return soonest;
    }

    // TimeToAgent with the other's C worked out (Near).
    private static float TimeToAgent(in Near other, in Vector3 velocity, float limit)
    {
        var a = velocity.X * velocity.X + velocity.Z * velocity.Z;
        if (a < 1e-4f) return limit;
        var b = velocity.X * other.Offset.X + velocity.Z * other.Offset.Z;
        var c = other.C;
        var d = b * b - a * c;
        if (d < 0f) return limit;
        var root = MathF.Sqrt(d);
        var enter = (b - root) / a;
        var leave = (b + root) / a;
        if (enter < 0f && leave > 0f) enter = -enter * 0.5f;
        return enter >= 0f && enter < limit ? enter : limit;
    }

    // TimeToWall's velocity-free part (the wall's radius is the clear distance).
    private static void PrepareWall(ref Wall w, float radius)
    {
        var from = w.From;
        var along = w.To - from;
        w.Along = along;
        w.Length2 = along.X * along.X + along.Z * along.Z;
        w.FromApart = from.X * from.X + from.Z * from.Z;
        w.ToApart = w.To.X * w.To.X + w.To.Z * w.To.Z;
        if (w.Length2 < 1e-12f)
        {
            w.Point = true;
            return;
        }
        var u = Math.Clamp(-(from.X * along.X + from.Z * along.Z) / w.Length2, 0f, 1f);
        w.NearX = from.X + along.X * u;
        w.NearZ = from.Z + along.Z * u;
        var near2 = w.NearX * w.NearX + w.NearZ * w.NearZ;
        if (near2 <= radius * radius)
        {
            w.Close = true;
            w.HalfNear2 = 0.5f * near2;
            return;
        }
        var length = MathF.Sqrt(w.Length2);
        w.NormalX = -along.Z / length;
        w.NormalZ = along.X / length;
        var side = -(from.X * w.NormalX + from.Z * w.NormalZ) >= 0f ? 1f : -1f;
        w.Num = side * radius + from.X * w.NormalX + from.Z * w.NormalZ;
    }

    // TimeToWall from a prepared wall; speed2 = |velocity|^2 (flat).
    private static float TimeToWall(in Wall w, in Vector3 velocity, float speed2, float radius, float limit)
    {
        if (w.Point) return TimeToDisc(w.FromApart, velocity.X * w.From.X + velocity.Z * w.From.Z, speed2, radius, limit);
        if (w.Close)
        {
            var into = velocity.X * w.NearX + velocity.Z * w.NearZ;
            return into > 0f && into * into > w.HalfNear2 * speed2 ? 0f : limit;
        }

        var best = MathF.Min(TimeToDisc(w.FromApart, velocity.X * w.From.X + velocity.Z * w.From.Z, speed2, radius, limit),
            TimeToDisc(w.ToApart, velocity.X * w.To.X + velocity.Z * w.To.Z, speed2, radius, limit));
        var across = velocity.X * w.NormalX + velocity.Z * w.NormalZ;
        if (MathF.Abs(across) < 1e-6f) return best;
        var time = w.Num / across;
        if (time < 0f || time >= best) return best;
        var hitX = velocity.X * time - w.From.X;
        var hitZ = velocity.Z * time - w.From.Z;
        var inside = (hitX * w.Along.X + hitZ * w.Along.Z) / w.Length2;
        return inside >= 0f && inside <= 1f ? time : best;
    }

    // TimeToDisc from |offset|^2 (apart) and velocity . offset (closing).
    private static float TimeToDisc(float apart, float closing, float speed2, float radius, float limit)
    {
        if (apart <= radius * radius) return closing > 0f ? 0f : limit;
        if (closing <= 0f || speed2 < 1e-8f) return limit;
        var discriminant = closing * closing - speed2 * (apart - radius * radius);
        if (discriminant <= 0f) return limit;
        var time = (closing - MathF.Sqrt(discriminant)) / speed2;
        return time < limit ? time : limit;
    }

    private static float DistanceToWall(in Vector3 from, in Vector3 to)
    {
        var along = to - from;
        var length = along.X * along.X + along.Z * along.Z;
        var u = length > 1e-12f ? Math.Clamp(-(from.X * along.X + from.Z * along.Z) / length, 0f, 1f) : 0f;
        var x = from.X + along.X * u;
        var z = from.Z + along.Z * u;
        return MathF.Sqrt(x * x + z * z);
    }
}
