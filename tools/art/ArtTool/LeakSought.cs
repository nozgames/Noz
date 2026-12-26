//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The step of each leak, sought on the mesh as it is and kept with it: many of them side by side, and whoever tells the same leak again
//  (`check`, two parts of `ready`, its `mend=`) seeks nothing. Only the names a step gives depend on those told before it: they are
//  given when it is told.
//

using System.Text.RegularExpressions;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class LeakRows
{
    // Mend: what it was sought with, for good: whoever seeks on takes another (LeakMend.For). Two: what leaks into what.
    // Alone: what the step does by itself.
    private sealed record Sought(LeakMend Mend, int Island, string Two, string Step, Together.Alone? Alone);

    // All of them at once beforehand: telling them one after the other is quick then.
    public void Ahead(IEnumerable<Leak> leaks)
    {
        Action[] each = [.. leaks.Where(l => l.Kind is not (LeakKind.Runs or LeakKind.Folds)).Select(l => (Action)(() => Of(l)))];
        if (each.Length < 2) return;
        each[0]();                                      // what they share is there then, and none waits for another
        Art.Together.Ahead($"steps for the light of {_model.Name}", each[1..]);
    }

    private Sought Of(Leak leak)
    {
        var (face, steps) = (leak.Faces[0], leak.Kind is not (LeakKind.Runs or LeakKind.Folds));
        // What a fold's border is sought by is its pose, and light that runs has none: of those only the mesh is kept.
        return KeptOf.Get(_model, $"leak step {(steps ? leak.Kind : "")} {IsWalls(leak)} {face}", () =>
        {
            var mend = KeptOf.Get(_model, $"leak mesh {_model.Whole.PropOf(face)?.First ?? -1}", () => new LeakMend(_model, face)).For(face);
            var island = mend.Ours ? mend.Leaks.Of[mend.Own([face])[0]] : -1;
            var step = steps ? Seek(leak, mend, island) : "";
            return new Sought(mend, island, steps && leak.Kind is not (LeakKind.NoWay or LeakKind.Stops) ? Between(mend, island) : "", step, step.Length > 0 ? Together.Of(mend, step, island) : null);
        });
    }

    // A few walls round nothing: each is a plane, and what parts them are the edges between them.
    private static bool IsWalls(Leak leak) => leak.Zero && leak.Faces.Length <= Walls;
    private static string Seek(Leak leak, LeakMend mend, int island) => mend.Ours && IsWalls(leak) ? Marks(mend, island) : mend.Step(leak.Kind, island);

    // A step with names that none of those told before it gives, the next free ones, as the search itself counts them; null: one of its names
    // has no number, and another step may be found without it.
    internal static string? Renamed(LeakMend mend, string step, HashSet<string> given)
    {
        var names = Regex.Matches(step, " to=([^ ;]+)").Select(m => m.Groups[1].Value).Distinct().ToArray();
        if (!names.Any(given.Contains)) return step;
        var (taken, to) = (mend.Mesh.Faces.Select(f => f.Plane).Concat(given).ToHashSet(StringComparer.Ordinal), new Dictionary<string, string>());
        foreach (var name in names)
        {
            if (Regex.Match(name, "^(.+)_[0-9]+$") is not { Success: true } its) return null;
            var n = 2;
            while (!taken.Add($"{its.Groups[1].Value}_{n}")) n++;
            to[name] = $"{its.Groups[1].Value}_{n}";
        }
        return Regex.Replace(step, " to=([^ ;]+)", m => " to=" + to[m.Groups[1].Value]);
    }
}
