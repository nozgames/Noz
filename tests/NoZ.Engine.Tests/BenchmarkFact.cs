//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A test that measures speed: it stays out of a normal run. NOZ_BENCH=1 runs it.
//

using Xunit;

namespace NoZ.Engine.Tests;

public sealed class BenchmarkFactAttribute : FactAttribute
{
    public BenchmarkFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("NOZ_BENCH") != "1") Skip = "a benchmark: NOZ_BENCH=1";
    }
}
