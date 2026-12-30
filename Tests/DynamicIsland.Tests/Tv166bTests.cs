using System;
using System.IO;
using DynamicIsland.Core;
using System.Linq;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv166bTests
{
    private static string Src(params string[] parts)
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "DynamicIsland.csproj"))) d = d.Parent;
        return File.ReadAllText(Path.Combine(new[] { d!.FullName }.Concat(parts).ToArray()));
    }

    [Theory]
    [InlineData(0.0)] [InlineData(0.3)] [InlineData(0.9)] [InlineData(5.0)]
    public void EqBarsInto_MatchesEqBars_AndQuantizeInPlace_MatchesQuantizeBars(double level)
    {
        var expected = MusicAnim.QuantizeBars(MusicAnim.EqBars(level)!);
        var buf = new double[4];
        Assert.True(MusicAnim.EqBarsInto(level, buf));
        MusicAnim.QuantizeInPlace(buf);
        Assert.Equal(expected, buf);
    }

    [Fact]
    public void EqBarsInto_NoLevel_False()
    {
        Assert.False(MusicAnim.EqBarsInto(-1, new double[4]));
        Assert.False(MusicAnim.EqBarsInto(double.NaN, new double[4]));
    }

    [Fact]
    public void Interval_QuietLongEnough_Slows_ThenSoundBringsBack()
    {
        Assert.Equal(MusicAnim.EqActiveMs, MusicAnim.EqIntervalMs(0));
        Assert.Equal(MusicAnim.EqActiveMs, MusicAnim.EqIntervalMs(MusicAnim.EqQuietTicks - 1));
        Assert.Equal(MusicAnim.EqIdleMs, MusicAnim.EqIntervalMs(MusicAnim.EqQuietTicks));
    }

    [Fact]
    public void HubTrim_OnlyCollapsed_AndNotTooOften()
    {
        var now = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
        Assert.True(MemoryTrim.DueAfterHub(null, now, false));
        Assert.False(MemoryTrim.DueAfterHub(null, now, true));                       // пилюля развёрнута
        Assert.False(MemoryTrim.DueAfterHub(now.AddMinutes(-4), now, false));        // < 5 мин с прошлого
        Assert.True(MemoryTrim.DueAfterHub(now.AddMinutes(-5), now, false));
    }

    [Fact]
    public void Tick_HasNoAllocations_AndHubCloseReleasesBackground()
    {
        var m = Src("UI", "IslandWindow.MusicAnim.cs");
        var tick = m[m.IndexOf("private void EqLevelTick()", StringComparison.Ordinal)..m.IndexOf("private void ReleaseCoverBg()", StringComparison.Ordinal)];
        Assert.DoesNotContain("new[]", tick);
        Assert.DoesNotContain("new double[", tick);
        Assert.Contains("EqBarsFromHistory(", tick);
        var w = Src("UI", "IslandWindow.xaml.cs");
        Assert.Contains("ReleaseCoverBg(); ScheduleHubTrim();", w);
        Assert.Contains("ApplyMusicVisuals(_media?.Cover, fade: false);", w);
    }
}
