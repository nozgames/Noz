//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Whether chest, blade and the top of a shoulder go with the collar bone when the arm goes up. Where that bone carries nothing they
//  stand still, the whole turn sits in one narrow ring at the sleeve, and the arm looks set in like a doll's. The weights at rest
//  tell it, no pose is needed: what share of the skin round the arm's joint that bone carries.
//
//  To be looked at, never a fault by itself: the number was taken off one shoulder that was built for it, held against a dozen that
//  were not. How steeply the share falls was tried and left out: where it falls too fast the picture hardly shows it. A person's with a collar bone; a trunk that isn't there (arms alone, a prop) is not asked.
//

using System.Numerics;
using System.Runtime.CompilerServices;
using MeshConvert.AutoRig;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

// Joint: the upper arm's, Collar: the bone it hangs on. Carries: its share of the skin round the joint, by area.
public sealed record Shoulder(int Joint, int Collar, float Carries, Vector3 At, float Height)
{
    private const float Inner = 0.0284f, Outer = 0.0795f, Under = 0.068f;   // of the height, 5 to 14 cm from the joint, and no more than 12 below it: what is asked how much it is carried
    private const float Least = 0.2f;                                       // the one built for it: 0.37; most others under 0.08
    private const float Enough = 0.003f;                                     // of the height squared, 100 cm2: with less there is no trunk

    public bool Still => Carries < Least;

    private static readonly ConditionalWeakTable<Model, List<Shoulder>> Known = [];

    public static List<Shoulder> All(Game game, Model model)
    {
        if (!model.Rigged || model.Skeleton.Vertices.Length == 0 || Skeleton.Of(game, model) is { Person: false } or { Stiff: true }) return [];
        if (Known.TryGetValue(model, out var known)) return known;
        var (skin, found) = (Skin.Of(model.Skeleton), new List<Shoulder>());
        foreach (var side in new[] { "left", "right" })
        {
            var (arm, collar) = (Array.IndexOf(skin.Canonical, side + "arm"), Array.IndexOf(skin.Canonical, side + "shoulder"));
            if (arm >= 0 && collar >= 0 && Measure(skin, arm, collar) is { } one) found.Add(one);
        }
        Known.AddOrUpdate(model, found);
        return found;
    }

    private static Shoulder? Measure(Skin skin, int arm, int collar)
    {
        var (head, high) = (skin.Heads[arm], skin.Height);
        var (its, both) = (Corner.Share(skin, Corner.Under(skin.Mesh, arm)), Corner.Share(skin, Corner.Under(skin.Mesh, collar)));
        // Neither a head and what hangs from it, nor a leg.
        var apart = new bool[skin.Mesh.JointCount];
        foreach (var name in new[] { "head", "leftupleg", "rightupleg" })
            if (Array.IndexOf(skin.Canonical, name) is >= 0 and var j) foreach (var (k, below) in Corner.Under(skin.Mesh, j).Index()) apart[k] |= below;
        var other = Corner.Share(skin, apart);

        float Mean(float[] of, int t) => (of[skin.Corners[t * 3]] + of[skin.Corners[t * 3 + 1]] + of[skin.Corners[t * 3 + 2]]) / 3f;
        var near = new List<int>();
        for (var t = 0; t < skin.Count; t++)
        {
            var (a, b, c) = (skin.Corners[t * 3], skin.Corners[t * 3 + 1], skin.Corners[t * 3 + 2]);
            var middle = (skin.Rest[a] + skin.Rest[b] + skin.Rest[c]) / 3f;
            if (Vector3.Distance(middle, head) is var far && (far < Inner * high || far > Outer * high) || middle.Y < head.Y - Under * high || middle.X * head.X <= 0f || Mean(its, t) >= 0.5f || Mean(other, t) >= 0.3f) continue;
            near.Add(t);
        }
        // A strap over the shoulder hangs as it has to, and is none of its skin.
        var straps = Overlaid.Of(skin).Straps(near, t => Mean(its, t) >= 0.5f);
        var (carried, area) = (0f, 0f);
        foreach (var t in near)
        {
            if (straps.Contains(t)) continue;
            var size = skin.Area(skin.Rest, t);
            area += size;
            carried += size * (Mean(both, t) - Mean(its, t));
        }
        if (area < Enough * high * high) return null;
        return new Shoulder(arm, collar, carried / area, head, high);
    }

    public static List<Shoulder> Of(Game game, Model model) => [.. All(game, model).Where(s => s.Still)];

    // What was not so before.
    public static List<Shoulder> New(Model after, List<Shoulder> now, Model before, List<Shoulder> was) =>
        [.. now.Where(s => !was.Exists(b => before.Skeleton.JointNames[b.Joint] == after.Skeleton.JointNames[s.Joint]))];

    public static (string Says, string Step, string Picture) Describe(Model model, Shoulder s, bool twin)
    {
        string Bones(params string[] of) => string.Join(',', of.Select(b => Array.FindIndex(model.Skeleton.JointNames, n => ClipNames.Canonical(n) == b)).Where(j => j >= 0).Select(j => MeshWhole.LastOf(model.Skeleton.JointNames[j])));
        var (arm, collar) = (MeshWhole.LastOf(model.Skeleton.JointNames[s.Joint]), MeshWhole.LastOf(model.Skeleton.JointNames[s.Collar]));
        var says = FormattableString.Invariant($"{collar} carries {s.Carries * 100f:0} % of the skin round {arm}'s joint, so chest, blade and top stand still when it lifts with the arm: a third and more is right, half at 8 cm from the joint and nothing from 18 on");
        // Its share by the distance from the arm's joint, then few rounds of smoothing: many take the shoulder's thickness.
        var (one, left, trunk) = (s.Height / 1.832f, s.At.X > 0f, "weights bone:" + Bones("spine"));
        var (half, both) = (left ? "x>0.02" : "x<-0.02", twin ? " both=on" : "");
        string[] steps = [FormattableString.Invariant($"{trunk} not:bone:{Bones("neck", "leftarm", "rightarm")} {half} to={collar} at={arm} by={8f * one:0.#}:.5,{14f * one:0.#}:.28,{17f * one:0.#}:0{both}"),
            FormattableString.Invariant($"{trunk} not:bone:{Bones("neck", "lefthand", "righthand")} {half} near:{s.At.X - (left ? 1f : -1f) * 0.065f * one:0.###},{s.At.Y + 0.036f * one:0.###},{s.At.Z:0.###},{0.165f * one:0.###} smooth=7{both}")];
        return (says, $"edit {model.Name} {string.Join(' ', steps.Select(d => $"do=\"{d}\""))}", $"look {model.Name} bend={collar}:30:up,{arm}:90:{(s.At.X > 0f ? "left" : "right")} view=front,back");
    }
}
