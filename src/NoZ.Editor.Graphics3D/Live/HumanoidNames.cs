//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Bone names across skeletons (docs/LiveCapture.md "The map"): the stream's humanoid bones
//  (Unity's HumanBodyBones, which VMC uses) with their parents, and the rule that matches a name
//  of any humanoid skeleton to a character's joint: the canonical name is the name without its
//  "namespace:" prefix, lower case, without spaces, dots, dashes and underscores, then through the
//  alias table below (canonical names are Mixamo's: hips, leftarm, lefthandthumb1). The table is
//  the one a game's tools/MeshConvert/rigs/names.kdl carries for its offline retarget, kept here
//  so the editor stands alone; `*` stands for left / right and `?` for l / r.
//

namespace NoZ.Editor.Graphics3D;

public static class HumanoidNames
{
    private const string AliasTable = """
        alias hips hip pelvis
        alias spine spine01
        alias spine1 spine02 chest
        alias spine2 spine03 upperchest
        alias neck neck01
        alias headtopend headend headleaf headtop
        alias *shoulder clavicle? shoulder? *collar ?clavicle ?shoulder
        alias *arm upperarm? *upperarm ?upperarm
        alias *forearm lowerarm? *lowerarm forearm? ?forearm ?lowerarm
        alias *hand hand? ?hand
        alias *upleg thigh? *upperleg *thigh ?thigh
        alias *leg calf? *lowerleg shin? *shin ?calf
        alias *foot foot? ?foot
        alias *toebase ball? *toes toe? *toe ?toe
        alias *toeend ballleaf? *toesend
        alias *handthumb1 *thumbmetacarpal *thumbproximal
        alias *handthumb2 *thumbintermediate
        alias *handthumb3 *thumbdistal
        alias *handindex1 *indexproximal
        alias *handindex2 *indexintermediate
        alias *handindex3 *indexdistal
        alias *handmiddle1 *middleproximal
        alias *handmiddle2 *middleintermediate
        alias *handmiddle3 *middledistal
        alias *handring1 *ringproximal
        alias *handring2 *ringintermediate
        alias *handring3 *ringdistal
        alias *handpinky1 *littleproximal
        alias *handpinky2 *littleintermediate
        alias *handpinky3 *littledistal
        """;

    // Unity's HumanBodyBones the VMC protocol names, each with its parent (parents first; a
    // parent the stream doesn't send is skipped up to the next one it does).
    public static readonly (string Name, string? Parent)[] Humanoid =
    [
        ("Hips", null),
        ("Spine", "Hips"), ("Chest", "Spine"), ("UpperChest", "Chest"), ("Neck", "UpperChest"), ("Head", "Neck"),
        ("LeftEye", "Head"), ("RightEye", "Head"), ("Jaw", "Head"),
        ("LeftShoulder", "UpperChest"), ("LeftUpperArm", "LeftShoulder"), ("LeftLowerArm", "LeftUpperArm"), ("LeftHand", "LeftLowerArm"),
        ("RightShoulder", "UpperChest"), ("RightUpperArm", "RightShoulder"), ("RightLowerArm", "RightUpperArm"), ("RightHand", "RightLowerArm"),
        ("LeftUpperLeg", "Hips"), ("LeftLowerLeg", "LeftUpperLeg"), ("LeftFoot", "LeftLowerLeg"), ("LeftToes", "LeftFoot"),
        ("RightUpperLeg", "Hips"), ("RightLowerLeg", "RightUpperLeg"), ("RightFoot", "RightLowerLeg"), ("RightToes", "RightFoot"),
        ("LeftThumbProximal", "LeftHand"), ("LeftThumbIntermediate", "LeftThumbProximal"), ("LeftThumbDistal", "LeftThumbIntermediate"),
        ("LeftIndexProximal", "LeftHand"), ("LeftIndexIntermediate", "LeftIndexProximal"), ("LeftIndexDistal", "LeftIndexIntermediate"),
        ("LeftMiddleProximal", "LeftHand"), ("LeftMiddleIntermediate", "LeftMiddleProximal"), ("LeftMiddleDistal", "LeftMiddleIntermediate"),
        ("LeftRingProximal", "LeftHand"), ("LeftRingIntermediate", "LeftRingProximal"), ("LeftRingDistal", "LeftRingIntermediate"),
        ("LeftLittleProximal", "LeftHand"), ("LeftLittleIntermediate", "LeftLittleProximal"), ("LeftLittleDistal", "LeftLittleIntermediate"),
        ("RightThumbProximal", "RightHand"), ("RightThumbIntermediate", "RightThumbProximal"), ("RightThumbDistal", "RightThumbIntermediate"),
        ("RightIndexProximal", "RightHand"), ("RightIndexIntermediate", "RightIndexProximal"), ("RightIndexDistal", "RightIndexIntermediate"),
        ("RightMiddleProximal", "RightHand"), ("RightMiddleIntermediate", "RightMiddleProximal"), ("RightMiddleDistal", "RightMiddleIntermediate"),
        ("RightRingProximal", "RightHand"), ("RightRingIntermediate", "RightRingProximal"), ("RightRingDistal", "RightRingIntermediate"),
        ("RightLittleProximal", "RightHand"), ("RightLittleIntermediate", "RightLittleProximal"), ("RightLittleDistal", "RightLittleIntermediate"),
    ];

    public static int Count => Humanoid.Length;

    private static Dictionary<string, int>? _index;
    private static int[]? _parents;
    private static Dictionary<string, string>? _aliases;

    // The humanoid bone's index (-1: not one of Unity's), by exact name.
    public static int IndexOf(string name)
    {
        if (_index == null)
        {
            var index = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < Humanoid.Length; i++) index[Humanoid[i].Name] = i;
            _index = index;
        }
        return _index.TryGetValue(name, out var at) ? at : -1;
    }

    // Each humanoid bone's parent index (-1: the root).
    public static int[] Parents
    {
        get
        {
            if (_parents != null) return _parents;
            var parents = new int[Humanoid.Length];
            for (var i = 0; i < Humanoid.Length; i++) parents[i] = Humanoid[i].Parent is { } p ? IndexOf(p) : -1;
            return _parents = parents;
        }
    }

    public static string Key(string name)
    {
        var at = name.LastIndexOf(':');
        if (at >= 0) name = name[(at + 1)..];
        Span<char> buffer = name.Length <= 256 ? stackalloc char[name.Length] : new char[name.Length];
        var n = 0;
        foreach (var c in name)
            if (c is not (' ' or '.' or '_' or '-')) buffer[n++] = char.ToLowerInvariant(c);
        return new string(buffer[..n]);
    }

    public static string Canonical(string name)
    {
        _aliases ??= LoadAliases();
        var key = Key(name);
        return _aliases.GetValueOrDefault(key, key);
    }

    private static Dictionary<string, string> LoadAliases()
    {
        var aliases = new Dictionary<string, string>(StringComparer.Ordinal);
        static IEnumerable<string> Sides(string word)
        {
            if (!word.Contains('*') && !word.Contains('?')) { yield return word; yield break; }
            yield return word.Replace("*", "left").Replace("?", "l");
            yield return word.Replace("*", "right").Replace("?", "r");
        }
        foreach (var raw in AliasTable.Split('\n'))
        {
            var words = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (words.Length < 3 || words[0] != "alias") continue;
            var canonical = Sides(words[1]).ToList();
            foreach (var word in words.Skip(2))
            {
                var names = Sides(word).ToList();
                for (var k = 0; k < names.Count; k++) aliases.TryAdd(names[k], canonical[Math.Min(k, canonical.Count - 1)]);
            }
        }
        return aliases;
    }
}
