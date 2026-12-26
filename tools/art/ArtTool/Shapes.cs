//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Two more forms, beside the one out of corners (Form.cs):
//
//      tube along=x,y,z:x,y,z[:...] | along=LeftArm,LeftForeArm  rows=0.1x0.08,0.09,0.05  [sides=6] [ends=open|closed|start|end]
//           to=sleeve gradient=cloth tone=0.6 | tone=0.7,0.6,0.5,0.6  [on=Bone] [part=] [turn=degrees] [both=on]
//      cloth <faces> off=0.015 [edge=0.008] to=hoodie [gradient=] [tone=] [lining=dark/0.2] [part=] [both=on]
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class Steps
{
    // ---- a tube ----

    private void Tube(Words words)
    {
        if (words.What.Count > 0) throw new ArtException($"`{words.Text}`: `{words.What[0]}`? A tube is told by along= and rows=");
        var name = words["to"] is { Length: > 0 } to ? to : throw new ArtException($"`{words.Text}`: tube needs to=name, what its planes are called");
        var gradient = words["gradient"] ?? throw new ArtException($"`{words.Text}`: tube needs gradient=");
        CheckGradient(words, gradient);
        var sides = (int)(words.Number("sides") ?? 6f);
        if (sides is < 3 or > 32) throw new ArtException($"`{words.Text}`: sides is 3 to 32");
        float[] tones = [.. (words["tone"] ?? "0.5").Split(',').Select(t => Text.Number(t, out var n) && n is >= 0f and <= 1f ? MeshFile.RoundTone(n) : throw new ArtException($"`{words.Text}`: tone={words["tone"]} is one tone, or one a side beginning with the front"))];
        if (tones.Length != 1 && tones.Length != sides) throw new ArtException($"`{words.Text}`: {tones.Length} tones for {sides} sides");
        var ends = OneOf(words, "ends", "open", "closed", "start", "end");

        // The line it follows, and where the bones along it change.
        var given = words["along"] ?? throw new ArtException($"`{words.Text}`: tube needs along=x,y,z:x,y,z, or bones, along=LeftArm,LeftForeArm");
        var (places, bones) = (new List<Vector3>(), new List<MeshBone>());
        if (given.Contains(':') || given.Split(',').All(p => Text.Number(p, out _)))
            foreach (var place in given.Split(':')) places.Add(Three(place) ?? throw new ArtException($"`{words.Text}`: along={place} is not x,y,z"));
        else
        {
            foreach (var one in given.Split(','))
            {
                var weight = Given(words, one)[0].Bone;
                bones.Add(Bones.Find(b => b.Name == weight)!);
                places.Add(bones[^1].Head);
            }
            places.Add(bones[^1].Head + Vector3.Transform(Vector3.UnitY * bones[^1].Length, MeshFile.BoneRestRotation(bones[^1])));
        }
        if (places.Count < 2) throw new ArtException($"`{words.Text}`: a line has two places at least");
        var far = new float[places.Count];
        for (var i = 1; i < far.Length; i++) far[i] = far[i - 1] + Vector3.Distance(places[i - 1], places[i]);
        if (Enumerable.Range(1, far.Length - 1).Any(i => far[i] - far[i - 1] < 1e-4f)) throw new ArtException($"`{words.Text}`: two places of along= are one");

        // Its rows: at the places when there are as many, else spread evenly, else where they say.
        var written = (words["rows"] ?? throw new ArtException($"`{words.Text}`: tube needs rows=, its width x depth in metres at each row: rows=0.1x0.08,0.09,0")).Split(',');
        // One for all: as thick at every place.
        if (written is [var alike] && !alike.Contains(':')) written = [.. places.Select(_ => alike)];
        if (written.Length < 2) throw new ArtException($"`{words.Text}`: a tube has two rows at least; one value without a place is for all of them, rows=0.034x0.018");
        var rows = written.Select((text, i) =>
        {
            var colon = text.IndexOf(':');
            var at = colon < 0 ? written.Length == places.Count ? far[i] : far[^1] * i / (written.Length - 1) : Text.Number(text[..colon], out var share) && share is >= -1f and <= 2f ? far[^1] * share
                : throw new ArtException($"`{words.Text}`: rows={text}: where it is along the line goes from 0 to 1");
            var size = text[(colon + 1)..].Split('x');
            if (size.Length > 2 || !Text.Number(size[0], out var wide) || !Text.Number(size[^1], out var deep) || wide < 0f || deep < 0f) throw new ArtException($"`{words.Text}`: rows={text} is no size: width x depth in metres, 0.1x0.08, one number for both, 0 for a point");
            return (At: at, Size: new Vector2(wide, deep));
        }).ToArray();
        if (Enumerable.Range(1, rows.Length - 1).Any(i => rows[i].At < rows[i - 1].At - 1e-5f)) throw new ArtException($"`{words.Text}`: the rows go along the line, each after the one before");
        if (rows.Count(r => r.Size.X * r.Size.Y <= 0f) is > 0 and var points && (points > 2 || rows[1..^1].Any(r => r.Size.X * r.Size.Y <= 0f))) throw new ArtException($"`{words.Text}`: only the first and the last row can be a point");

        var on = words["on"] is { } bone ? Given(words, bone) : null;
        MeshFace[] all = [.. Mesh.Faces];
        var skin = on == null && bones.Count == 0 && Bones.Count > 0 && all.Length > 0;
        var made = new List<MeshForm.Row>();
        var turn = (words.Number("turn") ?? 0f) * (MathF.PI / 180f);
        var ahead = Vector3.Zero;
        foreach (var (at, size) in rows)
        {
            var i = Math.Clamp(Array.FindIndex(far, f => f > at + 1e-5f), -1, far.Length - 1);
            i = i < 0 ? far.Length - 1 : Math.Max(i, 1);
            var way = Vector3.Normalize(places[i] - places[i - 1]);
            var middle = places[i - 1] + way * (at - far[i - 1]);
            // On a bend half way between its two sides.
            if (i > 1 && at - far[i - 1] < 1e-5f) way = Vector3.Normalize(way + Vector3.Normalize(places[i - 1] - places[i - 2]));
            // Its depth goes front to back, or up where the line itself does; from there it is carried along.
            if (ahead == Vector3.Zero) ahead = MathF.Abs(Choice.Direction("front", "front") is var front ? Vector3.Dot(way, front) : 0f) < 0.9f ? front : Vector3.UnitY;
            ahead = Vector3.Normalize(ahead - way * Vector3.Dot(ahead, way));
            var turned = Vector3.Transform(ahead, Quaternion.CreateFromAxisAngle(way, turn));
            Vector3[] corners = [.. MeshForm.Around(middle, Vector3.Cross(way, turned), turned, size, sides).Select(Rounded)];
            made.Add(new(corners, [.. corners.Select(c => on ?? (bones.Count > 0 ? Along(at) : skin && Choice.Nearest(Mesh, all, c) is { Face: >= 0 } near ? WeightsAt(all[near.Face], c) : null))]));
        }

        var part = words["part"];
        var like = part == null ? -1 : Array.LastIndexOf([.. Mesh.Groups.SelectMany(g => g.Faces.Select(_ => g.Part ?? ""))], part);
        var edit = Begin();
        var faces = new List<int>(Make(made));
        if (words.On("both"))
        {
            var across = 2f * (Mesh.Vertices.Count == 0 ? CentreX : MeshMiddle.Of(Mesh.Vertices));
            faces.AddRange(Make([.. made.Select(r => new MeshForm.Row([.. r.Corners.Select(c => Rounded(c with { X = across - c.X }))], [.. r.Weights.Select(Turned)]))]));
        }
        var planes = faces.Select(edit.FacePlane).Distinct().ToArray();
        Commit(edit, faces, $"a tube of {rows.Length} rows and {sides} sides{(words.On("both") ? ", and its twin" : "")}: {Of(faces.Count, "faces")}, planes {Look.Few(planes, 8)}");
        if (part != null && like < 0) IntoPart(words, part, faces.Count);

        int[] Make(List<MeshForm.Row> its)
        {
            // Of four sides each is called by where it looks.
            var names = Enumerable.Range(1, sides).Select(k => $"{name}_{k}").ToArray();
            if (sides == 4)
            {
                var (low, high) = (its.Find(r => r.Corners.Length > 1)!, its.FindLast(r => r.Corners.Length > 1)!);
                var middle = (low.Corners.Aggregate((a, b) => a + b) + high.Corners.Aggregate((a, b) => a + b)) / 8f;
                string[] ways = [.. Enumerable.Range(0, 4).Select(k => Choice.Facing((low.Corners[k] + low.Corners[(k + 3) % 4] + high.Corners[k] + high.Corners[(k + 3) % 4]) / 4f - middle))];
                if (ways.Distinct().Count() == 4) names = [.. ways.Select(w => $"{name}_{w}")];
            }
            return MeshForm.Tube(edit, its, like, [.. names, $"{name}_start", $"{name}_end"], gradient, tones, ends is "closed" or "start", ends is "closed" or "end");
        }

        // From one bone to the next over a quarter of the shorter on each side of the joint.
        MeshWeight[] Along(float at)
        {
            var i = Math.Clamp(Array.FindIndex(far, f => f > at) - 1, 0, bones.Count - 1);
            if (at >= far[^1]) i = bones.Count - 1;
            for (var joint = Math.Max(i, 1); joint <= i + 1 && joint < bones.Count; joint++)
            {
                var fade = 0.25f * MathF.Min(far[joint] - far[joint - 1], far[joint + 1] - far[joint]);
                var share = Math.Clamp((at - far[joint]) / (2f * fade) + 0.5f, 0f, 1f);
                if (share is > 0f and < 1f) return MeshFile.NormaliseWeights([new(bones[joint - 1].Name, 1f - share), new(bones[joint].Name, share)])!;
            }
            return [new(bones[i].Name, 1f)];
        }
    }

    // What a step just made, into a part that isn't there yet.
    private void IntoPart(Words words, string part, int count)
    {
        Part(new Words { Text = words.Text, What = { "last" }, Options = { ["to"] = part } });
        Said.RemoveAt(Said.Count - 1);
        _took = [];
        _last = [.. Enumerable.Range(Mesh.FaceCount - count, count)];
    }

    // ---- a cloth ----

    private void Cloth(Words words)
    {
        var name = words["to"] is { Length: > 0 } to ? to : throw new ArtException($"`{words.Text}`: cloth needs to=name, what it is called");
        var off = words.Number("off") ?? throw new ArtException($"`{words.Text}`: cloth needs off=0.015, how many metres it lies off these faces");
        var edge = words.Number("edge") ?? 0f;
        if (off is < 0.0005f or > 0.5f) throw new ArtException($"`{words.Text}`: off={words["off"]} is in metres, a cloth lies 0.005 to 0.03 off");
        if (edge < 0f || edge >= off) throw new ArtException($"`{words.Text}`: edge={words["edge"]}: its thickness is less than off={words["off"]}, or its inner side is in the skin");
        var faces = Faces(words);
        var gradient = words["gradient"];
        if (gradient != null) CheckGradient(words, gradient);
        var (tone, add) = Tone(words);
        if (add) throw new ArtException($"`{words.Text}`: tone= is one tone here; without it each face keeps the skin's");
        MeshFace[] all = [.. Mesh.Faces];
        var most = Numbers(faces).GroupBy(f => all[f].Gradient).MaxBy(g => g.Count())!.Key;
        var lining = (Gradient: gradient ?? most, Tone: 0.2f);
        if (words["lining"] is { } inside)
        {
            var colour = inside.Split('/');
            if (edge <= 0f) throw new ArtException($"`{words.Text}`: a lining needs edge=, the cloth's thickness");
            if (colour.Length > 2 || colour.Length == 2 && !Text.Number(colour[1], out lining.Tone)) throw new ArtException($"`{words.Text}`: lining={inside} is gradient/tone");
            CheckGradient(words, lining.Gradient = colour[0]);
        }
        // Where the skin has planes it has them too, else it is shaded as the skin is: by its part it can always be named.
        var part = words["part"] ?? name;
        var edit = Begin();
        var (outer, inner, split) = MeshForm.Cloth(edit, Numbers(faces), off, edge, f => all[f].Plane.Length > 0 ? $"{name}_{all[f].Plane}" : "", gradient, tone, ($"{name}_lining", lining.Gradient, Math.Clamp(lining.Tone, 0f, 1f)));
        var many = outer.Length + inner.Length;
        Commit(edit, outer.Concat(inner), FormattableString.Invariant($"a cloth of {Of(outer.Length, "faces")} {off * 100f:0.##} cm off")
            + (edge > 0f ? FormattableString.Invariant($", {edge * 100f:0.##} cm thick with {inner.Length} at its edge and inside") : ", a sheet: seen from inside it isn't there (edge= gives it a thickness)")
            + split + "; what it covers is still there: delete what nobody sees");
        IntoPart(words, part, many);
    }
}
