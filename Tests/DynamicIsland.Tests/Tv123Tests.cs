using DynamicIsland.Interop;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv123TitleFallbackTests
{
    [Fact]
    public void NonBrowserWindow_WithTitleInCaption_IsRejected()
        => Assert.False(WindowFinder.TitleMatches("Моя песня - Блокнот", "Моя песня", ownerIsBrowser: false));

    [Fact]
    public void BrowserWindow_WithTitleInCaption_IsAccepted()
        => Assert.True(WindowFinder.TitleMatches("Моя песня - YouTube", "Моя песня", ownerIsBrowser: true));

    [Theory]
    [InlineData("Hi")]
    [InlineData("  a ")]
    [InlineData("")]
    [InlineData(null)]
    public void ShortOrEmptyHint_MatchesNothing(string? hint)
        => Assert.False(WindowFinder.TitleMatches("Hi there - Chrome", hint, ownerIsBrowser: true));
}
