using System.Linq;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv53Tests
{
    private static AudioProc P(int pid, string exe, int rootPid = 0, string? rootExe = null, string? pf = null) =>
        new(pid, exe, rootPid == 0 ? pid : rootPid, rootExe ?? exe, pf);

    [Theory]
    [InlineData("Spotify.exe", "spotify")]
    [InlineData(@"C:\Apps\Spotify.exe", "spotify")]
    [InlineData("Chrome", "chrome")]
    [InlineData("MSEdge", "msedge")]
    [InlineData("308046B0AF4A39CB", "firefox")]
    [InlineData("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic", "")]
    [InlineData("", "")]
    public void ExeStem_FromAumid(string aumid, string expected) => Assert.Equal(expected, AppVolumeMatch.ExeStem(aumid));

    [Fact]
    public void Browser_AudioInChildProcess_MatchesByRoot()
    {
        // звук играет chrome.exe (utility audio), корень цепочки тоже chrome.exe
        Assert.True(AppVolumeMatch.Matches("Chrome", P(900, "chrome.exe", 100, "chrome.exe")));
        // корень — другой exe (например, steamwebhelper от чужого приложения) — не наш
        Assert.False(AppVolumeMatch.Matches("Chrome", P(901, "steamwebhelper.exe", 101, "steam.exe")));
    }

    [Fact]
    public void ChildOfMatchingRoot_Matches() =>
        Assert.True(AppVolumeMatch.Matches("Spotify.exe", P(5, "SpotifyHelper.exe", 4, "Spotify.exe")));

    [Fact]
    public void Packaged_MatchesByFamily_NotByExe()
    {
        const string aumid = "Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic";
        Assert.True(AppVolumeMatch.Matches(aumid, P(7, "Microsoft.Media.Player.exe", pf: "Microsoft.ZuneMusic_8wekyb3d8bbwe")));
        Assert.False(AppVolumeMatch.Matches(aumid, P(8, "ZuneMusic.exe")));
        Assert.False(AppVolumeMatch.Matches(aumid, P(9, "chrome.exe", pf: "Other_abc")));
    }

    [Fact]
    public void Pick_EmptyAumid_PicksNothing() =>
        Assert.Empty(AppVolumeMatch.Pick("  ", new[] { P(1, "a.exe") }, p => p));

    [Fact]
    public void Pick_ReturnsOnlyMatching()
    {
        var all = new[] { P(1, "chrome.exe"), P(2, "spotify.exe"), P(3, "chrome.exe") };
        Assert.Equal(new[] { 1, 3 }, AppVolumeMatch.Pick("Chrome", all, p => p).Select(p => p.Pid).ToArray());
    }

    [Fact]
    public void Combine_TakesLoudest_MutedOnlyWhenAllMuted()
    {
        Assert.Equal(0.8f, AppVolumeMatch.Combine(new[] { 0.2f, 0.8f }));
        Assert.Equal(0f, AppVolumeMatch.Combine(new float[0]));
        Assert.False(AppVolumeMatch.CombineMuted(new[] { true, false }));
        Assert.True(AppVolumeMatch.CombineMuted(new[] { true, true }));
        Assert.False(AppVolumeMatch.CombineMuted(new bool[0]));
    }

    [Fact]
    public void Scale_KeepsRelativeLevels_LoudestGetsTarget()
    {
        var r = AppVolumeMatch.Scale(new[] { 0.5f, 1.0f }, 0.4f);
        Assert.Equal(0.2f, r[0], 3);
        Assert.Equal(0.4f, r[1], 3);
    }

    [Fact]
    public void Scale_AllZero_AllGetTarget_AndClamps()
    {
        Assert.All(AppVolumeMatch.Scale(new[] { 0f, 0f }, 0.3f), v => Assert.Equal(0.3f, v, 3));
        Assert.Equal(1f, AppVolumeMatch.Scale(new[] { 0.5f }, 5f)[0]);
    }

    [Fact]
    public void IsCurrent_OnlyWhileSameManagerStillAttached()
    {
        var m = new object();
        Assert.True(DynamicIsland.Interop.AppVolume.IsCurrent(m, m));
        Assert.False(DynamicIsland.Interop.AppVolume.IsCurrent(null, m));      // Detach отработал
        Assert.False(DynamicIsland.Interop.AppVolume.IsCurrent(new object(), m)); // переподключились к другому
    }

    [Fact]
    public void Detach_ClearsState_AndIsIdempotent()
    {
        using var a = new DynamicIsland.Interop.AppVolume();
        a.Attach("Chrome", out _, out _);
        a.Detach();
        a.Detach();
        Assert.False(a.Read(out _, out _));
        Assert.False(a.SetVolume(0.5f));
    }

    [Theory]
    [InlineData(0, 42u, 42)]            // S_OK
    [InlineData(1, 42u, 42)]            // S_FALSE: многопроцессная сессия (WinRT MediaPlayer) — pid валиден
    [InlineData(1, 0u, null)]           // S_FALSE, но pid 0
    [InlineData(0, 0u, null)]           // системные звуки
    [InlineData(-2147467259, 42u, null)] // E_FAIL
    public void PidFromHr_SuccessCodesAreUsable(int hr, uint pid, int? expected) =>
        Assert.Equal(expected, AppVolumeMatch.PidFromHr(hr, pid));
}
