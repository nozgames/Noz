//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  An entity asset's data, kept in its mesh's .meta (text an agent or the mesh editor's entity
//  panel edits): what kind of thing the game spawns for it, its collision boxes in model space
//  (meters, Y up, as the mesh asset), and its default properties.
//
//      [entity]
//      kind = keg                                  the game's word (the editor doesn't know kinds)
//      box = -0.3 0 -0.3 0.3 0.75 0.3              min x y z, max x y z
//      box_lid = -0.25 0.7 -0.25 0.25 0.8 0.25     more boxes: box_<name>, in name order
//
//      [entity_properties]
//      fuse_ms = 600                               defaults; a placed instance's custom
//                                                  properties override them (LevelEntity)
//
//  A box value may end in `bone=<joint>` (a skinned mesh's box following a joint: characters'
//  shot boxes, later); without it the box is the model's. A level that places the asset
//  (LevelDocument) copies kind, boxes and properties into its LevelEntity records.
//

using System.Globalization;
using System.Numerics;
using System.Text;

namespace NoZ.Editor.Graphics3D;

public sealed class EntityMeta
{
    public const string Section = "entity";
    public const string PropertiesSection = "entity_properties";
    public const string BoxKey = "box";

    public sealed class Box
    {
        public string Name = "";        // "" for `box`, else the suffix of `box_<name>`
        public string Bone = "";
        public Vector3 Min;
        public Vector3 Max;

        public string Key => Name.Length == 0 ? BoxKey : BoxKey + "_" + Name;

        public string Value
        {
            get
            {
                var text = string.Join(' ', new[] { Min.X, Min.Y, Min.Z, Max.X, Max.Y, Max.Z }.Select(Format));
                return Bone.Length > 0 ? text + " bone=" + Bone : text;
            }
        }
    }

    public string Kind = "";
    public readonly List<Box> Boxes = new();
    public readonly List<KeyValuePair<string, string>> Properties = new();

    public static bool Has(PropertySet? meta) => meta != null && meta.HasGroup(Section);

    // The [entity] section of a .meta, or null when it has none. Throws on a box it can't read.
    public static EntityMeta? FromMeta(PropertySet? meta)
    {
        if (!Has(meta)) return null;
        var entity = new EntityMeta { Kind = meta!.GetString(Section, "kind", "").Trim() };
        foreach (var key in meta.GetKeys(Section).OrderBy(k => k, StringComparer.Ordinal))
        {
            if (key != BoxKey && !key.StartsWith(BoxKey + "_", StringComparison.Ordinal)) continue;
            entity.Boxes.Add(ParseBox(key, meta.GetString(Section, key, "")));
        }
        foreach (var key in meta.GetKeys(PropertiesSection).OrderBy(k => k, StringComparer.Ordinal))
            entity.Properties.Add(new(key, meta.GetString(PropertiesSection, key, "").Trim()));
        return entity;
    }

    public static EntityMeta? LoadFile(string metaPath) => FromMeta(PropertySet.LoadFile(metaPath));

    public static Box ParseBox(string key, string value)
    {
        var box = new Box { Name = key == BoxKey ? "" : key[(BoxKey.Length + 1)..] };
        var numbers = new List<float>();
        foreach (var word in value.Split([' ', '\t', ','], StringSplitOptions.RemoveEmptyEntries))
        {
            if (word.StartsWith("bone=", StringComparison.OrdinalIgnoreCase))
            {
                box.Bone = word[5..];
                continue;
            }
            if (!float.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) || !float.IsFinite(n))
                throw new FormatException($"[entity] {key} = {value}: '{word}' is not a number.");
            numbers.Add(n);
        }
        if (numbers.Count != 6)
            throw new FormatException($"[entity] {key} = {value}: a box is six numbers (min x y z, max x y z).");
        var a = new Vector3(numbers[0], numbers[1], numbers[2]);
        var b = new Vector3(numbers[3], numbers[4], numbers[5]);
        box.Min = Vector3.Min(a, b);
        box.Max = Vector3.Max(a, b);
        return box;
    }

    // Writes this over the .meta's [entity] and [entity_properties] sections.
    // Groups that exist are cleared in place, so a saved .meta keeps its order.
    public void WriteTo(PropertySet meta)
    {
        meta.ClearGroup(Section);
        meta.ClearGroup(PropertiesSection);
        if (!Properties.Any(p => p.Key.Length > 0))
            meta.RemoveGroup(PropertiesSection);
        meta.SetString(Section, "kind", Kind);
        foreach (var box in Boxes)
            meta.SetString(Section, box.Key, box.Value);
        foreach (var (key, value) in Properties)
            if (key.Length > 0)
                meta.SetString(PropertiesSection, key, value);
    }

    public static void RemoveFrom(PropertySet meta)
    {
        meta.RemoveGroup(Section);
        meta.RemoveGroup(PropertiesSection);
    }

    public EntityMeta Clone()
    {
        var copy = new EntityMeta { Kind = Kind };
        foreach (var b in Boxes)
            copy.Boxes.Add(new Box { Name = b.Name, Bone = b.Bone, Min = b.Min, Max = b.Max });
        copy.Properties.AddRange(Properties);
        return copy;
    }

    // A unique name for a new box (box, box_2, box_3 ...).
    public string NewBoxName()
    {
        if (!Boxes.Any(b => b.Name.Length == 0)) return "";
        for (var i = 2; ; i++)
        {
            var name = i.ToString(CultureInfo.InvariantCulture);
            if (!Boxes.Any(b => b.Name == name)) return name;
        }
    }

    // "key=value" lines: the defaults, then the overrides (an override replaces its default),
    // by key.
    public string MergeProperties(IEnumerable<KeyValuePair<string, string>> overrides)
    {
        var merged = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in Properties) merged[key] = value;
        foreach (var (key, value) in overrides) merged[key] = value;
        var text = new StringBuilder();
        foreach (var (key, value) in merged)
        {
            if (text.Length > 0) text.Append('\n');
            text.Append(key).Append('=').Append(value);
        }
        return text.ToString();
    }

    public LevelEntityBox[] LevelBoxes() =>
        Boxes.Select(b => new LevelEntityBox { Bone = b.Bone, Min = b.Min, Max = b.Max }).ToArray();

    public static string Format(float value) =>
        MathF.Round(value, 4).ToString("0.####", CultureInfo.InvariantCulture) is "-0" ? "0" : MathF.Round(value, 4).ToString("0.####", CultureInfo.InvariantCulture);
}
