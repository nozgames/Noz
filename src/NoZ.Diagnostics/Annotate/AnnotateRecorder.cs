//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What an application tells annotation mode (Annotate.cs): where the person was when they pressed
//  F11, and what is drawn under a point of the picture. One per application (the editor's
//  EditorRecorder, a game's own); Annotate.Init takes it.
//
//  Record is called between frames, right after the frame in the picture was drawn; Pick after it,
//  for the same moment: an application that goes on while the note is written (a game with other
//  players) keeps what its picks need when Record is called.
//

using System.Numerics;
using System.Text.Json.Nodes;

namespace NoZ.Diagnostics;

public sealed class AnnotateState
{
    // One line: "Mesh editor, giant_guard.mesh, Animate, clip idle, frame 12/48".
    public string Place = "";
    // The readable summary under it, a line each.
    public List<string> Lines = [];
    // Command lines and diag or script steps that bring the same view back, each with what it is for.
    public List<(string Command, string For)> GoBack = [];
    // Everything (state.json's `state`).
    public JsonObject State = [];
}

// One thing under a point. Hits of a mark's points with the same Name are one line in the note,
// so the Name is what they share ("giant_guard, bone LeftHand") and Detail and Data what each adds
// (the position, the face). Thing: something of its own (a character, a prop) rather than what is
// behind everything (the level, the floor): told before it.
public readonly record struct AnnotateHit(string Name, string Detail, JsonObject Data, bool Thing = false);

public abstract class AnnotateRecorder
{
    // The note folder's suffix: "game", "editor".
    public abstract string App { get; }

    // The key is down, in the frame that will be the picture and before the application updates
    // in it: a game asks for its pause here.
    public virtual void Opening() { }

    public abstract AnnotateState Record();

    // What is under a point of the picture (pixels, top left first), nearest first.
    public virtual void Pick(Vector2 point, List<AnnotateHit> hits) { }

    // Points of the picture inside a mark's box worth a Pick of their own, beside the ones spread
    // over it: where a small thing is (an enemy's head over a wall, a joint).
    public virtual void PointsOfInterest(Vector2 min, Vector2 max, List<Vector2> points) { }

    // The note is being saved: what only showed after Record (whether a game did pause) is added
    // to its state here, before the picks.
    public virtual void Saving(AnnotateState state) { }

    // Every frame while the note is open, in place of the application's own update: what must not
    // stop (a network connection, the automation that drives it).
    public virtual void HeldFrame() { }

    // The application has its frames back from the next one on.
    public virtual void Closed(bool saved) { }
}
