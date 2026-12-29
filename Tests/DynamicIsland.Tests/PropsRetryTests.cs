using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class PropsRetryTests
{
    [Fact] public void FirstFailure_Claims() => Assert.True(new PropsRetry().TryClaim("ym"));
    [Fact] public void SecondFailure_NoClaim() { var r = new PropsRetry(); r.TryClaim("ym"); Assert.False(r.TryClaim("ym")); }
    [Fact] public void OtherSession_IndependentClaim() { var r = new PropsRetry(); r.TryClaim("ym"); Assert.True(r.TryClaim("ff")); }
    [Fact] public void Success_ResetsClaim() { var r = new PropsRetry(); r.TryClaim("ym"); r.Clear("ym"); Assert.True(r.TryClaim("ym")); }
    [Fact] public void Delay_IsAboutOneAndHalfSecond() => Assert.Equal(1500, PropsRetry.Delay.TotalMilliseconds);
}
