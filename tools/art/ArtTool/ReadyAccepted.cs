//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  `ready accepted=light`: what somebody let stand of planes off their light, over all meshes and their clips or those named, the worst first, for somebody who didn't
//  make them: whose word it is and why, near pictures of each, and beside each the call that takes the word back. By the kept files alone; nothing is asked anew.
//  A mesh that has changed since it was asked is named: what of its rows still stands only `ready` knows.
//

using System.Globalization;
using System.IO.Enumeration;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static partial class Ready
{
    private static readonly string[] OfLight = ["light", "smears"];
    private const int PerSheet = 4;

    private static Answer Accepted(Studio studio, string[] names, Args args)
    {
        if (args.Text("accepted") is not "light" and var other) throw new ArtException($"accepted={other}: only `light` is listed so, the planes that are off their light");
        var all = new List<(string Subject, ReadyRow Row, ReadySaid Said, float Degrees)>();
        var (met, marks, gone) = (new HashSet<string>(), new ReadyMarks(studio.Game, studio.Drafts), new SortedDictionary<string, bool>(StringComparer.Ordinal));
        foreach (var file in studio.Game.Files(ReadyRecord.Extension).Order(StringComparer.Ordinal))
        {
            var record = ReadyRecord.Load(file);
            var fits = names.Where(n => FileSystemName.MatchesSimpleExpression(n, record.Subject) || FileSystemName.MatchesSimpleExpression(n, record.Subject.Split(':')[0])).ToArray();
            if (names.Length > 0 && fits.Length == 0) continue;
            met.UnionWith(fits);
            foreach (var (part, row) in record.Rows.Where(r => OfLight.Contains(r.Part) && r.Row.State != ReadyState.Passed))
                if (Holding(record, part, row, out _) is { } said)
                    if (said.Of.Any(f => (row.Held.Length == 0 || row.Held.Contains(f.Path)) && marks.Of(f.Path) != f.Mark)) gone[record.Subject] = true;
                    else all.Add((record.Subject, row, said, Turned(row.Says)));
            if (all.Exists(a => a.Subject == record.Subject) && record.Files.Any(f => f.Value.Parts.Any(OfLight.Contains) && marks.Of(f.Key) != f.Value.Mark)) gone.TryAdd(record.Subject, false);
        }
        var text = new StringBuilder();
        foreach (var name in names.Except(met)) text.Append($"{name}: nobody accepted, saw or kept anything of it\n");
        foreach (var (subject, lapsed) in gone) text.Append($"{subject} or what it goes by has changed since it was asked: `ready {subject}` first, for {(lapsed ? "a word said of it holds no longer, and " : "")}its rows here can be gone or open by now\n");
        if (all.Count == 0) return new Answer { Text = text.Append("no plane off its light is accepted").ToString() };
        all = [.. all.OrderByDescending(a => a.Degrees).ThenByDescending(a => a.Row.Size).ThenBy(a => a.Subject, StringComparer.Ordinal)];
        text.Insert(0, $"{Steps.Of(all.Count, "rows")} of planes off their light accepted, on {(all.Select(a => a.Subject.Split(':')[0]).Distinct().Count() is > 1 and var many ? $"{many} meshes" : "1 mesh")}, {all.Count(a => a.Said.Maker)} by their maker; the worst first\n");
        var pictured = new List<(Model Model, Finding Finding, string Label)>();
        var leaks = new Dictionary<string, List<Leak>>();
        for (var i = 0; i < all.Count; i++)
        {
            var (subject, row, said, degrees) = all[i];
            text.Append(FormattableString.Invariant($"{i + 1}. {subject} {row.Id}: up to {degrees:0} degrees, {row.Size:0.#}{row.Unit}. {row.Says}\n"));
            text.Append($"   \"{said.Words}\", {(said.Seen ? "seen" : "accepted")} by {said.By} on {said.On}{(said.Maker ? ", ITS MAKER" : "")}\n   to take it back: ready {subject} back={row.Id}\n");
            if (args.Text("picture") == "false") continue;
            try
            {
                var model = studio.Model(subject.Split(':')[0], studio.Game.Root);
                if (!leaks.TryGetValue(model.Name, out var its)) leaks[model.Name] = its = new LeakRows(model, Cameras.For(model, Cameras.Of(studio.Game, args))).Find([]);
                if (Place(model, subject, row, its) is { } place) pictured.Add((model, place, $"{i + 1}"));
            }
            catch (ArtException e) { text.Append($"   no picture: {e.Message}\n"); }
        }
        var answer = new Answer { Text = text.ToString().TrimEnd() };
        foreach (var some in pictured.Chunk(PerSheet)) studio.Sheet(answer, Check.Rows([.. some], args, own: true), "ready_light", args.Only("light", "size"));
        return answer;
    }

    private static float Turned(string says) => Regex.Matches(says, @"([0-9]+) degrees").Select(m => float.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).DefaultIfEmpty(0f).Max();

    // Where a row says it is, as the pictures of `check` take it: its faces, all of them where the plane is found again (a row's words name a few), else those about the spot.
    private static Finding? Place(Model model, string subject, ReadyRow row, List<Leak> leaks)
    {
        float[] near = [.. Regex.Match(row.Says, @"near:(-?[0-9.]+,-?[0-9.]+,-?[0-9.]+)").Groups[1].Value.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(n => float.Parse(n, CultureInfo.InvariantCulture))];
        var at = row.At ?? (near.Length == 3 ? new Vector3(near[0], near[1], near[2]) : null);
        if (at is not { } spot) return null;
        var (mesh, faces) = (model.Whole.Mesh, model.Whole.Mesh.Faces.ToArray());
        const float Reach = 0.06f;
        bool Near(int f, float reach) => MeshFile.IsFaceUsable(faces[f], mesh.Vertices.Count) && Vector3.Distance(Choice.Middle(mesh, faces[f]), spot) < reach;
        int[] its = [.. Regex.Match(row.Says, @"faces:([0-9,-]+)").Groups[1].Value.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(r => r.Split('-')).SelectMany(r => Enumerable.Range(int.Parse(r[0], CultureInfo.InvariantCulture), int.Parse(r[^1], CultureInfo.InvariantCulture) - int.Parse(r[0], CultureInfo.InvariantCulture) + 1))];
        if (its.Length == 0 || its.Any(f => f >= faces.Length || !Near(f, Reach * 10f))) its = [.. Enumerable.Range(0, faces.Length).Where(f => Near(f, Reach))];
        if (its.Length == 0) its = [Enumerable.Range(0, faces.Length).MinBy(f => Vector3.Distance(Choice.Middle(mesh, faces[f]), spot))];
        var plane = leaks.Where(l => !subject.Contains(':') && Vector3.Distance(l.At, spot) < Reach * 0.5f && its.Intersect(l.Faces).Any()).MinBy(l => Vector3.Distance(l.At, spot));
        if (plane != null) its = plane.Faces;
        // A row of a clip, or of light that runs in one, is seen there.
        var moment = Regex.Match(row.Says, @"(\S+) frame ([0-9]+)");
        var clip = subject.Contains(':') ? subject[(subject.IndexOf(':') + 1)..] : moment.Success ? moment.Groups[1].Value : "";
        if (clip.Length > 0 && model.Listed(clip) == null) clip = "";
        var frame = Regex.Match(row.Says, @"frame ([0-9]+)") is { Success: true } when && clip.Length > 0 ? float.Parse(when.Groups[1].Value, CultureInfo.InvariantCulture) : 0f;
        var finding = new Finding { What = row.Id, Faces = its, At = spot, Clip = clip, Frame = frame, Area = its.Sum(f => Choice.Area(mesh, faces[f]).Length() * 0.5f) };
        if (Seen(model.Pose(clip, frame), its) is var (from, middle, reach)) (finding.From, finding.Seen, finding.Area) = (from, middle, MathF.Max(finding.Area, reach * reach * 0.2f));
        return finding;
    }

    // From where most of these faces is seen, nothing before them, the middle of what one sees there, and how far from it they go.
    private static (Vector3 From, Vector3 Middle, float Reach)? Seen(List<Surface> surfaces, int[] its)
    {
        var (all, wanted, points) = (surfaces.SelectMany(s => Enumerable.Range(0, s.Indices.Length / 3).Select(t => t < (s.Faces?.Length ?? 0) ? s.Faces![t] : -1)).ToArray(), its.ToHashSet(), new List<Vector3>());
        foreach (var (face, a, b, c) in Surface.Triangles(surfaces)) if (wanted.Contains(face)) points.AddRange([a.Position, b.Position, c.Position]);
        if (points.Count == 0) return null;
        var middle = points.Aggregate(Vector3.Zero, (s, p) => s + p) / points.Count;
        var (flat, reach, best, gate) = (Breaks.Flat(surfaces), points.Max(p => Vector3.Distance(p, middle)) * 1.1f, (Count: 0, From: Vector3.Zero, At: Vector3.Zero), new Lock());
        Parallel.ForEach(MeshBacks.Views.Where(v => v.Y > -0.6f), Skin.Quarter, eye =>
        {
            if (flat.Draw(eye, 160, middle, reach) is not { } p) return;
            var (count, sum) = (0, Vector3.Zero);
            for (var i = 0; i < p.Face.Length; i++)
                if (p.Face[i] >= 0 && !p.Back[i] && wanted.Contains(all[p.Face[i]])) (count, sum) = (count + 1, sum + p.Place(i % p.Width, i / p.Width, p.Depth[i]));
            lock (gate) if (count > best.Count) best = (count, eye, sum / count);
        });
        return best.Count > 0 ? (best.From, best.At, points.Max(p => Vector3.Distance(p, best.At))) : null;
    }

    // An acceptance or a look taken back: the row is open again.
    private static Answer Back(Studio studio, ReadySubject subject, Args args)
    {
        var id = args.Text("back")!.Trim();
        var record = ReadyRecord.Load(subject.Record);
        if (record.Said.Find(s => s.Id == id) is not { } said) throw new ArtException($"nobody said anything of `{id}`{(record.Said.Count > 0 ? $"; of {string.Join(", ", record.Said.Select(s => s.Id))}" : "")}");
        record.Said.Remove(said);
        record.Save(subject.Record);
        var report = Of(studio, subject, args.Only("mesh"));
        return new Answer { Text = $"{id}: what {said.By} said of it is taken back. {report.Line()}", Code = report.IsReady ? 0 : 1 };
    }
}
