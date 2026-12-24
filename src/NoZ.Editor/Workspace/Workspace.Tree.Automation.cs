//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The `workspace tree` script verb (tooling, allocates freely): the project tree in the left
//  panel, driven with real presses. A folder is named by its path from the project
//  (assets/character/figure) or as the tree shows it (character/figure, engine/shader); a file
//  the same, or by its name alone. A row out of view is scrolled to first; one whose folder is
//  closed isn't there to press.
//
//    workspace tree                    logs the search, the rows, the scroll and the open folders
//    workspace tree expand|collapse <folder>
//                                      presses the folder's row, unless it is so already
//    workspace tree click <folder|file>
//                                      presses the row (a file: as picking it)
//    workspace tree hover <folder|file>
//                                      moves the mouse onto the row
//    workspace tree search <text>      clicks the search box and types in place of what it has
//    workspace tree clear              presses the search box's clear button
//    workspace tree scroll <offset>    scrolls to an offset (UI units, a row is 27)
//    workspace tree mark               remembers the open folders, the search and the scroll
//    workspace tree expect same        they are as `mark` left them
//    workspace tree expect open|closed <folder>
//                                      the fold kept for the folder (a search doesn't change it)
//    workspace tree expect row|norow <folder|file>
//                                      the tree has a row for it (in view or not)
//    workspace tree expect rows <n> | files <n>
//                                      how many rows there are, how many of them files
//    workspace tree expect scroll <offset>
//                                      to a unit
//    workspace tree expect search <text>|none
//    workspace tree expect shown|hidden
//                                      the tree (with its search box) is in the panel, or not
//

using System.Globalization;

namespace NoZ.Editor;

public static partial class Workspace
{
    private static string? _markedTree;

    private static float TreeScrollOffset => UI.GetScrollOffset(WidgetIds.TreeScroll);
    private static bool IsTreeShown => ElementTree.IsWidgetValid(WidgetIds.TreeScroll);

    private static string DescribeTree(bool rows = true)
    {
        var count = rows ? $"{ProjectTree.Rows.Count} rows ({ProjectTree.Rows.Count(r => r.File != null)} files), " : "";
        return FormattableString.Invariant(
            $"tree: {(IsTreeShown ? "shown" : "hidden")}, search '{ProjectTree.Search}', {count}scroll {TreeScrollOffset:0.#}, open [{string.Join(", ", ProjectTree.OpenFolders)}]");
    }

    private static string? RunTreeVerb(string[] args)
    {
        if (args.Length == 2)
        {
            Log.Info(DescribeTree());
            return null;
        }
        var rest = string.Join(' ', args.Skip(3));
        switch (args[2])
        {
            case "expand" or "collapse" when rest.Length > 0:
            {
                var row = ProjectTree.FindRow(rest);
                if (row < 0 || ProjectTree.Rows[row].Folder == null) return $"workspace: tree {args[2]}: no row for a folder '{rest}'; {DescribeTree()}";
                if (ProjectTree.Rows[row].Open == (args[2] == "expand")) return null;
                return PressTreeRow("click", rest);
            }
            case "click" or "hover" when rest.Length > 0:
                return PressTreeRow(args[2], rest);
            // The row scrolled to a step ago: now, or not at all.
            case "click!" or "hover!" when rest.Length > 0:
                return PressTreeRow(args[2][..^1], rest, scrolled: true);
            case "search" when rest.Length > 0:
            {
                if (!IsTreeShown) return "workspace: tree search: the tree isn't shown";
                var c = ToWindow(UI.GetElementWorldRect(WidgetIds.TreeSearch)).Center;
                EditorAutomation.Insert(FormattableString.Invariant($"click {c.X:0.#} {c.Y:0.#}"), "key ctrl+a", "text " + rest, "frames 2");
                return null;
            }
            case "clear":
            {
                if (ProjectTree.Search.Length == 0) return null;
                var button = ToWindow(UI.GetElementWorldRect(WidgetIds.TreeSearchClear));
                if (!IsTreeShown || button.Width <= 0) return "workspace: tree clear: no clear button shown";
                EditorAutomation.Insert(FormattableString.Invariant($"click {button.Center.X:0.#} {button.Center.Y:0.#}"), "frames 2");
                return null;
            }
            case "scroll" when args.Length > 3:
                if (!IsTreeShown) return "workspace: tree scroll: the tree isn't shown";
                UI.SetScrollOffset(WidgetIds.TreeScroll, float.Parse(args[3], CultureInfo.InvariantCulture));
                EditorAutomation.Insert("frames 2");
                return null;
            case "mark":
                _markedTree = DescribeTree(rows: false);
                Log.Info(_markedTree);
                return null;
            case "expect" when args.Length > 3:
                return ExpectTree(args[3], string.Join(' ', args.Skip(4)));
        }
        return "workspace: tree [expand|collapse <folder> | click|hover <folder|file> | search <text> | clear | scroll <offset> | mark | expect same|open|closed|row|norow|rows|files|scroll|search|shown|hidden ...]";
    }

    private static string? PressTreeRow(string action, string path, bool scrolled = false)
    {
        if (!IsTreeShown) return $"workspace: tree {action}: the tree isn't shown";
        var row = ProjectTree.FindRow(path);
        if (row < 0) return $"workspace: tree {action}: no row for '{path}'; {DescribeTree()}";
        var rect = UI.GetElementWorldRect(WidgetIds.TreeRow + row);
        var view = UI.GetElementWorldRect(WidgetIds.TreeScroll);
        if (rect.Height <= 0 || rect.Y < view.Y || rect.Y + rect.Height > view.Y + view.Height)
        {
            if (scrolled) return $"workspace: tree {action}: '{path}' didn't scroll into view; {DescribeTree()}";
            UI.SetScrollOffset(WidgetIds.TreeScroll, MathF.Max(0, (row + 0.5f) * TreeRowHeight - view.Height * 0.5f));
            EditorAutomation.Insert("frames 2", $"workspace tree {action}! \"{path}\"");
            return null;
        }
        var c = ToWindow(rect).Center;
        EditorAutomation.Insert(FormattableString.Invariant($"{(action == "hover" ? "move" : "click")} {c.X:0.#} {c.Y:0.#}"), "frames 2");
        return null;
    }

    private static string? ExpectTree(string what, string value)
    {
        var text = DescribeTree();
        Log.Info(text);
        var number = float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : float.NaN;
        var ok = true;
        switch (what)
        {
            case "same":
                if (_markedTree == null) return "workspace: tree expect same: no `workspace tree mark` before it";
                return DescribeTree(rows: false) == _markedTree ? null : $"workspace: expected the tree as marked ({_markedTree}); {text}";
            case "open" or "closed":
            {
                // A folder in a closed one, or not in the search, has no row: its path from the project.
                var row = ProjectTree.FindRow(value);
                var folder = row >= 0 && ProjectTree.Rows[row].Folder is { } f ? f.Path : value;
                ok = ProjectTree.IsOpen(folder) == (what == "open");
                break;
            }
            case "row": ok = ProjectTree.FindRow(value) >= 0; break;
            case "norow": ok = ProjectTree.FindRow(value) < 0; break;
            case "rows": ok = ProjectTree.Rows.Count == number; break;
            case "files": ok = ProjectTree.Rows.Count(r => r.File != null) == number; break;
            case "scroll": ok = MathF.Abs(TreeScrollOffset - number) <= 1f; break;
            case "search": ok = ProjectTree.Search == (value == "none" ? "" : value); break;
            case "shown": ok = IsTreeShown; break;
            case "hidden": ok = !IsTreeShown; break;
            default: return $"workspace: tree expect {what}: same|open|closed|row|norow|rows|files|scroll|search|shown|hidden";
        }
        return ok ? null : $"workspace: expected the tree's {what} {value}; {text}";
    }
}
