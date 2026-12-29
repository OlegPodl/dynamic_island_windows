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

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void CanShowQueued_WaitsWhileExpanded(bool expanded, bool expected)
        => Assert.Equal(expected, HoverPolicy.CanShowQueued(expanded));

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]   // окно сжалось под неподвижной мышью: флаг застарел, курсор вне пилюли
    [InlineData(false, true, false)]
    [InlineData(false, false, false)]
    public void WaitForLeave_NeedsRealCursor(bool flag, bool over, bool expected)
        => Assert.Equal(expected, HoverPolicy.WaitForLeave(flag, over));
}
