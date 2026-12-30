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
}
