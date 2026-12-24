//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The editor's commands: the common ones (always there), then the open editor's (else the
//  workspace's). A shortcut both a common command and the open editor's commands have is the
//  editor's while it is open (Ctrl+' toggles the 3D view's grid in a 3D editor, the workspace's
//  2D grid elsewhere); the common command keeps its other shortcuts, and leaves the command
//  palette while the editor takes all of them.
//

namespace NoZ.Editor;

public static class CommandManager
{
    private static Command[] _common = [];
    private static Command[] _workspace = [];
    private static Command[]? _editor;

    public static void Init()
    {
    }

    public static void Shutdown()
    {
        _common = [];
        _workspace = [];
        _editor = null;
    }

    public static void RegisterCommon(Command[] commands) => _common = commands;
    public static void RegisterWorkspace(Command[] commands) => _workspace = commands;
    public static void RegisterEditor(Command[]? commands) => _editor = commands;

    private static bool CheckFilter(Command cmd, string filter) =>
        string.IsNullOrEmpty(filter) || cmd.Name.Contains(filter, StringComparison.OrdinalIgnoreCase);

    public static IEnumerable<Command> Filtered(string filter)
    {
        foreach (var cmd in _common)
            if (CheckFilter(cmd, filter) && !IsTakenOver(cmd))
                yield return cmd;

        var commands = _editor ?? _workspace;
        foreach (var cmd in commands)
            if (CheckFilter(cmd, filter))
                yield return cmd;
    }

    // The open editor has a command on this shortcut.
    private static bool EditorHas(KeyBinding shortcut)
    {
        if (_editor == null) return false;
        foreach (var cmd in _editor)
        {
            if (cmd.Shortcuts == null) continue;
            foreach (var key in cmd.Shortcuts)
                if (key.Key == shortcut.Key && key.Ctrl == shortcut.Ctrl && key.Alt == shortcut.Alt && key.Shift == shortcut.Shift)
                    return true;
        }
        return false;
    }

    // A common command every shortcut of which the open editor's commands have.
    private static bool IsTakenOver(Command cmd)
    {
        if (cmd.Shortcuts is not { Length: > 0 } shortcuts) return false;
        foreach (var shortcut in shortcuts)
            if (!EditorHas(shortcut)) return false;
        return true;
    }

    private static bool ProcessShortcuts(Command cmd, bool shift, bool ctrl, bool alt, bool common = false)
    {
        if (cmd.Shortcuts == null)
            return false;

        foreach (var shortcut in cmd.Shortcuts)
        {
            if (shift != shortcut.Shift) continue;
            if (alt != shortcut.Alt) continue;
            if (ctrl != shortcut.Ctrl) continue;
            if (!Input.WasButtonPressed(shortcut.Key)) continue;
            if (common && EditorHas(shortcut)) continue;

            Input.ConsumeButton(shortcut.Key);
            cmd.Handler();
            return true;
        }

        return false;
    }

    public static bool ProcessShortcuts()
    {
        var shift = Input.IsShiftDown();
        var ctrl = Input.IsCtrlDown();
        var alt = Input.IsAltDown();

        foreach (var cmd in _common)
            if (ProcessShortcuts(cmd, shift, ctrl, alt, common: true))
                return true;

        var commands = _editor ?? _workspace;
        foreach (var cmd in commands)
            if (ProcessShortcuts(cmd, shift, ctrl, alt))
                return true;

        return false;
    }
}
