//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  look zebra sheet=concept.png colours=true: which gradient and tone of the palette each plane has on the sheet, as
//  steps for an edit: a proposal, nothing is changed (`colour <faces> sheet=` in an edit does it). The painter's light is measured on the sheet itself, how
//  much brighter one colour gets the more a face looks up, ahead or to a side, and taken out; what is painted
//  into a plane (a fold, a shadow under the chin) is not known from its colour, the middle of all its pixels has to do.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;
using SixLabors.ImageSharp.PixelFormats;

namespace NoZ.Art;

public static class SheetTones
{
    public static readonly Param Param = new("colours", ParamKind.Flag, "with `sheet`: which gradient and tone each plane has there, light and shadow taken out as far as it goes, as steps for an edit; nothing is changed");

    private const int Told = 12;
    private const float Alike = 6f;                     // nearer than this the plane has the sheet's colour already

    private sealed class Plane
    {
        public required string Name, Step, Whole, Mesh; // as one says it; what an edit takes it by, and all of its colour; whose file
        public required MeshFace First;
        public MeshPalette? Palette;
        public bool Shaded;                             // tones of its own at its corners
        public readonly List<(Vector3 Lab, Vector3 Normal, float Trust)> Seen = [];
        public readonly List<float> Tones = [];
        public Vector3 Base;
    }

    private readonly record struct Row(float Off, Plane Plane, string Gradient, float Tone, float Was, string To, string Said);

    // For an edit's `colour <faces> sheet=`: what each face of the mesh's own gets, null as it is; and in words.
    public static (string Gradient, float Tone, bool Add)?[] Painted(Studio studio, Model model, string file, bool[] faces, out string said)
    {
        var sheet = SheetPicture.Load(file);
        var standing = new Standing(model);
        var palettes = standing.Surfaces.Select(s => new Flat.Palette(s.Texture.Length == 0 ? null : studio.Game.Palette(Path.GetFileNameWithoutExtension(s.Texture)))).ToArray();
        var fit = new SheetFit(sheet, studio.Game.Art, standing, palettes, null);
        if (fit.Lost || fit.Views.All(v => v.Off > 0.02f)) throw new ArtException($"{model.Name} is nowhere near {Path.GetFileName(file)}: `look {model.Name} sheet=...` shows how they lie. The form comes first, then its colours");
        // The light is that of all of it, also when only some are coloured.
        var rows = Rows(studio, sheet, fit, standing, null, [], out var of, out var seen, out _);
        var to = new (string, float, bool)?[faces.Length];
        var (coloured, whole) = (new HashSet<Plane>(), rows.ToDictionary(r => r.Plane));
        for (var f = 0; f < faces.Length; f++)
            if (faces[f] && of[f] is { } plane && whole.TryGetValue(plane, out var row)) (to[f], _) = ((row.Gradient, plane.Shaded ? row.Tone - row.Was : row.Tone, plane.Shaded), coloured.Add(plane));
        var asked = Enumerable.Range(0, faces.Length).Where(f => faces[f]).Select(f => of[f]).OfType<Plane>().ToHashSet();
        var unseen = asked.Where(p => !seen.Contains(p)).Select(p => p.Name).ToArray();
        said = $"{coloured.Count} of {Steps.Of(asked.Count, "planes")} coloured as on {Path.GetFileName(file)}{(coloured.Count > 0 ? ": " + Look.Few([.. rows.Where(r => coloured.Contains(r.Plane)).OrderByDescending(r => r.Off).Select(r => FormattableString.Invariant($"{r.Plane.Name} {r.Plane.First.Gradient} {r.Was:0.##} -> {r.Gradient} {r.Tone:0.##}"))], 16) : ", the others have its colour as near as the palette goes")}{(unseen.Length > 0 ? $"; too small or hidden there, left as they are: {Look.Few(unseen, 8)}" : "")}";
        return to;
    }

    public static List<string> Of(Studio studio, SheetPicture sheet, SheetFit fit, Standing standing, Func<int, bool>? part)
    {
        var text = new List<string>();
        var rows = Rows(studio, sheet, fit, standing, part, text, out var of, out var seen, out var well);
        if (seen.Length == 0) return text;
        // One colour that is off alike on all its bones is one step.
        var steps = new List<(float Off, string Text)>();
        foreach (var same in rows.GroupBy(r => (r.Plane.Mesh, r.Plane.Whole)))
        {
            var all = same.OrderByDescending(r => r.Off).ToArray();
            var first = all[0];
            if (all.Length > 1 && all.Length == seen.Count(p => p.Mesh == first.Plane.Mesh && p.Whole == first.Plane.Whole) && all.All(r => r.Gradient == first.Gradient && MathF.Abs(r.Tone - first.Tone) < 0.09f))
                steps.Add((all.Sum(r => r.Off), $"{first.Plane.Name} and {all.Length - 1} more places: {first.Said}\n   edit {first.Plane.Mesh} do=\"colour {first.Plane.Whole}{first.To}\""));
            else steps.AddRange(all.Select(r => (r.Off, $"{r.Plane.Name}: {r.Said}\n   edit {r.Plane.Mesh} do=\"colour {r.Plane.Step}{r.To}\"")));
        }
        text.AddRange(steps.OrderByDescending(r => r.Off).Take(Told).Select(r => r.Text));
        if (steps.Count > Told) text.Add($"and {steps.Count - Told} smaller ones");
        if (steps.Count > 1) text.Add($"   all of them at once: edit {rows[0].Plane.Mesh} do=\"colour all sheet={Path.GetFileName(sheet.Path)}\"");
        var planes = of.OfType<Plane>().Distinct().Count();
        text.Add($"{well} of {seen.Length} have the sheet's colour as near as the palette goes{(planes > seen.Length ? $"; {planes - seen.Length} are too small or hidden there" : "")}");
        return text;
    }

    private static List<Row> Rows(Studio studio, SheetPicture sheet, SheetFit fit, Standing standing, Func<int, bool>? part, List<string> text, out Plane?[] of, out Plane[] seen, out int well)
    {
        var (whole, normals) = (standing.Model.Whole, new Vector3[standing.Faces.Length]);
        foreach (var (face, a, b, c) in Surface.Triangles(standing.Surfaces)) normals[face] += Vector3.Cross(b.Position - a.Position, c.Position - a.Position);
        var palettes = new MeshPalette?[standing.Faces.Length];
        foreach (var s in standing.Surfaces) foreach (var f in s.Faces ?? []) if (f >= 0) palettes[f] = s.Texture.Length == 0 ? null : studio.Game.Palette(Path.GetFileNameWithoutExtension(s.Texture));
        var bones = SheetUnlike.BonesOf(whole.Mesh);
        // The bone that has most of a face: a gradient's faces on a leg are not those on an arm. A prop's are all its one bone's.
        string Main(int f) => whole.PropOf(f) != null ? "" : standing.Faces[f].Vertices.SelectMany(v => whole.Mesh.WeightsOf(v) ?? []).GroupBy(w => w.Bone).OrderByDescending(g => g.Sum(w => w.Weight)).ThenBy(g => g.Key, StringComparer.Ordinal).FirstOrDefault()?.Key is { } its ? MeshWhole.LastOf(its) : "";
        var planes = new Dictionary<string, Plane>(StringComparer.Ordinal);
        var planeOf = of = new Plane?[standing.Faces.Length];
        for (var f = 0; f < of.Length; f++)
        {
            if (normals[f].LengthSquared() < 1e-14f || part != null && !part(f)) continue;
            normals[f] = Vector3.Normalize(normals[f]);
            var its = standing.Faces[f];
            var mesh = whole.PropOf(f) is { } prop ? Path.GetFileNameWithoutExtension(prop.File) : standing.Model.Name;
            var shaded = its.CornerTones != null;
            var tone = FormattableString.Invariant($"{its.Tone:0.##}");
            var all = its.Plane.Length > 0 ? $"plane:{its.Plane}" : $"gradient:{its.Gradient}" + (shaded ? "" : $" tone:{tone}");
            var step = all + (its.Plane.Length == 0 && Main(f) is { Length: > 0 } bone ? $" bone:{bone}" : "");
            if (!planes.TryGetValue(mesh + "/" + step, out var plane))
                planes[mesh + "/" + step] = plane = new Plane { Name = its.Plane.Length > 0 ? its.Plane : $"{its.Gradient}{(shaded ? "" : " " + tone)} ({bones[f]})", Step = step, Whole = all, Mesh = mesh, First = its, Palette = palettes[f] };
            plane.Shaded |= shaded;
            plane.Tones.Add(its.CornerTone(0));
            of[f] = plane;
        }

        foreach (var view in fit.Views)
        {
            var flat = view.Flat;
            var step = Math.Max((int)(flat.Px * 0.004f), 1);
            for (var y = step; y < flat.High - step; y += step)
                for (var x = step; x < flat.Wide - step; x += step)
                {
                    if (flat.Face[y * flat.Wide + x] is not (>= 0 and var face) || of[face] is not { } plane) continue;
                    // Not at its border: there it may be its neighbour's on the sheet.
                    if (new[] { -step, step, -step * flat.Wide, step * flat.Wide }.Any(d => flat.Face[y * flat.Wide + x + d] is var next && (next < 0 || planeOf[next] != plane))) continue;
                    var at = view.ToPixel(flat.ToMetres(new Vector2(x + 0.5f, y + 0.5f)));
                    if (at.X < 0 || at.Y < 0 || at.X >= sheet.Wide || at.Y >= sheet.High || !sheet.Figure[(int)at.Y * sheet.Wide + (int)at.X]) continue;
                    // Seen at a slant it says less.
                    if (Vector3.Dot(normals[face], flat.Eye) is var facing && facing > 0.25f) plane.Seen.Add((sheet.LabAt(at), normals[face], facing));
                }
        }

        well = 0;
        seen = [.. planes.Values.Where(p => p.Seen.Count >= 6 && p.Palette is { HasStops: true })];
        if (seen.Length == 0) { text.Add("colours: no plane is large enough on the sheet, or its palette has no colours"); return []; }
        var (light, usual) = Light(seen);
        text.Add(FormattableString.Invariant($"colours, a proposal: the sheet's light makes what looks up {light.Y:+0;-0} brighter (of 100), what looks ahead {light.Z:+0;-0}, his left side {light.X:+0;-0}: taken out"));
        var used = standing.Faces.Select(f => f.Gradient).ToHashSet(StringComparer.Ordinal);
        // One no approved mesh has is not proposed.
        var accepted = Accepted(studio, standing.Model.File);
        var rows = new List<Row>();
        foreach (var p in seen)
        {
            p.Base = Middle(p.Seen.Select(s => s.Lab - new Vector3(Vector3.Dot(light, s.Normal - usual), 0f, 0f)));
            p.Tones.Sort();
            var tone = p.Tones[p.Tones.Count / 2];
            var now = Far(ColourOf(p.Palette!, p.First.Gradient, tone), p.Base);
            var (gradient, its, off) = Nearest(p.Palette!, p.Base, used, p.First.Gradient, accepted.Count > 0 ? g => used.Contains(g) || accepted.Contains(g) : null);
            if (now < Alike || now < off + 2f) { well++; continue; }
            var spread = Spread(p);
            var within = gradient == p.First.Gradient ? default : Nearest(p.Palette!, p.Base, used, gradient, only: g => g == p.First.Gradient);
            var to = p.Shaded ? FormattableString.Invariant($"tone={its - tone:+0.##;-0.##}") : FormattableString.Invariant($"tone={its:0.##}");
            rows.Add(new(now * MathF.Sqrt(p.Seen.Count), p, gradient, its, tone, $"{(gradient == p.First.Gradient ? "" : " gradient=" + gradient)} {to}", FormattableString.Invariant($"is {p.First.Gradient} {tone:0.##}, the sheet has about {gradient} {its:0.##}, {now:0} from it now, {off:0} then{(within.Gradient == null ? "" : $" ({p.First.Gradient} itself has {within.Tone:0.##} at best, {within.Off:0} then)")}{(off > 12f ? "; the palette has nothing nearer" : "")}{(spread > 14f ? "; the sheet has more than one colour there: a border is missing, or shading" : "")}")));
        }
        return rows;
    }

    // How much brighter a colour gets with the way a face looks: every plane has its own colour, all of them one light.
    private static (Vector3 Light, Vector3 Usual) Light(Plane[] planes)
    {
        // The usual way a face looks: a colour there is taken as painted.
        var (usual, all) = (Vector3.Zero, 0f);
        foreach (var s in planes.SelectMany(p => p.Seen)) { usual += s.Normal * s.Trust; all += s.Trust; }
        usual /= all;
        // Planes of one gradient are taken as one colour: a plane alone looks one way only and says nothing of the light.
        var groups = planes.GroupBy(p => (p.Palette!.Name, p.First.Gradient, (int)(p.Tones[p.Tones.Count / 2] * 5f))).Select(g => g.SelectMany(p => p.Seen).ToArray()).Where(g => g.Length > 30).ToArray();
        var light = Vector3.Zero;
        for (var pass = 0; pass < 6; pass++)
        {
            var (xx, xy, xz, yy, yz, zz) = (1f, 0f, 0f, 1f, 0f, 1f);
            var r = Vector3.Zero;
            foreach (var g in groups)
            {
                var mean = Mean(g, light);
                var weight = g.Select(s => pass == 0 ? s.Trust : s.Trust / (1f + MathF.Abs(s.Lab.X - Vector3.Dot(light, s.Normal) - mean) / 6f)).ToArray();
                var sum = weight.Sum();
                var (n, l) = (Vector3.Zero, 0f);
                for (var i = 0; i < g.Length; i++) { n += g[i].Normal * weight[i] / sum; l += g[i].Lab.X * weight[i] / sum; }
                for (var i = 0; i < g.Length; i++)
                {
                    var (d, e) = (g[i].Normal - n, g[i].Lab.X - l);
                    xx += weight[i] * d.X * d.X; xy += weight[i] * d.X * d.Y; xz += weight[i] * d.X * d.Z; yy += weight[i] * d.Y * d.Y; yz += weight[i] * d.Y * d.Z; zz += weight[i] * d.Z * d.Z;
                    r += d * e * weight[i];
                }
            }
            var m = new Matrix4x4(xx, xy, xz, 0, xy, yy, yz, 0, xz, yz, zz, 0, 0, 0, 0, 1);
            if (!Matrix4x4.Invert(m, out var inverse)) break;
            light = Vector3.Transform(r, inverse);
        }
        return (Vector3.Clamp(light, new Vector3(-30f), new Vector3(30f)), usual);
    }

    private static float Mean((Vector3 Lab, Vector3 Normal, float Trust)[] g, Vector3 light)
    {
        var (sum, all) = (0f, 0f);
        foreach (var s in g) { sum += (s.Lab.X - Vector3.Dot(light, s.Normal)) * s.Trust; all += s.Trust; }
        return sum / all;
    }

    private static Vector3 Middle(IEnumerable<Vector3> labs)
    {
        var all = labs.ToArray();
        float Of(Func<Vector3, float> of) { var v = all.Select(of).Order().ToArray(); return v[v.Length / 2]; }
        return new Vector3(Of(c => c.X), Of(c => c.Y), Of(c => c.Z));
    }

    // Four fifths of its pixels lie nearer than this to its middle colour, brightness left out.
    private static float Spread(Plane p)
    {
        var far = p.Seen.Select(s => new Vector2(s.Lab.Y - p.Base.Y, s.Lab.Z - p.Base.Z).Length()).Order().ToArray();
        return far[far.Length * 4 / 5];
    }

    private static float Far(Vector3 a, Vector3 b) => ((a - b) * new Vector3(0.8f, 1f, 1f)).Length();

    private static Vector3 ColourOf(MeshPalette palette, string gradient, float tone)
    {
        if (!palette.TryGetUv(gradient, tone, out var uv)) return new Vector3(50f, 0f, 0f);
        var c = palette.SampleTexel(uv);
        return Colours.Lab(new Rgba32(c.R, c.G, c.B));
    }

    // The gradients the approved meshes are painted with; empty: art.cfg names none.
    public static HashSet<string> Accepted(Studio studio, string from)
    {
        var all = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in Approved.Kinds(studio.Game).Values.SelectMany(k => k).Where(n => !n.Contains(':')).Select(n => Approved.Split(n).Clip).Distinct().Take(12))
            try { all.UnionWith(studio.Model(name, from).Whole.Mesh.Faces.Select(f => f.Gradient)); }
            catch (ArtException) { }                    // one that is no longer there says nothing
        return all;
    }

    // The palette's nearest to a colour, in words. strict: only one of `used`.
    public static string Said(MeshPalette palette, Vector3 lab, HashSet<string> used, bool strict)
    {
        var (gradient, tone, off) = Nearest(palette, lab, used, "", strict ? used.Contains : null);
        return FormattableString.Invariant($"{gradient} {tone:0.##}{(off > 6f ? $" ({off:0} off)" : "")}");
    }

    // One the mesh has already before a new one, its own before all.
    private static (string Gradient, float Tone, float Off) Nearest(MeshPalette palette, Vector3 lab, HashSet<string> used, string own, Func<string, bool>? only = null)
    {
        var (best, tone, off, least) = (own, 0.5f, float.MaxValue, float.MaxValue);
        foreach (var gradient in palette.Slots.Keys.Order(StringComparer.Ordinal).Where(g => only == null || only(g)))
            for (var i = 0; i <= 50; i++)
            {
                var far = Far(ColourOf(palette, gradient, i / 50f), lab);
                var cost = far + (gradient == own ? 0f : used.Contains(gradient) ? 2f : 10f);
                if (cost < least) (best, tone, off, least) = (gradient, i / 50f, far, cost);
            }
        return (best, tone, off);
    }
}
