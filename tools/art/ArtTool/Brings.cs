//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What a step breaks that it was not printed for, seen on the copy it was tried on: a lid that closes a hole and comes out through the sleeve
//  over it. By the looks of `check`, near what the step changes: at rest, in the pose of its fault, and in those that bend the place most.
//  A step that brings such a fault is not printed; the answer says what was tried and what came of it.
//

using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class Brings
{
    // also: moments besides, those of the fault it was made for: a clip that bends the place most may not show what a test pose does.
    // In words, "": nothing that one sees. A gap of a few pixels, as any hem has, is none.
    public static string Of(Studio studio, Model before, Model after, string clip = "", float frame = 0f, IEnumerable<(string Clip, float Frame)>? also = null)
    {
        using var spent = Spent.On(Spent.Brings);
        var cameras = Cameras.Of(studio.Game, new([], studio.Game.Root));
        var (seen, saw) = (Cameras.For(after, cameras), Cameras.For(before, cameras));
        var (old, its) = Near.Of(before, after);
        List<(string Clip, float Frame)> poses = [.. Broke.Moments(before, after, old, its)];
        if (clip.Length > 0 && !poses.Contains((clip, frame))) poses.Add((clip, frame));
        poses.AddRange((also ?? []).Except(poses).ToArray());
        string[] clips = [.. poses.Select(p => p.Clip).Distinct()];
        var rigged = after.Rigged && before.Rigged;
        if (rigged && Teeth.Since(studio, before, after) is { Count: > 0 } teeth) return $"the border {teeth[0].One}/{teeth[0].Other} in teeth with the arm raised";
        // Weights alone change nothing at rest. What the mesh showed before is known after the first step that is asked of it.
        var stands = rigged && Same(before.Source, after.Source);
        List<Finding> had = [.. Together.Of(poses.Count + 1, i => i > 0 ? Faults.In(before, poses[i - 1].Clip, poses[i - 1].Frame, saw) : stands ? [] : Faults.Find(before, [], saw)).SelectMany(h => h)];
        // One pose after the other, and the cloth last: most steps that break something do so in the first ones, and the first that is seen is told.
        // One that is new whatever else is found is told at once; where it may be an old one, that goes by all of them (MeshFault.Known).
        var (holes, sure) = (new List<Finding>(), true);
        for (var i = 0; i <= poses.Count; i++)
        {
            var now = i > 0 ? Faults.In(after, poses[i - 1].Clip, poses[i - 1].Frame, seen) : stands ? [] : Faults.Find(after, [], seen);
            foreach (var one in now.Where(Counts).TakeWhile(_ => sure))
            {
                if (Fresh(had, [one]) != null) return Short(one);
                sure = false;
            }
            holes.AddRange(now);
        }
        if (Fresh(had, holes) is { } hole) return Short(hole);
        return Cloth(studio, before, after, clips, old, its) is { } cloth ? Short(cloth) : "";

        Finding? Fresh(List<Finding> was, List<Finding> now) => Check.New(before, was, after, now).Find(Counts);
    }

    public static bool Counts(Finding f) => f.Fault && (f.Share <= 0f || f.Pixels >= Faults.Plainly || f.What == Under.What);

    // What comes through a cloth in these clips that didn't before.
    public static Finding? Cloth(Studio studio, Model before, Model after, string[] clips, Near old, Near its)
    {
        var cameras = Cameras.Of(studio.Game, new([], studio.Game.Root));
        var still = !after.Rigged || !before.Rigged || clips.Length == 0;
        var now = Under.In(studio.Game, after, Cameras.For(after, cameras), clips, after, still, its);
        // Whether it came through before is asked only where something does.
        return now.Exists(f => f.Fault) ? Check.New(before, Under.In(studio.Game, before, Cameras.For(before, cameras), clips, after, still, old), after, now, studio.Game, Cameras.For(before, cameras)).Find(Counts) : null;
    }

    private static bool Same(MeshFile one, MeshFile other) => one.FaceCount == other.FaceCount && one.Vertices.SequenceEqual(other.Vertices) && one.Faces.Zip(other.Faces).All(f => f.First.Vertices.AsSpan().SequenceEqual(f.Second.Vertices));

    public static string Short(Finding f) => FormattableString.Invariant($"{f.What}{(f.Area > 0f ? $", {f.Area * 1e4f:0.#} cm2" : "")}{(f.Share > 0f ? $", {f.Pixels:0} px" : "")}{(f.Clip.Length > 0 ? $", in {f.Clip} frame {f.Frame:0}" : "")}, near:{f.At.X:0.###},{f.At.Y:0.###},{f.At.Z:0.###},{MathF.Max(MathF.Sqrt(f.Area) * 1.5f, 0.05f):0.##}");
}
