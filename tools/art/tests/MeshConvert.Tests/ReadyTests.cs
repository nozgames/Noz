using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using MeshConvert.AutoRig;
using Xunit;

namespace MeshConvert.Tests;

// rig ready (Score/Ready.cs, README "Is a character ready") on the generated biped: each measured row
// fails on a clip made bad for it and passes on a still one; a look turns a LOOK row into a pass
// until the clip changes; a waiver lets a FAIL through; the maker can't record either; the game's
// rows read a foot_run.json.
public abstract class ReadyCases(ScoreFixture made)
{
    protected readonly ScoreFixture figure = made;

    protected static (int, float, float, float)[] K(params (int, float, float, float)[] keys) => keys;

    // One copy of the figure with a clip for each fault.
    protected string Bad(string name)
    {
        // The spine bent 80 degrees on every other frame: the waist's faces flick out and back.
        var jerk = Enumerable.Range(0, 13).Select(f => (f, f % 2 == 1 ? 80f : 0f, 0f, 0f)).ToArray();
        var mesh = figure.With(name, new()
        {
            ["still"] = new() { ["Spine"] = K((0, 0, 0, 0)) },
            ["wring"] = new() { ["RightHand"] = K((0, 0, 0, 0), (10, 0, 80, 0)) },
            ["swing"] = new() { ["LeftArm"] = K((0, 0, 0, 0), (10, 0, 0, -90)) },
            ["turn"] = new() { ["Hips"] = K((0, 0, 0, 0), (10, 0, 20, 0)) },
            ["sink"] = new() { ["Spine"] = K((0, 0, 0, 0)) },
            ["jerk"] = new() { ["Spine"] = jerk },
            ["mirror"] = [],
            ["open"] = new() { ["Spine"] = K((0, 0, 0, 0), (12, 30, 0, 0)) },
            ["walk"] = new() { ["Spine"] = K((0, 0, 0, 0)) },
            ["strafe_left"] = new() { ["Spine"] = K((0, 0, 0, 0)) },
            ["hit"] = new() { ["RightArm"] = K((0, 0, 0, 0), (8, 0, 0, 0), (10, 0, 0, 80), (12, 0, 0, 80)) },
        }, end: 12,
            scales: new() { ["mirror"] = new() { ["LeftHand"] = [(0, 1), (1, -1), (12, -1)] } },
            moves: new() { ["sink"] = new() { ["Hips"] = K((0, 0, -0.1f, 0), (12, 0, -0.1f, 0)) } });
        var folder = Path.Combine(Path.GetDirectoryName(mesh)!, name);
        Header(Path.Combine(folder, "open.anim"), "loop=#true", null);
        Header(Path.Combine(folder, "strafe_left.anim"), "direction=left", null);
        Header(Path.Combine(folder, "hit.anim"), null, "markers {\n    marker hit 2\n    marker impact 10\n}\n");
        return mesh;
    }

    protected static void Header(string anim, string? loop, string? markers)
    {
        var lines = File.ReadAllText(anim).Replace("\r\n", "\n").Split('\n').ToList();
        var at = lines.FindIndex(l => l.StartsWith("anim ", StringComparison.Ordinal));
        if (loop != null) lines[at] += " " + loop;
        if (markers != null) lines.Insert(at + 1, markers.TrimEnd('\n'));
        File.WriteAllText(anim, string.Join('\n', lines));
    }

    protected static ReadyReport Run(string mesh, string? game = null) =>
        Ready.Run(mesh, bare: true, kit: null, scale: null, only: null, game, Path.Combine(Path.GetDirectoryName(mesh)!, "records.json"));

    protected static ReadyRow Row(ReadyReport r, string id) => r.Rows.SingleOrDefault(x => x.Id == id) ?? throw new Xunit.Sdk.XunitException($"no row {id}: {string.Join(", ", r.Rows.Select(x => x.Id))}");

    protected static void Git(string dir, params string[] args)
    {
        var info = new ProcessStartInfo("git") { WorkingDirectory = dir, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args) info.ArgumentList.Add(a);
        using var p = Process.Start(info)!;
        p.WaitForExit();
    }
}

public class ReadyTests(ScoreFixture made) : ReadyCases(made), IClassFixture<ScoreFixture>
{
    [Fact]
    public void AFaceOffItsPlaneFailsTheShapeAtRest()
    {
        var mesh = figure.With("ready_planar", new() { ["still"] = new() { ["Spine"] = K((0, 0, 0, 0)) } });
        Assert.Equal("PASS", Row(Run(mesh), "rest.planar.ready_planar").Status);
        // Lift a corner of a well-shaped quad (every side over 1 cm) off its plane, along its normal.
        var lines = File.ReadAllText(mesh).Replace("\r\n", "\n").Split('\n');
        var first = Array.FindIndex(lines, l => l.Trim() == "vertices {") + 1;
        System.Numerics.Vector3 P(int v)
        {
            var w = lines[first + v].Trim().Split(' ');
            return new(float.Parse(w[1], CultureInfo.InvariantCulture), float.Parse(w[2], CultureInfo.InvariantCulture), float.Parse(w[3], CultureInfo.InvariantCulture));
        }
        var quad = lines.Where(l => Regex.IsMatch(l, @"^\s+f \d+ \d+ \d+ \d+( [a-z]|$)"))
            .Select(l => l.Trim().Split(' ').Skip(1).Take(4).Select(x => int.Parse(x, CultureInfo.InvariantCulture)).ToArray())
            .First(q => Enumerable.Range(0, 4).All(i => System.Numerics.Vector3.Distance(P(q[i]), P(q[(i + 1) % 4])) > 0.01f));
        var normal = System.Numerics.Vector3.Normalize(System.Numerics.Vector3.Cross(P(quad[1]) - P(quad[0]), P(quad[2]) - P(quad[0])));
        var lifted = P(quad[0]) + normal * 0.5f * System.Numerics.Vector3.Distance(P(quad[0]), P(quad[2]));
        var words = lines[first + quad[0]].Trim().Split(' ');
        words[1] = lifted.X.ToString(CultureInfo.InvariantCulture);
        words[2] = lifted.Y.ToString(CultureInfo.InvariantCulture);
        words[3] = lifted.Z.ToString(CultureInfo.InvariantCulture);
        lines[first + quad[0]] = "    " + string.Join(' ', words);
        File.WriteAllText(mesh, string.Join('\n', lines));
        var row = Row(Run(mesh), "rest.planar.ready_planar");
        Assert.Equal("FAIL", row.Status);
        Assert.Contains("MeshConvert planar", row.Fix);
    }

    [Fact]
    public void ALookPassesARowUntilItsClipChangesAndAWaiverLetsAFailThrough()
    {
        var mesh = figure.With("ready_records", new()
        {
            ["still"] = new() { ["Spine"] = K((0, 0, 0, 0)) },
            ["wring"] = new() { ["RightHand"] = K((0, 0, 0, 0), (10, 0, 80, 0)) },
        });
        var dir = Path.GetDirectoryName(mesh)!;
        var records = Path.Combine(dir, "records.json");
        var picture = Path.Combine(dir, "still.png");
        File.WriteAllBytes(picture, [0]);
        string[] Common = ["--records", records, "--bare", "1", "--who", "reviewer"];
        // A look needs its line and its picture; a waiver its reason and whose word.
        Assert.NotEqual(0, Program.Run(["rig", "ready", "look", mesh, "look.clip.still", "pass", "--picture", picture, .. Common]));
        Assert.NotEqual(0, Program.Run(["rig", "ready", "waive", mesh, "clip.wring.roll", "--reason", "x", .. Common]));
        Assert.NotEqual(0, Program.Run(["rig", "ready", "look", mesh, "look.clip.nothere", "pass", "--line", "x", "--picture", picture, .. Common]));
        Assert.Equal(0, Program.Run(["rig", "ready", "look", mesh, "look.clip.still", "pass", "--line", "stands", "--picture", picture, .. Common]));
        Assert.Equal(0, Program.Run(["rig", "ready", "waive", mesh, "clip.wring.roll", "--reason", "a test", "--word", "the test, today", .. Common]));
        var report = Run(mesh);
        Assert.Equal("PASS", Row(report, "look.clip.still").Status);
        Assert.Contains("reviewer", Row(report, "look.clip.still").Record);
        Assert.Equal("WAIVED", Row(report, "clip.wring.roll").Status);
        Assert.Equal("LOOK", Row(report, "look.clip.wring").Status);
        // The clip changed: its look is for other files.
        var anim = Path.Combine(dir, "ready_records", "still.anim");
        File.WriteAllText(anim, File.ReadAllText(anim).Replace("r 0 0 0 0", "r 0 1 0 0"));
        Assert.Equal("LOOK", Row(Run(mesh), "look.clip.still").Status);
    }

    [Fact]
    public void WhoeverMadeTheFilesCannotRecordALookOnThem()
    {
        var mesh = figure.With("ready_maker", new() { ["still"] = new() { ["Spine"] = K((0, 0, 0, 0)) } });
        var dir = Path.GetDirectoryName(mesh)!;
        Git(dir, "init", "-q", "-b", "maker_branch");
        var picture = Path.Combine(dir, "still.png");
        File.WriteAllBytes(picture, [0]);
        // Not committed: this checkout's branch made them.
        Assert.Equal("maker_branch", ReadyRecords.Maker([mesh]));
        string[] look = ["rig", "ready", "look", mesh, "look.clip.still", "pass", "--line", "mine", "--picture", picture, "--records", Path.Combine(dir, "r.json"), "--bare", "1"];
        Assert.Equal(3, Program.Run(look));
        Assert.Equal(3, Program.Run([.. look, "--who", "origin/maker_branch"]));
        Assert.Equal(0, Program.Run([.. look, "--who", "reviewer"]));
    }

    [Fact]
    public void TheGamesRowsReadItsFootRun()
    {
        var mesh = figure.With("ready_game", new() { ["still"] = new() { ["Spine"] = K((0, 0, 0, 0)) } });
        var dir = Path.GetDirectoryName(mesh)!;
        string Run_(long over5, long pops)
        {
            var file = Path.Combine(dir, $"foot_run_{over5}_{pops}.json");
            File.WriteAllText(file, new JsonObject
            {
                ["kind"] = "ready_game",
                ["root"] = dir,
                ["footslide"] = new JsonObject
                {
                    ["contacts"] = 40, ["over2cm"] = over5 + 1, ["over5cm"] = over5, ["pops"] = pops,
                    ["worst"] = new JsonArray(new JsonObject { ["cm"] = 7.5, ["foot"] = "left", ["phase"] = "curve" }),
                    ["worstPops"] = new JsonArray(new JsonObject { ["deg"] = 85, ["joint"] = "RightArm", ["phase"] = "turn on the spot", ["clipChanged"] = true }),
                },
            }.ToJsonString());
            return file;
        }
        var bad = Run(mesh, Run_(2, 1));
        Assert.Equal("FAIL", Row(bad, "game.slide").Status);
        Assert.Equal("FAIL", Row(bad, "game.pops").Status);
        Assert.Contains("85 deg at RightArm", Row(bad, "game.pops").Text);
        var good = Run(mesh, Run_(0, 0));
        Assert.Equal("PASS", Row(good, "game.slide").Status);
        Assert.Equal("PASS", Row(good, "game.pops").Status);
        // A run of another checkout's game, or an older foot_run without its root, asks for one here.
        var elsewhere = Run_(0, 0);
        File.WriteAllText(elsewhere, File.ReadAllText(elsewhere).Replace(dir.Replace("\\", "\\\\"), "elsewhere"));
        Assert.Equal("LOOK", Row(Run(mesh, elsewhere), "game.slide").Status);
        // A run older than the character's files asks for another.
        var old = Run_(0, 0);
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-1));
        Assert.Equal("LOOK", Row(Run(mesh, old), "game.slide").Status);
    }
}

public class ReadyRowsTests(ScoreFixture made) : ReadyCases(made), IClassFixture<ScoreFixture>
{
    [Fact]
    public void EachMeasuredRowFailsOnAClipMadeBadForItAndPassesOnAStillOne()
    {
        var report = Run(Bad("ready_bad"));
        foreach (var check in new[] { "slide", "ground", "roll", "faces", "flicker", "body" })
            Assert.Equal("PASS", Row(report, $"clip.still.{check}").Status);
        Assert.Equal("FAIL", Row(report, "clip.turn.slide").Status);
        Assert.Contains("clip fix", Row(report, "clip.turn.slide").Fix);
        Assert.Equal("FAIL", Row(report, "clip.sink.ground").Status);
        Assert.Equal("FAIL", Row(report, "clip.wring.roll").Status);
        Assert.Contains("untwist --chain arm_r", Row(report, "clip.wring.roll").Fix);
        Assert.NotEqual("PASS", Row(report, "clip.mirror.faces").Status);
        Assert.NotEqual("PASS", Row(report, "clip.jerk.flicker").Status);
        Assert.Equal("FAIL", Row(report, "clip.swing.body").Status);
        Assert.Contains("rig fix", Row(report, "clip.swing.body").Fix);
        Assert.Equal("FAIL", Row(report, "clip.open.loop").Status);
        Assert.Equal("FAIL", Row(report, "clip.hit.marker.hit").Status);
        Assert.Contains("early", Row(report, "clip.hit.marker.hit").Text);
        Assert.Equal("PASS", Row(report, "clip.hit.marker.impact").Status);
        Assert.Equal("FAIL", Row(report, "clip.walk.direction").Status);
        Assert.Contains("direction=forward", Row(report, "clip.walk.direction").Fix);
        Assert.Equal("PASS", Row(report, "clip.strafe_left.direction").Status);
        // Rows a person looks at, and the game's without a run (`run` in art.cfg asks for one): LOOK; worst first; not ready.
        Assert.Equal("LOOK", Row(report, "look.clip.still").Status);
        Assert.Equal("LOOK", Row(report, "game.slide").Status);
        Assert.Equal("LOOK", Row(report, "look.range.10m").Status);
        Assert.False(report.Ready);
        Assert.Equal(report.Rows.Select(r => r.Order).Order(), report.Rows.Select(r => r.Order));
        Assert.DoesNotContain("total", Ready.Table(report, true), StringComparison.OrdinalIgnoreCase);
    }
}
