using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv175Tests
{
    private const string FirefoxHash = "8078EDAC3916F4D1";
    private static AudioProc P(string exe, string root) => new(1, exe, 2, root, null);

    [Fact] public void Hash_Is_Detected() => Assert.True(AppVolumeMatch.IsHashAumid(FirefoxHash));
    [Fact] public void KnownBrowserHash_NotHash() => Assert.False(AppVolumeMatch.IsHashAumid("308046B0AF4A39CB"));
    [Fact] public void Name_NotHash() => Assert.False(AppVolumeMatch.IsHashAumid("Spotify.exe"));
    [Fact] public void Hash_WithoutStem_NoMatch() => Assert.False(AppVolumeMatch.Matches(FirefoxHash, P("firefox.exe", "firefox.exe")));
    [Fact] public void Hash_WithStem_MatchesFirefox() => Assert.True(AppVolumeMatch.Matches(FirefoxHash, P("firefox.exe", "firefox.exe"), "firefox"));
    [Fact] public void Hash_WithStem_RootMatch() => Assert.True(AppVolumeMatch.Matches(FirefoxHash, P("plugin.exe", "firefox.exe"), "firefox"));
    [Fact] public void Hash_WithStem_OtherApp_NoMatch() => Assert.False(AppVolumeMatch.Matches(FirefoxHash, P("spotify.exe", "spotify.exe"), "firefox"));
}
