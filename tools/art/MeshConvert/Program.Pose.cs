//
//  `MeshConvert pose check`: does a body move as a body can, from the neck to the toes (Joints/,
//  README "Joints"). The fingers are `hand check`'s; the first-person arms' wrist and forearm are
//  `arms check`'s, put in the same table here.
//
//    pose check <mesh> [--clips a,b] [--pose rest|<clip>@<f>] [--guns a,b] [--from <folder>] [--top 40]
//               [--all 1] [--by-clip 1] [--sheet png] [--json f] [--limits 1] [--trace <clip> [--places a,b]]
//

using System.Text.Json;
using System.Text.Json.Nodes;
using MeshConvert.Arms;
using MeshConvert.AutoRig;
using MeshConvert.Hands;
using MeshConvert.Joints;
using NoZ;

namespace MeshConvert;

public static partial class Program
{
    private const string PoseUsage =
        "pose check <mesh> [--clips a,b] [--pose rest|<clip>@<frame>] [--guns a,b] [--from <folder>] [--top 40] [--all 1] [--by-clip 1] [--sheet out.png] [--json file] [--limits 1] [--trace <clip> [--places ankle,left knee]]\n" +
        "  every joint from the neck to the toes in every clip against what a body can do (exit 2 on a FAIL): the neck, the spine, the collar, the shoulder, the elbow,\n" +
        "  the forearm, the wrist, the hip, the knee, the ankle, the toes, and pops; any rigged character or kit with its clips; the first-person arms with each gun's\n" +
        "  clips, a table per clip from the fingertips to the elbow (hand check's and arms check's rows with these); --limits 1 prints every limit";

    private static int PoseCommand(string[] args) => args.Length == 0
        ? throw new ArgumentException(PoseUsage)
        : args[0] switch
        {
            "check" => PoseCheckCommand(args[1..]),
            _ => throw new ArgumentException(PoseUsage),
        };

    private static int PoseCheckCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (Num(opts, "limits", 0) != 0 && positional.Count == 0)
        {
            Log.Info(PoseScan.Limits().TrimEnd());
            return 0;
        }
        if (positional.Count != 1) throw new ArgumentException(PoseUsage);
        var mesh = positional[0];
        var only = Take(opts, "clips");
        var pose = Take(opts, "pose");
        var guns = Take(opts, "guns")?.Split(',', StringSplitOptions.RemoveEmptyEntries) ?? (IsArms(mesh) ? ArmsGuns(mesh) : []);
        var from = Take(opts, "from");
        var top = (int)Num(opts, "top", 40);
        var all = Num(opts, "all", 0) != 0;
        var byClip = Num(opts, "by-clip", 0) != 0;
        var sheet = Take(opts, "sheet");
        var json = Take(opts, "json");
        var trace = Take(opts, "trace");
        var tracePlaces = Take(opts, "places")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (trace != null) only = trace;
        if (Num(opts, "limits", 0) != 0) Log.Info(PoseScan.Limits().TrimEnd());
        NoMore(opts);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var rows = new List<HandRow>();
        var places = new List<PosePlace>();
        var wanted = only?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        BodyRig rig;
        var clipNames = new List<string>();
        var arms = IsArms(mesh) && pose == null;
        if (arms)
        {
            if (wanted != null) guns = [.. guns.Where(g => wanted.Any(c => ArmsScene.GunOf(c) == g))];
            rig = null!;
            foreach (var gun in guns)
            {
                var scene = ArmsScene.Load(mesh, gun);
                rig = PoseCheck.RigOf(scene);
                if (rig.Why.Length > 0) break;
                foreach (var name in scene.Clips())
                {
                    if (wanted != null && !wanted.Contains(name)) continue;
                    var game = scene.Clip(ArmsFile(scene, name, from));
                    var clip = HandCheck.ArmsClip(scene, name, game);
                    var found = PoseCheck.Arms(scene, name, clip);
                    var (left, right) = ArmScan.Clip(scene, game, ArmsIdle(scene, name, from), gaps: false);
                    PoseCheck.MarkSeen(found, left, right);
                    found.AddRange(PoseCheck.FromArmScan([.. ArmScan.Rows(name, "left", left), .. ArmScan.Rows(name, "right", right)], gun, mesh));
                    if (trace == name) Log.Info(PoseScan.Trace(rig, clip, tracePlaces));
                    var fingers = HandScan.Clip(HandCheck.RigOf(scene), clip, r => HandCheck.ShowArms(mesh, r));
                    rows.AddRange(found);
                    clipNames.Add(name);
                    Log.Info(PoseCheck.ClipTable(name, [.. found, .. fingers]).TrimEnd());
                    if (sheet != null) places.AddRange(found.Where(r => r.Status != "PASS" && !r.Rule.StartsWith("arms ", StringComparison.Ordinal)).Select(r => new PosePlace { Row = r, Clip = clip, Rig = rig, Scene = scene }));
                }
            }
            if (rig.Why.Length == 0) rows.InsertRange(0, PoseScan.Rest(rig, mesh));
        }
        else
        {
            var body = Rigged.Load(mesh);
            rig = BodyRig.Find(body.Bones);
            if (rig.Why.Length == 0)
            {
                var clips = pose != null ? [PoseCheck.Pose(body, pose)] : PoseCheck.Clips(body, only);
                foreach (var clip in clips)
                {
                    if (trace != null && clip.Name == trace) Log.Info(PoseScan.Trace(rig, clip, tracePlaces));
                    var found = PoseScan.Clip(rig, clip, r => PoseCheck.ShowMesh(mesh, r), againstRest: pose != "rest");
                    rows.AddRange(found);
                    clipNames.Add(clip.Name);
                    if (byClip) Log.Info(PoseCheck.ClipTable(clip.Name, found).TrimEnd());
                    if (sheet != null) places.AddRange(found.Where(r => r.Status != "PASS").Select(r => new PosePlace { Row = r, Clip = clip, Rig = rig, Body = body }));
                }
                if (pose == null) rows.InsertRange(0, PoseScan.Rest(rig, mesh));
            }
        }
        if (rig.Why.Length > 0)
        {
            Log.Info($"{Path.GetFileName(mesh)}: {rig.Why}: nothing to judge (PASS)");
            Log.Info($"RESULT {new JsonObject { ["mesh"] = mesh, ["fail"] = 0, ["look"] = 0, ["why"] = rig.Why }.ToJsonString()}");
            return 0;
        }
        rows = HandScan.Rank(rows);
        Log.Info(PoseScan.Table(rows, top, all).TrimEnd());
        Log.Info($"{clipNames.Count} clips or poses, {watch.Elapsed.TotalSeconds:0.0} s");
        var fails = rows.Count(r => r.Status == "FAIL");
        var looks = rows.Count(r => r.Status == "LOOK");
        if (sheet != null && places.Count > 0)
            foreach (var file in PoseSheet.Write(PoseSheet.Pick(places, Math.Min(top, 12)), sheet)) Log.Info($"sheet {file}");
        var result = new JsonObject { ["mesh"] = mesh, ["fail"] = fails, ["look"] = looks, ["seconds"] = Math.Round(watch.Elapsed.TotalSeconds, 1), ["faults"] = HandScan.FaultsJson(rows), ["rows"] = HandScan.Json(rows) };
        if (json != null) File.WriteAllText(json, result.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        return fails > 0 ? 2 : 0;
    }
}
