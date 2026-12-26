//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Why `check` and `ready` see what they name, where the place itself doesn't show it, and the step for it, done on a copy before it is told:
//
//      a cloth that folds inside out in a pose   the share of a bone jumps from one row to the next instead of rising evenly
//      a hole                                     the open edge behind it: that is what is closed, not the faces one looks in past
//      what lies under and comes through          the weights of what covers it; at rest it is laid under that
//
//  A step that mends its place and breaks another (Brings) is not told as one: the answer says what it brings.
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

    // Whether there may be more to say of it than its place: that takes some tries, so `check` says it on asking (why=true), and `ready` always.
    public static bool May(Model model, Finding found) => found.Fault && found.Faces.Length > 0 && (found.What == Faults.Hole || found.What == Under.What && found.By.Length > 0 || found.What == Faults.Through && found.Clip.Length > 0 && model.Rigged);

    // In words and with the step. "": not known, or nothing that was tried mends it; words without a step: what mends it breaks something else. poses: those that are looked at besides.
    public static (string Says, string Step) Of(Studio studio, Model model, Finding found, IReadOnlyList<(string Clip, float Frame)> poses, IReadOnlyList<MeshBacks.Sight> sights)
    {
        if (!May(model, found) || !File.Exists(model.File)) return None;
        // The tries take longer than all the rest of a `check` that was asked before: what came of them stays with the mesh, until a step is taken back.
        var why = FormattableString.Invariant($"why {found.What} {found.Clip} {found.Frame:R} {found.At.X:R} {found.At.Y:R} {found.At.Z:R} {found.Area:R} {string.Join(',', found.Faces)} {string.Join(',', found.By)} {string.Join(',', poses.Select(p => FormattableString.Invariant($"{p.Clip} {p.Frame:R}")))} {KeptOf.Sights(sights)}");
        return KeptOf.Get(model, $"{why} {studio.Drafts.Of(model.File).UndoneKey}", () =>
        {
            // What lets one in is an edge of all that hangs together there: that goes by the whole mesh.
            if (found.What == Faults.Hole || !model.Rigged) return new Known(found.What == Faults.Hole ? Hole(studio, model, found, poses, sights) : Under.What == found.What ? Lies(studio, model, found, sights) : Uneven(studio, model, found, poses, sights));
            // And after an edit that doesn't reach the place. A step is held to what all of the mesh shows in the poses it is looked at in.
            var under = found.What == Under.What;
            var shown = under ? 0f : Asked(poses, (found.Clip, found.Frame)).Sum(p => Whole(Faults.In(model, p.Clip, p.Frame, sights)));
            return Tried.Stays(studio, model, FormattableString.Invariant($"{why} {shown:R}"), "", found.At, Clips(model), () => new Known(under ? Lies(studio, model, found, sights) : Uneven(studio, model, found, poses, sights)), k => 2L * (k.Its.Says.Length + k.Its.Step.Length), numbered: true);
        }).Its;
    }

    // The pose it was found in, and the others a step for it is held to.
    private static IEnumerable<(string Clip, float Frame)> Asked(IReadOnlyList<(string Clip, float Frame)> poses, (string, float) here) => poses.Where(p => p != here).Take(Beside).Prepend(here);
    private static float Whole(IEnumerable<Finding> all) => all.Where(f => f.Fault).Sum(f => f.Area);

    // All that moves it, with what is worn on it.
    private static UInt128 Clips(Model model)
    {
        var key = new KeyOf();
        foreach (var clip in model.Readable(out _)) if (model.Listed(clip) is { } its) key.Add(clip).Add(TakeKey.Of(model.Take(model.Read(its))));
        foreach (var file in model.Files.Where(f => f != model.File && !f.EndsWith(AnimFile.Extension, StringComparison.OrdinalIgnoreCase))) key.Add($"{file} {MeshConvert.FileMark.Of(file)}");
        return key.Done;
    }

    private sealed record Known((string Says, string Step) Its);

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
        var (step, was, left, brings) = Best(studio, model, found, poses, sights, [.. steps.Select(s => s + " both=on"), .. steps]);
        return step.Length == 0 ? (brings, "") : (FormattableString.Invariant($"it folds inside out: the share of {MeshWhole.LastOf(leap.Bone)} jumps by {leap.By:0.00} in {leap.Over * 1000f:0} mm at near:{leap.At.X:0.###},{leap.At.Y:0.###},{leap.At.Z:0.###},0.05. Let it rise evenly from row to row, cloth and lining alike; tried on a copy: {was * 1e4f:0.#} -> {left * 1e4f:0.#} cm2 there"), step);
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
        var (step, was, left, brings) = Best(studio, model, found, poses, sights, steps);
        if (step.Length == 0) return (brings, "");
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

    // ---- what lies under and comes through ----

    private static (string, string) Lies(Studio studio, Model model, Finding found, IReadOnlyList<MeshBacks.Sight> sights)
    {
        var step = Under.Step(model, found);
        // Alike on the other side, it is mended there as well.
        var faces = model.Source.Faces.ToArray();
        if (found.Clip.Length > 0 && step.Length > 0 && BothSides.Are(model.Source, found.Faces.Where(f => f < faces.Length).SelectMany(f => faces[f].Vertices)) && step[..^1] + " both=on\"" is var both && Tried.Made(studio, model, both) != null) step = both;
        var made = Tried.Made(studio, model, step);
        // Skin and sleeve can hang on different limbs: then on whichever is nearest.
        if (made == null && found.Clip.Length > 0 && step.Replace(" like=", " limb=off like=", StringComparison.Ordinal) is var any && Tried.Made(studio, model, any) is { } off) (step, made) = (any, off);
        // Where it takes neighbours apart, let run out over what lies beside; and no step where that does so too.
        if (made != null && Tried.Tears(made) && step[..^1] + " fade=0.05\"" is var wider && Tried.Made(studio, model, wider) is { } soft)
        {
            if (Tried.Tears(soft)) return ($"no step: `{Told(step)}` takes corners apart that went together, and the skin would tear there", "");
            (step, made) = (wider, soft);
        }
        if (made == null) return Tried.Fails(studio, model, step) is not { Length: > 0 } fails ? None : fails == Tried.Undone ? (Taken(step), "") : ($"no step: `{Told(step)}` can't be done on a copy: {fails}", "");
        var near = 0.06f * HeightOf(model.Source);
        string[] clips = found.Clip.Length > 0 ? [found.Clip] : [];
        var left = Under.In(studio.Game, made, sights, clips, model, still: clips.Length == 0, Near.Of(model, made).After).Where(f => f.Fault && Vector3.Distance(f.At, found.At) < near).Sum(f => f.Area);
        var tried = FormattableString.Invariant($"{found.Area * 1e4f:0.#} -> {left * 1e4f:0.#} cm2 there");
        if (left > found.Area * Mends) return ($"tried on a copy, `{Told(step)}` doesn't mend it: {tried}", "");
        return Brings.Of(studio, model, made, found.Clip, found.Frame) is { Length: > 0 } brings ? (Instead(step, tried, brings), "") : ($"tried on a copy: {tried}", step);
    }

    // ---- on a copy ----

    private static string Told(string step) => step.Split('"')[1] is var said && said.Length > 100 ? said[..100] + ".." : said;
    private static string Taken(string step) => $"no step: `{Told(step)}` {Tried.Undone}";
    private static string Instead(string step, string tried, string brings) => $"no step: `{Told(step)}` mends it on a copy ({tried}), but then there is, newly: {brings}";

    // The first of them that leaves little enough of it to be seen in its pose, and no more in the others: the nearest edge, the shortest reach.
    // Brings: what the first of them breaks elsewhere, where all do.
    private static (string Step, float Was, float Left, string Brings) Best(Studio studio, Model model, Finding found, IReadOnlyList<(string Clip, float Frame)> poses, IReadOnlyList<MeshBacks.Sight> sights, string[] steps)
    {
        var here = (found.Clip, found.Frame);
        var others = Asked(poses, here).Skip(1).ToArray();
        var near = 0.12f * HeightOf(model.Source);
        List<Finding> In(Model m, (string Clip, float Frame) pose) => Faults.In(m, pose.Clip, pose.Frame, sights);
        float There(List<Finding> all) => all.Where(f => f.Fault && (f.What == found.What || f.What is Faults.Through or Faults.Hole) && Vector3.Distance(f.At, found.At) < near).Sum(f => f.Area);
        if (steps.Length == 0 || In(model, here) is var now && There(now) <= 0f) return ("", 0f, 0f, "");
        var brings = "";
        var (was, whole) = (There(now), new Lazy<float>(() => Whole(now) + others.Sum(p => Whole(In(model, p)))));
        // One pose after the other, until it is too much.
        bool More(Model made, List<Finding> then)
        {
            var (its, rest) = (Whole(then), 0.0);
            for (var i = 0; i < others.Length && its + (float)rest <= whole.Value * Holds; i++) rest += Whole(In(made, others[i]));
            return its + (float)rest > whole.Value * Holds;
        }
        foreach (var step in steps)
        {
            var call = $"edit {model.Name} do=\"{step}\"";
            if (Tried.Made(studio, model, call) is not { } made)
            {
                if (brings.Length == 0 && Tried.Fails(studio, model, call) == Tried.Undone) brings = Taken(call);
                continue;
            }
            var then = In(made, here);
            if (There(then) is var left && (left > was * Mends || More(made, then))) continue;
            if (Brings.Of(studio, model, made, found.Clip, found.Frame) is not { Length: > 0 } brought) return (call, was, left, "");
            if (brings.Length == 0) brings = Instead(call, FormattableString.Invariant($"{was * 1e4f:0.#} -> {left * 1e4f:0.#} cm2 there"), brought);
        }
        return ("", 0f, 0f, brings);
    }
}
