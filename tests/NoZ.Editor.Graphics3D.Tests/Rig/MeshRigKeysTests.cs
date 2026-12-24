//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  G / R / S on the rig in the mesh editor (MeshRigKeys, used by MeshEditor.RigKeys.cs and
//  MeshEditor.Placed.cs): a key that can move something starts (in View on what is placed, where
//  it is; a bone by entering the Bind Pose first), one that can't says why in a note, never nothing. 6 enters at the Bind Pose the person chose; at
//  the Bind Pose an outliner row selects and a second click keeps it selected. Alt+G / Alt+R
//  (DecideClear) put a prop, socket or effect back on its bind at the Bind Pose, key a bone
//  "no change" on a clip, and say why wherever they change nothing.
//

using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshRigKeysTests
{
    private const View3DTransformMode G = View3DTransformMode.Translate;
    private const View3DTransformMode R = View3DTransformMode.Rotate;
    private const View3DTransformMode S = View3DTransformMode.Resize;

    // A: View with a socket, effect, camera or prop selected (its row, a click on it): G / R start
    // there, where it is drawn, the Bind Pose shown or a clip (MeshEditor.Placed.cs); a bone
    // highlighted goes to the Bind Pose and moves there, as before.
    [Theory]
    [InlineData(MeshRestKind.Socket, "effect")]
    [InlineData(MeshRestKind.Effect, "wisp")]
    [InlineData(MeshRestKind.Camera, "eye")]
    [InlineData(MeshRestKind.Prop, "staff")]
    [InlineData(MeshRestKind.Part, "shell")]
    public void InViewGOnWhatIsPlacedStartsThere(MeshRestKind kind, string name)
    {
        foreach (var mode in (View3DTransformMode[])[G, R])
            foreach (var shown in (bool[])[true, false])
            {
                var answer = MeshRigKeys.Decide(MeshRigKeyPlace.View, mode, kind, name, overView: true, bindPoseShown: shown);
                Assert.Equal(MeshRigKeyAction.Start, answer.Action);
                Assert.Null(answer.Note);
            }
    }

    [Fact]
    public void InViewABoneGoesToTheBindPose()
    {
        foreach (var mode in (View3DTransformMode[])[G, R])
            Assert.Equal(MeshRigKeyAction.EnterBindPose, MeshRigKeys.Decide(MeshRigKeyPlace.View, mode, MeshRestKind.Bone, "skull", overView: true).Action);
        // Once there, the same key starts.
        Assert.Equal(MeshRigKeyAction.Start, MeshRigKeys.Decide(MeshRigKeyPlace.BindPose, G, MeshRestKind.Bone, "skull", overView: true).Action);
        // A clip shown: bones are edited at the Bind Pose.
        var clip = MeshRigKeys.Decide(MeshRigKeyPlace.View, G, MeshRestKind.Bone, "skull", overView: true, bindPoseShown: false);
        Assert.Equal(MeshRigKeyAction.Note, clip.Action);
        Assert.Contains("Bind Pose", clip.Note);
    }

    [Fact]
    public void InViewWithNothingPickedTheKeysStayQuiet() =>
        Assert.Equal(MeshRigKeyAction.Quiet, MeshRigKeys.Decide(MeshRigKeyPlace.View, G, MeshRestKind.None, null, overView: true).Action);

    // What can't move is said, View kept: read-only, S on what doesn't scale, a kit's item.
    [Fact]
    public void InViewWhatCantMoveIsSaidWithoutLeavingView()
    {
        var readOnly = MeshRigKeys.Decide(MeshRigKeyPlace.View, G, MeshRestKind.Socket, "rifle/muzzle", overView: true, readOnly: "edit in rifle.mesh");
        Assert.Equal(MeshRigKeyAction.Note, readOnly.Action);
        Assert.Contains("edit in rifle.mesh", readOnly.Note);

        var scale = MeshRigKeys.Decide(MeshRigKeyPlace.View, S, MeshRestKind.Socket, "effect", overView: true);
        Assert.Equal(MeshRigKeyAction.Note, scale.Action);
        Assert.Equal(MeshRigKeyAction.Note, MeshRigKeys.Decide(MeshRigKeyPlace.View, S, MeshRestKind.Camera, "eye", overView: true).Action);
        foreach (var kind in (MeshRestKind[])[MeshRestKind.Effect, MeshRestKind.Prop, MeshRestKind.Part])
            Assert.Equal(MeshRigKeyAction.Start, MeshRigKeys.Decide(MeshRigKeyPlace.View, S, kind, "x", overView: true, bindPoseShown: false).Action);

        // A kit's item or its body: skinned to the body, nothing to place.
        foreach (var mode in (View3DTransformMode[])[G, R, S])
        {
            var item = MeshRigKeys.Decide(MeshRigKeyPlace.View, mode, MeshRestKind.Item, "goblin_mantle", overView: true);
            Assert.Equal(MeshRigKeyAction.Note, item.Action);
            Assert.Equal("Kit part goblin_mantle has no placement of its own\nit is skinned to the body: Tab edits its surface", item.Note);
            Assert.Contains("skinned to the body", item.Note);
        }
    }

    // B: the Bind Pose row chosen in View, then 6: Animate at the Bind Pose (it entered on the
    // clip `bob`). A mesh just opened (rest shown, nothing chosen) still enters on a clip, and a
    // clip shown is entered on.
    [Fact]
    public void SixEntersAtTheBindPoseThePersonChose()
    {
        Assert.True(MeshRigKeys.EntersAtBindPose(clips: 1, bindPoseChosen: true, clipShown: false, live: false));
        Assert.False(MeshRigKeys.EntersAtBindPose(clips: 1, bindPoseChosen: false, clipShown: false, live: false));
        Assert.False(MeshRigKeys.EntersAtBindPose(clips: 1, bindPoseChosen: true, clipShown: true, live: false));
        Assert.False(MeshRigKeys.EntersAtBindPose(clips: 1, bindPoseChosen: true, clipShown: false, live: true));
        // No clips (a gun holding its parts): always at the Bind Pose.
        Assert.True(MeshRigKeys.EntersAtBindPose(clips: 0, bindPoseChosen: false, clipShown: false, live: false));
    }

    // C: at the Bind Pose the socket row carried in from View, clicked: still selected (it used
    // to toggle off, and G said "nothing selected"). Elsewhere a highlight toggles as before.
    [Fact]
    public void AtTheBindPoseARowSelectsAndASecondClickKeepsIt()
    {
        Assert.Equal("effect", MeshRigKeys.RowPick(bindPose: true, selected: "effect", row: "effect"));
        Assert.Equal("effect", MeshRigKeys.RowPick(bindPose: true, selected: null, row: "effect"));
        Assert.Equal("other", MeshRigKeys.RowPick(bindPose: true, selected: "effect", row: "other"));
        Assert.Null(MeshRigKeys.RowPick(bindPose: false, selected: "effect", row: "effect"));
        Assert.Equal("effect", MeshRigKeys.RowPick(bindPose: false, selected: null, row: "effect"));
    }

    // D: in Animate on a clip with a socket (an effect, a camera) selected and no bone, G / R say
    // it is moved in View and how to get there (it logged "nothing selected").
    [Theory]
    [InlineData(MeshRestKind.Socket, "effect")]
    [InlineData(MeshRestKind.Effect, "wisp")]
    [InlineData(MeshRestKind.Camera, "eye")]
    public void OnAClipWhatOnlyTheBindPoseMovesIsSaid(MeshRestKind kind, string name)
    {
        foreach (var mode in (View3DTransformMode[])[G, R])
        {
            var answer = MeshRigKeys.Decide(MeshRigKeyPlace.Clip, mode, kind, name, overView: true);
            Assert.Equal(MeshRigKeyAction.Note, answer.Action);
            Assert.Contains("is moved in View", answer.Note);
            Assert.Contains(name, answer.Note);
        }
    }

    [Fact]
    public void OnAClipABoneIsKeyedAndWhatCantBeIsSaid()
    {
        Assert.Equal(MeshRigKeyAction.Start, MeshRigKeys.Decide(MeshRigKeyPlace.Clip, R, MeshRestKind.Bone, "skull", overView: true).Action);
        Assert.Equal(MeshRigKeyAction.Note, MeshRigKeys.Decide(MeshRigKeyPlace.Clip, S, MeshRestKind.Bone, "skull", overView: true).Action);
        var none = MeshRigKeys.Decide(MeshRigKeyPlace.Clip, G, MeshRestKind.None, null, overView: true);
        Assert.Equal(MeshRigKeyAction.Note, none.Action);
        Assert.Contains("No bone selected", none.Note);
        var take = MeshRigKeys.Decide(MeshRigKeyPlace.Clip, R, MeshRestKind.Bone, "skull", overView: true, clipRefusal: "take_001 is a take (a recording)\nnot one of the mesh's clips");
        Assert.Equal(MeshRigKeyAction.Note, take.Action);
        Assert.Contains("take", take.Note);
        // A variant's clip of its parent's takes the key (into its layer): no refusal, it starts.
        Assert.Equal(MeshRigKeyAction.Start, MeshRigKeys.Decide(MeshRigKeyPlace.Clip, R, MeshRestKind.Bone, "skull", overView: true, variant: true).Action);
        Assert.Equal("idle is now adjusted for goblin_shaman only\ngoblin's own idle unchanged; Open parent for every goblin",
            MeshRigKeys.AdjustedNote("idle", "goblin_shaman", "goblin"));
    }

    // 4: every refusal at the Bind Pose is a note.
    [Fact]
    public void AtTheBindPoseEveryRefusalIsANote()
    {
        var none = MeshRigKeys.Decide(MeshRigKeyPlace.BindPose, G, MeshRestKind.None, null, overView: true);
        Assert.Equal(MeshRigKeyAction.Note, none.Action);
        Assert.Contains("click a bone, socket, prop or camera", none.Note);
        Assert.Contains("own props", MeshRigKeys.Decide(MeshRigKeyPlace.BindPose, G, MeshRestKind.None, null, overView: true, variant: true).Note);

        var readOnly = MeshRigKeys.Decide(MeshRigKeyPlace.BindPose, G, MeshRestKind.Socket, "rifle/muzzle", overView: true, readOnly: "edit in rifle.mesh");
        Assert.Equal(MeshRigKeyAction.Note, readOnly.Action);
        Assert.Contains("read-only", readOnly.Note);

        foreach (var kind in (MeshRestKind[])[MeshRestKind.Bone, MeshRestKind.Socket, MeshRestKind.Camera])
            Assert.Equal(MeshRigKeyAction.Note, MeshRigKeys.Decide(MeshRigKeyPlace.BindPose, S, kind, "x", overView: true).Action);
        foreach (var kind in (MeshRestKind[])[MeshRestKind.Prop, MeshRestKind.Effect])
            Assert.Equal(MeshRigKeyAction.Start, MeshRigKeys.Decide(MeshRigKeyPlace.BindPose, S, kind, "x", overView: true).Action);
    }

    // The keys act on the view under the mouse (View3D's rule, kept): one that would act,
    // pressed with the mouse over the outliner, says so.
    [Theory]
    [InlineData(MeshRigKeyPlace.View)]
    [InlineData(MeshRigKeyPlace.BindPose)]
    [InlineData(MeshRigKeyPlace.Clip)]
    public void AKeyThatWouldActWithTheMouseOffTheViewSaysSo(MeshRigKeyPlace place)
    {
        var kind = place == MeshRigKeyPlace.Clip ? MeshRestKind.Bone : MeshRestKind.Socket;
        var answer = MeshRigKeys.Decide(place, G, kind, "effect", overView: false);
        Assert.Equal(MeshRigKeyAction.Note, answer.Action);
        Assert.Contains("mouse over the view", answer.Note);
    }

    // ---- Alt+G / Alt+R ----

    // The report: the Shaman at the Bind Pose (Animate, the staff's row clicked), Alt+G then
    // Alt+R: the staff's offset and rotation cleared (they did nothing, silently).
    [Theory]
    [InlineData(MeshRestKind.Prop, "staff")]
    [InlineData(MeshRestKind.Socket, "effect")]
    [InlineData(MeshRestKind.Effect, "wisp")]
    public void AtTheBindPoseAltGAndAltRClearWhatSitsOnABind(MeshRestKind kind, string name)
    {
        foreach (var rotation in (bool[])[false, true])
        {
            var answer = MeshRigKeys.DecideClear(MeshRigKeyPlace.BindPose, rotation, kind, name);
            Assert.Equal(MeshRigKeyAction.Start, answer.Action);
            Assert.Null(answer.Note);
        }
    }

    [Fact]
    public void AtTheBindPoseAClearThatChangesNothingIsSaid()
    {
        var offset = MeshRigKeys.DecideClear(MeshRigKeyPlace.BindPose, false, MeshRestKind.Prop, "staff", alreadyClear: true);
        Assert.Equal(MeshRigKeyAction.Note, offset.Action);
        Assert.StartsWith("Prop staff has no offset" + MeshRigKeys.NoteBreak, offset.Note);
        var rotation = MeshRigKeys.DecideClear(MeshRigKeyPlace.BindPose, true, MeshRestKind.Effect, "wisp", alreadyClear: true);
        Assert.StartsWith("Effect wisp has no rotation" + MeshRigKeys.NoteBreak, rotation.Note);

        var readOnly = MeshRigKeys.DecideClear(MeshRigKeyPlace.BindPose, false, MeshRestKind.Prop, "gun", readOnly: "the parent's: placed in arms.mesh");
        Assert.Equal(MeshRigKeyAction.Note, readOnly.Action);
        Assert.Contains("read-only", readOnly.Note);
        Assert.Contains("arms.mesh", readOnly.Note);
        // Read-only before already clear: the file to edit is what to do.
        Assert.Contains("read-only", MeshRigKeys.DecideClear(MeshRigKeyPlace.BindPose, true, MeshRestKind.Socket, "staff/effect", readOnly: "edit in shaman_staff.mesh", alreadyClear: true).Note);

        var none = MeshRigKeys.DecideClear(MeshRigKeyPlace.BindPose, false, MeshRestKind.None, null);
        Assert.Equal("Nothing selected\nclick a prop, socket or effect, then Alt+G", none.Note);
        Assert.Contains("own props", MeshRigKeys.DecideClear(MeshRigKeyPlace.BindPose, true, MeshRestKind.None, null, variant: true).Note);
    }

    // A bone or a camera has no offset on a bind: the note says what the keys clear and what
    // moves this one, in two lines; never cleared, wherever it is pressed.
    [Theory]
    [InlineData(MeshRigKeyPlace.View)]
    [InlineData(MeshRigKeyPlace.BindPose)]
    public void OnABoneOrACameraTheClearKeysSayWhatTheyAreFor(MeshRigKeyPlace place)
    {
        var bone = MeshRigKeys.DecideClear(place, false, MeshRestKind.Bone, "mixamorig:RightHand");
        Assert.Equal(MeshRigKeyAction.Note, bone.Action);
        Assert.Equal("Alt+G clears a prop's, socket's or effect's offset, not a bone's\nG moves the bone (on a clip, Alt+G keys it \"no change\")", bone.Note);
        var camera = MeshRigKeys.DecideClear(place, true, MeshRestKind.Camera, "eye");
        Assert.Equal(MeshRigKeyAction.Note, camera.Action);
        Assert.StartsWith("Alt+R clears a prop's, socket's or effect's rotation, not a camera's\nR rotates the camera", camera.Note);
        // A variant's bone: nothing moves it here, and the note says so instead of G.
        var variant = MeshRigKeys.DecideClear(place, false, MeshRestKind.Bone, "Hips", readOnly: "the parent's rig");
        Assert.Equal("Alt+G clears a prop's, socket's or effect's offset, not a bone's\nthe bone is read-only here: the parent's rig", variant.Note);
    }

    // View: a selected prop, socket or effect is cleared there, a clip shown or not; read-only
    // or already clear: a note, View kept.
    [Fact]
    public void InViewAClearKeyOnASelectedPropSocketOrEffectClearsItThere()
    {
        foreach (var kind in (MeshRestKind[])[MeshRestKind.Socket, MeshRestKind.Effect, MeshRestKind.Prop])
            foreach (var rotation in (bool[])[false, true])
                foreach (var shown in (bool[])[false, true])
                    Assert.Equal(MeshRigKeyAction.Start, MeshRigKeys.DecideClear(MeshRigKeyPlace.View, rotation, kind, "effect", bindPoseShown: shown).Action);
        // Nothing picked: the view's keys, quiet (as G / R).
        Assert.Equal(MeshRigKeyAction.Quiet, MeshRigKeys.DecideClear(MeshRigKeyPlace.View, false, MeshRestKind.None, null).Action);

        var readOnly = MeshRigKeys.DecideClear(MeshRigKeyPlace.View, true, MeshRestKind.Effect, "staff/wisp", readOnly: "edit in shaman_staff.mesh");
        Assert.Equal(MeshRigKeyAction.Note, readOnly.Action);
        Assert.Contains("shaman_staff.mesh", readOnly.Note);
        var clear = MeshRigKeys.DecideClear(MeshRigKeyPlace.View, false, MeshRestKind.Effect, "wisp", alreadyClear: true);
        Assert.StartsWith("Effect wisp has no offset\n", clear.Note);
        // A part or a kit's item: what the keys are for.
        Assert.Equal(MeshRigKeyAction.Note, MeshRigKeys.DecideClear(MeshRigKeyPlace.View, false, MeshRestKind.Part, "shell").Action);
        Assert.Contains("skinned to the body", MeshRigKeys.DecideClear(MeshRigKeyPlace.View, false, MeshRestKind.Item, "goblin_mantle").Note);
    }

    // On a clip: a bone gets Animate's "no change" key as before; no bone is a note now (it was
    // only logged); a socket or effect is placed at the Bind Pose.
    [Fact]
    public void OnAClipABoneIsKeyedNoChangeAndTheRestIsSaid()
    {
        foreach (var rotation in (bool[])[false, true])
            Assert.Equal(MeshRigKeyAction.Start, MeshRigKeys.DecideClear(MeshRigKeyPlace.Clip, rotation, MeshRestKind.Bone, "skull").Action);

        var none = MeshRigKeys.DecideClear(MeshRigKeyPlace.Clip, true, MeshRestKind.None, null);
        Assert.Equal(MeshRigKeyAction.Note, none.Action);
        Assert.Equal("No bone selected\nclick one in the view or under SKELETON, then Alt+R", none.Note);

        foreach (var kind in (MeshRestKind[])[MeshRestKind.Socket, MeshRestKind.Effect])
        {
            var answer = MeshRigKeys.DecideClear(MeshRigKeyPlace.Clip, false, kind, "wisp");
            Assert.Equal(MeshRigKeyAction.Note, answer.Action);
            Assert.Contains("is placed in View or at the Bind Pose", answer.Note);
            Assert.EndsWith("then Alt+G", answer.Note);
        }
        var camera = MeshRigKeys.DecideClear(MeshRigKeyPlace.Clip, false, MeshRestKind.Camera, "eye");
        Assert.EndsWith("G moves the camera", camera.Note);
    }

    // Every note is two lines: what happened, then what to do.
    [Fact]
    public void EveryClearNoteIsTwoLines()
    {
        foreach (var place in Enum.GetValues<MeshRigKeyPlace>())
            foreach (var kind in Enum.GetValues<MeshRestKind>())
                foreach (var rotation in (bool[])[false, true])
                    foreach (var shown in (bool[])[false, true])
                        foreach (var clear in (bool[])[false, true])
                        {
                            var answer = MeshRigKeys.DecideClear(place, rotation, kind, kind == MeshRestKind.None ? null : "x", bindPoseShown: shown, alreadyClear: clear);
                            if (answer.Action == MeshRigKeyAction.Note) Assert.Equal(2, answer.Note!.Split(MeshRigKeys.NoteBreak).Length);
                            else Assert.Null(answer.Note);
                        }
    }
}
