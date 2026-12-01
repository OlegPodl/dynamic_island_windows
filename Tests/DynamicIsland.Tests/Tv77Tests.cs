using System.IO;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-77: пилюля не пропадает сама — «полноэкранное» системы проверяем окном на мониторе пилюли и не прячем по одному замеру.</summary>
public class Tv77Tests
{
    private static readonly ScreenRect Mon = new(0, 0, 1920, 1080);
    private static readonly ScreenRect Mon2 = new(1920, 0, 3840, 1080);

    private static string RepoFile(string relative, [CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative));

    [Fact]
    public void Busy_WithWindowCoveringPillMonitor_Hides() =>
        Assert.True(FullscreenRules.ShouldHide(2, Mon, Mon, "Chrome_WidgetWin_1", false));

    [Fact]
    public void D3D_Covering_Hides() => Assert.True(FullscreenRules.ShouldHide(3, new(-8, -8, 1928, 1088), Mon, "UnityWndClass", false));

    [Fact]
    public void Busy_ButForegroundIsOrdinaryWindow_DoesNotHide() =>
        Assert.False(FullscreenRules.ShouldHide(2, new(100, 100, 1200, 900), Mon, "Notepad", false));

    [Fact]
    public void Busy_FullscreenOnOtherMonitor_DoesNotHide() =>
        Assert.False(FullscreenRules.ShouldHide(2, Mon2, Mon, "Chrome_WidgetWin_1", false));

    [Theory]
    [InlineData("Progman")]
    [InlineData("WorkerW")]
    [InlineData("Shell_TrayWnd")]
    public void Busy_DesktopOrTaskbar_DoesNotHide(string cls) => Assert.False(FullscreenRules.ShouldHide(2, Mon, Mon, cls, false));

    [Fact]
    public void Busy_OwnWindow_DoesNotHide() => Assert.False(FullscreenRules.ShouldHide(2, Mon, Mon, "HwndWrapper", true));

    [Fact]
    public void NotBusy_DoesNotHide() => Assert.False(FullscreenRules.ShouldHide(5, Mon, Mon, "Chrome_WidgetWin_1", false));

    [Fact]
    public void Presentation_HidesWithoutWindow() => Assert.True(FullscreenRules.ShouldHide(4, default, Mon, null, false));

    [Fact]
    public void Debounce_OneBusySample_DoesNotHide_TwoDo_ShowAtOnce()
    {
        var d = new FullscreenDebounce();
        Assert.False(d.Next(true));   // одиночный замер «занят» — было мигание на 2 с
        Assert.False(d.Next(false));
        Assert.False(d.Next(true));
        Assert.True(d.Next(true));    // два подряд — правда полноэкранное
        Assert.True(d.Next(true));
        Assert.False(d.Next(false));  // вышли — показываем сразу
        d.Next(true); d.Next(true);
        d.Reset();
        Assert.False(d.Hidden);
    }

    [Fact]
    public void App_UsesProbeAndDebounce_AndLogsTransition()
    {
        var app = File.ReadAllText(RepoFile("App.xaml.cs"));
        Assert.Contains("Interop.FullscreenState.Probe(", app);
        Assert.Contains("_fsDebounce.Next(p.Hide)", app);
        Assert.Contains("fullscreen: hide (state", app);
        Assert.DoesNotContain("FullscreenState.IsBusy()", app);
    }
}
