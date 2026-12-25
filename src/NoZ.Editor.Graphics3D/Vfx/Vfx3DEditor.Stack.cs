//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The stack: the effect, then each emitter with Main and its modules under it, sub-emitters
//  under their parent with their trigger. One row is chosen; the inspector shows it.
//
//  Emitters open folded (only their rows show). A click on an emitter's row (or its arrow) opens
//  or folds it; one opens too when one of its own rows is chosen, or when made by + or Duplicate. The eye at an emitter row's right end hides its particles and
//  trails in the preview (VfxWorld3D.SetHiddenEmitters: drawn or not, the simulation is the
//  same, so its sub-emitters still fire on time). Fold and eye are the editor's view of the
//  file, kept by emitter name while it is open: never in the text, not an edit, not undone.
//  Every row is the outliners' shared tree row (EditorOutliner.TreeRow, as the mesh outliner's).
//

namespace NoZ.Editor.Graphics3D;

internal sealed partial class Vfx3DEditor
{
    private static partial class WidgetIds
    {
        public static partial WidgetId AddEmitter { get; }
        public static partial WidgetId Row { get; }
        public static partial WidgetId Fold { get; }
        public static partial WidgetId Tick { get; }
        public static partial WidgetId Eye { get; }
        public static partial WidgetId Rename { get; }
        public static partial WidgetId Menu { get; }
    }

    // The chosen row: no emitter is the effect itself; an emitter with no module its own row, with
    // "" its Main, else one of its modules.
    private string? _emitter;
    private string? _module;
    private string? _renaming;
    private string _renameText = "";
    private readonly HashSet<string> _open = [];        // emitters unfolded (all start folded)
    private readonly HashSet<string> _hidden = [];      // emitters the preview doesn't draw
    private readonly Dictionary<string, EditorOutliner.TreeRowIds> _rowIds = [];   // emitter rows drawn this frame (vfx hoverrow|hoverfold|hovereye)
    private int _rowIndex;

    private void Choose(string? emitter, string? module)
    {
        if (_emitter != emitter || _module != module)
        {
            _graph = null;
            UI.ClearHot();      // a field being typed in ends with its row
        }
        _emitter = emitter;
        _module = module;
        if (emitter != null && module != null) _open.Add(emitter);     // its Main or a module: shown
    }

    private void SetFolded(string emitter, bool folded)
    {
        if (!folded) { _open.Add(emitter); return; }
        _open.Remove(emitter);
        if (_emitter == emitter && _module != null) Choose(emitter, null);     // nothing hidden stays chosen
    }

    private void SetHidden(string emitter, bool hidden)
    {
        if (hidden ? !_hidden.Add(emitter) : !_hidden.Remove(emitter)) return;
        ApplyHiddenEmitters();
    }

    // The hidden names onto the playing effect's emitters (by name: an edit may add, remove or
    // reorder them); after every play (Restart) and every change of the eyes.
    private void ApplyHiddenEmitters()
    {
        if (_effect == null) return;
        var mask = 0u;
        if (_hidden.Count > 0)
        {
            var names = _effect.EmitterNames;
            for (var i = 0; i < names.Length && i < 32; i++)
                if (_hidden.Contains(names[i])) mask |= 1u << i;
        }
        _world.SetHiddenEmitters(_handle, mask);
    }

    // An emitter renamed keeps its fold and its eye; one removed drops them.
    private void RenamedEmitter(string from, string to)
    {
        if (_open.Remove(from)) _open.Add(to);
        if (_hidden.Remove(from)) _hidden.Add(to);
    }

    private void RemovedEmitter(string name)
    {
        _open.Remove(name);
        _hidden.Remove(name);
    }

    private Vfx3DEmitterSource? ChosenEmitter => _emitter == null ? null : Document.Parsed.Emitters.FirstOrDefault(e => e.Name == _emitter);

    // After an undo or an edit from outside, the chosen row may be gone: the nearest that is left.
    // Not while an edit is queued: a key's edit (Ctrl+D) chooses a row its edit has yet to make.
    private void FixChoice()
    {
        if (_emitter == null || _pending.Count > 0) return;
        var e = ChosenEmitter;
        if (e == null) { Choose(Document.Parsed.Emitters.FirstOrDefault()?.Name, null); return; }
        if (!string.IsNullOrEmpty(_module) && !Vfx3DFields.StackModules(e).Any(m => m.Word == _module)) Choose(_emitter, "");
    }

    public override void OutlinerUI()
    {
        FixChoice();
        HandleRenameKeys();
        _rowIndex = 0;
        _rowIds.Clear();
        var source = Document.Parsed;

        using (EditorOutliner.BeginSection("EFFECT", content: () =>
        {
            if (EditorOutliner.HeaderButton(WidgetIds.AddEmitter, EditorAssets.Sprites.IconAdd)) AddEmitter();
        }))
        {
            if (EditorOutliner.IsSectionCollapsed) return;
            if (Row(0, EditorAssets.Sprites.AssetIconVfx, Document.Name, _emitter == null).Pressed) Choose(null, null);

            // Sub-emitters are drawn under the emitter that starts them (the first, if several do).
            var placed = new HashSet<string>();
            var parentOf = new Dictionary<string, string>();
            foreach (var e in source.Emitters)
                foreach (var sub in e.SubEmitters)
                    if (sub.Emitter != e.Name && source.Emitters.Any(x => x.Name == sub.Emitter)) parentOf.TryAdd(sub.Emitter, e.Name);
            foreach (var e in source.Emitters)
                if (!parentOf.ContainsKey(e.Name)) EmitterRows(source, e, 1, null, placed);
            foreach (var e in source.Emitters)
                if (!placed.Contains(e.Name)) EmitterRows(source, e, 1, null, placed);     // a loop of sub-emitters
        }
    }

    private void EmitterRows(Vfx3DSource source, Vfx3DEmitterSource e, int depth, string? trigger, HashSet<string> placed)
    {
        if (!placed.Add(e.Name)) return;
        var folded = !_open.Contains(e.Name);
        var hidden = _hidden.Contains(e.Name);
        var name = e.Name;
        // Sub-emitters get the emitter icon too (their trigger shows at the right): IconSubmenu
        // is a chevron, and beside the arrow it read as a second foldout that only chose the row.
        // A click on the row chooses it and opens or folds it; the arrow only folds, the eye only
        // hides; a right-click chooses it and opens its menu.
        var row = Row(depth, EditorAssets.Sprites.IconLayer, name, _emitter == name && _module == null, dim: hidden,
            hasChildren: true, open: !folded, eye: !hidden, tag: trigger, renameName: name);
        _rowIds[name] = row.Ids;
        if (row.Pressed || row.MenuRequested) Choose(name, null);
        if (row.FoldToggled) SetFolded(name, !folded);
        if (row.EyeToggled) SetHidden(name, !hidden);
        if (row.MenuRequested) EmitterMenu(name);
        if (folded) return;

        if (Row(depth + 1, EditorAssets.Sprites.IconInfo, "Main", _emitter == name && _module == "").Pressed) Choose(name, "");
        foreach (var module in Vfx3DFields.StackModules(e))
        {
            var word = module.Word;
            var on = e.Uses(module);
            var moduleRow = Row(depth + 1, CategoryIcon(Vfx3DFields.Category(word)), module.Label, _emitter == name && _module == word,
                dim: !on, tick: on);
            if (moduleRow.Pressed || moduleRow.MenuRequested) Choose(name, word);
            if (moduleRow.TickToggled) Queue(t => Vfx3DTextEdit.SetModuleEnabled(t, name, word, !on));
            if (moduleRow.MenuRequested) ModuleMenu(name, word);
        }
        foreach (var sub in e.SubEmitters)
        {
            var target = source.Emitters.FirstOrDefault(x => x.Name == sub.Emitter);
            if (target != null && !placed.Contains(target.Name))
                EmitterRows(source, target, depth + 1, sub.Type == VfxSubEmitterType3D.Birth ? "Birth" : "Death", placed);
        }
    }

    public static Sprite CategoryIcon(Vfx3DCategory category) => category switch
    {
        Vfx3DCategory.Spawn => EditorAssets.Sprites.IconCircleMode,
        Vfx3DCategory.Motion => EditorAssets.Sprites.IconMove,
        Vfx3DCategory.Size => EditorAssets.Sprites.IconStrokeSize,
        Vfx3DCategory.Color => EditorAssets.Sprites.IconPalette,
        Vfx3DCategory.Rotation => EditorAssets.Sprites.IconRefresh,
        _ => EditorAssets.Sprites.IconPreview,
    };

    // One row of the stack: the outliners' shared tree row on the stack's own widget ids. The
    // rename lives here: renameName's row shows the field while it is renamed (its click stays in
    // the rename and doesn't fold), and a click on any other row commits the name first.
    private EditorOutliner.TreeRowResult Row(int depth, Sprite icon, string text, bool chosen, bool dim = false,
        bool hasChildren = false, bool open = false, bool? tick = null, bool? eye = null, string? tag = null, string? renameName = null)
    {
        var ids = EditorOutliner.TreeRowIds.At(_rowIndex++, WidgetIds.Row, WidgetIds.Fold, WidgetIds.Eye, WidgetIds.Tick);
        var renaming = renameName != null && _renaming == renameName;
        if (EditorOutliner.RowOutOfView(keep: renaming)) return new EditorOutliner.TreeRowResult { Ids = ids };
        var row = EditorOutliner.TreeRow(ids, depth, icon, text, chosen, dim, hasChildren, open, tick, eye, tag,
            rowClickFolds: !renaming, renaming: renaming, renameId: WidgetIds.Rename, renameFocus: renaming && _renameFocus,
            renameText: _renameText, eyeColumn: true);
        if (renaming)
        {
            _renameFocus = false;
            _renameText = row.RenameText ?? _renameText;
            if (row.RenameExited) CommitRename();
        }
        else if (row.Pressed && _renaming != null) CommitRename();
        return row;
    }

    // ---- menus ----

    private void EmitterMenu(string name)
    {
        var e = Document.Parsed.Emitters.FirstOrDefault(x => x.Name == name);
        if (e == null) return;
        var items = new List<PopupMenuItem> { PopupMenuItem.Submenu("Add Module") };
        foreach (var (category, modules) in Vfx3DFields.AddableModules(e))
        {
            items.Add(PopupMenuItem.Submenu(category.ToString(), level: 1));
            foreach (var module in modules)
            {
                var word = module.Word;
                items.Add(PopupMenuItem.Item(module.Label, () =>
                {
                    Queue(t => Vfx3DFields.AddModule(t, name, word));
                    Choose(name, word);
                }, level: 2, icon: CategoryIcon(category)));
            }
        }
        items.Add(PopupMenuItem.Separator());
        items.Add(PopupMenuItem.Item("Rename", () => BeginRename(name), new KeyBinding(InputCode.KeyF2)));
        items.Add(PopupMenuItem.Item("Duplicate", () => Duplicate(name), new KeyBinding(InputCode.KeyD, ctrl: true), icon: EditorAssets.Sprites.IconDuplicate));
        items.Add(PopupMenuItem.Item("Remove", () => RemoveEmitter(name), new KeyBinding(InputCode.KeyDelete), icon: EditorAssets.Sprites.IconDelete));
        UI.OpenPopupMenu(WidgetIds.Menu, items.ToArray(), EditorStyle.ContextMenu.Style);
    }

    private void ModuleMenu(string emitter, string word)
    {
        var module = Vfx3DVocabulary.Module(word)!;
        var e = Document.Parsed.Emitters.FirstOrDefault(x => x.Name == emitter);
        if (e == null) return;
        var items = new List<PopupMenuItem>();
        if (module.OnUnlessSaid)
        {
            // Emission, Shape and the Renderer are always there in Unity: turned off, or reset.
            var on = e.Uses(module);
            items.Add(PopupMenuItem.Item(on ? "Turn Off" : "Turn On", () => Queue(t => Vfx3DTextEdit.SetModuleEnabled(t, emitter, word, !on))));
            items.Add(PopupMenuItem.Item("Reset", () => Queue(t => Vfx3DTextEdit.RemoveModule(t, emitter, word)),
                enabled: () => e.Modules.Any(m => m.Word == word)));
        }
        else
            items.Add(PopupMenuItem.Item("Remove", () => RemoveModule(emitter, word), new KeyBinding(InputCode.KeyDelete), icon: EditorAssets.Sprites.IconDelete));
        UI.OpenPopupMenu(WidgetIds.Menu, items.ToArray(), EditorStyle.ContextMenu.Style);
    }

    // ---- emitter and module changes ----

    private void AddEmitter()
    {
        var name = Vfx3DFields.UniqueName(Document.Parsed.Emitters.Select(e => e.Name), "emitter");
        Queue(t => Vfx3DTextEdit.AddEmitter(t, name));
        _open.Add(name);                                        // its Main and modules shown
        BeginRename(name);                                      // as a new layer is: named first
    }

    private void Duplicate(string name)
    {
        var copy = Vfx3DFields.UniqueName(Document.Parsed.Emitters.Select(e => e.Name), name);
        Queue(t => Vfx3DTextEdit.DuplicateEmitter(t, name, copy));
        _open.Add(copy);
        Choose(copy, null);
    }

    private void RemoveEmitter(string name)
    {
        var names = Document.Parsed.Emitters.Select(e => e.Name).ToList();
        var at = names.IndexOf(name);
        Queue(t => Vfx3DTextEdit.RemoveEmitter(t, name));
        RemovedEmitter(name);
        names.Remove(name);
        if (names.Count == 0) Choose(null, null);
        else Choose(names[Math.Clamp(at, 0, names.Count - 1)], null);
    }

    private void RemoveModule(string emitter, string word)
    {
        var e = Document.Parsed.Emitters.FirstOrDefault(x => x.Name == emitter);
        var stack = e == null ? [] : Vfx3DFields.StackModules(e).Select(m => m.Word).ToList();
        var at = stack.IndexOf(word);
        Queue(t => Vfx3DTextEdit.RemoveModule(t, emitter, word));
        Choose(emitter, at > 0 ? stack[at - 1] : "");
    }

    private void DeleteChosen()
    {
        if (_renaming != null || _emitter == null) return;
        if (_module == null) RemoveEmitter(_emitter);
        else if (_module != "")
        {
            var module = Vfx3DVocabulary.Module(_module)!;
            if (module.OnUnlessSaid) { var (e, w) = (_emitter, _module); Queue(t => Vfx3DTextEdit.SetModuleEnabled(t, e, w, false)); }
            else RemoveModule(_emitter, _module);
        }
    }

    private void DuplicateChosen()
    {
        if (_emitter != null && _renaming == null) Duplicate(_emitter);
    }

    // ---- rename in place ----

    private void BeginRenameChosen()
    {
        if (_emitter != null) BeginRename(_emitter);
    }

    private void BeginRename(string name)
    {
        Choose(name, null);
        _renaming = name;
        _renameText = name;
        _renameFocus = true;                // when the field is drawn (a menu's click would take it now)
    }

    private bool _renameFocus;

    private void HandleRenameKeys()
    {
        if (_renaming == null) return;
        if (Input.WasButtonPressed(InputCode.KeyEnter, InputScope.All))
        {
            Input.ConsumeButton(InputCode.KeyEnter);
            CommitRename();
        }
        else if (Input.WasButtonPressed(InputCode.KeyEscape, InputScope.All))
        {
            Input.ConsumeButton(InputCode.KeyEscape);
            _renaming = null;
        }
    }

    private void CommitRename()
    {
        if (_renaming == null) return;
        var from = _renaming;
        var to = _renameText.Trim().Replace("\"", "");
        _renaming = null;
        if (to.Length == 0 || to == from) return;
        to = Vfx3DFields.UniqueName(Document.Parsed.Emitters.Select(e => e.Name).Where(n => n != from), to);
        Queue(t => Vfx3DTextEdit.RenameEmitter(t, from, to));
        RenamedEmitter(from, to);
        if (_emitter == from) Choose(to, _module);
    }
}
