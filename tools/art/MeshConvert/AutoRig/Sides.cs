//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The other side's bone: LeftArm for RightArm, hand_l for hand_r, Cap_L for Cap_R, HemL for HemR. The one place
//  that tells it, for all that mirrors, averages or compares weights of two sides.
//
//  A bone's pair goes by its name among the bones there are. A last L or R alone may be any word's ending, so such
//  two are a pair only when they lie on two sides. A bone of the middle is its own other side: it lies there, or
//  carries bones of both sides. What is left has no pair that could be told (a lock on one side only, a pair under
//  two unlike names): Untold. Its weight is never averaged with another's, and whoever has to lay it on the other
//  side takes the bone it hangs on (Turn) and says so.
//

using System.Numerics;
using System.Text.RegularExpressions;
using NoZ.Editor.Graphics3D;

namespace MeshConvert.AutoRig;

public sealed partial class Sides
{
    public const int Untold = -1;
    private const float Off = 0.025f;           // of the skeleton's size: a bone farther from the middle is of one side
    private const float Apart = 0.002f;         // of it: how far off the middle two must lie to be on two sides

    public readonly float Middle;               // the x the pairs lie about
    private readonly string[] _names;
    private readonly Vector3[] _heads;
    private readonly int[] _parents, _other;
    private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);

    public Sides(string[] names, Vector3[] heads, int[] parents)
    {
        (_names, _heads, _parents) = (names, heads, parents);
        _other = new int[names.Length];
        Array.Fill(_other, Untold);
        for (var b = 0; b < names.Length; b++) _index.TryAdd(names[b], b);
        var size = names.Length == 0 ? 0f : new[] { heads.Max(h => h.X) - heads.Min(h => h.X), heads.Max(h => h.Y) - heads.Min(h => h.Y), heads.Max(h => h.Z) - heads.Min(h => h.Z) }.Max();

        // By a word or a letter of its own first: they tell the middle, which the rest is measured from.
        var middles = new List<float>();
        Pair(Plain, (_, _) => true, middles);
        if (middles.Count > 0) Middle = middles.Order().ElementAt(middles.Count / 2);
        Pair(n => Last().IsMatch(n) ? [Swapped(Last(), n)] : [], (a, b) => Away(a) * Away(b) < 0f && MathF.Min(MathF.Abs(Away(a)), MathF.Abs(Away(b))) > Apart * size, null);

        var carries = new bool[names.Length];
        for (var b = 0; b < names.Length; b++)
        {
            if (_other[b] <= b) continue;
            var above = Above(b).ToHashSet();
            foreach (var p in Above(_other[b])) if (above.Contains(p)) carries[p] = true;
        }
        for (var b = 0; b < names.Length; b++)
            if (_other[b] == Untold && (carries[b] || MathF.Abs(Away(b)) <= Off * size)) _other[b] = b;
    }

    public static Sides Of(IReadOnlyList<MeshBone> bones)
    {
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var b = 0; b < bones.Count; b++) index.TryAdd(bones[b].Name, b);
        return new([.. bones.Select(b => b.Name)], [.. bones.Select(b => b.Head)], [.. bones.Select(b => b.Parent != null ? index.GetValueOrDefault(b.Parent, -1) : -1)]);
    }

    // The bone's own number: it is of the middle. Untold: it is of one side, and which is its pair cannot be told.
    public int this[int bone] => _other[bone];

    // Which side a bone of a pair lies on, 1 left (+x), -1 right; 0: of the middle or untold.
    public int Side(int bone) => _other[bone] == Untold || _other[bone] == bone ? 0 : MathF.Sign(_heads[bone].X - _heads[_other[bone]].X);

    // Where weight of it goes on the other side: to its pair, and of an untold one to the pair of what it hangs on.
    public int Turn(int bone)
    {
        var steps = 0;
        for (var b = bone; b >= 0 && steps++ < _other.Length; b = _parents[b]) if (_other[b] != Untold) return _other[b];
        return Untold;
    }

    public int Find(string bone) => _index.GetValueOrDefault(bone, -1);

    // The same by name; null: untold, or no such bone.
    public string? Other(string bone) => Find(bone) is >= 0 and var b && _other[b] != Untold ? _names[_other[b]] : null;

    public bool Told(string bone) => Find(bone) is not (>= 0 and var b) || _other[b] != Untold;

    // The untold among these, for whoever has to say so.
    public string[] Lone(IEnumerable<int> bones) => [.. bones.Distinct().Where(b => _other[b] == Untold).Select(b => _names[b])];

    // What the other side's would be called, whether there is one or not; of a pattern (LeftEar*) the pattern. Null: the name tells no side.
    public static string? Named(string name) => Plain(name).FirstOrDefault() ?? (LastAfterSmall().IsMatch(name) ? Swapped(LastAfterSmall(), name) : null);

    private void Pair(Func<string, IEnumerable<string>> others, Func<int, int, bool> fits, List<float>? middles)
    {
        for (var b = 0; b < _names.Length; b++)
        {
            if (_other[b] != Untold) continue;
            foreach (var name in others(_names[b]))
                if (Find(name) is >= 0 and var o && o != b && _other[o] == Untold && fits(b, o))
                {
                    (_other[b], _other[o]) = (o, b);
                    middles?.Add((_heads[b].X + _heads[o].X) * 0.5f);
                    break;
                }
        }
    }

    private float Away(int bone) => _heads[bone].X - Middle;

    private IEnumerable<int> Above(int bone)
    {
        var steps = 0;
        for (var p = _parents[bone]; p >= 0 && steps++ < _parents.Length; p = _parents[p]) yield return p;
    }

    private static IEnumerable<string> Plain(string name)
    {
        var from = name.LastIndexOf(':') + 1;
        var (prefix, bare) = (name[..from], name[from..]);
        foreach (var (a, b) in new[] { ("Left", "Right"), ("left", "right"), ("LEFT", "RIGHT") })
        {
            if (bare.Contains(a, StringComparison.Ordinal)) yield return prefix + bare.Replace(a, b, StringComparison.Ordinal);
            else if (bare.Contains(b, StringComparison.Ordinal)) yield return prefix + bare.Replace(b, a, StringComparison.Ordinal);
        }
        if (Letter().IsMatch(bare)) yield return prefix + Swapped(Letter(), bare);
    }

    private static string Swapped(Regex letter, string name) => letter.Replace(name, m => m.Value switch { "L" => "R", "R" => "L", "l" => "r", _ => "l" });

    // A letter that is a word of its own: hand_l, L_Arm, Ear.R, `L foot`.
    [GeneratedRegex("(?<![A-Za-z0-9])[LRlr](?![A-Za-z0-9])")] private static partial Regex Letter();
    // The last one: HemL, HemBR, and HemL2 of a chain.
    [GeneratedRegex("(?<=[A-Za-z])[LR](?=[0-9]*$)")] private static partial Regex Last();
    [GeneratedRegex("(?<=[a-z])[LR](?=[0-9]*\\*?$)")] private static partial Regex LastAfterSmall();
}
