//
//  What a person's joints can do, from the neck to the toes, as limits in degrees, read as the
//  anatomy names them. Past LOOK it is strained: advice. Past FAIL one sees that it is broken: a joint
//  folded where no body folds. The comments give what the anatomy says (AAOS and AMA goniometry, the
//  CDC's normal range of motion study, the wrist's motion envelope, the shoulder's rhythm, the
//  straight leg raise, the weight-bearing lunge). The limits are wider than that: a rig's joint is not
//  a body's, and recorded motion played on a character goes past most of those numbers and looks
//  sound. LOOK is where 95 of 100 good clips end, FAIL well past the furthest of them.
//
//  What only says how a limb is rolled about its own length has no FAIL: the joint has its shape, and
//  whether the skin bears the roll is seen on the skin (art check's `wrung`). Nor have the wrist's
//  single ways, read by the palm: its whole fold (wrist.fold) is what breaks. One limit for every kind
//  of motion; a mesh or a clip that means more has its own in art.cfg. The fingers are Hands/HandLimits.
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
        new("neck.forward", 60, 80, "deg", "head bent forward on the chest (chin to chest)"),
        new("neck.back", 60, 100, "deg", "head bent back on the chest"),
        new("neck.side", 45, 70, "deg", "head bent toward a shoulder"),
        new("neck.turn", 80, 110, "deg", "head turned on the chest"),
        new("neck.link", 72, 100, "deg", "one joint of the neck turned on the one before it, all in all (the neck and the head share a turn)"),
        // The spine, the chest on the hips (AAOS thoracolumbar: flexion 80, extension 25,
        // lateral 35, rotation 45).
        new("spine.forward", 65, 110, "deg", "chest bent forward on the hips"),
        new("spine.back", 32, 55, "deg", "chest bent back on the hips"),
        new("spine.side", 38, 65, "deg", "chest bent sideways on the hips"),
        new("spine.turn", 50, 80, "deg", "chest turned on the hips"),
        new("spine.link", 42, 65, "deg", "one joint of the spine turned on the one before it, all in all (the spine shares a turn)"),
        new("turn.total", 100, 135, "deg", "head turned on the hips, the neck's turn and the spine's together"),
        // The shoulder girdle (clavicle and scapula) on the chest: shrug about 40, depression 10,
        // protraction and retraction 15-30 each.
        new("collar.up", 47, Never, "deg", "shoulder shrugged up"),
        new("collar.down", 33, 55, "deg", "shoulder pulled down"),
        new("collar.forward", 44, 80, "deg", "shoulder rolled forward"),
        new("collar.back", 38, Never, "deg", "shoulder pulled back"),
        new("collar.fold", 75, 110, "deg", "collarbone folded on the chest, whichever way (what breaks: up and back alone end where it points there)"),
        // The upper arm on the chest (AAOS: extension 60, horizontal adduction 135 from the side
        // = 45 across the front); the shoulder joint's own elevation about 120, the rest of an
        // overhead reach the scapula's turn (2:1 rhythm).
        new("shoulder.back", 70, Never, "deg", "upper arm behind the body"),
        new("shoulder.across", 40, 65, "deg", "upper arm across the front of the body"),
        // The upper arm's roll (AAOS internal 70, external 90; measured external 90-100).
        new("shoulder.inward", 105, Never, "deg", "upper arm rolled inward (internal rotation)"),
        new("shoulder.outward", 110, Never, "deg", "upper arm rolled outward (external rotation)"),
        new("shoulder.overhead", 135, Never, "deg", "upper arm raised on the shoulder joint alone (the raise less what the collar took)"),
        // The elbow, a hinge (AAOS 0-150; measured 140-150; hyperextension 0-10, more in a loose
        // elbow; carrying angle 5-15 at rest, a few degrees of play).
        new("elbow.bend", 148, 170, "deg", "elbow bent"),
        new("elbow.back", 12, 25, "deg", "elbow bent backward (hyperextended)"),
        new("elbow.side", 45, Never, "deg", "forearm off the plane the upper arm's front faces (the skin at the elbow wrings)"),
        new("elbow.straight", 8, Never, "deg", "elbow held locked straight (a person's arm keeps a slight bend; held runs)"),
        // The forearm's turn (AAOS pronation 80, supination 80; measured 75-90).
        new("forearm.up", 120, Never, "deg", "forearm turned palm up (supination)"),
        new("forearm.down", 90, Never, "deg", "forearm turned palm down (pronation)"),
        // The wrist (AAOS flexion 80, extension 70, radial 20, ulnar 30; functional 60/60/15/40);
        // the envelope an ellipse, oblique: flexion with the thumb's side and extension with the
        // little finger's side are the short ways.
        new("wrist.bend", 95, Never, "deg", "wrist bent toward the palm"),
        new("wrist.back", 85, Never, "deg", "wrist bent back"),
        new("wrist.thumb", 45, Never, "deg", "wrist bent toward the thumb (radial deviation)"),
        new("wrist.little", 70, Never, "deg", "wrist bent toward the little finger (ulnar deviation)"),
        new("wrist.both", 190, Never, "%", "wrist bent two ways at once, past its envelope (% of the way to its edge)"),
        new("wrist.fold", 95, 120, "deg", "hand folded against the forearm, whichever way"),
        new("wrist.wring", 116, Never, "deg", "wrist bent far and the hand rolled on the forearm's bone at once (the roll belongs along the forearm)"),
        // The hip (AAOS flexion 120, extension 30, abduction 45, adduction 30, rotation 45 each;
        // the CDC's norms flexion ~130, extension ~20); the straight leg raise 60-90.
        new("hip.forward", 135, 175, "deg", "thigh raised forward"),
        new("hip.back", 30, 55, "deg", "thigh behind the body"),
        new("hip.out", 58, 85, "deg", "thigh out to the side"),
        new("hip.in", 30, 60, "deg", "thigh across under the body"),
        new("hip.inward", 40, Never, "deg", "thigh rolled inward"),
        new("hip.outward", 68, Never, "deg", "thigh rolled outward"),
        new("hip.legraise", 95, 125, "deg", "thigh raised with the knee straight (the hamstrings stop it)"),
        // The knee, a hinge (AAOS 0-135, measured ~140, a full squat 155-165; hyperextension 0-10).
        new("knee.bend", 150, 170, "deg", "knee bent"),
        new("knee.back", 5, 15, "deg", "knee bent backward (hyperextended)"),
        new("knee.side", 25, Never, "deg", "shin bent sideways off the plane the kneecap faces"),
        new("knee.in", 35, 80, "deg", "knee pointing inward (where thigh and shin lie, however the thigh is rolled)"),
        new("knee.out", 70, 120, "deg", "knee pointing outward"),
        new("knee.foot", 30, Never, "deg", "foot turned against its knee (more allowed as the knee bends: the shin turns only when it is bent)"),
        // The ankle (AAOS dorsiflexion 20 seated, 35-45 in a weight-bearing lunge; plantarflexion
        // 50, measured 55-65; inversion 35, eversion 15-20).
        new("ankle.up", 53, 95, "deg", "foot bent up at the ankle"),
        new("ankle.down", 65, 110, "deg", "foot pointed down at the ankle"),
        new("ankle.in", 36, 70, "deg", "sole turned inward (inversion)"),
        new("ankle.out", 38, 70, "deg", "sole turned outward (eversion)"),
        // The toes at the ball of the foot (AAOS MTP extension 70, flexion 45).
        new("toes.up", 65, 110, "deg", "toes bent up"),
        new("toes.down", 42, 70, "deg", "toes curled down"),
        // Motion.
        new("pop", 15, 30, "deg", "a joint's angle out and back in one frame (the smaller of its two steps)"),
    }.ToDictionary(l => l.Id);

    // How far a wrist goes each way alone: the edge its two bends at once are held against.
    public const float WristBend = 85, WristBack = 80, WristThumb = 28, WristLittle = 45;

    // The foot against the knee: the shin turns on the thigh only when the knee is bent (it locks
    // straight), most at 90; scaled from the straight knee's limits to twice them at 60 and over.
    public static (float Look, float Fail) KneeFoot(float bend)
    {
        var k = 1 + Math.Clamp(bend / 60, 0, 1);
        var l = All["knee.foot"];
        return (l.Look * k, l.Fail * k);
    }
}
