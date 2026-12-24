//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A recorded raw stream (a `.vmc` log: a take's, or `meshlive log`'s) played back into the
//  editor's receiver as if the tracker were running (docs/LiveCapture.md "Studying a
//  session"): straight into the receiver (no socket: nothing else can take the port, and nothing
//  is lost), each packet at its own time from the log scaled by the speed, stamped with the
//  receiver's clock, so status, the live pose, recording and the overlay all see a stream.
//
//    packets   a log has a line a message; the lines of one arrival time were one packet, and a
//              packet of several messages is taken as a bundle (its frame committed at its end)
//    frames    the log read once into frames (a scratch receiver), for holding one: `--speed 0`
//              or `replay step <n>` keeps frame n the latest, given again 30 times a second
//    range     --from / --for in seconds of the log (from its first message); --loop starts again
//

using System.Globalization;

namespace NoZ.Editor.Graphics3D;

public sealed class VmcReplay
{
    public sealed record Packet(double Time, OscMessage[] Messages);

    public string Path { get; }
    public List<Packet> Packets { get; } = [];
    public List<VmcFrame> Frames { get; } = [];
    public int BadLines { get; }
    public double Start => Packets.Count > 0 ? Packets[0].Time : 0;
    public double Duration => Packets.Count > 0 ? Packets[^1].Time - Packets[0].Time : 0;

    // Settings (the thread reads them: set before Run, or Hold while it runs).
    public float Speed { get; set; } = 1f;
    public bool Loop { get; set; }
    public double From { get; set; }
    public double For { get; set; } = double.PositiveInfinity;
    public int Held { get; private set; } = -1;
    public int Sent { get; private set; }
    public double Position { get; private set; }               // seconds of the log played to

    private VmcReplay(string path, string text)
    {
        Path = path;
        var bad = 0;
        var group = new List<OscMessage>();
        var groupTime = double.NaN;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0 || line[0] == '#') continue;
            if (VmcLog.ParseLine(line) is not { } parsed) { bad++; continue; }
            if (group.Count > 0 && parsed.Time != groupTime)
            {
                Packets.Add(new Packet(groupTime, [.. group]));
                group.Clear();
            }
            groupTime = parsed.Time;
            group.Add(parsed.Message);
        }
        if (group.Count > 0) Packets.Add(new Packet(groupTime, [.. group]));
        BadLines = bad;
        using var scratch = new VmcReceiver();
        scratch.BeginRecord(raw: false);
        foreach (var packet in Packets) scratch.FeedPacket(packet.Messages, packet.Time, packet.Messages.Length > 1);
        if (Packets.Count > 0) scratch.Flush(Packets[^1].Time);
        Frames.AddRange(scratch.EndRecord()?.Frames ?? []);
    }

    public static VmcReplay Load(string path) => new(path, File.ReadAllText(path));
    public static VmcReplay FromText(string text, string path = "") => new(path, text);

    // The frames of a log as a receiver makes them (times: the log's).
    public static List<VmcFrame> ReadFrames(string path) => Load(path).Frames;

    // Hold frame n (clamped; -1: play again).
    public void Hold(int frame) => Held = frame < 0 || Frames.Count == 0 ? -1 : Math.Clamp(frame, 0, Frames.Count - 1);

    // Plays into the receiver until the range ends (or forever with Loop / a held frame).
    public void Run(VmcReceiver receiver, CancellationToken cancel, Action<string>? log = null)
    {
        var from = Start + Math.Max(0, From);
        var until = double.IsFinite(For) ? from + For : double.PositiveInfinity;
        log?.Invoke(string.Create(CultureInfo.InvariantCulture,
            $"vmc replay: {System.IO.Path.GetFileName(Path)}: {Packets.Count} packets, {Frames.Count} frames, {Duration:0.##} s, from {From:0.##} s at x{Speed:0.##}{(Loop ? ", looping" : "")}"));
        if (Speed <= 0 && Held < 0) Hold(FrameAt(from));
        while (!cancel.IsCancellationRequested)
        {
            var k = Packets.FindIndex(p => p.Time >= from);
            if (k < 0) break;
            // The log's clock, advanced by the speed (changed while playing, it goes on from there).
            var logNow = from;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var last = 0.0;
            while (!cancel.IsCancellationRequested && k < Packets.Count && Packets[k].Time <= until)
            {
                if (Held >= 0)
                {
                    // 30 times a second.
                    if (clock.Elapsed.TotalSeconds - last < 1.0 / 30)
                    {
                        Thread.Sleep(2);
                        continue;
                    }
                    receiver.Inject(Frames[Held], receiver.Now, "replay");
                    Position = Frames[Held].Time - Start;
                    logNow = Frames[Held].Time;
                    k = Packets.FindIndex(p => p.Time > logNow);
                    if (k < 0) k = Packets.Count - 1;
                    // On a fixed schedule: 30 a second on average whatever a sleep takes.
                    last = Math.Max(last + 1.0 / 30, clock.Elapsed.TotalSeconds - 0.1);
                    continue;
                }
                var now = clock.Elapsed.TotalSeconds;
                logNow += Math.Max(0, now - last) * Math.Max(0f, Speed);
                last = now;
                while (k < Packets.Count && Packets[k].Time <= logNow && Packets[k].Time <= until)
                {
                    var packet = Packets[k];
                    receiver.FeedPacket(packet.Messages, receiver.Now, packet.Messages.Length > 1, "replay");
                    Sent++;
                    Position = packet.Time - Start;
                    k++;
                }
                Thread.Sleep(2);
            }
            if (!Loop || cancel.IsCancellationRequested) break;
            from = Start + Math.Max(0, From);
        }
        receiver.Flush(receiver.Now);
        log?.Invoke($"vmc replay: {Sent} packets sent");
    }

    // The frame received at (or just after) a log time.
    public int FrameAt(double time)
    {
        for (var i = 0; i < Frames.Count; i++)
            if (Frames[i].Time >= time) return i;
        return Frames.Count - 1;
    }
}
