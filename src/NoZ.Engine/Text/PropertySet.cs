//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Globalization;
using System.Numerics;

namespace NoZ;

// Groups of `key = value` lines: every .cfg and .meta. A line whose first sign is # is a comment and no key; a #
// further on is part of what it stands in (`ground = #7FA05A`). What is saved again has no comments: a file the
// editor writes (a .meta) is no place for them. Numbers are written and read alike on every PC, whatever its language.
public class PropertySet
{
    private readonly Dictionary<string, Dictionary<string, string>> _properties = new();

    public void Clear()
    {
        _properties.Clear();
    }

    public void ClearGroup(string group)
    {
        if (_properties.TryGetValue(group, out var g))
            g.Clear();
    }

    public void SetString(string group, string key, string value)
    {
        GetOrAddGroup(group)[key] = value;
    }

    public void SetInt(string group, string key, int value)
    {
        SetString(group, key, value.ToString(CultureInfo.InvariantCulture));
    }

    public void SetLong(string group, string key, long value)
    {
        SetString(group, key, value.ToString(CultureInfo.InvariantCulture));
    }

    // The numbers' setters keep the text that is there when it already says the value (to the six
    // decimals they write): `(0.5,6.5)` stays as it is, so a file saved again unchanged is unchanged.
    public void SetFloat(string group, string key, float value)
    {
        if (HasKey(group, key) && Same(GetFloat(group, key, float.NaN), value)) return;
        SetString(group, key, value.ToString("F6", CultureInfo.InvariantCulture));
    }

    private static bool Same(float was, float value) => was == value || MathF.Abs(was - value) <= 5e-7f * MathF.Max(1f, MathF.Abs(value));

    public void SetBool(string group, string key, bool value)
    {
        SetString(group, key, value ? "true" : "false");
    }

    public void SetVec2(string group, string key, Vector2 value)
    {
        if (HasKey(group, key) && GetVector2(group, key, new Vector2(float.NaN)) is var was && Same(was.X, value.X) && Same(was.Y, value.Y)) return;
        SetString(group, key, string.Create(CultureInfo.InvariantCulture, $"({value.X:F6},{value.Y:F6})"));
    }

    public void SetVec3(string group, string key, Vector3 value)
    {
        if (HasKey(group, key) && GetVector3(group, key, new Vector3(float.NaN)) is var was && Same(was.X, value.X) && Same(was.Y, value.Y) && Same(was.Z, value.Z)) return;
        SetString(group, key, string.Create(CultureInfo.InvariantCulture, $"({value.X:F6},{value.Y:F6},{value.Z:F6})"));
    }

    public void SetColor(string group, string key, Color value)
    {
        SetString(group, key, string.Create(CultureInfo.InvariantCulture, $"rgba({value.R * 255:F0},{value.G * 255:F0},{value.B * 255:F0},{value.A:F3})"));
    }

    public void AddKey(string group, string key)
    {
        GetOrAddGroup(group)[key] = "";
    }

    public void RemoveGroup(string group) => _properties.Remove(group);

    public void RemoveKey(string group, string key)
    {
        if (_properties.TryGetValue(group, out var g))
            g.Remove(key);
    }

    public bool HasKey(string group, string key) =>
        _properties.TryGetValue(group, out var g) && g.ContainsKey(key);

    public bool HasGroup(string group) => _properties.ContainsKey(group);

    public string GetString(string group, string key, string defaultValue) =>
        _properties.TryGetValue(group, out var g)
            ? g.GetValueOrDefault(key, defaultValue)
            : defaultValue;

    public int GetInt(string group, string key, int defaultValue)
    {
        var str = GetString(group, key, "");
        if (string.IsNullOrEmpty(str))
            return defaultValue;

        var tk = new Tokenizer(str);

        if (!tk.ExpectInt(out int result))
            return defaultValue;

        return result;
    }

    public long GetLong(string group, string key, long defaultValue)
    {
        var str = GetString(group, key, "");
        if (string.IsNullOrEmpty(str))
            return defaultValue;

        return long.TryParse(str, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) ? result : defaultValue;
    }

    public float GetFloat(string group, string key, float defaultValue)
    {
        var str = GetString(group, key, "");
        if (string.IsNullOrEmpty(str))
            return defaultValue;

        var tk = new Tokenizer(str);

        if (!tk.ExpectFloat(out float result))
            return defaultValue;

        return result;
    }

    public bool GetBool(string group, string key, bool defaultValue)
    {
        var str = GetString(group, key, "");
        if (string.IsNullOrEmpty(str))
            return defaultValue;

        return str.Equals("true", StringComparison.OrdinalIgnoreCase);
    }

    public Vector2 GetVector2(string group, string key, Vector2 defaultValue)
    {
        var str = GetString(group, key, "");
        if (string.IsNullOrEmpty(str))
            return defaultValue;

        var tk = new Tokenizer(str);

        if (!tk.ExpectVec2(out Vector2 result))
            return defaultValue;

        return result;
    }

    public Vector3 GetVector3(string group, string key, Vector3 defaultValue)
    {
        var str = GetString(group, key, "");
        if (string.IsNullOrEmpty(str))
            return defaultValue;

        var tk = new Tokenizer(str);

        if (!tk.ExpectVec3(out Vector3 result))
            return defaultValue;

        return result;
    }

    public Color GetColor(string group, string key, Color defaultValue)
    {
        var str = GetString(group, key, "");
        if (string.IsNullOrEmpty(str))
            return defaultValue;

        var tk = new Tokenizer(str);

        if (!tk.ExpectColor(out Color result))
            return defaultValue;

        return result;
    }

    public IEnumerable<string> GetKeys(string group)
    {
        if (!_properties.TryGetValue(group, out var g))
            return Enumerable.Empty<string>();
        return g.Keys;
    }

    public IEnumerable<string> GetGroups()
    {
        return _properties.Keys;
    }

    private Dictionary<string, string> GetOrAddGroup(string group)
    {
        if (!_properties.TryGetValue(group, out var g))
        {
            g = new Dictionary<string, string>();
            _properties[group] = g;
        }
        return g;
    }

    public static PropertySet? Load(string content)
    {
        if (string.IsNullOrEmpty(content))
            return null;

        var props = new PropertySet();
        var tk = new Tokenizer(content);

        var groupName = "";

        while (!tk.IsEOF)
        {
            if (!tk.ExpectLine(out string line))
                break;

            if (string.IsNullOrEmpty(line))
                continue;

            if (line.AsSpan().TrimStart().StartsWith("#")) continue;

            // Group header: [groupname]
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                groupName = line.Substring(1, line.Length - 2);
                continue;
            }

            // Parse key=value
            var lineTk = new Tokenizer(line);

            if (!lineTk.ExpectToken(out var keyToken)) continue;
            while (!lineTk.ExpectDelimiter('=') && lineTk.ExpectToken(out var temp))
                keyToken.Length = (temp.Start - keyToken.Start) + temp.Length;

            string value = "";
            if (lineTk.ExpectLine(out string lineValue))
                value = lineValue;

            string key = line[keyToken.Start..(keyToken.Start + keyToken.Length)];

            props.SetString(groupName, key, value);
        }

        return props;
    }

    public static PropertySet? LoadFile(string path) =>
        File.Exists(path) ? Load(File.ReadAllText(path)) : null;

    public string SaveToString()
    {
        using var writer = new StringWriter();
        SaveTo(writer);
        return writer.ToString();
    }

    // Saves unless the file already says the same (the same groups, keys and values, whatever its
    // spacing or line ends): a save of something unchanged touches nothing. Whether it wrote.
    public bool SaveIfChanged(string path)
    {
        if (File.Exists(path) && Load(File.ReadAllText(path)) is { } was && was.SaveToString() == SaveToString())
            return false;
        Save(path);
        return true;
    }

    public void Save(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        using var writer = new StreamWriter(path);
        SaveTo(writer);
    }

    private void SaveTo(TextWriter writer)
    {
        foreach (var groupName in GetGroups())
        {
            writer.WriteLine($"[{groupName}]");

            foreach (var key in GetKeys(groupName))
            {
                var value = GetString(groupName, key, "");
                if (string.IsNullOrEmpty(value))
                    writer.WriteLine(key);
                else
                    writer.WriteLine($"{key} = {value}");
            }

            writer.WriteLine();
        }
    }
}
