//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What a game makes of the arms after a clip: a turn shared between the shoulder, the upper arm, the elbow and the wrist
//  by the engine's ArmTurns3D, with the game's numbers from art.cfg:
//
//      [turns]
//      caps = Cap_L, Cap_R                 the bones that take the shoulder's share, left and right
//      twist = cap 0.45, arm 0.78
//      collar = up 32, aside 18
//      wrist = most 40, gives 0.35
//
//  A clip is posed so wherever it is shown or measured (Take.Sample). A take of the running game has it already. A model
//  has them from when it was made (Model.Turns), so that all that is kept of it goes with them, and a call beside others
//  is not told others half way.
//

using System.Numerics;
using System.Runtime.CompilerServices;
using MeshConvert.AutoRig;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed class Turns
{
    public readonly ArmTurns Numbers;
    public readonly string Said;                        // as art.cfg has it: with another one it is another Model
    private readonly string[] _caps;
    private readonly ConditionalWeakTable<SkinnedMesh, Rig> _rigs = [];

    private sealed record Rig(ArmTurnRig? Arms);

    private Turns(ArmTurns numbers, string[] caps, string said) => (Numbers, _caps, Said) = (numbers, caps, said);

    // A mesh that has no two arms is left as it is, and so is the twist of an arm without a cap.
    public bool Has(SkinnedMesh mesh) => On(mesh).Arms != null;

    public void Apply(SkinnedMesh mesh, JointPose[] pose)
    {
        if (On(mesh).Arms is { } arms) ArmTurns3D.Apply(arms, Numbers, pose, new Matrix4x4[pose.Length]);
    }

    private Rig On(SkinnedMesh mesh) => _rigs.GetValue(mesh, m => new Rig(ArmTurnRig.Of(m, Arm(m, "left", 0), Arm(m, "right", 1))));

    private ArmJoints Arm(SkinnedMesh mesh, string side, int cap)
    {
        int Joint(string name) => Array.FindIndex(mesh.JointNames, n => ClipNames.Canonical(n) == side + name);
        return new(Joint("arm"), Joint("forearm"), Joint("hand"), _caps.Length == 0 ? -1 : Array.FindIndex(mesh.JointNames, n => n[(n.LastIndexOf(':') + 1)..].Equals(_caps[cap], StringComparison.OrdinalIgnoreCase)));
    }

    public static string? SaidIn(PropertySet art) => art.GetKeys("turns").Any() ? string.Join('\n', art.GetKeys("turns").Select(k => $"{k} = {art.GetString("turns", k, "")}")) : null;

    // Null: the game leaves the arms as the clip has them.
    public static Turns? Of(PropertySet art)
    {
        if (SaidIn(art) is not { } said) return null;
        var turns = new ArmTurns();
        string[] caps = [];
        foreach (var key in art.GetKeys("turns"))
        {
            var words = art.GetString("turns", key, "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (key == "caps") caps = words.Length == 2 ? words : throw new ArtException("art.cfg [turns] caps: two bones, the left shoulder's and the right one's");
            else foreach (var word in words) turns = With(turns, key, word);
        }
        if (turns.Off) throw new ArtException("art.cfg [turns] says nothing: twist = cap 0.45, arm 0.78, or collar = up 32, aside 18, or wrist = most 40");
        if (turns.SharesTwist && caps.Length == 0) throw new ArtException("art.cfg [turns] twist: which bones are the shoulders' caps? caps = Cap_L, Cap_R");
        return new Turns(turns, caps, said);
    }

    private static ArmTurns With(ArmTurns turns, string key, string word)
    {
        var parts = word.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2 || !Text.Number(parts[1], out var value)) throw new ArtException($"art.cfg [turns] {key}: `{word}` is no name and number");
        return (key, parts[0]) switch
        {
            ("twist", "cap") => turns with { Cap = value },
            ("twist", "arm") => turns with { Upper = value },
            ("twist", "raised") => turns with { Raised = value },
            ("collar", "up") => turns with { Lift = value },
            ("collar", "from") => turns with { LiftFrom = value },
            ("collar", "to") => turns with { LiftAll = value },
            ("collar", "aside") => turns with { Aside = value },
            ("wrist", "most") => turns with { Wrist = value },
            ("wrist", "gives") => turns with { WristGives = value },
            ("wrist", "middle") => turns with { WristMiddle = value },
            ("wrist", "sure") => turns with { WristSure = value },
            ("wrist", "bends") => turns with { WristBends = value },
            ("wrist", "folds") => turns with { WristFolds = value },
            _ => throw new ArtException($"art.cfg [turns] {key}: what is `{word}`? caps = <left bone>, <right bone>; twist = cap, arm, raised; collar = up, from, to, aside; wrist = most, gives, middle, sure, bends, folds, each with its number"),
        };
    }
}
