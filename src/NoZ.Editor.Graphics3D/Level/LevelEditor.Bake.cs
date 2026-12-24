//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The level editor's LIGHT BAKE section (LevelBakeJob; docs/BakedLight.md "In the
//  level editor"), under the scene's and the environment's inspector: whether the level's baked light
//  is current, stale (and why) or missing, Bake and Draft, and while one runs how far it is and
//  Cancel. It bakes the file as last saved, and says so while there are unsaved edits. The view
//  here is not drawn with it; the game is.
//

namespace NoZ.Editor.Graphics3D;

internal sealed partial class LevelEditor
{
    private static partial class WidgetIds
    {
        public static partial WidgetId BakeStart { get; }
        public static partial WidgetId BakeDraft { get; }
        public static partial WidgetId BakeCancel { get; }
    }

    private void BakeInspectorUI()
    {
        using (EditorInspector.BeginSection("LIGHT BAKE"))
        {
            if (EditorInspector.IsSectionCollapsed) return;
            var style = EditorStyle.Text.Secondary;
            var mine = LevelBakeJob.Running == _document.Path;
            using (EditorInspector.BeginProperty("Baked light")) UI.Text(BakeStateText() + (!mine && LevelBakeJob.Draft(_document.Path) ? " (draft)" : ""), EditorStyle.Text.Primary);
            if (mine)
            {
                using (EditorInspector.BeginProperty(""))
                    if (UI.Button(WidgetIds.BakeCancel, "Cancel", EditorStyle.Button.Secondary)) LevelBakeJob.Cancel();
                return;
            }
            if (LevelBakeJob.Running != null)
            {
                using (EditorInspector.BeginProperty("")) UI.Text($"baking {Path.GetFileNameWithoutExtension(LevelBakeJob.Running)}", style);
                return;
            }
            if (_document.IsModified)
                using (EditorInspector.BeginProperty("Unsaved")) UI.Text("bakes the file as last saved", style);
            using (EditorInspector.BeginProperty("Bake"))
            using (UI.BeginRow(new ContainerStyle { Height = Size.Fit, Spacing = 4 }))
            {
                if (UI.Button(WidgetIds.BakeStart, "Bake", EditorStyle.Button.Secondary)) LevelBakeJob.Start(_document.Path, draft: false);
                if (UI.Button(WidgetIds.BakeDraft, "Draft", EditorStyle.Button.Secondary)) LevelBakeJob.Start(_document.Path, draft: true);
            }
        }
    }

    // current | stale | missing | checking | baking 45% final gather
    private string BakeStateText()
    {
        if (LevelBakeJob.Running == _document.Path)
        {
            if (LevelBakeJob.Cancelling) return "cancelling";
            var progress = LevelBakeJob.Progress;
            return FormattableString.Invariant($"baking {progress.Fraction * 100f:0}% {progress.Stage}");
        }
        if (LevelBakeJob.IsChecking(_document.Path)) return "checking";
        return LevelBakeJob.State(_document.Path)?.ToString().ToLowerInvariant() ?? "can't be checked";
    }

    // level bake [draft] | bake cancel | bake state | bake wait
    private string? BakeVerb(string[] args)
    {
        switch (args.Length > 2 ? args[2].ToLowerInvariant() : "")
        {
            case "" or "draft":
                if (_document.IsModified) Log.Info($"level: {_document.Name} has unsaved edits; its file is baked as last saved");
                return LevelBakeJob.Start(_document.Path, args.Length > 2) ? null : $"level: {Path.GetFileNameWithoutExtension(LevelBakeJob.Running)} is being baked";
            case "cancel":
                if (LevelBakeJob.Running != _document.Path) return "level: no bake of this level is running";
                LevelBakeJob.Cancel();
                return null;
            case "state":
                Log.Info($"level: bake {BakeStateText()}{(LevelBakeJob.Text(_document.Path) is { Length: > 0 } text ? $"; {text}" : "")}");
                return null;
            case "wait":
                if (LevelBakeJob.Running == _document.Path || LevelBakeJob.IsChecking(_document.Path)) EditorAutomation.Insert("wait 0.5", "level bake wait");
                return null;
        }
        return "level: bake [draft] | bake cancel | bake state | bake wait";
    }

    private string? ExpectBake(string want)
    {
        if (want != "baking" && LevelBakeJob.Running != _document.Path && LevelBakeJob.IsChecking(_document.Path))
        {
            EditorAutomation.Insert("wait 0.2", $"level expect bake {want}");
            return null;
        }
        var state = BakeStateText();
        return state == want || (want == "baking" && state.StartsWith("baking", StringComparison.Ordinal)) ? null : $"level: expected the bake {want}, is {state}";
    }
}
