//
//  What a person's fingers can do, as limits: LOOK past the first number (outside a comfortable or
//  usual range: stiff, strained, odd), FAIL past the second (a hand can't: a finger broken or out
//  of joint). The sources of each are in README "Fingers" (goniometry norms,
//  hand tracking's constraints, the finger independence studies, animators' rules). A rule whose
//  FAIL is infinite is taste: LOOK only.
//

namespace MeshConvert.Hands;

public sealed record HandLimit(string Id, float Look, float Fail, string Unit, string What);

public static class HandLimits
{
    public const float Never = float.PositiveInfinity;

    // Degrees for the joints; per cent of a finger's thickness for the contacts; degrees a second
    // for speed; degrees at 30 frames a second for a pop.
    public static readonly Dictionary<string, HandLimit> All = new HandLimit[]
    {
        // A long finger's knuckle (MCP): flexion 0-90 (AAOS), backward 0-45 passive, ~20-30 active.
        new("knuckle.bend", 95, 110, "deg", "knuckle bent toward the palm"),
        new("knuckle.back", 30, 50, "deg", "knuckle bent backward"),
        new("knuckle.side", 25, 40, "deg", "knuckle bent sideways off its metacarpal (the spread; less as the knuckle bends)"),
        new("knuckle.twist", 20, 35, "deg", "finger rolled at the knuckle"),
        // The middle joint (PIP): a hinge, 0-100/110.
        new("middle.bend", 110, 125, "deg", "middle joint bent"),
        new("middle.back", 10, 25, "deg", "middle joint bent backward"),
        new("middle.side", 10, 20, "deg", "middle joint bent sideways (a hinge)"),
        new("middle.twist", 12, 25, "deg", "finger rolled at the middle joint (a hinge)"),
        // The end joint (DIP): a hinge, 0-80/90; backward ~10 active, more when pressed.
        new("end.bend", 90, 105, "deg", "end joint bent"),
        new("end.back", 15, 30, "deg", "end joint bent backward"),
        new("end.side", 10, 20, "deg", "end joint bent sideways (a hinge)"),
        new("end.twist", 12, 25, "deg", "fingertip rolled at the end joint (a hinge)"),
        // The thumb's base (CMC, a saddle): radial and palmar abduction 0-60/70.
        new("thumb.base.out", 70, 90, "deg", "thumb's metacarpal out of the palm's plane toward the palm side"),
        new("thumb.base.behind", 15, 30, "deg", "thumb's metacarpal behind the palm's plane"),
        new("thumb.base.wide", 75, 95, "deg", "thumb's metacarpal spread from the hand in the palm's plane"),
        new("thumb.base.back", 0, 15, "deg", "thumb's metacarpal pointing back toward the wrist (its end nearer the wrist than its base)"),
        new("thumb.base.across", 5, 15, "deg", "thumb's metacarpal across the palm's plane under the index's (it must come out of the palm to cross)"),
        new("thumb.base.twist", 45, 75, "deg", "thumb rolled at its base against the rest"),
        // The thumb's knuckle (MCP): 0-50/60, backward ~0-10; a little sideways.
        new("thumb.knuckle.bend", 60, 80, "deg", "thumb's knuckle bent"),
        new("thumb.knuckle.back", 15, Never, "deg", "thumb's knuckle bent backward (LOOK only: the thumb's hinge is estimated, and a wrong hinge reads part of a bend as this)"),
        new("thumb.knuckle.side", 15, Never, "deg", "thumb's knuckle bent sideways (LOOK only: the thumb's hinge is estimated, and a wrong hinge reads part of a bend as this)"),
        new("thumb.knuckle.twist", 20, Never, "deg", "thumb rolled at its knuckle (LOOK only: the thumb's hinge is estimated, and a wrong hinge reads part of a bend as this)"),
        // The thumb's end joint (IP): 0-80, backward ~20 (more in a loose thumb).
        new("thumb.end.bend", 85, 100, "deg", "thumb's end joint bent"),
        new("thumb.end.back", 25, Never, "deg", "thumb's end joint bent backward (LOOK only: the thumb's hinge is estimated, and a wrong hinge reads part of a bend as this)"),
        new("thumb.end.side", 12, Never, "deg", "thumb's end joint bent sideways (a hinge) (LOOK only: the thumb's hinge is estimated, and a wrong hinge reads part of a bend as this)"),
        new("thumb.end.twist", 12, Never, "deg", "thumb's tip rolled at its end joint (a hinge) (LOOK only: the thumb's hinge is estimated, and a wrong hinge reads part of a bend as this)"),
        // The thumb as a whole: in a grip it opposes, its metacarpal out of the palm and rolled toward the
        // fingers, and its knuckle's flexion goes with the base's (Li and Tang 2007): a knuckle bent past
        // ThumbKnuckleFree + how far the metacarpal stands out of the palm is a flat thumb kinked across.
        new("thumb.zigzag", 8, 15, "deg", "thumb's knuckle bent more than its base has come out of the palm (a flat thumb kinked across)"),
        // The skin at a finger joint (HandSkin.cs): the arms' limits, then a character's body's (LOOK only).
        new("skin.loops", 3, 2, "rows", "rows of vertices all the way round a joint to fold on (fewer is worse: LOOK under the first, FAIL under the second)"),
        new("skin.thick", 20, 35, "%", "the finger's thickness at a bent joint lost against its phalanx beyond, from the rest"),
        new("skin.fold", 5, 15, "%", "a joint's skin turned over or crushed"),
        new("skin.stretch", 45, 55, "%", "an edge at a joint grown past its length at rest (or a quarter of the finger's thickness, if longer)"),
        new("skin.web", 100, 160, "deg cm", "the skin between the thumb's root and the palm folded in under the eye (thin dark triangles: the thumb looks hollow)"),
        new("skin.loops.body", 2, 0, "rows", "rows all the way round a joint (a character's body, seen small: LOOK under the first)"),
        new("skin.thick.body", 45, Never, "%", "thickness lost at a bent joint (a character's body)"),
        new("skin.fold.body", 25, Never, "%", "a joint's skin turned over or crushed (a character's body)"),
        new("skin.stretch.body", 100, Never, "%", "an edge at a joint stretched (a character's body)"),
        // Coupling.
        new("couple.end", 30, 50, "deg", "end joint bent more than the middle joint (the deep tendon bends the middle first: end ~ 2/3 of middle)"),
        new("couple.ring", 60, 90, "deg", "ring finger straighter than both its neighbours (tendons shared with the middle and little fingers)"),
        // Spread, crossing, the palm.
        new("through", 40, 60, "%", "two fingers into each other (centres closer than a finger's thickness)"),
        new("crossed", 30, 80, "%", "neighbouring fingers crossed (their order across the hand flipped)"),
        new("palm", 40, 70, "%", "a fingertip into the palm"),
        new("cascade", 40, Never, "%", "a closing finger heads away from the thumb's base (tips should converge toward it)"),
        new("pad", 50, Never, "%", "the back or the nail on what the hand holds, not the pad"),
        // Motion.
        new("speed", 1500, 2500, "deg/s", "joint turning faster than a finger can (fast voluntary flexion peaks near 1400 deg/s)"),
        new("pop", 20, 40, "deg", "joint popping between frames (a step unlike the steps round it, at 30 fps)"),
        new("comb", 1, Never, "", "fingers moving as one rigid comb (no lag between neighbours)"),
        // The hand at rest.
        new("rest.lengths", 1, Never, "", "finger lengths out of a hand's order (middle longest, little shortest)"),
        new("rest.arch", 1, Never, "", "knuckles on a straight line (a hand's knuckles arch: the middle's furthest out)"),
    }.ToDictionary(l => l.Id);

    // The spread closes as the knuckle bends (the collateral ligaments tighten): the sideways limits
    // shrink with the bend, to 40% at 90 degrees.
    public static (float Look, float Fail) KnuckleSide(float flex)
    {
        var k = Math.Clamp(1 - MathF.Max(0, flex) / 90 * 0.6f, 0.4f, 1);
        var l = All["knuckle.side"];
        return (l.Look * k, l.Fail * k);
    }

    // A thumb's knuckle may bend this far with its metacarpal in the palm's plane (a key pinch's: MCP
    // 10-30, the thumb flat against the index's side), and a degree more for each its base stands out.
    public const float ThumbKnuckleFree = 25;

    // The skin's thickness is judged from this bend on (under it nothing has folded).
    public const float ThickFrom = 20;

    // How far `bend far` bends a joint alone: about as far as it goes in a grip (a long finger's
    // knuckle and middle joint 90, its end joint 70; the thumb's knuckle 55 and end joint 60, the
    // grasp ranges of Dermitzakis et al.). The bends are LOOK only: what fails is on the screen.
    public static float BendFar(bool thumb, int k) => thumb ? (k == 1 ? 55 : 60) : (k == 2 ? 70 : 90);

    // An end joint pressed on something may bend back further.
    public const float PressedBack = 10;
}
