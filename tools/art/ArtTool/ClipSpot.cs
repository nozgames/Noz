//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  How far a clip takes the body off its spot: the place where it rests, over which the game puts him. Two
//  points tell it, the hips and the middle between the feet, each at the start, at its farthest and at the end.
//  He is off it as far as the nearer of the two: who leans has his feet there still, who sets one foot out his hips.
//
//  A fault is what the clip doesn't say it means. It says so by its file (a take, `travels`), as a loop that goes
//  on every round, or in art.cfg [motion zebra:dodge] spot = travels, or spot = 80, centimetres he may go; and
//  `check` excuses what the approved clips of its kind do too.
//

using System.Numerics;

namespace NoZ.Art;

public sealed class ClipSpot
{
    public const float Off = 0.35f;                     // metres, of a person: a lunge that comes back stays under it
    private const float Told = 0.1f;                    // under that he keeps to it

    private readonly Motion _motion;
    private readonly Vector3[] _hips;
    private readonly Vector3[]? _feet;                  // [frame], over the ground; null: none are known
    private readonly Vector3 _ahead, _left;

    public ClipSpot(Motion motion)
    {
        _motion = motion;
        _hips = [.. motion.At.Select(at => Motion.Flat(at[motion.Hips] - motion.Rest[motion.Hips]))];
        if (motion.Feet.Length > 0)
        {
            Vector3 Middle(Func<Motion.Foot, Vector3> of) => Motion.Flat(motion.Feet.Aggregate(Vector3.Zero, (sum, foot) => sum + of(foot)) / motion.Feet.Length);
            var rest = Middle(foot => foot.Rest);
            _feet = [.. Enumerable.Range(0, motion.Count).Select(f => Middle(foot => foot.Middle[f]) - rest)];
        }
        _ahead = Vector3.Transform(Vector3.UnitZ, Matrix4x4.CreateRotationY(motion.Yaw * (MathF.PI / 180f)));
        _left = Vector3.Cross(Vector3.UnitY, _ahead);
    }

    // How far he is off it at a frame, and when that is most.
    public float At(int frame) => _feet == null ? _hips[frame].Length() : MathF.Min(_hips[frame].Length(), _feet[frame].Length());
    public int Farthest => Enumerable.Range(0, _motion.Count).MaxBy(At);

    // `92 ahead, 20 to the left`.
    private string Way(Vector3 by)
    {
        var (ahead, left) = (Vector3.Dot(by, _ahead) * 100f, Vector3.Dot(by, _left) * 100f);
        string[] ways = [.. new[] { (Cm: ahead, Word: ahead > 0f ? "ahead" : "back"), (Cm: left, Word: left > 0f ? "to the left" : "to the right") }
            .Where(w => MathF.Abs(w.Cm) >= MathF.Max(0.2f * by.Length() * 100f, 1f)).Select(w => FormattableString.Invariant($"{MathF.Abs(w.Cm):0} {w.Word}"))];
        return string.Join(", ", ways);
    }

    private string Call(int frame) => _motion.Course.Call(frame * _motion.Step);

    private string Point(string name, Vector3[] off)
    {
        var far = Enumerable.Range(0, off.Length).MaxBy(f => off[f].Length());
        return FormattableString.Invariant($"{name} {off[0].Length() * 100f:0} cm at the start, {off[far].Length() * 100f:0} at the farthest ({(Way(off[far]) is { Length: > 0 } way ? way + ", " : "")}frame {Call(far)}), {off[^1].Length() * 100f:0} at the end");
    }

    // One line for whoever looks at it or checks it.
    public string Says
    {
        get
        {
            if (At(Farthest) < Told * MathF.Max(_motion.Height / 1.8f, 1f))
                return FormattableString.Invariant($"he keeps to his spot: the hips {_hips.Max(p => p.Length()) * 100f:0} cm off it at most{(_feet == null ? "" : FormattableString.Invariant($", the middle between the feet {_feet.Max(p => p.Length()) * 100f:0}"))}");
            return $"off his spot: {Point("the hips", _hips)}{(_feet == null ? "" : $"; the middle between the feet {Point("", _feet).TrimStart()}")}";
        }
    }

    // A loop that goes on every round is meant to, and so is a take of the game.
    private bool Goes => _motion.Taken || _motion.Course.Loop && (_hips[^1] - _hips[0]).Length() > 0.3f * _motion.Height;

    public ClipFault? Fault(Game game)
    {
        if (Goes) return null;
        var said = ClipFaults.Said(game, _motion, "spot");
        if (said != null && said.Equals("travels", StringComparison.OrdinalIgnoreCase)) return null;
        var limit = Off * MathF.Max(_motion.Height / 1.8f, 1f);
        if (said != null) limit = Text.Number(said, out var cm) && cm > 0f ? cm * 0.01f : throw new ArtException($"art.cfg [motion] spot: `{said}` is neither `travels` nor a number of centimetres");
        var far = Farthest;
        if (At(far) <= limit) return null;
        var (from, to) = (far, far);
        while (from > 0 && At(from - 1) > limit) from--;
        while (to < _motion.Count - 1 && At(to + 1) > limit) to++;
        var by = _feet == null || _hips[far].Length() < _feet[far].Length() ? _hips[far] : _feet[far];
        return new ClipFault("spot", FormattableString.Invariant($"the whole body is {At(far) * 100f:0} cm off its spot ({Way(by)}) at frame {Call(far)}, {At(0) * 100f:0} at the start and {At(_motion.Count - 1) * 100f:0} at the end; meant to go: art.cfg [motion {_motion.Model.Name}:{_motion.Take.Reference.Name}] spot = travels (mended by `in_place`)"),
            from * _motion.Step, to * _motion.Step, "", At(far) / limit, far * _motion.Step);
    }
}
