//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Tab in the level editor (LevelTab.cs, LevelEditor.Nested.cs): the active placed mesh or
//  entity opens its mesh nested at its own placement; anything else active, or nothing, and Tab
//  leaves as it always has; back from the nested editor, the object it was opened from is the
//  active one (the selection kept); and, through the workspace's chain, a nested placement
//  closes back with Tab to the level it was opened from.
//

using System.Numerics;
using NoZ.Editor;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

[Collection("Workspace")]
public class LevelTabTests : IDisposable
{
    private const string Sample = """
        version 1
        group kit {
            mesh portal_1 asset=base_portal { position 0 0 -11.5; yaw 180 }
            mesh tilted asset=wall_4 { position 2 1 3; rotation 10 20 30; scale 1.5 }
        }
        clip ceiling kind=clip { position 0 13.25 0; size 42 0.5 44 }
        entity target_1 asset=base_target { position 12.5 0 6; yaw 90 }
        marker spawn_1 type=arrows { position -3 0 8; yaw 180; size 0.5 0.5 0.5 }
        light lamp_1 { position -7.5 2.2 -19.5; color 1 0.72 0.42; radius 6; intensity 0.9; flicker 0.1 }

        """;

    private static LevelFile Level() => LevelFile.Parse(Sample.Replace("\r\n", "\n"), "test.level");

    [Theory]
    [InlineData("portal_1")]
    [InlineData("tilted")]
    public void TabOnASelectedPlacementOpensItAtItsFrame(string name)
    {
        var obj = Level().Find(name)!;
        Assert.Equal(LevelTab.TabAction.Open, LevelTab.Tab(obj));
        Assert.True(LevelTab.Frame(obj, out var frame));
        Assert.Equal(obj.Matrix, frame);
        // The piece's own origin is where the level places it.
        Assert.Equal(obj.Position, Vector3.Transform(Vector3.Zero, frame));
    }

    [Fact]
    public void AnEntityOpens()
    {
        var entity = Level().Find("target_1")!;
        Assert.Equal(LevelObjectKind.Entity, entity.Kind);
        Assert.Equal(LevelTab.TabAction.Open, LevelTab.Tab(entity));
        Assert.True(LevelTab.Frame(entity, out var frame));
        // Yaw 90: its -Z (the way it faces) turned toward -X.
        var ahead = Vector3.TransformNormal(-Vector3.UnitZ, frame);
        Assert.Equal(-1f, ahead.X, 4);
        Assert.Equal(entity.Position, Vector3.Transform(Vector3.Zero, frame));
    }

    [Theory]
    [InlineData(null)]                  // nothing selected: Tab leaves, as it always has
    [InlineData("kit")]                 // a group
    [InlineData("ceiling")]             // a clip box
    [InlineData("spawn_1")]             // a marker
    [InlineData("lamp_1")]              // a light
    public void TabWithNothingToOpenLeavesAsBefore(string? active)
    {
        var obj = active == null ? null : Level().Find(active);
        Assert.Equal(LevelTab.TabAction.Leave, LevelTab.Tab(obj));
        Assert.False(LevelTab.Opens(obj));
    }

    [Fact]
    public void BackKeepsTheSelectionWithThePlacementActive()
    {
        // Opened by Tab: it was the active one, nothing changes (the rest of the selection kept).
        Assert.Equal(LevelTab.BackAction.Keep, LevelTab.Back("portal_1", selected: true, active: "portal_1"));
        // Selected among others, another active (the outliner's Ctrl+click, then Open in Context
        // from a script): it becomes the active one, the others stay selected.
        Assert.Equal(LevelTab.BackAction.MakeActive, LevelTab.Back("portal_1", selected: true, active: "tilted"));
        // Opened by `level open` without selecting it: it alone is selected.
        Assert.Equal(LevelTab.BackAction.SelectAlone, LevelTab.Back("portal_1", selected: false, active: null));
    }

    // ---- through the workspace's chain ----

    private static readonly AssetType StubType = AssetType.FromString("LTB_");
    private const string Extension = ".leveltabtest";
    private static readonly DocumentDef Def = new()
    {
        Type = StubType,
        Name = "LevelTabTest",
        Extensions = [Extension],
        Factory = _ => new StubDocument(),
    };

    private sealed class StubDocument : Document;

    static LevelTabTests()
    {
        Project.RegisterDef(Def);
        DocumentView.Set<StubDocument>(new DocumentView { EditorFactory = document => new Stub(document) });
    }

    private readonly List<Document> _documents = [];

    public void Dispose()
    {
        Workspace.EndChainForTests();
        foreach (var document in _documents) Project.Remove(document);
    }

    private Document NewDocument(string name)
    {
        var document = Project.Create(Path.Combine(Path.GetTempPath(), name + Extension))!;
        _documents.Add(document);
        return document;
    }

    // The level's part of it: its selection, Tab by LevelTab, the frame and the resume as the
    // level editor has them (LevelEditor.Nested.cs), without a view.
    private sealed class Stub(Document document) : DocumentEditor(document)
    {
        public LevelFile? Level;
        public readonly HashSet<string> Selected = new(StringComparer.Ordinal);
        public string? Active;
        public Func<string, Document?>? DocumentOf;

        public bool Tab()
        {
            var active = Active != null ? Level!.Find(Active) : null;
            if (LevelTab.Tab(active) == LevelTab.TabAction.Open && DocumentOf!(active!.Asset) is { } mesh)
                return OpenNested(mesh, new NestedContext(LevelEditor.PlacementContext, active.Name));
            return Workspace.LeaveOneForTests();
        }

        public override bool TryGetContextFrame(NestedContext context, out Matrix4x4 frame)
        {
            frame = Matrix4x4.Identity;
            return context.Kind == LevelEditor.PlacementContext && LevelTab.Frame(Level?.Find(context.Name), out frame);
        }

        public override void OnResume(DocumentEditor closed)
        {
            if (Level == null || closed.Context is not { Kind: LevelEditor.PlacementContext } context) return;
            switch (LevelTab.Back(context.Name, Selected.Contains(context.Name), Active))
            {
                case LevelTab.BackAction.MakeActive: Active = context.Name; break;
                case LevelTab.BackAction.SelectAlone: Selected.Clear(); Selected.Add(context.Name); Active = context.Name; break;
            }
        }
    }

    [Fact]
    public void TabInAndTabBackKeepsTheSelection()
    {
        var level = new Stub(NewDocument("base")) { Level = Level() };
        var portal = NewDocument("base_portal");
        level.DocumentOf = asset => asset == "base_portal" ? portal : null;
        Workspace.BeginChainForTests(level);

        level.Selected.UnionWith(["portal_1", "spawn_1"]);
        level.Active = "portal_1";
        Assert.True(level.Tab());
        Workspace.StepNestedForTests();

        var nested = Workspace.ActiveEditor!;
        Assert.Equal(2, Workspace.NestedDepth);
        Assert.Same(portal, nested.Document);
        Assert.Equal("placement portal_1", nested.Context!.Text);
        Assert.Equal(level.Level!.Find("portal_1")!.Matrix, Workspace.NestedFrame(nested));

        Assert.False(Workspace.LeaveOneForTests());         // Tab in the nested editor: one closes
        Workspace.StepNestedForTests();
        Assert.Same(level, Workspace.ActiveEditor);
        Assert.Equal(["portal_1", "spawn_1"], level.Selected.Order(StringComparer.Ordinal));
        Assert.Equal("portal_1", level.Active);
    }

    [Fact]
    public void TabWithNothingSelectedOpensNothing()
    {
        var level = new Stub(NewDocument("base_empty")) { Level = Level(), DocumentOf = _ => throw new InvalidOperationException("nothing to open") };
        Workspace.BeginChainForTests(level);
        var opens = Workspace.NestedOpens;
        Assert.True(level.Tab());                           // the root leaves to the workspace, as before
        Workspace.StepNestedForTests();
        Assert.Equal(opens, Workspace.NestedOpens);
        Assert.Equal(1, Workspace.NestedDepth);

        level.Selected.Add("spawn_1");                      // a marker: nothing to open either
        level.Active = "spawn_1";
        Assert.True(level.Tab());
        Workspace.StepNestedForTests();
        Assert.Equal(opens, Workspace.NestedOpens);
    }
}
