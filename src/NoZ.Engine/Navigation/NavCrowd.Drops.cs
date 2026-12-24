//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  An agent going down off a ledge by a drop link (Nav.Drops.cs says where along it).
//
//    way       its corridor goes through the link: the corners are the point of the edge it goes
//              over and the floor beside it. Nobody goes over where a body it was told of (AddBody:
//              the game's players; agents are avoidance's) would be under it: a little to the side,
//              and once the whole link has been shut for DropWaitMs, another way (Repath: the next
//              ledge or the stairs). It stays with the link it is on its way to unless another way
//              is DropCost better (NavDropper.Keep), so it doesn't turn back and forth.
//    lines up  near the edge, where its run would carry it past the end of the link or onto a body,
//              or too fast for what is opposite (DropPace): to a step back from the nearest point it
//              may go over from, then straight at the edge (LineUp, state LiningUp).
//    leaves    LeaveLedge, the one place: its middle is over the mesh's edge (a margin before the
//              real one), it is committed. Its state is Dropping until it has landed: straight out
//              (DropPace), no corridor, no avoidance, nothing looked for on the mesh (beside the
//              ledge the nearest polygon changes every tick).
//    lands     below the ledge and no longer falling, on whatever it came down on.
//    gives up  pushed back onto the ledge, or a body got under it first: the way again. Still up
//              there after DropGiveUpMs or past where it should have fallen (a railing or a plank
//              the mesh doesn't know, a lip): that link is left out of its ways for DropShutMs.
//

using System.Numerics;
using System.Runtime.InteropServices;

namespace NoZ;

public static unsafe partial class NavCrowd
{
    public static float Gravity = 9.81f;        // how fast agents fall (the game's)
    public static int DropWaitMs = 300;
    public static int DropGiveUpMs = 900;
    public static int DropShutMs = 6000;
    public const int MaxBodies = 32;
    private const float FallingSpeed = 0.5f;    // faster down than this is falling, not walking (m/s)
    private const float GoClear = 0.04f;        // it goes over with this much to spare (Nav.DropClear: where it aims for)
    private const float TurnTime = 0.2f;        // how long what it goes at still carries it when it wants another way (s)
    private const float LineUpBack = 0.3f;      // how far back from the edge it lines up
    private const float LinedUp = 0.2f;         // this near to either side of it, and this slow aside (m/s), it goes
    private const float LinedUpSpeed = 0.5f;
    private const float LineUpNear = 0.1f;      // it stops this near to where it lines up (less than DropClear - GoClear)
    private const float LineUpSpeed = 0.6f;     // of its own, at least (a body asked to creep may not move at all)
    private const int LineUpMs = 2500;
    private const float PaceHolds = 0.5f;       // DropPace: good this far along the edge
    private const float StillUp = 0.4f;         // this far past where it should have fallen: there is floor the mesh doesn't know

    public static long LedgesLeft { get; private set; }         // LeaveLedge, since Clear
    public static long DropsGivenUp { get; private set; }

    private static NavBody* _bodies;
    private static int _bodyCount;

    public static int BodyCount => _bodyCount;

    // The bodies of this tick that are no agents (after BeginTick, which forgets the last ones).
    public static void AddBody(in Vector3 feet, float radius, float height)
    {
        if (_bodies == null || _bodyCount >= MaxBodies) return;
        _bodies[_bodyCount++] = new NavBody { Feet = feet, Radius = radius, Height = height };
    }

    private static NavDropper DropperOf(in NavAgent a) => new()
    {
        Radius = a.Radius,
        Speed = a.MaxSpeed,
        Gravity = Gravity,
        Bodies = _bodies,
        BodyCount = _bodyCount,
        Keep = -1,
        Shut = _time < a.DropShutUntil ? a.DropShut : -1,
    };

    // The first drop on its way, -1 none.
    private static int NextDrop(in NavMesh mesh, in NavAgent a)
    {
        for (var i = 0; i + 1 < a.PathCount; i++)
            if (Nav.IsDrop(mesh, a.Links[i])) return a.Links[i];
        return -1;
    }

    // Whether its way goes over a ledge from the polygon it is on (it may run at that edge).
    public static bool GoesOver(int slot)
    {
        ref var a = ref _agents[slot];
        return HasMesh && a.PathCount > 1 && Nav.IsDrop(*_mesh, a.Links[0]);
    }

    // How fast it goes over the drop s metres along it (Nav.DropSpeed), looked up once.
    private static float DropPace(ref NavMesh mesh, ref NavAgent a, int drop, float s, in NavDropper who)
    {
        if (a.DropPaceOf == drop && MathF.Abs(a.DropPaceAt - s) < PaceHolds) return a.DropPace;
        a.DropPaceOf = drop;
        a.DropPaceAt = s;
        return a.DropPace = Nav.DropSpeed(ref mesh, drop, s, who);
    }

    // Whether it may go over the drop from s metres along it, carried sideways as it is now (aside):
    // still on the link once it has turned out over the edge, and no body where it comes down.
    private static bool MayGo(in NavMesh mesh, int drop, in NavAgent a, in NavDropper who, float s, float length, float aside)
    {
        var turned = s + aside * TurnTime;
        return MathF.Min(s, turned) > -CornerReached && MathF.Max(s, turned) < length + CornerReached && ClearBelow(mesh, drop, who, s, aside);
    }

    private static bool ClearBelow(in NavMesh mesh, int drop, in NavDropper who, float s, float aside) =>
        Nav.DropFree(mesh, drop, s, s + aside * (TurnTime + Nav.FallTime(mesh, mesh.Links[drop], who.Gravity)), who, GoClear);

    // How fast it goes along a drop's edge, and out over it.
    private static float Aside(in NavAgent a, in Vector3 outward) => a.Velocity.Z * outward.X - a.Velocity.X * outward.Z;
    private static bool TooFast(in NavAgent a, in Vector3 outward, float pace) => Vector3.Dot(a.Velocity, outward) > pace * 1.2f;

    // It is over the edge of the ledge its way goes down from, where it may go down: it leaves.
    // (A game that wants more than a walk over the edge, a crouch and a leap, starts it here.)
    private static bool LeaveLedge(ref NavMesh mesh, ref NavAgent a, in NavDropper who)
    {
        if (a.PathCount < 2 || !Nav.IsDrop(mesh, a.Links[0])) return false;
        var s = Nav.AlongDrop(mesh, a.Links[0], a.Position, out var length, out var outside, out var outward);
        if (outside < 1e-3f || outside > Nav.DropReach(mesh) || !MayGo(mesh, a.Links[0], a, who, s, length, Aside(a, outward)) ||
            TooFast(a, outward, DropPace(ref mesh, ref a, a.Links[0], s, who))) return false;
        a.Drop = a.Links[0];
        a.DropSince = a.DropSteered = _time;
        a.LineUpSince = -1;
        LedgesLeft++;
        return GoDown(ref mesh, ref a, who);
    }

    // At the edge (as near as it needs to stop in) and not where it may go over as it runs: first to
    // a step back from the nearest point it may go over from, then, about still, straight out. It
    // stays with that point while it is free (where its way goes over moves along with it). False
    // when it may go on as it is. Not over after LineUpMs (held up by another agent): another way.
    private static bool LineUp(ref NavMesh mesh, ref NavAgent a, NavDropper who)
    {
        var since = a.LineUpSince;
        a.LineUpSince = -1;
        if (a.PathCount < 2 || !Nav.IsDrop(mesh, a.Links[0])) return false;
        var drop = a.Links[0];
        var s = Nav.AlongDrop(mesh, drop, a.Position, out var length, out var outside, out var outward);
        if (outside < -a.MaxSpeed * TurnTime * 1.5f - (since < 0 ? 0f : 1f)) return false;
        var aside = Aside(a, outward);
        var may = MayGo(mesh, drop, a, who, s, length, aside);
        var pace = DropPace(ref mesh, ref a, drop, s, who);
        if (since < 0 && may && !TooFast(a, outward, pace)) return false;
        a.LineUpSince = since < 0 ? _time : since;
        if (since < 0 || a.LineUpDrop != drop || !Nav.DropFree(mesh, drop, a.LineUpAt, a.LineUpAt, who, GoClear))
        {
            var stops = a.Position + Flat(a.Velocity) * TurnTime;
            Nav.DropCrossing(mesh, drop, stops, stops, &who, out var nearest, out _);
            a.LineUpDrop = drop;
            a.LineUpAt = Nav.AlongDrop(mesh, drop, nearest, out _, out _, out _);
        }
        if (_time - a.LineUpSince > LineUpMs)
        {
            ShutDrop(ref a, drop);
            a.LineUpSince = -1;
        }
        a.State = NavAgentState.LiningUp;
        if (may && MathF.Abs(aside) < LinedUpSpeed && MathF.Abs(a.LineUpAt - s) < LinedUp)
        {
            a.Desired = outward * pace;
            return true;
        }
        ref var link = ref mesh.Links[drop];
        var over = link.From + (link.Until - link.From) * (length > 1e-4f ? a.LineUpAt / length : 0f);
        var to = Flat(over - outward * LineUpBack - (a.Position + a.Velocity * TurnTime));
        var distance = to.Length();
        a.Desired = distance > LineUpNear ? to * (Math.Clamp(distance / TurnTime, a.MaxSpeed * LineUpSpeed, a.MaxSpeed) / distance) : Vector3.Zero;
        return true;
    }

    private static void ShutDrop(ref NavAgent a, int drop)
    {
        a.DropShut = drop;
        a.DropShutUntil = _time + DropShutMs;
        a.NeedsRepath = true;
        DropsGivenUp++;
    }

    // On its way down by a.Drop: straight out. False once it is down, or back on its way up there.
    private static bool GoDown(ref NavMesh mesh, ref NavAgent a, in NavDropper who)
    {
        var drop = a.Drop;
        ref var link = ref mesh.Links[drop];
        var s = Nav.AlongDrop(mesh, drop, a.Position, out var length, out var outside, out var outward);
        var ledge = link.From.Y;
        var beside = link.From + (link.Until - link.From) * (length > 1e-4f ? Math.Clamp(s / length, 0f, 1f) : 0f) + outward * Nav.DropReach(mesh);
        beside.Y = Nav.ClosestPoint(mesh, link.To, beside, out _).Y;

        a.Drop = -1;
        if (_time - a.DropSteered > 200) a.DropSince = _time;       // it did something else in between
        if (!a.Falling)
        {
            if (a.Position.Y < (ledge + beside.Y) * 0.5f) return false;     // down
            // Still up there, walking out over the margin.
            if (outside < 1e-3f || !ClearBelow(mesh, drop, who, s, Aside(a, outward))) return false;
            if (_time - a.DropSince > DropGiveUpMs || outside > mesh.Settings.AgentRadius + a.Radius + StillUp)
            {
                ShutDrop(ref a, drop);
                return false;
            }
        }
        a.Drop = drop;
        a.DropSteered = _time;
        a.State = NavAgentState.Dropping;
        a.CornerCount = 1;
        a.Corners[0] = beside.X;
        a.Corners[1] = beside.Y;
        a.Corners[2] = beside.Z;
        // Straight out, against what still carries it aside.
        var along = Flat(link.Until - link.From) / MathF.Max(length, 1e-4f);
        var pace = DropPace(ref mesh, ref a, drop, s, who);
        a.Desired = Vector3.Normalize(outward * pace - along * Aside(a, outward)) * pace;
        return true;
    }

    // The whole of its way's first drop is shut (no point of it free of the bodies below): after a
    // moment, another way.
    private static void DropBlocked(ref NavAgent a, bool blocked)
    {
        if (!blocked) a.DropBlockedSince = -1;
        else if (a.DropBlockedSince < 0) a.DropBlockedSince = _time;
        else if (_time - a.DropBlockedSince >= DropWaitMs)
        {
            a.DropBlockedSince = -1;
            a.NeedsRepath = true;
        }
    }
}
