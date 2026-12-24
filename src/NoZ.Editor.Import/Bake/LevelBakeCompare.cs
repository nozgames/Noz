//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Two lighting files of one level held against each other (docs/BakedLight.md "Comparing two
//  bakes"): what a change to the baker, or another machine, does to the light a player sees.
//
//  Each file is fitted to the level and put together as the import does it, then both light the same
//  places through the same shading, grade and tonemap (BakePreview): every texel some triangle reads,
//  and a mover at every probe, seen from its six sides. The numbers are steps of the screen's 255, the
//  largest of red, green and blue. A texel inside other geometry is counted apart: nobody sees it, and
//  whether a point a hair inside a wall is free is where rounding tips over.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed class LevelBakeCompare
{
    // What nobody sees: a mean of a tenth of a step, one place in a hundred thousand off by more than
    // two (a level has two million) and none by more than four. A PC's bake and a Mac's are far inside it.
    public const float MeanAllowed = 0.1f, FarShareAllowed = 0.00001f, Far = 2f, Farthest = 4f;

    public sealed class Tally
    {
        public int Count, OverOne, OverFar, OverFour;
        public double Sum;
        public float Largest;
        public string Where = "";

        public double Mean => Count == 0 ? 0 : Sum / Count;
        public bool Same => Mean <= MeanAllowed && OverFar <= Count * FarShareAllowed && Largest <= Farthest;

        internal void Add(float difference, string? where)
        {
            Count++;
            Sum += difference;
            if (difference > 1f) OverOne++;
            if (difference > Far) OverFar++;
            if (difference > Farthest) OverFour++;
            if (difference <= Largest) return;
            Largest = difference;
            Where = where ?? Where;
        }

        public override string ToString() => Count == 0 ? "none" :
            FormattableString.Invariant($"{Count:n0}, mean {Mean:0.000}, largest {Largest:0.0}{(Where.Length > 0 ? $" ({Where})" : "")}; over 1: {100.0 * OverOne / Count:0.000}%, over 2: {100.0 * OverFar / Count:0.000}%, over 4: {100.0 * OverFour / Count:0.000}%");
    }

    public Tally Seen = new(), Inside = new(), Probes = new();
    public int ProbesInOne;             // valid in one of the two
    public int ChartsApart;             // charts the two keep at different sizes
    public List<string> NotInBoth = []; // pieces only one of the two was baked with
    public bool Same => Seen.Same && Probes.Same && ProbesInOne == 0 && NotInBoth.Count == 0;

    public static LevelBakeCompare Run(BakeScene scene, BakeLook look, BakePreviewWorld world, LevelBakeFile a, LevelBakeFile b, CancellationToken token = default)
    {
        var result = new LevelBakeCompare();
        // The files of two bakers are compared too: that is what it is for.
        LevelBakeFile.Fitted fitA = a.Fit(scene, token, anyBaker: true), fitB = b.Fit(scene, token, anyBaker: true);
        result.NotInBoth.AddRange(fitA.Plain.Except(fitB.Plain).Concat(fitB.Plain.Except(fitA.Plain)));
        BakedLight lightA = fitA.Light(a.Probes, look), lightB = fitB.Light(b.Probes, look);
        using var one = new BakePreview(scene, world, lightA);
        using var other = new BakePreview(scene, world, lightB);

        var charts = lightA.Charts;
        for (var c = 0; c < charts.Charts.Length; c++)
            if ((charts.Charts[c].Width, charts.Charts[c].Height, charts.Charts[c].Level) != (lightB.Charts.Charts[c].Width, lightB.Charts.Charts[c].Height, lightB.Charts.Charts[c].Level))
                result.ChartsApart++;

        // The finer of the two says where to look, where they differ.
        var difference = new float[charts.Charts.Length][];
        var inside = new bool[charts.Charts.Length][];
        var places = new Vector3[charts.Charts.Length][];
        Parallel.For(0, charts.Charts.Length, new ParallelOptions { CancellationToken = token }, c =>
        {
            var from = lightB.Charts.Charts[c].Level < charts.Charts[c].Level ? lightB.Charts : charts;
            var chart = from.Charts[c];
            var count = chart.Width * chart.Height;
            var points = LightBaker.PointsOf(scene, from, chart);
            var off = new float[count];
            var hidden = new bool[count];
            for (var i = 0; i < count; i++)
            {
                var triangle = from.TexelTriangle[chart.FirstTexel + i];
                if (triangle < 0)
                {
                    off[i] = -1f;
                    continue;
                }
                off[i] = Steps(one.Surface(triangle, points[i]), other.Surface(triangle, points[i]));
                hidden[i] = one.IsInside(triangle, points[i]);
            }
            (difference[c], inside[c], places[c]) = (off, hidden, points);
        });
        for (var c = 0; c < difference.Length; c++)
            for (var i = 0; i < difference[c].Length; i++)
            {
                var d = difference[c][i];
                if (d < 0f) continue;
                var tally = inside[c][i] ? result.Inside : result.Seen;
                tally.Add(d, d > tally.Largest ? Place(scene.Instances[charts.Charts[c].Instance].Name, places[c][i]) : null);
            }

        var probes = a.Probes;
        if ((probes.X, probes.Y, probes.Z, probes.Origin, probes.Spacing) != (b.Probes.X, b.Probes.Y, b.Probes.Z, b.Probes.Origin, b.Probes.Spacing))
        {
            result.NotInBoth.Add("the probes' grid");
            return result;
        }
        for (var i = 0; i < probes.Count; i++)
        {
            if (probes.Valid[i] != b.Probes.Valid[i]) result.ProbesInOne++;
            if (!probes.Valid[i] || !b.Probes.Valid[i]) continue;
            var p = probes.Place(i) + probes.Offset[i];
            var most = 0f;
            for (var side = 0; side < 6; side++)
            {
                var n = Vector3.Zero;
                n[side >> 1] = (side & 1) == 0 ? 1f : -1f;
                most = MathF.Max(most, Steps(one.Mover(p, n), other.Mover(p, n)));
            }
            result.Probes.Add(most, most > result.Probes.Largest ? Place("probe", p) : null);
        }
        return result;
    }

    private static float Steps(Vector3 a, Vector3 b)
    {
        var d = Vector3.Abs(Vector3.Clamp(a, Vector3.Zero, Vector3.One) - Vector3.Clamp(b, Vector3.Zero, Vector3.One)) * 255f;
        return MathF.Max(d.X, MathF.Max(d.Y, d.Z));
    }

    private static string Place(string name, Vector3 p) => FormattableString.Invariant($"{name} at {p.X:0.00} {p.Y:0.00} {p.Z:0.00}");
}
