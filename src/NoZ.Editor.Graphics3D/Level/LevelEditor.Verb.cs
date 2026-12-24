//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The level editor's script verb (agents, tests; window pixels as the script's mouse steps):
//
//    level list | info                              the objects (kind, name, asset, position) /
//                                                   counts, selection, active, modified, undo
//    level select <a,b,..>|all|none [add]           by name (the last one active)
//    level add <item> <x> <y> <z> [yaw] [k=v ..]    as the add browser's pick (a piece's name,
//                                                   entity:<asset>, clip:<kind>, a described marker
//                                                   kind's id (marker:<kind>), marker, light); no
//                                                   yaw: a kind that wants something ahead turns to it
//    level move <name> <x> <y> <z>                  where it is (one undo step)
//    level rotate <name> <yaw> | rotate <name> <x> <y> <z>
//    level remove <a,b,..>
//    level set <name> <field> <values..>            position|yaw|rotation|scale|size|color|radius|
//                                                   intensity|flicker|name|type|kind|collide|prop
//                                                   <key> <value>
//    level choose <name> <key> <value>              a described marker's property from its list, as
//                                                   the inspector's (LevelMarkerKinds)
//    level duplicate <a,b,..>                       copies (no move)
//    level snap 0|1                                 the magnet
//    level world 0|1                                Material Preview lit by the level's
//                                                   environment (the Scene World toggle)
//    level hide <a,b,..> | reveal
//    level clickon <name> [shift]                   a click where the object shows (its bounds'
//                                                   centre): picks what is there, as a click
//    level where <name>                             logs that window pixel
//    level waitpick                                 until queued picks are done
//    level expect node <name> position <x> <y> <z> [tolerance] | expect node <name> yaw <deg>
//          | expect node <name> prop <key> <value>|none | expect node <name> marker <kind>|unknown|plain
//          | expect selected <n> | expect active <name>|none | expect modified|unmodified
//          | expect exists|missing <name> | expect count <n>
//    level bake [draft] | bake cancel | bake state  the light bake, as the inspector's buttons (the
//                                                   file as last saved, on a worker)
//    level bake wait                                until it is done and checked
//    level expect bake current|stale|missing|baking
//    level camera look|place|expect ...             the picture camera (LevelEditor.Camera.cs)
//    level expect canonical|pieces                  exact write-back or successful piece imports
//    level effects [reload|expect ok|<playing>]     preview, also behind a nested mesh
//    level shots <axis>|all|view|eye|marker ...     where a shot stops and nothing is drawn
//                                                   (LevelEditor.Shots.cs); recheck: through an eye,
//                                                   each gap once more from close
//    level write <file>                             the text as Ctrl+S would write it
//    level tab                                      as the Tab key: in the level, opens the
//                                                   active placed mesh or entity nested in its
//                                                   placement (else leaves); in an editor nested
//                                                   over the level, closes it (that editor's Tab)
//    level expect nested <name>|none                the placement nested over the level (from
//                                                   the level or the editor over it)
//    level expect outline <name> selected|active|none | expect outline count <n>
//                                                   this frame's outline (LevelEditor.Outline.cs):
//                                                   an object's mark, how many are outlined
//

using System.Globalization;
using System.Numerics;
using System.Text;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class LevelEditor
{
    private static LevelEditor? _verbEditor;
    private static bool _verbRegistered;

    private const string VerbUsage = "level: list | info | effects [reload|expect ok|<playing>] | select <names>|all|none [add] | add <item> x y z [yaw] [k=v..] | move <name> x y z | open <name> (its mesh nested, in place) | tab | expect nested <name>|none | expect outline <name> selected|active|none|count <n> | " +
        "clearance around <name>|box <min xyz> <max xyz> [margin] [names] [expect-clear] | " +
        "seams ... | support ... | shots ... (each alone prints its own) | " +
        "rotate <name> <yaw>|<x y z> | remove <names> | set <name> <field> <values> | choose <name> <key> <value> | duplicate <names> | snap 0|1 | world 0|1 | hide <names> | reveal | " +
        "clickon <name> [shift] | where <name> | waitpick | expect node <name> position x y z [tol]|yaw <deg>|prop <key> <value>|none|marker <kind>|unknown|plain | expect selected <n> | " +
        "expect active <name>|none | expect modified|unmodified|canonical|pieces | expect exists|missing <name> | expect count <n> | bake [draft]|cancel|state|wait | camera look|place|expect <x y z pitch yaw> [tol] | expect bake current|stale|missing|baking | write <file>";

    private void RegisterVerb()
    {
        _verbEditor = this;
        if (_verbRegistered) return;
        _verbRegistered = true;
        EditorAutomation.RegisterVerb("level", RunVerb);
    }

    public static string Vec(Vector3 v) => string.Create(CultureInfo.InvariantCulture, $"({v.X:0.####},{v.Y:0.####},{v.Z:0.####})");
    private static float Float(string text) => float.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
    private static string[] Names(string text) => text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string? RunVerb(string[] args)
    {
        var editor = _verbEditor;
        // A nested mesh draws its own particles. Report only what remains in the level.
        if (args.Length >= 2 && args[1] == "effects")
        {
            var level = Workspace.NestedChain.OfType<LevelEditor>().LastOrDefault() ?? Workspace.ActiveEditor as LevelEditor;
            if (level == null) return "level: open a level or a mesh in a level";
            if (args is [_, _, "reload"])
            {
                // A command-line import replaces the files outside Project.OnExported.
                level.ResetEffectPreview();
                EditorAutomation.Insert("frames 2");
                return null;
            }
            var fx = level._effects;
            var status = "level effects: " + (fx?.Describe() ?? "0/0 playing, 0 particles and trails, 0 dropped");
            Log.Info(status);
            if (args.Length == 2) return null;
            if (args is [_, _, "expect", "ok"]) return fx?.HasProblems == true ? status : null;
            if (args.Length != 4 || args[2] != "expect" || !int.TryParse(args[3], out var expected))
                return "level effects [reload|expect ok|<playing>]";
            return (fx?.Playing ?? 0) == expected && fx?.HasProblems != true ? null : $"{status}, expected {expected} playing with all assets";
        }
        // Tab and what is nested work from the editor nested over the level too.
        if (args is [_, "tab"] || args is [_, "expect", "nested", _])
        {
            var level = Workspace.NestedChain.OfType<LevelEditor>().LastOrDefault();
            if (level == null) return "level: no level editor is open (open a .level)";
            if (args[1] == "expect")
            {
                var nested = level.NestedObject ?? "none";
                return nested == args[3] ? null : $"level: expected {args[3]} nested over the level, is {nested}";
            }
            if (Workspace.ActiveEditor == level) level.TabKey();
            else if (Workspace.ActiveEditor?.Commands?.FirstOrDefault(c => c.Name == "Exit Edit Mode") is { } exit) exit.Handler();
            else Workspace.EndEdit();
            EditorAutomation.Insert("frames 4");
            return null;
        }
        if (editor == null || Workspace.ActiveEditor != editor) return "level: no level editor is open (open a .level)";
        if (args.Length < 2) return VerbUsage;
        try
        {
            return editor.Verb(args);
        }
        catch (FormatException e)
        {
            return $"level: {e.Message}";
        }
    }

    private string? Verb(string[] args)
    {
        Table();
        switch (args[1].ToLowerInvariant())
        {
            case "clearance": return CheckClearance(args);
            case "seams": return CheckSeams(args);
            case "support": return CheckSupport(args);
            case "shots": return CheckShots(args);
            case "list":
            {
                var text = new StringBuilder("level:");
                foreach (var obj in _objects)
                    text.Append($"\n  {obj.Kind.ToString().ToLowerInvariant()} {obj.Name}{(obj.Asset.Length > 0 ? " " + obj.Asset : "")}{(LevelMarkerKinds.Project.Family(obj) != null ? " " + MarkerState(obj) : "")} {(obj.IsGroup ? "" : Vec(obj.Position))}{(IsSelected(obj) ? " selected" : "")}{(IsActive(obj) ? " active" : "")}");
                Log.Info(text.ToString());
                return null;
            }
            case "open" when args.Length > 2:
                if (!OpenPlacement(args[2])) return $"level: open: no placed mesh or document `{args[2]}`";
                EditorAutomation.Insert("frames 4");
                return null;
            case "info":
                Log.Info($"level: {Describe()}; document {(_document.IsModified ? "modified" : "not modified")}, undo {(Undo.CanUndo ? "yes" : "no")}, redo {(Undo.CanRedo ? "yes" : "no")}, " +
                         $"selection [{string.Join(",", _document.Selected.OrderBy(n => n, StringComparer.Ordinal))}], picks {_picksDone} (last {_lastPick}), " +
                         $"transform {(View.IsTransforming ? View.Transform.HeaderText : "idle")}, last {View.Transform.LastText}, picking {(PicksOnGpu ? "gpu pass" : "projected")}");
                return null;
            case "select" when args.Length > 2:
            {
                var add = args.Length > 3 && args[3] == "add";
                switch (args[2])
                {
                    case "all": SelectAll(); return null;
                    case "none": SetSelection([], null); return null;
                }
                var names = Names(args[2]);
                foreach (var n in names)
                    if (Find(n) == null) return $"level: no object `{n}`";
                SetSelection(add ? _document.Selected.Concat(names) : names, names[^1]);
                return null;
            }
            case "add" when args.Length > 5:
            {
                var item = ResolveItem(args[2]);
                if (item == null) return $"level: nothing to add called `{args[2]}`";
                var at = new Vector3(Float(args[3]), Float(args[4]), Float(args[5]));
                float? yaw = null;
                var props = new List<KdlProperty>();
                for (var i = 6; i < args.Length; i++)
                {
                    var eq = args[i].IndexOf('=');
                    if (eq > 0) props.Add(new KdlProperty(args[i][..eq], LevelEdit.ParseValue(args[i][(eq + 1)..])));
                    else yaw = Float(args[i]);
                }
                return AddObject(item, at, yaw, props) == null ? $"level: can't add `{args[2]}`" : null;
            }
            case "move" when args.Length > 5:
            {
                if (Find(args[2]) is not { IsGroup: false } obj) return $"level: no placed object `{args[2]}`";
                Undo.Record(_document);
                obj.Position = LevelEdit.RoundPosition(new Vector3(Float(args[3]), Float(args[4]), Float(args[5])));
                Changed();
                return null;
            }
            case "rotate" when args.Length > 3:
            {
                if (Find(args[2]) is not { IsGroup: false } obj) return $"level: no placed object `{args[2]}`";
                Undo.Record(_document);
                if (args.Length > 5)
                {
                    obj.Rotation = new Vector3(LevelEdit.NormalizeDegrees(Float(args[3])), LevelEdit.NormalizeDegrees(Float(args[4])), LevelEdit.NormalizeDegrees(Float(args[5])));
                    obj.Yaw = 0f;
                }
                else
                {
                    obj.Yaw = LevelEdit.NormalizeDegrees(Float(args[3]));
                    obj.Rotation = null;
                }
                Changed();
                return null;
            }
            case "remove" when args.Length > 2:
            {
                var objs = new List<LevelObject>();
                foreach (var n in Names(args[2]))
                {
                    if (Find(n) is not { } o) return $"level: no object `{n}`";
                    objs.Add(o);
                }
                Undo.Record(_document);
                LevelEdit.Remove(Level, objs);
                _document.Selected.ExceptWith(objs.Select(o => o.Name));
                if (_document.Active != null && !_document.Selected.Contains(_document.Active)) _document.Active = null;
                Changed();
                return null;
            }
            case "duplicate" when args.Length > 2:
            {
                var objs = new List<LevelObject>();
                foreach (var n in Names(args[2]))
                {
                    if (Find(n) is not { } o) return $"level: no object `{n}`";
                    objs.Add(o);
                }
                Undo.Record(_document);
                var copies = LevelEdit.Duplicate(Level, objs);
                _document.Selected.Clear();
                foreach (var c in copies) _document.Selected.Add(c.Name);
                _document.Active = copies[^1].Name;
                Changed();
                Log.Info($"level: duplicated as {string.Join(", ", copies.Select(c => c.Name))}");
                return null;
            }
            case "set" when args.Length > 4:
                return Set(args);
            case "choose" when args.Length > 4:
            {
                if (Find(args[2]) is not { } obj) return $"level: no object `{args[2]}`";
                if (LevelMarkerKinds.Project.Family(obj) is not { } family) return $"level: `{obj.Name}` isn't a marker editor.cfg [{LevelMarkerKinds.Section}] describes";
                var choices = LevelMarkerKinds.Project.Properties(family).Find(p => p.Key == args[3]).Choices;
                if (choices == null || !choices.Contains(args[4])) return $"level: `{obj.Name}` has no choice {args[3]}={args[4]} ({string.Join(", ", choices ?? [])})";
                return Choose(obj.Name, args[3], args[4]) ? null : $"level: `{obj.Name}` already has {args[3]}={args[4]}";
            }
            case "snap" when args.Length > 2:
                _snapOn = args[2] != "0";
                return null;
            case "world" when args.Length > 2:
                View.SceneWorld = args[2] != "0";
                if (View.SceneWorld && View.Shading != View3DShading.Material) View.SetShading(View3DShading.Material);
                return null;
            case "hide" when args.Length > 2:
                foreach (var n in Names(args[2])) _hidden.Add(n);
                _version++;
                return null;
            case "reveal":
                Reveal();
                return null;
            case "clickon" or "where" when args.Length > 2:
            {
                if (Find(args[2]) is not { IsGroup: false } obj) return $"level: no placed object `{args[2]}`";
                var (min, max) = WorldBounds(obj);
                var centre = obj.Kind is LevelObjectKind.Light or LevelObjectKind.Marker ? obj.Position : (min + max) * 0.5f;
                if (!View.Project(centre, out var pixel)) return $"level: `{obj.Name}` is behind the eye";
                if (args[1] == "clickon")
                {
                    _picks.Add(new PickRequest(PickKind.Click, pixel, pixel, BoxOp.Set, args.Length > 3 && args[3] == "shift"));
                    return null;
                }
                var window = View.ViewToWindow(pixel);
                Log.Info(FormattableString.Invariant($"level: {obj.Name} at {window.X:0.#} {window.Y:0.#}"));
                return null;
            }
            case "waitpick":
                if (IsPicking || _pressButton != InputCode.None) EditorAutomation.Insert("frames 1", "level waitpick");
                return null;
            case "bake":
                return BakeVerb(args);
            case "camera":
                return CameraVerb(args);
            case "expect" when args.Length > 2:
                return Expect(args);
            case "write" when args.Length > 2:
            {
                var path = Path.IsPathRooted(args[2]) ? args[2] : Path.Combine(Project.Path, args[2]);
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                File.WriteAllText(path, Level.Write());
                Log.Info($"level: wrote {path}");
                return null;
            }
        }
        return VerbUsage;
    }

    // What a marker is to the project: its kind's id, `unknown` (described, but none of its kinds)
    // or `plain`.
    private static string MarkerState(LevelObject obj) =>
        LevelMarkerKinds.Project.KindOf(obj)?.Id ?? (LevelMarkerKinds.Project.Family(obj) != null ? "unknown" : "plain");

    // An add item by a script's name: a piece (or library/piece), entity:<asset>, clip:<kind>,
    // a described marker kind (marker:<kind>), marker, light.
    private static string? ResolveItem(string name)
    {
        var items = AddItems();
        foreach (var candidate in new[] { name, PiecePrefix + name, EntityPrefix + name, ClipPrefix + name, MarkerPrefix + name })
            if (items.Contains(candidate)) return candidate;
        return null;
    }

    private string? Set(string[] args)
    {
        if (Find(args[2]) is not { } obj) return $"level: no object `{args[2]}`";
        var field = args[3].ToLowerInvariant();
        Vector3 V(int at) => new(Float(args[at]), Float(args[at + 1]), Float(args[at + 2]));
        Undo.Record(_document);
        switch (field)
        {
            case "position" when args.Length > 6: obj.Position = LevelEdit.RoundPosition(V(4)); break;
            case "yaw": obj.Yaw = LevelEdit.NormalizeDegrees(Float(args[4])); obj.Rotation = null; break;
            case "rotation" when args.Length > 6: obj.Rotation = V(4); obj.Yaw = 0f; break;
            case "scale": obj.Scale = args.Length > 6 ? V(4) : new Vector3(Float(args[4])); break;
            case "size" when args.Length > 6: obj.Size = V(4); break;
            case "color" when args.Length > 6: obj.Color = V(4); break;
            case "radius": obj.Radius = Float(args[4]); break;
            case "intensity": obj.Intensity = Float(args[4]); break;
            case "flicker": obj.Flicker = Float(args[4]); break;
            case "type": obj.MarkerType = args[4].ToLowerInvariant(); break;
            case "collide": obj.Collide = args[4] is "1" or "true"; break;
            case "kind":
                if (LevelFile.ParseClipKind(args[4]) is not { } kind) { Undo.Cancel(); return $"level: unknown clip kind `{args[4]}`"; }
                obj.ClipKind = kind;
                break;
            case "name":
                Undo.Cancel();
                return Rename(obj, args[4]) ? null : $"level: can't rename `{obj.Name}` to `{args[4]}`";
            case "prop" when args.Length > 5:
                obj.Props.RemoveAll(p => p.Name == args[4]);
                obj.Props.Add(new KdlProperty(args[4], LevelEdit.ParseValue(string.Join(' ', args.Skip(5)))));
                break;
            default:
                Undo.Cancel();
                return $"level: set {field}: unknown field or missing values";
        }
        Changed();
        return null;
    }

    private string? Expect(string[] args)
    {
        switch (args[2].ToLowerInvariant())
        {
            case "node" when args.Length > 4:
            {
                if (Find(args[3]) is not { } obj) return $"level: expected `{args[3]}`, there is none";
                switch (args[4])
                {
                    case "position" when args.Length > 7:
                    {
                        var want = new Vector3(Float(args[5]), Float(args[6]), Float(args[7]));
                        var tolerance = args.Length > 8 ? Float(args[8]) : 1e-4f;
                        return Vector3.Distance(obj.Position, want) <= tolerance ? null : $"level: expected {obj.Name} at {Vec(want)}, is at {Vec(obj.Position)}";
                    }
                    case "yaw" when args.Length > 5:
                    {
                        var want = LevelEdit.NormalizeDegrees(Float(args[5]));
                        return obj.Rotation == null && MathF.Abs(obj.Yaw - want) < 1e-3f ? null : $"level: expected {obj.Name} yaw {want}, is yaw {obj.Yaw} rotation {(obj.Rotation is { } r ? Vec(r) : "none")}";
                    }
                    case "prop" when args.Length > 6:
                    {
                        var value = LevelMarkerKinds.Property(obj, args[5]) ?? "none";
                        return value == args[6] ? null : $"level: expected {obj.Name} {args[5]}={args[6]}, is {value}";
                    }
                    case "marker" when args.Length > 5:
                        return MarkerState(obj) == args[5] ? null : $"level: expected {obj.Name} to be a {args[5]} marker, is {MarkerState(obj)}";
                }
                return VerbUsage;
            }
            case "outline" when args is [_, _, _, "count", _]:
            {
                var want = int.Parse(args[4], CultureInfo.InvariantCulture);
                return _outlineSelected == want ? null : $"level: expected {want} outlined, are {_outlineSelected} (of {_outlineObjects} meshes in the mask)";
            }
            case "outline" when args.Length > 4:
            {
                if (Find(args[3]) is not { } obj) return $"level: expected `{args[3]}`, there is none";
                var mark = OutlineMark(obj);
                var drawn = OutlineShown;
                var state = !drawn || mark == Outline3D.None ? "none" : mark == Outline3D.Active ? "active" : "selected";
                return state == args[4] ? null : $"level: expected {obj.Name}'s outline {args[4]}, is {state}";
            }
            case "selected" when args.Length > 3:
                return _document.Selected.Count == int.Parse(args[3], CultureInfo.InvariantCulture) ? null : $"level: expected {args[3]} selected, are {_document.Selected.Count} ({string.Join(",", _document.Selected)})";
            case "active" when args.Length > 3:
                return (_document.Active ?? "none") == args[3] ? null : $"level: expected active {args[3]}, is {_document.Active ?? "none"}";
            case "bake" when args.Length > 3:
                return ExpectBake(args[3].ToLowerInvariant());
            case "modified":
                return _document.IsModified ? null : "level: expected the document modified";
            case "unmodified":
                return _document.IsModified ? "level: expected the document not modified" : null;
            case "canonical":
            {
                if (Level.Diagnostics.Count > 0) return "level: " + Level.Diagnostics[0];
                var source = File.ReadAllText(_document.Path);
                var written = Level.Write();
                if (source == written) return null;
                var line = 1;
                for (var i = 0; i < source.Length && i < written.Length && source[i] == written[i]; i++)
                    if (source[i] == '\n') line++;
                return $"level: {_document.Name} differs from its saved file at line {line}. Use level write <temp-file> to compare.";
            }
            case "pieces":
            {
                // Include hidden pieces too. A collision-only piece has no render mesh.
                foreach (var obj in _objects)
                {
                    if (obj.Kind != LevelObjectKind.Mesh) continue;
                    var piece = _scene.Piece(obj);
                    if (piece.Problem != null) return $"level: {obj.Name} ({piece.Asset}): {piece.Problem}";
                }
                if (_scene.IsLoading) EditorAutomation.Insert("wait 0.1", "level expect pieces");
                return null;
            }
            case "exists" when args.Length > 3:
                return Find(args[3]) != null ? null : $"level: expected `{args[3]}` to exist";
            case "missing" when args.Length > 3:
                return Find(args[3]) == null ? null : $"level: expected no `{args[3]}`";
            case "count" when args.Length > 3:
            {
                var count = _objects.Count(o => !o.IsGroup);
                return count == int.Parse(args[3], CultureInfo.InvariantCulture) ? null : $"level: expected {args[3]} objects, are {count}";
            }
        }
        return VerbUsage;
    }
}
