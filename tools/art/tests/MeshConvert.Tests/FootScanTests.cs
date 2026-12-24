using System.Numerics;
using MeshConvert.AutoRig;
using Xunit;

namespace MeshConvert.Tests;

// `rig feet` (Score/FootScan.cs) on the generated biped: standing still, each foot is one contact
// that doesn't slide; the hips turned on the spot swing the planted feet round them, by the arc
// they travel; a foot lifted off the ground is no contact while up; `clip check` without a source
// now sees the skate it used to pass. A clip the game plays while it turns him (ClipTurns): feet
// fixed in the world under a body turning 90 degrees read nothing, and 5 cm of slip reads 5; the
// same clip with no turn named is a warning that names the turn it fits; the table holds the
// game's own number.
public class FootScanTests(ScoreFixture figure) : IClassFixture<ScoreFixture>
{
    [Fact]
    public void StandingStillEachFootIsOneContactThatDoesntSlide()
    {
        var mesh = figure.With("feet_still", new() { ["still"] = new() { ["Spine"] = [(0, 0, 0, 0)] } });
        var rig = Rigged.Load(mesh);
        var report = FootScan.Run(rig, ScoreClips.Load(rig), 1);
        Assert.Equal(2, report.Contacts.Count);
        Assert.All(report.Contacts, c => { Assert.Equal(0, c.Down); Assert.Equal(10, c.Up); Assert.True(c.SlideCm < 0.05f, $"{c.SlideCm}"); Assert.Equal("pass", c.Level); });
    }

    [Fact]
    public void HipsTurnedOnTheSpotSkateThePlantedFeetByTheirArc()
    {
        var mesh = figure.With("feet_turn", new() { ["turn"] = new() { ["Hips"] = [(0, 0, 0, 0), (10, 0, 20, 0)] } });
        var rig = Rigged.Load(mesh);
        var report = FootScan.Run(rig, ScoreClips.Load(rig), 1);
        var soles = FootScan.Soles(rig);
        var play = ScoreClips.Load(rig).Single().Play;
        foreach (var side in new[] { "left", "right" })
        {
            var c = Assert.Single(report.Contacts, c => c.Side == side);
            // Where the sole on the ground went: the centre of what is down at the start and the end.
            var ground = rig.Mesh.Min.Y;
            var flat = soles[side].Where(v => play.Skin(0).P[v].Y - ground < FootLimits.Touch * rig.Mesh.H && play.Skin(10).P[v].Y - ground < FootLimits.Touch * rig.Mesh.H).ToList();
            System.Numerics.Vector3 Centre(int f) => flat.Aggregate(System.Numerics.Vector3.Zero, (a, v) => a + play.Skin(f).P[v]) / flat.Count;
            var moved = Centre(10) - Centre(0);
            var chord = new System.Numerics.Vector2(moved.X, moved.Z).Length() * 100;
            Assert.True(chord > 5, $"{chord}");
            Assert.True(c.SlideCm >= 0.9f * chord && c.SlideCm <= 1.1f * chord, $"{side}: {c.SlideCm} against {chord}");
            Assert.Equal("fail", c.Level);
        }
    }

    [Fact]
    public void AFootLiftedOffTheGroundIsNoContactWhileUp()
    {
        var mesh = figure.With("feet_lift", new() { ["lift"] = new() { ["LeftUpLeg"] = [(0, 0, 0, 0), (3, 0, 0, 0), (5, -40, 0, 0), (6, -40, 0, 0), (8, 0, 0, 0), (14, 0, 0, 0)] } }, end: 14);
        var rig = Rigged.Load(mesh);
        var report = FootScan.Run(rig, ScoreClips.Load(rig), 1);
        var left = report.Contacts.Where(c => c.Side == "left").ToList();
        Assert.True(left.Count == 2, string.Join(", ", report.Contacts.Select(c => $"{c.Side} {c.Where}")));
        Assert.True(left[0].Down == 0 && left[0].Up <= 4 && left[1].Down >= 7 && left[1].Up == 14, string.Join(", ", left.Select(c => c.Where)));
        Assert.Single(report.Contacts, c => c.Side == "right");
    }

    [Fact]
    public void ClipCheckWithoutASourceSeesTheSkate()
    {
        var mesh = figure.With("feet_check", new() { ["turn"] = new() { ["Hips"] = [(0, 0, 0, 0), (10, 0, 20, 0)] } });
        var rig = Rigged.Load(mesh);
        var play = ClipPlayback.Load(rig, ClipPlayback.Resolve(mesh, "turn"));
        var (rules, numbers) = ClipCheck.Run(play, null);
        Assert.NotEqual("pass", rules.Single(r => r.Name == "feet").Status);
        Assert.True(numbers["feet"]!["left"]!["slide_cm"]!.GetValue<double>() > 2);
    }

    // The figure turning about the world's vertical through the model's origin (where the game
    // turns it) by `degrees` over the clip, its feet on the ground: each frame the hips turned
    // about that axis in their own frame, and moved round the origin.
    private (string Mesh, float Radius) Spin(string name, float degrees)
    {
        var probe = Rigged.Load(figure.Figure);
        var hips = probe.Bones[probe.Need("Hips")];
        Matrix4x4.Invert(hips.Model, out var toHips);
        var axis = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitY, toHips));
        var head = hips.Model.Translation;
        var turns = new List<(int, float, float, float)>();
        var moves = new List<(int, float, float, float)>();
        for (var f = 0; f <= 10; f++)
        {
            var angle = degrees * f / 10 * MathF.PI / 180;
            var e = MeshConvert.Rig.RigMath.ToEulerXyz(Quaternion.CreateFromAxisAngle(axis, angle));
            turns.Add((f, e.X, e.Y, e.Z));
            var t = Vector3.TransformNormal(Vector3.Transform(head, Matrix4x4.CreateRotationY(angle)) - head, toHips);
            moves.Add((f, t.X, t.Y, t.Z));
        }
        var mesh = figure.With(name, new() { ["spin"] = new() { ["Hips"] = [.. turns] } }, moves: new() { ["spin"] = new() { ["Hips"] = [.. moves] } });
        var rig = Rigged.Load(mesh);
        var sole = FootScan.Soles(rig)["left"];
        var play = ScoreClips.Load(rig).Single().Play;
        // Still flat on the ground at the end.
        Assert.True(sole.Min(v => play.Skin(10).P[v].Y) - sole.Min(v => rig.Mesh.P[v].Y) < 0.002f, "the feet left the ground");
        var centre = sole.Aggregate(Vector3.Zero, (a, v) => a + rig.Mesh.P[v]) / sole.Length;
        return (mesh, new Vector2(centre.X, centre.Z).Length());
    }

    [Fact]
    public void FeetFixedInTheWorldUnderABodyTheGameTurnsReadNothing()
    {
        // The game turns him +90 a cycle (`turns` of these two in art.cfg): in the clip his planted feet go round -90.
        var (mesh, radius) = Spin("feet_spin", -90);
        var rig = Rigged.Load(mesh);
        var report = FootScan.Run(rig, ScoreClips.Load(rig), 1);
        Assert.Equal(2, report.Contacts.Count);
        Assert.All(report.Contacts, c => Assert.True(c.SlideCm < 0.3f && c.FitTurn == null, $"{c.Side} {c.SlideCm}"));

        // 5 cm of slip on top: the feet go round further than the game turns him.
        var slip = 0.05f / radius * 180 / MathF.PI;
        var (slipped, _) = Spin("feet_slip", -90 - slip);
        var slipRig = Rigged.Load(slipped);
        var slipReport = FootScan.Run(slipRig, ScoreClips.Load(slipRig), 1);
        var left = Assert.Single(slipReport.Contacts, c => c.Side == "left");
        Assert.InRange(left.SlideCm, 4.25f, 5.75f);
    }

    [Fact]
    public void FeetGoingRoundWithNoTurnNamedAreAWarningThatNamesIt()
    {
        var (mesh, _) = Spin("feet_unnamed", -90);
        var rig = Rigged.Load(mesh);
        var report = FootScan.Run(rig, ScoreClips.Load(rig), 1);
        Assert.NotEmpty(report.Contacts);
        Assert.All(report.Contacts, c =>
        {
            Assert.NotNull(c.FitTurn);
            Assert.InRange(c.FitTurn!.Value, 85f, 95f);
            Assert.NotEqual("fail", c.Level);
        });
        Assert.Contains("+90 deg a cycle", FootScan.Table(report, 4));
    }
}
