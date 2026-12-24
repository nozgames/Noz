//
//  What a person's joints can do, from the neck to the toes, as limits: LOOK past the first number
//  (past the comfortable or usual range: strained, a caricature), FAIL past the second (past what
//  a body can do: a joint broken or out of its socket). Degrees, read as the anatomy names them.
//  The sources of each are in README "Joints" (AAOS and AMA goniometry, the
//  CDC's normal range of motion study, the wrist's motion envelope, the shoulder's rhythm, the
//  straight leg raise, the weight-bearing lunge). The fingers are Hands/HandLimits.
//

namespace MeshConvert.Joints;

public sealed record PoseLimit(string Id, float Look, float Fail, string Unit, string What);

public static class PoseLimits
{
    public const float Never = float.PositiveInfinity;

    public static readonly Dictionary<string, PoseLimit> All = new PoseLimit[]
    {
        // The neck and head on the chest (AAOS cervical: flexion 45, extension 45, lateral 45,
        // rotation 60; measured norms reach 50-60 / 60-75 / 45 / 70-80).
        new("neck.forward", 35, 60, "deg", "head bent forward on the chest (chin to chest)"),
        new("neck.back", 40, 75, "deg", "head bent back on the chest"),
        new("neck.side", 25, 45, "deg", "head bent toward a shoulder"),
        new("neck.turn", 50, 85, "deg", "head turned on the chest"),
        // The spine, the chest on the hips (AAOS thoracolumbar: flexion 80, extension 25,
        // lateral 35, rotation 45).
        new("spine.forward", 50, 85, "deg", "chest bent forward on the hips"),
        new("spine.back", 15, 35, "deg", "chest bent back on the hips"),
        new("spine.side", 20, 40, "deg", "chest bent sideways on the hips"),
        new("spine.turn", 30, 50, "deg", "chest turned on the hips"),
        new("turn.total", 100, 135, "deg", "head turned on the hips, the neck's turn and the spine's together"),
        // The shoulder girdle (clavicle and scapula) on the chest: shrug about 40, depression 10,
        // protraction and retraction 15-30 each.
        new("collar.up", 20, 40, "deg", "shoulder shrugged up"),
        new("collar.down", 8, 15, "deg", "shoulder pulled down"),
        new("collar.forward", 20, 35, "deg", "shoulder rolled forward"),
        new("collar.back", 15, 30, "deg", "shoulder pulled back"),
        // The upper arm on the chest (AAOS: extension 60, horizontal adduction 135 from the side
        // = 45 across the front); the shoulder joint's own elevation about 120, the rest of an
        // overhead reach the scapula's turn (2:1 rhythm).
        new("shoulder.back", 40, 65, "deg", "upper arm behind the body"),
        new("shoulder.across", 30, 50, "deg", "upper arm across the front of the body"),
        // The upper arm's roll (AAOS internal 70, external 90; measured external 90-100).
        new("shoulder.inward", 70, 100, "deg", "upper arm rolled inward (internal rotation)"),
        new("shoulder.outward", 80, 105, "deg", "upper arm rolled outward (external rotation)"),
        new("shoulder.overhead", 120, 150, "deg", "upper arm raised on the shoulder joint alone (the raise less what the collar took)"),
        // The elbow, a hinge (AAOS 0-150; measured 140-150; hyperextension 0-10, more in a loose
        // elbow; carrying angle 5-15 at rest, a few degrees of play).
        new("elbow.bend", 145, 160, "deg", "elbow bent"),
        new("elbow.back", 5, 15, "deg", "elbow bent backward (hyperextended)"),
        new("elbow.side", 25, Never, "deg", "forearm off the plane the upper arm's front faces (the skin at the elbow wrings; LOOK only: a person's humerus turns, so the joint itself is not broken)"),
        new("elbow.straight", 8, Never, "deg", "elbow held locked straight (a person's arm keeps a slight bend; LOOK only, held runs)"),
        // The forearm's turn (AAOS pronation 80, supination 80; measured 75-90).
        new("forearm.up", 80, 100, "deg", "forearm turned palm up (supination)"),
        new("forearm.down", 75, 95, "deg", "forearm turned palm down (pronation)"),
        // The wrist (AAOS flexion 80, extension 70, radial 20, ulnar 30; functional 60/60/15/40);
        // the envelope an ellipse, oblique: flexion with the thumb's side and extension with the
        // little finger's side are the short ways.
        new("wrist.bend", 60, 85, "deg", "wrist bent toward the palm"),
        new("wrist.back", 55, 80, "deg", "wrist bent back"),
        new("wrist.thumb", 15, 28, "deg", "wrist bent toward the thumb (radial deviation)"),
        new("wrist.little", 30, 45, "deg", "wrist bent toward the little finger (ulnar deviation)"),
        new("wrist.both", 75, 100, "%", "wrist bent two ways at once, past its envelope (% of the way to its edge)"),
        new("wrist.wring", 20, 40, "deg", "wrist bent far and the hand rolled on the forearm's bone at once (the roll belongs along the forearm)"),
        // The hip (AAOS flexion 120, extension 30, abduction 45, adduction 30, rotation 45 each;
        // the CDC's norms flexion ~130, extension ~20); the straight leg raise 60-90.
        new("hip.forward", 110, 135, "deg", "thigh raised forward"),
        new("hip.back", 15, 30, "deg", "thigh behind the body"),
        new("hip.out", 35, 50, "deg", "thigh out to the side"),
        new("hip.in", 20, 35, "deg", "thigh across under the body"),
        new("hip.inward", 30, 45, "deg", "thigh rolled inward"),
        new("hip.outward", 35, 50, "deg", "thigh rolled outward"),
        new("hip.legraise", 75, 100, "deg", "thigh raised with the knee straight (the hamstrings stop it)"),
        // The knee, a hinge (AAOS 0-135, measured ~140, a full squat 155-165; hyperextension 0-10).
        new("knee.bend", 140, 160, "deg", "knee bent"),
        new("knee.back", 5, 15, "deg", "knee bent backward (hyperextended)"),
        new("knee.side", 8, 15, "deg", "shin bent sideways off the plane the kneecap faces"),
        new("knee.foot", 15, 30, "deg", "foot turned against its knee (more allowed as the knee bends: the shin turns only when it is bent)"),
        // The ankle (AAOS dorsiflexion 20 seated, 35-45 in a weight-bearing lunge; plantarflexion
        // 50, measured 55-65; inversion 35, eversion 15-20).
        new("ankle.up", 30, 45, "deg", "foot bent up at the ankle"),
        new("ankle.down", 45, 65, "deg", "foot pointed down at the ankle"),
        new("ankle.in", 20, 35, "deg", "sole turned inward (inversion)"),
        new("ankle.out", 10, 20, "deg", "sole turned outward (eversion)"),
        // The toes at the ball of the foot (AAOS MTP extension 70, flexion 45).
        new("toes.up", 45, 75, "deg", "toes bent up"),
        new("toes.down", 25, 40, "deg", "toes curled down"),
        // Motion.
        new("pop", 15, 30, "deg", "a joint's angle out and back in one frame (the smaller of its two steps)"),
    }.ToDictionary(l => l.Id);

    // The foot against the knee: the shin turns on the thigh only when the knee is bent (it locks
    // straight), most at 90; scaled from the straight knee's limits to twice them at 60 and over.
    public static (float Look, float Fail) KneeFoot(float bend)
    {
        var k = 1 + Math.Clamp(bend / 60, 0, 1);
        var l = All["knee.foot"];
        return (l.Look * k, l.Fail * k);
    }
}
