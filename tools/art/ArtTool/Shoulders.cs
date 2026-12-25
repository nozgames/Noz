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
        var (skin, found) = (new Skin(model.Skeleton), new List<Shoulder>());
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

        var (carried, area) = (0f, 0f);
        for (var t = 0; t < skin.Count; t++)
        {
            var (a, b, c) = (skin.Corners[t * 3], skin.Corners[t * 3 + 1], skin.Corners[t * 3 + 2]);
            var middle = (skin.Rest[a] + skin.Rest[b] + skin.Rest[c]) / 3f;
            float Mean(float[] of) => (of[a] + of[b] + of[c]) / 3f;
            if (Vector3.Distance(middle, head) is var far && (far < Inner * high || far > Outer * high) || middle.Y < head.Y - Under * high || middle.X * head.X <= 0f || Mean(its) >= 0.5f || Mean(other) >= 0.3f) continue;
            var size = skin.Area(skin.Rest, t);
            area += size;
            carried += size * (Mean(both) - Mean(its));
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
        // Shells round the middle of the collar bone, the widest first, each a little more of it; then few rounds of smoothing: many take the
        // shoulder's thickness. Each side by itself: both=on needs a twin of every corner.
        var (one, trunk, steps) = (s.Height / 1.832f, "weights bone:" + Bones("spine"), new List<string>());
        foreach (var side in twin ? new[] { 1f, -1f } : [1f])
        {
            var (x, its) = (s.At.X * side, Bones(s.At.X * side > 0f ? "leftshoulder" : "rightshoulder"));
            var (inward, half) = (MathF.Sign(x), x > 0f ? "x>0.02" : "x<-0.02");
            string Near(float aside, float up, float back, float reach) => FormattableString.Invariant($"near:{x - inward * aside * one:0.###},{s.At.Y + up * one:0.###},{s.At.Z - back * one:0.###},{reach * one:0.###}");
            foreach (var (reach, share) in Shells) steps.Add(FormattableString.Invariant($"{trunk} not:bone:{Bones("neck", "leftarm", "rightarm")} {half} {Near(0.033f, 0.026f, 0.005f, reach)} to={its} share={share}"));
            steps.Add($"{trunk} not:bone:{Bones("neck", "lefthand", "righthand")} {half} {Near(0.065f, 0.036f, 0f, 0.165f)} smooth=7");
        }
        return (says, $"edit {model.Name} {string.Join(' ', steps.Select(d => $"do=\"{d}\""))}", $"look {model.Name} bend={collar}:30:up,{arm}:90:{(s.At.X > 0f ? "left" : "right")} view=front,back");
    }

    private static readonly (float Reach, float Share)[] Shells = [(0.132f, 0.25f), (0.116f, 0.19f), (0.101f, 0.15f), (0.085f, 0.09f), (0.07f, 0.22f)];
}
