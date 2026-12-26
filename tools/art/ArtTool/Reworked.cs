//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A copy of a mesh on which a step was tried (Tried): what it is a copy of, and where its weights are others. What is measured of a joint
//  that no such place belongs to is what it was, and is not measured again: the same numbers for a small part of the work.
//

using System.Runtime.CompilerServices;

namespace NoZ.Art;

public sealed class Reworked
{
    private static readonly ConditionalWeakTable<Model, Reworked> All = [];

    public readonly Model From;
    public readonly bool[] Places, Joints;              // of its skin those that hang otherwise; those whose share of some place is another

    private Reworked(Model from, int places, int joints) => (From, Places, Joints) = (from, new bool[places], new bool[joints]);

    // null: it is none, or its form was changed as well.
    public static Reworked? Of(Model model) => All.TryGetValue(model, out var its) ? its : null;

    public static void Told(Model from, Model made)
    {
        if (!from.Rigged || !made.Rigged) return;
        var (old, now) = (from.Skeleton, made.Skeleton);
        if (!old.JointNames.AsSpan().SequenceEqual(now.JointNames) || !old.Parents.AsSpan().SequenceEqual(now.Parents) || !old.InverseBindMatrices.AsSpan().SequenceEqual(now.InverseBindMatrices)) return;
        var (was, skin) = (Skin.Of(old), Skin.Of(now, Skin.Of(old)));
        if (!was.Rest.AsSpan().SequenceEqual(skin.Rest) || !was.Corners.AsSpan().SequenceEqual(skin.Corners)) return;
        var its = new Reworked(from, skin.Rest.Length, now.JointCount);
        for (var i = 0; i < its.Places.Length; i++)
        {
            ref readonly var a = ref old.Vertices[was.First[i]];
            ref readonly var b = ref now.Vertices[skin.First[i]];
            var same = true;
            for (var k = 0; k < 4; k++) same &= a.Weights[k] == b.Weights[k] && (a.Weights[k] == 0f || a.GetJoint(k) == b.GetJoint(k));
            if (same) continue;
            its.Places[i] = true;
            for (var k = 0; k < 4; k++)
            {
                if (a.Weights[k] > 0f) its.Joints[a.GetJoint(k)] = true;
                if (b.Weights[k] > 0f) its.Joints[b.GetJoint(k)] = true;
            }
        }
        All.AddOrUpdate(made, its);
    }

    // Whether none of these joints holds anything otherwise.
    public bool Spares(bool[] joints)
    {
        for (var j = 0; j < joints.Length; j++) if (joints[j] && Joints[j]) return false;
        return true;
    }
}
