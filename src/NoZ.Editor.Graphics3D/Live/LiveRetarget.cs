//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A VMC frame onto a character's joints (docs/LiveCapture.md "The retarget"):
//
//    space     the stream's values are taken to be Unity's (left-handed, Y up, metres): with
//              LeftHanded a position (x, y, z) becomes (-x, y, z) and a rotation (x, y, z, w)
//              becomes (x, -y, -z, w); off, they are used as they come. Turn (degrees about Y)
//              turns the performer to face as the character does. All three are one switch each
//              (LiveConventions), unverified until a real tracker's log is read.
//    source    the stream's bones are local to their humanoid parents (HumanoidNames; one it
//              doesn't send is skipped up to the next), under the root (`/VMC/Ext/Root/Pos`):
//              composed into the performer's model space.
//    rest      what the performer's rest is: TPose takes every local rotation of the rest as
//              identity (a VRM avatar's T-pose); Stream takes the calibration frame (Calibrate:
//              the performer stands in a T-pose, that frame becomes the rest).
//    map       a joint takes the humanoid bone of the same canonical name (HumanoidNames); a
//              joint with none (the figure's ears, a prop's bones) keeps its rest under its parent.
//    bones     each mapped joint takes the source bone's turn from its rest in model space,
//              D = W(t) * W_rest^-1, onto its own rest: R(t) = D * R_rest (the offline tool's
//              `retarget=world`): a performer at rest gives the character its rest whatever
//              their poses (a T-pose performer, an A-pose character). Bone lengths never change.
//    hips      move as the source's from the reference (the calibration frame, else the first
//              frame since the stream started), scaled by the character's leg (hips above the
//              ankles at rest) over the performer's (from the rest's bone offsets); a stream whose
//              hips don't travel leaves them where they stand.
//    smooth    optional One-Euro filter on the joints' rotations and the hips (live only; a take
//              is written from the raw frames).
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public enum LiveRest { TPose, Stream }

public sealed class LiveConventions
{
    public bool LeftHanded = true;
    public LiveRest Rest = LiveRest.TPose;
    public float Turn;                                          // degrees about Y
    public bool Smooth;

    public LiveConventions Clone() => (LiveConventions)MemberwiseClone();

    public Vector3 Position(Vector3 p) => LeftHanded ? new Vector3(-p.X, p.Y, p.Z) : p;
    public Quaternion Rotation(Quaternion q) => LeftHanded ? new Quaternion(q.X, -q.Y, -q.Z, q.W) : q;
}

public sealed class LiveRetarget
{
    private readonly Rig _rig;
    private readonly int[] _source;                             // joint -> humanoid bone, -1 none
    private readonly Quaternion[] _restRotation;                // joint's model-space rest rotation
    private readonly int _hips;                                 // the joint that travels (-1: none)
    private readonly float _ownLeg;                             // the character's hips above its ankles at rest
    private readonly Vector3[] _worldP = new Vector3[HumanoidNames.Count];
    private readonly Quaternion[] _worldQ = new Quaternion[HumanoidNames.Count];
    private readonly Vector3[] _restP = new Vector3[HumanoidNames.Count];
    private readonly Quaternion[] _restQ = new Quaternion[HumanoidNames.Count];
    private readonly JointPose[] _restModel;                   // joints' model-space rest poses
    private readonly JointPose[] _model;                       // the pose being built, model space
    private readonly Vector3[] _refP = new Vector3[HumanoidNames.Count];
    private readonly Quaternion[] _refQ = new Quaternion[HumanoidNames.Count];
    private VmcFrame? _legFrom;
    private float _sourceLeg;
    private OneEuro[]? _filters;
    private double _filterTime = double.NaN;

    public LiveConventions Conventions { get; set; } = new();
    public VmcFrame? Calibration { get; private set; }
    public VmcFrame? Reference { get; private set; }
    public Rig Rig => _rig;
    public int Mapped { get; }
    public float Unit { get; private set; } = 1f;

    public LiveRetarget(Rig rig)
    {
        _rig = rig;
        var count = rig.JointCount;
        _source = new int[count];
        _restRotation = new Quaternion[count];
        _model = new JointPose[count];
        _restModel = new JointPose[count];
        AnimSampler.ModelPoses(rig.Parents, rig.RestPose, _restModel);
        var byCanonical = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < HumanoidNames.Count; i++) byCanonical.TryAdd(HumanoidNames.Canonical(HumanoidNames.Humanoid[i].Name), i);
        var taken = new HashSet<int>();
        _hips = -1;
        for (var j = 0; j < count; j++)
        {
            var canonical = HumanoidNames.Canonical(rig.BoneNames[j]);
            _source[j] = byCanonical.TryGetValue(canonical, out var s) && taken.Add(s) ? s : -1;
            if (_source[j] >= 0) Mapped++;
            if (canonical == "hips" && _source[j] >= 0 && _hips < 0) _hips = j;
            _restRotation[j] = Quaternion.Normalize(_restModel[j].Rotation);
        }
        int left = Joint("leftfoot"), right = Joint("rightfoot");
        _ownLeg = _hips >= 0 && left >= 0 && right >= 0
            ? _restModel[_hips].Translation.Y - (_restModel[left].Translation.Y + _restModel[right].Translation.Y) * 0.5f
            : 0f;
    }

    private int Joint(string canonical)
    {
        for (var j = 0; j < _rig.JointCount; j++)
            if (HumanoidNames.Canonical(_rig.BoneNames[j]) == canonical) return j;
        return -1;
    }

    // The humanoid bone a joint takes (-1: none, it keeps its rest).
    public int SourceOf(int joint) => _source[joint];

    // The joint that travels (the hips; -1: none).
    public int HipsJoint => _hips;

    // Another retarget's calibration and hips reference (a take is built as the live pose was).
    public void CopyState(LiveRetarget other)
    {
        Calibration = other.Calibration;
        Reference = other.Reference;
        ResetFilters();
    }

    // A calibration kept across rigs (the editor's, made again when the mesh changes).
    public void SetCalibration(VmcFrame? calibration, VmcFrame? reference)
    {
        Calibration = calibration;
        Reference = reference ?? calibration;
        ResetFilters();
    }

    // The joints that take a bone, by name.
    public IEnumerable<string> MappedJoints()
    {
        for (var j = 0; j < _source.Length; j++)
            if (_source[j] >= 0) yield return _rig.BoneNames[j];
    }

    // A frame's humanoid bones that no joint takes.
    public IEnumerable<string> Unmapped(VmcFrame frame)
    {
        var used = new HashSet<int>(_source.Where(s => s >= 0));
        for (var i = 0; i < HumanoidNames.Count; i++)
            if (frame.Has(i) && !used.Contains(i)) yield return HumanoidNames.Humanoid[i].Name;
    }

    // The frame's mapped bones (joints that will move with it).
    public int MappedIn(VmcFrame frame)
    {
        var n = 0;
        foreach (var s in _source)
            if (s >= 0 && frame.Has(s)) n++;
        return n;
    }

    public void Calibrate(VmcFrame frame)
    {
        Calibration = frame.Clone();
        Reference = Calibration;
        Conventions.Rest = LiveRest.Stream;
        ResetFilters();
    }

    // Frames averaged (a held T-pose over half a second: a webcam's jitter evened out): each
    // bone's positions averaged, its rotations as a normalized sum on one hemisphere.
    public static VmcFrame? Average(IReadOnlyList<VmcFrame> frames)
    {
        if (frames.Count == 0) return null;
        var last = frames[^1];
        var average = last.Clone();
        for (var i = 0; i < HumanoidNames.Count; i++)
        {
            if (!last.Has(i)) continue;
            var p = Vector3.Zero;
            var q = new Vector4();
            var n = 0;
            foreach (var f in frames)
            {
                if (!f.Has(i)) continue;
                var r = new Vector4(f.Rotations[i].X, f.Rotations[i].Y, f.Rotations[i].Z, f.Rotations[i].W);
                if (n > 0 && Vector4.Dot(r, q) < 0) r = -r;
                p += f.Positions[i];
                q += r;
                n++;
            }
            average.Positions[i] = p / n;
            average.Rotations[i] = Quaternion.Normalize(new Quaternion(q.X, q.Y, q.Z, q.W));
        }
        return average;
    }

    // A new stream (or new conventions): the next frame is the hips' reference again.
    public void Reset()
    {
        Reference = Calibration;
        ResetFilters();
    }

    private void ResetFilters()
    {
        _filters = null;
        _filterTime = double.NaN;
    }

    // ---- the performer's model space ----

    // The frame's bones composed under the root, in our space (world: model space of the stream).
    private void Compose(VmcFrame frame, Vector3[] worldP, Quaternion[] worldQ, bool identityRotations) =>
        Compose(frame, Conventions, worldP, worldQ, identityRotations);

    // The same for any conventions (LiveDescribe reads a stream under each).
    public static void Compose(VmcFrame frame, LiveConventions c, Vector3[] worldP, Quaternion[] worldQ, bool identityRotations = false)
    {
        var rootP = frame.HasRoot ? c.Position(frame.RootPosition) : Vector3.Zero;
        var rootQ = frame.HasRoot && !identityRotations ? c.Rotation(frame.RootRotation) : Quaternion.Identity;
        var parents = HumanoidNames.Parents;
        for (var i = 0; i < HumanoidNames.Count; i++)
        {
            var parent = parents[i];
            while (parent >= 0 && !frame.Has(parent)) parent = parents[parent];
            Vector3 pp = rootP;
            Quaternion pq = rootQ;
            if (parent >= 0)
            {
                pp = worldP[parent];
                pq = worldQ[parent];
            }
            var lp = frame.Has(i) ? c.Position(frame.Positions[i]) : Vector3.Zero;
            var lq = frame.Has(i) && !identityRotations ? c.Rotation(frame.Rotations[i]) : Quaternion.Identity;
            worldP[i] = pp + Vector3.Transform(lp, pq);
            worldQ[i] = Quaternion.Normalize(pq * lq);
        }
    }

    // The performer's hips above its ankles at rest (0: no legs in the stream).
    private float SourceLeg(VmcFrame rest)
    {
        int hips = HumanoidNames.IndexOf("Hips"), left = HumanoidNames.IndexOf("LeftFoot"), right = HumanoidNames.IndexOf("RightFoot");
        if (!rest.Has(hips) || !rest.Has(left) || !rest.Has(right)) return 0f;
        if (ReferenceEquals(rest, _legFrom)) return _sourceLeg;
        var p = new Vector3[HumanoidNames.Count];
        var q = new Quaternion[HumanoidNames.Count];
        Compose(rest, p, q, identityRotations: !ReferenceEquals(rest, Calibration));
        _legFrom = rest;
        return _sourceLeg = p[hips].Y - (p[left].Y + p[right].Y) * 0.5f;
    }

    // ---- the pose ----

    // The character's local joint poses for a frame (every joint written: rest where unmapped).
    public void Pose(VmcFrame frame, Span<JointPose> local)
    {
        var rig = _rig;
        var c = Conventions;
        Reference ??= frame.Clone();
        var calibrated = c.Rest == LiveRest.Stream && Calibration != null;
        Compose(frame, _worldP, _worldQ, identityRotations: false);
        if (calibrated) Compose(Calibration!, _restP, _restQ, identityRotations: false);
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, c.Turn * MathF.PI / 180f);
        var unturn = Quaternion.Inverse(turn);

        // The hips' travel.
        var sourceLeg = SourceLeg(calibrated ? Calibration! : Reference);
        Unit = _ownLeg > 1e-4f && sourceLeg > 1e-4f ? _ownLeg / sourceLeg : 1f;
        var hipsBone = HumanoidNames.IndexOf("Hips");
        var travel = Vector3.Zero;
        if (_hips >= 0 && frame.Has(hipsBone) && Reference.Has(hipsBone))
        {
            Compose(Reference, _refP, _refQ, identityRotations: false);
            travel = Vector3.Transform(_worldP[hipsBone] - _refP[hipsBone], turn) * Unit;
        }

        for (var j = 0; j < rig.JointCount; j++)
        {
            var parent = rig.Parents[j];
            var pose = rig.RestPose[j];
            var s = _source[j];
            var parentModel = parent >= 0 ? _model[parent] : JointPose.Identity;
            if (s >= 0 && frame.Has(s))
            {
                var restQ = calibrated && Calibration!.Has(s) ? _restQ[s] : Quaternion.Identity;
                var d = Quaternion.Normalize(turn * _worldQ[s] * Quaternion.Inverse(restQ) * unturn);
                pose.Rotation = Quaternion.Normalize(Quaternion.Conjugate(parentModel.Rotation) * d * _restRotation[j]);
            }
            if (j == _hips)
                pose = AnimSampler.LocalFor(parentModel, Quaternion.Normalize(parentModel.Rotation * pose.Rotation), _restModel[j].Translation + travel, pose.Scale);
            local[j] = pose;
            _model[j] = new JointPose(parentModel.Translation + Vector3.Transform(pose.Translation * parentModel.Scale, parentModel.Rotation),
                Quaternion.Normalize(parentModel.Rotation * pose.Rotation), parentModel.Scale * pose.Scale);
        }

        if (c.Smooth) Filter(frame.Time, local);
    }

    // ---- One-Euro (Casiery et al.): steady when still, quick when moving ----

    private const float MinCutoff = 1.5f, Beta = 0.5f, DerivativeCutoff = 1f;

    private void Filter(double time, Span<JointPose> local)
    {
        var count = _rig.JointCount;
        if (_filters == null || _filters.Length != count + 1)
        {
            _filters = new OneEuro[count + 1];
            for (var j = 0; j <= count; j++) _filters[j] = new OneEuro();
        }
        var dt = double.IsNaN(_filterTime) ? 0f : (float)Math.Max(1e-4, time - _filterTime);
        _filterTime = time;
        for (var j = 0; j < count; j++)
        {
            if (_source[j] < 0) continue;
            var q = local[j].Rotation;
            var v = _filters[j].Step(new Vector4(q.X, q.Y, q.Z, q.W), dt);
            local[j].Rotation = Quaternion.Normalize(new Quaternion(v.X, v.Y, v.Z, v.W));
        }
        if (_hips >= 0)
        {
            var t = local[_hips].Translation;
            var v = _filters[count].Step(new Vector4(t, 0), dt);
            local[_hips].Translation = new Vector3(v.X, v.Y, v.Z);
        }
    }

    private sealed class OneEuro
    {
        private bool _started;
        private Vector4 _x, _dx;

        public Vector4 Step(Vector4 value, float dt)
        {
            if (!_started || dt <= 0)
            {
                // A quaternion's sign flip is the same turn: keep the filter on one side.
                _started = true;
                _x = value;
                _dx = Vector4.Zero;
                return value;
            }
            if (Vector4.Dot(value, _x) < 0) value = -value;
            var dx = (value - _x) / dt;
            _dx = Vector4.Lerp(_dx, dx, Alpha(DerivativeCutoff, dt));
            var cutoff = MinCutoff + Beta * _dx.Length();
            _x = Vector4.Lerp(_x, value, Alpha(cutoff, dt));
            return _x;
        }

        private static float Alpha(float cutoff, float dt)
        {
            var tau = 1f / (2f * MathF.PI * cutoff);
            return 1f / (1f + tau / dt);
        }
    }
}
