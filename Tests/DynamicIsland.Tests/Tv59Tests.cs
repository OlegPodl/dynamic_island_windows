using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-59: задержка разворачивания пилюли, клики сквозь неё во время ожидания.</summary>
public class Tv59Tests
{
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
    private static string Src(params string[] p) => File.ReadAllText(Path.Combine(p.Prepend(Root()).ToArray()));

    [Theory]
    [InlineData(-5, 0)]
    [InlineData(0, 0)]
    [InlineData(1000, 1000)]
    [InlineData(3000, 3000)]
    [InlineData(99999, 3000)]
    public void Clamp_0to3000(int v, int expected) => Assert.Equal(expected, HoverDelay.Clamp(v));

    [Fact]
    public void Default_IsOneSecond_AndZeroIsImmediate()
    {
        Assert.Equal(1000, new AppSettings().HoverDelayMs);
        Assert.True(HoverDelay.IsImmediate(0));
        Assert.True(HoverDelay.IsImmediate(-1));
        Assert.False(HoverDelay.IsImmediate(100));
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]   // курсор ушёл до конца задержки — не разворачиваем
    [InlineData(true, false, false)]   // пришло уведомление — уже не свёрнута
    [InlineData(false, false, false)]
    public void ShouldExpand_OnlyWhenCursorStillOverAndCompact(bool over, bool compact, bool expected) =>
        Assert.Equal(expected, HoverDelay.ShouldExpand(over, compact));

    [Fact]
    public void Format_Readable()
    {
        Assert.Equal("сразу", HoverDelay.Format(0));
        Assert.Contains("1", HoverDelay.Format(1000));
        Assert.Contains("3", HoverDelay.Format(5000));
    }

    [Fact]
    public void Settings_RoundTrip()
    {
        var back = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(new AppSettings { HoverDelayMs = 1500 }))!;
        Assert.Equal(1500, back.HoverDelayMs);
    }

    [Fact]
    public void Window_DelaysViaOneShotTimer_WithClickThrough_AndRechecksCursor()
    {
        var w = Src("UI", "IslandWindow.xaml.cs");
        Assert.Contains("SetClickThrough(_hwnd, true)", w);   // ждём — клики сквозь
        Assert.Contains("SetClickThrough(_hwnd, false)", w);  // сняли по окончании/отмене
        Assert.Contains("HoverDelay.ShouldExpand(over,", w);  // разворот только если курсор остался
        Assert.Contains("_expandTimer.Stop();", w);
        Assert.Contains("HoverDelay.IsImmediate(_hoverDelayMs)", w); // 0 = как раньше
        Assert.DoesNotContain("_expandTimer.Tick += (_, _) => { }", w);
        Assert.Contains("WS_EX_TRANSPARENT", Src("Interop", "Native.cs"));
    }

    [Fact]
    public void Settings_HasSliderWithinLimits()
    {
        var x = Src("UI", "SettingsWindow.xaml");
        Assert.Contains("HoverDelaySlider", x);
        Assert.Contains("Maximum=\"3000\"", x);
        Assert.Contains("HoverDelay.Clamp", Src("UI", "SettingsWindow.xaml.cs"));
    }
}
