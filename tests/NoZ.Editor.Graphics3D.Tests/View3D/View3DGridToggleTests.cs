//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The 3D view's grid toggle: Ctrl+' (the 2D workspace's grid key) is the view's ToggleGrid in
//  Blender's scheme, and while a 3D editor is open its command takes the key over from the
//  workspace's common Toggle Grid (CommandManager), which keeps it everywhere else.
//

using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

[Collection(nameof(View3DShadingSettingsTests))]
public class View3DGridToggleTests
{
    private static readonly KeyBinding CtrlQuote = new(InputCode.KeyQuote, ctrl: true);

    [Fact]
    public void BlenderSchemeBindsCtrlQuoteToToggleGrid()
    {
        View3DControls.ApplyBlender();
        var keys = View3DControls.Shortcuts(View3DAction.ToggleGrid);
        Assert.NotNull(keys);
        var key = Assert.Single(keys);
        Assert.Equal(InputCode.KeyQuote, key.Key);
        Assert.True(key.Ctrl);
        Assert.False(key.Alt);
        Assert.False(key.Shift);
    }

    [Fact]
    public void AnEditorCommandOnTheSameKeyTakesOverTheCommonOne()
    {
        var common = new Command("Toggle Grid", () => { }, [CtrlQuote]);
        var undo = new Command("Undo", () => { }, [new KeyBinding(InputCode.KeyZ, ctrl: true)]);
        var view = new Command("Toggle Grid", () => { }, [CtrlQuote]);
        try
        {
            CommandManager.RegisterCommon([common, undo]);
            CommandManager.RegisterWorkspace([]);

            // No editor open: the workspace's (2D) grid command.
            Assert.Contains(common, CommandManager.Filtered("grid"));

            // A 3D editor open: its command alone, the common one with no key left out.
            CommandManager.RegisterEditor([view]);
            var shown = CommandManager.Filtered("").ToList();
            Assert.Contains(view, shown);
            Assert.DoesNotContain(common, shown);
            Assert.Contains(undo, shown);

            // Closed again: the common one is back.
            CommandManager.RegisterEditor(null);
            Assert.Contains(common, CommandManager.Filtered("grid"));
        }
        finally
        {
            CommandManager.Shutdown();
        }
    }

    [Fact]
    public void ACommonCommandKeepsItsOtherKeys()
    {
        var common = new Command("Redo", () => { }, [new KeyBinding(InputCode.KeyY, ctrl: true), new KeyBinding(InputCode.KeyZ, ctrl: true, shift: true)]);
        var view = new Command("Redo", () => { }, [new KeyBinding(InputCode.KeyZ, ctrl: true, shift: true)]);
        try
        {
            CommandManager.RegisterCommon([common]);
            CommandManager.RegisterEditor([view]);
            var shown = CommandManager.Filtered("redo").ToList();
            Assert.Contains(common, shown);
            Assert.Contains(view, shown);
        }
        finally
        {
            CommandManager.Shutdown();
        }
    }
}
