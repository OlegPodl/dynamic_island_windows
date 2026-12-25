using System;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class MemoryTrimTests
{
    private static readonly DateTime T = new(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc);

    [Fact] public void FirstTrim_WhenNeverTrimmed() => Assert.True(MemoryTrim.Due(null, T, false));
    [Fact] public void NoTrim_WhenPillExpanded() => Assert.False(MemoryTrim.Due(null, T, true));
    [Fact] public void NoTrim_BeforeInterval() => Assert.False(MemoryTrim.Due(T, T + MemoryTrim.Every - TimeSpan.FromSeconds(1), false));
    [Fact] public void Trim_AtInterval() => Assert.True(MemoryTrim.Due(T, T + MemoryTrim.Every, false));
    [Fact] public void NoTrim_AtInterval_WhenExpanded() => Assert.False(MemoryTrim.Due(T, T + MemoryTrim.Every, true));

    [Fact] public void SkippedTrim_RetriesSoon() => Assert.Equal(MemoryTrim.Retry, MemoryTrim.NextCheck(false));
    [Fact] public void DoneTrim_WaitsFullInterval() => Assert.Equal(MemoryTrim.Every, MemoryTrim.NextCheck(true));
}
