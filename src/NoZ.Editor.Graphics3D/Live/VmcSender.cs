//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A test VMC sender (docs/LiveCapture.md "Trying it without a camera"): one of our clips
//  played out as a tracker with a T-pose-rest humanoid avatar would send it, so the whole path
//  (socket, OSC, frames, map, retarget, pose, Record) runs without a camera.
//
//    bones     each humanoid bone a joint of ours takes (LiveRetarget's map, the same names) is
//              sent with its turn from our rest in model space as its world rotation, D = W(t) *
//              W_rest^-1 (a T-pose avatar's rest rotations are identity), made local to the
//              humanoid parent sent before it; positions are our rest offsets from that parent
//              (the avatar's bones are ours, in a T-pose of identity rotations), the hips' its
//              place in the clip.
//    root      at the origin, unturned.
//    space     written as Unity's (LiveConventions with LeftHanded: x negated on positions,
//              y and z on rotations), the way a real sender is believed to.
//    packets   a bundle a frame: Root/Pos, every Bone/Pos, /VMC/Ext/T (seconds), /VMC/Ext/OK.
//    lead      it starts with `lead` seconds of the rest pose, so a receiver that takes its first
//              frame as the hips' reference gets the rest (the round trip is then exact).
//
//  The receiver retargeting this back onto the same character gives the clip's pose on every
//  joint the stream names (LiveCaptureTests.RoundTrip); joints it doesn't (ears, props) stay at
//  rest under their parents.
//

using System.Net;
using System.Net.Sockets;
using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed class VmcSender
{
    private readonly Rig _rig;
    private readonly AnimSampler _sampler;
    private readonly int[] _joint;                              // humanoid bone -> our joint, -1
    private readonly int[] _sentParent;                         // humanoid bone -> nearest sent ancestor
    private readonly JointPose[] _restModel;
    private readonly JointPose[] _local;
    private readonly JointPose[] _model;
    private readonly Quaternion[] _d = new Quaternion[HumanoidNames.Count];
    private readonly LiveConventions _space = new() { LeftHanded = true };

    public AnimFile Anim { get; }
    public bool Loops { get; set; }

    public VmcSender(Rig rig, AnimFile anim)
    {
        _rig = rig;
        Anim = anim;
        Loops = anim.Loop == true;
        _sampler = new AnimSampler(rig, anim);
        _restModel = new JointPose[rig.JointCount];
        _local = new JointPose[rig.JointCount];
        _model = new JointPose[rig.JointCount];
        AnimSampler.ModelPoses(rig.Parents, rig.RestPose, _restModel);
        var map = new LiveRetarget(rig);
        _joint = new int[HumanoidNames.Count];
        Array.Fill(_joint, -1);
        for (var j = 0; j < rig.JointCount; j++)
            if (map.SourceOf(j) is var s && s >= 0) _joint[s] = j;
        var parents = HumanoidNames.Parents;
        _sentParent = new int[HumanoidNames.Count];
        for (var i = 0; i < HumanoidNames.Count; i++)
        {
            var p = parents[i];
            while (p >= 0 && _joint[p] < 0) p = parents[p];
            _sentParent[i] = p;
        }
    }

    // A clip of a mesh by name (the mesh's `clips`, resolved as the import does: a variant's or
    // kit's parent's clips too).
    public static VmcSender Load(string meshPath, string clip)
    {
        var mesh = MeshFile.LoadResolved(meshPath);
        var diagnostics = new List<MeshDiagnostic>();
        var rig = RigImporter.BuildRig(mesh, diagnostics);
        var reference = mesh.Clips.Find(c => string.Equals(c.Name, clip, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException($"{meshPath}: no clip `{clip}` (it has {string.Join(", ", mesh.Clips.Select(c => c.Name))})");
        return new VmcSender(rig, AnimFile.Load(mesh.ClipPath(reference)));
    }

    public float Duration => Anim.Duration;
    public int BonesSent => _joint.Count(j => j >= 0);

    // The clip's local pose at a time (seconds; wraps when it loops, else held at its end).
    public void Sample(float seconds, Span<JointPose> local)
    {
        var duration = Duration;
        var t = duration > 0 ? (Loops ? seconds % duration : Math.Clamp(seconds, 0f, duration)) : 0f;
        _sampler.Evaluate(t * Anim.Fps, Anim.Edits, local, Loops);
    }

    // What a tracker would send for a local pose of ours (the wire's values: Unity's space).
    public VmcFrame Frame(ReadOnlySpan<JointPose> local, double time = 0)
    {
        AnimSampler.ModelPoses(_rig.Parents, local, _model);
        var frame = new VmcFrame { Time = time, HasRoot = true, RootPosition = Vector3.Zero, RootRotation = Quaternion.Identity };
        for (var i = 0; i < HumanoidNames.Count; i++)
        {
            var j = _joint[i];
            var parent = _sentParent[i];
            if (j < 0)
            {
                _d[i] = parent >= 0 ? _d[parent] : Quaternion.Identity;
                continue;
            }
            _d[i] = Quaternion.Normalize(_model[j].Rotation * Quaternion.Conjugate(_restModel[j].Rotation));
            var parentD = parent >= 0 ? _d[parent] : Quaternion.Identity;
            var rotation = Quaternion.Normalize(Quaternion.Conjugate(parentD) * _d[i]);
            var position = parent >= 0
                ? _restModel[j].Translation - _restModel[_joint[parent]].Translation
                : _model[j].Translation;                        // the hips: where the clip has them
            frame.Positions[i] = _space.Position(position);
            frame.Rotations[i] = _space.Rotation(rotation);
            frame.Have |= 1UL << i;
        }
        return frame;
    }

    // The rest pose's frame (the lead).
    public VmcFrame RestFrame(double time = 0) => Frame(_rig.RestPose, time);

    public VmcFrame FrameAt(float seconds)
    {
        Sample(seconds, _local);
        return Frame(_local, seconds);
    }

    // A frame as one bundle (Root/Pos, Bone/Pos each, T, OK).
    public static byte[] Packet(VmcFrame frame, float senderTime)
    {
        var elements = new List<byte[]>(HumanoidNames.Count + 3);
        if (frame.HasRoot)
            elements.Add(Osc.Message("/VMC/Ext/Root/Pos", Args("root", frame.RootPosition, frame.RootRotation)));
        for (var i = 0; i < HumanoidNames.Count; i++)
            if (frame.Has(i))
                elements.Add(Osc.Message("/VMC/Ext/Bone/Pos", Args(HumanoidNames.Humanoid[i].Name, frame.Positions[i], frame.Rotations[i])));
        elements.Add(Osc.Message("/VMC/Ext/T", new OscArg(senderTime)));
        elements.Add(Osc.Message("/VMC/Ext/OK", new OscArg(1)));
        return Osc.Bundle(elements);
    }

    // The same frame as single-message packets (a sender that doesn't bundle).
    public static List<byte[]> Messages(VmcFrame frame, float senderTime)
    {
        var packets = new List<byte[]>();
        if (frame.HasRoot) packets.Add(Osc.Message("/VMC/Ext/Root/Pos", Args("root", frame.RootPosition, frame.RootRotation)));
        for (var i = 0; i < HumanoidNames.Count; i++)
            if (frame.Has(i))
                packets.Add(Osc.Message("/VMC/Ext/Bone/Pos", Args(HumanoidNames.Humanoid[i].Name, frame.Positions[i], frame.Rotations[i])));
        packets.Add(Osc.Message("/VMC/Ext/T", new OscArg(senderTime)));
        return packets;
    }

    private static OscArg[] Args(string name, Vector3 p, Quaternion q) =>
        [new(name), new(p.X), new(p.Y), new(p.Z), new(q.X), new(q.Y), new(q.Z), new(q.W)];

    // Sends to 127.0.0.1:port: `lead` seconds of rest, then the clip (looping when it loops)
    // until `seconds` have passed (0: the clip once, or forever when it loops and seconds < 0),
    // fps frames a second. Returns the frames sent.
    public int Run(int port, float fps, float seconds, float lead, CancellationToken cancel = default, Action<string>? log = null)
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        var to = new IPEndPoint(IPAddress.Loopback, port);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var total = seconds > 0 ? lead + seconds : seconds < 0 ? double.PositiveInfinity : lead + Duration;
        var step = 1.0 / Math.Max(1f, fps);
        var sent = 0;
        var next = 0.0;
        log?.Invoke($"vmc send: {BonesSent} bones to 127.0.0.1:{port} at {fps} fps, {lead:0.##} s of rest then `{Path.GetFileNameWithoutExtension(Anim.File)}` ({Duration:0.##} s{(Loops ? ", looping" : "")})");
        while (!cancel.IsCancellationRequested)
        {
            var now = clock.Elapsed.TotalSeconds;
            if (now > total) break;
            if (now < next)
            {
                Thread.Sleep(Math.Max(0, (int)((next - now) * 1000) - 1));
                continue;
            }
            var frame = now < lead ? RestFrame(now) : FrameAt((float)(now - lead));
            socket.SendTo(Packet(frame, (float)now), to);
            sent++;
            next += step;
            if (next < now - step) next = now;                  // fell behind: don't burst
        }
        log?.Invoke($"vmc send: {sent} frames in {clock.Elapsed.TotalSeconds:0.##} s");
        return sent;
    }
}
