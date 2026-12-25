using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class MotionPolicyTests
{
    [Fact]
    public void Normal_Springs450ms()
    {
        var m = MotionPolicy.For(calm: false, windowsAnimations: true);
        Assert.Equal(450, m.DurationMs);
        Assert.True(m.Bounces);
        Assert.False(m.Instant);
    }

    [Fact]
    public void Calm_NoBounce_Shorter()
    {
        var m = MotionPolicy.For(calm: true, windowsAnimations: true);
        Assert.Equal(300, m.DurationMs);
        Assert.False(m.Bounces);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WindowsAnimationsOff_AlwaysInstant(bool calm)
    {
        var m = MotionPolicy.For(calm, windowsAnimations: false);
        Assert.True(m.Instant);
        Assert.False(m.Bounces);
    }
}
