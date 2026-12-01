using System.Collections.Generic;
using DynamicIsland.Core;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-78: HUD раскладки не вылезает на Alt+Tab — раскладка своя у каждого окна, смена окна не смена языка.</summary>
public class Tv78Tests
{
    private const long Ru = 0x04190419, En = 0x04090409;
    private const long Notepad = 0x100, Chrome = 0x200, Switcher = 0x300, Flyout = 0x400;

    [Fact]
    public void AltTab_ToWindowWithOtherLanguage_NoHud()
    {
        var t = new LayoutTracker();
        Assert.False(t.OnSample(new(Ru, Notepad), 0, out _));
        Assert.False(t.OnSample(new(Ru, Switcher), 100, out _));   // переключатель Alt+Tab
        Assert.False(t.OnSample(new(En, Chrome), 400, out _));     // окно с другой раскладкой — не смена
        Assert.False(t.OnSample(new(Ru, Notepad), 9000, out _));   // и обратно — тоже
    }

    [Fact]
    public void AltTab_Direct_NoHud()
    {
        var t = new LayoutTracker();
        t.OnSample(new(Ru, Notepad), 0, out _);
        Assert.False(t.OnSample(new(En, Chrome), 50, out _));
        Assert.False(t.OnSample(new(Ru, Notepad), 100, out _));    // быстро туда-обратно: в блокноте язык не менялся
    }

    [Fact]
    public void SwitchInSameWindow_AfterAltTab_Hud()
    {
        var t = new LayoutTracker();
        t.OnSample(new(Ru, Notepad), 0, out _);
        t.OnSample(new(En, Chrome), 100, out _);
        Assert.True(t.OnSample(new(Ru, Chrome), 5000, out var c)); // переключил язык в самом Chrome
        Assert.Equal("RU", c.Short);
    }

    [Fact]
    public void BackFromShortFlyout_WithChangedLanguage_Hud()
    {
        // Win+Space: всплывашка ненадолго становится передним окном, язык меняется в блокноте
        var t = new LayoutTracker();
        t.OnSample(new(Ru, Notepad), 0, out _);
        Assert.False(t.OnSample(new(Ru, Flyout), 3000, out _));
        Assert.True(t.OnSample(new(En, Notepad), 3600, out var c));
        Assert.Equal("EN", c.Short);
    }

    [Fact]
    public void BackAfterLongStay_NotTransient_NoHud()
    {
        var t = new LayoutTracker();
        t.OnSample(new(Ru, Notepad), 0, out _);
        t.OnSample(new(Ru, Chrome), 100, out _);
        Assert.False(t.OnSample(new(En, Notepad), 100 + 5000, out _)); // Chrome был долго — это Alt+Tab, не всплывашка
    }

    [Fact]
    public void Service_AltTabNoHud_SameWindowHud()
    {
        var now = new LayoutSample(Ru, Notepad);
        long clock = 0;
        var got = new List<LayoutChange>();
        using var s = new KeyboardLayoutService(a => a(), () => now, osHooks: false, clockMs: () => clock);
        s.Changed += got.Add;
        s.SetEnabled(true);                    // отсчёт
        clock = 5000; now = new(En, Chrome); s.Sample();
        Assert.Empty(got);
        clock = 9000; now = new(Ru, Chrome); s.Sample();
        Assert.Equal("RU", Assert.Single(got).Short);
    }
}
