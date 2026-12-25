//
//  `hand fix`: finger joints brought back inside their limits with the least turn (README
//  "Fingers"). Each joint's angles are clamped to its comfortable range (the LOOK limits) frame by
//  frame, the phalanx turned about its joint to them (HandPose.Set), and only those bones' keys
//  written (ClipFix.Write). The command judges the hands before and after and puts the file back when
//  anything got worse.
//

using System.Numerics;

namespace MeshConvert.Hands;

public static class HandFix
{
    // A joint's angles clamped into the comfortable range (the LOOK limits).
    public static JointRead Clamp(HandFinger f, int k, JointRead a)
    {
        JointRead To(float flexLo, float flexHi, float side, float twist) => new()
        {
            Flex = Math.Clamp(a.Flex, flexLo, flexHi), Side = Math.Clamp(a.Side, -side, side), Twist = Math.Clamp(a.Twist, -twist, twist),
        };
        var L = HandLimits.All;
        if (f.Thumb)
        {
            if (k == 0)
            {
                var flex = Math.Clamp(a.Flex, -L["thumb.base.behind"].Look, L["thumb.base.out"].Look);
                var low = flex < 20 ? -L["thumb.base.across"].Look : -85; // never back toward the wrist (thumb.base.back)
                return new JointRead { Flex = flex, Side = Math.Clamp(a.Side, low, L["thumb.base.wide"].Look), Twist = Math.Clamp(a.Twist, -L["thumb.base.twist"].Look, L["thumb.base.twist"].Look) };
            }
            var key = k == 1 ? "thumb.knuckle" : "thumb.end";
            return To(-L[$"{key}.back"].Look, L[$"{key}.bend"].Look, L[$"{key}.side"].Look, L[$"{key}.twist"].Look);
        }
        var name = k == 0 ? "knuckle" : k == 1 ? "middle" : "end";
        var sideLook = k == 0 ? HandLimits.KnuckleSide(Math.Clamp(a.Flex, -L[$"{name}.back"].Look, L[$"{name}.bend"].Look)).Look : L[$"{name}.side"].Look;
        return To(-L[$"{name}.back"].Look, L[$"{name}.bend"].Look, sideLook, L[$"{name}.twist"].Look);
    }

    // Every frame: each joint of each hand clamped, the end joint kept within the coupling's
    // comfortable lead of the middle one. Returns the bones changed.
    public static HashSet<int> Apply(HandRig rig, Matrix4x4[][] world, int first, int last, List<string> notes)
    {
        var changed = new HashSet<int>();
        foreach (var hand in rig.Hands)
        {
            // What the rig's rest already has is the rig's: a joint as far sideways as its rest stays.
            var rest = HandMeasure.Read(rig, hand, [.. rig.Bones.Select(b => b.Model)]);
            for (var t = first; t <= last; t++)
                for (var i = 0; i < hand.Fingers.Count; i++)
                {
                    var f = hand.Fingers[i];
                    if (f.Thumb) continue;      // its hinge is estimated: never moved by a guess
                    for (var k = 0; k < f.Bones.Length; k++)
                    {
                        var a = HandMeasure.Read(rig, hand, world[t]).Joints[i][k];
                        var want = Clamp(f, k, a);
                        var restSide = rest.Joints[i][k].Side;
                        if (MathF.Abs(a.Side) <= MathF.Abs(restSide) + 1) want.Side = a.Side;
                        else if (MathF.Abs(want.Side) < MathF.Abs(restSide) && MathF.Sign(a.Side) == MathF.Sign(restSide)) want.Side = restSide;
                        if (!f.Thumb && k == 2)
                        {
                            var middle = HandMeasure.Read(rig, hand, world[t]).Joints[i][1].Flex;
                            want.Flex = MathF.Min(want.Flex, MathF.Max(0, middle) + HandLimits.All["couple.end"].Look);
                        }
                        if (MathF.Abs(want.Flex - a.Flex) + MathF.Abs(want.Side - a.Side) + MathF.Abs(want.Twist - a.Twist) < 0.05f) continue;
                        HandPose.Set(rig, hand, i, k, world[t], want.Flex, want.Side, want.Twist);
                        if (changed.Add(f.Bones[k])) notes.Add($"{hand.Side} {f.Name} {f.Joint(k)} from frame {t}: flex {a.Flex:0} side {a.Side:0} roll {a.Twist:0} -> {want.Flex:0} {want.Side:0} {want.Twist:0}");
                    }
                }
        }
        return changed;
    }
}
