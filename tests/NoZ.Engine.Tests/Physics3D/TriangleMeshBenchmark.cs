//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Diagnostics;
using System.Numerics;
using Xunit;
using Xunit.Abstractions;

namespace NoZ.Engine.Tests;

// Microbenchmark: BVH build time and trace throughput against a ~50k triangle mesh, and zero
// allocations per trace. Numbers go to the test output (NOZ_BENCH=1, dotnet test --logger "console;verbosity=detailed").
[Collection("Alone")]
public class TriangleMeshBenchmark(ITestOutputHelper output)
{
    private static readonly Vector3 StandMins = new(-0.46875f, -0.75f, -0.46875f), StandMaxs = new(0.46875f, 1f, 0.46875f);

    // Rolling terrain: 160 x 160 cells of 0.5 m (51,200 triangles) with bumps up to ~1.5 m.
    private static TriangleSoup Terrain()
    {
        const int n = 160;
        const float cell = 0.5f;
        var soup = new TriangleSoup();
        for (var j = 0; j <= n; j++)
        for (var i = 0; i <= n; i++)
        {
            var x = (i - n / 2) * cell;
            var z = (j - n / 2) * cell;
            soup.Positions.Add(new Vector3(x, 0.8f * MathF.Sin(x * 0.31f) * MathF.Cos(z * 0.23f) + 0.4f * MathF.Sin(z * 0.71f + 1f), z));
        }
        for (var j = 0; j < n; j++)
        for (var i = 0; i < n; i++)
        {
            var a = (uint)(j * (n + 1) + i);
            var b = a + 1;
            var c = a + (uint)(n + 1) + 1;
            var d = a + (uint)(n + 1);
            soup.Indices.AddRange([a, c, b, a, d, c]);
        }
        return soup;
    }

    [BenchmarkFact]
    public void TracesAgainst50kTriangles()
    {
        var soup = Terrain();
        var positions = soup.Positions.ToArray();
        var indices = soup.Indices.ToArray();

        var mesh = CollisionMesh.Build(positions, indices, Matrix4x4.Identity);
        mesh.Free();
        var sw = Stopwatch.StartNew();
        mesh = CollisionMesh.Build(positions, indices, Matrix4x4.Identity);
        var buildMs = sw.Elapsed.TotalMilliseconds;
        try
        {
            Assert.Equal(51200, mesh.TriangleCount);
            output.WriteLine($"mesh: {mesh.TriangleCount} triangles, {mesh.NodeCount} BVH nodes, depth {mesh.Depth}, build {buildMs:F1} ms");

            var mins = StandMins;
            var maxs = StandMaxs;
            var rng = new Random(5);
            const int count = 4096;
            var starts = new Vector3[count];
            var steps = new Vector3[count];
            var rays = new Vector3[count];
            for (var i = 0; i < count; i++)
            {
                var x = (float)rng.NextDouble() * 70f - 35f;
                var z = (float)rng.NextDouble() * 70f - 35f;
                MeshTrace.Trace(out var ground, mesh, new Vector3(x, 10, z), new Vector3(x, -10, z), mins, maxs);
                starts[i] = ground.EndPos;
                var angle = (float)rng.NextDouble() * MathF.Tau;
                steps[i] = new Vector3(MathF.Cos(angle) * 0.08f, -0.05f, MathF.Sin(angle) * 0.08f);   // one 8 ms step at 10 m/s with gravity
                rays[i] = new Vector3(MathF.Cos(angle) * 60f, -8f - (float)rng.NextDouble() * 20f, MathF.Sin(angle) * 60f);
            }

            var hits = 0;
            void Measure(string name, int iterations, Func<int, bool> trace)
            {
                for (var i = 0; i < 1000; i++) trace(i);     // warm up
                var before = GC.GetAllocatedBytesForCurrentThread();
                var t0 = Stopwatch.GetTimestamp();
                for (var i = 0; i < iterations; i++)
                    if (trace(i)) hits++;
                var seconds = Stopwatch.GetElapsedTime(t0).TotalSeconds;
                var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                output.WriteLine($"{name}: {iterations / seconds / 1e6:F2} M traces/s ({seconds * 1e9 / iterations:F0} ns/trace), {allocated} bytes allocated");
                Assert.Equal(0, allocated);
            }

            // Func invocation itself does not allocate; the lambdas capture only locals set up above.
            var m = mesh;
            Measure("player box, 8 ms move step", 200_000, i =>
            {
                MeshTrace.Trace(out var tr, m, starts[i & (count - 1)], starts[i & (count - 1)] + steps[i & (count - 1)], mins, maxs);
                return tr.Hit;
            });
            Measure("player box, ground probe", 200_000, i =>
            {
                var s = starts[i & (count - 1)];
                MeshTrace.Trace(out var tr, m, s, s - new Vector3(0, 1f / 128f, 0), mins, maxs);
                return tr.Hit;
            });
            Measure("player box, 60 m sweep", 50_000, i =>
            {
                var s = starts[i & (count - 1)] + new Vector3(0, 2, 0);
                MeshTrace.Trace(out var tr, m, s, s + rays[i & (count - 1)], mins, maxs);
                return tr.Hit;
            });
            Measure("ray (hitscan), 60 m", 200_000, i =>
            {
                var s = starts[i & (count - 1)] + new Vector3(0, 1, 0);
                MeshTrace.Trace(out var tr, m, s, s + rays[i & (count - 1)], Vector3.Zero, Vector3.Zero);
                return tr.Hit;
            });
            output.WriteLine($"{hits} hits");
        }
        finally
        {
            mesh.Free();
        }
    }
}
