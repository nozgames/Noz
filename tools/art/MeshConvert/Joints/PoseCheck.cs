//
//  Where bodies come from for `pose check`: a rigged character's clips as the game plays them
//  (ScoreClips), the first-person arms with each gun's clips, a clip frame or the rest as a pose.
//  And the call another tool makes: `arms check` (the joint table from the fingertips to the elbow).
//

using System.Numerics;
using MeshConvert.Arms;
using MeshConvert.AutoRig;
using MeshConvert.Hands;

namespace MeshConvert.Joints;

public static class PoseCheck
{
    // On the first-person arms: what `arms check` already measures (ArmScan), not measured again;
    // and the collar and the shoulder, whole places: the camera's arms have no body round them (the
    // shoulders sit where the view's framing puts them, never seen), so only the elbow, the forearm
    // and the wrist are a person's here.
    public static readonly HashSet<string> ArmsCovered = ["wrist.bend", "wrist.back", "wrist.thumb", "wrist.little", "forearm.up", "forearm.down", "elbow.bend", "collar", "shoulder"];

    // ArmScan's rows in the joint table's words.
    private static readonly Dictionary<string, (string Place, string Words)> ArmWords = new()
    {
        ["flex+"] = ("wrist", "wrist bent toward the palm"), ["flex-"] = ("wrist", "wrist bent back"),
        ["dev+"] = ("wrist", "wrist bent toward the thumb"), ["dev-"] = ("wrist", "wrist bent toward the little finger"),
        ["wring"] = ("wrist", "hand rolled on the forearm's bone (the mesh wrings at the wrist)"), ["roll"] = ("elbow", "forearm rolled on the upper arm's bone (the mesh wrings at the elbow)"),
        ["elbow"] = ("elbow", "elbow bent"), ["turn+"] = ("forearm", "forearm turned palm up"), ["turn-"] = ("forearm", "forearm turned palm down"),
        ["kink cm"] = ("hand", "hand's path kinks (cm off the way between its neighbouring frames)"), ["kink deg"] = ("hand", "hand's turn kinks (degrees off the way between its neighbouring frames)"),
        ["blend cm"] = ("hand", "gun or hand thrown off the straight way in the game's blend to the idle (cm)"),
    };

    private static readonly Dictionary<ArmsScene, BodyRig> ArmsRigs = new(ReferenceEqualityComparer.Instance);

    public static BodyRig RigOf(ArmsScene scene)
    {
        lock (ArmsRigs)
        {
            if (!ArmsRigs.TryGetValue(scene, out var rig)) ArmsRigs[scene] = rig = BodyRig.Find(scene.Bones);
            return rig;
        }
    }

    public static string ShowArms(string mesh, HandRow r) => $"MeshConvert arms shot {Q(mesh)} {r.Clip}_{r.Frame}.png --clip {r.Clip}@{r.Frame} --views eye";

    public static string ShowMesh(string mesh, HandRow r) =>
        r.Clip == "rest" ? $"art look {Q(mesh)}" : $"art look {Q(mesh)} \"shots={r.Clip}:{r.Frame} front; {r.Clip}:{r.Frame} {(r.Hand.Length > 0 ? r.Hand : "right")}\"";

    private static string Q(string path) => path.Contains(' ') ? $"\"{path}\"" : path;

    // One first-person clip: its arms' joints (what ArmScan does not measure).
    public static List<HandRow> Arms(ArmsScene scene, string name, HandClip clip) =>
        PoseScan.Clip(RigOf(scene), clip, r => ShowArms(scene.Path, r), skip: ArmsCovered);

    // ArmScan's warnings and fails as rows of the joint table.
    public static List<HandRow> FromArmScan(IEnumerable<ArmRow> rows, string gun, string mesh) =>
    [
        .. rows.Where(r => r.Level != "pass").Select(r =>
        {
            var (place, words) = ArmWords.TryGetValue(r.What, out var w) ? w : ("arm", r.What);
            var (look, fail) = ArmScan.Limits[r.What];
            var cm = r.What.EndsWith(" cm", StringComparison.Ordinal);
            var row = new HandRow
            {
                Clip = r.Clip, Gun = gun, Hand = r.Side, Finger = place, Rule = $"arms {r.What}", Status = r.Level == "fail" ? "FAIL" : "LOOK",
                Value = r.Value, Look = look, Fail = fail, Unit = cm ? "cm" : "deg", Frame = r.Frame, First = r.Frame, Last = r.Frame, Frames = r.Frames, Run = 1, Held = r.Frames >= 3,
                Text = $"{words} {r.Value:0.#}{(cm ? " cm" : " degrees")} (arms check){(r.Seen ? "" : ", off the screen")}",
            };
            row.Score = (r.Value - look) / MathF.Max(1, fail - look) * (row.Held ? 2 : 1) + MathF.Min(r.Frames, 30) * 0.02f;
            row.Show = $"MeshConvert arms check {Q(mesh)} --trace {r.Clip}";
            return row;
        }),
    ];

    // The first-person arms: a row whose joint is off the screen at its frame says so (ArmScan's
    // Seen and ElbowSeen); what nobody sees matters less, but stays told.
    public static void MarkSeen(IEnumerable<HandRow> rows, ArmFrame[] left, ArmFrame[] right)
    {
        foreach (var r in rows)
        {
            var frames = r.Hand == "left" ? left : r.Hand == "right" ? right : null;
            if (frames == null || r.Frame >= frames.Length || r.Rule.StartsWith("arms ", StringComparison.Ordinal)) continue;
            var seen = r.Finger == "elbow" ? frames[r.Frame].ElbowSeen : frames[r.Frame].Seen;
            if (!seen) r.Text += ", off the screen";
        }
    }

    // The arms' elbow, forearm and wrist FAILs make `arms check` exit 2, as the fingers' do.
    public static int ArmsFails(IEnumerable<HandRow> rows) => rows.Count(r => r.Status == "FAIL" && !r.Rule.StartsWith("arms ", StringComparison.Ordinal));

    // The fingertip-to-elbow table of one clip, worst first: the fingers (hand check), the wrist,
    // forearm and elbow (arms check's and pose check's).
    public static string ClipTable(string clip, IEnumerable<HandRow> rows, int top = 8)
    {
        var mine = HandScan.Rank(rows.Where(r => r.Clip == clip && r.Status != "PASS")).ToList();
        if (mine.Count == 0) return $"{clip}: every joint within what an arm can do\n";
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"{clip}: {mine.Count(r => r.Status == "FAIL")} FAIL, {mine.Count(r => r.Status == "LOOK")} LOOK");
        foreach (var r in mine.Take(top))
        {
            var unit = r.Unit switch { "%" => "%", "cm" => " cm", _ => " degrees" };
            var place = r.Joint.Length > 0 && r.Rule != "pop" ? $"{r.Hand} {r.Finger}, {r.Joint}" : $"{r.Hand} {r.Finger}";
            sb.AppendLine($"  {r.Status,-5} {place,-26} @{r.Frame,-4} {r.Text} (look {r.Look:0.#}, fail {(float.IsInfinity(r.Fail) ? "never" : r.Fail.ToString("0.#"))}{unit})");
        }
        if (mine.Count > top) sb.AppendLine($"  ... {mine.Count - top} more");
        return sb.ToString();
    }

    // A rigged character's clips (all, or `only`), as the game plays them.
    public static List<HandClip> Clips(Rigged rig, string? only) => HandCheck.Clips(rig, only);

    // Poses that are not a clip: `rest`, `<clip>@<frame>`, the kit's (stand, crouch, run, swing, throw).
    public static HandClip Pose(Rigged rig, string pose) => PoseKit.Names.Contains(pose)
        ? new HandClip { Name = pose, Owner = rig.Path, World = [PoseKit.Make(BodyRig.Find(rig.Bones), pose)] }
        : HandCheck.Pose(rig, pose);

    // The bone whose turn a rule reads (the child of the joint).
    public static int JointBone(BodyRig rig, HandRow r)
    {
        var limb = r.Hand == "left" ? rig.Left : r.Hand == "right" ? rig.Right : null;
        var place = r.Rule == "pop" ? r.Finger : r.Rule.Split('.')[0];
        return place switch
        {
            "neck" or "turn" => rig.Head >= 0 ? rig.Neck >= 0 ? rig.Neck : rig.Head : -1,
            "spine" => rig.SpineChain.Length > 1 ? rig.SpineChain[1] : rig.Chest,
            "collar" => limb?.Collar ?? -1,
            "shoulder" => limb?.Upper ?? -1,
            "elbow" => limb?.Fore ?? -1,
            "forearm" or "wrist" => limb?.Hand ?? -1,
            "hip" => limb?.Thigh ?? -1,
            "knee" => r.Rule == "knee.foot" ? limb?.Foot ?? -1 : limb?.Shin ?? -1,
            "ankle" => limb?.Foot ?? -1,
            "toes" => limb?.Toe ?? -1,
            _ => -1,
        };
    }
}
