//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The frame and make face keys in Blender's scheme: F frames the selection (Frame Selected, the
//  2D workspace's frame key; numpad period still does too), Shift+F makes a face (the .mesh
//  editor's), and no other action has either key, so no command takes them from each other. An
//  editor's older F for Frame (the imported-mesh and vfx editors) is dropped where Frame
//  Selected has F.
//

using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

[Collection(nameof(View3DShadingSettingsTests))]
public class View3DFrameKeyTests
{
    private sealed class StubEditor(Document document) : DocumentEditor(document);

    private static bool Is(KeyBinding key, InputCode code, bool ctrl = false, bool alt = false, bool shift = false) =>
        key.Key == code && key.Ctrl == ctrl && key.Alt == alt && key.Shift == shift;

    [Fact]
    public void FFramesTheSelection()
    {
        View3DControls.ApplyBlender();
        var keys = View3DControls.Shortcuts(View3DAction.FrameSelected);
        Assert.NotNull(keys);
        Assert.Contains(keys, k => Is(k, InputCode.KeyF));
        Assert.Contains(keys, k => Is(k, InputCode.KeyNumpadPeriod));
        Assert.Equal(2, keys.Length);
    }

    [Fact]
    public void ShiftFMakesAFace()
    {
        View3DControls.ApplyBlender();
        var keys = View3DControls.Shortcuts(View3DAction.MakeFace);
        Assert.NotNull(keys);
        var key = Assert.Single(keys);
        Assert.True(Is(key, InputCode.KeyF, shift: true));
    }

    [Fact]
    public void NoOtherActionHasFOrShiftF()
    {
        View3DControls.ApplyBlender();
        for (var action = (View3DAction)0; action < View3DAction.Count; action++)
            foreach (var key in View3DControls.Bindings(action))
            {
                if (key.Key != InputCode.KeyF) continue;
                var expected = key.Shift ? View3DAction.MakeFace : View3DAction.FrameSelected;
                Assert.True(!key.Ctrl && !key.Alt && action == expected, $"{action} is bound to {key}");
            }
    }

    [Fact]
    public void AnEditorsOldFrameKeyIsDroppedForFrameSelected()
    {
        View3DControls.ApplyBlender();
        var view = new View3D(new StubEditor(new FontDocument()), new View3DOptions { FrameLabel = "Frame Mesh" });
        // The imported-mesh and vfx editors pass F for Frame.
        var commands = view.Commands(new KeyBinding(InputCode.KeyF));

        var frame = Assert.Single(commands, c => c.Name == "Frame Mesh");
        Assert.NotNull(frame.Shortcuts);
        Assert.DoesNotContain(frame.Shortcuts, k => k.Key == InputCode.KeyF);
        Assert.Contains(frame.Shortcuts, k => Is(k, InputCode.KeyHome));

        // F is Frame Selected's alone, and no view command has Shift+F (the .mesh editor's Make
        // Face; elsewhere it does nothing).
        var withF = commands.Where(c => c.Shortcuts?.Any(k => Is(k, InputCode.KeyF)) == true).ToList();
        Assert.Equal("Frame Selected", Assert.Single(withF).Name);
        Assert.DoesNotContain(commands, c => c.Shortcuts?.Any(k => Is(k, InputCode.KeyF, shift: true)) == true);
    }
}
