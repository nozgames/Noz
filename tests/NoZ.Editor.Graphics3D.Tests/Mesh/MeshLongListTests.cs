//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A mesh with thousands of named planes in its editor's outliner (Outliner.cs): only the rows in view are drawn,
//  and the list scrolls, selects and renames as a short one does. The editor's own outliner, input and layout, with
//  nothing drawn.
//

using System.Numerics;
using System.Reflection;
using System.Text;
using NoZ.Platform;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

[Collection("Workspace")]
public sealed class MeshLongListTests : IDisposable
{
    private const int Planes = 2000;
    private const float Width = 300f, Height = 720f, RowHeight = EditorStyle.Control.Height;
    private static readonly Vector2 Screen = new(Width, Height);
    private const BindingFlags Hidden = BindingFlags.Static | BindingFlags.NonPublic;

    private readonly IPlatform? _oldPlatform = Application.Platform;
    private readonly object? _oldFont = Field("_defaultFont").GetValue(null), _oldSize = Field("_size").GetValue(null);
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"many_planes_{Guid.NewGuid():N}.mesh");
    private readonly MeshDocument _document;

    public MeshLongListTests()
    {
        SetPlatform(new NullPlatform());
        Field("_defaultFont").SetValue(null, new Font());
        Field("_size").SetValue(null, Screen);
        MeshDocument.RegisterDef();
        ElementTree.InitTree();
        File.WriteAllText(_file, Strip());
        _document = (MeshDocument)Project.Create(_file)!;
        _document.Load();
        Assert.Null(_document.SourceError);
        Workspace.BeginChainForTests(new MeshEditor(_document));
        Verb("meshoutliner unfold planes");
        Frame(2);
    }

    public void Dispose()
    {
        UI.ClearHot();
        Workspace.EndChainForTests();
        Project.Remove(_document);
        File.Delete(_file);
        Field("_defaultFont").SetValue(null, _oldFont);
        Field("_size").SetValue(null, _oldSize);
        SetPlatform(_oldPlatform);
    }

    private static FieldInfo Field(string name) => typeof(UI).GetField(name, Hidden)!;

    private static void SetPlatform(IPlatform? platform) =>
        typeof(Application).GetProperty(nameof(Application.Platform))!.SetValue(null, platform);

    private static string Strip()
    {
        var text = new StringBuilder("version 2\npalette palette\nvertices {\n");
        for (var i = 0; i <= Planes; i++) text.Append(FormattableString.Invariant($"    v {i * 0.1f:0.###} 0 0\n    v {i * 0.1f:0.###} 0 1\n"));
        text.Append("}\nfaces {\n");
        for (var i = 0; i < Planes; i++) text.Append($"    f {2 * i} {2 * i + 1} {2 * i + 3} {2 * i + 2} gradient=stone tone=0.5 plane=p{i}\n");
        return text.Append("}\n").ToString();
    }

    private static void Verb(params string[] lines)
    {
        EditorAutomation.RunSteps(lines);
        Assert.Null(EditorAutomation.Failure);
    }

    // The input on the last frame's tree, then the panel, as the application runs them.
    private static void Frame(int frames = 1, params PlatformEvent[] events)
    {
        for (var f = 0; f < frames; f++)
        {
            Input.BeginFrame();
            foreach (var e in events) Input.ProcessEvent(e);
            events = [];
            Input.Update();
            ElementTree.HandleInput();
            var frame = Field("_frame");
            frame.SetValue(null, (ushort)(UI.Frame + 1));
            Field("_prevHotId").SetValue(null, ElementTree._hotId);
            ElementTree._prevHotId = ElementTree._hotId;
            ElementTree.Begin(Screen);
            Outliner.UpdateUI();
            ElementTree.End();
            if (ElementTree._hotId != WidgetId.None && !ElementTree.IsWidgetValid(ElementTree._hotId)) ElementTree._hotId = WidgetId.None;
        }
    }

    // The rows with a name drawn last, and where.
    private static List<WidgetInfo> Rows()
    {
        var widgets = new List<WidgetInfo>();
        ElementTree.GetWidgets(widgets);
        return [.. widgets.Where(w => w.Text.Length > 1 && w.Text[0] == 'p' && char.IsDigit(w.Text[1]))];
    }

    private static WidgetInfo Row(string name) => Rows().Single(w => w.Text == name);

    private static void Point(Rect at) => ElementTree.MouseWorldPosition = at.Center;

    private static void Click(string name)
    {
        Point(Row(name).ScreenRect);
        Frame(2);
        Frame(1, PlatformEvent.MouseDown(InputCode.MouseLeft));
        Frame(1, PlatformEvent.MouseUp(InputCode.MouseLeft));
        Frame(2);
    }

    // Rows next to each other, none missing from the view.
    private static void AssertViewIsFull()
    {
        var rows = Rows();
        Assert.InRange(rows.Count, 20, 60);
        for (var i = 1; i < rows.Count; i++)
        {
            Assert.Equal(int.Parse(rows[i - 1].Text[1..]) + 1, int.Parse(rows[i].Text[1..]));
            Assert.Equal(rows[i - 1].ScreenRect.Y + RowHeight, rows[i].ScreenRect.Y, 0.01f);
        }
        Assert.True(rows[0].Text == "p0" || rows[0].ScreenRect.Y <= 0f);
        Assert.True(rows[^1].Text == $"p{Planes - 1}" || rows[^1].ScreenRect.Bottom >= Height);
    }

    [Fact]
    public void ItOpensWithTheRowsInViewAndScrollsToItsEnd()
    {
        AssertViewIsFull();
        Assert.Equal("p0", Rows()[0].Text);

        // The wheel, there and back, never past a row that is missing.
        ElementTree.MouseWorldPosition = Screen / 2;
        for (var i = 0; i < 30; i++)
        {
            Frame(1, PlatformEvent.MouseScroll(0, i % 3 == 0 ? 7 : -20));
            AssertViewIsFull();
        }

        // Far in one go, and to the end: all the rows' height is there.
        for (var at = 0f; at <= Planes * RowHeight; at += 1777f)
        {
            Frame(1, PlatformEvent.MouseScroll(0, -60));
            AssertViewIsFull();
        }
        while (Rows()[^1].Text != $"p{Planes - 1}") Frame(1, PlatformEvent.MouseScroll(0, -500));
        Frame(1, PlatformEvent.MouseScroll(0, -500));
        AssertViewIsFull();
        Assert.InRange(Row($"p{Planes - 1}").ScreenRect.Bottom, Height - 40f, Height + 0.5f);
    }

    [Fact]
    public void TheLastIsSelectedAndRenamedInPlace()
    {
        var last = $"p{Planes - 1}";
        // Asked for from elsewhere: the list scrolls to it, and its name is asked for in its row.
        Verb("meshselect mode face");
        var editor = (MeshEditor)Workspace.ActiveEditor!;
        typeof(MeshEditor).GetMethod("BeginPlaneRename", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(editor, [last]);
        Frame(4);
        Assert.Contains(Rows(), r => r.Text == $"p{Planes - 2}");
        Frame(1, PlatformEvent.TextInputEvent("the end"));
        // Scrolled away while it is typed in, it goes on.
        ElementTree.MouseWorldPosition = Screen / 2;
        Frame(1, PlatformEvent.MouseScroll(0, 400));
        Frame(2);
        Assert.DoesNotContain(Rows(), r => r.Text == $"p{Planes - 2}");
        Frame(1, PlatformEvent.KeyDown(InputCode.KeyEnter));
        Frame(1, PlatformEvent.KeyUp(InputCode.KeyEnter));
        Frame(2);
        Verb($"meshplane expect faces \"the end\" 1", $"meshplane expect faces {last} 0", $"meshplane expect planes {Planes}");

        while (!Rows().Exists(r => r.Text == $"p{Planes - 2}" && r.ScreenRect.Bottom < Height)) Frame(1, PlatformEvent.MouseScroll(0, -500));
        Frame(2);
        Click($"p{Planes - 2}");
        Assert.Equal([Planes - 2], _document.BoundSelection().SelectedFaces());
    }

    // What is folded away or drawn takes no more than the view's rows, and the frame holds it.
    [Fact]
    public void AFrameDrawsNoMoreThanItsView()
    {
        var widgets = new List<WidgetInfo>();
        ElementTree.GetWidgets(widgets);
        Assert.InRange(widgets.Count, 10, 100);
        Verb("meshoutliner fold planes");
        Frame(2);
        Assert.Empty(Rows());
    }
}
