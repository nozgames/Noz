//
//  The joint limits `clip build` holds a body to, in one place (README "Body keys", "Limits"). The
//  fingers have theirs in Hands/HandLimits.cs; a finger's curl in body keys comes from the clip's own
//  shapes and is checked by the hand check, not here.
//

namespace MeshConvert.Body;

public static class BodyLimitsTable
{
    // A limb is never solved fully straight: 99.95 % of its length at most (a straight limb's fold
    // has no direction).
    public static float Reach => BodyPose.Reach;

    // A forearm or shin twisted past this many degrees from its plain fold is reported.
    public static float Twist => BodyPose.TwistLimit;

    // An elbow must open backward of the chest (or out to the side), a knee forward of the hips:
    // a fold pointing more than 60 degrees the other way, bent over a tenth of the upper bone, is
    // reported as a LOOK (a slam's elbows pass close to it: a rule of thumb until the shared table
    // gives the shoulder's and hip's real ranges); not for an arm raised past level (its upper arm's height in the chest's frame
    // over this), where an elbow points forward or up as well.
    public const float WrongBendCos = -0.5f, RaisedArm = 0.2f;

    public const string Source = "solver's own (Body/BodyLimitsTable.cs): the shared table Hands/HandLimits.cs has the fingers only";
}
