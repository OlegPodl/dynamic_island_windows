using System;
using System.Linq;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv174EqTests
{
    [Fact]
    public void TypicalMusicLevel_MovesBarsMoreThanBefore()
    {
        // типичные уровни 0.1–0.5 от пика: раньше (sqrt) 0.32–0.71, теперь шире
        var n = new LevelNorm();
        n.Next(0.06);                                     // пик
        for (int i = 0; i < 60; i++) n.Next(0.03);        // TV-182: среднее уже на типичном уровне
        double lo = n.Next(0.006), hi = n.Next(0.03);
        Assert.True(hi - lo > 0.35, $"{lo} {hi}");
    }

    [Fact]
    public void Floor_QuietPassagesAreNotSilence()
    {
        var n = new LevelNorm();
        n.Next(0.06);
        Assert.True(n.Next(0.01) > 0);                   // 0.01 раньше было ниже Floor=0.02 -> 0
        Assert.Equal(0, n.Next(0.002));
    }

    [Fact]
    public void Bars_FollowDelayedLevels_NotInLockstep()
    {
        var hist = new double[MusicAnim.EqHistory];
        var bars = new double[4];
        foreach (var l in new[] { 0.1, 0.9, 0.2, 0.8 }) MusicAnim.PushLevel(hist, l);
        Assert.True(MusicAnim.EqBarsFromHistory(hist, bars));
        Assert.True(bars.Max() - bars.Min() > 0.3, string.Join(",", bars));   // полоски заметно разные
    }

    [Fact]
    public void BarsMoveOnFourOfFiveSteps_ForTypicalFluctuatingLevel()
    {
        // кадр-тест qa в миниатюре: 5 интервалов, изменение хотя бы у 4
        var n = new LevelNorm(); n.Next(0.06);
        var hist = new double[MusicAnim.EqHistory]; var bars = new double[4]; double[]? prev = null; int changed = 0;
        foreach (var raw in new[] { 0.02, 0.045, 0.012, 0.05, 0.025, 0.008 })
        {
            MusicAnim.PushLevel(hist, n.Next(raw));
            MusicAnim.EqBarsFromHistory(hist, bars);
            MusicAnim.QuantizeInPlace(bars);
            if (prev != null && !MusicAnim.SameBars(prev, bars)) changed++;
            prev = (double[])bars.Clone();
        }
        Assert.True(changed >= 4, $"{changed}");
    }

    [Fact]
    public void NoLevel_False_AndNoAllocationApi()
    {
        var hist = new double[MusicAnim.EqHistory]; hist[0] = -1;
        Assert.False(MusicAnim.EqBarsFromHistory(hist, new double[4]));
        hist[0] = double.NaN;
        Assert.False(MusicAnim.EqBarsFromHistory(hist, new double[4]));
    }

    [Fact]
    public void Silence_BarsAtMinimum()
    {
        var hist = new double[MusicAnim.EqHistory]; var bars = new double[4];
        Assert.True(MusicAnim.EqBarsFromHistory(hist, bars));
        Assert.All(bars, v => Assert.Equal(0.2, v, 6));
    }

    [Fact]
    public void Tv182_CompressedMusic_BarsSwingWide_SteadyStaysHigh()
    {
        // сжатая музыка: сырой пик колеблется 0.7–1.0 от максимума — раньше полоски почти не двигались
        var n = new LevelNorm(); n.Next(0.06);
        double mn = 1, mx = 0;
        for (int i = 0; i < 200; i++) { double v = n.Next(i % 2 == 0 ? 0.06 : 0.042); if (i > 100) { mn = Math.Min(mn, v); mx = Math.Max(mx, v); } }
        Assert.True(mx - mn > 0.45, $"{mn} {mx}");
        var s = new LevelNorm(); double last = 0;
        for (int i = 0; i < 100; i++) last = s.Next(0.06);
        Assert.True(last > 0.95, $"{last}");                  // ровный звук — полоски высокие, как раньше
    }

}
