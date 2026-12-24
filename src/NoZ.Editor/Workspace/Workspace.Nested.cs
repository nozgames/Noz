//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Nested editors (docs/NestedEditors.md): an editor opens a document it refers to as an
//  editor nested in it (DocumentEditor.OpenNested), Unity's prefab stage. The workspace owns the
//  chain, root first, at most MaxNestedDepth deep (deeper replaces the top):
//
//    driving     only the top editor is the active one (update, input, commands, inspector,
//                outliner, toolbar); the ones beneath are suspended and only advance their
//                backdrop (UpdateBackdrop) and draw it when the top asks (DrawBackdrop).
//    frames      each frame, from the top down, each link's place in its parent
//                (TryGetContextFrame), composed into the space of the lowest editor reached
//                without a break (the backdrop's base): NestedFrame(editor) is where an editor's
//                own origin is in that space; an editor above a break has no backdrop.
//    breadcrumb  a strip at the head of the toolbar, root first, each crumb with its document
//                type's icon: a click on an earlier crumb closes back to it; the eye beside it is
//                the context toggle (shown / hidden: hidden, the top is shown as it is un-nested).
//                No strip for a root alone.
//    seamless    a link whose context is Seamless (NestedContext: a kit's body edited in the
//                kit) has no crumb: the crumb under it reads as the current one, and a chain
//                whose only other crumb is the root has no strip; it is always in its parent's
//                context (the toggle hides the other links, never it).
//    leaving     Tab (the editor's Exit Edit Mode, the workspace's Edit) closes one nested
//                editor, at the root leaves to the workspace as before (which saves everything);
//                closing a nested editor neither saves nor discards (Ctrl+S saves every document,
//                the root's leaving saves them all), and every document keeps its own undo (the
//                active one is the top's).
//    roots       opening from the workspace, the asset palette, a script's `open` or
//                BeginEdit / BeginEditNextFrame starts a new root (the chain is emptied).
//

using System.Numerics;
using System.Text;

namespace NoZ.Editor;

public static partial class Workspace
{
    public const int MaxNestedDepth = 4;

    private static partial class WidgetIds
    {
        public static partial WidgetId NestedCrumb { get; }
        public static partial WidgetId NestedContext { get; }
    }

    private static readonly List<DocumentEditor> _chain = [];
    private static (DocumentEditor Parent, Document Document, NestedContext Context)? _nestNextFrame;
    private static int _closeNestedTo = -1;
    private static readonly Matrix4x4[] _nestedFrames = new Matrix4x4[MaxNestedDepth];
    private static int _backdropBase;

    // The editors open, root first (the last is the active one); empty outside an editor.
    public static IReadOnlyList<DocumentEditor> NestedChain => _chain;
    public static int NestedDepth => _chain.Count;
    // The context toggle: the nested editor shown in its parent's context (the backdrop) or in
    // isolation. For the session, every chain.
    public static bool NestedContextShown { get; private set; } = true;
    // Counters for tests and `nested`.
    public static int NestedOpens { get; private set; }
    public static int NestedCloses { get; private set; }

    // ---- opening and closing ----

    // DocumentEditor.OpenNested: at the start of the next frame. False without an editor for it.
    internal static bool OpenNested(DocumentEditor parent, Document document, NestedContext context)
    {
        if (!HasEditor(document)) return false;
        _nestNextFrame = (parent, document, context);
        return true;
    }

    // Closes nested editors down to the chain's index (0: the root) at the start of the next frame.
    public static void CloseNestedTo(int index)
    {
        if (_chain.Count <= 1) return;
        _closeNestedTo = Math.Clamp(index, 0, _chain.Count - 1);
    }

    public static void CloseNested(int count = 1) => CloseNestedTo(_chain.Count - 1 - Math.Max(1, count));

    public static void SetNestedContextShown(bool shown)
    {
        if (NestedContextShown == shown) return;
        NestedContextShown = shown;
        if (_chain.Count > 1 && !IsSeamless(_activeEditor)) _activeEditor?.OnContextShownChanged(shown);
    }

    // The editor is nested seamlessly (NestedContext.Seamless): a mode of its parent's.
    public static bool IsSeamless(DocumentEditor? editor) => editor?.Context?.Seamless == true && editor.NestedParent != null;

    // Update's start: the closes and the open asked for during the last frame.
    private static void ApplyNested()
    {
        if (_closeNestedTo >= 0)
        {
            var to = _closeNestedTo;
            _closeNestedTo = -1;
            CloseNestedNow(to);
        }
        if (_nestNextFrame is { } open)
        {
            _nestNextFrame = null;
            if (!open.Document.IsDisposed) OpenNestedNow(open.Parent, open.Document, open.Context);
        }
    }

    private static void OpenNestedNow(DocumentEditor parent, Document document, NestedContext context)
    {
        var at = _chain.IndexOf(parent);
        if (State != WorkspaceState.Edit || at < 0)
        {
            // The opener isn't open (any more): the document opens as a root.
            BeginEdit(document);
            return;
        }
        // Opened from below the top (a script, a stale button): back to the opener first.
        if (at < _chain.Count - 1) CloseNestedNow(at);
        // Already in the chain (the holder opened from its prop): a crumb back to it.
        var existing = _chain.FindIndex(e => e.Document == document);
        if (existing >= 0)
        {
            CloseNestedNow(existing);
            return;
        }
        if (_chain.Count >= MaxNestedDepth)
        {
            // Deeper replaces the top: the new editor goes in the top's place, beside it.
            Log.Info($"nested: {MaxNestedDepth} deep, {_chain[^1].Document.Name} is replaced by {document.Name}");
            CloseNestedNow(_chain.Count - 2);
            parent = _chain[^1];
        }

        CancelMouseDrags();
        CommandManager.RegisterEditor(null);
        parent.IsSuspended = true;
        parent.OnSuspend();

        var createStart = System.Diagnostics.Stopwatch.GetTimestamp();
        var editor = document.View().EditorFactory!(document);
        editor.NestedParent = parent;
        editor.Context = context;
        EditEnteredAt = System.Diagnostics.Stopwatch.GetTimestamp();
        var createMs = System.Diagnostics.Stopwatch.GetElapsedTime(createStart, EditEnteredAt).TotalMilliseconds;
        document.IsEditing = true;
        _chain.Add(editor);
        _activeEditor = editor;
        _activeDocument = document;
        CommandManager.RegisterEditor(editor.Commands);
        NestedOpens++;
        editor.OnNested();
        Log.Info(FormattableString.Invariant($"nested: {ChainText()} ({context.Text}; editor created in {createMs:0.0} ms)"));
    }

    // Closes the editors above the chain's index, the top first: each parent resumes as it was
    // (OnResume, with the closed one still alive), then the closed one is disposed. Nothing saved.
    private static void CloseNestedNow(int index)
    {
        if (index < 0 || index >= _chain.Count - 1) return;
        CancelMouseDrags();
        CommandManager.RegisterEditor(null);
        while (_chain.Count - 1 > index)
        {
            var top = _chain[^1];
            var parent = _chain[^2];
            parent.IsSuspended = false;
            parent.OnResume(top);
            _chain.RemoveAt(_chain.Count - 1);
            top.Dispose();
            top.Document.IsEditing = false;
            NestedCloses++;
        }
        _activeEditor = _chain[^1];
        _activeDocument = _activeEditor.Document;
        CommandManager.RegisterEditor(_activeEditor.Commands);
        Log.Info($"nested: back to {ChainText()}");
    }

    // The workspace leaving edit mode: every editor of the chain goes, the top first (the active
    // one included).
    private static void DisposeChain()
    {
        if (_activeEditor != null && !_chain.Contains(_activeEditor)) _chain.Add(_activeEditor);
        for (var i = _chain.Count - 1; i >= 0; i--)
        {
            var editor = _chain[i];
            editor.Dispose();
            editor.Document.IsEditing = false;
        }
        _chain.Clear();
        _nestNextFrame = null;
        _closeNestedTo = -1;
    }

    // Tab / Exit Edit Mode: one nested editor closes; at the root, the workspace (true).
    private static bool LeaveOne()
    {
        if (_chain.Count <= 1) return true;
        CloseNested();
        return false;
    }

    // ---- frames ----

    // DrawScene, before the top's Update: the suspended editors advance their backdrops, then
    // each link's frame, composed into the backdrop's base.
    private static void UpdateNestedFrames()
    {
        var top = _chain.Count - 1;
        _backdropBase = Math.Max(top, 0);
        if (top <= 0) return;
        for (var i = 0; i < top; i++) _chain[i].UpdateBackdrop();
        Span<Matrix4x4> local = stackalloc Matrix4x4[MaxNestedDepth];
        for (var i = top; i >= 1; i--)
        {
            // The toggle hides the context, except a seamless link's (its parent is its context).
            if (_chain[i].Context is not { } context || !NestedContextShown && !context.Seamless ||
                !_chain[i - 1].TryGetContextFrame(context, out local[i])) break;
            _backdropBase = i - 1;
        }
        _nestedFrames[_backdropBase] = Matrix4x4.Identity;
        for (var i = _backdropBase + 1; i <= top; i++) _nestedFrames[i] = local[i] * _nestedFrames[i - 1];
    }

    // Where an editor's own origin is in the backdrop's space this frame (identity: a root, an
    // editor shown in isolation, or one outside the backdrop).
    public static Matrix4x4 NestedFrame(DocumentEditor editor)
    {
        var i = _chain.IndexOf(editor);
        return i >= _backdropBase && i < _chain.Count && _backdropBase < _chain.Count - 1 ? _nestedFrames[i] : Matrix4x4.Identity;
    }

    // The top is nested, the context shown and placed in its parent this frame.
    public static bool IsInContext(DocumentEditor editor) =>
        _chain.Count > 1 && editor == _chain[^1] && (NestedContextShown || IsSeamless(editor)) && _backdropBase < _chain.Count - 1;

    // The editors drawn as the top's backdrop, root first (empty: isolation).
    public static int BackdropCount => _chain.Count > 1 && _backdropBase < _chain.Count - 1 ? _chain.Count - 1 - _backdropBase : 0;
    public static DocumentEditor BackdropEditor(int i) => _chain[_backdropBase + i];

    // The editor is drawn as part of the top's backdrop this frame.
    public static bool IsBackdropEditor(DocumentEditor editor)
    {
        var i = _chain.IndexOf(editor);
        return BackdropCount > 0 && i >= _backdropBase && i < _chain.Count - 1;
    }

    // The editor nested directly over this one (null: it is the top, or not in the chain).
    public static DocumentEditor? NestedChild(DocumentEditor editor)
    {
        var i = _chain.IndexOf(editor);
        return i >= 0 && i + 1 < _chain.Count ? _chain[i + 1] : null;
    }

    // The context a backdrop editor leaves out: what the next editor up the chain is.
    public static NestedContext? BackdropOmit(DocumentEditor editor)
    {
        var i = _chain.IndexOf(editor);
        return i >= 0 && i + 1 < _chain.Count ? _chain[i + 1].Context : null;
    }

    // ---- breadcrumb ----

    // The crumbs the strip shows: every editor of the chain but the seamless ones.
    public static int CrumbCount
    {
        get
        {
            var n = 0;
            foreach (var editor in _chain) if (!IsSeamless(editor)) n++;
            return n;
        }
    }

    // The editor whose crumb reads as the current one: the top, or under a seamless top the
    // first editor down the chain that isn't seamless.
    public static DocumentEditor? CrumbTop
    {
        get
        {
            for (var i = _chain.Count - 1; i >= 0; i--)
                if (!IsSeamless(_chain[i])) return _chain[i];
            return null;
        }
    }

    private static void NestedBreadcrumbUI()
    {
        var first = true;
        var current = CrumbTop;
        for (var i = 0; i < _chain.Count; i++)
        {
            var editor = _chain[i];
            if (IsSeamless(editor)) continue;
            if (!first)
                UI.Text("›", EditorStyle.Text.Secondary);
            first = false;
            var top = editor == current;
            var id = WidgetIds.NestedCrumb + i;
            ElementTree.BeginTree();
            ElementTree.BeginWidget(id);
            var hovered = !top && UI.IsHovered(id);
            ElementTree.BeginSize(Size.Default, EditorStyle.Control.Height);
            ElementTree.BeginFill(hovered ? EditorStyle.Palette.Active : Color.Transparent, radius: EditorStyle.Control.BorderRadius);
            ElementTree.BeginPadding(EdgeInsets.LeftRight(4));
            ElementTree.BeginRow(EditorStyle.Control.Spacing);
            if (editor.Document.View().Icon?.Invoke() is { } icon)
                ElementTree.Image(icon, EditorStyle.Icon.Size, ImageStretch.Uniform, top ? EditorStyle.Palette.Content : EditorStyle.Palette.SecondaryText, 1.0f, Align.Center);
            ElementTree.Text(editor.Document.Name, UI.DefaultFont, EditorStyle.Control.TextSize,
                top || hovered ? EditorStyle.Palette.Content : EditorStyle.Palette.SecondaryText, new Align2(Align.Min, Align.Center));
            var pressed = !top && ElementTree.WasPressed();
            ElementTree.EndTree();
            if (pressed) CloseNestedTo(i);
        }
        if (UI.Button(WidgetIds.NestedContext, NestedContextShown ? EditorAssets.Sprites.IconPreview : EditorAssets.Sprites.IconHidden,
                EditorStyle.Button.ToggleIcon, isSelected: NestedContextShown))
            SetNestedContextShown(!NestedContextShown);
        if (_chain.Count > 1 && CrumbTop is { NestedParent: { } around } inner)
            EditorInspector.Tooltip(WidgetIds.NestedContext, NestedContextShown
                ? $"Hide {around.Document.Name} around {inner.Document.Name} (see {inner.Document.Name} alone)"
                : $"Show {around.Document.Name} around {inner.Document.Name}");
        using (UI.BeginContainer(EditorStyle.Toolbar.Spacer)) { }
    }

    // The crumb's centre in window pixels (last frame's layout), for `nested hovercrumb`.
    private static Vector2? CrumbCenter(int i)
    {
        var r = ToWindow(UI.GetElementWorldRect(WidgetIds.NestedCrumb + i));
        return r.Width > 0 ? r.Center : null;
    }

    // ---- words ----

    public static string ChainText()
    {
        var text = new StringBuilder();
        for (var i = 0; i < _chain.Count; i++)
        {
            if (i > 0) text.Append(IsSeamless(_chain[i]) ? " + " : " > ");
            text.Append(_chain[i].Document.Name);
        }
        return text.ToString();
    }

    private static string NestedText()
    {
        if (_chain.Count == 0) return "nested: no editor open";
        var text = new StringBuilder(FormattableString.Invariant($"nested: depth {_chain.Count}: {ChainText()}; context {(NestedContextShown ? "shown" : "hidden")}"));
        for (var i = 0; i < _chain.Count; i++)
        {
            var e = _chain[i];
            text.Append(FormattableString.Invariant($"; [{i}] {e.Document.Name} ({e.GetType().Name}{(e.Context is { } c ? ", " + c.Text : ", root")}{(IsSeamless(e) ? ", seamless" : "")}{(e.IsSuspended ? ", suspended" : "")}"));
            if (i > 0 && i >= _backdropBase && BackdropCount > 0)
            {
                var t = NestedFrame(e).Translation;
                text.Append(FormattableString.Invariant($", frame {t.X:0.###} {t.Y:0.###} {t.Z:0.###}"));
            }
            text.Append(')');
        }
        text.Append(FormattableString.Invariant($"; backdrop {BackdropCount}; opens {NestedOpens}, closes {NestedCloses}"));
        return text.ToString();
    }

    internal static System.Text.Json.Nodes.JsonObject NestedState()
    {
        var chain = new System.Text.Json.Nodes.JsonArray();
        foreach (var e in _chain)
            chain.Add((System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject
            {
                ["document"] = e.Document.Name,
                ["editor"] = e.GetType().Name,
                ["context"] = e.Context?.Text,
                ["seamless"] = IsSeamless(e),
            });
        return new System.Text.Json.Nodes.JsonObject
        {
            ["depth"] = _chain.Count,
            ["chain"] = chain,
            ["contextShown"] = NestedContextShown,
            ["backdrop"] = BackdropCount,
            ["crumbs"] = CrumbCount,
        };
    }

    // ---- tests ----

    // A chain without the workspace's window, camera, selection or saving: `root` open as the
    // root editor; StepNestedForTests runs what a frame's start and DrawScene do for the chain
    // (the opens and closes asked for, then the frames); EndChainForTests leaves (nothing saved).
    public static void BeginChainForTests(DocumentEditor root)
    {
        EndChainForTests();
        State = _pendingState = WorkspaceState.Edit;
        _activeEditor = root;
        _activeDocument = root.Document;
        root.Document.IsEditing = true;
        _chain.Add(root);
        NestedContextShown = true;
    }

    public static void StepNestedForTests()
    {
        ApplyNested();
        UpdateNestedFrames();
    }

    public static bool LeaveOneForTests() => LeaveOne();

    public static void EndChainForTests()
    {
        DisposeChain();
        CommandManager.RegisterEditor(null);
        _activeEditor = null;
        _activeDocument = null;
        _backdropBase = 0;
        State = _pendingState = WorkspaceState.Default;
    }

    private const string NestedUsage =
        "nested [close [n] | root | context on|off | hovercrumb <i> | expect depth <n> | top <document> | chain <a> <b> ... | context <reference>|none | frame <x> <y> <z> [tol] | shown on|off | backdrop <n> | crumbs <n> | seamless on|off]";

    private static void RegisterNestedVerb() => EditorAutomation.RegisterVerb("nested", NestedVerb);

    private static string? NestedVerb(string[] a)
    {
        if (a.Length < 2)
        {
            Log.Info(NestedText());
            return null;
        }
        switch (a[1].ToLowerInvariant())
        {
            case "close":
            {
                if (_chain.Count <= 1) return "nested close: nothing nested";
                var n = a.Length > 2 && int.TryParse(a[2], out var count) ? count : 1;
                CloseNested(n);
                EditorAutomation.Insert("frames 3");
                return null;
            }
            case "root":
                if (_chain.Count <= 1) return null;
                CloseNestedTo(0);
                EditorAutomation.Insert("frames 3");
                return null;
            case "context":
                if (a.Length < 3) return NestedUsage;
                SetNestedContextShown(a[2] is "on" or "1" or "shown");
                EditorAutomation.Insert("frames 2");
                return null;
            case "hovercrumb":
            {
                if (a.Length < 3 || !int.TryParse(a[2], out var i)) return NestedUsage;
                if (i < 0 || i >= _chain.Count) return $"nested hovercrumb: no crumb {i} (depth {_chain.Count})";
                if (CrumbCenter(i) is not { } at) return "nested hovercrumb: the strip isn't laid out (a root alone has none, a seamless editor no crumb)";
                EditorAutomation.Insert(FormattableString.Invariant($"move {at.X:0.#} {at.Y:0.#}"), "frames 1");
                return null;
            }
            case "expect":
                return NestedExpect(a);
            default:
                return NestedUsage;
        }
    }

    private static string? NestedExpect(string[] a)
    {
        if (a.Length < 4) return NestedUsage;
        var what = a[2].ToLowerInvariant();
        switch (what)
        {
            case "depth":
                return int.TryParse(a[3], out var depth) && depth == _chain.Count ? null : $"nested expect depth: {_chain.Count}, not {a[3]} ({ChainText()})";
            case "top":
                return _chain.Count > 0 && _chain[^1].Document.Name.Equals(a[3], StringComparison.OrdinalIgnoreCase)
                    ? null : $"nested expect top: {(_chain.Count > 0 ? _chain[^1].Document.Name : "none")}, not {a[3]}";
            case "chain":
            {
                var names = a[3..];
                var ok = names.Length == _chain.Count;
                for (var i = 0; ok && i < names.Length; i++) ok = _chain[i].Document.Name.Equals(names[i], StringComparison.OrdinalIgnoreCase);
                return ok ? null : $"nested expect chain: {ChainText()}, not {string.Join(" > ", names)}";
            }
            case "context":
            {
                var context = _chain.Count > 0 ? _chain[^1].Context : null;
                var said = string.Join(' ', a[3..]);
                if (said.Equals("none", StringComparison.OrdinalIgnoreCase)) return context == null ? null : $"nested expect context: {context.Text}, not none";
                return context != null && (context.Text.Equals(said, StringComparison.OrdinalIgnoreCase) || context.Name.Equals(said, StringComparison.OrdinalIgnoreCase))
                    ? null : $"nested expect context: {context?.Text ?? "none"}, not {said}";
            }
            case "shown":
                return (a[3] is "on" or "1") == NestedContextShown ? null : $"nested expect shown: {(NestedContextShown ? "on" : "off")}";
            case "backdrop":
                return int.TryParse(a[3], out var count) && count == BackdropCount ? null : $"nested expect backdrop: {BackdropCount}, not {a[3]}";
            case "crumbs":
                return int.TryParse(a[3], out var crumbs) && crumbs == CrumbCount ? null : $"nested expect crumbs: {CrumbCount}, not {a[3]} ({ChainText()})";
            case "seamless":
            {
                var seamless = _chain.Count > 0 && IsSeamless(_chain[^1]);
                return (a[3] is "on" or "1") == seamless ? null : $"nested expect seamless: {(seamless ? "on" : "off")} ({ChainText()})";
            }
            case "frame":
            {
                if (a.Length < 6) return NestedUsage;
                var f = System.Globalization.CultureInfo.InvariantCulture;
                var want = new Vector3(float.Parse(a[3], f), float.Parse(a[4], f), float.Parse(a[5], f));
                var tolerance = a.Length > 6 ? float.Parse(a[6], f) : 0.01f;
                if (_chain.Count < 2 || BackdropCount == 0) return "nested expect frame: the top has no context frame";
                var at = NestedFrame(_chain[^1]).Translation;
                return Vector3.Distance(at, want) <= tolerance ? null
                    : FormattableString.Invariant($"nested expect frame: {at.X:0.####} {at.Y:0.####} {at.Z:0.####}, not {want.X} {want.Y} {want.Z} (tolerance {tolerance})");
            }
            default:
                return NestedUsage;
        }
    }
}
