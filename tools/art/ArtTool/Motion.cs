//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A clip on a character as a source: posed by the engine's own code, measured at every baked frame
//  from its joints and its soles. Measured is
//
//      feet    when each stands (its sole on the ground and not rising) and how far it slides there,
//              less what the game moves the ground by (root_speed; none given and the feet of a loop go
//              steadily: their own speed, and a turn they go round by). In a take (AnimFile.Travels) he goes over
//              the ground himself: whatever moves there while it stands, slides
//      speeds  hips over the ground, hands against the hips
//      stance  Stance.cs
//
//  Feet are found by name, any number of them; the rest needs a person's joints and is left out where
//  they are missing.
//

using System.Numerics;
using MeshConvert.AutoRig;
using SixLabors.ImageSharp.PixelFormats;

namespace NoZ.Art;

public sealed class Motion : ISource
{
    private const float Touch = 0.012f, Lift = 0.12f, Patch = 0.25f, Swing = 0.35f;     // on the ground: of the height, of it a second, of the flat sole; a step: of the height a second
    private float Shortest => Taken ? 0.045f : 0.08f;   // seconds of a stand: a take has every frame, and one who runs fast stands four of them
    private static readonly Rgba32 LeftInk = new(0x5A, 0xB4, 0xFF), RightInk = new(0xFF, 0xA0, 0x3C), BodyInk = new(0xF4, 0xF4, 0xF4), HeadInk = new(0xF0, 0xE0, 0x50), OtherInk = new(0x80, 0xE0, 0xA0);

    // Drift: at each of its frames, how far it has gone since the first, over the ground.
    public sealed record Stand(float From, float To, float Slide, Vector3[] Drift);

    public sealed class Foot(string name, int joint, int side)
    {
        public readonly string Name = name;
        public readonly int Joint = joint, Side = side;     // left +1, right -1, neither 0
        public int[] Sole = [];
        public List<Stand> Stands = [];
        public float[] Low = [];                        // [frame] its lowest place over the ground
        public Vector3[] Middle = [];                   // [frame] of its sole
        public Vector3 Rest;                            // and that at rest
        public float Worst => Stands.Count == 0 ? 0f : Stands.Max(s => s.Slide);
    }

    public readonly Model Model;
    public readonly Take Take;
    public string Name { get; }
    public string Note = "";
    public float Yaw => Model.Yaw;
    public Course Course { get; } = new();

    public readonly int Count;                          // baked frames
    public readonly float Step, Height;                 // seconds between them; metres
    public float Ground { get; private set; }           // how high it is; in a take, where he stands
    public readonly Vector3[][] At;                     // [frame][joint], metres
    public readonly JointPose[][] Poses;                // [frame][joint], each against what carries it
    public readonly Vector3[] Rest;                     // [joint]
    public readonly Vector3 Belt;                       // the ground under a clip played in place, metres a second
    public readonly bool Guessed;                       // ... taken from the feet: the clip names no speed
    public readonly bool Uneven;                        // a take on ground that isn't level: where it is, its feet say
    public bool Taken => Take.File.Travels;
    public readonly bool Still, Calm, Travels;         // nothing moves; hardly anything does (a breath); it goes somewhere
    public readonly Foot[] Feet;
    public readonly Stance? Stance;

    // What its pictures show.
    public bool Props = true, Alone;
    public Choice? Close;
    private readonly HashSet<float> _traced = [];       // moments with the paths over them

    private readonly Matrix4x4[][] _skins;
    private readonly Quaternion[] _rested;              // [joint] from where it rests in the game to the file: the import may turn it
    private readonly Dictionary<string, int> _joints = new(StringComparer.Ordinal);

    public Motion(Game game, Model model, Take take, string name)
    {
        (Model, Take, Name) = (model, take, name);
        var mesh = take.Mesh;
        var clip = take.Clip;
        (Count, Step) = (clip.FrameCount, 1f / clip.SampleRate);
        for (var j = 0; j < mesh.JointCount; j++) _joints.TryAdd(ClipNames.Canonical(mesh.JointNames[j]), j);

        At = new Vector3[Count][];
        Poses = new JointPose[Count][];
        _skins = new Matrix4x4[Count][];
        var offsets = new JointPose[mesh.JointCount];
        var world = new Matrix4x4[mesh.JointCount];
        for (var f = 0; f < Count; f++)
        {
            var pose = Poses[f] = new JointPose[mesh.JointCount];
            take.Sample(f * Step, pose, offsets);
            mesh.ComputeSkin(pose, world, _skins[f] = new Matrix4x4[mesh.JointCount]);
            At[f] = [.. world.Select(m => m.Translation)];
        }
        var still = new Matrix4x4[mesh.JointCount];
        mesh.ComputeSkin(mesh.RestPose, world, still);
        _rested = [.. still.Select(m => Quaternion.Conjugate(Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(m))))];
        Rest = [.. world.Select(m => m.Translation)];

        var box = Box.Empty;
        foreach (ref readonly var v in mesh.Vertices.AsSpan()) box = box.With(v.Position);
        Height = MathF.Max(box.Size.Y, 1e-3f);
        // A skeleton with other names than these: what the game says of it.
        string[] told = [];
        if (Joint("hips") < 0 && take.Mesh.JointCount > 0)
        {
            var its = Skeleton.Of(game, model);
            var names = model.Skeleton.JointNames;
            if (its.Hips >= 0) _hips = Math.Max(Array.IndexOf(mesh.JointNames, names[its.Hips]), 0);
            // Those it guesses are no more than that: `ready` names them, and measures none.
            if (its.Named.Length > 0 && game.Art.GetString(its.Named, "feet", "").Length > 0) told = [.. its.Feet.Select(f => names[f.Joint])];
        }
        Feet = FeetOf(mesh, told);
        foreach (var foot in Feet)
            foreach (var k in foot.Sole)
            {
                ref readonly var v = ref mesh.Vertices[k];
                foot.Rest += SkinnedMesh.SkinPosition(v.Position, v.Joint0, v.Joint1, v.Joint2, v.Joint3, v.Weights, still) / foot.Sole.Length;
            }
        Ground = Feet.Length == 0 ? box.Min.Y : Feet.Min(f => f.Sole.Min(v => mesh.Vertices[v].Position.Y));

        var most = 0f;
        foreach (var at in At) for (var j = 0; j < at.Length; j++) most = MathF.Max(most, Vector3.Distance(at[j], At[0][j]));
        (Still, Calm) = (most < 0.008f * Height, most < 0.08f * Height);
        var hips = Hips;
        var travel = At.Max(at => Flat(at[hips] - At[0][hips]).Length());
        Travels = travel > 0.6f * Height;

        (Belt, Guessed, Uneven) = Stood(mesh, travel);
        Stance = Stance.Of(this, Rest);
        Chart(hips);
    }

    public static Motion Of(Studio studio, Model model, string clip, Args args, string? name = null)
    {
        if (model.Held.Length == 0 && model.Rigged && !args.Has(Held.Param.Name) && model.Unaltered) model = Held.In(studio, model, Held.Of(studio.Game, model, clip, null), studio.Game.Root);
        model = Jointed.In(args, model);
        var take = Clips.Find(studio, model, clip, args.From, out var note, args);
        return new Motion(studio.Game, model, take, name ?? clip)
        {
            Note = note, Props = !args.Has("props") || args.Flag("props"), Alone = args.Flag("alone"),
            Close = args.Text("close") is { Length: > 0 } close ? new Choice(model.Whole, close) : null,
        };
    }

    // Where a loop's end is not its start: a joint that jumps there further than it goes anywhere in a frame.
    public string? Seam => Jump is var (joint, far) ? FormattableString.Invariant($"{Take.Mesh.JointNames[joint]} jumps {far * 100f:0.#} cm") : null;
    public (int Joint, float Far)? Jump
    {
        get
        {
            if (!Course.Loop || Count < 3) return null;
            var (worst, jump) = (-1, 0f);
            var gone = Flat(At[^1][Hips] - At[0][Hips]);
            for (var j = 0; j < At[0].Length; j++)
            {
                var most = 0f;
                for (var f = 1; f < Count; f++) most = MathF.Max(most, Vector3.Distance(At[f][j], At[f - 1][j]));
                var gap = Vector3.Distance(At[0][j] + gone, At[^1][j]);
                if (gap > most && gap > 0.006f * Height && gap > jump) (worst, jump) = (j, gap);
            }
            return worst < 0 ? null : (worst, jump);
        }
    }

    // How far a joint is turned from its rest, in the model's axes: carries a way at rest to where it points now.
    public Matrix4x4[] SkinAt(int frame) => _skins[frame];
    public Quaternion Turned(int frame, int joint) => Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(_skins[frame][joint])) * _rested[joint];

    private readonly int _hips;
    public int Hips => Joint("hips") is >= 0 and var hips ? hips : _hips;
    public int Joint(string canonical) => _joints.GetValueOrDefault(canonical, -1);
    public static Vector3 Flat(Vector3 v) => new(v.X, 0f, v.Z);

    // ---- feet ----

    private Foot[] FeetOf(SkinnedMesh mesh, string[] told)
    {
        bool Is(int j, string name) => told.Length > 0 ? told.Contains(mesh.JointNames[j]) : name.Contains("foot", StringComparison.Ordinal) || name.Contains("paw", StringComparison.Ordinal) || name.Contains("hoof", StringComparison.Ordinal);
        var foot = new int[mesh.JointCount];
        Array.Fill(foot, -1);
        var feet = new List<Foot>();
        for (var j = 0; j < foot.Length; j++)
        {
            var name = ClipNames.Canonical(mesh.JointNames[j]);
            if (mesh.Parents[j] is >= 0 and var parent && foot[parent] >= 0) foot[j] = foot[parent];
            else if (Is(j, name) && !name.Contains('/'))
            {
                foot[j] = feet.Count;
                var side = BoneSides.Side(mesh.JointNames[j]);
                feet.Add(new Foot(name is "leftfoot" ? "L foot" : name is "rightfoot" ? "R foot" : mesh.JointNames[j][(mesh.JointNames[j].LastIndexOf(':') + 1)..], j, side));
            }
        }
        var soles = feet.Select(_ => new List<int>()).ToArray();
        for (var i = 0; i < mesh.Vertices.Length; i++)
        {
            ref readonly var v = ref mesh.Vertices[i];
            var (joint, most) = (-1, 0f);
            for (var k = 0; k < 4; k++) if (v.Weights[k] > most) (joint, most) = (v.GetJoint(k), v.Weights[k]);
            if (joint >= 0 && foot[joint] >= 0) soles[foot[joint]].Add(i);
        }
        for (var i = 0; i < feet.Count; i++)
        {
            // Only what is near the ground at rest: the ankle's vertices tell nothing, each place once.
            var low = soles[i].Count == 0 ? 0f : soles[i].Min(v => mesh.Vertices[v].Position.Y);
            feet[i].Sole = [.. soles[i].Where(v => mesh.Vertices[v].Position.Y - low < 0.03f * Height).DistinctBy(v => mesh.Vertices[v].Position)];
        }
        // As a person's or an animal's: not a control bone, nor a foot kept in the air.
        return [.. feet.Where(f => f.Sole.Length >= 3)];
    }

    private readonly record struct Pace(bool On, Vector3 A, Vector3 B);

    private (Vector3 Belt, bool Guessed, bool Uneven) Stood(SkinnedMesh mesh, float travel)
    {
        var paces = new Pace[Feet.Length][];
        var soles = new Vector3[Feet.Length][][];
        for (var i = 0; i < Feet.Length; i++)
        {
            var sole = Feet[i].Sole;
            var places = new Vector3[Count][];
            for (var f = 0; f < Count; f++)
            {
                places[f] = new Vector3[sole.Length];
                for (var k = 0; k < sole.Length; k++)
                {
                    ref readonly var v = ref mesh.Vertices[sole[k]];
                    places[f][k] = SkinnedMesh.SkinPosition(v.Position, v.Joint0, v.Joint1, v.Joint2, v.Joint3, v.Weights, _skins[f]);
                }
            }
            soles[i] = places;
            Feet[i].Low = [.. places.Select(at => at.Min(p => p.Y) - Ground)];
            Feet[i].Middle = [.. places.Select(at => at.Aggregate(Vector3.Zero, (a, b) => a + b) / at.Length)];
        }
        if (Taken && Standing() is var over && over != 0f)
        {
            Ground += over;
            foreach (var foot in Feet) for (var f = 0; f < Count; f++) foot.Low[f] -= over;
        }
        var level = Level(out var uneven);
        for (var i = 0; i < Feet.Length; i++)
        {
            var (sole, places) = (Feet[i].Sole, soles[i]);
            var need = Math.Max(3, (int)MathF.Ceiling(Patch * sole.Count(v => mesh.Vertices[v].Position.Y - Ground <= Touch * Height)));
            paces[i] = new Pace[Math.Max(Count - 1, 0)];
            for (var f = 0; f + 1 < Count; f++)
            {
                var (a, b, on) = (Vector3.Zero, Vector3.Zero, 0);
                for (var k = 0; k < sole.Length; k++)
                {
                    var (p, q) = (places[f][k], places[f + 1][k]);
                    if (!Touches(f, p, q)) continue;
                    (a, b, on) = (a + Flat(p), b + Flat(q), on + 1);
                }
                if (on >= need) paces[i][f] = new Pace(true, a / on, b / on);
            }
        }

        // What moves under the feet of a clip played in place.
        var (sum, count) = (Vector3.Zero, 0);
        foreach (var pace in paces.SelectMany(p => p)) if (pace.On) (sum, count) = (sum + pace.B - pace.A, count + 1);
        var speed = MathF.Abs(Take.Clip.RootSpeed);
        var steady = count == 0 ? Vector3.Zero : sum / (count * Step);
        var guessed = !Taken && speed < 0.02f * Height && Take.Clip.Loop && travel < 0.3f * Height && steady.Length() > 0.25f * Height;
        var belt = Taken ? Vector3.Zero : guessed ? steady : speed > 0.02f * Height && steady.Length() > 1e-4f ? Vector3.Normalize(steady) * speed : Vector3.Zero;
        var turn = Taken ? Matrix4x4.Identity : Round(paces, belt);
        var hurried = new List<(Foot Foot, Stand Stand)>();
        for (var i = 0; i < Feet.Length; i++)
        {
            var passing = new List<Stand>();
            for (var f = 0; f < paces[i].Length; f++)
            {
                if (!paces[i][f].On) continue;
                var (from, ways) = (f, new List<Vector3>());
                for (; f < paces[i].Length && paces[i][f].On; f++)
                {
                    // By the place of the sole that moves least: a foot that turns on its ball or rolls over its toes stands.
                    var least = paces[i][f].B - Vector3.Transform(paces[i][f].A, turn) - belt * Step;
                    for (var k = 0; k < soles[i][f].Length; k++)
                        if (Touches(f, soles[i][f][k], soles[i][f + 1][k]) && Flat(soles[i][f + 1][k]) - Vector3.Transform(Flat(soles[i][f][k]), turn) - belt * Step is var way && way.LengthSquared() < least.LengthSquared()) least = way;
                    ways.Add(least);
                }
                // A step that comes in or leaves low over the ground is none yet, nor one that passes so, short, between
                // stands. A foot that never comes to rest slides.
                bool Steps(Vector3 way) => way.Length() > Swing * Height * Step;
                var (first, last) = (ways.FindIndex(w => !Steps(w)), ways.FindLastIndex(w => !Steps(w)));
                var passes = first < 0 && ways.Count * Step < 0.35f;
                // Nor is the little a take has of a stand cut to nothing.
                if (first < 0 || Taken && (last + 1 - first) * Step < Shortest) (first, last) = (0, ways.Count - 1);
                var drift = new Vector3[last + 2 - first];
                for (var k = first; k <= last; k++) drift[k + 1 - first] = drift[k - first] + ways[k];
                var slid = drift.Max(d => d.Length());
                if ((last + 1 - first) * Step >= Shortest) (passes ? passing : Feet[i].Stands).Add(new Stand((from + first) * Step, (from + last + 1) * Step, slid, drift));
            }
            if (Feet[i].Stands.Count == 0) Feet[i].Stands = passing;
            else if (Taken) hurried.AddRange(passing.Select(p => (Feet[i], p)));
        }
        // In a take that is just how a foot goes that slides: a step only while he stands on another one.
        foreach (var (foot, stand) in hurried.Where(h => !Feet.Any(o => o != h.Foot && o.Stands.Exists(s => s.From < h.Stand.To && s.To > h.Stand.From))).ToArray())
            foot.Stands = [.. foot.Stands.Append(stand).OrderBy(s => s.From)];
        return (belt, guessed, uneven);

        bool Touches(int f, Vector3 p, Vector3 q) => p.Y - level[f] <= Touch * Height && q.Y - level[f + 1] <= Touch * Height && MathF.Abs(q.Y - p.Y) <= Lift * Height * Step;
    }

    // How far over its zero the feet of a take stand still: a game may hold its body a little over the ground, or draw it a
    // little in it, all the time. Never as much as would be a fault of its own.
    private float Standing()
    {
        var still = new List<float>();
        for (var i = 0; i < Feet.Length; i++)
        {
            var foot = Feet[i];
            for (int f = 0, from = 0; f < Count; f++)
            {
                if (f + 1 < Count && foot.Low[f] <= Feet.Min(o => o.Low[f]) + 0.002f * Height && MathF.Abs(foot.Low[f]) < ClipFaults.Sink * MathF.Max(Height / 1.8f, 1f)
                    && MathF.Abs(foot.Low[f + 1] - foot.Low[f]) <= 0.1f * Lift * Height * Step && Flat(foot.Middle[f + 1] - foot.Middle[f]).Length() < 0.1f * Height * Step) continue;
                if ((f - from) * Step >= 0.15f) still.AddRange(foot.Low[from..f]);
                from = f + 1;
            }
        }
        still.Sort();
        return still.Count == 0 ? 0f : still[still.Count / 2];
    }

    // How high the ground is at each frame. A take knows only where he stood first: when a foot stands still well above or
    // below that, the ground is as high as the lowest foot, wherever that isn't rising or falling.
    private float[] Level(out bool uneven)
    {
        var level = new float[Count];
        Array.Fill(level, Ground);
        uneven = false;
        if (!Taken || Feet.Length == 0 || Count < 3) return level;
        var low = Enumerable.Range(0, Count).Select(f => Feet.Min(o => o.Low[f])).ToArray();
        bool Steady(int f) => MathF.Abs(low[f + 1] - low[f]) <= 0.5f * Lift * Height * Step;
        foreach (var foot in Feet)
            for (var (f, run) = (0, 0); f + 1 < Count; f++)
            {
                run = Steady(f) && foot.Low[f] <= low[f] && MathF.Abs(low[f]) > 0.03f * Height && Flat(foot.Middle[f + 1] - foot.Middle[f]).Length() < 0.1f * Height * Step ? run + 1 : 0;
                uneven |= run * Step >= 0.15f;
            }
        if (uneven) for (var f = 0; f < Count; f++) level[f] = Steady(Math.Min(f, Count - 2)) || f > 0 && Steady(f - 1) ? Ground + low[f] : float.NegativeInfinity;
        return level;
    }

    // A clip the game turns him in: its standing feet go round his middle, by the same angle each frame.
    private Matrix4x4 Round(Pace[][] paces, Vector3 belt)
    {
        var (angle, weight, straight) = (0f, 0f, 0f);
        foreach (var p in paces.SelectMany(p => p).Where(p => p.On))
        {
            var b = p.B - belt * Step;
            var r = p.A.LengthSquared();
            if (r < 1e-8f) continue;
            angle += MathF.Atan2(p.A.Z * b.X - p.A.X * b.Z, p.A.X * b.X + p.A.Z * b.Z) * r;
            weight += r;
            straight += (b - p.A).Length();
        }
        if (weight <= 0f) return Matrix4x4.Identity;
        angle /= weight;
        var turn = Matrix4x4.CreateRotationY(angle);
        var left = paces.SelectMany(p => p).Where(p => p.On).Sum(p => (p.B - belt * Step - Vector3.Transform(p.A, turn)).Length());
        return MathF.Abs(angle) * (Count - 1) >= 20f * MathF.PI / 180f && left < 0.5f * straight ? turn : Matrix4x4.Identity;
    }

    // ---- its course ----

    private float[] Speeds(Func<int, Vector3> place)
    {
        var speeds = new float[Count];
        for (var f = 0; f < Count; f++)
        {
            var (a, b) = (Math.Max(f - 1, 0), Math.Min(f + 1, Count - 1));
            if (b > a) speeds[f] = Vector3.Distance(place(a), place(b)) / ((b - a) * Step);
        }
        return speeds;
    }

    private void Chart(int hips)
    {
        var course = Course;
        (course.Length, course.Rate, course.Loop) = (Take.Clip.Duration, Take.Fps, Take.Clip.Loop);
        course.Marks = [.. Take.Clip.Markers.Select(m => (m.Time, m.Name))];
        foreach (var foot in Feet)
            course.Bars.Add(new Bar(foot.Name, foot.Side > 0 ? LeftInk : foot.Side < 0 ? RightInk : OtherInk,
                [.. foot.Stands.Select(s => new Span(s.From, s.To, s.Slide > ClipFaults.Slide ? FormattableString.Invariant($"slides {s.Slide * 100f:0} cm") : ""))]));
        if (Still) return;

        void Add(float weight, int frame, string label) => course.Picks.Add(new Pick(frame * Step, label, weight));
        course.Picks.Add(new Pick(0f, "", Pick.Always));
        if (!course.Loop) course.Picks.Add(new Pick(course.Length, "", Pick.Always));
        foreach (var (time, name) in course.Marks) course.Picks.Add(new Pick(time, name, 90f));

        var over = Speeds(f => At[f][hips]);
        course.Tracks.Add(new Track("hips", BodyInk, over, " m/s") { Scale = Height });
        var peaks = new List<(int Frame, float Speed, string Name)>();
        foreach (var (joint, name, ink) in new[] { ("lefthand", "L hand", LeftInk), ("righthand", "R hand", RightInk) })
            if (Joint(joint) is >= 0 and var hand)
            {
                var speeds = Speeds(f => At[f][hand] - At[f][hips]);
                course.Tracks.Add(new Track(name, ink, speeds, " m/s") { Scale = Height });
                var peak = Array.IndexOf(speeds, speeds.Max());
                peaks.Add((peak, speeds[peak], name));
            }
        foreach (var (frame, speed, name) in peaks)
            if (speed > 1.2f * Height && speed > 0.65f * peaks.Max(p => p.Speed)) Add(70f + speed / Height, frame, name + " fast");
        foreach (var foot in Feet)
            foreach (var (stand, i) in foot.Stands.Select((s, i) => (s, i)))
                if (stand.From > 0f) Add(80f - i, (int)MathF.Round(stand.From / Step), foot.Name.Replace(" foot", "") + " down");
        var heights = At.Select(at => at[hips].Y).ToArray();
        var (low, high) = (Array.IndexOf(heights, heights.Min()), Array.IndexOf(heights, heights.Max()));
        if (heights[high] - heights[low] > 0.025f * Height)
        {
            Add(68f, low, "lowest");
            Add(66f, high, "highest");
        }
        if (Stance != null && (course.Loop || Travels))
            foreach (var frame in Stance.Passing) Add(60f, frame, "passing");
    }

    // ---- its pictures ----

    // How many moments a sheet of it has: none more than one when nothing moves, fewer where he takes
    // much room.
    public Pick[] Choose(int most = 8)
    {
        if (Still || Count < 2) return [new Pick(0f, "", 0f)];
        if (Calm) most = Math.Min(most, 3);
        var (reach, tall) = (0f, 0.5f * Height);
        for (var f = 0; f < Count; f += Math.Max(Count / 12, 1))
        {
            var box = Box.Empty;
            foreach (var p in At[f]) box = box.With(p - (Travels ? Along(f * Step) : default));
            (reach, tall) = (MathF.Max(reach, box.Size.Z), MathF.Max(tall, box.Size.Y));
        }
        return Trace(Moments.Choose(Course, Math.Clamp((int)(Sheet.Side / 380f * tall / MathF.Max(reach * 1.2f, 0.2f * tall)), Math.Min(6, most), most)));
    }

    // The paths go over the first and the last.
    public Pick[] Trace(Pick[] picks)
    {
        if (!Still && picks.Length > 0) _traced.UnionWith([picks[0].Time, picks[^1].Time]);
        return picks;
    }

    // How far a camera goes along with him by then.
    public Vector3 Followed(float time) => Travels ? Along(time) : default;
    private Vector3 Along(float time) => Flat(Place(time, Hips) - At[0][Hips]);

    private Vector3 Place(float time, int joint)
    {
        var f = Math.Clamp(time / Step, 0f, Count - 1);
        var from = (int)f;
        return Vector3.Lerp(At[from][joint], At[Math.Min(from + 1, Count - 1)][joint], f - from);
    }

    private Moment Picture(float time, string label)
    {
        var surfaces = Model.Pose(Take, time, Props);
        var points = Close == null ? Stage.PointsOf(surfaces) : Stage.PointsOf(surfaces, Close);
        if (Close != null && Alone) surfaces = Stage.Only(surfaces, Close);
        var shift = Followed(time);
        if (Close == null && !Model.Outlined) surfaces.Add(Floor(shift, Belt * time));
        return new Moment(label, surfaces, points) { Shift = shift, Paths = Close == null && !Model.Outlined && _traced.Contains(time) ? Paths() : [] };
    }

    Moment ISource.At(float time, string label) => Picture(time, label);

    private Path3D[] Paths()
    {
        var every = Math.Max(Count / 60, 1);
        var paths = new List<Path3D>();
        void Add(int joint, Rgba32 ink) { if (joint >= 0) paths.Add(new Path3D([.. Enumerable.Range(0, Count).Where(f => f % every == 0 || f == Count - 1).Select(f => At[f][joint])], ink)); }
        foreach (var foot in Feet) Add(foot.Joint, foot.Side > 0 ? LeftInk : foot.Side < 0 ? RightInk : OtherInk);
        Add(Joint("hips"), BodyInk);
        Add(Joint("head"), HeadInk);
        Add(Joint("lefthand"), LeftInk);
        Add(Joint("righthand"), RightInk);
        return [.. paths];
    }

    // Lines on the ground, the same ones at every moment: what stands stays on them, also in a clip played in place.
    public float Grid => new[] { 0.1f, 0.25f, 0.5f, 1f, 2f, 5f }.MinBy(g => MathF.Abs(MathF.Log(g / (0.5f * Height))));

    private Surface Floor(Vector3 middle, Vector3 moved)
    {
        var (vertices, indices) = (new List<MeshVertex3D>(), new List<uint>());
        var (grid, half, reach) = (Grid, 0.004f * Height, 1.3f * Height);
        var paint = new Vector4(0.13f, 0.14f, 0.16f, 1f);
        void Line(Vector3 a, Vector3 b, Vector3 aside)
        {
            var first = (uint)vertices.Count;
            foreach (var p in new[] { a - aside, a + aside, b + aside, b - aside }) vertices.Add(new MeshVertex3D(p, Vector3.UnitY, new Vector4(1, 0, 0, 1), default, paint));
            foreach (var i in new uint[] { 0, 1, 2, 0, 2, 3, 0, 2, 1, 0, 3, 2 }) indices.Add(first + i);
        }
        var y = Ground - 0.002f * Height;
        for (var k = MathF.Ceiling((middle.X - reach - moved.X) / grid) * grid + moved.X; k <= middle.X + reach; k += grid)
            Line(new Vector3(k, y, middle.Z - reach), new Vector3(k, y, middle.Z + reach), new Vector3(half, 0f, 0f));
        for (var k = MathF.Ceiling((middle.Z - reach - moved.Z) / grid) * grid + moved.Z; k <= middle.Z + reach; k += grid)
            Line(new Vector3(middle.X - reach, y, k), new Vector3(middle.X + reach, y, k), new Vector3(0f, 0f, half));
        return new Surface("floor", [.. vertices], [.. indices], "", null);
    }
}
