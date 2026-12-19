using System.IO;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>видео на весь экран в браузере (F11) не прячет пилюлю, если включена опция; игры прячутся как раньше.</summary>
public class Tv100Tests
{
    private static readonly ScreenRect Mon = new(0, 0, 1920, 1080);

    private static string RepoFile(string relative, [CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative));

    [Fact]
    public void Browser_Fullscreen_DoesNotHide() =>
        Assert.False(FullscreenRules.ShouldHide(2, Mon, Mon, "MozillaWindowClass", false, foregroundIsBrowser: true));

    [Fact]
    public void NotBrowser_Fullscreen_StillHides() =>
        Assert.True(FullscreenRules.ShouldHide(2, Mon, Mon, "UnityWndClass", false, foregroundIsBrowser: false));

    [Fact]
    public void Default_NoBrowserFlag_HidesAsBefore() =>
        Assert.True(FullscreenRules.ShouldHide(2, Mon, Mon, "Chrome_WidgetWin_1", false));

    [Fact]
    public void Presentation_AlwaysHides_EvenInBrowser() =>
        Assert.True(FullscreenRules.ShouldHide(4, default, Mon, "MozillaWindowClass", false, foregroundIsBrowser: true));

    [Theory]
    [InlineData("chrome.exe")]
    [InlineData("C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe")]
    [InlineData("MSEDGE.EXE")]
    [InlineData("firefox")]
    [InlineData("brave.exe")]
    [InlineData("opera.exe")]
    [InlineData("vivaldi.exe")]
    [InlineData("browser.exe")]
    public void BrowserList_Known(string n) => Assert.True(BrowserList.IsBrowser(n));

    [Theory]
    [InlineData("Discord.exe")]
    [InlineData("game.exe")]
    [InlineData("chromedriver.exe")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("   ")]
    public void BrowserList_Others(string? n) => Assert.False(BrowserList.IsBrowser(n));

    [Fact]
    public void Setting_DefaultOff_AndWired()
    {
        Assert.False(new AppSettings().ShowOverBrowserFullscreen);
        var app = File.ReadAllText(RepoFile("App.xaml.cs"));
        Assert.Contains("Probe(new System.Windows.Interop.WindowInteropHelper(_island).Handle, Settings.ShowOverBrowserFullscreen)", app);
    }

    [Fact]
    public void Probe_AsksExeOnlyWhenOptionOnAndAlreadyHiding()
    {
        var src = File.ReadAllText(RepoFile("Interop/FullscreenState.cs"));
        Assert.Contains("if (hide && showOverBrowser && s != FullscreenRules.Presentation && IsBrowserPid(fpid)) hide = false;", src);
    }
}
