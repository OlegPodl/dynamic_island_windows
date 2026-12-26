using System.IO;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

public class Tv137Tests
{
    private static string Here([CallerFilePath] string p = "") => p;
    private static string Src(string dir, string file) =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", dir, file))).Replace("\r\n", "\n");

    [Fact]
    public void WantsThumb_NotForMinimized()
    {
        Assert.True(SwitcherThumbs.WantsThumb(false));
        Assert.False(SwitcherThumbs.WantsThumb(true));
    }

    [Fact]
    public void Fit_KeepsAspectAndCenters()
    {
        var f = SwitcherThumbs.Fit(1920, 1080, 96, 54)!.Value;
        Assert.Equal((0, 0, 96, 54), (f.X, f.Y, f.W, f.H));
        var tall = SwitcherThumbs.Fit(500, 1000, 96, 54)!.Value; // узкое высокое окно: по высоте, по центру
        Assert.Equal(54, tall.H, 3); Assert.Equal(27, tall.W, 3); Assert.Equal(34.5, tall.X, 3); Assert.Equal(0, tall.Y, 3);
        var wide = SwitcherThumbs.Fit(1000, 100, 96, 54)!.Value;
        Assert.Equal(96, wide.W, 3); Assert.Equal(9.6, wide.H, 3); Assert.Equal(22.2, wide.Y, 3);
    }

    [Theory]
    [InlineData(0, 100)] [InlineData(100, 0)] [InlineData(-1, 5)]
    public void Fit_BadSourceSize_Null(int w, int h) => Assert.Null(SwitcherThumbs.Fit(w, h, 96, 54));

    [Fact]
    public void FullyVisible_OnlyInsideViewport()
    {
        Assert.True(SwitcherThumbs.FullyVisible(10, 64, 0, 440));
        Assert.False(SwitcherThumbs.FullyVisible(-20, 34, 0, 440));   // выше видимой области
        Assert.False(SwitcherThumbs.FullyVisible(400, 454, 0, 440));  // ниже
    }

    [Fact]
    public void Window_RegistersWhileOpen_ReleasesOnCloseDeleteAndRefresh()
    {
        var s = Src("UI", "SwitcherWindow.cs");
        Assert.Contains("AllowsTransparency = false;", s);                       // слой прозрачности гасит DWM-миниатюры
        Assert.DoesNotContain("AllowsTransparency = true", s);
        Assert.Contains("foreach (var r in _rows) _thumbs.Add(Register(r.Window));", s);
        Assert.Contains("SwitcherThumbs.WantsThumb(w.Minimized)", s);
        Assert.Contains("Closed += (_, _) =>\n        {\n            ReleaseThumbs();", s);
        Assert.Contains("GC.Collect(2, GCCollectionMode.Forced, true, true)", s);   // один сбор после закрытия, без таймера
        Assert.Contains("if (w._closing || !w.IsVisible) return;", s);              // закрылись при показе — Activate не зовём
        Assert.Contains("_thumbs[removed]?.Dispose(); _thumbs.RemoveAt(removed);", s);
        Assert.Contains("foreach (var t in _thumbs) t?.Dispose();", s);
        Assert.Contains("t.Dispose();\n        return null;", s);                  // не вышло — освободить и вернуть иконку
        Assert.Contains("_scroll.ScrollChanged += (_, _) => QueueSync();", s);
        Assert.Contains("SwitcherThumbs.FullyVisible(", s);
        Assert.Contains("t.Update(", s);
        Assert.Contains("(IntPtr)w.Handle", s);
    }

    [Fact]
    public void Window_NoTimersThreadsOrHooks()
    {
        var s = Src("UI", "SwitcherWindow.cs");
        Assert.DoesNotContain("DispatcherTimer", s);
        Assert.DoesNotContain("new Thread", s);
        Assert.DoesNotContain("Task.Run", s);
        Assert.DoesNotContain("SetWindowsHookEx", s);
    }

    [Fact]
    public void Icon_StaysForRowsWithoutThumb()
    {
        var s = Src("UI", "SwitcherWindow.cs");
        Assert.Contains("Visibility = hasThumb ? Visibility.Collapsed : Visibility.Visible", s);
    }
}
