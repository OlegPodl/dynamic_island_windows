using System.Collections.Generic;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv179DemoTests
{
    private static System.Func<string, string?> Env(params (string, string)[] kv)
    {
        var d = new Dictionary<string, string>(); foreach (var (k, v) in kv) d[k] = v;
        return n => d.TryGetValue(n, out var v) ? v : null;
    }

    [Fact]
    public void Demo_OnlyWithBenchAndFlag()
    {
        Assert.False(BenchMode.DemoIn(Env()));
        Assert.False(BenchMode.DemoIn(Env(("DYNAMICISLAND_DEMO", "1")))); // без BENCH демо не включается
        Assert.False(BenchMode.DemoIn(Env(("DYNAMICISLAND_BENCH", "1"))));
        Assert.False(BenchMode.DemoIn(Env(("DYNAMICISLAND_BENCH", "1"), ("DYNAMICISLAND_DEMO", "0"))));
        Assert.True(BenchMode.DemoIn(Env(("DYNAMICISLAND_BENCH", "1"), ("DYNAMICISLAND_DEMO", "1"))));
    }
}
