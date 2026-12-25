//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The keys on the screen for a pad (UI.PadKeyboard.cs): a box opens them only where the application
//  draws them. A box laid out and given a pad's buttons, with nothing drawn.
//

using System.Numerics;
using System.Reflection;
using NoZ.Platform;
using Xunit;

namespace NoZ.Tests;

public sealed class PadKeyboardTests : IDisposable
{
    private static readonly WidgetId Screen = new(900001), Box = new(910000);
    private static readonly Font Plain = MakeFont();
    private static readonly PadKeyboardStyle Style = new()
    {
        Text = new TextStyle { Font = Plain, FontSize = 20f },
        Key = new ButtonStyle { Font = Plain, FontSize = 20f, Width = 40f, Height = 40f },
        WideKey = new ButtonStyle { Font = Plain, FontSize = 20f, Width = 90f, Height = 40f },
    };
    private static readonly FieldInfo Frame = typeof(UI).GetField("_frame", BindingFlags.Static | BindingFlags.NonPublic)!;
    private static bool _ready;

    private readonly IPlatform? _oldPlatform = Application.Platform;
    private bool _draws, _lines;
    private Action? _afterBox;
    private string? _typed;
    private string _text = "ab";

    public PadKeyboardTests()
    {
        SetPlatform(new NullPlatform());
        if (!_ready) ElementTree.InitTree();
        _ready = true;
        ElementTree.PadFocusEnabled = true;
        Run(default, 3);
        Assert.Equal(Box, ElementTree.PadFocusId);
    }

    public void Dispose()
    {
        _draws = false;
        Run(default, 3);
        ElementTree.PadFocusEnabled = false;
        VirtualGamepad.Unplug();
        VirtualGamepad.Pump();
        Input.BeginFrame();
        SetPlatform(_oldPlatform);
    }

    // A font without glyphs: nothing here reads the text's width.
    private static Font MakeFont()
    {
        if (Asset.GetDef(AssetType.Font) == null) Font.RegisterDef();
        return new Font();
    }

    private static void SetPlatform(IPlatform? platform) =>
        typeof(Application).GetProperty(nameof(Application.Platform))!.SetValue(null, platform);

    // A frame as the application runs it: the pad's events, the input on last frame's tree, then drawing.
    private void Run(ushort buttons, int frames = 1)
    {
        for (var f = 0; f < frames; f++)
        {
            Input.BeginFrame();
            VirtualGamepad.Set(new GamepadReport { Buttons = buttons });
            VirtualGamepad.Pump();
            if (_typed != null) Input.ProcessEvent(PlatformEvent.TextInputEvent(_typed));
            _typed = null;
            Input.Update();
            ElementTree.HandleInput();
            Frame.SetValue(null, (ushort)(UI.Frame + 1));
            ElementTree.Begin(new Vector2(1920, 1080));
            ElementTree.PadScreen(Screen, Box);
            _text = UI.TextInput(Box, _text, new TextInputStyle { Font = Plain, FontSize = 20f, Width = 200f, Height = 40f }, multiLine: _lines);
            _afterBox?.Invoke();
            if (_draws) UI.PadKeyboard(Style);
            ElementTree.End();
        }
    }

    private void Press(ushort button)
    {
        Run(button, 2);
        Run(default, 2);
    }

    // A box typed in keeps its own text over the caller's: one that changes it meanwhile sets the
    // box's, after it is drawn (an effect's text that a save put together with another program's).
    [Fact]
    public void ABoxTypedInTakesATextThatIsSetAfterIt()
    {
        UI.SetHot(Box);
        Run(default, 2);
        _text = "other";
        Run(default);
        Assert.Equal("ab", _text);
        _afterBox = () => UI.SetWidgetText(Box, _text = "other");
        Run(default);
        _afterBox = null;
        Run(default, 2);
        Assert.Equal("other", _text);
        UI.ClearHot();
    }

    // What is drawn after a box asks of the box, not of the widget before it: a name typed is taken when the box is left,
    // once, with what was typed, by Enter as by a press beside it.
    [Fact]
    public void ABoxThatIsLeftSaysSoOnce()
    {
        var (hot, left, had) = (0, 0, "");
        _afterBox = () =>
        {
            if (UI.IsHot()) hot++;
            if (UI.HotExit()) (left, had) = (left + 1, _text);
        };
        UI.SetHot(Box);
        Run(default, 2);
        _typed = "xy";
        Run(default, 2);
        Assert.Equal((4, 0), (hot, left));
        UI.EnterText();
        Run(default, 3);
        Assert.Equal((4, 1), (hot, left));
        Assert.Contains("xy", had);
        _afterBox = null;
    }

    // Ctrl+S in a field (the editor's Workspace.Update): entered as with Enter; many lines keep the focus and gain none.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhatIsTypedIsEnteredWithoutEnter(bool lines)
    {
        _lines = lines;
        UI.SetHot(Box);
        Run(default, 2);
        _typed = "xy";
        Run(default, 2);
        UI.EnterText();
        Run(default, 2);
        Assert.Contains("xy", _text);
        Assert.DoesNotContain("\n", _text);
        Assert.Equal(lines, ElementTree.IsHot(Box));
        UI.ClearHot();
        Run(default, 2);
        // Asked for with no box in focus it is not kept for the next one.
        UI.EnterText();
        Run(default);
        UI.SetHot(Box);
        Run(default, 2);
        Assert.True(ElementTree.IsHot(Box));
        UI.ClearHot();
        _lines = false;
    }

    [Fact]
    public void ABoxOpensNoKeysWhereNothingDrawsThem()
    {
        var accepts = ElementTree.PadAccepts;
        Press(GamepadReport.A);
        Assert.Equal(accepts + 1, ElementTree.PadAccepts);
        Assert.False(UI.PadKeyboardOpen);
    }

    [Fact]
    public void ABoxOpensTheKeysThatAreDrawnAndHasWhatIsTyped()
    {
        _draws = true;
        Run(default);
        Press(GamepadReport.A);
        Assert.True(UI.PadKeyboardOpen);
        Press(GamepadReport.X);
        Assert.Equal("a", _text);
        Press(GamepadReport.B);
        Assert.False(UI.PadKeyboardOpen);
    }

    [Fact]
    public void KeysNoLongerDrawnAreClosedAndStayClosed()
    {
        _draws = true;
        Run(default);
        Press(GamepadReport.A);
        Assert.True(UI.PadKeyboardOpen);
        _draws = false;
        Run(default, 3);
        Assert.False(UI.PadKeyboardOpen);
        _draws = true;
        Run(default, 3);
        Assert.False(UI.PadKeyboardOpen);
    }
}
