//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The film's course (MomentFilm.cs), a frame at a time: which moment, which step, which picture, and what
//  is counted. It draws and captures nothing itself, so it is tested without a game.
//

using System.Diagnostics;
using System.Globalization;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("NoZ.Editor.Graphics3D.Tests")]

namespace NoZ.Diagnostics;

internal sealed class MomentRun
{
    private const uint Seed = 0x5EEDu;
    private const int WarmFrames = 30;          // the first frames load things
    private const int MostUnsaved = 8;          // pictures on their way to the disk
    private const float Quiet = 0.5f;           // nothing lives for so long: it is over
    private const float Close = 0.25f;          // every step is measured for so long, what flashes is over by then ...
    private const int Sparse = 4;               // ... and then each so many-th
    private const float Longest = 6f;           // seconds past its own that a moment is followed
    private const float Restless = 0.0005f;     // of the picture, changed before anything plays

    internal sealed class Seen
    {
        public int Peak, Plays;
        public float First, Last;
    }

    internal sealed record Shot(string View, float At, string? File, MomentNumbers Numbers);

    internal sealed class Result(Moment moment)
    {
        public readonly Moment Moment = moment;
        public readonly SortedDictionary<string, Seen> Effects = new(StringComparer.Ordinal);
        public readonly List<Shot> Shots = [];                  // under its own lock
        public readonly Dictionary<string, float> Before = [];  // by view: changed before anything played
        public int Peak, Trails;
        public float PeakAt, Gone;
        public bool Loops, Cued;
        public long Dropped;
        public MomentTake? Take;
        public (float First, float Seconds)? Sound;     // when its first sample is, on the pictures' clock

        public List<(float At, MomentNumbers Numbers)> Of(string view)
        {
            lock (Shots) return [.. Shots.Where(s => s.View == view).OrderBy(s => s.At).Select(s => (s.At, s.Numbers))];
        }
    }

    private readonly MomentStage _stage;
    private readonly string _folder;
    private readonly bool _fast;
    private readonly Func<Task<CapturedFrame>> _capture;
    private readonly FilmSound? _sound;
    private readonly Moment[] _moments;
    private readonly IEnumerator<float> _script;
    private readonly long _began = Stopwatch.GetTimestamp();
    private int _unsaved;
    private volatile string? _problem;

    public readonly List<Result> Results = [];
    public readonly List<string> Notes = [];
    public string Current { get; private set; } = "";
    public int Progress { get; private set; }       // steps taken and pictures asked for

    public MomentRun(MomentStage stage, string folder, string[] only, bool fast, Func<Task<CapturedFrame>> capture, FilmSound? sound = null)
    {
        (_stage, _folder, _fast, _capture, _sound) = (stage, folder, fast, capture, sound);
        var all = stage.Moments().ToArray();
        foreach (var m in all) Check(m);
        if (all.GroupBy(m => m.Name).FirstOrDefault(g => g.Count() > 1) is { } twice) throw new InvalidDataException($"two moments are called {twice.Key}");
        foreach (var name in only)
            if (!all.Any(m => Is(m, name))) throw new InvalidDataException($"no moment '{name}': {string.Join(", ", all.Select(m => m.Name))}");
        _moments = only.Length == 0 ? all : [.. all.Where(m => only.Any(name => Is(m, name)))];
        Directory.CreateDirectory(folder);
        _script = Script().GetEnumerator();
    }

    private static bool Is(Moment m, string name) =>
        name.EndsWith('*') ? m.Name.StartsWith(name[..^1], StringComparison.Ordinal) : m.Name == name;

    private static void Check(Moment m)
    {
        static bool Plain(string s) => s.Length > 0 && s.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');
        if (!Plain(m.Name)) throw new InvalidDataException($"'{m.Name}' names files: letters, digits, _ and - only");
        if (m.Views.Count == 0) throw new InvalidDataException($"{m.Name} is seen from nowhere: it has no view");
        foreach (var v in m.Views)
            if (!Plain(v.Name) || m.Views.Count(w => w.Name == v.Name) > 1) throw new InvalidDataException($"{m.Name}: the view '{v.Name}' names files: once each, letters, digits, _ and - only");
        if (m.Motion && m.Owner == null) throw new InvalidDataException($"{m.Name} is there for its motion, and says no Owner whose it is");
        if (m.Play == null && m.During == null && m.Parts.Count == 0) throw new InvalidDataException($"{m.Name} plays nothing");
        if (m.Parts.Any(p => p.Effect == null)) throw new InvalidDataException($"{m.Name}: a part has no effect");
    }

    // Before each frame. step: how long the frame is, 0 while the moment stands. False: the film is made.
    public bool Next(out float step)
    {
        if (_problem != null) throw new InvalidOperationException(_problem);
        var on = _script.MoveNext();
        step = on ? _script.Current : 0f;
        return on;
    }

    private static int Steps(float seconds) => (int)MathF.Ceiling(seconds / MomentFilm.Step - 0.5f);

    private IEnumerable<float> Script()
    {
        for (var i = 0; i < WarmFrames; i++) yield return Go();
        foreach (var m in _moments)
        {
            Current = m.Name;
            foreach (var step in Film(m)) yield return step;
        }
        while (Volatile.Read(ref _unsaved) > 0) yield return 0f;
        if (_problem != null) throw new InvalidOperationException(_problem);
        foreach (var r in Results) Judge(r);
        MomentFacts.Write(Path.Combine(_folder, "facts.json"), this, _stage.Place?.Invoke());
        Log.Info($"moments: {Results.Count} in {_folder}, {Stopwatch.GetElapsedTime(_began).TotalSeconds:0.0} s");
    }

    private float Go()
    {
        Progress++;
        // As long as the step, from where the game stands: what it starts in the step is heard with the next picture.
        _sound?.Step(1.0 / 60);
        return MomentFilm.Step;
    }

    // ---- one moment ----

    private IEnumerable<float> Film(Moment m)
    {
        var result = new Result(m);
        Results.Add(result);
        foreach (var world in _stage.Worlds()) world?.Reset(Seed);
        _stage.Reset?.Invoke(Seed);
        m.SetUp?.Invoke();
        using var take = result.Take = m.Owner == null ? null : new MomentTake(m);
        for (var i = Steps(m.Settle); i > 0; i--)
        {
            m.Views[0].Look();
            if (i == 1) take?.Watch(0);
            yield return Go();
        }
        take?.Rest();
        // What plays by now is the scene's.
        _scene.Clear();
        _counted.Clear();
        Each((world, in i) => _scene.Add((world, i.Handle)));
        foreach (var world in _stage.Worlds()) world?.ResetStats();
        foreach (var step in Take(m, result, -1f, keep: true)) yield return step;

        _sound?.Open(Path.Combine(_folder, m.Name + ".wav"));
        m.Play?.Invoke();
        var parts = new Parts(m.Parts, _stage.Worlds()[0]);
        var alone = m.Play == null && m.During == null;         // nothing but effects: over when they are
        var pictures = m.Pictures.Order().ToArray();
        var (next, start) = (0, m.Cue == null ? 0 : -1);
        for (var n = 0; ; n++)
        {
            var time = (n - start) * MomentFilm.Step;
            if (start < 0 && n * MomentFilm.Step > m.Wait)
            {
                Notes.Add($"{m.Name}: its cue never came in {m.Wait} s");
                break;
            }
            if (start >= 0)
            {
                result.Cued = true;
                var quiet = time - result.Gone;
                var over = alone && parts.Started && n > 0 && _playing == 0;
                if (over) next = pictures.Length;       // what is still to come would be empty
                var due = next < pictures.Length && n - start >= Steps(pictures[next]);
                var measured = !_fast && !m.Motion && !over && time <= m.Seconds && (time <= Close || (n - start) % Sparse == 0);
                if (due || measured)
                    foreach (var step in Take(m, result, due ? pictures[next] : time, due)) yield return step;
                while (next < pictures.Length && n - start >= Steps(pictures[next])) next++;
                if (quiet >= Quiet && next == pictures.Length && (time >= m.Seconds || over)) break;
                if (time >= m.Seconds + Longest && next == pictures.Length)
                {
                    result.Loops = true;
                    break;
                }
            }
            m.Views[0].Look();
            parts.Advance(n * MomentFilm.Step);
            m.During?.Invoke(n * MomentFilm.Step);
            take?.Watch(n + 1);
            yield return Go();
            take?.Rest();
            if (start < 0 && m.Cue!()) start = n + 1;
            Count(result, start < 0 ? 0f : (n + 1 - start) * MomentFilm.Step);
        }
        if (_sound != null) result.Sound = (-Math.Max(start, 0) * MomentFilm.Step, (float)_sound.Close());
        take?.Write(_folder, m.Cue == null ? -1 : start, Notes);
        foreach (var world in _stage.Worlds()) result.Dropped += world != null ? world.DroppedParticles + world.DroppedPlays : 0;
    }

    // The moment stands: every view with its effects, without them, and with its owner painted. at < 0: before it.
    private IEnumerable<float> Take(Moment m, Result result, float at, bool keep)
    {
        var owner = at < 0f ? Shapes3D.Nobody : m.Owner?.Invoke() ?? Shapes3D.Nobody;
        foreach (var view in m.Views)
        {
            while (Volatile.Read(ref _unsaved) >= MostUnsaved)
            {
                view.Look();
                yield return 0f;
            }
            Task<CapturedFrame>? painted = null;
            var with = Picture();
            view.Look();
            yield return 0f;
            LeaveOut(m, true);
            var bare = Picture();
            view.Look();
            yield return 0f;
            if (owner != Shapes3D.Nobody)
            {
                Shapes3D.Painted = owner;
                painted = Picture();
                view.Look();
                yield return 0f;
                Shapes3D.Painted = Shapes3D.Nobody;
            }
            LeaveOut(m, false);
            Save(result, view.Name, at, keep, with, bare, painted);
        }
    }

    private Task<CapturedFrame> Picture()
    {
        Progress++;
        return _capture();
    }

    private static void LeaveOut(Moment m, bool leftOut)
    {
        if (m.LeaveOut != null) m.LeaveOut(leftOut);
        else VfxWorld3D.Undrawn = leftOut;
    }

    private void Save(Result result, string view, float at, bool keep, Task<CapturedFrame> with, Task<CapturedFrame> bare, Task<CapturedFrame>? painted)
    {
        Interlocked.Increment(ref _unsaved);
        Task[] all = painted != null ? [with, bare, painted] : [with, bare];
        Task.WhenAll(all).ContinueWith(done =>
        {
            try
            {
                done.GetAwaiter().GetResult();
                var numbers = MomentPictures.Measure(with.Result, bare.Result, painted?.Result);
                var name = string.Create(CultureInfo.InvariantCulture, $"{result.Moment.Name}-{view}-{(at < 0f ? "before" : (at * 1000f).ToString("0000", CultureInfo.InvariantCulture))}");
                if (at < 0f)
                {
                    lock (result.Shots) result.Before[view] = numbers.Seen;
                    Write(name, bare.Result);
                }
                else
                {
                    lock (result.Shots) result.Shots.Add(new Shot(view, at, keep ? name : null, numbers));
                    if (keep)
                    {
                        Write(name, with.Result);
                        Write(name + "-bare", bare.Result);
                        if (painted != null) Write(name + "-owner", painted.Result);
                    }
                }
            }
            catch (Exception e) { _problem ??= $"{result.Moment.Name}, {view}: {e.Message}"; }
            Interlocked.Decrement(ref _unsaved);
        }, TaskScheduler.Default);
    }

    private void Write(string name, CapturedFrame frame) =>
        File.WriteAllBytes(Path.Combine(_folder, name + ".png"), DiagPng.Encode(frame.Pixels, frame.Width, frame.Height));

    // What makes its numbers worth nothing, said where an agent reads it.
    private void Judge(Result r)
    {
        if (r.Dropped > 0) Notes.Add($"{r.Moment.Name}: {r.Dropped} particles or plays found no room");
        if (!r.Cued) return;
        foreach (var view in r.Moment.Views)
        {
            var before = r.Before.GetValueOrDefault(view.Name);
            if (before > Restless) Notes.Add($"{r.Moment.Name}, {view.Name}: {before * 100f:0.00}% of the picture changes before anything plays: the game doesn't stand still, or the scene has effects of its own");
            if (!r.Moment.Motion && r.Of(view.Name) is { Count: > 0 } taken && taken.All(t => t.Numbers.Seen <= MomentPictures.Speck)) Notes.Add($"{r.Moment.Name}, {view.Name}: nothing of it is seen");
            if (r.Moment.Owner != null && !r.Moment.Motion && r.Of(view.Name).All(t => t.Numbers.Owner <= 0f)) Notes.Add($"{r.Moment.Name}, {view.Name}: its owner is not in the picture");
        }
        foreach (var note in Notes.Where(n => n.StartsWith(r.Moment.Name + ":", StringComparison.Ordinal) || n.StartsWith(r.Moment.Name + ",", StringComparison.Ordinal))) Log.Warning($"moments: {note}");
    }

    // ---- what is counted ----

    private readonly HashSet<(VfxWorld3D, VfxHandle3D)> _scene = [], _counted = [];
    private VfxInstanceState3D[] _instances = [];
    private int _playing;       // of the moment's effects, after the last step

    private delegate void OnInstance(VfxWorld3D world, in VfxInstanceState3D instance);

    private void Each(OnInstance on)
    {
        foreach (var world in _stage.Worlds())
        {
            if (world == null) continue;
            if (_instances.Length < world.MaxInstances) _instances = new VfxInstanceState3D[world.MaxInstances];
            var n = world.CopyInstances(_instances);
            for (var i = 0; i < n; i++) on(world, _instances[i]);
        }
    }

    private void Count(Result r, float time)
    {
        int drawn = 0, trails = 0, playing = 0;
        var now = new Dictionary<string, int>();
        Each((world, in i) =>
        {
            if (_scene.Contains((world, i.Handle))) return;
            playing++;
            var name = i.Effect.Name;
            if (!r.Effects.TryGetValue(name, out var seen)) r.Effects[name] = seen = new Seen { First = time };
            if (_counted.Add((world, i.Handle))) seen.Plays++;
            now[name] = now.GetValueOrDefault(name) + i.Drawn;
            drawn += i.Drawn;
            trails += i.Trails;
            // A ribbon is drawn through particles that aren't drawn themselves.
            if (world.CountParticles(i.Handle) + i.Trails > 0) seen.Last = r.Gone = time;
        });
        foreach (var (name, n) in now) r.Effects[name].Peak = Math.Max(r.Effects[name].Peak, n);
        if (drawn > r.Peak) (r.Peak, r.PeakAt) = (drawn, time);
        r.Trails = Math.Max(r.Trails, trails);
        _playing = playing;
    }

    // ---- effects alone ----

    private sealed class Parts(IReadOnlyList<MomentPart> parts, VfxWorld3D? world)
    {
        private readonly VfxHandle3D[] _playing = new VfxHandle3D[parts.Count];
        private readonly bool[] _started = new bool[parts.Count];
        private readonly float[] _burst = new float[parts.Count];

        public bool Started => _started.All(s => s);

        // What starts, moves, bursts and stops in the step from this time on.
        public void Advance(float time)
        {
            if (parts.Count > 0 && world == null) throw new InvalidOperationException("the game has no world of effects");
            for (var i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                var since = time - p.After;
                if (since < -MomentFilm.Step * 0.5f) continue;
                since = MathF.Max(since, 0f);
                var at = p.At;
                at.Translation += p.Velocity * since;
                var live = p.For <= 0f || since < p.For;
                if (p.Every > 0f)
                {
                    if (!_started[i]) _playing[i] = world!.Hold(p.Effect);
                    for (; live && _burst[i] <= since; _burst[i] += p.Every) world!.Burst(_playing[i], at, p.Tint, p.Strength);
                    if (!live) world!.Stop(_playing[i]);
                }
                else if (!_started[i]) _playing[i] = world!.Play(p.Effect, at, p.Tint, p.Size, p.Strength);
                else if (live) world!.SetTransform(_playing[i], at);
                else world!.Stop(_playing[i]);
                _started[i] = true;
            }
        }
    }
}
