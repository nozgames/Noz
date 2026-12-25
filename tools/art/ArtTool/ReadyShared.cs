//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A clip many bodies take from their parent mesh is one motion: it is looked at once, on the mesh whose clip it is, its owner. On each
//  of the others `ready` asks what that body makes of it, and tells only what the owner hasn't as well. Parts that are Once are the
//  owner's alone. Where the skin breaks and light runs is the body's own, in whichever clip: `ready <mesh>` tells each place once.
//

using System.Text;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static partial class Ready
{
    private const int SharedRule = 100;                 // on a body that shares it a part tells less than on the owner

    // Null: the clip is the mesh's own. A parent without a surface shows nothing: then each body is looked at.
    private static string? OwnerOf(MeshFile mesh, MeshClipRef? clip) => clip is { Own: false } && mesh.ParentMesh is { Vertices.Count: > 0 } parent ? Path.GetFullPath(parent.File) : null;

    public static string? OwnerOf(Model model, string clip) => OwnerOf(model.Source, model.Listed(clip));

    public static string NameOf(string mesh) => Path.GetFileNameWithoutExtension(mesh);

    // What is asked of it today. owner: the mesh whose clip it is, where that is another.
    private static ReadyPart[] PartsOf(Game game, string kind, string subject, string? owner)
    {
        ReadyPart[] parts = [.. Parts.Where(p => p.Kind == kind), .. Game(game, kind, subject, owner)];
        return owner == null ? parts : [.. parts.Where(p => !p.Once).Select(p => p with { Rule = p.Rule + SharedRule, Rows = w => p.Rows(w).Select(r => ForThisBody(w, r)) })];
    }

    // A step on it would change the clip of them all: one's own is made from it.
    private static ReadyRow ForThisBody(ReadyWork work, ReadyRow row)
    {
        row.Try = row.Try.Replace($"clip {work.Subject.Name} do=", $"clip {work.Subject.Name} from={work.Subject.Clip} do=", StringComparison.Ordinal);
        return row;
    }

    // Told with a body's own rows: where it is looked at, and how that stands by its kept file.
    private static string SharedWith(Studio studio, ReadySubject subject)
    {
        if (subject.Owner is not { } owner) return "";
        var its = $"{NameOf(owner)}:{subject.Clip}";
        return $"a clip of {NameOf(owner)}, looked at there ({(OwnerReady(studio, owner, subject.Clip!) ? "ready" : $"not ready: ready {its}")}): here is asked what {subject.Model.Name} makes of it; where its skin breaks or light runs: ready {subject.Model.Name}";
    }

    private static bool OwnerReady(Studio studio, string owner, string clip)
    {
        var model = studio.Model(owner, studio.Game.Root);
        return Stand(studio, $"{model.Name}:{clip}", ClipRecord(studio, model, clip), null) == Standing.Ready;
    }

    // After the lines of many: the owners that were not asked themselves, each once.
    private static string Owners(Studio studio, IReadOnlyList<ReadySubject> subjects)
    {
        var text = new StringBuilder();
        var asked = subjects.Select(s => s.Record).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var its in subjects.Where(s => s.Owner != null).GroupBy(s => s.Owner!, StringComparer.OrdinalIgnoreCase))
        {
            var model = studio.Model(its.Key, studio.Game.Root);
            string[] clips = [.. its.Select(s => s.Clip!).Distinct().Where(c => !asked.Contains(ClipRecord(studio, model, c)))];
            string[] none = [.. clips.Where(c => !OwnerReady(studio, its.Key, c))];
            if (none.Length > 0) text.Append($"{Look.Few(none, 6)}: {(none.Length > 1 ? "clips" : "a clip")} of {model.Name}, looked at there, and not ready: ready {model.Name}:{(none.Length > 1 ? "*" : none[0])}\n");
        }
        return text.ToString();
    }

    // ---- by its kept file ----

    public enum Standing { Ready, Open, Behind }        // Behind: never asked, or not of what it is now

    public static Standing Stand(Studio studio, string subject, string path, string? owner, ReadyMarks? marks = null)
    {
        marks ??= new ReadyMarks(studio.Game, studio.Drafts);
        var parts = PartsOf(studio.Game, Clip, subject, owner);
        var report = new Report(subject, Last(studio.Game, path, marks, parts));
        report.Take(report.Record);
        if (report.Record.Parts.Count == 0 || Behind(report.Record, marks, parts).Length > 0) return Standing.Behind;
        return report.IsReady ? Standing.Ready : Standing.Open;
    }

    // The records of the clips a mesh plays.
    public static IEnumerable<(string Clip, string Subject, string Record, string? Owner)> RecordsOf(Studio studio, Model model) =>
        model.Played.Select(c => (c, $"{model.Name}:{c}", RecordOf(model.File, Path.GetFullPath(model.Source.ClipPath(model.Listed(c)!))), OwnerOf(model, c)));
}
