using System;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-24: математика полосы прогресса трека.</summary>
public class TrackProgressTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 17, 12, 0, 0, TimeSpan.Zero);
    private static TrackProgress Make(bool playing = true, int pos = 30, int end = 200, int start = 0) =>
        new(TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(end), TimeSpan.FromSeconds(pos), T0, playing, true);

    [Fact]
    public void Playing_PositionAdvancesByClock() =>
        Assert.Equal(TimeSpan.FromSeconds(40), Make().PositionAt(T0.AddSeconds(10)));

    [Fact]
    public void Paused_PositionStands() =>
        Assert.Equal(TimeSpan.FromSeconds(30), Make(playing: false).PositionAt(T0.AddSeconds(10)));

    [Fact]
    public void Position_NeverPastEnd() =>
        Assert.Equal(TimeSpan.FromSeconds(200), Make().PositionAt(T0.AddSeconds(999)));

    [Fact]
    public void Position_ClockGoingBackwards_DoesNotRewind() =>
        Assert.Equal(TimeSpan.FromSeconds(30), Make().PositionAt(T0.AddSeconds(-5)));

    [Fact]
    public void Fraction_IsRelativeToStart() =>
        Assert.Equal(0.5, Make(playing: false, pos: 150, end: 200, start: 100).FractionAt(T0), 3);

    [Fact]
    public void NoDuration_NoBar_FractionZero()
    {
        Assert.False(TrackProgress.None.HasDuration);
        Assert.Equal(0, TrackProgress.None.FractionAt(T0));
    }

    [Theory]
    [InlineData(0.0, 100)]
    [InlineData(0.5, 150)]
    [InlineData(1.0, 200)]
    [InlineData(-3, 100)]
    [InlineData(7, 200)]
    [InlineData(double.NaN, 100)]
    public void SeekTarget_ClampedAndOffsetByStart(double fraction, int expectedSeconds) =>
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), Make(start: 100, end: 200).SeekTarget(fraction));

    [Theory]
    [InlineData(true, true, false, true)]
    [InlineData(false, true, false, false)] // пауза — двигать нечего
    [InlineData(true, false, false, false)] // свёрнуто: без таймера
    [InlineData(true, true, true, false)]   // сон
    public void Tick_OnlyWhenPlayingVisibleAwake(bool playing, bool visible, bool dormant, bool expected) =>
        Assert.Equal(expected, TrackProgress.ShouldTick(playing, visible, dormant));

    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(187, "3:07")]
    [InlineData(3723, "1:02:03")]
    [InlineData(-5, "0:00")]
    public void Format_MinutesAndHours(int seconds, string expected) =>
        Assert.Equal(expected, TrackProgress.Format(TimeSpan.FromSeconds(seconds)));
}

/// <summary>TV-24: после перемотки показываем цель, а не пришедший следом снимок со старой позицией.</summary>
public class TrackProgressSeekTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 17, 12, 0, 0, TimeSpan.Zero);
    private static TrackProgress Playing(int pos = 12) =>
        new(TimeSpan.Zero, TimeSpan.FromSeconds(100), TimeSpan.FromSeconds(pos), T0, true, true);

    [Fact]
    public void JustAfterSeek_ShowsTarget_NotStaleSnapshot() =>
        Assert.Equal(0.5, Playing(12).DisplayFraction(T0.AddSeconds(1), TimeSpan.FromSeconds(49), T0), 3); // 49 + 1 с хода

    [Fact]
    public void AfterHold_FallsBackToSnapshot() =>
        Assert.Equal(0.2, Playing(12).DisplayFraction(T0.AddSeconds(8), TimeSpan.FromSeconds(49), T0.AddSeconds(-1) - TrackProgress.SeekHold), 3);

    [Fact]
    public void NoSeek_UsesSnapshot() =>
        Assert.Equal(0.17, Playing(12).DisplayFraction(T0.AddSeconds(5), null, T0), 3);

    [Fact]
    public void Paused_TargetStands() =>
        Assert.Equal(0.49, (Playing() with { IsPlaying = false }).DisplayFraction(T0.AddSeconds(2), TimeSpan.FromSeconds(49), T0), 3);
}
