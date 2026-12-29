using System.Linq;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv163Tests
{
    private const string Ym = "ru.yandex.desktop.music";

    private static AudioProc P(int pid, string exe, int rootPid = 0, string? rootExe = null, string? pf = null) =>
        new(pid, exe, rootPid == 0 ? pid : rootPid, rootExe ?? exe, pf);

    [Fact]
    public void YandexMusic_ChildAudioProcess_MatchesByRootExe()
    {
        // живая ЯМ: звук в дочернем utility-процессе, корень — тот же exe
        Assert.True(AppVolumeMatch.Matches(Ym, P(13144, "Яндекс Музыка.exe", 21220, "Яндекс Музыка.exe")));
    }

    [Fact]
    public void YandexMusic_ProcessItself_Matches() =>
        Assert.True(AppVolumeMatch.Matches(Ym, P(21220, "Яндекс Музыка.exe")));

    [Fact]
    public void YandexMusic_LatinExeName_Matches() =>
        Assert.True(AppVolumeMatch.Matches(Ym.ToUpperInvariant(), P(5, "YandexMusic.exe")));

    [Fact]
    public void YandexMusic_OtherApp_DoesNotMatch()
    {
        Assert.False(AppVolumeMatch.Matches(Ym, P(1, "chrome.exe")));
        Assert.False(AppVolumeMatch.Matches(Ym, P(2, "Spotify.exe")));
        Assert.False(AppVolumeMatch.Matches(Ym, P(3, "browser.exe", 4, "browser.exe"))); // Яндекс.Браузер
    }

    [Fact]
    public void Pick_YandexMusic_KeepsOnlyItsSessions()
    {
        var all = new[] { P(1, "Яндекс Музыка.exe", 9, "Яндекс Музыка.exe"), P(2, "chrome.exe"), P(3, "Яндекс Музыка.exe", 9, "Яндекс Музыка.exe") };
        Assert.Equal(new[] { 1, 3 }, AppVolumeMatch.Pick(Ym, all, p => p).Select(p => p.Pid).ToArray());
    }

    [Fact]
    public void KnownExeStems_UnknownAumid_Empty()
    {
        Assert.Empty(AppVolumeMatch.KnownExeStems("Spotify.exe"));
        Assert.Empty(AppVolumeMatch.KnownExeStems(""));
    }

    [Fact]
    public void UnknownReverseDns_StillNoMatch() =>
        Assert.False(AppVolumeMatch.Matches("com.example.player", P(1, "Яндекс Музыка.exe")));
}
