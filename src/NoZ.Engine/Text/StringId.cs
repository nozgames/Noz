//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A name as a number, for the time the program runs: the same text is the same number, on any thread. Names are
//  never let go, so none are made up while playing; the log says it once when there are more than FirstNames.
//

namespace NoZ;

[System.Diagnostics.DebuggerDisplay("{(Value == 0 ? \"None\" : ToString())} ({Value})")]
public readonly struct StringId : IEquatable<StringId>
{
    public static StringId None => default;

    private const int FirstNames = 1024;
    private static readonly Lock _lock = new();             // for all but reading _names
    private static volatile string[] _names = new string[FirstNames];   // twice as long when full: another array, whole before it is seen
    private static readonly Dictionary<string, int> _nameDict = new(FirstNames);
    private static int _nextId = 1;  // Start at 1, 0 = None

    public readonly int Value { get; init; }

    public bool IsNone => Value == 0;

    public static StringId Get(string? name)
    {
        if (string.IsNullOrEmpty(name))
            return None;

        int id;
        lock (_lock)
        {
            if (_nameDict.TryGetValue(name, out id))
                return new StringId { Value = id };
            id = _nextId++;
            var names = _names;
            if (id == names.Length) Array.Resize(ref names, id * 2);
            names[id] = name;
            _names = names;
            _nameDict[name] = id;
        }
        if (id == FirstNames)
            Log.Info($"StringId: more than {FirstNames - 1} names, the last `{name}`; the table grows. Names made while playing would never end");
        return new StringId { Value = id };
    }

    public bool Equals(StringId other) => Value == other.Value;
    public override bool Equals(object? obj) => obj is StringId other && Equals(other);
    public override int GetHashCode() => Value;

    public static bool operator ==(StringId left, StringId right) => left.Equals(right);
    public static bool operator !=(StringId left, StringId right) => !(left == right);

    public readonly override string ToString() => Value > 0 ? _names[Value] : "";

    public ReadOnlySpan<char> AsReadOnlySpan() => Value > 0 ? _names[Value].AsSpan() : ReadOnlySpan<char>.Empty;
}
