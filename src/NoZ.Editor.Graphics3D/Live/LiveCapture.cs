//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The editor's live capture (docs/LiveCapture.md): one VMC receiver for the editor session,
//  off until an editor turns LIVE on (one at a time: the owner; turning it on in another editor
//  moves it there), the stream's conventions and the performer's calibration (both the
//  performer's, so they hold from character to character), and the test sender the `meshlive send`
//  verb runs in the editor itself.
//

using System.Globalization;
using System.Text.Json.Nodes;

namespace NoZ.Editor.Graphics3D;

public static class LiveCapture
{
    private static VmcReceiver? _receiver;
    private static Thread? _senderThread;
    private static CancellationTokenSource? _senderStop;

    public static VmcReceiver Receiver => _receiver ??= new VmcReceiver();
    public static LiveConventions Conventions { get; } = new();
    public static VmcFrame? Calibration { get; set; }
    // A take keeps the raw stream beside it (<take>.vmc).
    public static bool KeepRaw { get; set; } = true;
    public static int Port { get; set; } = VmcReceiver.DefaultPort;
    // The panel's countdowns (seconds; 0 = at once) and a take's length (0 = until Stop): the
    // performer's, kept for the session.
    public static float CalibrateIn { get; set; } = LiveCues.CalibrateDefault;
    public static float RecordIn { get; set; } = LiveCues.RecordDefault;
    public static float RecordFor { get; set; }
    public static LiveCues Cues { get; } = new();
    public static int Beeps { get; private set; }

    // ---- the performer's settings, kept across editor restarts ----
    //
    // In the project's per-user file (UserSettings: `.noz/project.cfg`, ignored by git), group
    // "live": the stream's conventions (handedness, rest, turn), Smooth, the port, the countdowns
    // and a take's length. Not the calibration: a T-pose frame belongs to a sitting, Calibrate
    // again. Read at start; written at exit and whenever the panel changes one (SettingsChanged).

    public const string SettingsGroup = "live";
    public static int SettingsSaves { get; private set; }

    private static bool _settingsRegistered;

    public static void RegisterSettings()
    {
        if (_settingsRegistered) return;
        _settingsRegistered = true;
        UserSettings.Register(LoadSettings, SaveSettings);
    }

    public static void LoadSettings(PropertySet props)
    {
        var c = Conventions;
        c.LeftHanded = props.GetString(SettingsGroup, "handed", c.LeftHanded ? "left" : "right") != "right";
        c.Rest = props.GetString(SettingsGroup, "rest", c.Rest == LiveRest.Stream ? "stream" : "tpose") == "stream" ? LiveRest.Stream : LiveRest.TPose;
        c.Turn = props.GetFloat(SettingsGroup, "turn", c.Turn);
        c.Smooth = props.GetBool(SettingsGroup, "smooth", c.Smooth);
        var port = props.GetInt(SettingsGroup, "port", Port);
        if (port is > 0 and < 65536) Port = port;
        CalibrateIn = Math.Clamp(props.GetFloat(SettingsGroup, "calibrate_in", CalibrateIn), 0, 60);
        RecordIn = Math.Clamp(props.GetFloat(SettingsGroup, "record_in", RecordIn), 0, 60);
        RecordFor = Math.Clamp(props.GetFloat(SettingsGroup, "record_for", RecordFor), 0, 3600);
    }

    public static void SaveSettings(PropertySet props)
    {
        var c = Conventions;
        props.SetString(SettingsGroup, "handed", c.LeftHanded ? "left" : "right");
        props.SetString(SettingsGroup, "rest", c.Rest == LiveRest.Stream ? "stream" : "tpose");
        props.SetFloat(SettingsGroup, "turn", c.Turn);
        props.SetBool(SettingsGroup, "smooth", c.Smooth);
        props.SetInt(SettingsGroup, "port", Port);
        props.SetFloat(SettingsGroup, "calibrate_in", CalibrateIn);
        props.SetFloat(SettingsGroup, "record_in", RecordIn);
        props.SetFloat(SettingsGroup, "record_for", RecordFor);
    }

    // The stream switches back to what is assumed (a VRM avatar seen by a left-handed sender, a
    // T-pose rest, no turn).
    public static void ResetConventions()
    {
        var defaults = new LiveConventions();
        Conventions.LeftHanded = defaults.LeftHanded;
        Conventions.Rest = defaults.Rest;
        Conventions.Turn = defaults.Turn;
    }

    // A setting changed in the panel or by a verb: written now (a crash keeps it).
    public static void SettingsChanged()
    {
        if (string.IsNullOrEmpty(Project.Path)) return;
        try
        {
            UserSettings.Save();
            SettingsSaves++;
        }
        catch (Exception e) { Log.Warning("live: settings not saved: " + e.Message); }
    }

    // ---- replay ----

    private static Thread? _replayThread;
    private static CancellationTokenSource? _replayStop;
    public static VmcReplay? Replay { get; private set; }
    public static bool Replaying => _replayThread is { IsAlive: true };

    // A recorded stream played into the receiver (which must be on) on a thread of its own.
    public static void StartReplay(VmcReplay replay)
    {
        StopReplay();
        Replay = replay;
        var stop = _replayStop = new CancellationTokenSource();
        var receiver = Receiver;
        _replayThread = new Thread(() =>
        {
            try { replay.Run(receiver, stop.Token, Log.Info); }
            catch (Exception e) { Log.Error("vmc replay: " + e.Message); }
        }) { IsBackground = true, Name = "VMC replay" };
        _replayThread.Start();
    }

    public static void StopReplay()
    {
        _replayStop?.Cancel();
        _replayThread?.Join(2000);
        _replayThread = null;
        _replayStop = null;
    }

    // The cue sounds: a short tick each second of a countdown, a longer tone at zero and when a
    // take stops. Generated once (no asset); silent in a background or scripted editor, counted.
    private static nint _tick, _tone;

    public static void Beep(bool zero)
    {
        Beeps++;
        if (Application.Config.Background || EditorAutomation.IsAutomated) return;
        try
        {
            if (_tick == 0) _tick = Audio.Driver.CreateSound(Tone(1320f, 0.06f), 44100, 1, 16);
            if (_tone == 0) _tone = Audio.Driver.CreateSound(Tone(880f, 0.35f), 44100, 1, 16);
            Audio.Driver.Play(zero ? _tone : _tick, zero ? 0.6f : 0.4f, 1f, false);
        }
        catch (Exception e) { Log.Warning("live: no cue sound: " + e.Message); }
    }

    private static byte[] Tone(float hz, float seconds)
    {
        var count = (int)(44100 * seconds);
        var pcm = new byte[count * 2];
        for (var i = 0; i < count; i++)
        {
            var t = i / 44100f;
            var envelope = MathF.Min(1f, MathF.Min(t / 0.005f, (seconds - t) / 0.03f));
            var sample = (short)(MathF.Sin(MathF.Tau * hz * t) * envelope * 0.5f * short.MaxValue);
            pcm[i * 2] = (byte)sample;
            pcm[i * 2 + 1] = (byte)(sample >> 8);
        }
        return pcm;
    }
    public static object? Owner { get; private set; }
    public static string? OwnerName { get; private set; }
    public static string? Error { get; private set; }
    public static string? SenderText { get; private set; }
    public static bool Sending => _senderThread is { IsAlive: true };

    // The receiver on for an owner (the port as asked; the same port already listening is kept).
    public static bool Start(object owner, string ownerName, int port)
    {
        Error = null;
        if (!Receiver.Running || Receiver.Port != port)
        {
            if (!Receiver.Start(port))
            {
                Error = Receiver.Error;
                return false;
            }
            Log.Info($"live: listening for VMC on 127.0.0.1:{port}");
        }
        Port = port;
        Owner = owner;
        OwnerName = ownerName;
        return true;
    }

    public static void Stop(object owner)
    {
        if (!ReferenceEquals(Owner, owner)) return;
        Owner = null;
        OwnerName = null;
        StopReplay();
        Receiver.EndRecord();
        Receiver.Stop();
        Log.Info("live: stopped listening");
    }

    // ---- the test sender (in the editor: `meshlive send`) ----

    public static void Send(VmcSender sender, int port, float fps, float seconds, float lead)
    {
        StopSending();
        var stop = _senderStop = new CancellationTokenSource();
        SenderText = $"{Path.GetFileNameWithoutExtension(sender.Anim.File)} to 127.0.0.1:{port} at {fps:0.#} fps";
        _senderThread = new Thread(() =>
        {
            try { sender.Run(port, fps, seconds, lead, stop.Token, text => Log.Info(text)); }
            catch (Exception e) { Log.Warning($"vmc send: {e.Message}"); }
        }) { IsBackground = true, Name = "VMC test sender" };
        _senderThread.Start();
    }

    public static void StopSending()
    {
        _senderStop?.Cancel();
        _senderThread?.Join(1000);
        _senderThread = null;
        _senderStop = null;
    }

    // ---- reading ----

    // `30 fps, 20 ms ago, 46/52 bones` (bones mapped / in the frame; or why nothing comes).
    public static string Status(LiveRetarget? retarget)
    {
        var r = Receiver;
        if (!r.Running) return Error != null ? "off: " + Error : "off";
        var frame = r.Latest(out _);
        if (frame == null) return string.Create(CultureInfo.InvariantCulture, $"waiting for a sender on 127.0.0.1:{r.Port}{(r.Packets > 0 ? $" ({r.Packets} packets, no pose yet)" : "")}");
        var age = r.LastFrameAge;
        var text = string.Create(CultureInfo.InvariantCulture, $"{r.FramesPerSecond} fps, {(age < 10 ? $"{age * 1000:0} ms" : $"{age:0} s")} ago");
        if (retarget != null) text += string.Create(CultureInfo.InvariantCulture, $", {retarget.MappedIn(frame)}/{frame.BoneCount} bones");
        if (r.ParseErrors > 0) text += string.Create(CultureInfo.InvariantCulture, $", {r.ParseErrors} bad");
        return text;
    }

    // The stream's names nothing takes: humanoid bones the character has no joint for, and names
    // that aren't humanoid bones at all.
    public static List<string> Unmapped(LiveRetarget? retarget)
    {
        var names = new List<string>();
        if (Receiver.Latest(out _) is { } frame && retarget != null) names.AddRange(retarget.Unmapped(frame));
        names.AddRange(Receiver.UnknownBones);
        return names;
    }

    public static JsonObject State(LiveRetarget? retarget)
    {
        var r = Receiver;
        var frame = r.Latest(out var serial);
        var c = Conventions;
        return new JsonObject
        {
            ["on"] = r.Running,
            ["port"] = r.Running ? r.Port : Port,
            ["owner"] = OwnerName,
            ["error"] = Error,
            ["status"] = Status(retarget),
            ["sender"] = r.Sender,
            ["packets"] = r.Packets,
            ["frames"] = r.Frames,
            ["serial"] = serial,
            ["fps"] = r.FramesPerSecond,
            ["lastFrameAgeMs"] = double.IsFinite(r.LastFrameAge) ? Math.Round(r.LastFrameAge * 1000) : null,
            ["parseErrors"] = r.ParseErrors,
            ["bonesSeen"] = r.BonesSeen.Length,
            ["bonesInFrame"] = frame?.BoneCount ?? 0,
            ["mappedJoints"] = retarget?.Mapped ?? 0,
            ["mappedInFrame"] = frame != null && retarget != null ? retarget.MappedIn(frame) : 0,
            ["unmapped"] = new JsonArray([.. Unmapped(retarget).Select(n => (JsonNode)JsonValue.Create(n))]),
            ["handed"] = c.LeftHanded ? "left" : "right",
            ["rest"] = c.Rest == LiveRest.TPose ? "tpose" : "stream",
            ["turn"] = c.Turn,
            ["smooth"] = c.Smooth,
            ["calibrated"] = Calibration != null,
            ["hipsUnit"] = retarget != null ? Math.Round(retarget.Unit, 4) : null,
            ["recording"] = r.Recording,
            ["recordedFrames"] = r.RecordedCount,
            ["settingsSaves"] = SettingsSaves,
            ["replay"] = Replay is { } replay ? new JsonObject
            {
                ["file"] = replay.Path,
                ["playing"] = Replaying,
                ["speed"] = replay.Speed,
                ["loop"] = replay.Loop,
                ["held"] = replay.Held >= 0 ? replay.Held : null,
                ["frames"] = replay.Frames.Count,
                ["sent"] = replay.Sent,
                ["atS"] = Math.Round(replay.Position, 3),
                ["seconds"] = Math.Round(replay.Duration, 3),
            } : null,
            ["raw"] = KeepRaw,
            ["log"] = r.LogPath,
            ["sending"] = Sending ? SenderText : null,
        };
    }
}
