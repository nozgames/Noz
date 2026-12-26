//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Whether an elbow or a knee folds at its joint: the skin folds where it hangs half on the bone above and half on the one below, and turns
//  about the joint. Where the two lie apart the limb gets a dip on one side and a corner on the other. Of the weights alone, at rest.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

// Off: m along the limb from the joint to where it is half and half, below it with minus. Past: of what is let stand. Step: tried, "" when it doesn't bring it nearer.
public sealed record Fold(string Joint, float Off, float Past, Vector3 At, string Step)
{
    private const float Least = 0.25f;                  // of the limb's width: a wide sleeve or trouser leg folds a fifth of its width off, and nobody sees it
    private const float Seen = 0.0055f;                 // of the height, 1 cm
    private const float Its = 0.8f;                     // so much of a point hangs on this limb, or it is another's
    private const float Edge = 0.1f;                    // share of the lower bone at which the going over begins and ends

    public string Says => FormattableString.Invariant($"{Joint} folds {MathF.Abs(Off) * 100f:0.#} cm {(Off < 0f ? "below" : "above")} its joint: there the skin hangs half and half; near:{At.X:0.###},{At.Y:0.###},{At.Z:0.###},0.08");

    public static List<Fold> Of(Model model)
    {
        var found = new List<Fold>();
        if (!model.Rigged || model.Skeleton.Vertices.Length == 0) return found;
        var (mesh, skeleton, skin) = (model.Source, model.Skeleton, Skin.Of(model.Skeleton));
        var height = MathF.Max(mesh.Vertices.Max(p => p.Y) - mesh.Vertices.Min(p => p.Y), 1e-3f);
        foreach (var (name, above, end, _) in Crease.Hinges)
        {
            int J(string its) => Array.IndexOf(skin.Canonical, its);
            var (joint, up, down) = (J(name), J(above), J(end));
            if (joint < 0 || up < 0 || down < 0) continue;
            var (head, wide) = (skin.Heads[joint], skin.Radius[joint] * 2f);
            var along = Vector3.Normalize(Vector3.Normalize(skin.Heads[up] - head) + Vector3.Normalize(head - skin.Heads[down]));
            var (below, limb) = (new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal));
            for (var j = 0; j < skeleton.JointNames.Length; j++)
                for (var p = j; p >= 0; p = skeleton.Parents[p])
                {
                    if (p == joint) below.Add(skeleton.JointNames[j]);
                    if (p == joint || p == up) { limb.Add(skeleton.JointNames[j]); break; }
                }

            var (off, reach) = Lies(mesh);
            var least = MathF.Max(Least * wide, Seen * height);
            if (MathF.Abs(off) < least) continue;
            // The same length of going over as it has, with the joint in its middle.
            var over = MathF.Max(reach, wide * 0.5f);
            var side = BoneSides.Side(skin.Names[joint]) switch { 0 => "", _ => head.X > 0f ? " x>0" : " x<0" };
            var step = FormattableString.Invariant($"weights points near:{head.X:0.###},{head.Y:0.###},{head.Z:0.###},{MathF.Abs(off) + over * 0.5f + wide * 0.5f:0.##}{side} fade={MeshWhole.LastOf(skin.Names[up])},{MeshWhole.LastOf(skin.Names[joint])} over={over:0.##} centre=on");
            try
            {
                var tried = new Steps(mesh.Copy(), null, model.Source.Bones);
                tried.Do(step);
                if (MathF.Abs(Lies(tried.Mesh).Off) > MathF.Min(MathF.Abs(off) * 0.5f, least)) step = "";
            }
            catch (ArtException) { step = ""; }
            found.Add(new Fold(skin.Names[joint], off, MathF.Abs(off) / least, head + along * off, step));

            // Where it is half and half, all round, and how long the skin takes to go over.
            (float Off, float Reach) Lies(MeshFile its)
            {
                var (sum, total, low, top) = (0f, 0f, float.MaxValue, float.MinValue);
                for (var v = 0; v < its.Vertices.Count; v++)
                {
                    var high = Vector3.Dot(its.Vertices[v] - head, along);
                    if (MathF.Abs(high) > wide * 1.6f || its.WeightsOf(v) is not { } weights || weights.Where(w => limb.Contains(w.Bone)).Sum(w => w.Weight) < Its) continue;
                    var share = weights.Where(w => below.Contains(w.Bone)).Sum(w => w.Weight);
                    (sum, total) = (sum + high * share * (1f - share), total + share * (1f - share));
                    if (share is > Edge and < 1f - Edge) (low, top) = (MathF.Min(low, high), MathF.Max(top, high));
                }
                return total < 0.05f ? (0f, 0f) : (sum / total, MathF.Max(top - low, 0f));      // hung hard on one bone and the other: it folds at one edge
            }
        }
        return found;
    }

    public static IEnumerable<ReadyRow> Rows(ReadyWork work)
    {
        var model = work.Subject.Model;
        if (model.Rigged && Skeleton.Of(work.Studio.Game, model).Stiff) yield break;
        var old = work.Than() is { } than ? Of(than) : [];
        foreach (var f in Of(model).Where(f => !old.Exists(o => o.Joint == f.Joint && Crease.IsOld(f.Off, o.Off))))
            yield return new ReadyRow { Id = "creases.fold." + f.Joint, Past = f.Past, Size = MathF.Abs(f.Off) * 100f, Unit = " cm", At = f.At, Says = f.Says, Try = f.Step.Length > 0 ? $"edit {model.Name} do=\"{f.Step}\"" : "", Picture = $"look {model.Name} bend={MeshWhole.LastOf(f.Joint)}:90 close={MeshWhole.LastOf(f.Joint)}" };
    }
}
