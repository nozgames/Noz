//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The impact test's presets (Ragdoll mode, MeshEditor.RagdollPlay.cs): what a click does,
//  from the project's editor.cfg so the engine stays out of any game's numbers.
//
//    [ragdoll_impacts]
//    window = 0.15                         s: shots this soon after the first stack (RagdollSettings.HitWindow)
//    inherit = 0.7                         share of the Speed field the body keeps at the release
//    <name> = point <N s> [count <n>] [cone <deg>]      a shot; count pellets spread in a cone (radius, degrees)
//    <name> = blast <N s> reach <m>                     a blast (its push falls off to nothing at reach)
//
//  Presets keep the file's order; a line that doesn't read is left out and said why (Problems).
//  Without the section (or with no preset in it): the built-in `push` (point 120) and `blast`
//  (blast 240 reach 1).
//

using System.Globalization;

namespace NoZ.Editor.Graphics3D;

public sealed record MeshRagdollImpactPreset(string Name, RagdollImpactKind Kind, float Impulse, int Count = 1, float Cone = 0f, float Reach = 0f)
{
    public string Describe() => Kind == RagdollImpactKind.Blast
        ? string.Create(CultureInfo.InvariantCulture, $"{Name}: blast {Impulse:0.#} N s, reach {Reach:0.##} m")
        : Count > 1
            ? string.Create(CultureInfo.InvariantCulture, $"{Name}: {Count} x {Impulse:0.#} N s in a {Cone:0.##} deg cone")
            : string.Create(CultureInfo.InvariantCulture, $"{Name}: {Impulse:0.#} N s");
}

public sealed class MeshRagdollImpactConfig
{
    public const string Section = "ragdoll_impacts";
    public const float DefaultInherit = 1f;

    public List<MeshRagdollImpactPreset> Presets { get; } = [];
    public float Window { get; private set; } = RagdollSettings.Default.HitWindow;
    public float Inherit { get; private set; } = DefaultInherit;
    public List<string> Problems { get; } = [];
    public bool BuiltIn { get; private set; }

    public static IReadOnlyList<MeshRagdollImpactPreset> BuiltInPresets { get; } =
    [
        new("push", RagdollImpactKind.Point, 120f),
        new("blast", RagdollImpactKind.Blast, 240f, Reach: 1f),
    ];

    public MeshRagdollImpactPreset? Find(string name) => Presets.Find(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

    // The project's (EditorApplication.Config), else the built-in presets.
    public static MeshRagdollImpactConfig Load()
    {
        var config = EditorApplication.Config;
        if (config == null) return Parse([]);
        return Parse(config.GetKeys(Section).Select(k => new KeyValuePair<string, string>(k, config.GetString(Section, k, ""))).ToList());
    }

    public static MeshRagdollImpactConfig Parse(PropertySet props) =>
        Parse(props.GetKeys(Section).Select(k => new KeyValuePair<string, string>(k, props.GetString(Section, k, ""))).ToList());

    public static MeshRagdollImpactConfig Parse(IReadOnlyList<KeyValuePair<string, string>> lines)
    {
        var config = new MeshRagdollImpactConfig();
        foreach (var (key, value) in lines)
        {
            var name = key.Trim();
            var words = value.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            switch (name.ToLowerInvariant())
            {
                case "window":
                    if (words.Length == 1 && Number(words[0], out var window) && window >= 0f) config.Window = window;
                    else config.Problems.Add($"window `{value}`: seconds, 0 or more");
                    continue;
                case "inherit":
                    if (words.Length == 1 && Number(words[0], out var inherit)) config.Inherit = inherit;
                    else config.Problems.Add($"inherit `{value}`: a number (the share of the speed kept)");
                    continue;
            }
            if (Preset(name, words, out var preset, out var problem)) config.Presets.Add(preset!);
            else config.Problems.Add($"{name} `{value}`: {problem}");
        }
        if (config.Presets.Count == 0)
        {
            config.Presets.AddRange(BuiltInPresets);
            config.BuiltIn = true;
        }
        return config;
    }

    private static bool Preset(string name, string[] words, out MeshRagdollImpactPreset? preset, out string? problem)
    {
        preset = null;
        problem = null;
        if (name.Length == 0) { problem = "no name"; return false; }
        if (words.Length < 2 || !Number(words[1], out var impulse) || impulse <= 0f)
        {
            problem = "point|blast <N s> ...";
            return false;
        }
        var kind = words[0].ToLowerInvariant() switch
        {
            "point" => RagdollImpactKind.Point,
            "blast" => RagdollImpactKind.Blast,
            _ => (RagdollImpactKind)255,
        };
        if ((byte)kind == 255) { problem = $"`{words[0]}` isn't point or blast"; return false; }
        int count = 1;
        float cone = 0f, reach = 0f;
        for (var i = 2; i < words.Length; i += 2)
        {
            if (i + 1 >= words.Length || !Number(words[i + 1], out var v)) { problem = $"`{words[i]}` needs a number"; return false; }
            switch (words[i].ToLowerInvariant())
            {
                case "count" when kind == RagdollImpactKind.Point && v >= 1f && v <= 64f && v == MathF.Floor(v): count = (int)v; break;
                case "cone" when kind == RagdollImpactKind.Point && v >= 0f && v < 45f: cone = v; break;
                case "reach" when kind == RagdollImpactKind.Blast && v > 0f: reach = v; break;
                default: problem = $"`{words[i]} {words[i + 1]}` doesn't fit a {words[0]}"; return false;
            }
        }
        if (kind == RagdollImpactKind.Blast && reach <= 0f) { problem = "a blast needs reach <m>"; return false; }
        preset = new MeshRagdollImpactPreset(name, kind, impulse, count, cone, reach);
        return true;
    }

    private static bool Number(string text, out float value) =>
        float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value);
}
