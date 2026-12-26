//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  One line at the end of an answer that names the shorter way, at the moment it would have helped: the same step dozens
//  of times, or a .mesh that changed on the disk since this tool last answered about it.
//
//  Whoever changed the file is not known: the user saves from the editor, and that is no fault. So the line says what
//  changed and names the step for "if it was a script". Nothing is said when git put it there (a checkout, a merge), when the
//  tool wrote it itself, and of each change once.
//

using System.Text;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed class Hints(Game game)
{
    public readonly Runs Runs = new();                  // calls one after the other of which one could have done all
    public const int Dozens = 24;
    private const int Kept = 60;

    // ---- the same step again and again ----

    // What takes the place of so many, by the step. One without a shorter way isn't here.
    private static readonly Dictionary<string, string> Shorter = new(StringComparer.OrdinalIgnoreCase)
    {
        ["plane"] = "`plane all by=island tone=mean` names every island there is at once, `plane <faces> like=<mesh>` takes those of a mesh that has the same faces",
        ["weights"] = "`weights <faces> from=<an approved mesh>`, `weights <faces> fade=<bone>,<bone>` and one `weights points near:x,y,z,r smooth=40 both=on` round the joint do a whole limb",
        ["move"] = "`corners name=x,y,z ..` moves any number of named ones, `move .. soft=0.08` takes what is round it along, `look sheet=` gives the one step that brings all to the drawing",
        ["scale"] = "`scale ring:<bone>@0.2,0.5,0.8 by= soft=0.15` takes several rows in one",
        ["colour"] = "`colour all sheet=<drawing>` or `colour all tone=mean` does every plane in one, and names with commas are one step",
        ["add"] = "`corners` and `planes` make a whole form in one call, out of a file too; `fill`, `bridge` and `thicken` make what closes and joins",
        ["delete"] = "names with commas are one step: `delete plane:a,b,c*`",
        ["weld"] = "`weld all` takes every place in one",
        ["straight"] = "`straight <faces> corners=a:b:c:d` lays a border with all its bends in one",
    };

    // before: how many of each verb the draft's calls had since it was last saved. Said when it comes to two dozen, and of
    // each call that has as many by itself.
    public static string? Again(IEnumerable<string> before, IReadOnlyList<string> steps)
    {
        static string Verb(string step) => step.Split(' ', 2)[0].ToLowerInvariant() is var verb && verb == "color" ? "colour" : verb;
        var earlier = before.GroupBy(Verb).ToDictionary(g => g.Key, g => g.Count());
        foreach (var (verb, now) in steps.GroupBy(Verb).Select(g => (g.Key, g.Count())).OrderByDescending(g => g.Item2))
        {
            var had = earlier.GetValueOrDefault(verb);
            if (Shorter.TryGetValue(verb, out var way) && (now >= Dozens || had < Dozens && had + now >= Dozens)) return $"hint: {had + now} `{verb}` steps so far: {way}. What differs each time goes into a file, a step a line: do=<name>.steps";
        }
        return null;
    }

    // ---- the file changed outside ----

    private readonly List<(string Path, string Text)> _known = [];     // under its own lock: calls that read run side by side

    // The file is as this tool wrote it.
    public void Wrote(string path) { if (File.Exists(path)) Know(path, File.ReadAllText(path)); }

    // Answers with what was known of it.
    private string? Know(string path, string text)
    {
        lock (_known)
        {
            var at = _known.FindIndex(k => MeshFile.SamePath(k.Path, path));
            var before = at >= 0 ? _known[at].Text : null;
            if (at >= 0) _known.RemoveAt(at);
            _known.Add((path, text));
            if (_known.Count > Kept) _known.RemoveAt(0);
            return before;
        }
    }

    // A call was about this mesh: what is to say of its file, null: nothing.
    public string? Outside(string path)
    {
        if (!File.Exists(path) || !path.EndsWith(".mesh", StringComparison.OrdinalIgnoreCase)) return null;
        var now = File.ReadAllText(path);
        var before = Know(path, now);
        if (before == null || before == now || InGit(path, now)) return null;
        try { return Said(MeshFile.Parse(before, path), MeshFile.Parse(now, path)) is { } said ? $"hint: {game.Short(path)} was written outside this tool since its last answer: {said}" : null; }
        catch (Exception e) when (e is KdlException or InvalidDataException) { return null; }
    }

    // Line ends apart: git may have written them otherwise.
    private static bool InGit(string path, string text)
    {
        try { return Studio.TextAt(path, "HEAD").Replace("\r\n", "\n") == text.Replace("\r\n", "\n"); }
        catch (ArtException) { return false; }
    }

    private static string? Said(MeshFile before, MeshFile now)
    {
        var (a, b) = (before.Faces.ToArray(), now.Faces.ToArray());
        var (what, steps) = (new List<string>(), new List<string>());
        void Told(int count, string one, string many, string way)
        {
            if (count == 0) return;
            what.Add($"{count} {(count == 1 ? one : many)}");
            steps.Add(way);
        }
        var alike = a.Length == b.Length && before.Vertices.Count == now.Vertices.Count && a.Zip(b).All(f => f.First.Vertices.AsSpan().SequenceEqual(f.Second.Vertices));
        if (!alike)
        {
            what.Add($"{a.Length} faces are now {b.Length}, or lie otherwise");
            steps.Add("`cut`, `fill`, `join`, `planes`, `mirror x>0 replace=on`");
        }
        else
        {
            Told(a.Zip(b).Count(f => f.First.Plane != f.Second.Plane), "face in another plane", "faces in another plane", "`plane <faces> to=name tone=`, `plane all by=island`");
            Told(a.Zip(b).Count(f => f.First.Gradient != f.Second.Gradient || Enumerable.Range(0, f.First.Vertices.Length).Any(k => f.First.CornerTone(k) != f.Second.CornerTone(k))), "face of another colour", "faces of another colour", "`colour <faces> gradient= tone=`, `colour all tone=mean`");
            Told(Enumerable.Range(0, now.Vertices.Count).Count(v => before.Vertices[v] != now.Vertices[v]), "vertex moved", "vertices moved", "`move <what> by= soft=`, `corners name=x,y,z ..`, `scale ring:<bone>@0.5 by=`");
            Told(Enumerable.Range(0, now.Vertices.Count).Count(v => !Same(before.WeightsOf(v), now.WeightsOf(v))), "vertex weighted otherwise", "vertices weighted otherwise", "`weights <what> smooth=`, `from=<mesh>`, `fade=<bone>,<bone>`");
            if (!before.SharpEdges.ToHashSet().SetEquals(now.SharpEdges)) { what.Add("other sharp edges"); steps.Add("`plane all`, `straight <faces> corners=`"); }
        }
        if (what.Count == 0) return null;                      // a clip listed, a setting: nothing an edit's step does better
        return $"{string.Join(", ", what)}. From the editor: it is kept, go on. By a script of yours: `edit` does it in one call, checked and with undo: {string.Join("; ", steps.Take(2))}";
    }

    private static bool Same(MeshWeight[]? a, MeshWeight[]? b) => a == null || b == null ? a == b : a.SequenceEqual(b);
}
