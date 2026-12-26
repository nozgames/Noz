//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Whose a key and a click are: Escape and Enter in a text box (TextInputStyle.KeepsKeys), and the mouse while a
//  button of the pad is waited for (ElementTree.PadFocusHeld).
//

using System.Numerics;
using System.Reflection;
using NoZ.Platform;
using Xunit;

namespace NoZ.Tests;

[Collection("Alone")]
public sealed class TextBoxKeysTests : IDisposable
{
    private static readonly WidgetId Box = new(7UL << 32);
    private static readonly Font Plain = MakeFont();

    private readonly IPlatform? _oldPlatform = Application.Platform;
    private readonly Vector2 _oldMouse = ElementTree.MouseWorldPosition;
    private string _text = "abc";
    private bool _keeps;

    public TextBoxKeysTests()
    {
        SetPlatform(new NullPlatform());
        ElementTree.InitTree();
        Frame();
    }

    public void Dispose()
    {
        ElementTree.PadFocusHeld = false;
        Frame(PlatformEvent.KeyUp(InputCode.KeyEscape), PlatformEvent.KeyUp(InputCode.KeyEnter), PlatformEvent.MouseUp(InputCode.MouseLeft));
        UI.ClearHot();
        Frame();
        ElementTree.MouseWorldPosition = _oldMouse;
        SetPlatform(_oldPlatform);
    }

    private static Font MakeFont()
    {
        if (Asset.GetDef(AssetType.Font) == null) Font.RegisterDef();
        return new Font();
    }

    private static void SetPlatform(IPlatform? platform) =>
        typeof(Application).GetProperty(nameof(Application.Platform))!.SetValue(null, platform);

    private void Frame(params PlatformEvent[] events)
    {
        Input.BeginFrame();
        foreach (var e in events) Input.ProcessEvent(e);
        Input.Update();
        ElementTree.HandleInput();
        ElementTree.Begin(new Vector2(1920, 1080));
        _text = UI.TextInput(Box, _text, new TextInputStyle { Font = Plain, FontSize = 20f, Width = 200f, Height = 40f, KeepsKeys = _keeps });
        ElementTree.End();
    }

    [Theory]
    [InlineData(InputCode.KeyEscape, false)]
    [InlineData(InputCode.KeyEscape, true)]
    [InlineData(InputCode.KeyEnter, false)]
    [InlineData(InputCode.KeyEnter, true)]
    public void ABoxThatKeepsItsKeysIsLeftAndNobodyElseHears(InputCode key, bool keeps)
    {
        _keeps = keeps;
        UI.SetHot(Box);
        Frame();
        Frame();
        Assert.True(ElementTree.IsHot(Box));
        Frame(PlatformEvent.KeyDown(key));
        Assert.False(ElementTree.IsHot(Box));
        Assert.Equal(!keeps, Input.WasButtonPressed(key));
    }

    [Fact]
    public void AnUnchangedTextIsNoNewString()
    {
        object Shown() => typeof(ElementTree).GetField("_shownText", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        UI.SetHot(Box);
        Frame();
        Frame();
        var before = Shown();
        Assert.Equal("abc", before);
        Frame();
        Assert.Same(before, Shown());
        Frame(PlatformEvent.TextInputEvent("d"));
        Assert.Equal("d", Shown());             // (it was selected whole)
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhileAButtonIsWaitedForTheMousePressesNothing(bool held)
    {
        Assert.True(UI.GetElementRect(Box).Width > 0);
        ElementTree.MouseWorldPosition = UI.GetElementWorldRect(Box).Center;
        ElementTree.PadFocusHeld = held;
        Frame(PlatformEvent.MouseDown(InputCode.MouseLeft));
        Assert.Equal(!held, (ElementTree.GetWidgetFlags(Box) & WidgetFlags.Pressed) != 0);
    }
}
