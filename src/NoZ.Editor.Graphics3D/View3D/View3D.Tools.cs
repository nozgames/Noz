//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The view's tool column, Blender's toolbar (T) and Unity's tools: a column of icon buttons in
//  the view's top left corner, under the header strip, one per tool of the editor's mode, one lit.
//
//    tools       an editor gives its mode's tools (Tools: a View3DToolSet a mode, null: no column):
//                each a name (the verbs' and the settings' word), an icon, a label and the key
//                that picks it, if any (the tooltip: "Label   Key", to the button's right). A
//                press chooses it (Choose): kept per kind of mode in the user's settings
//                (Editor3DViewSettings.GetTool / SetTool: `view_3d tool_<kind>`, written at
//                once), so every document of the kind opens with it and so does the next start;
//                the mode's first tool until one is chosen.
//    lit         the chosen tool, or the one the mode is running now (Running: the mesh editor's
//                knife started by K while Select is chosen): keys that pick or start a tool light
//                its button.
//    layout      top left of the container the toolbar is drawn in, under the strip (its height
//                as last laid out), a margin in from the corner as the navigation gizmo is in
//                the top right; the column is a widget (ToolColumn): a press on it, between its
//                buttons too, is never the scene's (IsOverScene). The breadcrumb and the context
//                eye are on the strip above it, the gizmo in the other corner.
//
//  Script verbs (View3D.cs's `view3d`): `view3d tools` (the mode's kind, its tools, the chosen
//  and the lit one), `view3d tool <name>` (a press of its button), `view3d tool hover <name>` (the
//  mouse on its button, then a `wait` shows the tooltip), `view3d expect tool <name>` (the lit
//  one), `view3d expect tool chosen <name>`; `state` has `view3d.tool`.
//

using System.Text;
using System.Text.Json.Nodes;

namespace NoZ.Editor.Graphics3D;

// One tool of a mode: its name (verbs, settings), icon, label and the key that picks it (shown
// in the tooltip; null: none).
public sealed record View3DTool(string Name, Sprite Icon, string Label)
{
    public string? Key { get; init; }
    // More words for the tooltip, after the label and key (what a click does with it).
    public string? Hint { get; init; }

    public string Tooltip
    {
        get
        {
            var text = Key is { Length: > 0 } ? $"{Label}   {Key}" : Label;
            return Hint is { Length: > 0 } ? $"{text}: {Hint}" : text;
        }
    }
}

// A mode's tools (the column while the mode is on): its kind (the settings' key), its tools in
// order (the first the default), what it runs now, and what to do when another is chosen.
public sealed class View3DToolSet
{
    public required string Kind { get; init; }
    public required IReadOnlyList<View3DTool> Tools { get; init; }
    // A tool the mode is running now, lit in place of the chosen one (null: none).
    public Func<string?>? Running { get; init; }
    // After a choice changed the chosen tool (the name chosen).
    public Action<string>? Chosen { get; init; }

    public View3DTool? Find(string name)
    {
        foreach (var tool in Tools)
            if (string.Equals(tool.Name, name, StringComparison.OrdinalIgnoreCase)) return tool;
        return null;
    }

    // The tool chosen (kept in the settings; the first one until one is, or when the kept one
    // isn't this mode's).
    public string Active => Editor3DViewSettings.GetTool(Kind) is { } kept && Find(kept) is { } tool ? tool.Name : Tools[0].Name;

    // The tool shown lit: the one running, else the chosen one.
    public string Lit => Running?.Invoke() is { } running && Find(running) is { } tool ? tool.Name : Active;

    public bool IsActive(string name) => string.Equals(Active, name, StringComparison.OrdinalIgnoreCase);

    // Chooses a tool by name (false: not one of this mode's). Choosing the chosen one again still
    // tells the mode (a press of the lit button while another runs: back to it).
    public bool Choose(string name)
    {
        if (Find(name) is not { } tool) return false;
        Editor3DViewSettings.SetTool(Kind, tool.Name);
        Chosen?.Invoke(tool.Name);
        return true;
    }
}

public sealed partial class View3D
{
    private static partial class WidgetIds
    {
        public static partial WidgetId ToolColumn { get; }
        public static partial WidgetId ToolButton { get; }
    }

    // The editor's mode's tools (null, or a function giving null: no column).
    public Func<View3DToolSet?>? Tools { get; set; }

    public View3DToolSet? ToolSet => Tools?.Invoke();

    // The mouse is over the tool column (a press there is never the scene's).
    public bool IsOverTools => UI.IsHovered(WidgetIds.ToolColumn);

    private void ToolColumnUI()
    {
        if (ToolSet is not { Tools.Count: > 0 } set) return;
        var strip = UI.GetElementWorldRect(WidgetIds.Toolbar);
        var top = (strip.Height > 0f ? strip.Height : 0f) + NavMargin;
        var lit = set.Lit;
        using (UI.BeginContainer(new ContainerStyle
               {
                   AlignX = Align.Min, AlignY = Align.Min, Width = Size.Fit, Height = Size.Fit,
                   Margin = new EdgeInsets(top, NavMargin, 0f, 0f),
               }))
        using (UI.BeginCursor(new SpriteCursor(EditorAssets.Sprites.CursorArrow)))
        using (UI.BeginColumn(WidgetIds.ToolColumn, EditorStyle.ViewToolbar.Group with { Background = EditorStyle.Palette.Popup }))
        {
            for (var i = 0; i < set.Tools.Count; i++)
            {
                var tool = set.Tools[i];
                if (ViewToolbar.ColumnButton(WidgetIds.ToolButton + i, tool.Icon, tool.Tooltip, string.Equals(tool.Name, lit, StringComparison.OrdinalIgnoreCase)))
                    set.Choose(tool.Name);
            }
        }
    }

    // `view3d tools`: the mode's tools, the chosen and the lit one.
    private string ToolsText()
    {
        if (ToolSet is not { } set) return "no tools in this mode";
        var text = new StringBuilder($"tools ({set.Kind}):");
        foreach (var tool in set.Tools)
        {
            text.Append(' ').Append(tool.Name);
            if (tool.Key is { Length: > 0 }) text.Append($" [{tool.Key}]");
        }
        text.Append($"; chosen {set.Active}, lit {set.Lit}");
        return text.ToString();
    }

    private JsonNode? ToolJson()
    {
        if (ToolSet is not { } set) return null;
        var tools = new JsonArray();
        foreach (var tool in set.Tools) tools.Add((JsonNode)tool.Name);
        return new JsonObject { ["kind"] = set.Kind, ["tool"] = set.Lit, ["chosen"] = set.Active, ["tools"] = tools };
    }

    // `view3d tool <name> | hover <name>`, `view3d tools`.
    private string? ToolVerb(string name, string[] args)
    {
        if (args[1] == "tools")
        {
            Log.Info($"{name}: {ToolsText()}");
            return null;
        }
        if (ToolSet is not { } set) return $"{name}: no tools in this mode";
        var hover = args.Length > 3 && args[2] == "hover";
        if (args.Length < 3) return $"{name}: tool <name> | tool hover <name> ({ToolsText()})";
        var wanted = args[hover ? 3 : 2];
        var index = -1;
        for (var i = 0; i < set.Tools.Count; i++)
            if (string.Equals(set.Tools[i].Name, wanted, StringComparison.OrdinalIgnoreCase)) index = i;
        if (index < 0) return $"{name}: no tool `{wanted}` in this mode ({ToolsText()})";
        if (!hover) return set.Choose(wanted) ? null : $"{name}: tool {wanted} refused";
        var rect = UI.GetElementWorldRect(WidgetIds.ToolButton + index);
        if (rect.Width <= 0f) return $"{name}: the {wanted} button isn't laid out yet (a frame first)";
        EditorAutomation.MoveToUI(rect.Center);
        return null;
    }

    // `view3d expect tool <name>` (the lit one) | `expect tool chosen <name>`.
    private string? ExpectTool(string name, string[] args)
    {
        if (ToolSet is not { } set) return $"{name}: expected a tool, this mode has none";
        var chosen = args.Length > 4 && args[3] == "chosen";
        var want = args[chosen ? 4 : 3];
        var have = chosen ? set.Active : set.Lit;
        return string.Equals(have, want, StringComparison.OrdinalIgnoreCase) ? null : $"{name}: expected tool {(chosen ? "chosen " : "")}{want}, is {have} ({ToolsText()})";
    }
}
