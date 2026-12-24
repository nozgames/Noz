//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The drawn feet, measured (diagnostics: off until `footslide on`). Every body the client draws
//  and notes, after everything that moves a joint, in the world: what a player sees of its feet,
//  not what its clips hold. Up to four feet a body, each by the two ends of its sole (DrawnSole).
//
//    contact   a foot is down while an end of its sole is within Touch of the body's height of the
//              ground under it (FootGround), moving up or down at most Lift of it a second, and not
//              outrunning the body (Outrun, Slow: a toe skimming the floor as the foot swings is
//              not standing on it). A contact starts flat (both ends down); one end alone keeps it
//              only while it pivots in place (Pivot); it lasts MinMs or more. A paw rolls from the
//              back of its pad onto its toes and is seldom flat (FootKind.Paw): either end down
//              makes a contact, from the frame it touches, and an end skidding on the floor counts
//              as slide, not as a foot leaving. Slide is the step
//              over the ground of the ends down in both frames (a foot rolling onto its toes: none),
//              in the world, so the body's own motion is in it (a body carried while a foot is
//              down skates). Per contact: how far it gets from where it touched down, its path,
//              its fastest step (m/s), its sole's lowest and highest over the ground, and what the
//              body was doing where it touched down and at its fastest step.
//    pop       a joint whose own turn (against its parent) jumps between two drawn frames far over
//              what it does otherwise: PopDegrees or more in one frame and PopRatio times its usual
//              turn rate; noted with what the body was doing before and after.
//
//  What a body was doing is the game's: TDoing, whatever tells it the motion again (clips and
//  weights, a gait and its phase, the kind of body), kept by value and never read here but for Differs.
//
//  The worst Keep contacts and pops are kept, with totals. `footslide on|off|reset|only <entity>|all`
//  (TryCommand). Turning it on allocates its tables once, off it has none; nothing allocates per frame.
//

using System.Numerics;
using System.Runtime.CompilerServices;

namespace NoZ;

public interface IDrawnDoing<T> where T : struct
{
    // Another motion, not the same one further on: whether a pop came with a change.
    bool Differs(in T other);
}

// The body noted: its number, its mesh (whose joints `world` are), the model's forward, how tall it
// is drawn (what the limits are fractions of; a four-legged one: at the shoulder).
public readonly record struct DrawnBody(int Entity, SkinnedMesh Mesh, Vector3 Forward, float Height);

// The two ends of a sole, in the world.
public struct DrawnSole
{
    public Vector3 Back, Tip;       // under the heel or the ball of the foot, under the toes
    public bool Missing;            // the body has no such foot
}

public enum FootKind : byte
{
    Foot,
    Paw,        // either end down makes a contact, and a shorter one counts (the top)
}

// What counts as standing, sliding and popping, and how many bodies there are.
public static class DrawnFeet
{
    public static int Entities = 1024;          // the game's, before the first Enable: a body's number is under it

    // Fractions of the body's drawn height, so that they hold for a small body and a big one.
    public const float Touch = 0.012f;          // of the height: a sole this close to the ground is on it
    public const float Lift = 0.12f;            // of the height a second: up or down faster is not standing
    // Milliseconds, a game's to set. Measured on the walks and runs of two games at 60, 144 and 240
    // frames a second, against the same rule followed every millisecond: a quick run stands for 20 to
    // 50 ms, which a longer MinMs loses; a longer window finds a landing late and adds to its slide,
    // but still sees the stand of a small body whose foot never quite stops sinking (33 there).
    public static int MinMs = 25;               // a shorter touch is a foot passing over the ground
    public static int PawMinMs = 34;            // a paw's: two frames at 60
    public static int WindowMs = 8;             // speeds are measured over this much of the past, or a frame
    // A sole moving over the ground faster than the body goes (by Outrun) and than Slow of the
    // height a second is swinging, a toe skimming the floor as it leaves or lands: no weight on it.
    public const float Outrun = 1.25f, Slow = 0.3f;
    // A contact starts with both ends down (flat); one alone keeps it while it pivots in place, slower
    // than Pivot of the height a second.
    public const float Pivot = 0.1f;
    public const int GapMs = 150;               // longer between two draws: the measure starts afresh
    public const float PopDegrees = 20f, PopRatio = 4f;
}

public static class DrawnFeet<TDoing> where TDoing : struct, IDrawnDoing<TDoing>
{
    public const int Keep = 256;
    public const int MaxFeet = 4;
    public const int RecentRows = 4096;         // every contact, newest kept, for a run's per-phase table

    public static bool On;
    public static int Only = -1;
    public static bool Draw;                    // `footslide draw 1`: the followed body's contacts drawn in the world

    public struct Contact
    {
        public int Entity, Foot;                // Foot: 0 left, 1 right (on four legs the fore ones), 2 hind left, 3 hind right
        public int DownMs, UpMs;
        public float Slide, Path, Peak, Low, High;      // m, m, m/s, m over the ground
        public float Body, Turn;                        // m the body went, degrees it turned (left +) while the foot was down
        public TDoing AtDown, AtPeak;
    }

    public struct Pop
    {
        public int Entity, Joint, AtMs;
        public float Degrees, Usual;            // the jump, the joint's usual turn in a frame
        public int Joints;                      // how many joints jumped in that frame (Joint the most)
        public bool Changed;
        public TDoing Before, After;
        public SkinnedMesh? Mesh;
    }

    private struct FootState
    {
        public bool Down, BackDown, TipDown;
        public int DownMs;
        public Vector3 Back, Tip, Start, Net, BodyStart;
        public float Slide, Path, Peak, Low, High, Turn;
        public TDoing AtDown, AtPeak;
    }

    [InlineArray(MaxFeet)]
    private struct FootStates
    {
        private FootState _first;
    }

    private struct EntityState
    {
        public int LastMs;
        public bool Seen;
        public float Yaw;
        public Vector3 Body;
        public float BodySpeed;
        public FootStates Feet;
        public TDoing Pose;
        public int Frames;
    }

    public struct TraceFoot
    {
        public Vector3 Back, Tip;
        public float BackOver, TipOver;         // m over the ground
        public bool Down;
    }

    [InlineArray(MaxFeet)]
    public struct TraceFeet
    {
        private TraceFoot _first;
    }

    // `footslide only <entity>` also traces that one, a row a drawn frame (the last TraceRows).
    public struct TraceRow
    {
        public int AtMs;
        public Vector3 At;                      // the body
        public TraceFeet Feet;                  // Count of them
        public int Count;
        public TDoing Pose;
    }

    public const int TraceRows = 1200;
    public static TraceRow[] Trace { get; private set; } = [];
    public static int TraceCount;
    private static TraceRow _row;
    private static float _turned, _bodySpeed;

    private static float Flat(Vector3 v) => MathF.Sqrt(v.X * v.X + v.Z * v.Z);
    private const int History = 16;                     // samples kept a foot, for its speeds over DrawnFeet.WindowMs

    private struct Sample
    {
        public int Ms;
        public Vector3 Back, Tip;
    }

    private static Sample[] _history = [];              // entity * MaxFeet + foot, History each, a ring
    private static int[] _historyCount = [];

    private static EntityState[] _states = [];
    private static Quaternion[][] _turns = [];          // per entity, per joint: its last turn against its parent
    private static float[][] _usual = [];               // per entity, per joint: its usual turn rate (degrees a second)
    public static Contact[] Worst { get; private set; } = [];
    public static Pop[] Pops { get; private set; } = [];
    public static int WorstCount, PopCount;
    public static long Contacts, Over2, Over5, Feet, Frames, PopsSeen;
    public static float SlideSum;
    public static Contact[] Recent { get; private set; } = [];                // every contact (RecentRows, a ring), for per-phase tables
    public static long RecentCount;

    public static void Enable(bool on)
    {
        if (on && _states.Length == 0)
        {
            _states = new EntityState[DrawnFeet.Entities];
            _turns = new Quaternion[DrawnFeet.Entities][];
            _usual = new float[DrawnFeet.Entities][];
            _history = new Sample[DrawnFeet.Entities * MaxFeet * History];
            _historyCount = new int[DrawnFeet.Entities * MaxFeet];
            Recent = new Contact[RecentRows];
            Worst = new Contact[Keep];
            Pops = new Pop[Keep];
            Trace = new TraceRow[TraceRows];
            for (var e = 0; e < DrawnFeet.Entities; e++)
            {
                _turns[e] = new Quaternion[SkinnedMesh.MaxJoints];
                _usual[e] = new float[SkinnedMesh.MaxJoints];
            }
        }
        On = on;
        Reset();
    }

    public static void Reset()
    {
        Array.Clear(_states);
        Array.Clear(_historyCount);
        Array.Clear(Worst);
        Array.Clear(Pops);
        Array.Clear(Recent);
        RecentCount = 0;
        WorstCount = PopCount = 0;
        Contacts = Over2 = Over5 = Feet = Frames = PopsSeen = 0;
        TraceCount = 0;
        SlideSum = 0;
    }

    // A body as drawn this frame: soles in the world (0 left, 1 right; on four legs fore left, fore
    // right, hind left, hind right), world: its joints in model space, place: model to world.
    public static void Note(in DrawnBody body, ReadOnlySpan<DrawnSole> soles, in Matrix4x4 place, ReadOnlySpan<Matrix4x4> world, int nowMs,
        in TDoing pose, FootKind kind = FootKind.Foot)
    {
        var entity = body.Entity;
        if (!On || (uint)entity >= (uint)_states.Length || (Only >= 0 && entity != Only)) return;
        ref var s = ref _states[entity];
        if (!Begin(ref s, body.Forward, place, MathF.Max(body.Height, 0.2f), nowMs, out var dt, out var fresh, out var height)) { MarkHeld(s); return; }
        var count = Math.Min(soles.Length, MaxFeet);
        _row.Count = count;
        for (var foot = 0; foot < count; foot++)
            if (!soles[foot].Missing)
                Track(ref s.Feet[foot], entity, foot, soles[foot].Back, soles[foot].Tip, place, nowMs, dt, fresh, height, kind == FootKind.Paw, pose);
        Finish(ref s, entity, body.Mesh, place, world, nowMs, dt, fresh, pose);
    }

    // The body's facing and speed this frame; false: the same time drawn twice.
    private static bool Begin(ref EntityState s, Vector3 forward, in Matrix4x4 place, float drawnHeight, int nowMs,
        out float dt, out bool fresh, out float height)
    {
        fresh = !s.Seen || nowMs - s.LastMs > DrawnFeet.GapMs || nowMs < s.LastMs;
        dt = fresh ? 0f : (nowMs - s.LastMs) * 0.001f;
        height = drawnHeight;       // drawn: what the limits are fractions of
        if (!fresh && dt <= 0f) return false;         // the same animator time drawn twice (a held clock)
        Frames++;
        // The body's facing: the model's forward in the world, its turn since the last frame (left +).
        var ahead = Vector3.TransformNormal(forward, place);
        var yaw = MathF.Atan2(-ahead.X, -ahead.Z) * (180f / MathF.PI);
        var turned = fresh ? 0f : yaw - s.Yaw;
        turned -= 360f * MathF.Round(turned / 360f);
        s.Yaw = yaw;
        _turned = turned;
        var body = place.Translation;
        if (fresh) s.BodySpeed = 0f;
        else s.BodySpeed += (Flat(body - s.Body) / dt - s.BodySpeed) * MathF.Min(1f, dt * 1000f / DrawnFeet.WindowMs);
        s.Body = body;
        _bodySpeed = s.BodySpeed;
        _row = default;
        return true;
    }

    private static void Finish(ref EntityState s, int entity, SkinnedMesh mesh, in Matrix4x4 place, ReadOnlySpan<Matrix4x4> world, int nowMs,
        float dt, bool fresh, in TDoing pose)
    {
        if (Only >= 0)
        {
            _row.AtMs = nowMs;
            _row.At = place.Translation;
            _row.Pose = pose;
            Trace[TraceCount++ % TraceRows] = _row;
        }
        Turns(entity, mesh, world, nowMs, dt, fresh, s.Frames, s.Pose, pose);
        s.Pose = pose;
        s.Frames = fresh ? 1 : s.Frames + 1;
        s.LastMs = nowMs;
        s.Seen = true;
    }

    private static float GroundUnder(in Vector3 p, in Matrix4x4 place) =>
        FootGround.Probe(p.X, p.Z, p.Y + 0.5f, p.Y - 1.5f, out var y, out _) ? y : place.Translation.Y;

    // One foot or paw: its sole's two ends in the world this frame.
    private static void Track(ref FootState f, int entity, int foot, Vector3 back, Vector3 tip, in Matrix4x4 place,
        int nowMs, float dt, bool fresh, float height, bool paw, in TDoing pose)
    {
        Feet++;
        var backOver = back.Y - GroundUnder(back, place);
        var tipOver = tip.Y - GroundUnder(tip, place);
        var touch = DrawnFeet.Touch * height;
        var lift = DrawnFeet.Lift * height;
        // Its speeds over the last DrawnFeet.WindowMs (none on a fresh start): up or down, and over the ground.
        var slot = entity * MaxFeet + foot;
        if (fresh) _historyCount[slot] = 0;
        var ring = _history.AsSpan(slot * History, History);
        var count = _historyCount[slot];
        var past = default(Sample);
        var found = false;
        for (var i = count - 1; i >= Math.Max(0, count - History); i--)
        {
            past = ring[i % History];
            found = true;
            if (nowMs - past.Ms >= DrawnFeet.WindowMs) break;
        }
        float backRise = 0f, tipRise = 0f, backSpeed = 0f, tipSpeed = 0f;
        if (found && nowMs > past.Ms)
        {
            var span = (nowMs - past.Ms) * 0.001f;
            backRise = (back.Y - past.Back.Y) / span;
            tipRise = (tip.Y - past.Tip.Y) / span;
            backSpeed = Flat(back - past.Back) / span;
            tipSpeed = Flat(tip - past.Tip) / span;
        }
        ring[count % History] = new Sample { Ms = nowMs, Back = back, Tip = tip };
        _historyCount[slot] = count + 1;
        var swing = MathF.Max(DrawnFeet.Outrun * _bodySpeed, DrawnFeet.Slow * height);
        // A paw lands and leaves in a few milliseconds: on the ground is near it, however fast it
        // got there. Either end of it down starts and keeps its contact, and one that skids is measured.
        var backLow = backOver <= touch && (paw || MathF.Abs(backRise) <= lift);
        var tipLow = tipOver <= touch && (paw || MathF.Abs(tipRise) <= lift);
        var flat = paw || backLow && tipLow;
        var backDown = backLow && backSpeed <= (flat ? swing : DrawnFeet.Pivot * height);
        var tipDown = tipLow && tipSpeed <= (flat ? swing : DrawnFeet.Pivot * height);
        var down = f.Down || paw ? backDown || tipDown : backDown && tipDown;
        _row.Feet[foot] = new TraceFoot { Back = back, Tip = tip, BackOver = backOver, TipOver = tipOver, Down = down };

        if (f.Down && (!down || fresh)) End(ref f, entity, foot, nowMs, paw ? DrawnFeet.PawMinMs : DrawnFeet.MinMs, place.Translation);
        if (down && !f.Down)
        {
            f.Down = true;
            f.DownMs = nowMs;
            f.Start = (backDown && tipDown) ? (back + tip) * 0.5f : backDown ? back : tip;
            f.Net = Vector3.Zero;
            f.BodyStart = place.Translation;
            f.Slide = f.Path = f.Peak = f.Turn = 0f;
            f.Low = float.MaxValue;
            f.High = float.MinValue;
            f.AtDown = pose;
            f.AtPeak = pose;
        }
        else if (down)
        {
            f.Turn += _turned;
            // The ends down in both frames: their step over the ground.
            var step = Vector3.Zero;
            var n = 0;
            if (backDown && f.BackDown) { step += back - f.Back; n++; }
            if (tipDown && f.TipDown) { step += tip - f.Tip; n++; }
            if (n > 0)
            {
                step /= n;
                step.Y = 0f;
                f.Net += step;
                f.Path += step.Length();
                f.Slide = MathF.Max(f.Slide, f.Net.Length());
                var speed = step.Length() / MathF.Max(dt, 1e-4f);
                if (speed > f.Peak) { f.Peak = speed; f.AtPeak = pose; }
            }
        }
        if (down)
        {
            var low = MathF.Min(backDown ? backOver : float.MaxValue, tipDown ? tipOver : float.MaxValue);
            f.Low = MathF.Min(f.Low, low);
            f.High = MathF.Max(f.High, MathF.Max(backDown ? backOver : float.MinValue, tipDown ? tipOver : float.MinValue));
        }
        f.Back = back;
        f.Tip = tip;
        f.BackDown = backDown;
        f.TipDown = tipDown;
        MarkFoot(f);
    }

    // The contact as the measure sees it: a post up from the sole (green, red once it has slid
    // 2 cm) and, on the ground, the line it has slid from where it touched down. Kept here and
    // drawn after the world (DrawMarks): inside a body's draw a shape would take that body's
    // transform. A held clock (Begin false) marks the feet as they were, for stills.
    private static void MarkFoot(in FootState f)
    {
        if (!Draw || Only < 0 || !f.Down) return;
        var at = (f.Back + f.Tip) * 0.5f;
        var slid = f.Slide > 0.02f;
        Mark(at, at + new Vector3(0f, 0.3f, 0f), slid ? SlidColor : DownColor, 0.012f);
        if (slid) Mark(f.Start + new Vector3(0f, 0.01f, 0f), at + new Vector3(0f, 0.01f, 0f), SlidColor, 0.02f);
    }

    private static void MarkHeld(in EntityState s)
    {
        for (var foot = 0; foot < MaxFeet; foot++)
            MarkFoot(s.Feet[foot]);
    }

    private struct DrawMark { public Vector3 A, B; public Color Color; public float Width; }
    private static readonly DrawMark[] _marks = new DrawMark[32];
    private static int _markCount, _marksDrawn;

    private static void Mark(Vector3 a, Vector3 b, Color color, float width)
    {
        if (_markCount < _marks.Length) _marks[_markCount++] = new DrawMark { A = a, B = b, Color = color, Width = width };
    }

    // Draw3D, inside Shapes3D.Begin/End, after the bodies: this frame's marks, then cleared.
    public static void DrawMarks()
    {
        for (var i = 0; i < _markCount; i++)
            Shapes3D.Line(_marks[i].A, _marks[i].B, _marks[i].Color, _marks[i].Width);
        _marksDrawn = _markCount;
        _markCount = 0;
    }

    private static readonly Color DownColor = new(0.2f, 1f, 0.3f, 1f), SlidColor = new(1f, 0.15f, 0.1f, 1f);

    private static void End(ref FootState f, int entity, int foot, int nowMs, int minMs, Vector3 body)
    {
        f.Down = false;
        if (nowMs - f.DownMs < minMs) return;
        Contacts++;
        SlideSum += f.Slide;
        if (f.Slide > 0.02f) Over2++;
        if (f.Slide > 0.05f) Over5++;
        var c = new Contact
        {
            Entity = entity, Foot = foot, DownMs = f.DownMs, UpMs = nowMs, Slide = f.Slide, Path = f.Path, Peak = f.Peak,
            Low = f.Low, High = f.High, Body = Vector2.Distance(new Vector2(body.X, body.Z), new Vector2(f.BodyStart.X, f.BodyStart.Z)), Turn = f.Turn, AtDown = f.AtDown, AtPeak = f.AtPeak,
        };
        Recent[RecentCount++ % RecentRows] = c;
        // Kept worst first.
        var at = WorstCount;
        while (at > 0 && Worst[at - 1].Slide < c.Slide) at--;
        if (at >= Keep) return;
        var count = Math.Min(WorstCount + 1, Keep);
        for (var i = count - 1; i > at; i--) Worst[i] = Worst[i - 1];
        Worst[at] = c;
        WorstCount = count;
    }

    // Each joint's turn against its parent, from the last drawn frame: a pop is a jump far over its usual.
    private static void Turns(int entity, SkinnedMesh mesh, ReadOnlySpan<Matrix4x4> world, int nowMs, float dt, bool fresh, int frames,
        in TDoing before, in TDoing after)
    {
        var turns = _turns[entity];
        var usual = _usual[entity];
        var parents = mesh.Parents;
        var count = Math.Min(mesh.JointCount, SkinnedMesh.MaxJoints);
        var changed = before.Differs(after);
        for (var j = 0; j < count; j++)
        {
            var q = PoseLayers3D.RotationOf(world[j]);
            if (parents[j] >= 0) q = Quaternion.Concatenate(q, Quaternion.Conjugate(PoseLayers3D.RotationOf(world[parents[j]])));
            if (!fresh)
            {
                var dot = MathF.Min(1f, MathF.Abs(Quaternion.Dot(q, turns[j])));
                var degrees = 2f * MathF.Acos(dot) * (180f / MathF.PI);
                var rate = degrees / dt;
                if (frames >= 8 && degrees >= DrawnFeet.PopDegrees && rate >= DrawnFeet.PopRatio * MathF.Max(usual[j], 30f))
                    NotePop(entity, j, nowMs, degrees, usual[j] * dt, changed, before, after, mesh);
                usual[j] = frames <= 1 ? rate : usual[j] + (MathF.Min(rate, MathF.Max(usual[j], 30f) * DrawnFeet.PopRatio) - usual[j]) * 0.1f;
            }
            turns[j] = q;
        }
    }

    private static void NotePop(int entity, int joint, int nowMs, float degrees, float usual, bool changed, in TDoing before, in TDoing after, SkinnedMesh mesh)
    {
        // One row a body and frame: the joint that jumped most, and how many did.
        for (var i = 0; i < PopCount; i++)
        {
            if (Pops[i].Entity != entity || Pops[i].AtMs != nowMs) continue;
            Pops[i].Joints++;
            if (degrees <= Pops[i].Degrees) return;
            var joints = Pops[i].Joints;
            for (var k = i; k < PopCount - 1; k++) Pops[k] = Pops[k + 1];
            PopCount--;
            PopsSeen--;
            NotePop(entity, joint, nowMs, degrees, usual, changed, before, after, mesh);
            for (var k = 0; k < PopCount; k++)
                if (Pops[k].Entity == entity && Pops[k].AtMs == nowMs) Pops[k].Joints = joints;
            return;
        }
        PopsSeen++;
        var p = new Pop { Entity = entity, Joint = joint, AtMs = nowMs, Degrees = degrees, Usual = usual, Changed = changed, Before = before, After = after, Mesh = mesh, Joints = 1 };
        var at = PopCount;
        while (at > 0 && Pops[at - 1].Degrees < p.Degrees) at--;
        if (at >= Keep) return;
        var count = Math.Min(PopCount + 1, Keep);
        for (var i = count - 1; i > at; i--) Pops[i] = Pops[i - 1];
        Pops[at] = p;
        PopCount = count;
    }

    // `footslide on|off|reset|only <entity>|all` (diagnostics; allocates the reply). Not ours: false.
    public static bool TryCommand(string line, out string reply)
    {
        reply = "";
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts[0] != "footslide")
            return false;
        if (parts.Length == 2 && parts[1] is "on" or "1") Enable(true);
        else if (parts.Length == 2 && parts[1] is "off" or "0") On = false;
        else if (parts.Length == 2 && parts[1] == "reset") Reset();
        else if (parts.Length == 2 && parts[1] == "all") Only = -1;
        else if (parts.Length == 3 && parts[1] == "draw" && parts[2] is "0" or "1") Draw = parts[2] == "1";
        else if (parts.Length == 3 && parts[1] == "only" && int.TryParse(parts[2], out var entity)) { Only = entity; Reset(); }
        else if (parts.Length != 1)
        {
            reply = "usage: footslide on|off|reset|all|only <entity>|draw 0|1";
            return true;
        }
        reply = $"footslide {(On ? "on" : "off")}{(Only >= 0 ? $" (entity {Only})" : "")}: {Contacts} contacts, {Over2} over 2 cm, {Over5} over 5 cm, {PopsSeen} pops{(Draw ? $", drawn {_marksDrawn} marks" : "")}";
        return true;
    }
}
