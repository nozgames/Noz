//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Script verbs for driving the editor in automated runs (EditorAutomation's --script):
//
//    vfx choose <emitter> [main|<module>]     choose a row of the stack (- for the effect)
//    vfx graph <module|main> <setting> [2]    open a setting's curve or gradient editor
//    vfx hoverkey <n> | vfx hovercolor <n> | vfx hoveralpha <n>
//                                             the mouse onto a curve key or a gradient key
//    vfx hoverhandle in|out                   the mouse onto the chosen key's tangent handle
//    vfx hoverfield <label> [n] | vfx hovermode <label> | vfx hoverreset <label>
//                                             the mouse onto a field of the inspector (n: its
//                                             second number, ...), its mode menu, its reset arrow
//    vfx hoverbutton <name>                   the mouse onto a button without words (addburst,
//                                             addsub, addemitter, preset0..4, keytime, keyvalue, multiplier,
//                                             location, alpha, color; the playback toolbar's play, restart,
//                                             repeat, speed, texttoggle; the view header's grid, stand
//                                             and world (Scene World), not drawn while folded into its
//                                             overflow menu)
//    vfx new <name>                           a new effect (as New > Vfx3D) opened in the editor
//    vfx hovertrack <0..1> alpha|color         the mouse onto a point of a gradient's key track
//    vfx at <seconds> [seed [metres duration]]  repeatable play, optionally moving across the stand
//    vfx strength <0..1>                      what the preview plays it with (Play's strength)
//    vfx frame <yaw> <pitch> <distance> <lift> [referenceRadius]  camera in preview radii
//    vfx restart | vfx speed <0..4> | vfx pause | vfx play | vfx grid 0|1 | vfx orbit <yaw> <pitch>
//    vfx stand floor|wall|muzzle              the view header's stand menu
//    vfx world [0|1]                          Material Preview's Scene World (toggle, or off / on;
//                                             on also turns Material Preview on)
//    vfx errors                               log the file's errors
//    vfx text [0|1]                           the text pane (toggle, or off / on)
//    vfx hoverline <n>                        the mouse onto the start of the text pane's line n
//    vfx xform g|r|s <value> [axis x|y|z] | begin g|r|s | cancel | confirm | info | expect ...
//                                             G / R / S on the chosen emitter (Vfx3DEditor.Transform.cs)
//    vfx hide <emitter> | vfx show <emitter>  the emitter's eye in the stack: not drawn / drawn in
//                                             the preview (the simulation goes on either way)
//    vfx fold <emitter> | vfx unfold <emitter>  its fold in the stack
//    vfx hovereye <emitter>                   the mouse onto its eye (then click)
//    vfx hoverfold <emitter>                  the mouse onto its foldout arrow (then click)
//    vfx hoverrow <emitter>                   the mouse onto its row's name (then click: chooses
//                                             the row and opens or folds it; vfx choose and
//                                             vfx fold|unfold never toggle the fold themselves)
//    vfx expect hidden|visible|folded|open <emitter> | expect chosen <emitter>|- [main|<module>]
//    vfx info                                 log the chosen row and every emitter: open or
//                                             folded, visible or hidden, particles alive and drawn
//

using System.Globalization;
using System.Numerics;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class Vfx3DEditor
{
    private static bool _verbsRegistered;

    internal static void RegisterScriptVerbs()
    {
        if (_verbsRegistered) return;
        _verbsRegistered = true;
        RegisterAnnotateState();
        EditorAutomation.RegisterVerb("vfx", args =>
        {
            if (args.Length < 2) return "vfx what?";
            if (args[1].Equals("new", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Length < 3) return "vfx new <name>";
                var doc = Vfx3DDocument.CreateNew(args[2]);
                if (doc == null) return $"could not make '{args[2]}'";
                Workspace.BeginEdit(doc);
                return null;
            }
            if (Workspace.ActiveEditor is not Vfx3DEditor editor) return "no .vfx3d document is open";
            return editor.Verb(args[1].ToLowerInvariant(), args[2..]);
        });
    }

    private string? Verb(string verb, string[] a)
    {
        // A number left out is 0; one that isn't a number fails the step (the script stops).
        float F(int i) => i >= a.Length ? 0f
            : float.TryParse(a[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && float.IsFinite(v) ? v
            : throw new FormatException($"'{a[i]}' must be a finite number");
        switch (verb)
        {
            case "choose":
            {
                if (a.Length == 0 || a[0] == "-") { Choose(null, null); return null; }
                if (!Document.Parsed.Emitters.Any(e => e.Name == a[0])) return $"no emitter '{a[0]}'";
                var module = a.Length < 2 ? null : a[1].Equals("main", StringComparison.OrdinalIgnoreCase) ? "" : Vfx3DVocabulary.Module(a[1])?.Word;
                if (a.Length >= 2 && module == null) return $"no module '{a[1]}'";
                Choose(a[0], module);
                return null;
            }
            case "graph":
            {
                if (_emitter == null || a.Length < 2) return "choose an emitter, then: vfx graph <module|main> <setting>";
                var place = a[0].Equals("main", StringComparison.OrdinalIgnoreCase) ? "" : Vfx3DVocabulary.Module(a[0])?.Word;
                var term = place == null ? null : Vfx3DVocabulary.Of(place).FirstOrDefault(t => Is(t.Word, a[1]));
                if (term == null) return $"no setting '{a[0]} {a[1]}'";
                Choose(_emitter, place);
                _graph = null;
                Open(_emitter, term, a.Length > 2 && a[2] == "2" ? 1 : 0);
                return null;
            }
            case "hoverkey":
            {
                if (_graph is not { } g) return "no curve editor is open";
                var value = Document.Parsed.Emitters.FirstOrDefault(e => e.Name == g.Emitter)?.Get(g.Place, g.Word);
                var curve = value?.CurveA;
                var index = (int)F(0);
                if (curve == null || index < 0 || index >= curve.Keys.Count) return "no such key";
                var rect = UI.GetElementWorldRect(WidgetIds.Graph);
                var (min, max) = Vfx3DFields.GraphRange(value!.CurveA, value.CurveB);
                var pad = (max - min) * 0.08f;
                var k = curve.Keys[index];
                EditorAutomation.MoveToUI(new Vector2(rect.X + k.Time * rect.Width, rect.Y + (max + pad - k.Value) / (max - min + pad * 2) * rect.Height));
                return null;
            }
            case "hoverhandle":
            {
                var rect = UI.GetElementWorldRect(WidgetIds.Graph);
                var handle = a.Length > 0 && a[0] == "in" ? _handleIn : _handleOut;
                if (handle is not { } h || rect.Width <= 0) return "the chosen key has no such handle (choose a key: vfx hoverkey n, click)";
                var (lo, hi) = _graphView;
                EditorAutomation.MoveToUI(new Vector2(rect.X + h.X * rect.Width, rect.Y + (hi - h.Y) / (hi - lo) * rect.Height));
                return null;
            }
            case "hovercolor":
            case "hoveralpha":
            {
                if (_graph is not { } g) return "no gradient editor is open";
                var value = Document.Parsed.Emitters.FirstOrDefault(e => e.Name == g.Emitter)?.Get(g.Place, g.Word);
                var gradient = g.Which == 1 ? value?.GradientB : value?.GradientA;
                if (gradient != null) gradient = AlphaView(gradient);
                var index = (int)F(0);
                var alpha = verb == "hoveralpha";
                if (gradient == null || index < 0 || index >= (alpha ? gradient.AlphaKeys.Count : gradient.ColorKeys.Count)) return "no such key";
                var rect = UI.GetElementWorldRect(WidgetIds.GradientBar);
                var inset = MarkerSize * 0.5f;
                var t = alpha ? gradient.AlphaKeys[index].Time : gradient.ColorKeys[index].Time;
                EditorAutomation.MoveToUI(new Vector2(rect.X + inset + t * (rect.Width - inset * 2), alpha ? rect.Y + MarkerSize * 0.5f : rect.Bottom - MarkerSize * 0.5f));
                return null;
            }
            case "hoverfield":
            case "hovermode":
            case "hoverreset":
            {
                if (a.Length == 0 || !_fieldIds.TryGetValue(a[0], out var id)) return $"no field '{(a.Length > 0 ? a[0] : "")}' ({string.Join(", ", _fieldIds.Keys)})";
                var target = verb switch
                {
                    "hovermode" => id + 8,
                    "hoverreset" => id + (Vfx3DFields.FieldParts - 1),
                    _ => id + 2 * (int)F(1),
                };
                var rect = UI.GetElementWorldRect(target + 1);        // a number's text box
                if (verb != "hoverfield" || rect.Width <= 0) rect = UI.GetElementWorldRect(target);
                if (rect.Width <= 0) return $"'{a[0]}' has no such part";
                EditorAutomation.MoveToUI(rect.Center + (verb == "hoverfield" ? new Vector2(rect.Width * 0.2f, 0) : Vector2.Zero));
                return null;
            }
            case "hoverbutton":
            {
                var id = WidgetId.None;
                if (a.Length > 0 && a[0].Equals("world", StringComparison.OrdinalIgnoreCase)) id = View.SceneWorldToolbarItem.Id;
                else if (a.Length > 0 && a[0].Equals("grid", StringComparison.OrdinalIgnoreCase)) id = View.GridToolbarItem.Id;
                else if (a.Length == 0 || !_buttons.TryGetValue(a[0].ToLowerInvariant(), out id)) return $"no button '{(a.Length > 0 ? a[0] : "")}' ({string.Join(", ", _buttons.Keys)}, grid, world)";
                var rect = UI.GetElementWorldRect(id);
                if (rect.Width <= 0) return $"'{a[0]}' is not drawn" + (a[0] is "grid" or "stand" or "world" ? " (the view header folded it into its overflow menu: a wider window)" : "");
                EditorAutomation.MoveToUI(rect.Center);
                return null;
            }
            case "hovertrack":
            {
                if (_graph == null) return "no gradient editor is open";
                var rect = UI.GetElementWorldRect(WidgetIds.GradientBar);
                var inset = MarkerSize * 0.5f;
                var alpha = a.Length > 1 && a[1] == "alpha";
                EditorAutomation.MoveToUI(new Vector2(rect.X + inset + Math.Clamp(F(0), 0f, 1f) * (rect.Width - inset * 2), alpha ? rect.Y + MarkerSize * 0.5f : rect.Bottom - MarkerSize * 0.5f));
                return null;
            }
            case "text":
                if (a.Length > 0 && a[0] is "0" or "1") { if ((a[0] == "1") != _showText) ToggleText(); return null; }
                ToggleText();
                return null;
            case "hoverline":
            {
                // The mouse onto the start of a line of the text pane (1 first).
                var rect = UI.GetElementWorldRect(WidgetIds.TextBox);
                var line = (int)F(0) - 1;
                if (!_showText || rect.Width <= 0) return "the text pane is not open (vfx text 1)";
                if (line < 0 || line >= _lineCount) return $"no line {line + 1}";
                var lineHeight = UI.DefaultFont.LineHeight * TextPaneStyle.FontSize;
                EditorAutomation.MoveToUI(new Vector2(rect.X + 2f, rect.Y + (_lineRows[line] + 0.5f) * lineHeight));
                return null;
            }
            case "xform": return TransformVerb(a);
            case "hide" or "show" or "fold" or "unfold":
            {
                if (a.Length == 0 || !Document.Parsed.Emitters.Any(e => e.Name == a[0])) return $"no emitter '{(a.Length > 0 ? a[0] : "")}'";
                if (verb is "hide" or "show") SetHidden(a[0], verb == "hide");
                else SetFolded(a[0], verb == "fold");
                return null;
            }
            case "hovereye" or "hoverfold" or "hoverrow":
            {
                if (a.Length == 0 || !_rowIds.TryGetValue(a[0], out var ids)) return $"no emitter row '{(a.Length > 0 ? a[0] : "")}' drawn (its parent folded?)";
                var target = verb == "hovereye" ? ids.Eye : verb == "hoverfold" ? ids.Fold : ids.Row;
                var rect = UI.GetElementWorldRect(target);
                if (rect.Width <= 0) return $"'{a[0]}' has no {(verb == "hovereye" ? "eye" : verb == "hoverfold" ? "foldout arrow" : "row")} drawn";
                if (verb == "hoverrow")
                {
                    // Onto its name: past the arrow and the icon (the row's arrow column ends at the
                    // fold widget, when drawn), at the row's middle height.
                    var fold = UI.GetElementWorldRect(ids.Fold);
                    var x = fold.Width > 0 ? fold.Right + EditorStyle.Icon.Size + EditorStyle.Control.Spacing * 2 + 6f : rect.X + rect.Width * 0.3f;
                    EditorAutomation.MoveToUI(new Vector2(x, rect.Center.Y));
                    return null;
                }
                EditorAutomation.MoveToUI(rect.Center);
                return null;
            }
            case "info":
                Log.Info("vfx info: " + EmittersText());
                return null;
            case "expect": return ExpectEmitter(a);
            case "restart": Restart(); return null;
            case "at":
                if (a.Length == 1) Seek(F(0));
                else if (a.Length is 2 or 4 && uint.TryParse(a[1], out var seed) && seed != 0)
                {
                    if (a.Length == 2) Seek(F(0), seed);
                    else if (Workspace.IsInContext(this)) return "travel requires a stand";
                    else if (F(3) is > 0 and <= MaxSeek) Seek(F(0), seed, F(2), F(3));
                    else return "give metres and a duration over 0 and at most 10 s";
                }
                else return "vfx at <seconds> [seed [metres duration]]";
                return null;
            case "strength":
                if (a.Length != 1 || F(0) is not (>= 0f and <= 1f)) return "vfx strength <0..1>";
                SetStrength(F(0));
                return null;
            case "frame":
            {
                if (a.Length is not (4 or 5) || F(2) <= 0f || (a.Length == 5 && F(4) <= 0f))
                    return "vfx frame <yaw> <pitch> <distance> <lift> [referenceRadius]";
                var radius = Document.Source.PreviewRadius;
                var origin = Workspace.IsInContext(this) ? Workspace.NestedFrame(this).Translation : StandOrigin(radius);
                // A matched comparison keeps the old camera scale even when the preview was reframed.
                var unit = a.Length == 5 ? F(4) : radius;
                var target = origin + Vector3.UnitY * (F(3) * unit);
                View.Orbit.Restore(new OrbitState(F(0) * MathF.PI / 180f, Math.Clamp(F(1), -90f, 90f) * MathF.PI / 180f,
                    target, F(2) * unit, true, false));
                return null;
            }
            case "speed": _speed = Math.Clamp((int)F(0), 0, Speeds.Length - 1); return null;
            case "pause": _playing = false; return null;
            case "play": _playing = true; return null;
            case "world":
                if (a.Length > 0 && a[0] is not ("0" or "1")) return "vfx world [0|1]";
                if (a.Length == 0 || (a[0] == "1") != View.SceneWorld) View.ToggleSceneWorld();
                return null;
            case "stand":
                if (a.Length == 0 || !Enum.TryParse<Vfx3DStand>(a[0], true, out var stand)) return "vfx stand floor|wall|muzzle";
                SetStand(stand);
                return null;
            case "grid": View.ShowGrid = F(0) != 0; return null;
            case "orbit": View.Orbit.StopOrbit(); View.Orbit.OrbitTo(F(0) * MathF.PI / 180f, F(1) * MathF.PI / 180f); return null;
            case "errors":
                foreach (var error in Document.Errors) Log.Info($"vfx error: line {error.Line}: {error.Message}");
                return null;
        }
        return $"unknown vfx verb '{verb}'";
    }

    // The emitters' rows and what the preview draws of them: the eye in the editor and the
    // play's hidden mask in the world (they must agree), particles alive and drawn per emitter.
    private string EmittersText()
    {
        var names = _effect?.EmitterNames ?? [];
        var mask = _world.GetHiddenEmitters(_handle);
        var states = new VfxParticleState3D[Math.Max(1, _world.ParticleCount)];
        var count = _world.CopyParticles(states);
        var text = new System.Text.StringBuilder();
        text.Append($"chosen {(_emitter == null ? "-" : $"\"{_emitter}\" {(_module == null ? "row" : _module == "" ? "main" : _module)}")}; mask 0x{mask:x}; drawn {_world.CountDrawnParticles(_handle)} of {_world.CountParticles(_handle)}");
        foreach (var e in Document.Parsed.Emitters)
        {
            var index = Array.IndexOf(names, e.Name);
            var alive = 0;
            for (var i = 0; i < count; i++) if (states[i].Emitter == index) alive++;
            var drawn = index >= 0 && (mask & (1u << index)) != 0 ? 0 : alive;
            text.Append($"; \"{e.Name}\" {(_open.Contains(e.Name) ? "open" : "folded")} {(_hidden.Contains(e.Name) ? "hidden" : "visible")} particles {alive} drawn {drawn}");
        }
        return text.ToString();
    }

    private string? ExpectEmitter(string[] a)
    {
        const string Usage = "vfx expect hidden|visible|folded|open <emitter> | expect chosen <emitter>|- [main|<module>]";
        if (a.Length < 2) return Usage;
        var what = a[0].ToLowerInvariant();
        var name = a[1];
        if (what == "chosen")
        {
            var module = a.Length < 3 ? null : a[2].Equals("main", StringComparison.OrdinalIgnoreCase) ? "" : Vfx3DVocabulary.Module(a[2])?.Word ?? a[2];
            var want = name == "-" ? null : name;
            return _emitter == want && _module == (want == null ? null : module) ? null
                : $"vfx expect: chosen {(want ?? "-")} {(module == null ? "row" : module == "" ? "main" : module)}, is {(_emitter ?? "-")} {(_module == null ? "row" : _module == "" ? "main" : _module)}";
        }
        if (!Document.Parsed.Emitters.Any(e => e.Name == name)) return $"no emitter '{name}'";
        switch (what)
        {
            case "hidden" or "visible":
            {
                var hidden = what == "hidden";
                if (_hidden.Contains(name) != hidden) return $"vfx expect: '{name}' {what}, its eye says {(hidden ? "visible" : "hidden")}";
                // The playing effect's mask agrees (an emitter the preview plays: not in a broken file's new lines).
                var index = _effect == null ? -1 : Array.IndexOf(_effect.EmitterNames, name);
                if (index >= 0 && _world.IsPlaying(_handle) && ((_world.GetHiddenEmitters(_handle) & (1u << index)) != 0) != hidden)
                    return $"vfx expect: '{name}' {what} in the stack, the preview's mask 0x{_world.GetHiddenEmitters(_handle):x} says otherwise";
                return null;
            }
            case "folded" or "open":
                return _open.Contains(name) == (what == "open") ? null : $"vfx expect: '{name}' {what}, is {(_open.Contains(name) ? "open" : "folded")}";
        }
        return Usage;
    }
}
