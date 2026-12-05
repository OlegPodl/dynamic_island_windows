using System.Collections.Generic;
using DynamicIsland.Core;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>
/// TV-78, правило владельца: HUD раскладки — только если язык реально сменился (и при переходе в окно с другой раскладкой).
/// Ложный HUD на Alt+Tab между окнами с одинаковой раскладкой давали окна оболочки со своей устаревшей раскладкой.
/// </summary>
public class Tv78Tests
{
    private const long Ru = 0x04190419, En = 0x04090409;

    [Fact]
    public void AltTab_SameLayout_ThroughShellWindows_NoHud()
    {
        var t = new LayoutTracker();
        Assert.False(t.OnSample(new LayoutSample(Ru, "Notepad"), 0, out _));
        Assert.False(t.OnSample(new LayoutSample(En, "XamlExplorerHostIslandWindow"), 0, out _)); // переключатель Alt+Tab
        Assert.False(t.OnSample(new LayoutSample(En, "ForegroundStaging"), 0, out _));
        Assert.False(t.OnSample(new LayoutSample(En, "Progman"), 0, out _));                      // рабочий стол (замер: EN при RU у всех)
        Assert.False(t.OnSample(new LayoutSample(Ru, "Chrome_WidgetWin_1"), 0, out _));            // то же RU — HUD нет
    }

    [Fact]
    public void AltTab_ToWindowWithOtherLayout_Hud()
    {
        var t = new LayoutTracker();
        t.OnSample(new LayoutSample(Ru, "Notepad"), 0, out _);
        t.OnSample(new LayoutSample(En, "XamlExplorerHostIslandWindow"), 0, out _);
        Assert.True(t.OnSample(new LayoutSample(En, "FLUTTER_RUNNER_WIN32_WINDOW"), 0, out var c)); // язык правда другой — показываем
        Assert.Equal("EN", c.Short);
    }

    [Fact]
    public void SwitchInSameWindow_Hud()
    {
        var t = new LayoutTracker();
        t.OnSample(new LayoutSample(Ru, "Notepad"), 0, out _);
        Assert.True(t.OnSample(new LayoutSample(En, "Notepad"), 0, out var c));
        Assert.Equal("EN", c.Short);
    }

    [Theory]
    [InlineData("Progman", true)]
    [InlineData("WorkerW", true)]
    [InlineData("Shell_TrayWnd", true)]
    [InlineData("Shell_SecondaryTrayWnd", true)]
    [InlineData("ForegroundStaging", true)]
    [InlineData("XamlExplorerHostIslandWindow", true)]
    [InlineData("MultitaskingViewFrame", true)]
    [InlineData("CabinetWClass", false)] // проводник — в нём печатают
    [InlineData(null, false)]
    public void ShellWindows(string? cls, bool shell) => Assert.Equal(shell, LayoutTracker.IsShellWindow(cls));

    [Fact]
    public void Service_SkipsShellWindow()
    {
        var now = new LayoutSample(Ru, "Notepad");
        var got = new List<LayoutChange>();
        using var s = new KeyboardLayoutService(a => a(), () => now, osHooks: false);
        s.Changed += got.Add;
        s.SetEnabled(true);
        now = new(En, "Progman"); s.Sample();
        now = new(Ru, "Chrome_WidgetWin_1"); s.Sample();
        Assert.Empty(got);
        now = new(En, "Chrome_WidgetWin_1"); s.Sample();
        Assert.Equal("EN", Assert.Single(got).Short);
    }
}
