using System;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv24aTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static TrackProgress P(bool canSeek = true) =>
        TimelineGuard.Build(TimeSpan.Zero, TimeSpan.FromMinutes(4), TimeSpan.FromSeconds(30), T0, true, canSeek)!;

    [Fact]
    public void Build_NoDuration_IsNull()
    {
        Assert.Null(TimelineGuard.Build(TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, T0, true, true));
        Assert.Null(TimelineGuard.Build(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5), TimeSpan.Zero, T0, true, true));
        Assert.Null(TimelineGuard.Build(TimeSpan.FromSeconds(9), TimeSpan.FromSeconds(5), TimeSpan.Zero, T0, true, true));
    }

    [Fact]
    public void Build_PassesFields()
    {
        var p = P();
        Assert.Equal(TimeSpan.FromMinutes(4), p.End);
        Assert.Equal(TimeSpan.FromSeconds(30), p.Position);
        Assert.True(p.IsPlaying);
        Assert.True(p.CanSeek);
    }

    [Fact]
    public void Seek_InsideRange_Allowed_IncludingEdges()
    {
        Assert.True(TimelineGuard.IsSeekAllowed(P(), TimeSpan.FromSeconds(100)));
        Assert.True(TimelineGuard.IsSeekAllowed(P(), TimeSpan.Zero));
        Assert.True(TimelineGuard.IsSeekAllowed(P(), TimeSpan.FromMinutes(4)));
    }

    [Fact]
    public void Seek_OutsideRange_Refused()
    {
        Assert.False(TimelineGuard.IsSeekAllowed(P(), TimeSpan.FromMinutes(4) + TimeSpan.FromTicks(1)));
        Assert.False(TimelineGuard.IsSeekAllowed(P(), TimeSpan.FromTicks(-1)));
        Assert.False(TimelineGuard.IsSeekAllowed(P(), TimeSpan.MaxValue));
    }

    [Fact]
    public void Seek_WhenSourceForbids_OrNoProgress_Refused()
    {
        Assert.False(TimelineGuard.IsSeekAllowed(P(canSeek: false), TimeSpan.FromSeconds(10)));
        Assert.False(TimelineGuard.IsSeekAllowed(null, TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void Build_AbsurdValues_AreRefused_AndNeverThrowInUiMath()
    {
        Assert.Null(MediaTimeline_Build(TimeSpan.MinValue, TimeSpan.MaxValue, TimeSpan.Zero));
        Assert.Null(MediaTimeline_Build(TimeSpan.FromSeconds(-1), TimeSpan.FromMinutes(4), TimeSpan.Zero));
        Assert.Null(MediaTimeline_Build(TimeSpan.Zero, TimeSpan.FromHours(25), TimeSpan.Zero));
        Assert.Null(MediaTimeline_Build(TimeSpan.Zero, TimeSpan.FromMinutes(4), TimeSpan.MaxValue));
        Assert.Null(MediaTimeline_Build(TimeSpan.Zero, TimeSpan.FromMinutes(4), TimeSpan.MinValue));
        Assert.Null(MediaTimeline_Build(TimeSpan.Zero, TimeSpan.FromMinutes(4), TimeSpan.FromHours(3)));
    }

    [Fact]
    public void Build_NormalAndSlightOvershoot_Kept_AndUiMathWorks()
    {
        var p = MediaTimeline_Build(TimeSpan.Zero, TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(4) + TimeSpan.FromMinutes(30));
        Assert.NotNull(p);
        _ = p!.PositionAt(DateTimeOffset.UtcNow);
        _ = p.FractionAt(DateTimeOffset.UtcNow);
    }

    private static TrackProgress? MediaTimeline_Build(TimeSpan s, TimeSpan e, TimeSpan pos) =>
        TimelineGuard.Build(s, e, pos, T0, true, true);
}
