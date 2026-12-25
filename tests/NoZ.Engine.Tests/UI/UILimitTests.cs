//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  More UI than a frame can hold (ElementTree.cs): what there is no room for is left out, whichever limit it is,
//  and nothing else happens: no crash, no press of a widget that isn't there, one line in the log, no memory.
//

using System.Numerics;
using System.Reflection;
using NoZ.Platform;
using Xunit;

namespace NoZ.Tests;

[Collection("Alone")]
public sealed class UILimitTests : IDisposable
{
    private static readonly WidgetId List = new(1UL << 32), Row = new(2UL << 32), Inner = new(3UL << 32), Box = new(4UL << 32), First = new(5UL << 32);
    private static readonly Font Plain = MakeFont();
    private static readonly TextInputStyle BoxStyle = new() { Font = Plain, FontSize = 20f, Width = 200f, Height = 40f };
    private static readonly string Long = new('x', 1000);
    private static readonly FieldInfo Said = typeof(ElementTree).GetField("_saidFull", BindingFlags.Static | BindingFlags.NonPublic)!;

    private readonly IPlatform? _oldPlatform = Application.Platform;
    private readonly Action<LogLevel, string>? _oldListener = Log.Listener;
    private readonly List<string> _said = [];

    public UILimitTests()
    {
        SetPlatform(new NullPlatform());
        ElementTree.InitTree();
        Said.SetValue(null, false);
        Log.Listener = (level, text) => { if (level == LogLevel.Warning) _said.Add(text); };
    }

    public void Dispose()
    {
        Frame(static () => { });
        Log.Listener = _oldListener;
        SetPlatform(_oldPlatform);
    }

    private static Font MakeFont()
    {
        if (Asset.GetDef(AssetType.Font) == null) Font.RegisterDef();
        return new Font();
    }

    private static void SetPlatform(IPlatform? platform) =>
        typeof(Application).GetProperty(nameof(Application.Platform))!.SetValue(null, platform);

    private static void Frame(Action draw)
    {
        Input.BeginFrame();
        Input.Update();
        ElementTree.HandleInput();
        ElementTree.Begin(new Vector2(1920, 1080));
        draw();
        ElementTree.End();
    }

    private static void Fill(string what)
    {
        for (var i = 0; i < 6000; i++)
            switch (what)
            {
                case "elements":
                    ElementTree.BeginPadding(default);
                    ElementTree.Spacer(1);
                    ElementTree.EndPadding();
                    break;
                case "widgets":
                    ElementTree.BeginWidget(Row + i);
                    ElementTree.EndWidget();
                    break;
                case "texts":
                    ElementTree.Text("a", Plain, 20f, Color.White);
                    break;
                case "long texts":
                    ElementTree.Text(Long, Plain, 20f, Color.White);
                    break;
            }
    }

    private static void FullScreen(string what)
    {
        ElementTree.BeginWidget(First);
        ElementTree.EndWidget();
        using (UI.BeginScrollable(List))
        using (UI.BeginColumn())
        {
            Fill(what);
            // All that a screen draws after it, left out.
            using (UI.BeginRow(Inner, new ContainerStyle { Background = Color.White, Padding = 4 }))
            {
                Assert.False(UI.WasPressed());
                UI.Text("a", new TextStyle { Font = Plain });
                UI.Button(Inner + 1, "b", new ButtonStyle { Font = Plain });
                UI.TextInput(Box, "abc", BoxStyle);
                using (UI.BeginCursor(SystemCursor.Text)) { }
            }
        }
        UI.ScrollBar(Inner + 2, List, ScrollBarStyle.Default with { Visibility = ScrollBarVisibility.Always });
        using (UI.BeginPopup(Inner + 3, new PopupStyle())) UI.Spacer(3);
    }

    [Theory]
    [InlineData("elements")]
    [InlineData("widgets")]
    [InlineData("texts")]
    [InlineData("long texts")]
    public void WhatThereIsNoRoomForIsLeftOut(string what)
    {
        for (var f = 0; f < 5; f++) Frame(() => FullScreen(what));

        Assert.True(ElementTree.IsWidgetValid(First));
        Assert.True(ElementTree.IsWidgetValid(List));
        Assert.False(ElementTree.IsWidgetValid(Inner));
        Assert.False(ElementTree.IsWidgetValid(Box));
        Assert.Equal(0, ElementTree.PopupCount);
        Assert.Equal(0f, UI.GetScrollOffset(Inner));
        var line = Assert.Single(_said);
        Assert.Contains("the rest is left out", line);

        // The next frame has all its room again.
        Frame(() =>
        {
            ElementTree.BeginWidget(Inner);
            ElementTree.EndWidget();
        });
        Assert.True(ElementTree.IsWidgetValid(Inner));
    }

    // What asks for the widget it stands in, inside of what was left out, isn't told of the one around it.
    [Fact]
    public void AWidgetLeftOutIsNotPressedWithTheOneAroundIt()
    {
        var pressed = false;
        Frame(() =>
        {
            ElementTree.BeginWidget(First);
            ElementTree.SetWidgetFlag(First, WidgetFlags.Pressed);
            Assert.True(UI.WasPressed());
            using (UI.BeginColumn())
            {
                Fill("elements");
                using (UI.BeginRow(Inner))
                {
                    pressed |= UI.WasPressed();
                    using (UI.BeginRow(Inner + 1)) pressed |= UI.WasPressed();
                    pressed |= UI.WasPressed();
                }
            }
            ElementTree.EndWidget();
        });
        Assert.False(pressed);
    }

    // The text typed in a box isn't lost when there is no more room around it.
    [Fact]
    public void ABoxBeingTypedInKeepsItsText()
    {
        var text = "abc";
        void Draw(bool full)
        {
            text = UI.TextInput(Box, text, BoxStyle);
            using (UI.BeginColumn())
                if (full) Fill("long texts");
        }
        void Type(string typed)
        {
            Input.BeginFrame();
            Input.ProcessEvent(PlatformEvent.TextInputEvent(typed));
            Input.Update();
            ElementTree.HandleInput();
            ElementTree.Begin(new Vector2(1920, 1080));
            Draw(true);
            ElementTree.End();
        }

        Frame(() => Draw(false));
        UI.SetHot(Box);
        Frame(() => Draw(true));
        Frame(() => Draw(true));
        Type("d");
        Assert.Equal("d", text);        // (it was selected whole)
        Type("ef");
        Assert.Equal("def", text);

        // One that no frame has the room for: left as it is.
        text = new string('y', 200_000);
        UI.ClearHot();
        for (var f = 0; f < 3; f++) Frame(() => Draw(false));
        UI.SetHot(Box);
        for (var f = 0; f < 3; f++) Frame(() => Draw(false));
        Assert.Equal(200_000, text.Length);
        UI.ClearHot();
    }

    [Fact]
    public void AFullFrameAllocatesNothing()
    {
        Action draw = static () => { using (UI.BeginColumn()) { Fill("elements"); Fill("widgets"); Fill("texts"); } };
        for (var f = 0; f < 5; f++) Frame(draw);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var f = 0; f < 20; f++) Frame(draw);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
