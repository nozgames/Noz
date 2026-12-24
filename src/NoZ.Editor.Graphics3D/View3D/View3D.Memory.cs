//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What a 3D view remembers of a document for the editor session (View3DOptions.RememberView:
//  the .mesh and level editors), so Tab out and back in, or another document opened and this one
//  again, lands where the view was:
//
//    camera      the orbit (yaw, pitch, target, distance, perspective or orthographic, Auto
//                Perspective's orthographic too) and the workspace camera the view is projected
//                through (its pan and zoom are the 3D view's), put back in place of framing.
//    shading     the choice and X-ray of every shading kind the view showed (an editor's modes may
//                show more than one: the .mesh editor's View mode has its own), written back into
//                the kinds' settings (Editor3DViewSettings) on the way in; the grid on or off.
//
//  In memory only (a weak table keyed by the document, nothing written to the .meta or the
//  settings beyond what the person chose): a new editor session starts framed as ever. The
//  editor's own state (the .mesh editor's mode, bones, clip) is the editor's to remember
//  (MeshEditor.View.cs).
//

using System.Numerics;
using System.Runtime.CompilerServices;

namespace NoZ.Editor.Graphics3D;

public sealed class View3DMemory
{
    public OrbitState Orbit { get; init; }
    // The workspace point in the middle of the viewport, and its zoom.
    public Vector2 WorkspaceCenter { get; init; }
    public float WorkspaceZoom { get; init; }
    public bool HasWorkspace { get; init; }
    public bool ShowGrid { get; init; } = true;
    public Dictionary<string, View3DShading> Shading { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, View3DXRay> XRaySolid { get; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed partial class View3D
{
    private static readonly ConditionalWeakTable<Document, View3DMemory> _memory = new();

    private View3DOptions _options = new();
    // Every shading kind this view showed (its options may change: the .mesh editor's modes).
    private readonly HashSet<string> _shadingKinds = new(StringComparer.OrdinalIgnoreCase);
    // What the first Begin puts back (null: nothing remembered, framed as ever).
    private View3DMemory? _restore;
    private bool _restoreLooked;
    // The workspace camera as the view last drew (leaving puts the workspace's own back first).
    private (Vector2 Center, float Zoom)? _lastWorkspace;

    public View3DOptions Options
    {
        get => _options;
        set
        {
            _options = value;
            _shadingKinds.Add(value.ShadingKind);
        }
    }

    // The view came back to where it was (a remembered view was put back).
    public bool Restored { get; private set; }

    public static bool HasMemory(Document document) => _memory.TryGetValue(document, out _);

    public static void Forget(Document document) => _memory.Remove(document);

    // The editor is closing: the view as it is, for the next session on this document.
    public void Remember()
    {
        if (!Options.RememberView) return;
        var memory = new View3DMemory
        {
            Orbit = Orbit.State,
            WorkspaceCenter = _lastWorkspace?.Center ?? default,
            WorkspaceZoom = _lastWorkspace?.Zoom ?? 1f,
            HasWorkspace = _lastWorkspace != null,
            ShowGrid = ShowGrid,
        };
        foreach (var kind in _shadingKinds)
        {
            if (Editor3DViewSettings.TryGetShading(kind, out var shading)) memory.Shading[kind] = shading;
            if (Editor3DViewSettings.TryGetXRay(kind, out var solid)) memory.XRaySolid[kind] = solid;
        }
        _memory.AddOrUpdate(_editor.Document, memory);
    }

    // On the first Begin, after the editor framed itself: the remembered orbit and shading.
    private void RestoreRemembered()
    {
        _restoreLooked = true;
        if (!Options.RememberView || !_memory.TryGetValue(_editor.Document, out var memory)) return;
        _restore = memory;
        Orbit.Restore(memory.Orbit);
        ShowGrid = memory.ShowGrid;
        foreach (var (kind, shading) in memory.Shading) Editor3DViewSettings.SetShading(kind, shading);
        foreach (var (kind, xray) in memory.XRaySolid) Editor3DViewSettings.SetXRay(kind, xray);
        Restored = true;
    }

    // The workspace where the view had it, else framed on the document.
    private void FrameWorkspaceOnEnter()
    {
        if (_restore is { HasWorkspace: true } memory) Workspace.CenterOn(memory.WorkspaceCenter, memory.WorkspaceZoom);
        else if (FrameWorkspace != null) FrameWorkspace();
        else Workspace.FrameRect(Bounds);
    }
}
