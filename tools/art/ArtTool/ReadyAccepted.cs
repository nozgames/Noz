//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  `ready accepted=light`: what somebody let stand of planes off their light, over all meshes and their clips or those named, the worst first, for somebody who didn't
//  make them: whose word it is and why, near pictures of each, and beside each the call that takes the word back. By the kept files alone; nothing is asked anew.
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

    private static Answer Accepted(Studio studio, string[] names, Args args)
    {
        if (args.Text("accepted") is not "light" and var other) throw new ArtException($"accepted={other}: only `light` is listed so, the planes that are off their light");
        var all = new List<(string Subject, ReadyRow Row, ReadySaid Said, float Degrees)>();
        var met = new HashSet<string>();
        foreach (var file in studio.Game.Files(ReadyRecord.Extension).Order(StringComparer.Ordinal))
        {
            var record = ReadyRecord.Load(file);
            var fits = names.Where(n => FileSystemName.MatchesSimpleExpression(n, record.Subject) || FileSystemName.MatchesSimpleExpression(n, record.Subject.Split(':')[0])).ToArray();
            if (names.Length > 0 && fits.Length == 0) continue;
            met.UnionWith(fits);
            foreach (var (part, row) in record.Rows.Where(r => OfLight.Contains(r.Part) && r.Row.State != ReadyState.Passed))
                if (Holding(record, part, row, out _) is { } said) all.Add((record.Subject, row, said, Turned(row.Says)));
        }
        var text = new StringBuilder();
        foreach (var name in names.Except(met)) text.Append($"{name}: nobody accepted, saw or kept anything of it\n");
        if (all.Count == 0) return new Answer { Text = text.Append("no plane off its light is accepted").ToString() };
        all = [.. all.OrderByDescending(a => a.Degrees).ThenByDescending(a => a.Row.Size).ThenBy(a => a.Subject, StringComparer.Ordinal)];
        text.Insert(0, $"{Steps.Of(all.Count, "rows")} of planes off their light accepted, on {(all.Select(a => a.Subject.Split(':')[0]).Distinct().Count() is > 1 and var many ? $"{many} meshes" : "1 mesh")}, {all.Count(a => a.Said.Maker)} by their maker; the worst first\n");
        var pictured = new List<(Model Model, Finding Finding, string Label)>();
        for (var i = 0; i < all.Count; i++)
        {
            var (subject, row, said, degrees) = all[i];
            text.Append(FormattableString.Invariant($"{i + 1}. {subject} {row.Id}: up to {degrees:0} degrees, {row.Size:0.#}{row.Unit}. {row.Says}\n"));
            text.Append($"   \"{said.Words}\", {(said.Seen ? "seen" : "accepted")} by {said.By} on {said.On}{(said.Maker ? ", ITS MAKER" : "")}\n   to take it back: ready {subject} back={row.Id}\n");
            if (args.Text("picture") == "false") continue;
            try { if (studio.Model(subject.Split(':')[0], studio.Game.Root) is var model && Place(model, subject, row) is { } place) pictured.Add((model, place, $"{i + 1}")); }
            catch (ArtException e) { text.Append($"   no picture: {e.Message}\n"); }
        }
        var answer = new Answer { Text = text.ToString().TrimEnd() };
        foreach (var some in pictured.Chunk(Check.Pictured)) studio.Sheet(answer, Check.Rows([.. some], args), "ready_light", args.Only("light", "size"));
        return answer;
    }

    private static float Turned(string says) => Regex.Matches(says, @"([0-9]+) degrees").Select(m => float.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).DefaultIfEmpty(0f).Max();

    // Where a row says it is, as the pictures of `check` take it: its faces, where the mesh still has them there, else those about the spot.
    private static Finding? Place(Model model, string subject, ReadyRow row)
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
        // A row of a clip, or of light that runs in one, is seen there.
        var moment = Regex.Match(row.Says, @"(\S+) frame ([0-9]+)");
        var clip = subject.Contains(':') ? subject[(subject.IndexOf(':') + 1)..] : moment.Success ? moment.Groups[1].Value : "";
        if (clip.Length > 0 && model.Listed(clip) == null) clip = "";
        var frame = Regex.Match(row.Says, @"frame ([0-9]+)") is { Success: true } when && clip.Length > 0 ? float.Parse(when.Groups[1].Value, CultureInfo.InvariantCulture) : 0f;
        return new Finding { What = row.Id, Faces = its, At = spot, Clip = clip, Frame = frame, Area = its.Sum(f => Choice.Area(mesh, faces[f]).Length() * 0.5f) };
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
