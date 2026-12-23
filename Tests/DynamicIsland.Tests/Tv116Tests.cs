using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv116PipTests
{
    [Fact]
    public void ForeignMove_IsAsync_AndMoveOnly()
    {
        Assert.Equal(0x4000u, PipWindow.ForeignMoveFlags & 0x4000u); // ASYNCWINDOWPOS
        Assert.Equal(0x0001u | 0x0004u | 0x0010u, PipWindow.ForeignMoveFlags & 0x0015u);
    }

    [Theory]
    [InlineData(@"C:\Program Files\Google\Chrome\Application\chrome.exe", true)]
    [InlineData(@"C:\Program Files\Mozilla Firefox\firefox.exe", true)]
    [InlineData(@"C:\Users\x\evil.exe", false)]
    [InlineData(@"C:\Program Files\Teams\Teams.exe", false)]
    [InlineData(null, false)]
    [InlineData("", false)]
    public void PipOwner_MustBeBrowser(string? path, bool expected)
        => Assert.Equal(expected, PipWindow.IsPipOwner(path));
}
