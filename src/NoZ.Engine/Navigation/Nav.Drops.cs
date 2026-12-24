//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Going over a ledge by a drop link (NavBake.Drops.cs): where along it a way goes over, and
//  whether a body may come down there.
//
//    crossing  the point of the link where the way from one side to the other is shortest, the
//              step straight out over the ledge (DropReach) in it. Both may be on the same side
//              seen from above: a goal below the deck, or against its wall, is gone to by turning
//              round at the edge (a light ray off a mirror). So a way is cut at its drops and each
//              part pulled tight by itself (StringPull): a funnel can't turn round in a portal, it
//              takes the goal for right ahead and the agent stands on the deck over it.
//    fall      what the body sweeps from the edge to the floor: from where it stands to where its
//              speed carries it while it falls. No body told of (NavBody: the game's players) may
//              be in there, so nobody comes down on one's head, nor walks off a low deck onto it.
//              The crossing is then the nearest free point to either side along the link, with room
//              to spare where it has it (DropRoom: nobody stops dead at an edge); a link with none is
//              shut for now (FindPath goes by another ledge or the stairs).
//

using System.Numerics;

namespace NoZ;

// A body that is not an agent of the crowd: what an agent must not come down on.
public struct NavBody
{
    public Vector3 Feet;
    public float Radius;            // half of its box's width
    public float Height;
}

// Who goes down (null in FindPath and StringPull: nobody in particular, only the mesh counts).
public unsafe struct NavDropper
{
    public float Radius;
    public float Speed;             // as it walks off the ledge: how far out it lands
    public float Gravity;
    public NavBody* Bodies;
    public int BodyCount;
    public int Keep;                // the drop link it is on its way to: another way has to be DropCost better (-1 none)
    public int Shut;                // a link that didn't let it down: left out (-1 none)
    public bool Blocked;            // out (StringPull): the way's first drop has a body under all of it
}

public static unsafe partial class Nav
{
    public const float DropClear = 0.16f;       // between the one who falls and a body below, at least
    public const float DropRoom = 0.5f;         // ... and from the ends of the link, where there is that much
    private const float DropSlowest = 2.2f;     // m/s: a body asked to go slower may not go at all
    private const int DropSteps = 4;            // of a fall looked at
    private const int MaxDropsPulled = 8;       // of one way; those after are taken straight through
    private const int LegCorners = 16;

    // How far out from a ledge of the mesh the floor below begins: the margin of both.
    public static float DropReach(in NavMesh mesh) => mesh.Settings.AgentRadius * 2f;

    public static bool IsDrop(in NavMesh mesh, int link) => link >= 0 && (mesh.Links[link].Flags & NavLinkFlags.Drop) != 0;

    // A drop link seen from above: the direction along it and the one out over the ledge (polygon
    // corners go round with the inside on the left: out is to the right).
    private static float DropAxes(in NavLink link, out Vector3 along, out Vector3 outward)
    {
        along = Flat(link.Until - link.From);
        var length = along.Length();
        along = length > 1e-4f ? along / length : Vector3.UnitX;
        outward = new Vector3(along.Z, 0f, -along.X);
        return length;
    }

    // Where a way from `at` (on the ledge's side) to `to` (anywhere below) goes over a drop link,
    // and where that puts it beside the ledge (DropReach out, still at the ledge's height). False
    // when who may go over nowhere along it: a body is under all of it, or it is too narrow.
    public static bool DropCrossing(in NavMesh mesh, int drop, in Vector3 at, in Vector3 to, NavDropper* who, out Vector3 over, out Vector3 beside)
    {
        ref var link = ref mesh.Links[drop];
        var length = DropAxes(link, out var along, out var outward);
        var reach = DropReach(mesh);
        float first = 0f, last = length;
        if (who != null && who->Radius > mesh.Settings.AgentRadius)
        {
            // A body wider than the mesh is for: the ends of the link are that much further in.
            first = who->Radius - mesh.Settings.AgentRadius;
            last = length - first;
        }
        var open = first <= last;
        if (!open) first = last = length * 0.5f;
        if (who != null)
        {
            var room = MathF.Min(DropRoom, (last - first) * 0.5f);
            first += room;
            last -= room;
        }

        // The shortest way over the line (a straight one, unfolded at the edge).
        var atBack = MathF.Abs(Vector3.Dot(at - link.From, outward));
        var toBack = MathF.Abs(Vector3.Dot(to - link.From, outward) - reach);
        var atAlong = Vector3.Dot(at - link.From, along);
        var toAlong = Vector3.Dot(to - link.From, along);
        var ideal = atBack + toBack > 1e-4f ? (atAlong * toBack + toAlong * atBack) / (atBack + toBack) : atAlong;
        ideal = Math.Clamp(ideal, first, last);

        var best = ideal;
        if (open && who != null && who->BodyCount > 0 && !DropFree(mesh, drop, ideal, ideal, *who, DropClear))
        {
            // Beside one of the bodies, whichever makes the way shortest.
            open = false;
            for (var clear = DropRoom; !open; clear = DropClear)
            {
                var bestWay = float.MaxValue;
                for (var i = 0; i < who->BodyCount; i++)
                {
                    if (!UnderDrop(mesh, link, along, outward, *who, who->Bodies[i], clear, out var middle, out var half)) continue;
                    for (var side = -1; side <= 1; side += 2)
                    {
                        var s = middle + side * (half + 1e-3f);
                        if (s < first || s > last || !DropFree(mesh, drop, s, s, *who, clear)) continue;
                        var way = MathF.Sqrt((s - atAlong) * (s - atAlong) + atBack * atBack) + MathF.Sqrt((s - toAlong) * (s - toAlong) + toBack * toBack);
                        if (way >= bestWay) continue;
                        bestWay = way;
                        best = s;
                        open = true;
                    }
                }
                if (clear == DropClear) break;
                if (open) break;
                var room = who->Radius > mesh.Settings.AgentRadius ? who->Radius - mesh.Settings.AgentRadius : 0f;
                first = room;
                last = length - room;
            }
        }
        over = Vector3.Lerp(link.From, link.Until, length > 1e-4f ? best / length : 0f);
        beside = over + outward * reach;
        return open;
    }

    // Whether who may go over a drop link at a metres along it and come down b metres along it: no
    // body in its fall, clear m to spare.
    public static bool DropFree(in NavMesh mesh, int drop, float a, float b, in NavDropper who, float clear)
    {
        ref var link = ref mesh.Links[drop];
        DropAxes(link, out var along, out var outward);
        for (var i = 0; i < who.BodyCount; i++)
            if (UnderDrop(mesh, link, along, outward, who, who.Bodies[i], clear, out var middle, out var half)
                && MathF.Max(a, b) > middle - half && MathF.Min(a, b) < middle + half) return false;
        return true;
    }

    // Where along a drop link a point is (m from its From), and how far out over the ledge.
    public static float AlongDrop(in NavMesh mesh, int drop, in Vector3 p, out float length, out float outside, out Vector3 outward)
    {
        ref var link = ref mesh.Links[drop];
        length = DropAxes(link, out var along, out outward);
        outside = Vector3.Dot(p - link.From, outward);
        return Vector3.Dot(p - link.From, along);
    }

    // The part of a drop link (its middle and half of its length, along it) that who can't go over
    // for a body below. The boxes stay square to the world however the ledge lies.
    private static bool UnderDrop(in NavMesh mesh, in NavLink link, in Vector3 along, in Vector3 outward, in NavDropper who, in NavBody body, float clear, out float middle, out float half)
    {
        middle = half = 0f;
        var ledge = link.From.Y;
        var floor = mesh.Polys[link.To].Min.Y;
        var top = body.Feet.Y + body.Height;
        if (body.Feet.Y > ledge - 0.3f || top < floor) return false;        // up on the ledge, or on a floor further down

        half = (body.Radius + who.Radius + clear) * (MathF.Abs(outward.X) + MathF.Abs(outward.Z));
        middle = Vector3.Dot(body.Feet - link.From, along);
        var across = Vector3.Dot(body.Feet - link.From, outward);
        // It falls once all of its box is over the ledge, carried on at its speed; a head higher than
        // the ledge is in its way from the edge on.
        var falls = mesh.Settings.AgentRadius + who.Radius;
        var lands = falls + who.Speed * FallTime(mesh, link, who.Gravity);
        return across + half > (top > ledge ? 0f : falls) && across - half < lands;
    }

    // How long it takes to fall down a drop link (s).
    public static float FallTime(in NavMesh mesh, in NavLink drop, float gravity) =>
        gravity > 0f ? MathF.Sqrt(2f * MathF.Max(0f, drop.From.Y - mesh.Polys[drop.To].Min.Y) / gravity) : 0f;

    // How fast who goes over a drop link s metres along it: its own speed, slower where that would
    // carry it onto another floor before it is down (stairs across from a narrow landing: it would
    // be where it came from, or further from the floor it wants). Never under DropSlowest.
    public static float DropSpeed(ref NavMesh mesh, int drop, float s, in NavDropper who)
    {
        ref var link = ref mesh.Links[drop];
        var length = DropAxes(link, out var along, out var outward);
        var edge = link.From + along * Math.Clamp(s, 0f, length);
        var ledge = link.From.Y;
        var step = mesh.Polys[link.To].Max.Y + 0.3f;
        var fall = FallTime(mesh, link, who.Gravity);
        var slowest = MathF.Min(who.Speed, DropSlowest);
        for (var speed = who.Speed; speed > slowest; speed *= 0.75f)
        {
            var free = true;
            for (var k = 1; k <= DropSteps && free; k++)
            {
                var t = fall * k / DropSteps;
                var low = MathF.Max(step, ledge - 0.5f * who.Gravity * t * t);
                if (low > ledge) continue;
                // The front of its box, on a floor the mesh keeps its margin from the edge of.
                var p = edge + outward * (2f * (mesh.Settings.AgentRadius + who.Radius) + speed * t);
                p.Y = (low + ledge) * 0.5f;
                free = FindNearestPoly(ref mesh, p, new Vector3(0.1f, (ledge - low) * 0.5f, 0.1f), out _) < 0;
            }
            if (free) return speed;
        }
        return slowest;
    }

    // The corners of a way with drops in it: each leg between them pulled tight, and at each drop
    // the point it goes over and the floor beside the ledge. Where it goes over depends on the
    // corner before and the one after: found from the ends first, then twice from the corners.
    private static int PullOverDrops(in NavMesh mesh, in Vector3 from, in Vector3 to, int* links, int linkCount, int* drops, int dropCount, Vector3* corners, int maxCorners, NavDropper* who)
    {
        var over = stackalloc Vector3[dropCount];
        var beside = stackalloc Vector3[dropCount];
        var leg = stackalloc Vector3[LegCorners];
        var at = from;
        for (var k = 0; k < dropCount; k++)
        {
            var next = to;
            if (k + 1 < dropCount)
            {
                ref var after = ref mesh.Links[links[drops[k + 1]]];
                next = (after.From + after.Until) * 0.5f;
            }
            var open = DropCrossing(mesh, links[drops[k]], at, next, who, out over[k], out beside[k]);
            if (k == 0 && who != null) who->Blocked = !open;
            at = beside[k];
        }
        for (var pass = 0; pass < 2; pass++)
        {
            for (var k = 0; k < dropCount; k++)
            {
                var start = k == 0 ? from : beside[k - 1];
                var first = k == 0 ? 0 : drops[k - 1] + 1;
                var count = Funnel(mesh, start, over[k], links + first, drops[k] - first, leg, LegCorners);
                var before = count >= 2 ? leg[count - 2] : start;
                first = drops[k] + 1;
                var end = k + 1 < dropCount ? drops[k + 1] : linkCount;
                Funnel(mesh, beside[k], k + 1 < dropCount ? over[k + 1] : to, links + first, end - first, leg, 1);
                DropCrossing(mesh, links[drops[k]], before, leg[0], who, out over[k], out beside[k]);
            }
        }

        var n = 0;
        at = from;
        var begin = 0;
        for (var k = 0; k < dropCount; k++)
        {
            n += Funnel(mesh, at, over[k], links + begin, drops[k] - begin, corners + n, maxCorners - n);
            if (n >= maxCorners) return n;
            var floor = mesh.Links[links[drops[k]]].To;
            at = beside[k];
            at.Y = ClosestPoint(mesh, floor, beside[k], out _).Y;
            corners[n++] = at;
            if (n >= maxCorners) return n;
            begin = drops[k] + 1;
        }
        return n + Funnel(mesh, at, to, links + begin, linkCount - begin, corners + n, maxCorners - n);
    }
}
