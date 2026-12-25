using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>плитка «Скриншот» в хабе пилюли — свернуть пилюлю, затем системная вырезка.</summary>
public class Tv63Tests
{
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
    private static string Src(params string[] p) => File.ReadAllText(Path.Combine(p.Prepend(Root()).ToArray()));

    private static string Handler()
    {
        var s = Src("UI", "IslandWindow.Hub.cs");
        int a = s.IndexOf("private void HubScreenshot_Click", StringComparison.Ordinal);
        Assert.True(a > 0);
        int b = s.IndexOf("\n    }", a, StringComparison.Ordinal);
        return s[a..b];
    }

    [Fact]
    public void Tile_InHubToolRow_WiredToHandler()
    {
        var x = Src("UI", "IslandWindow.xaml");
        int row = x.IndexOf("<!-- Ряд инструментов -->", StringComparison.Ordinal);
        int end = x.IndexOf("<!-- Конец страницы инструментов -->", row, StringComparison.Ordinal);
        int tile = x.IndexOf("MouseLeftButtonUp=\"HubScreenshot_Click\"", row, StringComparison.Ordinal);
        Assert.True(tile > row && tile < end, "плитка в ряду инструментов хаба");
        Assert.Contains("AutomationProperties.AutomationId=\"HubScreenshotButton\"", x);
        Assert.Contains("AutomationProperties.Name=\"Скриншот области\"", x);
    }

    [Fact]
    public void Click_CollapsesFirst_ThenClipAfterResize()
    {
        var h = Handler();
        Assert.Contains("e.Handled = true", h);
        int collapse = h.IndexOf("GoCompact();", StringComparison.Ordinal);
        int after = h.IndexOf("_afterResize = () => ScreenClip.Start();", StringComparison.Ordinal);
        Assert.True(collapse >= 0 && after > collapse, "GoCompact сбрасывает _afterResize — ставить после него");
        Assert.Equal(1, h.Split("ScreenClip.Start()").Length - 1); // только отложенно, не сразу
    }

    [Fact]
    public void AfterResize_OneShot_RunsOnCompletedOfLatestResize_ClearedOnClose()
    {
        var s = Src("UI", "IslandWindow.xaml.cs");
        int a = s.IndexOf("private void AnimateTo(Size size)", StringComparison.Ordinal);
        int b = s.IndexOf("Pill.BeginAnimation(WidthProperty", a, StringComparison.Ordinal);
        var anim = s[a..b];
        int reset = anim.IndexOf("_afterResize = null;", StringComparison.Ordinal);
        int completed = anim.IndexOf("widthAnim.Completed +=", StringComparison.Ordinal);
        Assert.True(reset >= 0 && reset < completed, "новый ресайз отменяет отложенное действие");
        var cb = anim[completed..];
        int guard = cb.IndexOf("if (_targetSize != size) return;", StringComparison.Ordinal);
        int invoke = cb.IndexOf("after?.Invoke();", StringComparison.Ordinal);
        int clear = cb.IndexOf("_afterResize = null;", StringComparison.Ordinal);
        Assert.True(guard >= 0 && clear > guard && invoke > clear, "один раз и только для последнего ресайза");

        int closed = s.IndexOf("private void OnClosed(", StringComparison.Ordinal);
        Assert.Contains("_afterResize = null;", s.Substring(closed, 200));
    }

    [Fact]
    public void Hub_StillHasNoTimers_NoOwnCapture()
    {
        var s = Src("UI", "IslandWindow.Hub.cs");
        Assert.DoesNotContain("DispatcherTimer", s);
        Assert.DoesNotContain("CopyFromScreen", s);
    }
}
