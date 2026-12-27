using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class HoverPolicyTests
{
    [Theory]
    [InlineData(true, false, false, true)]
    [InlineData(true, true, false, false)]
    [InlineData(true, false, true, false)]
    [InlineData(false, false, false, false)]
    public void OpenHubOverNotification_Table(bool notif, bool otp, bool hud, bool expected)
        => Assert.Equal(expected, HoverPolicy.OpenHubOverNotification(notif, otp, hud));
}
