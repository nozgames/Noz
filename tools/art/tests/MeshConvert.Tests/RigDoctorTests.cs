//
//  The checks that can fail (AutoRig/RigDoctor.cs, JointScan.cs) on the generated biped, rigged
//  twice: as the tool rigs it, and with both arm joints down at the armpit, where the arm leaves
//  the torso (the fault this was written for: a raised arm then turns about a point under the
//  shoulder's cap and the cap folds into the chest). The static rule fails the low joint and says
//  where to put it, a pose that collapses a shoulder cannot score well, the doctor names the joint,
//  the pose, the number and its limit, gives a command and a close-up, and its exit code says
//  fail. Then the commands beside it: `rig weight blend`, `rig carry`, the views by place.
//

using System.Numerics;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using Xunit;

namespace MeshConvert.Tests;

public sealed class ShoulderFixture
{
    public readonly string Static, Good, Low;
    public readonly Rigged GoodRig, LowRig;
    public readonly Vector3 LowJoint;

    public ShoulderFixture()
    {
        Static = TestPaths.Scratch("figure_static.mesh");
        File.WriteAllText(Static, BipedGen.Make().MeshText());
        Good = Path.Combine(Path.GetDirectoryName(Static)!, "figure.mesh");
        AutoRigger.Run(new RigOptions { In = Static, Out = Good });
        GoodRig = Rigged.Load(Good);

        Low = Copy(Good, "figure_low");
        var path = AutoRigger.RecipePathFor(Low);
        var recipe = Recipe.Read(path);
        var shape = ShoulderProbe.Run(GoodRig).First(r => r.Side == "Left").Shape;
        var low = shape.Start - shape.Down * (shape.Station - shape.Radius);
        low.Y = shape.Pit.Y - 0.08f * (shape.Top - shape.Pit.Y);
        LowJoint = low;
        recipe.Set("LeftArm", low, "set", locked: true);
        recipe.Set("RightArm", new Vector3(2 * GoodRig.Cx - low.X, low.Y, low.Z), "set", locked: true);
        File.WriteAllText(path, recipe.Write());
        AutoRigger.Run(new RigOptions { In = Low, Out = Low });
        LowRig = Rigged.Load(Low);
    }

    public static string Copy(string mesh, string name)
    {
        var copy = TestPaths.Scratch(name + ".mesh");
        File.Copy(mesh, copy);
        File.Copy(AutoRigger.RecipePathFor(mesh), AutoRigger.RecipePathFor(copy));
        File.Copy(mesh + ".meta", copy + ".meta");
        return copy;
    }
}

public abstract class RigDoctorCases(ShoulderFixture made)
{
    protected readonly ShoulderFixture figure = made;

    protected static JsonNode Pose(JsonObject run, string name) => run["poses"]!.AsArray().Single(p => (string)p!["name"]! == name)!;
}

public class RigDoctorTests(ShoulderFixture made) : RigDoctorCases(made), IClassFixture<ShoulderFixture>
{
    [Fact]
    public void TheCheckFailsAShoulderJointAtTheArmpitAndSaysWhereToPutIt()
    {
        Assert.Equal("pass", RigCheck.Run(figure.GoodRig).Single(r => r.Name == "shoulders in the cap").Status);

        var rule = RigCheck.Run(figure.LowRig).Single(r => r.Name == "shoulders in the cap");
        Assert.Equal("fail", rule.Status);
        Assert.True(rule.Value < RigCheck.ShoulderFailLow, $"the joint's rise reads {rule.Value:0.00}");
        Assert.Contains("LeftArm", rule.Detail);
        // The command it gives puts the joint where the fit's rule would: in the cap.
        Assert.StartsWith("MeshConvert rig joint ", rule.Fix);
        Assert.EndsWith("--mirror 1", rule.Fix);
        var numbers = rule.Fix![(rule.Fix.IndexOf(" LeftArm set ", StringComparison.Ordinal) + 13)..].Split(' ')[..3].Select(s => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var cap = figure.GoodRig.Head[figure.GoodRig.Need("LeftArm")];
        Assert.True((new Vector3(numbers[0], numbers[1], numbers[2]) - cap).Length() < 0.005f, $"the fix says {numbers[0]} {numbers[1]} {numbers[2]}, the fit put the joint at {cap}");
    }

    [Fact]
    public void ACollapsingShoulderCannotScoreWell()
    {
        var poses = PoseSet.Load(null);
        JsonObject good = PoseTest.Run(figure.GoodRig, poses), low = PoseTest.Run(figure.LowRig, poses);
        double goodOverhead = (double)Pose(good, "arms_overhead")["score"]!, lowOverhead = (double)Pose(low, "arms_overhead")["score"]!;
        Assert.True(goodOverhead >= 90, $"the figure as rigged scores {goodOverhead} with its arms overhead");
        Assert.True(lowOverhead <= 75, $"with its arm joints at the armpit the figure still scores {lowOverhead} with its arms overhead");
        // The pose names the joint that went, by its own volume.
        var worst = Pose(low, "arms_overhead")["jointWorst"]!;
        Assert.Contains((string)worst["joint"]!, new[] { "LeftArm", "RightArm" });
        Assert.True((double)worst["volume"]! < -DoctorLimits.VolumeFail, $"the worst joint's volume reads {(double)worst["volume"]!:0.00}");
        Assert.True(Math.Abs((double)Pose(good, "arms_overhead")["joints"]!["LeftArm"]!["volume"]!) < DoctorLimits.VolumeWarn);
        Assert.True((double)low["score"]! < (double)good["score"]! - 3);
        // A finger's joint is listed and never the pose's worst: a fist folds every one of them.
        Assert.Null(Pose(good, "fist")["jointWorst"]);
        Assert.NotNull(Pose(good, "fist")["joints"]!["LeftHandIndex2"]);
        // The comparison reads joint by joint.
        var compare = PoseTest.Compare(JsonNode.Parse(good.ToJsonString())!, JsonNode.Parse(low.ToJsonString())!);
        Assert.Contains("LeftArm", compare);
    }

    [Fact]
    public void TheDoctorNamesTheJointThePoseTheNumberAndACommand()
    {
        var options = new DoctorOptions { Poses = PoseSet.Load(null), Clips = false };
        var report = RigDoctor.Run(figure.LowRig, options);
        Assert.True(report.Fails >= 2);

        // First the cause (the joint's place), then what it does in a pose.
        var place = report.Faults.First(f => f.Kind == "check" && f.Text.StartsWith("shoulders in the cap", StringComparison.Ordinal));
        Assert.Equal("fail", place.Level);
        Assert.Equal("LeftArm", place.Joint);
        Assert.Contains("rig joint", place.Fix);
        var volume = report.Faults.First(f => f.Kind == "volume" && f.Joint is "LeftArm" or "RightArm");
        Assert.Equal("fail", volume.Level);
        Assert.Equal("arms_overhead", volume.Where);
        Assert.True(volume.Value < -DoctorLimits.VolumeFail);
        Assert.Equal(DoctorLimits.VolumeFail, volume.Limit);
        Assert.Contains("the same", volume.Text);                       // its mirror twin on the same line
        Assert.Contains("rig joint", volume.Fix);                       // the joint's place before any weight
        Assert.True(report.Faults.IndexOf(place) < report.Faults.IndexOf(volume));
        Assert.True((volume.At - figure.LowRig.Head[figure.LowRig.Need(volume.Joint)]).Length() < 0.5f);
        // The hard case is measured and never fails.
        Assert.DoesNotContain(report.Faults, f => f.Level == "fail" && f.Where.Contains("hard", StringComparison.Ordinal));
        Assert.DoesNotContain(report.Faults, f => f.Level == "fail" && f.Joint.Contains("Hand", StringComparison.Ordinal) && f.Kind != "check");

        // For agents: the same list as JSON, each fault with the command that shows its spot.
        var json = RigDoctor.Json(figure.LowRig, report);
        Assert.Equal(report.Fails, (int)json["fails"]!);
        var entry = json["faults"]!.AsArray().First(f => (string)f!["kind"]! == "volume")!;
        Assert.Equal("arms_overhead", (string)entry["where"]!);
        Assert.Contains("rig shot", (string)entry["shot"]!);
        Assert.Contains("--pose arms_overhead", (string)entry["shot"]!);
        Assert.Contains("--view at:", (string)entry["shot"]!);
        Assert.NotNull(json["joints"]!["LeftArm"]!["volume"]!["value"]);
        Assert.Equal(DoctorLimits.VolumeFail, (float)json["limits"]!["volume"]![1]!);

        // For people: one sheet of crops, the worst first.
        var sheet = RigDoctor.Sheet(figure.LowRig, report, 4);
        Assert.True(sheet.W > 400 && sheet.H > 400);
        Assert.True(volume.Crop >= 0);

        // The figure as rigged: no joint fails in any pose (what fails on it are static rules about its mitten hands).
        var good = RigDoctor.Run(figure.GoodRig, options);
        Assert.DoesNotContain(good.Faults, f => f.Level == "fail" && f.Kind != "check");
        Assert.DoesNotContain(good.Faults, f => f.Text.StartsWith("shoulders in the cap", StringComparison.Ordinal));
        // One joint alone: the static rules are left out.
        var one = RigDoctor.Run(figure.LowRig, new DoctorOptions { Poses = options.Poses, Clips = false, Static = false, Only = ["LeftArm"] });
        Assert.All(one.Faults, f => Assert.Equal("LeftArm", f.Joint));
        Assert.Contains(one.Faults, f => f.Kind == "volume" && f.Level == "fail");
    }

    [Fact]
    public void TheDoctorsExitCodeSaysFail()
    {
        var json = TestPaths.Scratch("doctor.json");
        var sheet = Path.ChangeExtension(json, ".png");
        Assert.Equal(2, Program.Main(["rig", "doctor", figure.Low, "--check", "0", "--json", json, "--sheet", sheet]));
        Assert.True(File.Exists(sheet));
        var faults = JsonNode.Parse(File.ReadAllText(json))!["faults"]!.AsArray();
        Assert.Contains(faults, f => (string)f!["level"]! == "fail" && (string)f["kind"]! == "volume" && (string)f["where"]! == "arms_overhead");
        Assert.Equal(0, Program.Main(["rig", "doctor", figure.Good, "--check", "0"]));
        Assert.Equal(2, Program.Main(["rig", "doctor", figure.Low]));
    }

    [Fact]
    public void AClipsFramesAreJudgedLikeThePoses()
    {
        // The figure raises its arms in a clip of its own: the frame where the shoulder goes is named.
        var mesh = ShoulderFixture.Copy(figure.Low, "figure_clip");
        var rig = Rigged.Load(mesh);
        var pose = PoseSet.Load(null).Single(p => p.Name == "arms_overhead");
        Assert.Equal(0, Program.Main(["rig", "rom", mesh]));
        var report = RigDoctor.Run(Rigged.Load(mesh), new DoctorOptions { Poses = [], Clips = true, Static = false });
        Assert.Single(report.Clips);
        var fault = report.Faults.First(f => f.Kind == "volume" && f.Level == "fail");
        Assert.StartsWith("rom:", fault.Where);
        Assert.NotNull(pose);
        Assert.True(rig.Bones.Count > 0);
    }

    [Fact]
    public void WeightBlendWidensTheHandoverAcrossAJoint()
    {
        var mesh = ShoulderFixture.Copy(figure.Good, "figure_blend");
        var before = Rigged.Load(mesh);
        int knee = before.Need("LeftLeg"), thigh = before.Need("LeftUpLeg");
        var zone = JointScan.Zones(before).Single(z => z.Name == "LeftLeg");
        const float width = 0.16f;
        Assert.Equal(0, Program.Main(["rig", "weight", mesh, "blend", "--bone", "LeftLeg", "--width", "0.16"]));
        var after = Rigged.Load(mesh);
        Assert.Contains("edit blend bone=LeftLeg width=0.16", File.ReadAllText(AutoRigger.RecipePathFor(mesh)));

        static float Of(Rigged rig, int vertex, int bone) => rig.W[vertex].Where(w => w.Bone == bone).Sum(w => w.W);
        Vector3 joint = before.Head[knee], up = Vector3.Normalize(before.Head[thigh] - joint), down = Vector3.Normalize(before.Tail[knee] - joint);
        var across = Vector3.Normalize(down - up);
        int changed = 0, inBand = 0;
        for (var v = 0; v < before.W.Length; v++)
        {
            var p = before.Mesh.P[v];
            if ((p - joint).Length() > zone.Radius * 2) continue;
            float pair = Of(before, v, knee) + Of(before, v, thigh), pairAfter = Of(after, v, knee) + Of(after, v, thigh);
            // The two bones' share of the vertex is kept; only how they split it changes.
            Assert.True(MathF.Abs(pair - pairAfter) < 0.02f, $"vertex {v}: the pair held {pair:0.00}, now {pairAfter:0.00}");
            if (pair < 0.9f) continue;
            var d = Vector3.Dot(p - joint, across);
            var share = Of(after, v, knee) / pairAfter;
            if (MathF.Abs(d) < width * 0.45f)
            {
                inBand++;
                var t = Math.Clamp(d / width + 0.5f, 0, 1);
                Assert.True(MathF.Abs(share - t * t * (3 - 2 * t)) < 0.08f, $"vertex {v}, {d * 100:0.0} cm past the joint: the lower bone has {share:0.00}");
            }
            if (MathF.Abs(Of(before, v, knee) - Of(after, v, knee)) > 0.02f) changed++;
        }
        Assert.True(inBand >= 8, $"{inBand} vertices in the band");
        Assert.True(changed >= 8, $"{changed} vertices changed");
        // The step across one edge is smaller, and the other side got the same.
        var zoneAfter = JointScan.Zones(after).Single(z => z.Name == "LeftLeg");
        Assert.True(zoneAfter.Jump < zone.Jump, $"the weight's largest step across an edge was {zone.Jump:0.00}, now {zoneAfter.Jump:0.00}");
        Assert.Equal(zoneAfter.Jump, JointScan.Zones(after).Single(z => z.Name == "RightLeg").Jump, 2);
        Assert.All(after.W, w => Assert.Equal(1f, w.Sum(x => x.W), 2));
    }

    [Fact]
    public void CarryPutsBonesAndWeightsIntoAFileWithTheSameVertices()
    {
        // A copy that went its own way with the old joints: it keeps what else it holds.
        var into = ShoulderFixture.Copy(figure.Low, "figure_trial");
        File.WriteAllText(into, File.ReadAllText(into).TrimEnd() + "\nsockets {\n    socket hand_r bone=\"mixamorig:RightHand\" { position 0 0 0; rotation 0 0 0 }\n}\n");
        var text = File.ReadAllText(into);
        Assert.Equal(0, Program.Main(["rig", "carry", figure.Good, into]));
        Rigged good = figure.GoodRig, carried = Rigged.Load(into);
        Assert.Equal(good.Bones.Count, carried.Bones.Count);
        for (var b = 0; b < good.Bones.Count; b++) Assert.True((good.Head[b] - carried.Head[b]).Length() < 1e-4f, good.Short[b]);
        for (var v = 0; v < good.W.Length; v += 7)
        {
            Assert.Equal(good.W[v].Length, carried.W[v].Length);
            for (var k = 0; k < good.W[v].Length; k++)
            {
                Assert.Equal(good.Short[good.W[v][k].Bone], carried.Short[carried.W[v][k].Bone]);
                Assert.Equal(good.W[v][k].W, carried.W[v][k].W, 3);
            }
        }
        var now = File.ReadAllText(into);
        Assert.Contains("socket hand_r", now);
        static string Faces(string t) => t[t.IndexOf("\nfaces", StringComparison.Ordinal)..t.IndexOf("\n}", t.IndexOf("\nfaces", StringComparison.Ordinal), StringComparison.Ordinal)];
        Assert.Equal(Faces(text), Faces(now));
        // Carried twice: nothing moves.
        Assert.Equal(0, Program.Main(["rig", "carry", figure.Good, into]));
        Assert.Equal(now, File.ReadAllText(into));

        // The result says what moved: the arm joints, so the target's clips need making again.
        var result = RigCarry.Run(figure.Good, ShoulderFixture.Copy(figure.Low, "figure_moved"));
        Assert.Equal(good.W.Length, result.ByIndex + result.ByPlace);
        Assert.Contains("Arm", result.MovedBone);
        Assert.True(result.Moved > 0.02f);

        // Not the same vertices: refused, and the file is left alone.
        var other = TestPaths.Scratch("other.mesh");
        File.WriteAllText(other, "version 1\npalette palette\nvertices {\n    v 0 1 0\n    v 0.1 1 0\n    v 0 1.1 0\n}\nfaces {\n    f 0 1 2 gradient=stone_grey\n}\n");
        Assert.Throws<ArgumentException>(() => RigCarry.Run(figure.Good, other));
        Assert.Equal(1, Program.Main(["rig", "carry", figure.Good, other]));
        // The same count with one vertex somewhere else: refused too, naming the vertex.
        var bent = ShoulderFixture.Copy(figure.Low, "figure_bent");
        var bentText = File.ReadAllText(bent);
        var first = bentText.IndexOf("    v ", bentText.IndexOf("vertices {", StringComparison.Ordinal), StringComparison.Ordinal);
        bentText = bentText[..(first + 6)] + "5" + bentText[bentText.IndexOf(' ', first + 6)..];
        File.WriteAllText(bent, bentText);
        var refusal = Assert.Throws<ArgumentException>(() => RigCarry.Run(figure.Good, bent));
        Assert.Contains("vertex 0", refusal.Message);
        Assert.Equal(bentText, File.ReadAllText(bent));
    }

    [Fact]
    public void ViewsByPlaceAndTheShoulderCloseUps()
    {
        var rig = figure.GoodRig;
        var joint = rig.Head[rig.Need("LeftArm")];
        foreach (var name in new[] { "shoulder_l", "shoulder_l_back", "shoulder_l_side", "shoulder_l_top", "shoulder_r", "shoulder_r_back" })
        {
            var view = RigRender.NamedView(rig, name);
            var side = name.Contains("_r", StringComparison.Ordinal) ? new Vector3(2 * rig.Cx - joint.X, joint.Y, joint.Z) : joint;
            Assert.True((view.Centre!.Value - side).Length() < 0.2f * rig.Mesh.H, $"{name} looks at {view.Centre}, the joint is at {side}");
        }
        var at = RigRender.NamedView(rig, FormattableString.Invariant($"at:{joint.X},{joint.Y},{joint.Z}:back:0.2"));
        Assert.True((at.Centre!.Value - joint).Length() < 1e-3f);
        var shot = RigRender.Shot(rig, at, new ShotOptions { Width = 160, Height = 160 });
        Assert.Equal(160, shot.W);
        Assert.Throws<ArgumentException>(() => RigRender.NamedView(rig, "at:1,2"));
        var sheet = RigSheets.Shoulders(figure.LowRig, PoseSet.Load(null), rig, ["armpit", "cap"]);
        Assert.True(sheet.W > sheet.H / 4);
    }

    [Fact]
    public void ARaisedArmOnALowJointFoldsWhereTheGoodOneDoesNot()
    {
        var options = new DoctorOptions { Poses = PoseSet.Load(null), Clips = false, Static = false, Only = ["LeftArm"] };
        DoctorReport low = RigDoctor.Run(figure.LowRig, options), good = RigDoctor.Run(figure.GoodRig, options);
        JointWorst lowArm = low.Joints["LeftArm"], goodArm = good.Joints["LeftArm"];
        // Edges folded in (a crease) and out (a ridge: a shelf or a lobe) that are not folded at rest, in arm radii of length.
        Assert.True(lowArm.Crease.Value + lowArm.Ridge.Value > goodArm.Crease.Value + goodArm.Ridge.Value + 1f,
            $"low {lowArm.Crease.Value:0.0}+{lowArm.Ridge.Value:0.0}, good {goodArm.Crease.Value:0.0}+{goodArm.Ridge.Value:0.0}");
        var json = RigDoctor.Json(figure.LowRig, low);
        Assert.Equal(DoctorLimits.RidgeWarn, (float)json["limits"]!["ridge"]!);
        Assert.NotNull(json["joints"]!["LeftArm"]!["ridge"]);
        // A fold never fails a rig on its own: it is the eye's measure, and the references have long ones in their swings.
        Assert.DoesNotContain(low.Faults, f => f.Kind is "crease" or "ridge" && f.Level == "fail");
    }

    [Fact]
    public void TheCropFolderHoldsThisRunsFaultsOnly()
    {
        var dir = Path.Combine(Path.GetDirectoryName(figure.Low)!, "crops_once");
        Directory.CreateDirectory(dir);
        string stale = Path.Combine(dir, "07_Stale_volume.png"), other = Path.Combine(dir, "notes.png");
        File.WriteAllText(stale, "x");
        File.WriteAllText(other, "x");
        var report = RigDoctor.Run(figure.LowRig, new DoctorOptions { Poses = PoseSet.Load(null), Clips = false, Static = false, Only = ["LeftArm"] });
        RigDoctor.Crops(figure.LowRig, report, dir, 3, 160);
        var wrote = report.Faults.Count(f => f.CropFile != null);
        Assert.True(wrote >= 1 && wrote <= 3);
        Assert.False(File.Exists(stale));
        Assert.True(File.Exists(other));
        foreach (var fault in report.Faults.Where(f => f.CropFile != null)) Assert.True(File.Exists(fault.CropFile), fault.CropFile);
        Assert.Equal(wrote, Directory.GetFiles(dir, "??_*_*.png").Length);
        // One small picture a fault, and its path in the JSON beside the fault it belongs to.
        var first = RigDoctor.Json(figure.LowRig, report)["faults"]!.AsArray()[0]!;
        Assert.Equal(report.Faults[0].CropFile, (string)first["crop"]!);
    }

    [Fact]
    public void VersusTakesAClipsFrameAndAViewByPlace()
    {
        string a = ShoulderFixture.Copy(figure.Good, "versus_a"), b = ShoulderFixture.Copy(figure.Low, "versus_b");
        Assert.Equal(0, Program.Main(["rig", "rom", a]));
        Assert.Equal(0, Program.Main(["rig", "rom", b]));
        var joint = figure.GoodRig.Head[figure.GoodRig.Need("LeftArm")];
        var place = FormattableString.Invariant($"at:{joint.X:0.###},{joint.Y:0.###},{joint.Z:0.###}");
        var sheet = Path.Combine(Path.GetDirectoryName(a)!, "versus_frames.png");
        // Shots split on ';' so a view by place keeps its commas; <clip>@<frame> is a frame of each mesh's own clip.
        Assert.Equal(0, Program.Main(["rig", "versus", "good=" + a, "low=" + b, "--shots", $"arms_overhead:{place}:front:0.3; rom@1:joint:LeftArm:back; rom@1:{place}:0.7,0.3,0.6:0.3", "--size", "120", "--out", sheet]));
        Assert.True(new FileInfo(sheet).Length > 1000);
        Assert.NotEqual(0, Program.Main(["rig", "versus", "good=" + a, "low=" + b, "--shots", "nosuchclip@1:joint:LeftArm:back", "--out", sheet]));
    }
    [Fact]
    public void ARollPastWhatAJointDoesIsTheClipsNotTheRigs()
    {
        var mesh = ShoulderFixture.Copy(figure.Good, "figure_roll");
        var poses = TestPaths.Scratch("roll.kdl");
        // The forearm rolled 150 degrees about its own length at the elbow (the figure's arms hang 46 degrees under level).
        File.WriteAllText(poses, "version 1\npose rest\npose forearm_roll {\n    turn LeftForeArm 0.695 -0.719 0 150\n}\n");
        var set = PoseSet.Load(poses);
        var rig = Rigged.Load(mesh);
        // As a pose: the pose's fault, a warning however large, never a failure of the rig, and no command offered against the rig.
        var report = RigDoctor.Run(rig, new DoctorOptions { Poses = set, Clips = false, Static = false, Only = ["LeftForeArm"] });
        var fault = report.Faults.Single(f => f.Kind == "volume");
        Assert.Equal("pose", fault.Blame);
        Assert.Equal("warn", fault.Level);
        Assert.True(MathF.Abs(fault.Value) > DoctorLimits.VolumeFail, $"{fault.Value}");
        Assert.Contains("about its own length", fault.Text);
        Assert.Equal("", fault.Fix);
        Assert.Contains("pose's to change", fault.Advice);
        Assert.Equal(0, report.Fails);
        // Not in the joint's own worst case (what `rig tune` works against), kept beside it.
        Assert.Equal(0f, report.Joints["LeftForeArm"].Volume.Value);
        Assert.True(MathF.Abs(report.Joints["LeftForeArm"].Twisted.Value) > DoctorLimits.VolumeFail);
        // As a clip's frame: the clip's. The JSON says whose, and the exit code is not the rig's failure.
        Assert.Equal(0, Program.Main(["rig", "rom", mesh, "--poses", poses]));
        var clip = RigDoctor.Run(Rigged.Load(mesh), new DoctorOptions { Poses = [], Clips = true, Static = false, Only = ["LeftForeArm"] });
        Assert.Equal("clip", clip.Faults.Single(f => f.Kind == "volume").Blame);
        var json = RigDoctor.Json(rig, clip);
        Assert.Contains(json["faults"]!.AsArray(), f => (string)f!["blame"]! == "clip" && (string)f["kind"]! == "volume");
        Assert.True((int)json["notTheRigs"]! >= 1);
        Assert.Equal(0, Program.Main(["rig", "doctor", mesh, "--joint", "LeftForeArm"]));
        // A turn past the joint's range is the same kind of fault: a wrist turns 100 degrees at most, a finger is not judged.
        Assert.Equal(100, DoctorLimits.Turn("RightHand"));
        Assert.Equal(155, DoctorLimits.Turn("LeftLeg"));
        Assert.Equal(180, DoctorLimits.Turn("LeftHandIndex1"));
    }
}

public class RigTuneTests(ShoulderFixture made) : RigDoctorCases(made), IClassFixture<ShoulderFixture>
{
    [Fact]
    public void TuneTriesSettingsKeepsWhatHelpsAndWritesOnlyWhenTold()
    {
        var mesh = ShoulderFixture.Copy(figure.Low, "figure_tune");
        var before = File.ReadAllBytes(mesh);
        var recipeBefore = File.ReadAllText(AutoRigger.RecipePathFor(mesh));
        var poses = PoseSet.Load(null).Where(p => p.Name is "rest" or "arms_overhead" or "arms_forward" or "t_pose").ToList();
        var options = new TuneOptions { Mesh = mesh, Joints = ["RightArm"], Knobs = ["place"], Poses = poses, Seconds = 600 };
        var result = RigTune.Run(options);
        // One of a mirrored pair stands for both. The joint at the armpit is moved, and nothing is written.
        Assert.Equal(["LeftArm", "RightArm"], result.Joints.Order());
        Assert.Contains(result.Tries, t => t.Knob == "place" && t.Value.StartsWith("up", StringComparison.Ordinal));
        Assert.Contains(result.Tries, t => t.Kept);
        Assert.True(result.After["LeftArm"].Cost < result.Before["LeftArm"].Cost - RigTune.Better, $"{result.Before["LeftArm"].Cost} to {result.After["LeftArm"].Cost}");
        Assert.NotEmpty(result.Commands);
        Assert.All(result.Commands, c => Assert.Contains("rig joint", c));
        Assert.Contains("--mirror 1", result.Commands[0]);
        Assert.True(result.Moved);
        Assert.False(result.Written);
        Assert.Equal(before, File.ReadAllBytes(mesh));
        Assert.Equal(recipeBefore, File.ReadAllText(AutoRigger.RecipePathFor(mesh)));
        // A setting not kept says why: no better, or what it would have made worse.
        Assert.All(result.Tries.Where(t => !t.Kept), t => Assert.True(t.Verdict.StartsWith("no better", StringComparison.Ordinal) || t.Verdict.StartsWith("refused", StringComparison.Ordinal), t.Verdict));
        // Told to write: the same things tried in the same order with the same verdicts, the recipe holds
        // the setting (a locked joint, placed by tune), and the mesh is what the result measured.
        options.Write = true;
        var written = RigTune.Run(options);
        Assert.Equal(result.Tries.Select(t => $"{t.Knob} {t.Value}: {t.Verdict}"), written.Tries.Select(t => $"{t.Knob} {t.Value}: {t.Verdict}"));
        Assert.Equal(result.Commands, written.Commands);
        Assert.True(written.Written);
        var joint = Recipe.Read(AutoRigger.RecipePathFor(mesh)).Find("LeftArm")!;
        Assert.True(joint.Locked);
        Assert.Equal("tune", joint.By);
        var now = RigDoctor.Run(Rigged.Load(mesh), new DoctorOptions { Poses = poses, Clips = false, Static = false, Only = ["LeftArm"] });
        Assert.Equal(written.After["LeftArm"].Volume.Value, now.Joints["LeftArm"].Volume.Value, 3);
    }

    [Fact]
    public void TuneKeepsToItsTimeSaysSoAndRefusesAMeshWithoutARecipe()
    {
        var mesh = ShoulderFixture.Copy(figure.Low, "figure_tune_cut");
        string json = Path.ChangeExtension(mesh, ".tune.json"), sheet = Path.ChangeExtension(mesh, ".tune.png");
        // No time: nothing tried, and said so. The joint still fails, so the exit code is 2; the whole result is in the JSON.
        Assert.Equal(2, Program.Main(["rig", "tune", mesh, "--joint", "LeftArm", "--seconds", "0", "--json", json, "--sheet", sheet]));
        var result = JsonNode.Parse(File.ReadAllText(json))!;
        Assert.True((bool)result["cutShort"]!);
        Assert.Equal(0, (int)result["tried"]!);
        Assert.Equal("nothing better", (string)result["result"]!);
        Assert.Empty(result["commands"]!.AsArray());
        Assert.True((bool)result["before"]!["LeftArm"]!["fails"]!);
        Assert.Contains(result["notes"]!.AsArray(), n => ((string)n!).Contains("time limit", StringComparison.Ordinal));
        Assert.Equal(Path.GetFullPath(sheet).Replace(Path.DirectorySeparatorChar, '/'), (string)result["sheet"]!);
        Assert.True(new FileInfo(sheet).Length > 1000);
        // No joint named: the joints the doctor fails.
        var failing = RigTune.Run(new TuneOptions { Mesh = mesh, Poses = PoseSet.Load(null), Seconds = 0 });
        Assert.Contains("LeftArm", failing.Joints);
        // A mesh without its recipe (a character the rig was carried into) is not tuned: the body is.
        var bare = TestPaths.Scratch("figure_bare.mesh");
        File.Copy(figure.Good, bare);
        File.Copy(figure.Good + ".meta", bare + ".meta");
        Assert.Contains("rig carry", Assert.Throws<ArgumentException>(() => RigTune.Run(new TuneOptions { Mesh = bare })).Message);
        Assert.Equal(1, Program.Main(["rig", "tune", bare]));
    }
}
