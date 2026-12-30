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

public class Tv175bTests
{
    private static string Src()
    {
        var d = new System.IO.DirectoryInfo(System.AppContext.BaseDirectory);
        while (d != null && !System.IO.File.Exists(System.IO.Path.Combine(d.FullName, "Interop", "AppVolume.cs"))) d = d.Parent;
        return System.IO.File.ReadAllText(System.IO.Path.Combine(d!.FullName, "Interop", "AppVolume.cs"));
    }
    [Fact] public void StemWrittenUnderLockWithAumidCheck() => Assert.Contains("if (stem != null && _aumid == aumid) _hashStem = stem;", Src());
    [Fact] public void AttachResetsUnderLock() => Assert.Contains("lock (_gate) { _aumid = aumid ?? \"\"; _hashStem = null; }", Src());
    [Fact] public void StemNotWrittenOutsideLock()
    {
        var s = Src();
        Assert.DoesNotContain("_hashStem = st;", s);
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(s, @"_hashStem = stem;").Count);
    }
}
