//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The effects a mesh carries (docs/MeshFormat.md "Effects"; MeshFile.Effects.cs) in the
//  mesh editor:
//
//    preview     each effect plays, looping (a one-shot again after it ends), at its bind, in
//                the editor's own particle world (MeshEffectPlayer3D), following the pose shown:
//                a clip, the Bind Pose, Ragdoll's Play, a running G / R, a held prop's own clip.
//                A holder shows its props' effects (`<prop>/<effect>`) too; a hidden prop hides
//                its effects. The view's shading lights them (View.BindWorld), as the vfx editor.
//    outliner    EFFECTS: a row an effect, the inherited ones (a variant's parent's) and a prop's
//                tagged, an eye each (editor-session state); "+" picks a .vfx3d (the asset
//                browser): a new effect on the selected socket, else the selected bone, else in
//                model space, named after the file. A row's menu (right click): Remove (its own),
//                Open the .vfx3d, Open the file that holds it.
//    inspector   EFFECT (the selected one): its asset and Open, where it comes from, its Bind (a
//                menu: a socket, a bone, model), offset, rotation, scale, Remove. An inherited or
//                a prop's effect is read-only, naming its file.
//    G / R / S   on the selected own effect: its offset on its bind, its scale; Alt+G / Alt+R put
//                its offset position / rotation back to 0 0 0 (MeshEditor.RigKeys.cs). In View
//                (its row's click enters it from any mode, a click on its origin in the view
//                selects it; its origin drawn as a triad) where it is drawn, posed or not
//                (MeshEditor.Placed.cs); at the Bind Pose (Animate's Rest, MeshEditor.Rest.cs) at rest.
//    manual      an effect with `auto=#false` doesn't play by itself (tagged `manual` in the
//                outliner); the inspector's Play fires it once at its bind (a looping one plays
//                until Play is pressed again: Stop), following the pose as any effect; the
//                inspector's Auto toggle switches it.
//
//  Script verbs (agents, tests):
//    mesheffects list | add <name>|- <path> [bone=<b>|socket=<s>] | remove <name> |
//        bind <name> bone=<b>|socket=<s>|model | offset <name> x y z [rx ry rz] | scale <name> <s> |
//        select <name>|none | hide <name> 0|1 | browse | auto <name> on|off | play <name>
//    mesheffects expect effect <name> bound <bone|socket|model> [offset x y z [rx ry rz] [tol]] [scale s] [auto on|off] |
//        expect count <n> | expect none <name> | expect own|inherited|prop <name> | expect playing|stopped <name> |
//        expect particles <name>|all <n>|some (an effect's live particles; all: the preview's particles and trails)
//    `list` gives each effect's live particles and the preview's totals.
//    mesheffects backdrop list | backdrop expect … : the same of the mesh editor under a nested
//        one, as its backdrop plays them (what it leaves out for the nested editor).
//
//  Hiding: an effect the preview stops showing is gone at once, particles and trails too (not
//  left to die off): its eye off, the eye of a prop that carries it (any prop up its chain), left
//  out of a backdrop because the nested editor shows it, removed from the mesh, made manual or
//  auto. Shown again, it starts fresh. What ends as playback keeps playing out: a one-shot
//  finishing, the inspector's Stop of a manual effect.
//

using System.Globalization;
using System.Numerics;
using System.Text;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor
{
    private static partial class WidgetIds
    {
        public static partial WidgetId EffectAdd { get; }
        public static partial WidgetId EffectAddBrowser { get; }
        public static partial WidgetId EffectMenu { get; }
        public static partial WidgetId EffectBindMenu { get; }
        public static partial WidgetId EffectOpen { get; }
        public static partial WidgetId EffectBind { get; }
        public static partial WidgetId EffectOffset { get; }
        public static partial WidgetId EffectRotation { get; }
        public static partial WidgetId EffectScale { get; }
        public static partial WidgetId EffectRemove { get; }
        public static partial WidgetId EffectAuto { get; }
        public static partial WidgetId EffectPlay { get; }
    }

    public const string EffectsSection = "effects";

    // The selected effect (any mode; at the Bind Pose also what G / R / S move).
    private string? _selectedEffect;
    private readonly HashSet<string> _hiddenEffects = new(StringComparer.Ordinal);

    // The effects as bound, made again when the source changes.
    private MeshFile? _fxSource;
    private Rig? _fxRig;
    private List<MeshEffectBinding> _fxBindings = [];
    private MeshEffect[] _fxEffects = [];
    private string? _fxError;

    // The preview: its own world, the player, the shader, the effects' assets.
    private VfxWorld3D? _fxWorld;
    private MeshEffectPlayer3D? _fxPlayer;
    private readonly EffectPreviewResources _fxResources = new();
    private readonly Dictionary<string, ulong> _fxKeys = new(StringComparer.Ordinal);
    // Manual effects the inspector's Play (or `mesheffects play`) started, by name.
    private readonly Dictionary<string, VfxHandle3D> _fxManual = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (Vfx3DDocument? Document, int Revision, long Stamp, Vfx3D? Effect)> _fxAssets = new(StringComparer.OrdinalIgnoreCase);
    private int _fxCheckFrame;

    // The "+" browser.
    private bool _effectAddPending;
    private Rect _effectAddAnchor;
    private string[] _effectAddItems = [];
    private string _lastEffect = "none";

    // ---- the bindings ----

    private List<MeshEffectBinding> EffectBindingsShown(MeshFile source)
    {
        if (ReferenceEquals(source, _fxSource) && ReferenceEquals(_pose.Rig, _fxRig)) return _fxBindings;
        _fxSource = source;
        _fxRig = _pose.Rig;
        _fxError = null;
        try
        {
            _fxBindings = source.EffectBindings();
            _fxEffects = source.Effects.Count == 0 && _fxBindings.Count == 0 ? [] : MeshFile.BuildEffects(source, IsRigged ? _pose.Rig : null);
        }
        catch (InvalidDataException e)
        {
            _fxError = e.Message;
            _fxBindings = [];
            _fxEffects = [];
        }
        foreach (var effect in _fxEffects)
        {
            effect.Effect = FindEffectAsset(_fxBindings.Find(b => b.Name == effect.Name)?.File);
            effect.Resolved = true;
        }
        return _fxBindings;
    }

    // ---- the preview ----

    private void DrawEffects()
    {
        var world = EffectWorld(out var source);
        EffectBindingsShown(source);
        ReloadChangedEffectAssets();
        if (_fxEffects.Length == 0 && _fxPlayer is not { Count: > 0 } && _fxManual.Count == 0) return;

        _fxWorld ??= new VfxWorld3D(maxParticles: 16384, maxRuns: 256, maxInstances: 64, maxTrails: 1024, seed: 123);
        _fxPlayer ??= new MeshEffectPlayer3D(MeshEffect.MaxEffects, _fxWorld) { ReplayOneShots = true };
        for (var i = 0; i < _fxEffects.Length; i++)
        {
            var effect = _fxEffects[i];
            // Not shown: its eye, the eye of a prop that carries it, or drawn as a backdrop and
            // the nested editor shows this one (MeshEditor.Nested.cs). Gone at once: an
            // auto one by EndFrame(kill), a manual one here; shown again, it starts fresh.
            var shown = !_hiddenEffects.Contains(effect.Name) && !(effect.Prop >= 0 && IsPropHidden(PropOfEffect(effect.Name))) &&
                !(_omit != null && EffectOmitted(effect.Name));
            if (!effect.Auto)
            {
                // A manual effect plays only when Play started it; it follows its bind meanwhile.
                if (_fxManual.TryGetValue(effect.Name, out var manual) && _fxWorld.IsPlaying(manual))
                {
                    if (shown) _fxWorld.SetTransform(manual, EffectTransform(effect, world));
                    else
                    {
                        _fxWorld.Kill(manual);
                        _fxManual.Remove(effect.Name);
                    }
                }
                continue;
            }
            if (!shown) continue;
            if (!_fxKeys.TryGetValue(effect.Name, out var key)) _fxKeys[effect.Name] = key = (ulong)_fxKeys.Count + 1;
            _fxPlayer.Update(key, this, 0, effect, EffectTransform(effect, world));
        }
        // Not updated this frame = no longer shown (hidden, left out, removed, made manual).
        _fxPlayer.EndFrame(kill: true);
        if (_fxManual.Count > 0)
            foreach (var (name, handle) in _fxManual)
            {
                if (!_fxWorld.IsPlaying(handle)) _fxManual.Remove(name);
                else if (!Array.Exists(_fxEffects, e => e.Name == name && !e.Auto))
                {
                    // Removed from the mesh, or made auto: gone at once.
                    _fxWorld.Kill(handle);
                    _fxManual.Remove(name);
                }
            }
        _fxWorld.Update(Time.DeltaTime);

        _fxResources.Draw(View, _fxWorld);
    }

    // In the view's world: nested in context, where the context frame puts this mesh.
    private Matrix4x4 EffectTransform(MeshEffect effect, ReadOnlySpan<Matrix4x4> world) =>
        View.Placed(effect.Joint >= 0 && effect.Joint < world.Length ? effect.Local * world[effect.Joint] : effect.Local);

    // The preview's handle of an effect: an auto one's from the player, a manual one's from Play.
    private VfxHandle3D EffectHandle(string name)
    {
        if (_fxManual.TryGetValue(name, out var manual)) return manual;
        return _fxPlayer != null && _fxKeys.TryGetValue(name, out var key) ? _fxPlayer.Handle(key, this, 0) : default;
    }

    // Its live particles in the preview (0: not playing).
    private int EffectParticles(string name) => _fxWorld?.CountParticles(EffectHandle(name)) ?? 0;

    // Playing in the preview: an auto effect by the player, a manual one by Play.
    private bool EffectPlaying(string name) =>
        _fxKeys.TryGetValue(name, out var key) && _fxPlayer?.IsPlaying(key, this, 0) == true || ManualPlaying(name);

    // The manual effects Play started, ended at once (their asset is about to go).
    private void KillManualEffects()
    {
        if (_fxWorld != null)
            foreach (var handle in _fxManual.Values) _fxWorld.Kill(handle);
        _fxManual.Clear();
    }

    private string? PropOfEffect(string name)
    {
        var slash = name.LastIndexOf('/');
        return slash > 0 ? name[..slash] : null;
    }

    // An effect's asset: its .vfx3d document's effect as it is now (unsaved edits too), else the
    // file's; null: neither (not drawn).
    private Vfx3D? FindEffectAsset(string? file)
    {
        if (file == null) return null;
        var full = Path.GetFullPath(file);
        var document = Project.Documents.OfType<Vfx3DDocument>().FirstOrDefault(d => MeshFile.SamePath(d.Path, full));
        var stamp = File.Exists(full) ? File.GetLastWriteTimeUtc(full).Ticks : 0;
        if (_fxAssets.TryGetValue(full, out var known) && known.Document == document &&
            (document != null ? known.Revision == document.PreviewRevision : known.Stamp == stamp))
            return known.Effect;
        if (known.Effect != null)
        {
            _fxPlayer?.Clear(kill: true);       // nothing plays the old one any more
            KillManualEffects();
            known.Effect.Dispose();
        }
        Vfx3D? effect = null;
        try
        {
            var source = document != null ? document.Source : stamp != 0 ? Vfx3DSource.Parse(File.ReadAllText(full)) : null;
            effect = source?.Bake().ToAsset(Path.GetFileNameWithoutExtension(full));
            if (effect != null) _fxResources.Resolve(effect);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or KdlException or FormatException)
        {
            Log.Warning($"{Document.Name}: effect {full}: {e.Message}");
        }
        _fxAssets[full] = (document, document?.PreviewRevision ?? 0, stamp, effect);
        return effect;
    }

    // An effect's .vfx3d edited (its document) or written: every effect played again.
    private void ReloadChangedEffectAssets()
    {
        if (_fxAssets.Count == 0 || ++_fxCheckFrame % 15 != 0) return;
        var changed = false;
        foreach (var (file, known) in _fxAssets)
        {
            if (known.Document != null ? known.Document.PreviewRevision != known.Revision
                : (File.Exists(file) ? File.GetLastWriteTimeUtc(file).Ticks : 0) != known.Stamp)
            {
                changed = true;
                break;
            }
        }
        if (!changed) return;
        _fxPlayer?.Clear(kill: true);
        KillManualEffects();
        foreach (var effect in _fxEffects)
            effect.Effect = FindEffectAsset(_fxBindings.Find(b => b.Name == effect.Name)?.File);
    }

    private void DisposeEffects()
    {
        if (_effectsEditor == this) _effectsEditor = null;
        _fxPlayer?.Clear(kill: true);
        KillManualEffects();
        _fxWorld?.Dispose();
        _fxWorld = null;
        foreach (var known in _fxAssets.Values) known.Effect?.Dispose();
        _fxAssets.Clear();
        _fxResources.Dispose();
    }

    // ---- the outliner ----

    private void EffectsOutlinerUI()
    {
        var source = _document.Source;
        var bindings = EffectBindingsShown(source);
        if (_selectedEffect != null && _fxError == null && !bindings.Exists(b => b.Name == _selectedEffect)) _selectedEffect = null;
        var canAdd = _document.SourceError == null;
        if (bindings.Count == 0 && _fxError == null && !canAdd) return;
        if (Section(EffectsSection, canAdd ? EffectsHeaderUI : null, empty: bindings.Count == 0 && _fxError == null))
        {
            if (_fxError != null)
            {
                if (NextRow(out var ids))
                {
                    if (EditorOutliner.TreeRow(ids, 1, EditorAssets.Sprites.IconInfo, "Error: " + _fxError, eyeColumn: true, foldColumn: false).Pressed) Log.Error(_fxError);
                    EditorInspector.Tooltip(ids.Row, _fxError);
                }
            }
            foreach (var binding in bindings) EffectRow(binding);
        }
        EndSection();
        if (canAdd) EditorInspector.Tooltip(WidgetIds.EffectAdd, "Add an effect: a .vfx3d on the selected socket, else the selected bone, else in model space" +
            (IsVariant ? $" (to this file; the parent's are {ParentName}'s)" : ""));
    }

    private void EffectRow(MeshEffectBinding binding)
    {
        if (!NextRow(out var ids)) return;
        var name = binding.Name;
        _rowIds["kit:" + MeshKitPart.Effect(name)] = ids;
        var hidden = _hiddenEffects.Contains(name);
        var propHidden = binding.Prop != null && IsPropHidden(binding.Prop);
        // Every row is an effect (no icon); whose it is is the tooltip's, only a manual one says so.
        var row = EditorOutliner.BeginTreeRow(ids, 1, null, name, name == _selectedEffect, hidden || propHidden,
            eye: !hidden, tag: binding.Auto ? null : "manual", foldColumn: false);
        EditorOutliner.EndTreeRow(ref row);
        EditorInspector.Tooltip(ids.Eye, hidden ? "Show the effect" : "Hide the effect");
        EditorInspector.Tooltip(ids.Row, $"{name}: {Path.GetFileName(binding.File)} on {binding.Bind}" +
            (binding.Auto ? "" : "; manual: doesn't play by itself (Play in the inspector)") +
            (binding.Inherited ? $"; the parent's ({Path.GetFileName(binding.DeclaredIn)}): read-only here"
                : binding.Source == MeshEffectSource.Prop ? $"; prop {binding.Prop}'s ({Path.GetFileName(binding.DeclaredIn)}): read-only here" : ""));
        if (row.MenuRequested) EffectMenu(binding);
        if (row.EyeToggled && !_hiddenEffects.Remove(name)) _hiddenEffects.Add(name);
        if (row.Pressed) PickEffect(name);
    }

    // A row (again: still selected): at the Bind Pose selected there; elsewhere in View
    // (entered from any mode), the one thing picked (MeshEditor.Placed.cs).
    private void PickEffect(string? name)
    {
        if (IsRestEdit)
        {
            SelectRest(name != null ? MeshRestKind.Effect : MeshRestKind.None, name);
            return;
        }
        PickPlacedRow(MeshRestKind.Effect, name);
    }

    // Selected where the editor is (a new effect: the mode kept).
    private void SelectEffectHere(string? name)
    {
        if (IsRestEdit) SelectRest(name != null ? MeshRestKind.Effect : MeshRestKind.None, name);
        else
        {
            ClearPicked();
            _selectedEffect = name;
        }
    }

    private void EffectsHeaderUI()
    {
        if (EditorOutliner.HeaderButton(WidgetIds.EffectAdd, EditorAssets.Sprites.IconAdd))
            OpenEffectAdd(UI.GetElementWorldRect(WidgetIds.EffectAdd));
    }

    private void OpenEffectAdd(Rect anchor)
    {
        _effectAddPending = true;
        _effectAddAnchor = anchor;
    }

    // UpdateUI: the "+" browser.
    private void EffectAddUI()
    {
        if (_effectAddPending)
        {
            _effectAddPending = false;
            _effectAddItems = [.. Project.Documents.OfType<Vfx3DDocument>().Select(d => d.Name).Distinct().OrderBy(n => n, StringComparer.OrdinalIgnoreCase)];
            AssetBrowser.OpenAt(WidgetIds.EffectAddBrowser, _effectAddAnchor);
        }
        var picked = AssetBrowser.Popup(WidgetIds.EffectAddBrowser, _effectAddItems);
        if (picked != null && Project.Documents.OfType<Vfx3DDocument>().FirstOrDefault(d => d.Name == picked) is { } document)
            AddEffectFromEditor(document.Path);
    }

    private void EffectMenu(MeshEffectBinding binding)
    {
        var name = binding.Name;
        var own = _document.Source.Effects.Exists(e => e.Name == name);
        var items = new List<PopupMenuItem>();
        if (own) items.Add(PopupMenuItem.Item("Remove", () => RemoveEffectFromEditor(name), new KeyBinding(InputCode.KeyDelete), icon: EditorAssets.Sprites.IconDelete));
        items.Add(PopupMenuItem.Item($"Open {Path.GetFileName(binding.File)}", () => OpenEffectNested(name)));
        if (!own) items.Add(PopupMenuItem.Item($"Open {Path.GetFileName(binding.DeclaredIn)} (holds it)", () => OpenEffectHolder(binding)));
        UI.OpenPopupMenu(WidgetIds.EffectMenu, items.ToArray(), EditorStyle.ContextMenu.Style);
    }

    // The file that holds an inherited effect, nested: a prop's (in its place on this mesh), else
    // the parent's (in isolation); the one this editor was opened from is a crumb back.
    private bool OpenEffectHolder(MeshEffectBinding binding) =>
        PropOfEffect(binding.Name) is { } prop ? OpenPropNested(prop) : OpenNestedFile(binding.DeclaredIn, ParentContext, binding.Name);

    // ---- the edits ----

    private bool AddEffectFromEditor(string file, string? name = null, string? bone = null, string? socket = null, bool chooseBind = true)
    {
        var source = _document.Source;
        if (chooseBind && bone == null && socket == null)
        {
            if (_highlightSocket != null) socket = _highlightSocket;
            else if (IsRigged && ChosenBone is { } chosen) bone = chosen;
        }
        name ??= MeshEffectEdit.DefaultName(source, file);
        var path = MeshRestEdit.RelativePath(source, file);
        if (!TryEffect(s => MeshEffectEdit.Add(s, name, path, bone, socket), $"added effect {name} ({path}) on {BindText(bone, socket)}")) return false;
        SelectEffectHere(name);
        _closedSections.Remove(EffectsSection);
        return true;
    }

    private bool RemoveEffectFromEditor(string name)
    {
        if (!TryEffect(s => MeshEffectEdit.Remove(s, name), $"removed effect {name}")) return false;
        if (_selectedEffect == name) _selectedEffect = null;
        _hiddenEffects.Remove(name);
        return true;
    }

    private bool BindEffectFromEditor(string name, string? bone, string? socket) =>
        TryEffect(s => MeshEffectEdit.SetBind(s, name, bone, socket), $"effect {name} on {BindText(bone, socket)}");

    private static string BindText(string? bone, string? socket) => socket != null ? "socket " + socket : bone != null ? "bone " + bone : "model";

    // An effect edit: one undo step (unless record is false: a field's drag), the document's
    // source replaced; refused with its message logged.
    private bool TryEffect(Func<MeshFile, MeshFile> edit, string what, bool record = true)
    {
        try
        {
            var next = edit(_document.Source);
            if (record) Undo.Record(_document);
            _document.SetRig(next);
            _lastEffect = what;
            _lastRefusal = null;
            return true;
        }
        catch (Exception e) when (e is RestEditException or InvalidDataException)
        {
            _lastEffect = "refused: " + e.Message;
            _lastRefusal = e.Message;
            Log.Info("effects: " + e.Message);
            return false;
        }
    }

    // ---- the inspector ----

    private void EffectInspectorUI()
    {
        if (_selectedEffect is not { } name) return;
        var source = _document.Source;
        var binding = EffectBindingsShown(source).Find(b => b.Name == name);
        if (binding == null) return;
        using (EditorInspector.BeginSection("EFFECT"))
        {
            if (EditorInspector.IsSectionCollapsed) return;
            var primary = EditorStyle.Text.Primary;
            var secondary = EditorStyle.Text.Secondary;
            using (EditorInspector.BeginProperty("Effect")) UI.Text(name, primary);
            using (EditorInspector.BeginProperty("Asset")) UI.Text(Path.GetFileName(binding.File), secondary);
            using (EditorInspector.BeginProperty(""))
                if (UI.Button(WidgetIds.EffectOpen, "Open", EditorStyle.Button.Secondary)) OpenEffectNested(binding.Name);
            EditorInspector.Tooltip(WidgetIds.EffectOpen, $"Open {Path.GetFileName(binding.File)}");
            var own = source.Effects.Find(e => e.Name == name);
            if (!binding.Auto)
            {
                using (EditorInspector.BeginProperty(""))
                    if (UI.Button(WidgetIds.EffectPlay, ManualPlaying(name) ? "Stop" : "Play", EditorStyle.Button.Secondary)) PlayManualEffect(name);
                EditorInspector.Tooltip(WidgetIds.EffectPlay, "A manual effect doesn't play by itself: Play fires it once at its bind (a looping one plays until Stop)");
            }
            if (own == null)
            {
                using (EditorInspector.BeginProperty("On")) UI.Text(binding.Bind, secondary);
                using (EditorInspector.BeginProperty("Read-only"))
                    UI.Text(binding.Source == MeshEffectSource.Prop
                        ? $"prop {binding.Prop}'s: {Path.GetFileName(binding.DeclaredIn)}"
                        : $"the parent's: {Path.GetFileName(binding.DeclaredIn)}", secondary);
                return;
            }
            using (EditorInspector.BeginProperty("Auto"))
                if (UI.Toggle(WidgetIds.EffectAuto, own.Auto, EditorStyle.Inspector.Toggle) != own.Auto)
                    TryEffect(s => MeshEffectEdit.SetAuto(s, name, !own.Auto), $"effect {name} auto {(own.Auto ? "off" : "on")}");
            EditorInspector.Tooltip(WidgetIds.EffectAuto, "On: it plays wherever the mesh is drawn. Off: a manual effect, a place and an asset for something else to start (a muzzle flash per shot), or only to author it here");
            using (EditorInspector.BeginProperty("Bind"))
                if (UI.Button(WidgetIds.EffectBind, BindText(own.Bone, own.Socket), EditorStyle.Button.Secondary)) EffectBindMenu(name);
            EditorInspector.Tooltip(WidgetIds.EffectBind, "The socket or bone the effect is on, or model space (its offset is kept: it is relative to the bind)");
            Vector3 position, rotation;
            float scale;
            using (EditorInspector.BeginProperty("Offset"))
                position = EditorInspector.Vector3Field(WidgetIds.EffectOffset, own.Position, _document, 0.01f, 0.001f, format: "0.####");
            using (EditorInspector.BeginProperty("Rotation"))
                rotation = EditorInspector.Vector3Field(WidgetIds.EffectRotation, own.Rotation, _document, 1f, 0.1f, format: "0.##");
            using (EditorInspector.BeginProperty("Scale"))
                scale = EditorInspector.FloatField(WidgetIds.EffectScale, own.Scale, _document, 0.01f, 0.001f, min: 0.001f, format: "0.####");
            EditorInspector.Tooltip(WidgetIds.EffectOffset, "Where the effect sits on its bind, in the bind's frame (G / R at the Bind Pose set it too; Alt+G puts it back on the bind, Alt+R takes its rotation off)");
            EditorInspector.Tooltip(WidgetIds.EffectScale, "The effect's size, the same on every axis (S at the Bind Pose sets it too)");
            if (position != own.Position || rotation != own.Rotation)
                TryEffect(s => MeshEffectEdit.SetOffset(s, name, position, rotation), $"effect {name} offset set", record: false);
            else if (scale != own.Scale && scale > 0f)
                TryEffect(s => MeshEffectEdit.SetScale(s, name, scale), $"effect {name} scale set", record: false);
            using (EditorInspector.BeginProperty(""))
                if (UI.Button(WidgetIds.EffectRemove, "Remove effect", EditorStyle.Button.Secondary)) RemoveEffectFromEditor(name);
        }
    }

    // A manual effect playing (the inspector's Play, `mesheffects play`).
    private bool ManualPlaying(string name) => _fxWorld != null && _fxManual.TryGetValue(name, out var h) && _fxWorld.IsPlaying(h);

    // Play: a manual effect once at its bind (a looping one until pressed again); false when it
    // isn't a manual effect or has no asset.
    private bool PlayManualEffect(string name)
    {
        var world = EffectWorld(out var source);
        EffectBindingsShown(source);
        var effect = Array.Find(_fxEffects, e => e.Name == name);
        if (effect == null || effect.Auto)
        {
            _lastEffect = effect == null ? $"no effect {name}" : $"effect {name} plays by itself (auto)";
            return false;
        }
        _fxWorld ??= new VfxWorld3D(maxParticles: 16384, maxRuns: 256, maxInstances: 64, maxTrails: 1024, seed: 123);
        if (_fxManual.Remove(name, out var playing) && _fxWorld.IsPlaying(playing))
        {
            _fxWorld.Stop(playing);
            _lastEffect = $"effect {name} stopped";
            return true;
        }
        if (effect.Effect == null)
        {
            _lastEffect = $"effect {name}: no asset";
            return false;
        }
        // Play prewarms immediately. World-space particles born then keep their first position
        // even after DrawEffects updates the handle on the next frame.
        var handle = _fxWorld.Play(effect.Effect, EffectTransform(effect, world), Vector4.One);
        if (!handle.IsValid)
        {
            _lastEffect = $"effect {name}: the preview's pools are full";
            return false;
        }
        _fxManual[name] = handle;
        _lastEffect = $"effect {name} played";
        return true;
    }

    // The bind choices: model space, the mesh's own sockets, then its own bones.
    private void EffectBindMenu(string name)
    {
        var source = _document.Source;
        var items = new List<PopupMenuItem> { PopupMenuItem.Item("model", () => BindEffectFromEditor(name, null, null)) };
        foreach (var socket in source.Sockets)
        {
            if (socket.Prop != null) continue;
            var s = socket.Name;
            items.Add(PopupMenuItem.Item("socket " + s, () => BindEffectFromEditor(name, null, s)));
        }
        if (IsRigged)
            foreach (var bone in source.Bones)
            {
                if (bone.Prop != null) continue;
                var b = bone.Name;
                items.Add(PopupMenuItem.Item("bone " + b, () => BindEffectFromEditor(name, b, null)));
            }
        UI.OpenPopupMenu(WidgetIds.EffectBindMenu, items.ToArray(), EditorStyle.ContextMenu.Style);
    }

    // ---- script verb ----

    private static MeshEditor? _effectsEditor;
    private static bool _effectsVerbRegistered;

    private void RegisterEffectsVerb()
    {
        _effectsEditor = this;
        if (_effectsVerbRegistered) return;
        _effectsVerbRegistered = true;
        EditorAutomation.RegisterVerb("mesheffects", RunEffectsVerb);
    }

    private const string EffectsUsage = "mesheffects: list | add <name>|- <path> [bone=<b>|socket=<s>] | remove <name> | bind <name> bone=<b>|socket=<s>|model | " +
        "offset <name> x y z [rx ry rz] | scale <name> <s> | select <name>|none | hide <name> 0|1 | browse | auto <name> on|off | play <name> | open <name> (its .vfx3d nested, in context) | " +
        "expect effect <name> bound <bone|socket|model> [offset x y z [rx ry rz] [tol]] [scale s] [auto on|off] | expect count <n> | expect none <name> | " +
        "expect own|inherited|prop <name> | expect playing|stopped <name> | expect particles <name>|all <n>|some | " +
        "backdrop list|expect … (the mesh editor under a nested one)";

    private string EffectsText()
    {
        var source = _document.Source;
        var bindings = EffectBindingsShown(source);
        var text = new StringBuilder();
        text.Append($"{bindings.Count} effects");
        if (_fxError != null) text.Append($" (error: {_fxError})");
        foreach (var b in bindings)
        {
            var own = source.Effects.Find(e => e.Name == b.Name);
            var playing = EffectPlaying(b.Name);
            text.Append($"; {b.Name}: {b.Path} on {b.Bind} ({(b.Inherited ? "inherited, " + Path.GetFileName(b.DeclaredIn) : b.Source == MeshEffectSource.Prop ? "prop " + b.Prop : "own")})");
            if (own?.HasOffset == true) text.Append($" offset {Vec(own.Position)} {Vec(own.Rotation)}");
            if (own?.HasScale == true) text.Append(CultureInfo.InvariantCulture, $" scale {own.Scale:0.####}");
            if (!b.Auto) text.Append(" manual");
            if (_hiddenEffects.Contains(b.Name)) text.Append(" hidden");
            text.Append(playing ? " playing" : " not playing");
            text.Append($" particles {EffectParticles(b.Name)}");
        }
        text.Append($"; selected {_selectedEffect ?? "none"}; last: {_lastEffect}");
        if (_fxPlayer != null) text.Append($"; preview: kept {_fxPlayer.Count}, playing {_fxPlayer.Playing}, started {_fxPlayer.Started}, killed {_fxPlayer.Killed}, particles {_fxWorld?.ParticleCount ?? 0}, trails {_fxWorld?.TrailCount ?? 0}");
        if (_fxResources.MissingShader) text.Append(" (no vfx3d shader in the library: not drawn)");
        text.Append($"; document {(_document.IsModified ? "modified" : "not modified")}");
        return text.ToString();
    }

    private static string? RunEffectsVerb(string[] args)
    {
        if (args.Length > 2 && args[1] == "backdrop") return RunBackdropEffectsVerb(args);
        var editor = _effectsEditor;
        if (editor == null || Workspace.ActiveEditor != editor) return "mesheffects: no mesh editor is open (open a .mesh)";
        if (args.Length < 2) return EffectsUsage;
        var source = editor._document.Source;
        switch (args[1].ToLowerInvariant())
        {
            case "list":
                Log.Info("mesheffects: " + editor.EffectsText());
                return null;
            case "open" when args.Length > 2:
                if (!editor.OpenEffectNested(args[2])) return $"mesheffects: open: no effect or document `{args[2]}`";
                EditorAutomation.Insert("frames 4");
                return null;
            case "add" when args.Length > 3:
            {
                var file = ResolvePropFile(source, args[3]);
                if (!File.Exists(file)) return $"mesheffects: no file `{args[3]}` ({file})";
                var (bone, socket) = BindArgs(args, 4);
                var name = args[2] is "-" or "_" ? null : args[2];
                return editor.AddEffectFromEditor(file, name, bone, socket, chooseBind: false) ? null : "mesheffects: " + editor._lastEffect;
            }
            case "remove" when args.Length > 2:
                return editor.RemoveEffectFromEditor(args[2]) ? null : "mesheffects: " + editor._lastEffect;
            case "bind" when args.Length > 3:
            {
                var (bone, socket) = BindArgs(args, 3);
                if (bone == null && socket == null && args[3] != "model") return EffectsUsage;
                return editor.BindEffectFromEditor(args[2], bone, socket) ? null : "mesheffects: " + editor._lastEffect;
            }
            case "offset" when args.Length > 5:
            {
                var own = source.Effects.Find(e => e.Name == args[2]);
                var position = new Vector3(Float(args[3]), Float(args[4]), Float(args[5]));
                var rotation = args.Length > 8 ? new Vector3(Float(args[6]), Float(args[7]), Float(args[8])) : own?.Rotation ?? default;
                return editor.TryEffect(s => MeshEffectEdit.SetOffset(s, args[2], position, rotation), $"effect {args[2]} offset set") ? null : "mesheffects: " + editor._lastEffect;
            }
            case "scale" when args.Length > 3:
            {
                if (!float.TryParse(args[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var scale)) return $"mesheffects: scale needs a number, not `{args[3]}`";
                return editor.TryEffect(s => MeshEffectEdit.SetScale(s, args[2], scale), $"effect {args[2]} scale set") ? null : "mesheffects: " + editor._lastEffect;
            }
            case "select" when args.Length > 2:
            {
                var name = args[2] is "none" or "-" ? null : args[2];
                if (name != null && !editor.EffectBindingsShown(source).Exists(b => b.Name == name)) return $"mesheffects: no effect `{name}` ({editor.EffectsText()})";
                // As its row's click: at the Bind Pose there, else in View (entered).
                if (name == null) editor.SelectEffectHere(null);
                else editor.PickEffect(name);
                return null;
            }
            case "hide" when args.Length > 3:
                if (args[3] is "1" or "true" or "on") editor._hiddenEffects.Add(args[2]);
                else editor._hiddenEffects.Remove(args[2]);
                return null;
            case "browse":
                editor.OpenEffectAdd(UI.GetElementWorldRect(WidgetIds.EffectAdd));
                return null;
            case "auto" when args.Length > 3:
            {
                var on = args[3] is "on" or "1" or "true";
                if (!on && args[3] is not ("off" or "0" or "false")) return EffectsUsage;
                return editor.TryEffect(s => MeshEffectEdit.SetAuto(s, args[2], on), $"effect {args[2]} auto {(on ? "on" : "off")}") ? null : "mesheffects: " + editor._lastEffect;
            }
            case "play" when args.Length > 2:
                return editor.PlayManualEffect(args[2]) ? null : "mesheffects: " + editor._lastEffect;
            case "expect" when args.Length > 3:
                return editor.ExpectEffects(args);
        }
        return EffectsUsage;
    }

    // `mesheffects backdrop list|expect …`: the nearest mesh editor under the nested one, as its
    // backdrop draws it (what it leaves out for the nested editor).
    private static string? RunBackdropEffectsVerb(string[] args)
    {
        var chain = Workspace.NestedChain;
        MeshEditor? editor = null;
        for (var i = chain.Count - 2; i >= 0 && editor == null; i--) editor = chain[i] as MeshEditor;
        if (editor == null) return "mesheffects: backdrop: no mesh editor under a nested one";
        switch (args[2].ToLowerInvariant())
        {
            case "list":
                Log.Info($"mesheffects: backdrop {editor.Document.Name}: " + editor.EffectsText());
                return null;
            case "expect" when args.Length > 4:
                return editor.ExpectEffects(args[1..]);
        }
        return EffectsUsage;
    }

    private string? ExpectEffects(string[] args)
    {
        var source = _document.Source;
        var bindings = EffectBindingsShown(source);
        var name = args[3];
        var binding = bindings.Find(b => b.Name == name);
        switch (args[2].ToLowerInvariant())
        {
            case "count":
                return bindings.Count == Int(args[3]) ? null : $"mesheffects: expected {args[3]} effects ({EffectsText()})";
            case "none":
                return binding != null ? $"mesheffects: effect `{name}` is there ({EffectsText()})" : null;
            case "own":
                return source.Effects.Exists(e => e.Name == name) ? null : $"mesheffects: effect `{name}` isn't this file's own ({EffectsText()})";
            case "inherited":
                return binding is { Inherited: true } ? null : $"mesheffects: effect `{name}` isn't inherited from a parent ({EffectsText()})";
            case "prop":
                return binding is { Source: MeshEffectSource.Prop } ? null : $"mesheffects: effect `{name}` doesn't come with a prop ({EffectsText()})";
            case "playing":
            {
                var playing = EffectPlaying(name);
                return playing ? null : $"mesheffects: effect `{name}` isn't playing in the preview ({EffectsText()})";
            }
            case "stopped":
                return EffectPlaying(name) ? $"mesheffects: effect `{name}` is playing in the preview ({EffectsText()})" : null;
            case "particles" when args.Length > 4:
            {
                // An effect's live particles, or `all`: the preview's particles and trails.
                var all = name == "all";
                if (!all && binding == null) return $"mesheffects: no effect `{name}` ({EffectsText()})";
                var count = all ? (_fxWorld?.ParticleCount ?? 0) + (_fxWorld?.TrailCount ?? 0) : EffectParticles(name);
                var ok = args[4] switch
                {
                    "some" or ">0" => count > 0,
                    _ when int.TryParse(args[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var want) => count == want,
                    _ => false,
                };
                return ok ? null : $"mesheffects: {(all ? "the preview has" : $"effect {name} has")} {count} particles{(all ? " and trails" : "")}, expected {args[4]} ({EffectsText()})";
            }
            case "effect" when args.Length > 5 && args[4] == "bound":
            {
                if (binding == null) return $"mesheffects: no effect `{name}` ({EffectsText()})";
                bool? wantAuto = null;
                var autoAt = Array.FindIndex(args, 6, a => a.Equals("auto", StringComparison.OrdinalIgnoreCase));
                if (autoAt > 0)
                {
                    if (autoAt + 1 >= args.Length) return EffectsUsage;
                    wantAuto = args[autoAt + 1] is "on" or "1" or "true";
                    args = args[..autoAt];
                }
                if (wantAuto is { } auto && auto != binding.Auto)
                    return $"mesheffects: effect {name} is {(binding.Auto ? "auto" : "manual")}, expected auto {(auto ? "on" : "off")}";
                float? wantScale = null;
                var scaleAt = Array.FindIndex(args, 6, a => a.Equals("scale", StringComparison.OrdinalIgnoreCase));
                if (scaleAt > 0)
                {
                    if (scaleAt + 1 >= args.Length) return EffectsUsage;
                    wantScale = Float(args[scaleAt + 1]);
                    args = args[..scaleAt];
                }
                var own = source.Effects.Find(e => e.Name == name);
                var bind = binding.Socket ?? (own != null ? own.Bone : binding.Bone) ?? "model";
                if (bind != args[5]) return $"mesheffects: effect {name} is on {bind}, expected {args[5]}";
                if (args.Length > 9 && args[6] == "offset")
                {
                    if (own == null) return $"mesheffects: effect {name} isn't this file's own (its offset is its file's)";
                    var position = new Vector3(Float(args[7]), Float(args[8]), Float(args[9]));
                    var turned = args.Length > 12;
                    var rotation = turned ? new Vector3(Float(args[10]), Float(args[11]), Float(args[12])) : own.Rotation;
                    var tolerance = args.Length > 13 ? Float(args[13]) : !turned && args.Length > 10 ? Float(args[10]) : 1e-4f;
                    if (Vector3.Distance(position, own.Position) > tolerance || Vector3.Distance(rotation, own.Rotation) > Math.Max(tolerance, 1e-3f))
                        return $"mesheffects: effect {name}'s offset is {Vec(own.Position)} {Vec(own.Rotation)}, expected {Vec(position)} {Vec(rotation)}";
                }
                if (wantScale is { } want && !(MathF.Abs(want - binding.Scale) <= 1e-4f))
                    return string.Create(CultureInfo.InvariantCulture, $"mesheffects: effect {name}'s scale is {binding.Scale:0.####}, expected {want:0.####}");
                return null;
            }
        }
        return EffectsUsage;
    }
}
