//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The .mesh editor's View mode (MeshEditorModes): a mesh opens in it, the View key toggles
//  between it and the edit mode it came from, 1 to 5 leave it for theirs, nothing edits there,
//  and its shading is its own (a kind of its own in Editor3DViewSettings), kept apart from the
//  edit modes' when the view's options change between them. A view remembers its camera.
//

using System.Numerics;
using NoZ.Editor;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

[Collection(nameof(View3DShadingSettingsTests))]
public class MeshViewModeTests
{
    private sealed class StubEditor(Document document) : DocumentEditor(document);

    private static readonly View3DOptions Edit = new() { EditMode = true, RememberView = true };

    [Fact]
    public void AMeshOpensInViewGoingBackToSelecting()
    {
        var modes = new MeshEditorModes();
        Assert.True(modes.InView);
        Assert.Equal(MeshEditorMode.Select, modes.Return);
        Assert.Equal(MeshEditorMode.Select, modes.Toggled(MeshEditorMode.View));
    }

    [Theory]
    [InlineData(MeshEditorMode.Select)]
    [InlineData(MeshEditorMode.UVPaint)]
    [InlineData(MeshEditorMode.WeightPaint)]
    public void TheKeyGoesBackToTheModeViewCameFrom(MeshEditorMode from)
    {
        var modes = new MeshEditorModes();
        modes.Leave(MeshEditorMode.Select);
        Assert.False(modes.InView);
        Assert.Equal(MeshEditorMode.View, modes.Toggled(from));
        modes.Enter(from);
        Assert.True(modes.InView);
        Assert.Equal(from, modes.Toggled(MeshEditorMode.View));
        Assert.Equal(from, modes.Leave());
        Assert.False(modes.InView);
    }

    // The clip shown: the modes that edit positions or bodies at rest show rest (and keep it),
    // the others show it.
    [Theory]
    [InlineData(MeshEditorMode.View, true)]
    [InlineData(MeshEditorMode.Select, false)]
    [InlineData(MeshEditorMode.UVPaint, true)]
    [InlineData(MeshEditorMode.WeightPaint, true)]
    [InlineData(MeshEditorMode.Animate, true)]
    [InlineData(MeshEditorMode.Ragdoll, false)]
    public void EachModeShowsTheClipOrRest(MeshEditorMode mode, bool shows) =>
        Assert.Equal(shows, MeshEditorModes.ShowsPose(mode));

    // The bones' switch is the person's: only entering Animate or Ragdoll (a bone is what they
    // edit) turns it on; no mode turns it off.
    [Theory]
    [InlineData(MeshEditorMode.View, false)]
    [InlineData(MeshEditorMode.Select, false)]
    [InlineData(MeshEditorMode.UVPaint, false)]
    [InlineData(MeshEditorMode.WeightPaint, false)]
    [InlineData(MeshEditorMode.Animate, true)]
    [InlineData(MeshEditorMode.Ragdoll, true)]
    public void OnlyAnimateAndRagdollShowTheBonesWhenEntered(MeshEditorMode mode, bool shows) =>
        Assert.Equal(shows, MeshEditorModes.ShowsBonesOnEntry(mode));

    [Fact]
    public void AModeKeyLeavesViewForItsOwnMode()
    {
        var modes = new MeshEditorModes();
        modes.Leave();
        modes.Enter(MeshEditorMode.UVPaint);
        Assert.Equal(MeshEditorMode.WeightPaint, modes.Leave(MeshEditorMode.WeightPaint));
        // View again from weight paint goes back there.
        modes.Enter(MeshEditorMode.WeightPaint);
        Assert.Equal(MeshEditorMode.WeightPaint, modes.Return);
        // Entering View from View changes nothing.
        modes.Enter(MeshEditorMode.View);
        Assert.Equal(MeshEditorMode.WeightPaint, modes.Return);
    }

    [Fact]
    public void NothingEditsInView()
    {
        Assert.False(MeshEditorModes.Edits(MeshEditorMode.View));
        Assert.True(MeshEditorModes.Edits(MeshEditorMode.Select));
        Assert.True(MeshEditorModes.Edits(MeshEditorMode.UVPaint));
        Assert.True(MeshEditorModes.Edits(MeshEditorMode.WeightPaint));
    }

    [Fact]
    public void ViewsOptionsAreObjectModes()
    {
        var view = MeshEditorModes.ViewOptions(Edit);
        Assert.Equal(Editor3DViewSettings.MeshViewShadingKind, view.ShadingKind);
        Assert.Equal(View3DShading.Material, view.DefaultShading);
        Assert.False(view.XRay);
        Assert.False(view.EditMode);
        Assert.False(view.CrosshairCursor);
        Assert.True(view.RememberView);
        Assert.Equal(Edit.FrameLabel, view.FrameLabel);
    }

    [Fact]
    public void ViewKeepsItsOwnShadingApartFromTheEditModes()
    {
        Editor3DViewSettings.ResetShading();
        var view = new View3D(new StubEditor(new FontDocument()), Edit);
        Assert.Equal(View3DShading.Solid, view.Shading);
        view.SetShading(View3DShading.Wireframe);

        view.Options = MeshEditorModes.ViewOptions(Edit);
        Assert.Equal(View3DShading.Material, view.Shading);
        view.SetShading(View3DShading.Solid);
        Assert.Equal(View3DShading.Solid, view.Shading);

        view.Options = Edit;
        Assert.Equal(View3DShading.Wireframe, view.Shading);
        view.Options = MeshEditorModes.ViewOptions(Edit);
        Assert.Equal(View3DShading.Solid, view.Shading);
        Editor3DViewSettings.ResetShading();
    }

    [Fact]
    public void XRayDoesntApplyInViewOutsideWireframe()
    {
        Editor3DViewSettings.ResetShading();
        var view = new View3D(new StubEditor(new FontDocument()), Edit);
        view.SetShading(View3DShading.Solid);
        Assert.True(view.SetXRay(true, 0.5f));
        Assert.True(view.XRay);
        Assert.True(view.XRayActive);

        view.Options = MeshEditorModes.ViewOptions(Edit);
        view.SetShading(View3DShading.Solid);
        Assert.False(view.XRay);
        Assert.False(view.XRayActive);
        Assert.False(view.SetXRay(true));
        Assert.Equal(View3DPickPath.GpuPass, View3DXRayRules.PickPath(view.XRayState, view.Options.XRay, View3DShading.Solid, canSelectOnGpu: true));
        // Wireframe is always X-ray, View's too (no button there): see-through.
        view.SetShading(View3DShading.Wireframe);
        Assert.True(view.XRay);
        Assert.True(view.XRayActive);
        Assert.False(view.XRayAvailable);
        view.SetShading(View3DShading.Solid);

        view.Options = Edit;
        Assert.True(view.XRay);
        Editor3DViewSettings.ResetShading();
    }

    // Shift+Z's way back is the mode's own: Wireframe in View goes back to View's shading.
    [Fact]
    public void TheWireframeToggleGoesBackPerMode()
    {
        Editor3DViewSettings.ResetShading();
        var view = new View3D(new StubEditor(new FontDocument()), Edit);
        view.SetShading(View3DShading.Solid);
        view.Options = MeshEditorModes.ViewOptions(Edit);
        view.SetShading(View3DShading.Material);
        view.ToggleWireframe();
        Assert.Equal(View3DShading.Wireframe, view.Shading);
        view.ToggleWireframe();
        Assert.Equal(View3DShading.Material, view.Shading);
        view.Options = Edit;
        view.ToggleWireframe();
        view.ToggleWireframe();
        Assert.Equal(View3DShading.Solid, view.Shading);
        Editor3DViewSettings.ResetShading();
    }

    [Fact]
    public void AnOrbitStateComesBackExactly()
    {
        var orbit = new OrbitView();
        orbit.Frame(-Vector3.One, Vector3.One);
        orbit.Yaw = 0.7f;
        orbit.Pitch = -0.2f;
        orbit.Target = new Vector3(1f, 2f, 3f);
        orbit.Distance = 4.5f;
        orbit.SetNamedView("front");
        var state = orbit.State;
        Assert.False(state.Perspective);
        Assert.True(state.AutoOrthographic);

        var other = new OrbitView();
        other.Restore(state);
        Assert.Equal(state, other.State);
    }

    [Fact]
    public void AViewRemembersItsDocumentOnlyWhenAsked()
    {
        Editor3DViewSettings.ResetShading();
        var document = new FontDocument();
        var plain = new View3D(new StubEditor(document), new View3DOptions());
        plain.Remember();
        Assert.False(View3D.HasMemory(document));

        var view = new View3D(new StubEditor(document), Edit);
        view.Options = MeshEditorModes.ViewOptions(Edit);
        view.SetShading(View3DShading.Wireframe);
        view.Remember();
        Assert.True(View3D.HasMemory(document));
        View3D.Forget(document);
        Assert.False(View3D.HasMemory(document));
        Editor3DViewSettings.ResetShading();
    }

    // Animate mode has no scale: a target refuses a mode before anything is collected.
    [Fact]
    public void ATargetCanRefuseATransformMode()
    {
        var view = new View3D(new StubEditor(new FontDocument()), Edit);
        var target = new NoScaleTarget();
        Assert.False(view.Transform.Run(target, View3DTransformMode.Resize, -1, 2f));
        Assert.Equal(0, target.Collected);
        Assert.False(view.Transform.IsActive);
        // A plain target allows every mode (the interface's default).
        IView3DTransformTarget plain = new NoScaleTarget.Plain();
        Assert.True(plain.CanTransform(View3DTransformMode.Resize));
    }

    private sealed class NoScaleTarget : IView3DTransformTarget
    {
        public int Collected;
        public bool CanTransform(View3DTransformMode mode) => mode != View3DTransformMode.Resize;
        public void CollectTransformPoints(List<Vector3> points)
        {
            Collected++;
            points.Add(Vector3.Zero);
        }
        public void PreviewTransform(in View3DTransformDelta delta) { }
        public void CommitTransform(in View3DTransformDelta delta) { }
        public void CancelTransform() { }

        public sealed class Plain : IView3DTransformTarget
        {
            public void CollectTransformPoints(List<Vector3> points) { }
            public void PreviewTransform(in View3DTransformDelta delta) { }
            public void CommitTransform(in View3DTransformDelta delta) { }
            public void CancelTransform() { }
        }
    }
}
