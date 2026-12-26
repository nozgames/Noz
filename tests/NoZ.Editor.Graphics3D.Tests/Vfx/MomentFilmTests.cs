//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The film of a game's moments (NoZ.Diagnostics.Graphics3D) without a game: a made-up one whose picture is a few
//  pixels, drawn from what the film switches: an effect of particles, one drawn by code, and the owner.
//

using System.Numerics;
using System.Reflection;
using System.Text.Json.Nodes;
using NoZ.Diagnostics;
using NoZ.Platform;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

[Collection("Shapes3D's marks")]
public sealed class MomentFilmTests : IDisposable
{
    private const int Width = 30, Height = 30, Owner = 7;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "noz-moments-" + Guid.NewGuid().ToString("N"));
    private readonly VfxWorld3D _world = new(maxParticles: 256, maxRuns: 16, maxInstances: 16, maxTrails: 0);
    private readonly List<string> _said = [];
    private float _clock = -1f;          // of the effect drawn by code, -1: none
    private bool _restless;
    private int _frames;

    public void Dispose()
    {
        _world.Dispose();
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    // n particles at once, each for `life` seconds.
    private static Vfx3D Burst(string name, int n, float life)
    {
        var e = Vfx3D.DefaultEmitter();
        e.Modules = VfxModules3D.Emission;
        (e.Duration, e.Looping, e.SimulationSpace, e.BurstCount) = (0.05f, 0, VfxSpace3D.World, 1);
        e.Bursts[0] = new VfxBurst3D { CountMin = n, CountMax = n, Cycles = 1, Probability = 1f };
        e.Curves[(int)VfxCurveId3D.RateOverTime] = VfxCurve3D.Constant(0f);
        e.Curves[(int)VfxCurveId3D.StartLifetime] = VfxCurve3D.Constant(life);
        return Vfx3D.Create(name, [e], ["e"], [], [], [], []);
    }

    private MomentStage Stage(params Moment[] moments) => new()
    {
        Ready = () => true, Moments = () => moments, Worlds = () => [_world], Place = () => "a field",
        Reset = _ => { _clock = -1f; _said.Add("reset"); },
        Step = seconds =>
        {
            _world.Update(seconds);
            if (_clock >= 0f && seconds > 0f) _clock += seconds;
        },
    };

    // A row of white for each ten particles, the effect drawn by code 4 rows from below while it lasts (0.1 s), the owner a square
    // whose left half the particles' first rows hide.
    private Task<CapturedFrame> Capture()
    {
        var pixels = new byte[Width * Height * 4];
        Array.Fill(pixels, (byte)60);
        void Fill(int x0, int y0, int x1, int y1, byte r, byte g, byte b)
        {
            for (var y = y0; y < y1; y++)
                for (var x = x0; x < x1; x++) (pixels[(y * Width + x) * 4], pixels[(y * Width + x) * 4 + 1], pixels[(y * Width + x) * 4 + 2]) = (r, g, b);
        }
        if (_restless) Fill(0, 29, 10 * (_frames++ % 2), 30, 0, 200, 0);
        if (Shapes3D.Painted == Owner) Fill(5, 0, 15, 2, 255, 0, 255);
        if (!VfxWorld3D.Undrawn)
        {
            Fill(0, 0, 10, _world.ParticleCount / 10, 255, 255, 255);
            if (_clock is > 0f and < 0.1f) Fill(0, 26, 30, 30, 200, 100, 0);
        }
        return Task.FromResult(new CapturedFrame(Width, Height, pixels));
    }

    private FilmSound? _sound;

    private MomentRun Film(MomentStage stage, bool fast = false, params string[] only)
    {
        var run = new MomentRun(stage, _folder, only, fast, Capture, _sound);
        var steps = 0;
        while (run.Next(out var step))
        {
            stage.Step(step);
            Drawn(step);
            if (step == 0f) Thread.Yield();         // pictures are measured on other threads
            else Assert.True(++steps < 5000, "it never ends");
        }
        Assert.False(VfxWorld3D.Undrawn);
        Assert.Equal(Shapes3D.Nobody, Shapes3D.Painted);
        return run;
    }

    // ---- takes ----

    private Action<int>? _draws;        // the game's draw after so many steps
    private int _at;

    private void Drawn(float step)
    {
        if (_draws == null) return;
        if (step > 0f) _at++;
        var active = typeof(Shapes3D).GetField("_active", BindingFlags.NonPublic | BindingFlags.Static)!;
        active.SetValue(null, true);
        try { _draws(_at); }
        finally { active.SetValue(null, false); }
    }

    // Hips, a knee and a foot whose rests are turned, brought in turned and at half its size as an import does it.
    private static SkinnedMesh Leg(string name)
    {
        static Quaternion Turn(float x, float y) => Quaternion.CreateFromYawPitchRoll(y, x, 0f);
        JointPose[] rest = [new(new Vector3(0f, 0.9f, 0f), Turn(0.3f, 0.2f), Vector3.One), new(new Vector3(0.1f, -0.4f, 0f), Turn(-0.5f, 0f), Vector3.One), new(new Vector3(0f, -0.4f, 0.1f), Turn(0f, 1f), Vector3.One)];
        int[] parents = [-1, 0, 1];
        var world = new Matrix4x4[3];
        SkinnedMesh.ComputeWorld(parents, Matrix4x4.Identity, rest, world);
        var bind = world.Select(w => { Matrix4x4.Invert(w, out var b); return b; }).ToArray();
        using var stream = new MemoryStream();
        SkinnedMesh.Write(stream, [], [], ["hips", "knee", "foot"], parents, bind, rest, Matrix4x4.CreateRotationY(1.2f) * Matrix4x4.CreateScale(0.5f) * Matrix4x4.CreateTranslation(0f, 0.1f, 0f), [],
            new Vector3(-0.3f, 0f, -0.2f), new Vector3(0.3f, 0.9f, 0.2f), null);
        stream.Position = 0;
        return SkinnedMesh.Read(stream, name);
    }

    // At a step: the hips sway, the knee goes round further than half a turn, he walks a bow.
    private static (Matrix4x4 Place, Matrix4x4[] Skin, Vector3[] At) Walk(SkinnedMesh mesh, int step)
    {
        var pose = (JointPose[])mesh.RestPose.Clone();
        pose[0].Translation.Y += 0.05f * MathF.Sin(step * 0.3f);
        pose[0].Rotation *= Quaternion.CreateFromYawPitchRoll(0.4f * MathF.Sin(step * 0.2f), 0.1f, 0.2f);
        pose[1].Rotation *= Quaternion.CreateFromAxisAngle(Vector3.Normalize(new Vector3(1f, 0.3f, 0f)), step * 0.15f);
        var (world, skin) = (new Matrix4x4[3], new Matrix4x4[3]);
        mesh.ComputeSkin(pose, world, skin);
        var place = Matrix4x4.CreateRotationY(0.7f + step * 0.03f) * Matrix4x4.CreateTranslation(5f + step * 0.02f, 2f, -3f);
        return (place, skin, [.. world.Select(w => (w * place).Translation)]);
    }

    // Where its joints are at a frame of the clip, when it is played as any clip.
    private static Vector3[] Played(SkinnedMesh mesh, AnimFile clip, float frame)
    {
        var pose = (JointPose[])mesh.RestPose.Clone();
        for (var j = 0; j < pose.Length; j++)
            if (clip.FindBone(mesh.JointNames[j]) is { } bone)
            {
                var (rotation, translation, scale) = AnimFile.Sample(bone, frame);
                ref var rest = ref mesh.RestPose[j];
                pose[j] = new JointPose(rest.Translation + Vector3.Transform(translation * rest.Scale, rest.Rotation), Quaternion.Normalize(rest.Rotation * rotation), rest.Scale * scale);
            }
        var world = new Matrix4x4[pose.Length];
        mesh.ComputeWorld(pose, world);
        return [.. world.Select(w => w.Translation)];
    }

    [Fact]
    public void WhatTheOwnerDidBecomesAClip_ThatPlaysAsItWasDrawn()
    {
        var (leg, gun) = (Leg("people/leg"), Leg("gun"));
        var drawn = new Dictionary<int, Vector3[]>();
        var from = 0;
        _draws = step =>
        {
            var (place, skin, at) = Walk(leg, step);
            drawn[step] = at;
            Shapes3D.SkinnedMesh(leg, null, place, skin);                       // nobody's
            using (Shapes3D.Owner(Owner))
            {
                Shapes3D.SkinnedMesh(leg, null, place, skin);
                Shapes3D.SkinnedMesh(leg, null, place, skin);                   // once more, for a shadow
                foreach (var hand in new[] { 0f, 1f })
                    if (step < 60) Shapes3D.SkinnedMesh(gun, null, Matrix4x4.CreateTranslation(hand, 0f, 0f) * place, skin);
            }
            using (Shapes3D.Owner(Owner + 1)) Shapes3D.SkinnedMesh(leg, null, Matrix4x4.Identity, skin);
        };
        var run = Film(Stage(new Moment("walk") { Play = () => from = _at, Owner = () => Owner, Motion = true, Views = Near, Seconds = 0.8f, Pictures = [0.2f], Cue = () => _at >= from + 6 }));

        Assert.Empty(run.Notes);
        var takes = Facts()["moments"]!["walk"]!["takes"]!.AsArray();
        Assert.Equal(["walk-leg.anim", "walk-gun.anim", "walk-gun-2.anim"], takes.Select(t => (string)t!["file"]!));
        Assert.Equal(("people/leg", 0f, ""), ((string)takes[0]!["mesh"]!, (float)takes[0]!["from"]!, (string)takes[0]!["note"]!));
        Assert.Contains("it was drawn from 0.00 to", (string)takes[1]!["note"]!);

        var clip = AnimFile.Load(Path.Combine(_folder, "walk-leg.anim"));
        Assert.Empty(clip.Diagnostics);
        Assert.Equal((60f, true, false), (clip.Fps, clip.Travels, clip.Loop));
        Assert.Equal(("cue", 6f), (clip.Markers[0].Name, clip.Markers[0].Frame));
        Assert.Null(clip.FindBone("foot"));         // it never left its rest
        Assert.InRange(clip.EndFrame, 48f, 60f);
        // From where he stood and looked when it began.
        Assert.True(Matrix4x4.Invert(Walk(leg, from).Place, out var back));
        for (var f = 0; f <= (int)clip.EndFrame; f++)
        {
            var played = Played(leg, clip, f);
            for (var j = 0; j < 3; j++) Assert.True(Vector3.Distance(played[j], Vector3.Transform(drawn[from + f][j], back)) < 1e-3f, $"frame {f}, joint {j}");
        }
    }

    // The arms in one's own view: against the eye, wherever that goes.
    [Fact]
    public void ATakeAgainstTheEyeHoldsWhatMovesAgainstIt()
    {
        var arms = Leg("arms");
        var eye = Matrix4x4.Identity;
        _draws = step =>
        {
            var (place, skin, _) = Walk(arms, 0);
            eye = Matrix4x4.CreateFromYawPitchRoll(step * 0.05f, 0.3f, 0f) * Matrix4x4.CreateTranslation(step, 0f, 0f);
            using (Shapes3D.Owner(Owner)) Shapes3D.SkinnedMesh(arms, null, place * eye, skin);
        };
        Film(Stage(new Moment("aim") { Play = () => { }, Owner = () => Owner, Carrier = () => eye, Motion = true, Views = Near, Seconds = 0.2f }));
        var clip = AnimFile.Load(Path.Combine(_folder, "aim-arms.anim"));
        Assert.False(clip.Travels);
        var (first, last) = (Played(arms, clip, 0f), Played(arms, clip, clip.EndFrame));
        for (var j = 0; j < 3; j++) Assert.InRange(Vector3.Distance(first[j], last[j]), 0f, 2e-3f);

        _draws = null;
        Assert.Contains("aim: its owner was not drawn from near", Assert.Single(Film(Stage(new Moment("aim") { Play = () => { }, Owner = () => Owner, Motion = true, Views = Near, Seconds = 0.2f })).Notes));
        Assert.Throws<InvalidDataException>(() => Film(Stage(new Moment("whose") { Play = () => { }, Motion = true, Views = Near })));
    }

    private JsonNode Facts() => JsonNode.Parse(File.ReadAllText(Path.Combine(_folder, "facts.json")))!;

    private static MomentView[] Near => [new("near", () => { })];

    [Fact]
    public void AMomentIsPicturedWithAndWithoutItsEffects_AndWithItsOwnerPainted()
    {
        var burst = Burst("burst", 20, 0.2f);
        var run = Film(Stage(new Moment("landing") { SetUp = () => _said.Add("set up"), Play = () => { _said.Add("play"); _world.Play(burst, Vector3.Zero); }, Views = Near, Owner = () => Owner, Seconds = 0.5f, Pictures = [0.1f, 0.4f] }));

        Assert.Equal(["reset", "set up", "play"], _said);
        Assert.Equal(["facts.json", "landing-near-0100-bare.png", "landing-near-0100-owner.png", "landing-near-0100.png", "landing-near-0400-bare.png", "landing-near-0400-owner.png", "landing-near-0400.png", "landing-near-before.png"],
            Directory.GetFiles(_folder).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal));
        Assert.Empty(run.Notes);
        var facts = Facts();
        Assert.Equal("a field", (string)facts["place"]!);
        var moment = facts["moments"]!["landing"]!;
        Assert.Equal((20, false, 0), ((int)moment["peak"]!, (bool)moment["loops"]!, (int)moment["dropped"]!));
        Assert.Equal((1, 20), ((int)moment["effects"]!["burst"]!["plays"]!, (int)moment["effects"]!["burst"]!["peak"]!));
        Assert.InRange((float)moment["gone"]!, 0.17f, 0.21f);
        var view = moment["views"]!["near"]!;
        // 20 of 900 pixels, as many as the owner has; half of the owner beneath them, for as long as they live.
        Assert.Equal(20 / 900f, (float)view["largest"]!, 1e-5f);
        Assert.Equal(1f, (float)view["times_owner"]!, 0.001f);
        Assert.Equal(1f, (float)view["white"]!, 0.001f);
        Assert.InRange((float)view["stands"]!, 0.17f, 0.22f);
        Assert.InRange((float)view["hides"]!, 0.17f, 0.22f);
        Assert.InRange((float)view["seen_until"]!, 0.17f, 0.21f);
        Assert.Equal([20 / 900f, 0f], view["pictures"]!.AsArray().Select(p => (float)p!["seen"]!), (a, b) => MathF.Abs(a - b) < 1e-5f);
        // The steps between the pictures too.
        var course = view["course"]!.AsArray();
        Assert.InRange(course.Count, 18, 22);
        Assert.Equal((20 / 900f, 0f), ((float)course[1]![1]!, (float)course[^1]![1]!), (a, b) => MathF.Abs(a.Item1 - b.Item1) + MathF.Abs(a.Item2 - b.Item2) < 1e-5f);
        Assert.Equal("0,0,10,2", string.Join(',', view["pictures"]![0]!["box"]!.AsArray().Select(v => (int)v!)));
    }

    // One sharp sound in the step before a known picture, once with the times from Play and once from a cue; the device goes on asking.
    [Fact]
    public void TheSoundLiesWhereItsPictureIs()
    {
        const int Rate = SoftwareMixer.SampleRate;
        var mixer = new SoftwareMixer();
        var click = mixer.CreateSound(System.Runtime.InteropServices.MemoryMarshal.AsBytes<short>(Enumerable.Repeat((short)16000, 200).ToArray()), Rate, 1, 16);
        var device = new float[882];
        var (now, struck) = (1000, -1);       // past it while the game warms up
        Moment Struck(string name, Func<bool>? cue) => new(name) { SetUp = () => (now, struck) = (0, -1), Settle = 0f, Play = () => now = 0, Views = Near, Cue = cue, Seconds = 0.9f, Pictures = [0.2f, 0.5f] };
        var stage = Stage(Struck("play", null), Struck("cue", () => now >= 12));
        var game = new MomentStage
        {
            Ready = stage.Ready, Moments = stage.Moments, Worlds = stage.Worlds, Reset = stage.Reset,
            Step = seconds =>
            {
                mixer.Mix(device);
                Assert.All(device, v => Assert.Equal(0f, v));
                // The picture after 30 steps is the first that shows it.
                if (seconds > 0f && ++now == 30) { struck = now; mixer.Play(click, 1f, 1f, false); }
            },
        };
        using (_sound = new FilmSound(mixer)) Film(game);
        _sound = null;
        Assert.Equal(30, struck);

        foreach (var (name, first) in new[] { ("play", 0f), ("cue", -0.2f) })
        {
            var sound = Facts()["moments"]![name]!["sound"]!;
            Assert.Equal((name + ".wav", first), ((string)sound["file"]!, (float)sound["first"]!));
            var wav = File.ReadAllBytes(Path.Combine(_folder, name + ".wav"));
            Assert.Equal((2, Rate, wav.Length - 44), (BitConverter.ToInt16(wav, 22), BitConverter.ToInt32(wav, 24), BitConverter.ToInt32(wav, 40)));
            var frames = (wav.Length - 44) / 4;
            Assert.Equal(0, frames % (Rate / 60));
            Assert.Equal(frames / (float)Rate, (float)sound["seconds"]!, 1e-3f);
            var heard = Enumerable.Range(0, frames).First(i => Math.Abs((int)BitConverter.ToInt16(wav, 44 + i * 4)) > 1000);
            // Seen after 30 steps, 0.5 s from Play: heard there, to less than a step.
            var seen = 0.5f + first;
            Assert.InRange(heard / (float)Rate, seen - first - 0.001f, seen - first + MomentFilm.Step);
        }
        // The device's again.
        mixer.Play(click, 1f, 1f, false);
        mixer.Mix(device);
        Assert.Contains(device, v => v != 0f);
    }

    // Longer than any buffer, in steps that are no whole number of samples.
    [Fact]
    public void ALongFilmsSoundIsAsLongAsTheFilm()
    {
        Directory.CreateDirectory(_folder);
        var path = Path.Combine(_folder, "long.wav");
        using (var sound = new FilmSound(new SoftwareMixer()))
        {
            sound.Open(path);
            for (var i = 0; i < 2500; i++) sound.Step(0.016);
            Assert.Equal(40, sound.Seconds, 5);
        }
        Assert.Equal(44 + 40 * SoftwareMixer.SampleRate * 4, new FileInfo(path).Length);
    }

    // What code draws has no particles to count: only the pictures know it.
    [Fact]
    public void AnEffectDrawnByCodeIsSeenInThePictures()
    {
        Film(Stage(new Moment("ring") { Play = () => _clock = 0f, Views = Near, Seconds = 0.3f }));
        var moment = Facts()["moments"]!["ring"]!;
        Assert.Equal((0, 0f), ((int)moment["peak"]!, (float)moment["gone"]!));
        Assert.Equal(4 / 30f, (float)moment["views"]!["near"]!["largest"]!, 1e-4f);
        Assert.InRange((float)moment["views"]!["near"]!["stands"]!, 0.06f, 0.1f);
        Assert.Null(moment["views"]!["near"]!["owner"]);
    }

    [Fact]
    public void TheSameMomentGivesTheSameFacts_ChosenByNameOrItsBeginning()
    {
        Moment[] moments = [.. new[] { "hit_near", "hit_far", "goal" }.Select(n => new Moment(n) { Parts = [new(Burst(n, 30, 0.1f), Matrix4x4.Identity)], Views = Near })];
        Film(Stage(moments), only: ["hit_*"]);
        var first = File.ReadAllText(Path.Combine(_folder, "facts.json"));
        Assert.Equal(["hit_near", "hit_far"], Facts()["moments"]!.AsObject().Select(m => m.Key));
        Film(Stage(moments), only: ["hit_*"]);
        Assert.Equal(first, File.ReadAllText(Path.Combine(_folder, "facts.json")));
        Assert.Contains("hit_near, hit_far, goal", Assert.Throws<InvalidDataException>(() => Film(Stage(moments), only: ["gaol"])).Message);
    }

    // Parts come late, move, burst again and again and are stopped; the moment is over when nothing of them lives.
    [Fact]
    public void PartsPlayByThemselves()
    {
        var burst = Burst("burst", 10, 0.1f);
        Film(Stage(new Moment("three") { Views = Near, Pictures = [0.05f, 0.35f, 1.4f], Seconds = 2f, Parts =
        [
            new(burst, Matrix4x4.Identity) { Velocity = Vector3.UnitX },
            new(burst, Matrix4x4.Identity) { After = 0.3f },
            new(Burst("held", 10, 0.1f), Matrix4x4.Identity) { Every = 0.05f, For = 0.2f },
        ] }), fast: true);
        var moment = Facts()["moments"]!["three"]!;
        Assert.Equal((2, 1), ((int)moment["effects"]!["burst"]!["plays"]!, (int)moment["effects"]!["held"]!["plays"]!));
        Assert.InRange((int)moment["effects"]!["held"]!["peak"]!, 20, 30);
        Assert.InRange((float)moment["gone"]!, 0.37f, 0.42f);
        Assert.Equal([0.05f, 0.35f], moment["views"]!["near"]!["pictures"]!.AsArray().Select(p => (float)p!["at"]!));      // the third would be empty
    }

    [Fact]
    public void TimesCountFromTheCue_AndOneThatNeverComesIsSaid()
    {
        var burst = Burst("late", 10, 0.1f);
        var thrown = false;
        var run = Film(Stage(
            new Moment("thrown") { During = t => { if (!thrown && t > 0.5f) { thrown = true; _world.Play(burst, Vector3.Zero); } }, Cue = () => _world.ParticleCount > 0, Views = Near, Pictures = [0f], Seconds = 0.2f },
            new Moment("never") { Play = () => { }, Cue = () => false, Wait = 0.2f, Views = Near }));
        var moment = Facts()["moments"]!["thrown"]!;
        Assert.InRange((float)moment["gone"]!, 0.07f, 0.12f);
        Assert.Equal(10 / 900f, (float)moment["views"]!["near"]!["pictures"]![0]!["seen"]!, 1e-5f);
        Assert.Equal(["never: its cue never came in 0.2 s"], run.Notes);
        Assert.False((bool)Facts()["moments"]!["never"]!["came"]!);
    }

    [Fact]
    public void NumbersWorthNothingAreSaid()
    {
        _restless = true;
        var run = Film(Stage(new Moment("still") { Play = () => { }, Views = Near, Seconds = 0.1f }));
        Assert.Contains(run.Notes, n => n.Contains("changes before anything plays"));
        _restless = false;
        run = Film(Stage(new Moment("still") { Play = () => { }, Views = Near, Owner = () => Owner + 1, Seconds = 0.1f }));
        Assert.Equal(["still, near: nothing of it is seen", "still, near: its owner is not in the picture"], run.Notes);
        Assert.Throws<InvalidDataException>(() => Film(Stage(new Moment("a b") { Play = () => { }, Views = Near })));
        Assert.Throws<InvalidDataException>(() => Film(Stage(new Moment("blind") { Play = () => { } })));
    }
}
