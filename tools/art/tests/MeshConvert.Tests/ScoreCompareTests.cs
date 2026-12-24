using MeshConvert.AutoRig;
using Xunit;

namespace MeshConvert.Tests;

// `rig score` (Score/ScoreCompare.cs): every score tool on two versions of the generated biped.
// A version whose spine jerks back and forth against one that bends it smoothly: the flicker
// scores worse (a verdict of worse once over its warning line) and nothing else is worse; a version against itself: every row the same; the picture draws
// each side's worst places on both. The verdict: lower or higher is better, 2% is the same, a
// shown row has none; a number under its warning line on both sides is the same.
public class ScoreCompareTests(ScoreFixture figure) : IClassFixture<ScoreFixture>
{
    private string Calm() => figure.With("score_calm", new() { ["bend"] = new() { ["Spine"] = [(0, 0, 0, 0), (12, 10, 0, 0)] } }, end: 12);

    private string Jerky() => figure.With("score_jerk", new() { ["bend"] = new() { ["Spine"] = [(0, 0, 0, 0), (12, 10, 0, 0)] } }, end: 12,
        moves: new() { ["bend"] = new() { ["Spine"] = Enumerable.Range(0, 13).Select(f => (f, 0f, 0f, f % 4 == 2 ? 0.06f : 0f)).ToArray() } });

    [Fact]
    public void ASpineThatJerksScoresWorseOnFlickerThanOneThatBends()
    {
        var before = ScoreCompare.Run(Calm(), "calm", bare: true, kit: null, scale: null);
        var after = ScoreCompare.Run(Jerky(), "jerky", bare: true, kit: null, scale: null);
        var rows = ScoreCompare.Rows(before, after);
        var flicker = rows.Single(r => r.Tool == "flicker" && r.Measure.StartsWith("worst", StringComparison.Ordinal));
        // Worse in number; worse in verdict only once over the warning line (under it, no fault either way).
        Assert.True(flicker.After > flicker.Before, $"{flicker.Before} -> {flicker.After}");
        Assert.Equal(flicker.After >= FlickerLimits.Warn ? "worse" : "same", flicker.Verdict);
        Assert.All(rows.Where(r => r.Tool is "rings" or "twist"), r => Assert.NotEqual("worse", r.Verdict));
        Assert.Contains(rows, r => r.Lower == 0 && r.Verdict == "");
        var table = ScoreCompare.Table(before, after, rows);
        Assert.DoesNotContain("total", table, StringComparison.OrdinalIgnoreCase);
        var sheet = ScoreCompare.Sheet(before, after);
        Assert.True(sheet.W > 0 && sheet.H > 0);
    }

    [Fact]
    public void AVersionAgainstItselfIsTheSameOnEveryRow()
    {
        var calm = Calm();
        var rows = ScoreCompare.Rows(ScoreCompare.Run(calm, "a", true, null, null), ScoreCompare.Run(calm, "b", true, null, null));
        Assert.All(rows, r => Assert.True(r.Verdict is "same" or "", $"{r.Tool} {r.Measure}: {r.Before} -> {r.After} {r.Verdict}"));
    }

    [Theory]
    [InlineData(1, 10f, 8f, "better")]
    [InlineData(1, 10f, 12f, "worse")]
    [InlineData(-1, 10f, 12f, "better")]
    [InlineData(1, 100f, 101.5f, "same")]
    [InlineData(0, 10f, 20f, "")]
    [InlineData(1, 5f, 12f, "same", 20f)]
    [InlineData(1, 5f, 25f, "worse", 20f)]
    public void TheVerdictFollowsWhichWayIsBetter(int lower, float before, float after, string verdict, float? floor = null) =>
        Assert.Equal(verdict, new ScoreRow { Lower = lower, Before = before, After = after, Floor = floor }.Verdict);

    [Fact]
    public void AnAgainstThatIsNeitherAFileNorInGitIsRefused()
    {
        var e = Assert.Throws<ArgumentException>(() => ScoreCompare.AtRevision(Calm(), "HEAD"));
        Assert.Contains("not in a git checkout", e.Message);
    }
}
