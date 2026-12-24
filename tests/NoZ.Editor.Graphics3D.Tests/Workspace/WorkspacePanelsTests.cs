//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The workspace's side panels: one outliner, one inspector, the same in the workspace and every
//  editor. Their widths come from the user's toggles, the widths dragged and the window alone
//  (Workspace.PanelWidths takes nothing about the open editor), so entering or leaving an editor
//  never moves the view between them. One width per side, held to the side's minimum; a small
//  window squeezes both by one rule (the middle keeps ContentMinShare).
//

using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class WorkspacePanelsTests : IDisposable
{
    private const float Bar = 4f;
    private readonly float _outliner = Workspace.OutlinerSize;
    private readonly float _inspector = Workspace.InspectorSize;
    private readonly bool _showOutliner = Workspace.ShowOutliner;
    private readonly bool _showInspector = Workspace.ShowInspector;

    public WorkspacePanelsTests()
    {
        if (!Workspace.ShowOutliner) Workspace.ToggleOutliner();
        if (!Workspace.ShowInspector) Workspace.ToggleInspector();
    }

    public void Dispose()
    {
        Workspace.SetPanelSizes(_outliner, _inspector);
        if (Workspace.ShowOutliner != _showOutliner) Workspace.ToggleOutliner();
        if (Workspace.ShowInspector != _showInspector) Workspace.ToggleInspector();
    }

    [Fact]
    public void AWideWindowShowsTheDraggedWidths()
    {
        Workspace.SetPanelSizes(300f, 320f);
        Workspace.PanelWidths(2000f, Bar, out var outliner, out var inspector);
        Assert.Equal(300f, outliner);
        Assert.Equal(320f, inspector);
    }

    [Fact]
    public void EachSideHasOneMinimum()
    {
        Workspace.SetPanelSizes(100f, 50f);
        Assert.Equal(Workspace.OutlinerMinWidth, Workspace.OutlinerSize);
        Assert.Equal(Workspace.InspectorMinWidth, Workspace.InspectorSize);
    }

    [Fact]
    public void ASmallWindowSqueezesBothAndKeepsTheMiddlesShare()
    {
        Workspace.SetPanelSizes(300f, 300f);
        const float width = 900f;
        Workspace.PanelWidths(width, Bar, out var outliner, out var inspector);
        Assert.True(outliner < 300f && inspector < 300f);
        Assert.Equal(width * Workspace.ContentMinShare, width - outliner - inspector - 2 * Bar, 3);
        // The dragged widths are kept for when the window grows.
        Assert.Equal(300f, Workspace.OutlinerSize);
        Assert.Equal(300f, Workspace.InspectorSize);
    }

    [Fact]
    public void AHiddenSideTakesNoWidthAndLeavesTheOtherAlone()
    {
        Workspace.SetPanelSizes(280f, 310f);
        Workspace.ToggleOutliner();
        Workspace.PanelWidths(2000f, Bar, out var outliner, out var inspector);
        Assert.Equal(0f, outliner);
        Assert.Equal(310f, inspector);

        Workspace.ToggleOutliner();
        Workspace.ToggleInspector();
        Workspace.PanelWidths(2000f, Bar, out outliner, out inspector);
        Assert.Equal(280f, outliner);
        Assert.Equal(0f, inspector);
    }
}
