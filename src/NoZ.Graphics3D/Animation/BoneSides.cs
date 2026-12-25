//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The other side's bone: LeftArm for RightArm, hand_l for hand_r, Cap_L for Cap_R, HemL for HemR. The one place
//  that tells it, for all that mirrors, averages or compares two sides: clips (ClipMirror3D), ragdolls and weights
//  in the editor, the art tools. Made once, when something is loaded or edited; it allocates.
//
//  A bone's pair goes by its name among the bones there are. A last L or R alone may be any word's ending, so such
//  two are a pair only when they lie on two sides. A bone of the middle is its own other side: it lies there, or
//  carries bones of both sides. What is left has no pair that could be told (a lock on one side only, a pair under
//  two unlike names): Untold. Its weight is never averaged with another's, and whoever has to lay it on the other
//  side takes the bone it hangs on (Turn) and says so.
//

using System.Numerics;

namespace NoZ;

public sealed class BoneSides
{
    public const int Untold = -1;
    private const float Off = 0.025f;           // of the skeleton's size: a bone farther from the middle is of one side
    private const float Apart = 0.002f;         // of it: how far off the middle two must lie to be on two sides

    public readonly float Middle;               // the x the pairs lie about
    private readonly string[] _names;
    private readonly Vector3[] _heads;
    private readonly int[] _parents, _other;
    private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);

    // heads: where each begins at rest, in the model's space, whose left is +x.
    public BoneSides(string[] names, Vector3[] heads, int[] parents)
    {
        (_names, _heads, _parents) = (names, heads, parents);
        _other = new int[names.Length];
        Array.Fill(_other, Untold);
        var (low, high) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        for (var b = 0; b < names.Length; b++)
        {
            _index.TryAdd(names[b], b);
            (low, high) = (Vector3.Min(low, heads[b]), Vector3.Max(high, heads[b]));
        }
        var size = names.Length == 0 ? 0f : MathF.Max(high.X - low.X, MathF.Max(high.Y - low.Y, high.Z - low.Z));

        // By a letter of its own or a word first: they tell the middle, which the rest is measured from.
        var middles = new List<float>();
        Pair(Mark.Letter, middles, 0f);
        Pair(Mark.Word, middles, 0f);
        middles.Sort();
        if (middles.Count > 0) Middle = middles[middles.Count / 2];
        Pair(Mark.Last, null, Apart * size);

        var above = new bool[names.Length];
        for (var b = 0; b < names.Length; b++)
        {
            if (_other[b] <= b) continue;
            Array.Clear(above);
            for (var (p, n) = (parents[b], 0); p >= 0 && n < names.Length; (p, n) = (parents[p], n + 1)) above[p] = true;
            for (var (p, n) = (parents[_other[b]], 0); p >= 0 && n < names.Length; (p, n) = (parents[p], n + 1))
                if (above[p] && _other[p] == Untold) _other[p] = p;
        }
        for (var b = 0; b < names.Length; b++)
            if (_other[b] == Untold && MathF.Abs(Away(b)) <= Off * size) _other[b] = b;
    }

    // The bone's own number: it is of the middle. Untold: it is of one side, and which is its pair cannot be told.
    public int this[int bone] => _other[bone];

    // Which side a bone of a pair lies on, 1 left (+x), -1 right; 0: of the middle or untold.
    public int Side(int bone) => _other[bone] == Untold || _other[bone] == bone ? 0 : MathF.Sign(_heads[bone].X - _heads[_other[bone]].X);

    // Where weight of it goes on the other side: to its pair, and of an untold one to the pair of what it hangs on.
    public int Turn(int bone)
    {
        for (var (b, n) = (bone, 0); b >= 0 && n < _other.Length; (b, n) = (_parents[b], n + 1)) if (_other[b] != Untold) return _other[b];
        return Untold;
    }

    public int Find(string bone) => _index.GetValueOrDefault(bone, -1);

    // The same by name; null: untold, or no such bone.
    public string? Other(string bone) => Find(bone) is >= 0 and var b && _other[b] != Untold ? _names[_other[b]] : null;

    public bool Told(string bone) => Find(bone) is not (>= 0 and var b) || _other[b] != Untold;

    // The untold among these, for whoever has to say so.
    public string[] Lone(IEnumerable<int> bones) => [.. bones.Distinct().Where(b => _other[b] == Untold).Select(b => _names[b])];

    private float Away(int bone) => _heads[bone].X - Middle;

    // apart: only two that lie so far off the middle, on two sides of it. middles: takes where the middle of each pair is.
    private void Pair(Mark by, List<float>? middles, float apart)
    {
        for (var b = 0; b < _names.Length; b++)
        {
            if (_other[b] != Untold || Flipped(_names[b], by) is not { } name || Find(name) is not (>= 0 and var o) || o == b || _other[o] != Untold) continue;
            if (by == Mark.Last && (Away(b) * Away(o) >= 0f || MathF.Min(MathF.Abs(Away(b)), MathF.Abs(Away(o))) <= apart)) continue;
            (_other[b], _other[o]) = (o, b);
            middles?.Add((_heads[b].X + _heads[o].X) * 0.5f);
        }
    }

    // ---- from a name alone ----

    // How a name says its side: a letter that is a word of its own (hand_l, L_Arm, Ear.R), Left or Right in it, or its last
    // letter (HemL, HemL2 of a chain).
    private enum Mark { Letter, Word, Last }

    private static readonly (string Left, string Right)[] Words = [("Left", "Right"), ("left", "right"), ("LEFT", "RIGHT")];

    // What the other side's would be called, whether there is one or not; of a pattern (LeftEar*) the pattern. Null: the name tells no side.
    public static string? Named(string name) => Flipped(name, Mark.Letter) ?? Flipped(name, Mark.Word) ?? (LastSmall(name) ? Flipped(name, Mark.Last) : null);

    // 1 left, -1 right; 0: the name tells none.
    public static int Side(string name)
    {
        if (LetterAt(name) is >= 0 and var at) return name[at] is 'L' or 'l' ? 1 : -1;
        if (WordOf(name) is { } word) return word.Way;
        return LastSmall(name) ? name[LastAt(name)] == 'L' ? 1 : -1 : 0;
    }

    // The name without what tells its side, and without the "prefix:". What stood round a letter stays: hand_ of hand_l.
    public static string Sideless(string name)
    {
        var from = name.LastIndexOf(':') + 1;
        if (LetterAt(name) is >= 0 and var at) return name[from..at] + name[(at + 1)..];
        if (WordOf(name) is { } word) return name[from..].Replace(word.Its, "", StringComparison.Ordinal);
        return LastSmall(name) ? name[from..LastAt(name)] + name[(LastAt(name) + 1)..] : name[from..];
    }

    private static string? Flipped(string name, Mark by)
    {
        if (by == Mark.Word)
        {
            if (WordOf(name) is not { } word) return null;
            var from = name.LastIndexOf(':') + 1;
            return name[..from] + name[from..].Replace(word.Its, word.Other, StringComparison.Ordinal);
        }
        var at = by == Mark.Letter ? LetterAt(name) : LastAt(name);
        return at < 0 ? null : name[..at] + name[at] switch { 'L' => 'R', 'R' => 'L', 'l' => 'r', _ => 'l' } + name[(at + 1)..];
    }

    // The last one that stands alone; a letter alone is a whole name, no side.
    private static int LetterAt(string name)
    {
        var from = name.LastIndexOf(':') + 1;
        for (var i = name.Length - 1; i >= from; i--)
            if (name[i] is 'L' or 'R' or 'l' or 'r' && (i == from || !char.IsAsciiLetterOrDigit(name[i - 1])) && (i == name.Length - 1 || !char.IsAsciiLetterOrDigit(name[i + 1])) && name.Length - from > 1) return i;
        return -1;
    }

    // The first of the words in it.
    private static (string Its, string Other, int Way)? WordOf(string name)
    {
        var from = name.LastIndexOf(':') + 1;
        var (first, found) = (int.MaxValue, ((string, string, int)?)null);
        foreach (var (left, right) in Words)
        {
            if (name.IndexOf(left, from, StringComparison.Ordinal) is >= 0 and var l && l < first) (first, found) = (l, (left, right, 1));
            if (name.IndexOf(right, from, StringComparison.Ordinal) is >= 0 and var r && r < first) (first, found) = (r, (right, left, -1));
        }
        return found;
    }

    private static int LastAt(string name)
    {
        var i = name.Length - 1;
        if (i >= 0 && name[i] == '*') i--;
        while (i >= 0 && char.IsAsciiDigit(name[i])) i--;
        return i > 0 && name[i] is 'L' or 'R' && char.IsAsciiLetter(name[i - 1]) ? i : -1;
    }

    // Without the bones a last one counts after a small letter only.
    private static bool LastSmall(string name) => LastAt(name) is > 0 and var at && char.IsAsciiLetterLower(name[at - 1]);
}
