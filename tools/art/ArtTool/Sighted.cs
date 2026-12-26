//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  How much of a few triangles one sees in a pose, from the camera of the game that shows them largest: what lies in a sleeve, under a hem or in
//  an armpit is as wrong by its numbers as what everybody sees, and is told after it.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

// Open: the share of them that is seen, 1 for a sheet from its front or a limb from any side. Scale: of that camera, 0 without one.
public readonly record struct Sighted(float Open, float Scale, Vector3 From)
{
    private const int Eyes = 24, Size = 420;
    public const float Hidden = 0.15f;                  // less of it than so is out of sight: a rim of it shows past what covers it

    public float Pixels(float length) => length * Scale * 1080f;

    public static Sighted Of(Model model, Take take, float frame, IEnumerable<int> triangles, IReadOnlyList<MeshBacks.Sight> sights)
    {
        var surfaces = model.Pose(take, frame / take.Fps);
        var asked = new bool[surfaces.Sum(s => s.Indices.Length / 3)];
        var whole = 0f;
        foreach (var t in triangles)
        {
            if (asked[t]) continue;
            asked[t] = true;
            Vector3 At(int e) => surfaces[0].Vertices.AsSpan()[(int)surfaces[0].Indices[t * 3 + e]].Position;
            whole += Vector3.Cross(At(1) - At(0), At(2) - At(0)).Length() * 0.5f;
        }
        if (whole <= 0f) return default;
        var from = sights.Count == 0 ? [.. MeshBacks.Views.Where(v => v.Y > -0.1f).Select(v => new MeshBacks.Sight(v, 0f))] : sights.Where((_, i) => i % Math.Max(1, sights.Count / Eyes) == 0).ToArray();
        var fronts = Breaks.Flat(surfaces).Fronts([.. from.Select(s => s.From)], asked, Skin.Quarter.MaxDegreeOfParallelism, Size);
        var (best, most) = (default(Sighted), 0f);
        for (var e = 0; e < from.Length; e++)
        {
            var area = 0;
            for (var t = 0; t < asked.Length; t++) if (asked[t]) area += fronts[e].Fronts[t];
            var seen = area * fronts[e].Pixel * fronts[e].Pixel;
            var worth = sights.Count == 0 ? seen : seen * from[e].Scale * from[e].Scale;
            if (worth <= most) continue;
            // Of what is round one sees half at the most.
            (best, most) = (new(MathF.Min(2f * seen / whole, 1f), from[e].Scale, from[e].From), worth);
        }
        return best;
    }
}
