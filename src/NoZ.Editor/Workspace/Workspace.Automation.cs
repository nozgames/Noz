//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The `workspace` script verb (tooling, allocates freely): the workspace's camera and who holds
//  the mouse's drags, to check that a drag never leaks between the workspace and an editor.
//
//    workspace                         logs the state, the camera, the workspace's drag and middle
//                                      pan, the active editor's view drag, relative mode, capture,
//                                      the context menu
//    workspace mark                    remembers the camera (position and zoom)
//    workspace expect still|moved      the camera is where `mark` left it, or has moved since
//    workspace expect idle             no drag anywhere: not the workspace's, not a middle pan,
//                                      not the editor's view; no relative mouse mode, no capture
//    workspace expect menu|nomenu      the context menu is open, or not
//    workspace panels                  logs the side panels (shown, width, splitter bar) and the
//                                      middle's rect (the editor's view between them), in window
//                                      pixels
//    workspace panels mark             remembers them
//    workspace panels expect same      they are as `panels mark` left them (to the pixel)
//    workspace drag outliner|inspector <dx>
//                                      drags the side's splitter bar dx window pixels (right +),
//                                      as a person would (a `drag` step from the bar's middle)
//    workspace outliner|inspector show|hide|toggle
//                                      the side's toggle (as its toolbar button)
//    workspace savesettings            writes the user settings (.noz/project.cfg) now, as quitting
//                                      outside a script does (an automated run never saves them)
//    workspace palette                 logs the asset palette: list or grid, the items, the scroll,
//                                      the selected one and whether its row is in view
//    workspace palette assets|sounds|sprites
//                                      opens it (Ctrl+P; a sound layer's; a sprite field's)
//    workspace palette expect selected <name> | items <n> | closed
//                                      selected: and its whole row is in view
//    workspace tree                    logs the project tree: the search, its rows, the scroll and
//                                      the open folders (Workspace.Tree.Automation.cs: every
//                                      `workspace tree ...`)
//    workspace trace <frames>          logs the panels, the middle and the camera every frame for
//                                      the next <frames> (a jump or slide shows as changing lines)
//

using System.Numerics;

namespace NoZ.Editor;

public static partial class Workspace
{
    private static (Vector2 Position, float Zoom)? _markedCamera;

    private static string? _markedPanels;
    private static int _traceFrames;

    private static void RegisterVerb() => EditorAutomation.RegisterVerb("workspace", RunVerb);

    private static Rect ToWindow(Rect r)
    {
        if (UI.Camera == null || r.Width <= 0) return r;
        var a = UI.Camera.WorldToScreen(r.Position);
        var b = UI.Camera.WorldToScreen(r.Position + r.Size);
        return new Rect(a.X, a.Y, b.X - a.X, b.Y - a.Y);
    }

    private static string RectText(Rect r) => FormattableString.Invariant($"{r.X:0.#} {r.Y:0.#} {r.Width:0.#}x{r.Height:0.#}");

    // The side panels and the middle as laid out last frame, in window pixels.
    private static string DescribePanels()
    {
        var outliner = ToWindow(UI.GetElementWorldRect(WidgetIds.OutlinerSplitter));
        var inspector = ToWindow(UI.GetElementWorldRect(WidgetIds.InspectorSplitter));
        var middle = ToWindow(ViewportRect);
        return FormattableString.Invariant(
            $"panels: outliner {(outliner.Width > 0 ? $"bar {outliner.X:0.#}" : "hidden")} (size {_outlinerSize:0.#}), inspector {(inspector.Width > 0 ? $"bar {inspector.X:0.#}" : "hidden")} (size {_inspectorSize:0.#}), middle {RectText(middle)}");
    }

    // Called once a frame (Update): the trace's lines.
    private static void UpdateTrace()
    {
        if (_traceFrames <= 0) return;
        _traceFrames--;
        Log.Info(FormattableString.Invariant($"trace: {State} {_activeDocument?.Name ?? "-"}, {DescribePanels()}, camera {_camera.Position.X:0.###} {_camera.Position.Y:0.###} zoom {_zoom:0.###}"));
    }

    private static string Describe()
    {
        var editorDrag = _activeEditor?.ViewDragButton ?? InputCode.None;
        var platform = Application.Platform;
        return FormattableString.Invariant(
            $"workspace: state {State}, camera {_camera.Position.X:0.###} {_camera.Position.Y:0.###} zoom {_zoom:0.###}, drag {(_drag.IsDragging ? _drag.Button.ToString() : "none")}, press {_drag.PressButton}, middle pan {(_middlePanning ? "on" : "off")}, editor drag {editorDrag}, relative {(platform?.IsRelativeMouseMode == true ? "on" : "off")}, capture {(platform?.IsMouseCaptured == true ? "on" : "off")}, menu {(UI.IsPopupMenuOpen(WidgetIds.ContextMenu) ? "open" : "closed")}, mouse {_mousePosition.X:0} {_mousePosition.Y:0}");
    }

    private static string? RunPaletteVerb(string[] args)
    {
        var text = AssetPalette.Describe();
        switch (args.Length > 2 ? args[2] : "")
        {
            case "":
                Log.Info(text);
                return null;
            case "assets": AssetPalette.Open(); return null;
            case "sounds": AssetPalette.OpenSounds(); return null;
            case "sprites": AssetPalette.OpenSprites(); return null;
            case "expect" when args.Length > 3:
                Log.Info(text);
                var ok = args[3] switch
                {
                    "closed" => !AssetPalette.IsOpen,
                    "selected" when args.Length > 4 => text.EndsWith($"selected {args[4]} (in view)", StringComparison.Ordinal),
                    "items" when args.Length > 4 => text.Contains($", {args[4]} items,"),
                    _ => false,
                };
                return ok ? null : $"workspace: expected the palette's {string.Join(' ', args.Skip(3))}; {text}";
        }
        return "workspace: palette [assets|sounds|sprites | expect selected <name>|items <n>|closed]";
    }

    private static string? RunVerb(string[] args)
    {
        if (args.Length < 2)
        {
            Log.Info(Describe());
            return null;
        }
        switch (args[1])
        {
            case "panels" when args.Length == 2:
                Log.Info(DescribePanels());
                return null;
            case "panels" when args[2] == "mark":
                _markedPanels = DescribePanels();
                Log.Info(_markedPanels);
                return null;
            case "panels" when args[2] == "expect" && args.Length > 3 && args[3] == "same":
            {
                var now = DescribePanels();
                Log.Info(now);
                if (_markedPanels == null) return "workspace: panels expect same: no `workspace panels mark` before it";
                return now == _markedPanels ? null : $"workspace: expected the panels as marked ({_markedPanels}); {now}";
            }
            case "drag" when args.Length > 3 && args[2] is "outliner" or "inspector":
            {
                var bar = ToWindow(UI.GetElementWorldRect(args[2] == "outliner" ? WidgetIds.OutlinerSplitter : WidgetIds.InspectorSplitter));
                if (bar.Width <= 0) return $"workspace: drag {args[2]}: the {args[2]} is hidden";
                var dx = float.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture);
                var c = bar.Center;
                EditorAutomation.Insert(FormattableString.Invariant($"drag {c.X:0.#} {c.Y:0.#} {c.X + dx:0.#} {c.Y:0.#} 12"), "frames 3");
                return null;
            }
            case "outliner" or "inspector" when args.Length > 2:
            {
                var outliner = args[1] == "outliner";
                var shown = outliner ? _showOutliner : _showInspector;
                var want = args[2] switch { "show" => true, "hide" => false, "toggle" => !shown, _ => shown };
                if (args[2] is not ("show" or "hide" or "toggle")) return $"workspace: {args[1]} show|hide|toggle";
                if (want != shown)
                {
                    if (outliner) ToggleOutliner(); else ToggleInspector();
                }
                return null;
            }
            case "tree":
                return RunTreeVerb(args);
            case "palette":
                return RunPaletteVerb(args);
            case "savesettings":
                UserSettings.Save();
                return null;
            case "trace" when args.Length > 2:
                _traceFrames = int.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture);
                return null;
            case "mark":
                _markedCamera = (_camera.Position, _zoom);
                Log.Info(Describe());
                return null;
            case "expect" when args.Length > 2:
            {
                var text = Describe();
                Log.Info(text);
                switch (args[2])
                {
                    case "still" or "moved":
                    {
                        if (_markedCamera is not { } mark) return "workspace: expect still|moved: no `workspace mark` before it";
                        var moved = Vector2.Distance(mark.Position, _camera.Position) > 1e-4f || MathF.Abs(mark.Zoom - _zoom) > 1e-4f;
                        if (args[2] == "still" && moved) return $"workspace: expected the camera where it was marked ({mark.Position.X:0.###} {mark.Position.Y:0.###}); {text}";
                        if (args[2] == "moved" && !moved) return $"workspace: expected the camera to have moved since the mark; {text}";
                        return null;
                    }
                    case "idle":
                    {
                        var platform = Application.Platform;
                        if (_drag.IsDragging || _middlePanning || (_activeEditor?.ViewDragButton ?? InputCode.None) != InputCode.None ||
                            platform?.IsRelativeMouseMode == true || platform?.IsMouseCaptured == true)
                            return $"workspace: expected no drag, relative mode or capture; {text}";
                        return null;
                    }
                    case "menu":
                        return UI.IsPopupMenuOpen(WidgetIds.ContextMenu) ? null : $"workspace: expected the context menu open; {text}";
                    case "nomenu":
                        return UI.IsPopupMenuOpen(WidgetIds.ContextMenu) ? $"workspace: expected no context menu; {text}" : null;
                }
                break;
            }
        }
        return "workspace: [mark | expect still|moved|idle|menu|nomenu | panels [mark | expect same] | drag outliner|inspector <dx> | outliner|inspector show|hide|toggle | palette ... | tree ... | trace <frames>]";
    }
}
