//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A `.vfx3d` file as data: its emitters, each with the settings the file says (by place and
//  word, values kept whole: keys, tangents, gradient keys), the modules it writes, its bursts and
//  sub-emitters. Parse reads and checks the text (every error with its line and column), ToText
//  writes it back in the vocabulary's order, Bake makes the runtime asset's tables.
//
//      version 1                           // optional
//      previewRadius 2                     // the editor's preview camera distance (m)
//      emitter "sparks" {
//          duration 1                      // the emitter's own lines and start values
//          looping #false
//          startSpeed 4 .. 9
//          emission {                      // a module: in use by being written
//              rateOverTime 0
//              burst { time 0; count 30 .. 40 }
//          }
//          shape { shapeType hemisphere; radius 0.05 }
//          subEmitters { death "smoke" { inherit color; emitProbability 0.3 } }
//          renderer { renderMode stretchedBillboard; blend additive }
//      }
//
//  Unsaid settings are Unity's defaults (the vocabulary's Default column).
//

using System.Numerics;
using System.Text;

namespace NoZ.Editor.Graphics3D;

public sealed class Vfx3DBurstSource
{
    public float Time;
    public int CountMin = 30, CountMax = 30;
    public bool CountRange;                 // written `a .. b` (Unity: Random Between Two Constants)
    public bool CountByStrength;            // written `byStrength a .. b`: the play's strength picks (NoZ's)
    public int Cycles = 1;
    public float Interval = 0.01f, Probability = 1f;
    public int Line, Column;
}

public sealed class Vfx3DSubEmitterSource
{
    public VfxSubEmitterType3D Type;
    public string Emitter = "";
    public VfxInherit3D Inherit;
    public float Probability = 1f;
    public int Line, Column;
}

// A collision plane (Collision, type planes): Unity's are Transforms; ours a position and a
// rotation in the effect's space, the plane's normal its +Y (unsaid: the effect's ground, y 0).
public sealed class Vfx3DPlaneSource
{
    public Vector3 Position;
    public Vector3 Rotation;                // degrees x y z
    public int Line, Column;

    public Vector3 Normal => Vector3.Transform(Vector3.UnitY, VfxMath3D.Euler(Rotation));
}

public sealed class Vfx3DModuleSource
{
    public required string Word;
    public bool Enabled = true;
    public int Line, Column;
}

public sealed class Vfx3DEmitterSource
{
    public string Name = "";
    public int Line, Column;
    public readonly List<(Vfx3DTerm Term, Vfx3DValue Value)> Settings = [];
    public readonly List<Vfx3DModuleSource> Modules = [];
    public readonly List<Vfx3DBurstSource> Bursts = [];
    public readonly List<Vfx3DSubEmitterSource> SubEmitters = [];
    public readonly List<Vfx3DPlaneSource> Planes = [];

    public Vfx3DValue? Get(string place, string word) =>
        Settings.FirstOrDefault(s => s.Term.Place == place && string.Equals(s.Term.Word, word, StringComparison.OrdinalIgnoreCase)).Value;

    public void Set(Vfx3DTerm term, Vfx3DValue value)
    {
        var i = Settings.FindIndex(s => s.Term == term);
        if (i >= 0) Settings[i] = (term, value);
        else Settings.Add((term, value));
        if (term.Place != Vfx3DVocabulary.Emitter) Module(term.Place);
    }

    public void Remove(Vfx3DTerm term) => Settings.RemoveAll(s => s.Term == term);

    public Vfx3DModuleSource Module(string word)
    {
        var m = Modules.FirstOrDefault(m => string.Equals(m.Word, word, StringComparison.OrdinalIgnoreCase));
        if (m != null) return m;
        m = new Vfx3DModuleSource { Word = Vfx3DVocabulary.Module(word)?.Word ?? word };
        Modules.Add(m);
        return m;
    }

    public bool Uses(Vfx3DModule module)
    {
        var m = Modules.FirstOrDefault(x => x.Word == module.Word);
        return m != null ? m.Enabled : module.OnUnlessSaid;
    }

    // Whether it plays otherwise with another strength.
    public bool ByStrength => Settings.Any(s => s.Value.ByStrength) || Bursts.Any(b => b.CountByStrength);

    // Texture names it uses (renderer and trail).
    public IEnumerable<string> TextureNames()
    {
        foreach (var (term, value) in Settings)
            if (term.Kind == Vfx3DKind.Texture && !string.IsNullOrEmpty(value.Text)) yield return value.Text;
    }

    public IEnumerable<string> MeshNames()
    {
        foreach (var (term, value) in Settings)
            if (term.Kind == Vfx3DKind.Mesh && !string.IsNullOrEmpty(value.Text)) yield return value.Text;
    }
}

public sealed class Vfx3DSource
{
    public const int FormatVersion = 1;

    public float PreviewRadius = 2f;
    public readonly List<Vfx3DEmitterSource> Emitters = [];

    public bool ByStrength => Emitters.Any(e => e.ByStrength);

    public static Vfx3DSource Default()
    {
        var source = new Vfx3DSource();
        source.Emitters.Add(new Vfx3DEmitterSource { Name = "emitter" });    // not "main": that is a row of its own
        return source;
    }

    // ---- reading ----

    public static Vfx3DSource Parse(string text)
    {
        var errors = new List<Vfx3DDiagnostic>();
        var source = Parse(text, errors);
        if (errors.Count > 0) throw new Vfx3DException(errors);
        return source;
    }

    public static Vfx3DSource Parse(string text, List<Vfx3DDiagnostic> errors)
    {
        var source = new Vfx3DSource();
        var entries = Vfx3DText.Parse(text, errors);
        foreach (var entry in entries)
        {
            switch (entry.Name.ToLowerInvariant())
            {
                case "version":
                    if (entry.Values.Count != 1 || entry.Values[0].Kind != Vfx3DTokenKind.Number) Vfx3DValues.Error(errors, entry, "`version` takes a number");
                    else if ((int)entry.Values[0].Number != FormatVersion) Vfx3DValues.Error(errors, entry, $"version {entry.Values[0].Text} is not supported (this editor reads version {FormatVersion})");
                    break;
                case "previewradius":
                    if (entry.Values.Count != 1 || entry.Values[0].Kind != Vfx3DTokenKind.Number || entry.Values[0].Number <= 0f)
                        Vfx3DValues.Error(errors, entry, "`previewRadius` takes a number above 0 (meters)");
                    else source.PreviewRadius = entry.Values[0].Number;
                    break;
                case "emitter":
                    ReadEmitter(source, entry, errors);
                    break;
                default:
                    Vfx3DValues.Error(errors, entry, $"unknown `{entry.Name}`: a file holds `version`, `previewRadius` and `emitter \"name\" {{ ... }}` blocks");
                    break;
            }
        }
        if (source.Emitters.Count == 0 && errors.Count == 0) errors.Add(new(1, 1, "no emitters: add `emitter \"name\" { ... }`"));
        if (source.Emitters.Count > Vfx3D.MaxEmitters) errors.Add(new(source.Emitters[Vfx3D.MaxEmitters].Line, source.Emitters[Vfx3D.MaxEmitters].Column, $"at most {Vfx3D.MaxEmitters} emitters"));

        // Sub-emitters name emitters of this file; an emitter can't start itself.
        foreach (var emitter in source.Emitters)
            foreach (var sub in emitter.SubEmitters)
            {
                var target = source.Emitters.FirstOrDefault(e => e.Name == sub.Emitter);
                if (target == null) errors.Add(new(sub.Line, sub.Column, $"no emitter named \"{sub.Emitter}\" in this file"));
                else if (target == emitter) errors.Add(new(sub.Line, sub.Column, $"\"{sub.Emitter}\" can't be its own sub-emitter"));
            }
        errors.Sort((a, b) => a.Line != b.Line ? a.Line.CompareTo(b.Line) : a.Column.CompareTo(b.Column));
        return source;
    }

    private static void ReadEmitter(Vfx3DSource source, Vfx3DEntry entry, List<Vfx3DDiagnostic> errors)
    {
        if (entry.Values.Count != 1 || entry.Values[0].Kind != Vfx3DTokenKind.String || string.IsNullOrWhiteSpace(entry.Values[0].Text))
        {
            Vfx3DValues.Error(errors, entry, "an emitter is `emitter \"name\" { ... }`");
            return;
        }
        var emitter = new Vfx3DEmitterSource { Name = entry.Values[0].Text, Line = entry.Line, Column = entry.Column };
        if (source.Emitters.Any(e => e.Name == emitter.Name)) Vfx3DValues.Error(errors, entry, $"there is already an emitter named \"{emitter.Name}\"");
        source.Emitters.Add(emitter);
        if (entry.Children == null) return;

        foreach (var child in entry.Children)
        {
            var module = Vfx3DVocabulary.Module(child.Name);
            if (module != null)
            {
                ReadModule(emitter, module, child, errors);
                continue;
            }
            ReadSetting(emitter, Vfx3DVocabulary.Emitter, child, errors);
        }
    }

    private static void ReadModule(Vfx3DEmitterSource emitter, Vfx3DModule module, Vfx3DEntry entry, List<Vfx3DDiagnostic> errors)
    {
        if (emitter.Modules.Any(m => m.Word == module.Word)) Vfx3DValues.Error(errors, entry, $"`{module.Word}` is written twice");
        var m = emitter.Module(module.Word);
        m.Line = entry.Line;
        m.Column = entry.Column;
        if (entry.Values.Count > 0) Vfx3DValues.Error(errors, entry, $"`{module.Word}` is a block: `{module.Word} {{ ... }}`");
        if (entry.Children == null) return;
        foreach (var child in entry.Children)
        {
            if (string.Equals(child.Name, "enabled", StringComparison.OrdinalIgnoreCase))
            {
                if (child.Values.Count == 1 && child.Values[0].Kind == Vfx3DTokenKind.Bool) m.Enabled = child.Values[0].Number != 0;
                else Vfx3DValues.Error(errors, child, "`enabled` takes #true or #false");
                continue;
            }
            if (module.Word == Vfx3DVocabulary.Emission && string.Equals(child.Name, "burst", StringComparison.OrdinalIgnoreCase))
            {
                ReadBurst(emitter, child, errors);
                continue;
            }
            if (module.Word == Vfx3DVocabulary.SubEmitters)
            {
                ReadSubEmitter(emitter, child, errors);
                continue;
            }
            if (module.Word == Vfx3DVocabulary.Collision && string.Equals(child.Name, "plane", StringComparison.OrdinalIgnoreCase))
            {
                ReadPlane(emitter, child, errors);
                continue;
            }
            ReadSetting(emitter, module.Word, child, errors);
        }
    }

    private static void ReadSetting(Vfx3DEmitterSource emitter, string place, Vfx3DEntry entry, List<Vfx3DDiagnostic> errors)
    {
        var term = Vfx3DVocabulary.Term(place, entry.Name);
        if (term == null)
        {
            var where = place == Vfx3DVocabulary.Emitter ? "an emitter" : $"`{place}`";
            if (Vfx3DVocabulary.NotYet.Contains(entry.Name))
                Vfx3DValues.Error(errors, entry, $"`{entry.Name}` (Unity's) is not supported yet");
            else
            {
                var elsewhere = Vfx3DVocabulary.Terms.FirstOrDefault(t => string.Equals(t.Word, entry.Name, StringComparison.OrdinalIgnoreCase));
                var hint = elsewhere != null
                    ? elsewhere.Place == Vfx3DVocabulary.Emitter ? $": it belongs on the emitter's own lines" : $": it belongs in `{elsewhere.Place} {{ }}`"
                    : Suggest(place, entry.Name) is { } near ? $": did you mean `{near}`?" : "";
                Vfx3DValues.Error(errors, entry, $"unknown setting `{entry.Name}` in {where}{hint}");
            }
            return;
        }
        if (emitter.Settings.Any(s => s.Term == term))
            Vfx3DValues.Error(errors, entry, $"`{entry.Name}` is set twice");
        var value = ReadValue(term, entry, errors);
        if (value != null) emitter.Set(term, value);
    }

    private static string? Suggest(string place, string word)
    {
        string? best = null;
        var bestDistance = 3;
        foreach (var term in Vfx3DVocabulary.Of(place))
        {
            var d = Distance(term.Word.ToLowerInvariant(), word.ToLowerInvariant());
            if (d < bestDistance) { bestDistance = d; best = term.Word; }
        }
        return best;
    }

    private static int Distance(string a, string b)
    {
        var row = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) row[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            var previous = row[0];
            row[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var current = row[j];
                row[j] = Math.Min(Math.Min(row[j] + 1, row[j - 1] + 1), previous + (a[i - 1] == b[j - 1] ? 0 : 1));
                previous = current;
            }
        }
        return row[b.Length];
    }

    public static Vfx3DValue? ReadValue(Vfx3DTerm term, Vfx3DEntry entry, List<Vfx3DDiagnostic> errors)
    {
        if (entry.Properties.Count > 0 && term.Kind is not (Vfx3DKind.Curve or Vfx3DKind.Color))
            Vfx3DValues.Error(errors, entry, $"`{entry.Name}` takes no `name=` properties");
        var v = entry.Values;
        var value = new Vfx3DValue { Line = entry.Line, Column = entry.Column };
        switch (term.Kind)
        {
            case Vfx3DKind.Curve:
            {
                var curve = Vfx3DValues.ReadCurve(entry, errors);
                if (curve == null) return null;
                if (curve.Kind is Vfx3DValueKind.Number or Vfx3DValueKind.Range && (curve.A < term.Min || curve.B < term.Min))
                    Vfx3DValues.Error(errors, entry, $"`{entry.Name}` can't be below {Vfx3DText.Number(term.Min)}");
                if (term.Curve == VfxCurveId3D.StartDelay && curve.IsCurveKind())
                    Vfx3DValues.Error(errors, entry, "`startDelay` takes a number or a range (not a curve)");
                return curve;
            }
            case Vfx3DKind.Color:
                return Vfx3DValues.ReadColor(entry, errors);
            case Vfx3DKind.Float:
            case Vfx3DKind.Int:
                if (v.Count != 1 || v[0].Kind != Vfx3DTokenKind.Number || entry.Children != null)
                {
                    Vfx3DValues.Error(errors, entry, $"`{entry.Name}` takes one number{(v.Count == 3 && v[1].Kind == Vfx3DTokenKind.Range ? " (not a range)" : "")}");
                    return null;
                }
                value.Kind = Vfx3DValueKind.Number;
                value.A = value.B = v[0].Number;
                if (term.Kind == Vfx3DKind.Int && value.A != MathF.Round(value.A)) Vfx3DValues.Error(errors, entry, $"`{entry.Name}` takes a whole number");
                if (value.A < term.Min || value.A > term.Max)
                    Vfx3DValues.Error(errors, entry, $"`{entry.Name}` {v[0].Text} is outside {Range(term)}");
                return value;
            case Vfx3DKind.Bool:
                if (v.Count != 1 || v[0].Kind != Vfx3DTokenKind.Bool)
                {
                    Vfx3DValues.Error(errors, entry, $"`{entry.Name}` takes #true or #false");
                    return null;
                }
                value.Kind = Vfx3DValueKind.Bool;
                value.Bool = v[0].Number != 0;
                return value;
            case Vfx3DKind.Enum:
            {
                var index = v.Count == 1 && v[0].Kind == Vfx3DTokenKind.Word ? Array.FindIndex(term.Options, o => string.Equals(o, v[0].Text, StringComparison.OrdinalIgnoreCase)) : -1;
                if (index < 0)
                {
                    var notYet = v.Count == 1 && term.Word is "mode" && term.Place == Vfx3DVocabulary.Sheet && v[0].IsWord("sprites")
                        || term.Word == "shapeType" && v.Count == 1 && (v[0].IsWord("mesh") || v[0].IsWord("meshRenderer") || v[0].IsWord("skinnedMeshRenderer") || v[0].IsWord("sprite") || v[0].IsWord("spriteRenderer"));
                    Vfx3DValues.Error(errors, entry, notYet
                        ? $"`{entry.Name} {v[0].Text}` (Unity's) is not supported yet"
                        : $"`{entry.Name}` is one of {string.Join(", ", term.Options)}");
                    return null;
                }
                value.Kind = Vfx3DValueKind.Word;
                value.Index = index;
                value.Text = term.Options[index];
                return value;
            }
            case Vfx3DKind.Vector3:
            case Vfx3DKind.Euler:
            case Vfx3DKind.Vector2:
            {
                var count = term.Kind == Vfx3DKind.Vector2 ? 2 : 3;
                if (v.Count != count || !v.TrueForAll(t => t.Kind == Vfx3DTokenKind.Number))
                {
                    Vfx3DValues.Error(errors, entry, $"`{entry.Name}` takes {count} numbers{(term.Kind == Vfx3DKind.Euler ? " (degrees x y z)" : "")}");
                    return null;
                }
                value.Kind = Vfx3DValueKind.Numbers;
                value.Numbers = v.Select(t => t.Number).ToArray();
                return value;
            }
            case Vfx3DKind.Texture:
            case Vfx3DKind.Mesh:
                if (v.Count != 1 || v[0].Kind is not (Vfx3DTokenKind.String or Vfx3DTokenKind.Word))
                {
                    Vfx3DValues.Error(errors, entry, $"`{entry.Name}` takes an asset name: {entry.Name} \"name\"");
                    return null;
                }
                value.Kind = Vfx3DValueKind.Text;
                value.Text = v[0].Text;
                return value;
        }
        return null;
    }

    private static string Range(Vfx3DTerm term) =>
        float.IsPositiveInfinity(term.Max) ? $"{Vfx3DText.Number(term.Min)} or more" : $"{Vfx3DText.Number(term.Min)} .. {Vfx3DText.Number(term.Max)}";

    private static void ReadBurst(Vfx3DEmitterSource emitter, Vfx3DEntry entry, List<Vfx3DDiagnostic> errors)
    {
        var burst = new Vfx3DBurstSource { Line = entry.Line, Column = entry.Column };
        if (entry.Values.Count > 0 || entry.Children == null)
        {
            Vfx3DValues.Error(errors, entry, "a burst is a block: `burst { time 0; count 30; cycles 1; interval 0.01; probability 1 }`");
            return;
        }
        foreach (var child in entry.Children)
        {
            var v = child.Values;
            bool Number(out float n)
            {
                n = 0f;
                if (v.Count == 1 && v[0].Kind == Vfx3DTokenKind.Number) { n = v[0].Number; return true; }
                Vfx3DValues.Error(errors, child, $"`{child.Name}` takes a number");
                return false;
            }
            switch (child.Name.ToLowerInvariant())
            {
                case "time":
                    if (Number(out var time)) { if (time < 0f) Vfx3DValues.Error(errors, child, "`time` can't be below 0"); burst.Time = time; }
                    break;
                case "count":
                    var by = v.Count == 4 && v[0].IsWord("byStrength");
                    if (by) v = v.GetRange(1, 3);
                    if (v.Count == 1 && v[0].Kind == Vfx3DTokenKind.Number) burst.CountMin = burst.CountMax = (int)v[0].Number;
                    else if (v.Count == 3 && v[0].Kind == Vfx3DTokenKind.Number && v[1].Kind == Vfx3DTokenKind.Range && v[2].Kind == Vfx3DTokenKind.Number)
                    {
                        burst.CountMin = (int)v[0].Number;
                        burst.CountMax = (int)v[2].Number;
                        (burst.CountRange, burst.CountByStrength) = (true, by);
                    }
                    else { Vfx3DValues.Error(errors, child, "`count` takes a whole number, a range `a .. b` or `byStrength a .. b`"); break; }
                    if (burst.CountMin < 0 || burst.CountMax < burst.CountMin) Vfx3DValues.Error(errors, child, "`count` must be 0 or more, low to high");
                    break;
                case "cycles":
                    if (v.Count == 1 && v[0].IsWord("infinite")) burst.Cycles = 0;
                    else if (Number(out var cycles))
                    {
                        if (cycles < 1f || cycles != MathF.Round(cycles)) Vfx3DValues.Error(errors, child, "`cycles` takes a whole number of 1 or more, or `infinite`");
                        burst.Cycles = (int)cycles;
                    }
                    break;
                case "interval":
                    if (Number(out var interval)) { if (interval < 0.01f) Vfx3DValues.Error(errors, child, "`interval` can't be below 0.01 s"); burst.Interval = interval; }
                    break;
                case "probability":
                    if (Number(out var p)) { if (p is < 0f or > 1f) Vfx3DValues.Error(errors, child, "`probability` is 0 .. 1"); burst.Probability = p; }
                    break;
                default:
                    Vfx3DValues.Error(errors, child, $"unknown burst setting `{child.Name}` (time, count, cycles, interval, probability)");
                    break;
            }
        }
        if (emitter.Bursts.Count >= Vfx3D.MaxBursts) Vfx3DValues.Error(errors, entry, $"at most {Vfx3D.MaxBursts} bursts an emitter");
        else emitter.Bursts.Add(burst);
    }

    private static void ReadPlane(Vfx3DEmitterSource emitter, Vfx3DEntry entry, List<Vfx3DDiagnostic> errors)
    {
        var plane = new Vfx3DPlaneSource { Line = entry.Line, Column = entry.Column };
        if (entry.Values.Count > 0)
        {
            Vfx3DValues.Error(errors, entry, "a plane is a block: `plane { position 0 0 0; rotation 0 0 0 }` (its normal is its +Y)");
            return;
        }
        foreach (var child in entry.Children ?? [])
        {
            var v = child.Values;
            var three = v.Count == 3 && v.TrueForAll(t => t.Kind == Vfx3DTokenKind.Number);
            var value = three ? new Vector3(v[0].Number, v[1].Number, v[2].Number) : Vector3.Zero;
            switch (child.Name.ToLowerInvariant())
            {
                case "position":
                    if (three) plane.Position = value;
                    else Vfx3DValues.Error(errors, child, "`position` takes 3 numbers (m, in the effect's space)");
                    break;
                case "rotation":
                    if (three) plane.Rotation = value;
                    else Vfx3DValues.Error(errors, child, "`rotation` takes 3 numbers (degrees x y z; the plane's normal is its +Y)");
                    break;
                default:
                    Vfx3DValues.Error(errors, child, $"unknown plane setting `{child.Name}` (position, rotation)");
                    break;
            }
        }
        if (emitter.Planes.Count >= Vfx3D.MaxPlanes) Vfx3DValues.Error(errors, entry, $"at most {Vfx3D.MaxPlanes} planes an emitter");
        else emitter.Planes.Add(plane);
    }

    public static string PlaneText(Vfx3DPlaneSource plane)
    {
        var parts = new List<string>();
        if (plane.Position != Vector3.Zero) parts.Add("position " + Vfx3DText.Number(plane.Position.X) + " " + Vfx3DText.Number(plane.Position.Y) + " " + Vfx3DText.Number(plane.Position.Z));
        if (plane.Rotation != Vector3.Zero) parts.Add("rotation " + Vfx3DText.Number(plane.Rotation.X) + " " + Vfx3DText.Number(plane.Rotation.Y) + " " + Vfx3DText.Number(plane.Rotation.Z));
        return parts.Count > 0 ? "plane { " + string.Join("; ", parts) + " }" : "plane { }";
    }

    private static void ReadSubEmitter(Vfx3DEmitterSource emitter, Vfx3DEntry entry, List<Vfx3DDiagnostic> errors)
    {
        VfxSubEmitterType3D type;
        if (string.Equals(entry.Name, "birth", StringComparison.OrdinalIgnoreCase)) type = VfxSubEmitterType3D.Birth;
        else if (string.Equals(entry.Name, "death", StringComparison.OrdinalIgnoreCase)) type = VfxSubEmitterType3D.Death;
        else
        {
            Vfx3DValues.Error(errors, entry, Vfx3DVocabulary.NotYet.Contains(entry.Name) || entry.Name is "collision" or "trigger" or "manual"
                ? $"`{entry.Name}` sub-emitters are not supported yet (birth, death)"
                : $"a sub-emitter is `birth \"emitter\" {{ ... }}` or `death \"emitter\" {{ ... }}`, not `{entry.Name}`");
            return;
        }
        if (entry.Values.Count != 1 || entry.Values[0].Kind != Vfx3DTokenKind.String)
        {
            Vfx3DValues.Error(errors, entry, $"`{entry.Name}` names an emitter of this file: {entry.Name} \"name\"");
            return;
        }
        var sub = new Vfx3DSubEmitterSource { Type = type, Emitter = entry.Values[0].Text, Line = entry.Line, Column = entry.Column };
        foreach (var child in entry.Children ?? [])
        {
            switch (child.Name.ToLowerInvariant())
            {
                case "inherit":
                    foreach (var token in child.Values)
                    {
                        if (token.IsWord("nothing")) continue;
                        if (token.IsWord("color")) sub.Inherit |= VfxInherit3D.Color;
                        else if (token.IsWord("size")) sub.Inherit |= VfxInherit3D.Size;
                        else if (token.IsWord("rotation")) sub.Inherit |= VfxInherit3D.Rotation;
                        else if (token.IsWord("lifetime")) sub.Inherit |= VfxInherit3D.Lifetime;
                        else if (token.IsWord("everything")) sub.Inherit |= VfxInherit3D.Color | VfxInherit3D.Size | VfxInherit3D.Rotation | VfxInherit3D.Lifetime;
                        else Vfx3DValues.Error(errors, child, $"`inherit` takes color, size, rotation, lifetime, everything or nothing, not `{token}`");
                    }
                    break;
                case "emitprobability":
                    if (child.Values.Count == 1 && child.Values[0].Kind == Vfx3DTokenKind.Number && child.Values[0].Number is >= 0f and <= 1f) sub.Probability = child.Values[0].Number;
                    else Vfx3DValues.Error(errors, child, "`emitProbability` takes a number 0 .. 1");
                    break;
                default:
                    Vfx3DValues.Error(errors, child, $"unknown sub-emitter setting `{child.Name}` (inherit, emitProbability)");
                    break;
            }
        }
        if (emitter.SubEmitters.Count >= Vfx3D.MaxSubEmitters) Vfx3DValues.Error(errors, entry, $"at most {Vfx3D.MaxSubEmitters} sub-emitters an emitter");
        else emitter.SubEmitters.Add(sub);
    }

    // ---- writing ----

    public string ToText()
    {
        var sb = new StringBuilder();
        sb.Append("version ").Append(FormatVersion).Append('\n');
        if (PreviewRadius != 2f) sb.Append("previewRadius ").Append(Vfx3DText.Number(PreviewRadius)).Append('\n');
        foreach (var emitter in Emitters)
        {
            sb.Append('\n').Append("emitter ").Append(Vfx3DText.Quote(emitter.Name)).Append(" {\n");
            WriteSettings(sb, emitter, Vfx3DVocabulary.Emitter, "    ");
            foreach (var module in Vfx3DVocabulary.Modules)
            {
                var m = emitter.Modules.FirstOrDefault(x => x.Word == module.Word);
                if (m == null) continue;
                sb.Append("    ").Append(module.Word).Append(" {\n");
                if (!m.Enabled) sb.Append("        enabled #false\n");
                WriteSettings(sb, emitter, module.Word, "        ");
                if (module.Word == Vfx3DVocabulary.Emission)
                    foreach (var b in emitter.Bursts)
                    {
                        sb.Append("        burst { time ").Append(Vfx3DText.Number(b.Time)).Append(b.CountByStrength ? "; count byStrength " : "; count ").Append(b.CountMin);
                        if (b.CountRange || b.CountMax != b.CountMin) sb.Append(" .. ").Append(b.CountMax);
                        if (b.Cycles != 1) sb.Append("; cycles ").Append(b.Cycles == 0 ? "infinite" : b.Cycles.ToString());
                        if (b.Interval != 0.01f) sb.Append("; interval ").Append(Vfx3DText.Number(b.Interval));
                        if (b.Probability != 1f) sb.Append("; probability ").Append(Vfx3DText.Number(b.Probability));
                        sb.Append(" }\n");
                    }
                if (module.Word == Vfx3DVocabulary.Collision)
                    foreach (var plane in emitter.Planes)
                        sb.Append("        ").Append(PlaneText(plane)).Append('\n');
                if (module.Word == Vfx3DVocabulary.SubEmitters)
                    foreach (var s in emitter.SubEmitters)
                    {
                        sb.Append("        ").Append(s.Type == VfxSubEmitterType3D.Birth ? "birth " : "death ").Append(Vfx3DText.Quote(s.Emitter));
                        var parts = new List<string>();
                        var inherit = new List<string>();
                        if ((s.Inherit & VfxInherit3D.Color) != 0) inherit.Add("color");
                        if ((s.Inherit & VfxInherit3D.Size) != 0) inherit.Add("size");
                        if ((s.Inherit & VfxInherit3D.Rotation) != 0) inherit.Add("rotation");
                        if ((s.Inherit & VfxInherit3D.Lifetime) != 0) inherit.Add("lifetime");
                        if (inherit.Count > 0) parts.Add("inherit " + string.Join(" ", inherit));
                        if (s.Probability != 1f) parts.Add("emitProbability " + Vfx3DText.Number(s.Probability));
                        sb.Append(parts.Count > 0 ? " { " + string.Join("; ", parts) + " }" : "").Append('\n');
                    }
                sb.Append("    }\n");
            }
            sb.Append("}\n");
        }
        return sb.ToString();
    }

    private static void WriteSettings(StringBuilder sb, Vfx3DEmitterSource emitter, string place, string indent)
    {
        foreach (var term in Vfx3DVocabulary.Of(place))
        {
            var value = emitter.Get(place, term.Word);
            if (value == null) continue;
            sb.Append(indent).Append(term.Word).Append(' ');
            Vfx3DValues.Write(sb, value, indent);
            sb.Append('\n');
        }
    }

    // ---- baking ----

    public sealed class Baked
    {
        public required VfxEmitter3D[] Emitters;
        public required string[] Names, Textures, Meshes;
        public required float[] Curves;
        public required Vector4[] Gradients;
        public float PreviewRadius;

        public Vfx3D ToAsset(string name) => Vfx3D.Create(name, Emitters, Names, Textures, Meshes, Curves, Gradients, PreviewRadius);
        public void Write(Stream stream) => Vfx3D.Write(stream, Emitters, Names, Textures, Meshes, Curves, Gradients, PreviewRadius);
    }

    public Baked Bake()
    {
        var names = new Vfx3DBakeNames();
        var curves = new List<float>();
        var gradients = new List<Vector4>();
        var emitters = new VfxEmitter3D[Emitters.Count];
        for (var i = 0; i < Emitters.Count; i++)
        {
            var source = Emitters[i];
            var e = Vfx3D.DefaultEmitter();
            e.Modules = 0;
            foreach (var module in Vfx3DVocabulary.Modules)
                if (source.Uses(module)) e.Modules |= module.Flag;
            if (source.SubEmitters.Count == 0) e.Modules &= ~VfxModules3D.SubEmitters;

            var litSaid = false;
            foreach (var (term, value) in source.Settings)
            {
                switch (term.Kind)
                {
                    case Vfx3DKind.Curve: e.Curves[(int)term.Curve] = BakeCurve(value, curves); break;
                    case Vfx3DKind.Color: e.Colors[(int)term.Color] = BakeColor(value, gradients); break;
                    default: term.Set?.Invoke(ref e, value, names); break;
                }
                if (term.Place == Vfx3DVocabulary.Renderer && term.Word == "lit") litSaid = true;
            }
            if (!litSaid) e.Lit = (byte)(e.RenderMode == VfxRenderMode3D.Mesh ? 1 : 0);

            e.BurstCount = source.Bursts.Count;
            for (var b = 0; b < source.Bursts.Count; b++)
            {
                var burst = source.Bursts[b];
                e.Bursts[b] = new VfxBurst3D
                {
                    Time = burst.Time, CountMin = burst.CountMin, CountMax = burst.CountMax,
                    Cycles = burst.Cycles, Interval = burst.Interval, Probability = burst.Probability, ByStrength = burst.CountByStrength ? 1 : 0,
                };
            }
            e.PlaneCount = source.Planes.Count;
            for (var k = 0; k < source.Planes.Count; k++)
                e.Planes[k] = new VfxPlane3D { Point = source.Planes[k].Position, Normal = source.Planes[k].Normal };
            e.SubEmitterCount = source.SubEmitters.Count;
            for (var s = 0; s < source.SubEmitters.Count; s++)
            {
                var sub = source.SubEmitters[s];
                e.SubEmitters[s] = new VfxSubEmitter3D
                {
                    Type = sub.Type, Inherit = sub.Inherit, Probability = sub.Probability,
                    Emitter = (short)Emitters.FindIndex(x => x.Name == sub.Emitter),
                };
            }
            emitters[i] = e;
        }
        // An emitter another one starts is played only that way (Unity's sub-emitter children).
        foreach (var source in Emitters)
            foreach (var sub in source.SubEmitters)
            {
                var index = Emitters.FindIndex(x => x.Name == sub.Emitter);
                if (index >= 0) emitters[index].IsSubEmitter = 1;
            }
        return new Baked
        {
            Emitters = emitters,
            Names = Emitters.Select(e => e.Name).ToArray(),
            Textures = names.Textures.ToArray(),
            Meshes = names.Meshes.ToArray(),
            Curves = curves.ToArray(),
            Gradients = gradients.ToArray(),
            PreviewRadius = PreviewRadius,
        };
    }

    private static VfxCurve3D BakeCurve(Vfx3DValue value, List<float> table)
    {
        switch (value.Kind)
        {
            case Vfx3DValueKind.Range: return VfxCurve3D.Range(value.A, value.B) with { ByStrength = (byte)(value.ByStrength ? 1 : 0) };
            case Vfx3DValueKind.Curve:
            {
                var curve = value.CurveA!;
                var first = Sample(curve, table, withMultiplier: false);
                return new VfxCurve3D { Mode = VfxValueMode3D.Curve, A = curve.Multiplier, B = curve.Multiplier, CurveA = first, CurveB = -1 };
            }
            case Vfx3DValueKind.TwoCurves:
            {
                var a = Sample(value.CurveA!, table, withMultiplier: true);
                var b = Sample(value.CurveB!, table, withMultiplier: true);
                return new VfxCurve3D { Mode = VfxValueMode3D.TwoCurves, ByStrength = (byte)(value.ByStrength ? 1 : 0), A = 1f, B = 1f, CurveA = a, CurveB = b };
            }
            default: return VfxCurve3D.Constant(value.A);
        }
    }

    private static int Sample(Vfx3DCurve curve, List<float> table, bool withMultiplier)
    {
        var first = table.Count;
        var multiplier = curve.Multiplier;
        if (!withMultiplier) curve.Multiplier = 1f;
        for (var s = 0; s < Vfx3D.CurveSamples; s++) table.Add(curve.Evaluate(s / (float)(Vfx3D.CurveSamples - 1)));
        curve.Multiplier = multiplier;
        return first;
    }

    private static VfxColor3D BakeColor(Vfx3DValue value, List<Vector4> table)
    {
        switch (value.Kind)
        {
            case Vfx3DValueKind.TwoColors:
                return new VfxColor3D { Mode = VfxColorMode3D.TwoColors, ByStrength = (byte)(value.ByStrength ? 1 : 0), A = value.ColorA, B = value.ColorB, GradientA = -1, GradientB = -1 };
            case Vfx3DValueKind.Gradient:
            case Vfx3DValueKind.RandomColor:
                return new VfxColor3D
                {
                    Mode = value.Kind == Vfx3DValueKind.Gradient ? VfxColorMode3D.Gradient : VfxColorMode3D.RandomColor,
                    A = Vector4.One, B = Vector4.One, GradientA = Sample(value.GradientA!, table), GradientB = -1,
                };
            case Vfx3DValueKind.TwoGradients:
                return new VfxColor3D
                {
                    Mode = VfxColorMode3D.TwoGradients, ByStrength = (byte)(value.ByStrength ? 1 : 0), A = Vector4.One, B = Vector4.One,
                    GradientA = Sample(value.GradientA!, table), GradientB = Sample(value.GradientB!, table),
                };
            default: return VfxColor3D.Solid(value.ColorA);
        }
    }

    private static int Sample(Vfx3DGradient gradient, List<Vector4> table)
    {
        var first = table.Count;
        for (var s = 0; s < Vfx3D.GradientSamples; s++) table.Add(gradient.Evaluate(s / (float)(Vfx3D.GradientSamples - 1)));
        return first;
    }

    // Every asset an effect needs: the vfx3d shader, its textures and meshes.
    public IEnumerable<string> TextureNames() => Emitters.SelectMany(e => e.TextureNames()).Distinct();
    public IEnumerable<string> MeshNames() => Emitters.SelectMany(e => e.MeshNames()).Distinct();

    public void RenameTexture(string oldName, string newName) => Rename(Vfx3DKind.Texture, oldName, newName);
    public void RenameMesh(string oldName, string newName) => Rename(Vfx3DKind.Mesh, oldName, newName);

    private void Rename(Vfx3DKind kind, string oldName, string newName)
    {
        foreach (var emitter in Emitters)
            foreach (var (term, value) in emitter.Settings)
                if (term.Kind == kind && value.Text == oldName) value.Text = newName;
    }
}

internal static class Vfx3DValueExtensions
{
    public static bool IsCurveKind(this Vfx3DValue value) => value.Kind is Vfx3DValueKind.Curve or Vfx3DValueKind.TwoCurves;
}
