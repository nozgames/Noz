//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A VMC protocol receiver (docs/LiveCapture.md): a UDP socket on 127.0.0.1 (loopback only:
//  binding it raises no firewall prompt), read on a thread of its own so the arrival times are the
//  packets' and not the editor's frames (the editor slows down when idle). A plain socket rather
//  than the engine's UdpTransport: that one is polled from the game loop and frames its own
//  packets; a VMC sender's datagrams are bare OSC.
//
//    frames   the messages build up one pose (the root, then each bone as received, its last
//             values kept); a frame is committed at the end of a bundle that brought any, at
//             `/VMC/Ext/OK` or `/VMC/Ext/T`, or when a bone comes again before either (a sender
//             of single-message packets). The latest frame is what the live pose shows; while
//             recording, every frame is kept with its arrival time; the last RingSize are kept
//             in a ring whatever (Recent).
//    values   kept as received (the sender's space, Unity's convention or not): the retarget
//             (LiveRetarget) converts them, so a different rule can be tried on a log later.
//    log      every message as text with its arrival time (VmcLog), to a file for a while
//             (`meshlive log`) and beside a take (`<take>.vmc`): what a tracker really sends.
//
//  Nothing here throws on a bad packet: it is counted (ParseErrors) and skipped.
//

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Numerics;
using System.Text;

namespace NoZ.Editor.Graphics3D;

// One pose of the stream, as received: per humanoid bone (HumanoidNames.Humanoid) its local
// position and rotation, the root's, the arrival time (the receiver's clock, seconds).
public sealed class VmcFrame
{
    public double Time;
    public float SenderTime = float.NaN;
    public bool HasRoot;
    public Vector3 RootPosition;
    public Quaternion RootRotation = Quaternion.Identity;
    public ulong Have;                                           // bit i: humanoid bone i received
    public readonly Vector3[] Positions = new Vector3[HumanoidNames.Count];
    public readonly Quaternion[] Rotations = new Quaternion[HumanoidNames.Count];

    public bool Has(int bone) => (Have & (1UL << bone)) != 0;
    public int BoneCount => BitOperations.PopCount(Have);

    public VmcFrame Clone()
    {
        var copy = new VmcFrame { Time = Time, SenderTime = SenderTime, HasRoot = HasRoot, RootPosition = RootPosition, RootRotation = RootRotation, Have = Have };
        Positions.CopyTo(copy.Positions, 0);
        Rotations.CopyTo(copy.Rotations, 0);
        return copy;
    }
}

public sealed class VmcReceiver : IDisposable
{
    public const int DefaultPort = 39539;
    public const int MaxRecordedFrames = 30 * 60 * 20;          // 20 minutes at 30 a second
    public const int RingSize = 256;                            // the last frames, recording or not

    private readonly object _lock = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private Socket? _socket;
    private Thread? _thread;
    private volatile bool _running;

    private readonly VmcFrame _building = new();
    private bool _dirty;
    private VmcFrame? _latest;
    private readonly VmcFrame?[] _ring = new VmcFrame?[RingSize];
    private long _ringCount;
    private int _serial;
    private readonly Queue<double> _recent = new();
    private readonly HashSet<string> _bonesSeen = new(StringComparer.Ordinal);
    private readonly HashSet<string> _unknown = new(StringComparer.Ordinal);
    private List<VmcFrame>? _recorded;
    private StringBuilder? _recordedLog;
    private StreamWriter? _log;
    private double _logUntil = double.PositiveInfinity;
    private string? _logPath;

    public int Port { get; private set; }
    public bool Running => _running;
    public string? Error { get; private set; }
    public long Packets { get; private set; }
    public long Messages { get; private set; }
    public long Frames { get; private set; }
    public long ParseErrors { get; private set; }
    public string? Sender { get; private set; }
    public double Now => _clock.Elapsed.TotalSeconds;
    public bool Recording { get { lock (_lock) return _recorded != null; } }
    // The frames the take being recorded holds so far (0: not recording).
    public int RecordedCount { get { lock (_lock) return _recorded?.Count ?? 0; } }
    public string? LogPath { get { lock (_lock) return _logPath; } }

    // Frames committed in the last second.
    public int FramesPerSecond
    {
        get
        {
            lock (_lock)
            {
                Trim(Now);
                return _recent.Count;
            }
        }
    }

    // Seconds since the last frame (infinity: none yet).
    public double LastFrameAge
    {
        get { lock (_lock) return _latest == null ? double.PositiveInfinity : Now - _latest.Time; }
    }

    // The latest frame and its serial (bumped by every frame): null before the first.
    public VmcFrame? Latest(out int serial)
    {
        lock (_lock)
        {
            serial = _serial;
            return _latest;
        }
    }

    // The frames of the last `seconds` (at most RingSize), oldest first.
    public List<VmcFrame> Recent(double seconds = double.PositiveInfinity)
    {
        lock (_lock)
        {
            var frames = new List<VmcFrame>();
            var from = Math.Max(0, _ringCount - RingSize);
            var now = Now;
            for (var k = from; k < _ringCount; k++)
                if (_ring[k % RingSize] is { } f && now - f.Time <= seconds) frames.Add(f);
            return frames;
        }
    }

    public string[] BonesSeen { get { lock (_lock) return [.. _bonesSeen.Order(StringComparer.Ordinal)]; } }
    public string[] UnknownBones { get { lock (_lock) return [.. _unknown.Order(StringComparer.Ordinal)]; } }

    // ---- the socket ----

    // Listens on 127.0.0.1:port; false (Error says why) when the port can't be had.
    public bool Start(int port = DefaultPort)
    {
        Stop();
        Error = null;
        try
        {
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.ReceiveTimeout = 200;
            socket.ReceiveBufferSize = 1 << 20;
            socket.Bind(new IPEndPoint(IPAddress.Loopback, port));
            _socket = socket;
        }
        catch (SocketException e)
        {
            Error = $"port {port}: {e.Message}";
            return false;
        }
        Port = port;
        _running = true;
        _thread = new Thread(Run) { IsBackground = true, Name = "VMC receiver" };
        _thread.Start();
        return true;
    }

    public void Stop()
    {
        _running = false;
        _socket?.Dispose();
        _thread?.Join(1000);
        _socket = null;
        _thread = null;
    }

    public void Dispose()
    {
        Stop();
        StopLog();
    }

    private void Run()
    {
        var buffer = new byte[65536];
        EndPoint from = new IPEndPoint(IPAddress.Any, 0);
        while (_running)
        {
            int length;
            try { length = _socket!.ReceiveFrom(buffer, ref from); }
            catch (SocketException) { continue; }                   // the timeout, or a reset
            catch (ObjectDisposedException) { break; }
            Feed(buffer.AsSpan(0, length), Now, from.ToString());
        }
    }

    // ---- packets ----

    // One datagram (the socket's thread, or a test): its messages applied in order.
    public void Feed(ReadOnlySpan<byte> packet, double time, string? from = null)
    {
        var messages = Osc.Parse(packet, out var errors, out var bundle);
        lock (_lock)
        {
            Packets++;
            ParseErrors += errors;
            if (from != null) Sender = from;
            foreach (var message in messages) Apply(message, time);
            if (bundle && _dirty) Commit(time);
        }
    }

    // A packet's messages already parsed (a log read again: the lines of one arrival time are one
    // packet; a bundle commits its frame at its end, as Feed's).
    public void FeedPacket(IReadOnlyList<OscMessage> messages, double time, bool bundle, string? from = null)
    {
        lock (_lock)
        {
            Packets++;
            if (from != null) Sender = from;
            foreach (var message in messages) Apply(message, time);
            if (bundle && _dirty) Commit(time);
        }
    }

    // A whole frame as the latest, at `time` (a replay holding one frame): committed as received.
    public void Inject(VmcFrame frame, double time, string? from = null)
    {
        lock (_lock)
        {
            if (from != null) Sender = from;
            for (var i = 0; i < HumanoidNames.Count; i++)
                if (frame.Has(i)) _bonesSeen.Add(HumanoidNames.Humanoid[i].Name);
            _building.HasRoot = frame.HasRoot;
            _building.RootPosition = frame.RootPosition;
            _building.RootRotation = frame.RootRotation;
            _building.SenderTime = frame.SenderTime;
            _building.Have = frame.Have;
            frame.Positions.CopyTo(_building.Positions, 0);
            frame.Rotations.CopyTo(_building.Rotations, 0);
            Commit(time);
        }
    }

    // One message, as from a packet or a log being read again.
    public void FeedMessage(OscMessage message, double time)
    {
        lock (_lock) Apply(message, time);
    }

    // The frame built so far, committed (a log read again ends with it).
    public void Flush(double time)
    {
        lock (_lock)
            if (_dirty) Commit(time);
    }

    private void Apply(OscMessage message, double time)
    {
        Messages++;
        LogLine(time, message.ToString());
        switch (message.Address)
        {
            case "/VMC/Ext/Root/Pos":
                if (!Read(message, out var rp, out var rq)) { ParseErrors++; return; }
                _building.HasRoot = true;
                _building.RootPosition = rp;
                _building.RootRotation = rq;
                _dirty = true;
                return;
            case "/VMC/Ext/Bone/Pos":
            {
                var name = message.StringAt(0);
                if (name == null || !Read(message, out var p, out var q)) { ParseErrors++; return; }
                _bonesSeen.Add(name);
                var bone = HumanoidNames.IndexOf(name);
                if (bone < 0)
                {
                    _unknown.Add(name);
                    return;
                }
                if (_dirty && (_seenSinceCommit & (1UL << bone)) != 0) Commit(time);
                _building.Positions[bone] = p;
                _building.Rotations[bone] = q;
                _building.Have |= 1UL << bone;
                _seenSinceCommit |= 1UL << bone;
                _dirty = true;
                return;
            }
            case "/VMC/Ext/T":
                if (message.TryFloat(0, out var t)) _building.SenderTime = t;
                if (_dirty) Commit(time);
                return;
            case "/VMC/Ext/OK":
                if (_dirty) Commit(time);
                return;
        }
    }

    private ulong _seenSinceCommit;

    private static bool Read(OscMessage message, out Vector3 position, out Quaternion rotation)
    {
        position = default;
        rotation = Quaternion.Identity;
        Span<float> v = stackalloc float[7];
        for (var k = 0; k < 7; k++)
            if (!message.TryFloat(1 + k, out v[k])) return false;
        position = new Vector3(v[0], v[1], v[2]);
        rotation = new Quaternion(v[3], v[4], v[5], v[6]);
        var length = rotation.Length();
        if (!(length > 1e-6f) || !float.IsFinite(length) || !float.IsFinite(position.X + position.Y + position.Z)) return false;
        rotation = Quaternion.Multiply(rotation, 1f / length);
        return true;
    }

    private void Commit(double time)
    {
        _building.Time = time;
        var frame = _building.Clone();
        _latest = frame;
        _serial++;
        Frames++;
        _dirty = false;
        _seenSinceCommit = 0;
        _ring[_ringCount++ % RingSize] = frame;
        _recent.Enqueue(time);
        Trim(time);
        if (_recorded != null && _recorded.Count < MaxRecordedFrames) _recorded.Add(frame);
    }

    private void Trim(double now)
    {
        while (_recent.Count > 0 && _recent.Peek() < now - 1.0) _recent.Dequeue();
    }

    // ---- recording ----

    // Every frame from now on is kept (and, raw, every message as text) until EndRecord.
    public void BeginRecord(bool raw)
    {
        lock (_lock)
        {
            _recorded = [];
            _recordedLog = raw ? new StringBuilder(VmcLog.Header(Port)) : null;
        }
    }

    // The frames since BeginRecord, and the messages as text when raw; null: not recording.
    public (List<VmcFrame> Frames, string? Raw)? EndRecord()
    {
        lock (_lock)
        {
            if (_recorded == null) return null;
            var result = (_recorded, _recordedLog?.ToString());
            _recorded = null;
            _recordedLog = null;
            return result;
        }
    }

    // ---- the log ----

    public void StartLog(string path, double seconds = double.PositiveInfinity)
    {
        StopLog();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        lock (_lock)
        {
            _log = new StreamWriter(path, false, new UTF8Encoding(false)) { NewLine = "\n" };
            _log.Write(VmcLog.Header(Port));
            _logUntil = seconds > 0 ? Now + seconds : double.PositiveInfinity;
            _logPath = path;
        }
    }

    public void StopLog()
    {
        lock (_lock)
        {
            _log?.Dispose();
            _log = null;
            _logPath = null;
        }
    }

    private void LogLine(double time, string text)
    {
        if (_log != null)
        {
            if (time > _logUntil)
            {
                _log.Dispose();
                _log = null;
                _logPath = null;
            }
            else _log.Write(VmcLog.Line(time, text));
        }
        _recordedLog?.Append(VmcLog.Line(time, text));
    }
}

// The text a log holds: a header, then a message a line, its arrival time (seconds) first and the
// message as OSC writes it (address, then each argument: strings quoted, numbers round-trip).
// Read again by Replay, so a recorded stream can be retargeted again with other rules.
public static class VmcLog
{
    public static string Header(int port) =>
        $"# VMC stream as received by the NoZ editor (docs/LiveCapture.md), port {port}, {DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ}\n" +
        "# <seconds since the receiver started> <address> <arguments>\n";

    public static string Line(double time, string message) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{time:0.000000} {message}\n");

    // The log's messages fed to a receiver in order (each at its time; the last frame flushed).
    // Lines it can't read are counted and skipped.
    public static int Replay(string text, VmcReceiver receiver)
    {
        var bad = 0;
        var last = 0.0;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0 || line[0] == '#') continue;
            if (ParseLine(line) is not { } parsed) { bad++; continue; }
            last = parsed.Time;
            receiver.FeedMessage(parsed.Message, parsed.Time);
        }
        receiver.Flush(last);
        return bad;
    }

    public static (double Time, OscMessage Message)? ParseLine(string line)
    {
        var words = new List<string>();
        var at = 0;
        while (at < line.Length)
        {
            while (at < line.Length && line[at] == ' ') at++;
            if (at >= line.Length) break;
            if (line[at] == '"')
            {
                var end = line.IndexOf('"', at + 1);
                if (end < 0) return null;
                words.Add(line[at..(end + 1)]);
                at = end + 1;
            }
            else
            {
                var end = line.IndexOf(' ', at);
                if (end < 0) end = line.Length;
                words.Add(line[at..end]);
                at = end;
            }
        }
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        if (words.Count < 2 || !double.TryParse(words[0], System.Globalization.NumberStyles.Float, ci, out var time) || !words[1].StartsWith('/')) return null;
        var args = new OscArg[words.Count - 2];
        for (var k = 2; k < words.Count; k++)
        {
            var w = words[k];
            if (w.StartsWith('"')) args[k - 2] = new OscArg(w[1..^1]);
            else if (int.TryParse(w, System.Globalization.NumberStyles.Integer, ci, out var i) && !w.Contains('.') && !w.Contains('E') && !w.Contains('e')) args[k - 2] = new OscArg(i);
            else if (float.TryParse(w, System.Globalization.NumberStyles.Float, ci, out var f)) args[k - 2] = new OscArg(f);
            else return null;
        }
        return (time, new OscMessage(words[1], args));
    }
}
