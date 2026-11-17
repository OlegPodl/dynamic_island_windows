using System.Linq;
using System;
using System.IO;
using System.Runtime.CompilerServices;
using DynamicIsland.Core;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>TV-30ui: раскладка хоста миниатюры PiP под пилюлей и привязка к окну без опроса.</summary>
public class Tv30uiTests
{
    private static string Src(params string[] parts) =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(parts.Prepend(Root()).ToArray())));

    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    [Fact]
    public void Layout_HostIsPillWidth_CenteredUnderPill()
    {
        // пилюля 330 px шириной, экран 1920, 100% масштаб, видео 16:9
        var l = PipLayout.Compute(1280, 720, 330, 42, 1920, 1.0);
        Assert.NotNull(l);
        var (host, thumb) = l!.Value;
        Assert.Equal(330, host.W);                       // ширина хоста = ширине пилюли
        Assert.Equal((1920 - 330) / 2, host.X);          // по центру экрана, как пилюля
        Assert.Equal(42 + PipLayout.GapDip, host.Y);     // сразу под пилюлей
        Assert.Equal(PipLayout.InsetDip, thumb.X);
        Assert.Equal(330 - 2 * PipLayout.InsetDip, thumb.W);
        Assert.Equal(host.H, thumb.H + 2 * PipLayout.InsetDip);
        Assert.True(Math.Abs(thumb.W / (double)thumb.H - 16.0 / 9) < 0.02);
    }

    [Fact]
    public void Layout_ScalesWithDpi()
    {
        var a = PipLayout.Compute(1280, 720, 330, 42, 1920, 1.0)!.Value;
        var b = PipLayout.Compute(1280, 720, 660, 84, 3840, 2.0)!.Value;
        Assert.Equal(a.Host.W * 2, b.Host.W);
        Assert.Equal(a.Host.Y * 2, b.Host.Y);
        Assert.Equal(a.Thumb.X * 2, b.Thumb.X);
    }

    [Fact]
    public void Layout_VerticalVideoIsNarrowerAndCapped()
    {
        var (host, thumb) = PipLayout.Compute(360, 1280, 330, 42, 1920, 1.0)!.Value;
        Assert.True(host.H <= PipLayout.MaxHeightDip);
        Assert.True(host.W < 330);
        Assert.Equal(host.W, thumb.W + 2 * PipLayout.InsetDip);
        Assert.Equal((1920 - host.W) / 2, host.X);
    }

    [Theory]
    [InlineData(0, 720, 330)]
    [InlineData(1280, 0, 330)]
    [InlineData(-5, 720, 330)]
    [InlineData(1280, 720, 0)]
    [InlineData(99999, 720, 330)]
    public void Layout_GarbageInput_NothingToShow(int sw, int sh, int pillW) =>
        Assert.Null(PipLayout.Compute(sw, sh, pillW, 42, 1920, 1.0));

    [Fact]
    public void Fade_EndsAtTargetAndIsMonotonic()
    {
        Assert.Equal(255, PipLayout.FadeAlpha(12, 12, true));
        Assert.Equal(0, PipLayout.FadeAlpha(12, 12, false));
        byte prev = 0;
        for (int i = 0; i <= 12; i++)
        {
            var a = PipLayout.FadeAlpha(i, 12, true);
            Assert.True(a >= prev);
            prev = a;
        }
    }

    [Fact]
    public void Startup_StillRepositionsAfterHwndCreated()
    {
        // Регрессия 1329283: Reposition() в OnSourceInitialized был заменён вызовом RelayoutPip, и окно не получало HWND-размер/topmost
        var cs = Src("UI", "IslandWindow.xaml.cs");
        int a = cs.IndexOf("private void OnSourceInitialized", StringComparison.Ordinal);
        int b = cs.IndexOf("private IntPtr WndProc", StringComparison.Ordinal);
        Assert.True(a > 0 && b > a);
        Assert.Contains("Reposition();", cs.Substring(a, b - a));
    }

    [Fact]
    public void App_AttachesWatcher_AndHostHasNoPollingTimer()
    {
        Assert.Contains("_island.AttachPip(new PipWatcher());", Src("App.xaml.cs"));

        var island = Src("UI", "IslandWindow.Pip.cs");
        Assert.DoesNotContain("Timer", island);          // хост создаётся по событиям, опроса нет
        Assert.Contains("ClosePipHost();", island);
        Assert.Contains("catch (Exception ex) { Log.Write($\"pip update failed", island);

        var host = Src("UI", "PipHostWindow.cs");
        Assert.Contains("if (!_fadeIn) Close();", host);   // исчез PiP — хост закрыт, не висит
        Assert.Contains("_fade.Stop();", host);            // таймер затухания живёт только ~200 мс
        Assert.Contains("AllowsTransparency = false;", host);
    }
}
