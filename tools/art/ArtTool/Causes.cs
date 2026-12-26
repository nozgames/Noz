//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Why `check` and `ready` see what they name, where the place itself doesn't show it, and the step for it, done on a copy before it is told:
//
//      a cloth that folds inside out in a pose   the share of a bone jumps from one row to the next instead of rising evenly
//      a hole                                     the open edge behind it: that is what is closed, not the faces one looks in past
//

using System.Numerics;
using MeshConvert.AutoRig;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class Causes
{
    private const float Jump = 0.3f;                    // of a share, from one point to the next; a skirt whose thigh rises evenly has 0.2
    private const float Row = 0.01f;                    // of the height: points nearer to each other are a hem or a rim, no two rows
    private const float Round = 0.045f;                 // of the height: so far from the place the jump is looked for
    private const float Mends = 0.4f, Holds = 1.05f;    // of what was to be seen there so much may stay, and no more than this in all the other poses
    private const float Lid = 0.35f;                    // of all that hangs together there an edge may span so much: a sheet's own outline is no hole
    private const int Beside = 3;                       // other poses that a step is held to: those that show most
    private const int Edges = 3;                        // open edges tried for a hole, the nearest first
    private static readonly (float Reach, int Smooth)[] Evenly = [(0.085f, 5), (0.085f, 20), (0.14f, 20)];      // of the height, times

    private static readonly (string, string) None = ("", "");

    // In words and with the step. "": not known, or nothing that was tried mends it. poses: those that are looked at besides.
    public static (string Says, string Step) Of(Studio studio, Model model, Finding found, IReadOnlyList<(string Clip, float Frame)> poses, IReadOnlyList<MeshBacks.Sight> sights)
    {
        if (!found.Fault || found.Faces.Length == 0 || !File.Exists(model.File)) return None;
        if (found.What == Faults.Hole) return Hole(studio, model, found, poses, sights);
        return found.What == Faults.Through && found.Clip.Length > 0 && model.Rigged ? Uneven(studio, model, found, poses, sights) : None;
    }

    private static float HeightOf(MeshFile mesh) => MathF.Max(mesh.Vertices.Aggregate(Box.Empty, (box, p) => box.With(p)).Size.Y, 1e-3f);

    // ---- a share that jumps ----

    public readonly record struct Leap(string Bone, float By, float Over, Vector3 At);

    // The largest within reach of a place, along the edges of the faces there.
    public static Leap Most(MeshFile mesh, Vector3 at, float reach, float row, HashSet<int>? of = null)
    {
        var most = default(Leap);
        foreach (var (face, f) in mesh.Faces.Select((face, f) => (face, f)))
        {
            if (of?.Contains(f) == false || Vector3.Distance(Choice.Middle(mesh, face), at) > reach) continue;
            for (var i = 0; i < face.Vertices.Length; i++)
            {
                var (a, b) = (face.Vertices[i], face.Vertices[(i + 1) % face.Vertices.Length]);
                var over = Vector3.Distance(mesh.Vertices[a], mesh.Vertices[b]);
                if (over < row) continue;
                var (one, other) = (Shares(mesh, a), Shares(mesh, b));
                foreach (var bone in one.Keys.Union(other.Keys))
                    if (MathF.Abs(one.GetValueOrDefault(bone) - other.GetValueOrDefault(bone)) is var by && by > most.By + 1e-4f) most = new(bone, by, over, (mesh.Vertices[a] + mesh.Vertices[b]) * 0.5f);
            }
        }
        return most;
    }

    private static Dictionary<string, float> Shares(MeshFile mesh, int vertex)
    {
        var shares = new Dictionary<string, float>(StringComparer.Ordinal);
        foreach (var (bone, weight) in mesh.WeightsOf(vertex) ?? []) shares[bone] = shares.GetValueOrDefault(bone) + weight;
        var sum = shares.Values.Sum();
        if (sum > 0f) foreach (var bone in shares.Keys.ToArray()) shares[bone] /= sum;
        return shares;
    }

    private static (string, string) Uneven(Studio studio, Model model, Finding found, IReadOnlyList<(string, float)> poses, IReadOnlyList<MeshBacks.Sight> sights)
    {
        var height = HeightOf(model.Source);
        var faces = model.Source.Faces.ToArray();
        var piece = Piece(model.Source, faces, found.Faces.Where(f => f < faces.Length));
        var leap = Most(model.Source, found.At, Round * height, Row * height, piece);
        if (leap.By < Jump) return None;
        // A hand that hangs beside a skirt is not meant, where none of what folds goes with it.
        bool Hangs(string bone) => piece.Any(f => faces[f].Vertices.Any(v => model.Source.WeightsOf(v)?.Any(w => w.Bone == bone && w.Weight > 0f) == true));
        string[] hands = [.. model.Source.Bones.Where(b => ClipNames.Canonical(b.Name) is "lefthand" or "righthand" && !Hangs(b.Name)).Select(b => MeshWhole.LastOf(b.Name))];
        var but = hands.Length > 0 ? $" not:bone:{string.Join(',', hands)}" : "";
        // Both sides at once where they are alike; where they aren't that step can't be done.
        var steps = Evenly.Select(e => FormattableString.Invariant($"weights points near:{found.At.X:0.###},{found.At.Y:0.###},{found.At.Z:0.###},{e.Reach * height:0.##}{but} smooth={e.Smooth}")).ToArray();
        var (step, was, left) = Best(studio, model, found, poses, sights, [.. steps.Select(s => s + " both=on"), .. steps], first: true);
        return step.Length == 0 ? None : (FormattableString.Invariant($"it folds inside out: the share of {MeshWhole.LastOf(leap.Bone)} jumps by {leap.By:0.00} in {leap.Over * 1000f:0} mm at near:{leap.At.X:0.###},{leap.At.Y:0.###},{leap.At.Z:0.###},0.05. Let it rise evenly from row to row, cloth and lining alike; tried on a copy: {was * 1e4f:0.#} -> {left * 1e4f:0.#} cm2 there"), step);
    }

    // ---- the open edge behind a hole ----

    private static (string, string) Hole(Studio studio, Model model, Finding found, IReadOnlyList<(string, float)> poses, IReadOnlyList<MeshBacks.Sight> sights)
    {
        var mesh = model.Source;
        var faces = mesh.Faces.ToArray();
        var seen = found.Faces.Where(f => f < faces.Length).ToArray();
        if (seen.Length == 0) return None;
        // Of what one sees from behind, all that hangs together with it.
        var piece = Piece(mesh, faces, seen);
        var whole = piece.Sum(f => Choice.Area(mesh, faces[f]).Length());
        float Spans(Rim r) => Enumerable.Range(0, r.Vertices.Length).Aggregate(Vector3.Zero, (sum, i) => sum + Vector3.Cross(mesh.Vertices[r.Vertices[i]] - mesh.Vertices[r.Vertices[0]], mesh.Vertices[r.Vertices[(i + 1) % r.Vertices.Length]] - mesh.Vertices[r.Vertices[0]])).Length();
        var rims = Rim.Of(mesh).Where(r => r.Closed && r.Vertices.Distinct().Count() > 2 && r.Faces.All(piece.Contains) && Spans(r) < Lid * whole)
            .Select(r => (Rim: r, Middle: r.Vertices.Aggregate(Vector3.Zero, (sum, v) => sum + mesh.Vertices[v]) / r.Vertices.Length, Far: r.Vertices.Min(v => Vector3.Distance(mesh.Vertices[v], found.At)))).OrderBy(r => r.Far).Take(Edges).ToArray();
        var steps = rims.Select(r => $"fill {Check.Listed(r.Rim.Faces.Distinct().Order(), 400)}").ToArray();
        var (step, was, left) = Best(studio, model, found, poses, sights, steps);
        if (step.Length == 0) return None;
        var rim = rims[Array.IndexOf(steps, step.Split('"')[1])];
        return (FormattableString.Invariant($"what lets one in is the open edge behind it, {rim.Rim.Vertices.Distinct().Count()} corners round near:{rim.Middle.X:0.###},{rim.Middle.Y:0.###},{rim.Middle.Z:0.###},{MathF.Max(rim.Rim.Vertices.Max(v => Vector3.Distance(mesh.Vertices[v], rim.Middle)), 0.01f) + 0.005f:0.###}: not the faces in front; tried on a copy: {was * 1e4f:0.#} -> {left * 1e4f:0.#} cm2 there"), step);
    }

    // All that hangs together with these faces, by the places of its corners.
    private static HashSet<int> Piece(MeshFile mesh, MeshFace[] faces, IEnumerable<int> some)
    {
        var at = new Dictionary<Vector3, List<int>>();
        for (var f = 0; f < faces.Length; f++) foreach (var v in faces[f].Vertices) if (at.TryGetValue(mesh.Vertices[v], out var its)) its.Add(f); else at[mesh.Vertices[v]] = [f];
        var piece = some.ToHashSet();
        var next = new Stack<int>(piece);
        while (next.TryPop(out var f)) foreach (var v in faces[f].Vertices) foreach (var g in at[mesh.Vertices[v]]) if (piece.Add(g)) next.Push(g);
        return piece;
    }

    // ---- on a copy ----

    // The one that leaves least of it to be seen in its pose, and no more in the others. first: the first that is good enough, for it reaches least far.
    private static (string Step, float Was, float Left) Best(Studio studio, Model model, Finding found, IReadOnlyList<(string Clip, float Frame)> poses, IReadOnlyList<MeshBacks.Sight> sights, string[] steps, bool first = false)
    {
        if (steps.Length == 0) return ("", 0f, 0f);
        (string Clip, float Frame)[] here = found.Clip.Length > 0 ? [(found.Clip, found.Frame)] : [];
        var others = poses.Where(p => !here.Contains(p)).Take(Beside).ToArray();
        var near = 0.12f * HeightOf(model.Source);
        float There(Model m) => Faults.Find(m, here, sights).Where(f => f.Fault && f.Clip == found.Clip && (f.What == found.What || f.What is Faults.Through or Faults.Hole) && Vector3.Distance(f.At, found.At) < near).Sum(f => f.Area);
        float Whole(Model m) => Faults.Find(m, [.. here, .. others], sights).Where(f => f.Fault).Sum(f => f.Area);
        var was = There(model);
        if (was <= 0f) return ("", 0f, 0f);
        var tried = Together.Of(steps.Length, i => Tried.Made(studio, model, $"edit {model.Name} do=\"{steps[i]}\"") is { } made ? (Made: (Model?)made, Left: There(made)) : (Made: null, Left: float.MaxValue));
        var whole = new Lazy<float>(() => Whole(model));
        foreach (var i in Enumerable.Range(0, steps.Length).Where(i => tried[i].Left <= was * Mends).OrderBy(i => first ? 0f : tried[i].Left).ThenBy(i => i))
            if (Whole(tried[i].Made!) is var its && its <= whole.Value * Holds) return ($"edit {model.Name} do=\"{steps[i]}\"", was, tried[i].Left);
        return ("", 0f, 0f);
    }
}

// The poses `check` goes by stay the same from edit to edit: those it chose first, or those of the older one with since=, and beside them what
// shows most now. Else what an edit mends is gone from the list because another clip was looked at.
public static class PosesKept
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Studio, Dictionary<string, List<(string Clip, float Frame)>>> Chosen = [];

    public static List<(string Clip, float Frame)> With(Studio studio, Model model, int count, List<(string Clip, float Frame)> now, Model? older, Func<Model, List<(string, float)>> choose)
    {
        List<(string Clip, float Frame)>? first;
        if (older != null) first = older.Rigged ? choose(older) : [];
        else
        {
            var chosen = Chosen.GetOrCreateValue(studio);
            lock (chosen) if (!chosen.TryGetValue($"{Path.GetFullPath(model.File).ToLowerInvariant()} {count}", out first)) chosen[$"{Path.GetFullPath(model.File).ToLowerInvariant()} {count}"] = first = now;
        }
        return [.. first.Where(p => model.Played.Contains(p.Clip, StringComparer.OrdinalIgnoreCase)).Concat(now).Distinct()];
    }
}
