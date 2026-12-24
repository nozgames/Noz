//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The 3D view's tool column (View3D.Tools.cs): a mode's tools, the first chosen until another
//  is, the chosen one kept per kind in the user's settings (across a save and a load, every mesh
//  the same), a running tool lit in place of the chosen one, a choice told to the mode; and the
//  Fill tool's region (MeshPaint.Region): the faces joined to the clicked one on its gradient.
//

using NoZ.Editor;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

[Collection(nameof(View3DShadingSettingsTests))]
public class View3DToolTests
{
    private static View3DToolSet Paint(Action<string>? chosen = null, Func<string?>? running = null) => new()
    {
        Kind = "test_paint",
        Tools =
        [
            new View3DTool("soft", null!, "Soft Brush"),
            new View3DTool("hard", null!, "Hard Brush"),
            new View3DTool("fill", null!, "Fill") { Key = "Shift+K" },
        ],
        Chosen = chosen,
        Running = running,
    };

    [Fact]
    public void TheFirstToolIsChosenUntilAnotherIs()
    {
        Editor3DViewSettings.ResetShading();
        var set = Paint();
        Assert.Equal("soft", set.Active);
        Assert.Equal("soft", set.Lit);
        Assert.False(set.Choose("knife"));
        Assert.Equal("soft", set.Active);
        Editor3DViewSettings.ResetShading();
    }

    [Fact]
    public void AChoiceIsToldToTheModeAndKeptForTheKind()
    {
        Editor3DViewSettings.ResetShading();
        string? told = null;
        var set = Paint(name => told = name);
        Assert.True(set.Choose("HARD"));
        Assert.Equal("hard", told);
        Assert.Equal("hard", set.Active);
        Assert.True(set.IsActive("hard"));
        // Another set of the same kind (another mesh's editor) has the same choice.
        Assert.Equal("hard", Paint().Active);
        // A kept name that isn't this mode's: the first.
        Editor3DViewSettings.SetTool("test_paint", "gone");
        Assert.Equal("soft", Paint().Active);
        Editor3DViewSettings.ResetShading();
    }

    [Fact]
    public void ARunningToolIsLitInPlaceOfTheChosenOne()
    {
        Editor3DViewSettings.ResetShading();
        string? running = "fill";
        var set = Paint(running: () => running);
        Assert.Equal("soft", set.Active);
        Assert.Equal("fill", set.Lit);
        running = null;
        Assert.Equal("soft", set.Lit);
        Editor3DViewSettings.ResetShading();
    }

    [Fact]
    public void TheChoicesSurviveASaveAndALoad()
    {
        Editor3DViewSettings.ResetShading();
        var changes = 0;
        var previous = Editor3DViewSettings.ToolChanged;
        Editor3DViewSettings.ToolChanged = () => changes++;
        try
        {
            Editor3DViewSettings.SetTool("mesh_paint", "face");
            Editor3DViewSettings.SetTool("mesh_paint", "face");     // the same: no change
            Editor3DViewSettings.SetTool("mesh_weight", "hard");
            Assert.Equal(2, changes);
        }
        finally
        {
            Editor3DViewSettings.ToolChanged = previous;
        }

        var saved = new PropertySet();
        Editor3DViewSettings.SaveUserSettings(saved);
        Assert.Equal("face", saved.GetString("view_3d", "tool_mesh_paint", ""));
        Assert.Equal("hard", saved.GetString("view_3d", "tool_mesh_weight", ""));

        Editor3DViewSettings.ResetShading();
        Assert.Null(Editor3DViewSettings.GetTool("mesh_paint"));
        Editor3DViewSettings.LoadUserSettings(PropertySet.Load(saved.SaveToString())!);
        Assert.Equal("face", Editor3DViewSettings.GetTool("mesh_paint"));
        Assert.Equal("hard", Editor3DViewSettings.GetTool("mesh_weight"));
        Editor3DViewSettings.ResetShading();
    }

    // A 4 x 2 strip of quads: columns 0-1 stone_grey, 2-3 wood_brown (face = row * 4 + column).
    private static MeshFile Strip()
    {
        var text = new System.Text.StringBuilder("version 1\npalette palette\nvertices {\n");
        for (var j = 0; j < 3; j++)
            for (var i = 0; i < 5; i++)
                text.Append($"    v {i} {j} 0\n");
        text.Append("}\nfaces {\n");
        for (var r = 0; r < 2; r++)
            for (var c = 0; c < 4; c++)
            {
                var a = r * 5 + c;
                text.Append($"    f {a} {a + 1} {a + 6} {a + 5} gradient={(c < 2 ? "stone_grey" : "wood_brown")}\n");
            }
        text.Append("}\n");
        return MeshFile.Parse(text.ToString(), "strip.mesh");
    }

    [Fact]
    public void TheFillRegionIsTheJoinedFacesOnTheClickedGradient()
    {
        var mesh = Strip();
        var topology = MeshTopology.Build(mesh);
        var paint = new MeshPaint(mesh);
        var region = paint.Region(topology, 0, out var count);
        Assert.NotNull(region);
        Assert.Equal(4, count);
        for (var f = 0; f < 8; f++) Assert.Equal(f % 4 < 2, region![f]);

        region = paint.Region(topology, 7, out count);
        Assert.Equal(4, count);
        for (var f = 0; f < 8; f++) Assert.Equal(f % 4 >= 2, region![f]);

        Assert.Null(paint.Region(topology, 99, out count));
        Assert.Equal(0, count);
    }

    [Fact]
    public void AHiddenFaceCutsTheRegion()
    {
        var mesh = Strip();
        var topology = MeshTopology.Build(mesh);
        // Hide faces 1 and 5 (column 1): face 0's region is column 0 alone; a hidden seed none.
        var hidden = new bool[8];
        hidden[1] = hidden[5] = true;
        var paint = new MeshPaint(mesh, hidden);
        var region = paint.Region(topology, 0, out var count);
        Assert.Equal(2, count);
        Assert.True(region![0] && region[4]);
        Assert.False(region[1] || region[5]);
        Assert.Null(paint.Region(topology, 1, out _));
    }
}
