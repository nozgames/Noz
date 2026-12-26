//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What one sees of skin that is drawn out, squashed or wrung. There is no texture on it: cloth of one colour drawn
//  out to four times its length looks like any other. What one sees is lines: borders of a colour and changes of the
//  light from one triangle to the next. So those a pose has are held against those of rest, over the same edges: one
//  new line across a place is the crease of any bend, many side by side are streaks and spikes. And skin that folds
//  over on itself is seen where another colour begins: its border turns to shreds.
//

using System.Numerics;

namespace NoZ.Art;

public sealed class Streaks
{
    public const float Most = 6f;                       // new lines, each as long as the place is wide: an armpit that opens well has 1 to 3, a sole over bent toes 4 to 5
    public const float MostFolds = 3f;                  // the same of folds by a border of colour
    private const float Even = 8f, Full = 48f;          // degrees between the light of two triangles: no line, and one as clear as a border of colour
    private const float OneTone = 0.06f;

    private readonly Skin _skin;
    private readonly (int A, int B, int One, int Two, bool Colour, float Before)[] _edges;    // two places, two triangles; its line at rest, m
    private readonly bool[] _border;                    // whether an edge lies by another colour: it is a border, or a triangle beside it has one
    private readonly List<int>[] _of;                   // a triangle's edges

    public Streaks(Skin skin, Model model)
    {
        _skin = skin;
        (string Gradient, float Tone)[] colours = [.. model.Whole.Mesh.Faces.Select(f => (f.Gradient, f.CornerTones is { Length: > 0 } tones ? tones.Average() : f.Tone))];
        var rest = model.Pose()[0];
        var light = Light(rest);
        var (open, edges) = (new Dictionary<(int, int), int>(), new List<(int, int, int, int, bool, float)>());
        _of = [.. Enumerable.Range(0, skin.Count).Select(_ => new List<int>(3))];
        for (var t = 0; t < skin.Count && t < light.Length; t++)
            for (var e = 0; e < 3; e++)
            {
                var (a, b) = (skin.Corners[t * 3 + e], skin.Corners[t * 3 + (e + 1) % 3]);
                var key = (Math.Min(a, b), Math.Max(a, b));
                if (a == b) continue;
                if (!open.Remove(key, out var other)) { open[key] = t; continue; }
                var (f, g) = (rest.Faces![other], rest.Faces[t]);
                var colour = f >= 0 && g >= 0 && f != g && (colours[f].Gradient != colours[g].Gradient || MathF.Abs(colours[f].Tone - colours[g].Tone) > OneTone);
                _of[t].Add(edges.Count);
                _of[other].Add(edges.Count);
                edges.Add((a, b, other, t, colour, Vector3.Distance(skin.Rest[a], skin.Rest[b]) * (colour ? 1f : Clear(light[other], light[t]))));
            }
        _edges = [.. edges];
        _border = [.. _edges.Select(e => _of[e.One].Concat(_of[e.Two]).Any(o => _edges[o].Colour))];
    }

    // How a triangle is lit: as the game does it, by the normals that go with the skin.
    private static Vector3[] Light(Surface s)
    {
        var light = new Vector3[s.Indices.Length / 3];
        for (var t = 0; t < light.Length; t++)
            light[t] = s.Vertices[s.Indices[t * 3]].Normal + s.Vertices[s.Indices[t * 3 + 1]].Normal + s.Vertices[s.Indices[t * 3 + 2]].Normal is var n && n.LengthSquared() > 1e-9f ? Vector3.Normalize(n) : Vector3.UnitY;
        return light;
    }

    private static float Clear(Vector3 a, Vector3 b) => Math.Clamp((MathF.Acos(Math.Clamp(Vector3.Dot(a, b), -1f, 1f)) * (180f / MathF.PI) - Even) / (Full - Even), 0f, 1f);

    // Each edge's line in a pose less that of rest, in metres. own: the mesh's surface there, at: its places.
    public float[] New(Surface own, Vector3[] at)
    {
        // Without some of its triangles (a joint hidden) they are not the skin's by number.
        if (own.Indices.Length != _skin.Count * 3) return [];
        var (light, lines) = (Light(own), new float[_edges.Length]);
        for (var e = 0; e < lines.Length; e++)
            lines[e] = Vector3.Distance(at[_edges[e].A], at[_edges[e].B]) * (_edges[e].Colour ? 1f : Clear(light[_edges[e].One], light[_edges[e].Two])) - _edges[e].Before;
        return lines;
    }

    // Each edge that folds over in a pose and doesn't at rest, by another colour: its length in metres.
    public float[] Folds(Vector3[] at)
    {
        var folds = new float[_edges.Length];
        for (var e = 0; e < folds.Length; e++)
            if (_border[e] && Turned(at, _edges[e].One, _edges[e].Two) < 0f && Turned(_skin.Rest, _edges[e].One, _edges[e].Two) > 0.5f) folds[e] = Vector3.Distance(at[_edges[e].A], at[_edges[e].B]);
        return folds;
    }

    // Two triangles as they lie, not as they are lit: 1 flat, -1 one on the other.
    private float Turned(Vector3[] at, int one, int two) => Vector3.Dot(Facing(at, one), Facing(at, two));
    private Vector3 Facing(Vector3[] at, int t) =>
        Vector3.Cross(at[_skin.Corners[t * 3 + 1]] - at[_skin.Corners[t * 3]], at[_skin.Corners[t * 3 + 2]] - at[_skin.Corners[t * 3]]) is var n && n.LengthSquared() > 1e-16f ? Vector3.Normalize(n) : Vector3.Zero;

    // These triangles, and those at the other side of an edge that Across asks for.
    public void Mark(IEnumerable<int> triangles, bool[] marks)
    {
        foreach (var t in triangles)
        {
            marks[t] = true;
            foreach (var e in _of[t]) foreach (var beside in new[] { _edges[e].One, _edges[e].Two }) if (beside >= 0) marks[beside] = true;
        }
    }

    // Of a place, of which so much is seen (m2): how many lines more than at rest go across it. shown: the triangles in the picture.
    public float Across(float[] lines, IEnumerable<int> triangles, HashSet<int> shown, float area) =>
        lines.Length == 0 || area <= 0f ? 0f : triangles.SelectMany(t => _of[t]).Distinct().Where(e => shown.Contains(_edges[e].One) || shown.Contains(_edges[e].Two)).Sum(e => lines[e]) / MathF.Sqrt(area);
}
